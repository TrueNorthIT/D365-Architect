using System.Xml.Linq;
using D365Architect.Services.Conversion;
using D365Architect.Services.Conversion.Models;
using D365Architect.Services.Dataverse;
using D365Architect.Tests.TestSupport;
using Xunit;
using static D365Architect.Tests.TestSupport.RibbonFixtures;

namespace D365Architect.Tests.Commands.Ribbon;

/// <summary>
/// <c>ribbon import --input &lt;file&gt;.ribbon.yml [--solution] [--whatif] [--yes] [--no-publish] [--allow-removals]</c> (<c>docs/ribbon-design.md</c>, "CLI surface"):
/// REQ-13 <c>--whatif</c> stops after the diff and <c>--yes</c> skips the prompt, REQ-14 removals only with <c>--allow-removals</c>, REQ-15 merge into the live diff, REQ-16 a second import
/// of the same file says "No changes", REQ-17 every validation error is listed and nothing is written, REQ-18 import then publish unless <c>--no-publish</c> (with a warning that
/// later reads see the published diff only), a failed import is reported with Dataverse's reason and is never published, REQ-19 <c>--solution</c>. Through the real command tree
/// (<see cref="RibbonCliHost"/>, the real <see cref="RibbonImportService"/> and merger) over <see cref="FakeRibbonSolutionGateway"/> and <see cref="FakeDataverseClient"/> (publish).
/// In the "Console" collection because it swaps <c>AnsiConsole.Console</c>; a prompt nobody answered fails the test.
/// </summary>
[Collection(ConsoleCollection.Name)]
[Trait("Feature", "ribbons")]
public sealed class ImportRibbonCommandTests : IDisposable
{
    private const string Extend = "tn.tn_example.Form.Extend";

    private readonly TempDirectory _directory = new();

    private const string Table = RibbonFixtures.Table;

    private static RibbonLocationDefinition Form(IReadOnlyList<RibbonButton>? buttons = null, IReadOnlyList<string>? hide = null) => RibbonFixtures.Form(buttons: buttons, hide: hide);

    public void Dispose() => _directory.Dispose();

    private string WriteYaml(RibbonDefinition definition)
    {
        var path = _directory.File("tn_example.ribbon.yml");
        File.WriteAllText(path, RibbonYamlSerializer.ToYaml(definition));
        return path;
    }

    private static RibbonDefinition ExtendOnly() => Definition(Form(buttons: [new RibbonButton { Id = Extend, Label = Label("Extend"), After = SaveAndClose, Command = JavaScriptCommand("TnExample.extend", "tn_/scripts/tn_example.js", Crm("PrimaryControl")) }]));

    private static (RibbonCliHost Host, FakeRibbonSolutionGateway Gateway) Create(Action<FakeRibbonSolutionGateway>? configure = null)
    {
        var gateway = new FakeRibbonSolutionGateway();
        configure?.Invoke(gateway);
        return (new RibbonCliHost { Client = new FakeDataverseClient(), Gateway = gateway }, gateway);
    }

    /// <summary>The effective ribbons as the platform shows them after the gateway's current live diff is applied, so a second import sees the first one's result.</summary>
    private static void EffectiveFollowsTheLiveDiff(FakeRibbonSolutionGateway gateway) =>
        gateway.Effective = location => EffectiveRibbonParser.Parse(ApplyDiff(Text(EffectiveFileName(location)), gateway.LiveDiff), location);

    private Task<int> Run(RibbonCliHost host, ConsoleHarness console, RibbonDefinition yaml, params string[] options) =>
        host.RunAsync(console, ["ribbon", "import", "--input", WriteYaml(yaml), .. options]);

    // ---- REQ-13: --whatif and --yes ----

    // REQ-13: "`--whatif` stops after the diff": the plan and the diff are printed, nothing is written or published.
    [Fact]
    [Trait("Requirement", "REQ-13")]
    public async Task RibbonImport_WithWhatIf_ShowsThePlanAndTheDiffAndWritesNothing()
    {
        using var console = new ConsoleHarness();
        var (host, gateway) = Create();

        var exitCode = await Run(host, console, ExtendOnly(), "--whatif");

        Expect.Equal(0, exitCode, $"REQ-13: --whatif should succeed. Output: <{console.Output}>");
        Expect.Contains(Extend, console.Output, "REQ-13: the plan and diff should show the new button.");
        Expect.Contains("tn.tn_example.Form.Extend.Command", console.Output, "REQ-13: the diff should show the new command too.");
        Expect.True(gateway.Written.Count == 0, "REQ-13: --whatif must not write.");
        PublishAssertions.NothingPublished(host.Client, "REQ-13: --whatif must not publish.");
    }

    // REQ-13: "`--yes` skips the prompt": the harness has no answers, so a prompt would fail the test.
    [Fact]
    [Trait("Requirement", "REQ-13")]
    public async Task RibbonImport_WithYes_WritesWithoutPrompting()
    {
        using var console = new ConsoleHarness();
        var (host, gateway) = Create();

        var exitCode = await Run(host, console, ExtendOnly(), "--yes");

        Expect.Equal(0, exitCode, $"REQ-13: --yes should import. Output: <{console.Output}>");
        Expect.Equal(1, gateway.Written.Count, "REQ-13: the merged diff is written once.");
        Expect.True(CustomActions(gateway.Written[0].Diff).Any(action => AttributeOf(action, "Id") == Extend + ".CustomAction"), "REQ-13: and holds the new button.");
    }

    // Without --yes the user confirms; "y" imports.
    [Fact]
    [Trait("Requirement", "REQ-13")]
    public async Task RibbonImport_WithoutYes_AsksAndImportsOnConfirmation()
    {
        using var console = new ConsoleHarness("y");
        var (host, gateway) = Create();

        var exitCode = await Run(host, console, ExtendOnly());

        Expect.Equal(0, exitCode, $"REQ-13: confirming should import. Output: <{console.Output}>");
        Expect.Equal(1, gateway.Written.Count, "REQ-13: the diff is written after confirmation.");
    }

    [Fact]
    [Trait("Requirement", "REQ-13")]
    public async Task RibbonImport_WhenTheUserDeclines_WritesNothing()
    {
        using var console = new ConsoleHarness("n");
        var (host, gateway) = Create();

        var exitCode = await Run(host, console, ExtendOnly());

        Expect.Equal(0, exitCode, $"REQ-13: declining is not a failure. Output: <{console.Output}>");
        Expect.True(gateway.Written.Count == 0, "REQ-13: nothing is written when the user says no.");
        PublishAssertions.NothingPublished(host.Client, "REQ-13: and nothing is published.");
    }

    // ---- REQ-18: publish ----

    // REQ-18: "import then publish": the table is published after a successful write.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task RibbonImport_ByDefault_PublishesTheTableAfterWriting()
    {
        using var console = new ConsoleHarness();
        var (host, _) = Create();

        var exitCode = await Run(host, console, ExtendOnly(), "--yes");

        Expect.Equal(0, exitCode, $"REQ-18: the import should succeed. Output: <{console.Output}>");
        Expect.Sequence([Table], host.Client.PublishEntityCalls, "REQ-18: the table is published once.");
        Expect.Contains("Published", console.Output, "REQ-18: the command says it published.");
    }

    // Live finding: after --no-publish a later import merges against the older published diff and overwrites the pending change, so the command warns.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task RibbonImport_WithNoPublish_WritesButDoesNotPublishAndWarnsThatLaterReadsSeeThePublishedDiffOnly()
    {
        using var console = new ConsoleHarness();
        var (host, gateway) = Create();

        var exitCode = await Run(host, console, ExtendOnly(), "--yes", "--no-publish");

        Expect.Equal(0, exitCode, $"REQ-18: --no-publish should still import. Output: <{console.Output}>");
        Expect.Equal(1, gateway.Written.Count, "REQ-18: the diff is written.");
        PublishAssertions.NothingPublished(host.Client, "REQ-18: --no-publish skips the publish.");
        var output = console.Output.ToLowerInvariant();
        Expect.True(output.Contains("published", StringComparison.Ordinal) && (output.Contains("later", StringComparison.Ordinal) || output.Contains("next", StringComparison.Ordinal) || output.Contains("subsequent", StringComparison.Ordinal)),
            $"REQ-18: the output should warn that later reads and imports see only the published diff. Output: <{console.Output}>");
    }

    // Live finding: the form's command bar can lag behind a published ribbon change, so a publish ends with a one-line reminder of what to do if it stays stale.
    private const string PublishReminder = "The form's command bar can take up to 15 minutes to show ribbon changes. If it hasn't by then, run 'ribbon regenerate-metadata', then clear the browser's site data for the environment and reload.";

    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task RibbonImport_AfterPublishing_PrintsTheCommandBarReminderOnce()
    {
        using var console = new ConsoleHarness();
        var (host, _) = Create();

        var exitCode = await Run(host, console, ExtendOnly(), "--yes");

        Expect.Equal(0, exitCode, $"REQ-18: the import should succeed. Output: <{console.Output}>");
        Expect.Equal(1, console.Output.Split(PublishReminder).Length - 1, $"After a publish the reminder is printed once. Output: <{console.Output}>");
        Expect.True(console.Output.IndexOf("Published.", StringComparison.Ordinal) < console.Output.IndexOf(PublishReminder, StringComparison.Ordinal), $"The reminder follows the 'Published.' line. Output: <{console.Output}>");
    }

    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task RibbonImport_WithNoPublish_DoesNotPrintTheCommandBarReminder()
    {
        using var console = new ConsoleHarness();
        var (host, _) = Create();

        var exitCode = await Run(host, console, ExtendOnly(), "--yes", "--no-publish");

        Expect.Equal(0, exitCode, $"REQ-18: --no-publish should still import. Output: <{console.Output}>");
        Expect.True(!console.Output.Contains(PublishReminder, StringComparison.Ordinal), $"Nothing was published, so no reminder. Output: <{console.Output}>");
    }

    [Fact]
    [Trait("Requirement", "REQ-13")]
    public async Task RibbonImport_WithWhatIf_DoesNotPrintTheCommandBarReminder()
    {
        using var console = new ConsoleHarness();
        var (host, _) = Create();

        var exitCode = await Run(host, console, ExtendOnly(), "--whatif");

        Expect.Equal(0, exitCode, $"REQ-13: --whatif should succeed. Output: <{console.Output}>");
        Expect.True(!console.Output.Contains(PublishReminder, StringComparison.Ordinal), $"--whatif publishes nothing, so no reminder. Output: <{console.Output}>");
    }

    // ---- REQ-16: second import ----

    // REQ-16: "importing the same file twice makes no changes the second time": "No changes" printed, nothing written, nothing published again.
    [Fact]
    [Trait("Requirement", "REQ-16")]
    public async Task RibbonImport_TheSameFileTwice_SaysNoChangesTheSecondTime()
    {
        var (host, gateway) = Create(EffectiveFollowsTheLiveDiff);
        var yaml = Definition(Form(
            buttons: [new RibbonButton { Id = Extend, Label = Labels((1033, "Extend"), (1036, "Prolonger")), After = SaveAndClose, Command = JavaScriptCommand("TnExample.extend", "tn_/scripts/tn_example.js", Crm("PrimaryControl")) }],
            hide: [Deactivate]));
        using (var first = new ConsoleHarness())
        {
            var firstExit = await Run(host, first, yaml, "--yes");
            Expect.Equal(0, firstExit, $"REQ-16: the first import should succeed. Output: <{first.Output}>");
        }

        using var second = new ConsoleHarness();
        var secondExit = await Run(host, second, yaml, "--yes");

        Expect.Equal(0, secondExit, $"REQ-16: the second import is not an error. Output: <{second.Output}>");
        Expect.Contains("No changes", second.Output, "REQ-16: the second import should say 'No changes'.");
        Expect.Equal(1, gateway.Written.Count, "REQ-16: nothing is written the second time.");
        Expect.Equal(1, host.Client.PublishEntityCalls.Count, "REQ-16: and nothing is published again.");
    }

    // ---- REQ-15 / REQ-14: merge and removals ----

    // REQ-14/15: a live fragment the file doesn't mention is kept and printed as "would remove".
    [Fact]
    [Trait("Requirement", "REQ-14")]
    public async Task RibbonImport_ALiveButtonNotInTheFile_IsKeptAndListedAsWouldRemove()
    {
        using var console = new ConsoleHarness();
        var (host, gateway) = Create(fakeGateway => { fakeGateway.LiveDiff = LiveDiffBasic(); fakeGateway.EffectiveIncludesLiveDiff = true; });

        var exitCode = await Run(host, console, ExtendOnly(), "--yes");

        Expect.Equal(0, exitCode, $"REQ-14: the import should succeed. Output: <{console.Output}>");
        var listed = console.Output.Split('\n').Where(line => line.Contains("would remove", StringComparison.Ordinal)).ToList();
        Expect.True(listed.Any(line => line.Contains("tn.tn_example.Form.Sample", StringComparison.Ordinal)), $"REQ-14: the unclaimed Sample button should be listed as 'would remove'. Lines: <{string.Join(" | ", listed)}>.");
        Expect.True(CustomActions(gateway.Written.Single().Diff).Any(action => AttributeOf(action, "Id") == "tn.tn_example.Form.Sample.CustomAction"), "REQ-15: the live Sample button is still in what was written.");
    }

    // REQ-14: "`--allow-removals` removes live fragments no YAML entry claims."
    [Fact]
    [Trait("Requirement", "REQ-14")]
    public async Task RibbonImport_WithAllowRemovals_RemovesTheLiveButtonNotInTheFile()
    {
        using var console = new ConsoleHarness();
        var (host, gateway) = Create(fakeGateway => { fakeGateway.LiveDiff = LiveDiffBasic(); fakeGateway.EffectiveIncludesLiveDiff = true; });

        var exitCode = await Run(host, console, ExtendOnly(), "--yes", "--allow-removals");

        Expect.Equal(0, exitCode, $"REQ-14: the import should succeed. Output: <{console.Output}>");
        var written = gateway.Written.Single().Diff;
        Expect.True(CustomActions(written).All(action => AttributeOf(action, "Id") != "tn.tn_example.Form.Sample.CustomAction"), "REQ-14: the unclaimed Sample button should be removed from what is written.");
        Expect.True(CustomActions(written).Any(action => AttributeOf(action, "Id") == Extend + ".CustomAction"), "REQ-14: the new button is written.");
    }

    // ---- REQ-17: errors ----

    // REQ-17: "All are collected, and the import is refused with every reason listed and its YAML path": nothing is written, the exit code is 1.
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public async Task RibbonImport_AFileWithValidationErrors_ListsThemAllAndWritesNothing()
    {
        using var console = new ConsoleHarness();
        var (host, gateway) = Create();
        var yaml = Definition(Form(
            buttons: [new RibbonButton { Id = Extend, Label = Label("Extend"), After = "Mscrm.Nonexistent", Command = JavaScriptCommand("TnExample.extend", "tn_/scripts/tn_example.js", Crm("PrimaryControl")) }],
            hide: ["Mscrm.Form.tn_example.Nonexistent"]));

        var exitCode = await Run(host, console, yaml, "--yes");

        Expect.Equal(1, exitCode, $"REQ-17: a file with errors is refused. Output: <{console.Output}>");
        Expect.Contains("Mscrm.Nonexistent", console.Output, "REQ-17: the unknown after target is listed.");
        Expect.Contains("Mscrm.Form.tn_example.Nonexistent", console.Output, "REQ-17: the unknown hide target is listed too.");
        Expect.True(gateway.Written.Count == 0, "REQ-17: nothing is written.");
        PublishAssertions.NothingPublished(host.Client, "REQ-17: nothing is published.");
    }

    // REQ-17 error 26.
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public async Task RibbonImport_ATableThatDoesNotExist_FailsNamingIt()
    {
        using var console = new ConsoleHarness();
        var (host, gateway) = Create(fakeGateway => fakeGateway.TableExists = false);

        var exitCode = await Run(host, console, ExtendOnly(), "--yes");

        Expect.Equal(1, exitCode, $"REQ-17: a missing table should fail. Output: <{console.Output}>");
        Expect.Contains("tn_example", console.Output, "REQ-17: the output should name the table.");
        Expect.True(gateway.Written.Count == 0, "REQ-17: nothing is written.");
    }

    [Fact]
    [Trait("Requirement", "REQ-17")]
    public async Task RibbonImport_AMissingFile_FailsNamingIt()
    {
        using var console = new ConsoleHarness();
        var (host, _) = Create();

        var exitCode = await host.RunAsync(console, "ribbon", "import", "--input", _directory.File("nothing.ribbon.yml"), "--yes");

        Expect.Equal(1, exitCode, $"REQ-17: a missing file should fail. Output: <{console.Output}>");
        Expect.Contains("nothing.ribbon.yml", console.Output, "REQ-17: the output should name the file.");
    }

    // ---- Warnings (decision 3) ----

    // Overriding a command other controls share warns, listing them, and is not a block.
    [Fact]
    [Trait("Requirement", "REQ-9")]
    public async Task RibbonImport_OverridingASharedCommand_PrintsAWarningListingTheOtherControlsAndStillImports()
    {
        using var console = new ConsoleHarness();
        var (host, gateway) = Create();
        var yaml = new RibbonDefinition
        {
            Table = Table,
            Ribbons = [Form()],
            Commands = [new RibbonCommand { Id = "Mscrm.AddConnectionForm", Function = "TnExample.addConnection", Library = "tn_/scripts/tn_example.js", Parameters = [Crm("PrimaryControl")] }],
        };

        var exitCode = await Run(host, console, yaml, "--yes");

        Expect.Equal(0, exitCode, $"REQ-9: a shared command is a warning, not a block. Output: <{console.Output}>");
        Expect.Contains("Mscrm.Form.tn_example.AddConnection", console.Output, "REQ-9: the warning lists the split button.");
        Expect.Contains("Mscrm.Form.tn_example.AddConnectionNew", console.Output, "REQ-9: and its menu item.");
        Expect.Equal(1, gateway.Written.Count, "REQ-9: the override is still written.");
    }

    // ---- Failed imports ----

    // A failed import is reported with Dataverse's reason, exit code 1, and never published.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task RibbonImport_WhenDataverseRejectsTheImport_ReportsItsReasonAndDoesNotPublish()
    {
        using var console = new ConsoleHarness();
        var (host, _) = Create(fakeGateway => fakeGateway.WriteFailure = new RibbonImportFailedException("The ribbon item 'tn.tn_example.Form.Extend' is dependent on <CommandDefinition Id=\"tn.nonexistent.Command\" />."));

        var exitCode = await Run(host, console, ExtendOnly(), "--yes");

        Expect.Equal(1, exitCode, $"REQ-18: a failed import fails the command. Output: <{console.Output}>");
        Expect.Contains("tn.nonexistent.Command", console.Output, "REQ-18: Dataverse's reason should be shown.");
        PublishAssertions.NothingPublished(host.Client, "REQ-18: do not publish after a failed import, since the unpublished layer may hold a partial change.");
    }

    // Live finding: an import Dataverse accepted and ignored is caught by the read-back after the publish: the command fails.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task RibbonImport_WhenTheImportWasAcceptedButNotApplied_FailsAfterTheReadBack()
    {
        using var console = new ConsoleHarness();
        var (host, _) = Create(fakeGateway => fakeGateway.WritesAreIgnored = true);

        var exitCode = await Run(host, console, ExtendOnly(), "--yes");

        Expect.Equal(1, exitCode, $"REQ-18: an import that changed nothing live must not report success. Output: <{console.Output}>");
        Expect.Contains("not applied", console.Output, $"REQ-18: the failure should say the import was accepted but not applied, which is why nothing changed. Output: <{console.Output}>");
        Expect.Contains(Extend, console.Output, $"REQ-18: the failure should name what is missing after the publish. Output: <{console.Output}>");
    }

    // The write worked, so the ribbon is in the table's unpublished layer; when a step after it fails the command still exits 1 with the real error, and says plainly that
    // the ribbon was written but not published (and not rolled back), so the user knows to import again or publish.
    // Code path: RibbonImportService.ApplyAsync, then ImportRunner's error report.
    [Fact]
    [Trait("Requirement", "REQ-19")]
    public async Task RibbonImport_WhenAStepAfterTheWriteFails_ReportsTheErrorAndWarnsThatTheRibbonWasWrittenButNotPublished()
    {
        using var console = new ConsoleHarness();
        var (host, gateway) = Create(fake =>
        {
            fake.Membership = new SolutionEntityMembership(false, null);
            fake.EnsureFailure = new HttpRequestException("Dataverse request failed (503 ServiceUnavailable): try again");
        });

        var exitCode = await Run(host, console, ExtendOnly(), "--solution", "qadsolution", "--yes");

        var output = System.Text.RegularExpressions.Regex.Replace(console.Output, @"\s+", " ");
        Expect.Equal(1, exitCode, $"REQ-19: the failed step fails the command. Output: <{console.Output}>");
        Expect.Contains("503", output, $"REQ-19: the original error is still reported. Output: <{console.Output}>");
        Expect.Equal(1, gateway.Written.Count, "REQ-19: the ribbon was written.");
        Expect.True(output.Contains("written", StringComparison.OrdinalIgnoreCase) && output.Contains("not published", StringComparison.OrdinalIgnoreCase),
            $"REQ-19: the output should warn that the ribbon was written but not published. Output: <{console.Output}>");
        PublishAssertions.NothingPublished(host.Client, "REQ-19: nothing is published after a failed step.");
    }

    // ---- A file without table: ----

    // A file with no `table:` can't be imported: it is a reported validation error naming the missing key (exit code 1, nothing written), not a NullReferenceException.
    // Code path: ImportRibbonCommand reading the file (RibbonYamlDeserializer leaves RibbonDefinition.Table null), before RibbonImportService.PreviewAsync uses it.
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public async Task RibbonImport_AFileWithoutATable_IsRefusedNamingTheMissingTableAndWritesNothing()
    {
        using var console = new ConsoleHarness();
        var (host, gateway) = Create();
        var path = _directory.File("no_table.ribbon.yml");
        File.WriteAllText(path, "ribbons:\n  - ribbon: form\n    hide:\n      - Mscrm.Form.tn_example.Deactivate\n");

        var exitCode = await host.RunAsync(console, "ribbon", "import", "--input", path, "--yes");

        Expect.Equal(1, exitCode, $"REQ-17: a file without a table should be refused. Output: <{console.Output}>");
        Expect.True(console.Output.Contains("table", StringComparison.OrdinalIgnoreCase), $"REQ-17: the output should say the file has no table. Output: <{console.Output}>");
        Expect.True(gateway.Written.Count == 0, "REQ-17: nothing is written.");
    }

    // ---- --solution (REQ-19) ----

    [Fact]
    [Trait("Requirement", "REQ-19")]
    public async Task RibbonImport_WithASolution_AddsATableThatIsNotInItAndPublishes()
    {
        using var console = new ConsoleHarness();
        var (host, gateway) = Create();

        var exitCode = await Run(host, console, ExtendOnly(), "--solution", "qadsolution", "--yes");

        Expect.Equal(0, exitCode, $"REQ-19: --solution should import. Output: <{console.Output}>");
        Expect.Sequence([(Table, "qadsolution")], gateway.EnsureCalls, "REQ-19: the table is added to the named solution.");
        Expect.Sequence([Table], host.Client.PublishEntityCalls, "REQ-19: and published.");
    }

    // REQ-17 error 28.
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public async Task RibbonImport_WithASolutionHoldingTheTableAsAShell_IsRefusedBeforeWriting()
    {
        using var console = new ConsoleHarness();
        var (host, gateway) = Create(fakeGateway => fakeGateway.Membership = new SolutionEntityMembership(true, 2));

        var exitCode = await Run(host, console, ExtendOnly(), "--solution", "qadsolution", "--yes");

        Expect.Equal(1, exitCode, $"REQ-17: a shell membership is refused. Output: <{console.Output}>");
        Expect.Contains("shell", console.Output, $"REQ-17 (28): the refusal should say the table is in the solution as a shell. Output: <{console.Output}>");
        Expect.Contains("qadsolution", console.Output, $"REQ-17 (28): and name the solution. Output: <{console.Output}>");
        Expect.True(gateway.Written.Count == 0, "REQ-17: nothing is written.");
    }

    // ---- Ctrl+C reaches the write path ----

    // docs/ribbon-design.md "Rollback" and the README: a cancellation (for example Ctrl+C) during the write is followed by a reset of the unpublished layer on a token of its own, and
    // nothing is published. A real Ctrl+C can't be raised here, so this test cancels the token it hands the command tree instead: it proves the command tree carries the token down to
    // ImportRibbonCommand's write and its reset. That Ctrl+C cancels that token is covered through the injectable interrupt signal (CommandLineHost, IInterruptSignal) in
    // Infrastructure/CommandLineHostTests and Infrastructure/ConsoleInterruptSignalTests.
    // Code path: Program.cs -> CommandLineHost.RunAsync -> CommandApp.RunAsync(args, token) -> ImportRibbonCommand.ExecuteAsync -> ImportRunner -> RibbonImportService.ApplyAsync.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task RibbonImport_WhenTheTokenTheCommandIsGivenIsCancelledDuringTheWrite_ResetsTheUnpublishedLayerOnATokenOfItsOwnAndPublishesNothing()
    {
        using var console = new ConsoleHarness();
        using var cancellation = new CancellationTokenSource();
        var (host, gateway) = Create(fakeGateway =>
        {
            fakeGateway.LiveDiff = LiveDiffBasic();
            fakeGateway.EffectiveIncludesLiveDiff = true;
            fakeGateway.OnWriteStarted = attempt =>
            {
                if (attempt == 1)
                {
                    cancellation.Cancel();
                }
            };
        });

        var escaped = await Record.ExceptionAsync(() => host.RunAsync(console, cancellation.Token, "ribbon", "import", "--input", WriteYaml(ExtendOnly()), "--yes"));

        Expect.Equal(2, gateway.WriteAttempts.Count, $"REQ-18: the cancelled write should be followed by a reset of the unpublished layer. Escaped: <{escaped?.GetType().Name}>. Output: <{console.Output}>");
        Expect.True(!gateway.WriteAttempts[1].TokenWasCancelled && gateway.WriteAttempts[1].Succeeded, "REQ-18: the reset runs on a token that is not cancelled, so it completes after Ctrl+C.");
        Expect.True(XNode.DeepEquals(gateway.WriteAttempts[1].Diff, LiveDiffBasic()), "REQ-18: the reset writes exactly the diff the table had before the import.");
        PublishAssertions.NothingPublished(host.Client, "REQ-18: nothing is published after a cancelled write.");
    }

    // docs/ribbon-design.md "Rollback": Ctrl+C during the write is a cancellation the command handles. The interrupt (what Program.cs's ConsoleInterruptSignal raises on
    // the first Ctrl+C inside the interrupt window the import holds open from its write) cancels the token the command tree is given, through CommandLineHost; the write stops, the reset runs on a token of its own, nothing is
    // published, and the command ends with a "Cancelled" line and exit code 1 instead of an unhandled OperationCanceledException.
    // Code path: CommandLineHost.RunAsync -> ImportRibbonCommand -> ImportRunner -> RibbonImportService.ApplyAsync (catch, reset) -> CommandLineHost (the ending).
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task RibbonImport_WhenCtrlCIsPressedDuringTheWrite_ResetsPublishesNothingAndEndsCancelledWithExitCode1()
    {
        using var console = new ConsoleHarness();
        var interrupt = new ManualInterruptSignal();
        var openAtWrite = new List<bool>();
        var (host, gateway) = Create(fakeGateway =>
        {
            fakeGateway.LiveDiff = LiveDiffBasic();
            fakeGateway.EffectiveIncludesLiveDiff = true;
            fakeGateway.OnWriteStarted = attempt =>
            {
                openAtWrite.Add(interrupt.Window.IsOpen);
                if (attempt == 1)
                {
                    interrupt.Raise();
                }
            };
        });
        var exitCode = -1;

        var escaped = await Record.ExceptionAsync(async () => exitCode = await host.RunAsync(console, interrupt, "ribbon", "import", "--input", WriteYaml(ExtendOnly()), "--yes"));

        Expect.True(escaped is null, $"REQ-18: a cancelled import ends the command; no exception escapes it. Escaped: <{escaped?.GetType().Name}: {escaped?.Message}>. Output: <{console.Output}>");
        Expect.Equal(1, exitCode, $"REQ-18: a cancelled import fails the command (exit code 1). Output: <{console.Output}>");
        Expect.Contains("Cancelled", console.Output, $"REQ-18: the command says it was cancelled. Output: <{console.Output}>");
        Expect.Equal(2, gateway.WriteAttempts.Count, $"REQ-18: the cancelled write is followed by a reset. Output: <{console.Output}>");
        Expect.True(gateway.WriteAttempts[0].TokenWasCancelled, "REQ-18: Ctrl+C cancels the token the write was given.");
        Expect.True(!gateway.WriteAttempts[1].TokenWasCancelled && gateway.WriteAttempts[1].Succeeded, "REQ-18: the reset runs on a token that Ctrl+C didn't cancel.");
        Expect.True(XNode.DeepEquals(gateway.WriteAttempts[1].Diff, LiveDiffBasic()), "REQ-18: the reset writes exactly the diff the table had before the import.");
        Expect.Contains("Nothing was published", console.Output, $"REQ-18: the reset's warning is printed. Output: <{console.Output}>");
        PublishAssertions.NothingPublished(host.Client, "REQ-18: nothing is published after Ctrl+C.");
        Expect.Sequence([true, true], openAtWrite, "REQ-18: the cancelled write and the reset both run inside the window, so a second Ctrl+C during the reset ends the process.");
        Expect.True(!interrupt.Window.IsOpen, "REQ-18: the window is closed once the cancelled import has been reset.");
    }

    // The same through the real gateway: Ctrl+C while ImportSolution is running. The temporary solution the import created is deleted (on its own token, so after
    // Ctrl+C too), the reset waits for the import's job, imports the pre-import diff and deletes its own temporary solution, and nothing is published.
    // Code path: RibbonSolutionGateway.WriteTableRibbonAsync (finally: DeleteTemporarySolutionAsync) under RibbonImportService.ApplyAsync, through CommandLineHost.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task RibbonImport_WhenCtrlCIsPressedDuringTheSolutionImport_DeletesTheTemporarySolutionsAndResets()
    {
        using var console = new ConsoleHarness();
        var interrupt = new ManualInterruptSignal();
        var client = ClientServingTheFixtureTable();
        client.ImportJobStatusOf = _ => new ImportJobStatus(DateTimeOffset.UtcNow);
        client.OnImportSolutionSent = call =>
        {
            if (call == 1)
            {
                interrupt.Raise();
            }
        };
        var host = new RibbonCliHost { Client = client };

        var exitCode = await host.RunAsync(console, interrupt, "ribbon", "import", "--input", WriteYaml(ExtendOnly()), "--yes");

        Expect.Equal(1, exitCode, $"REQ-18: a cancelled import fails the command. Output: <{console.Output}>");
        Expect.Equal(2, client.ImportSolutionCalls.Count, $"REQ-18: the cancelled import is followed by the reset's import. Calls: <{string.Join(", ", client.SolutionCallLog)}>. Output: <{console.Output}>");
        Expect.True(client.ImportJobStatusCalls.Contains(client.ImportSolutionCalls[0].ImportJobId), "REQ-18: the reset first waits for the cancelled import's job, which may still be running.");
        var leftOver = client.CreatedSolutions.Keys.Where(name => name.StartsWith("tn_ribbon_", StringComparison.Ordinal)).ToList();
        Expect.True(leftOver.Count == 0, $"REQ-18: every temporary solution is deleted after Ctrl+C. Left: <{string.Join(", ", leftOver)}>. Calls: <{string.Join(", ", client.SolutionCallLog)}>.");
        Expect.Contains("Cancelled", console.Output, $"REQ-18: the command says it was cancelled. Output: <{console.Output}>");
        PublishAssertions.NothingPublished(client, "REQ-18: nothing is published after Ctrl+C.");
    }

    // REQ-18: Ctrl+C before the write (here during the preview; at the confirmation prompt it is the same) is outside the interrupt window, so it is not intercepted: in the
    // real app it ends the process at once, as Ctrl+C at any other command's prompt does, and nothing has been written. A test's process can't end, so the command carries
    // on here, as it would if nobody had pressed: the press was left to end the process, the command's token wasn't cancelled and nothing says it is being cancelled.
    // Code path: ManualInterruptSignal.Raise during RibbonImportService.PreviewAsync -> InterruptWindow.TryIntercept (no window open until ApplyAsync).
    [Theory]
    [Trait("Requirement", "REQ-18")]
    [InlineData("y")]
    [InlineData("n")]
    public async Task RibbonImport_WhenCtrlCIsPressedBeforeTheWrite_IsNotInterceptedSoItEndsTheProcess(string answer)
    {
        using var console = new ConsoleHarness(answer);
        var interrupt = new ManualInterruptSignal();
        var (host, _) = Create(fakeGateway =>
        {
            fakeGateway.LiveDiff = LiveDiffBasic();
            fakeGateway.EffectiveIncludesLiveDiff = true;
            fakeGateway.Effective = location =>
            {
                interrupt.Raise();
                return Effective(location, liveDiffApplied: true);
            };
        });

        var exitCode = await host.RunAsync(console, interrupt, "ribbon", "import", "--input", WriteYaml(ExtendOnly()));

        Expect.True(interrupt.PressesThatEndTheProcess > 0, $"REQ-18 ({answer}): Ctrl+C before the write is left to end the process. Output: <{console.Output}>");
        Expect.Equal(0, interrupt.InterceptedPresses, $"REQ-18 ({answer}): it is not intercepted. Output: <{console.Output}>");
        Expect.Equal(0, exitCode, $"REQ-18 ({answer}): the command's token was not cancelled, so the command isn't ended as cancelled. Output: <{console.Output}>");
        Expect.True(!console.Output.Contains("Cancel", StringComparison.Ordinal), $"REQ-18 ({answer}): nothing says the command is being cancelled. Output: <{console.Output}>");
    }

    // REQ-18: Ctrl+C while publishing, after the "Imported" line. The ribbon was written and is not rolled back; whether the publish went through is unknown. The output says
    // so (as when a --solution step fails after the write) before the "Cancelled" line, and the command ends with exit code 1. No reset: the write itself worked.
    // Code path: CommandLineHost -> ImportRunner.ApplyAsync (publish) -> RibbonImportService.PublishAsync.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task RibbonImport_WhenCtrlCIsPressedDuringThePublish_SaysTheRibbonWasWrittenButMayNotBePublishedAndEndsCancelled()
    {
        using var console = new ConsoleHarness();
        var interrupt = new ManualInterruptSignal();
        var (host, gateway) = Create(fakeGateway =>
        {
            fakeGateway.LiveDiff = LiveDiffBasic();
            fakeGateway.EffectiveIncludesLiveDiff = true;
        });
        host.Client.OnPublishEntity = _ => interrupt.Raise();
        var exitCode = -1;

        var escaped = await Record.ExceptionAsync(async () => exitCode = await host.RunAsync(console, interrupt, "ribbon", "import", "--input", WriteYaml(ExtendOnly()), "--yes"));

        var output = System.Text.RegularExpressions.Regex.Replace(console.Output, @"\s+", " ");
        Expect.True(escaped is null, $"REQ-18: no exception escapes a cancelled command. Escaped: <{escaped?.GetType().Name}: {escaped?.Message}>. Output: <{console.Output}>");
        Expect.Equal(1, exitCode, $"REQ-18: a cancelled publish fails the command (exit code 1). Output: <{console.Output}>");
        Expect.Contains("Imported", output, $"REQ-18: the write finished before Ctrl+C. Output: <{console.Output}>");
        Expect.Contains("was written but may not be published", output, $"REQ-18: the output says the ribbon was written and may not be published. Output: <{console.Output}>");
        Expect.Contains("Cancelled", output, $"REQ-18: the command says it was cancelled. Output: <{console.Output}>");
        Expect.Equal(1, gateway.WriteAttempts.Count, $"REQ-18: the write worked, so it is not reset. Output: <{console.Output}>");
        Expect.True(!interrupt.Window.IsOpen, "REQ-18: the window is closed when the publish is cancelled.");
    }

    // REQ-18: one interrupt window covers the import from the start of the write to the end of the publish and read-back, including the stretch between them, where
    // "Imported." is printed and "Publishing..." starts. Ctrl+C there is intercepted as during the publish: the ribbon was written and is not rolled back, the publish
    // isn't sent, the output says the ribbon was written but may not be published, and the command ends with the "Cancelled." line and exit code 1.
    // Code path: ImportRibbonCommand (the window opened by the write and held until the publish ends) -> ImportRunner (PrintSuccess, then the publish) -> RibbonImportService.PublishAsync.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task RibbonImport_WhenCtrlCIsPressedBetweenTheWriteAndThePublish_IsInterceptedSaysTheRibbonWasWrittenButMayNotBePublishedAndEndsCancelled()
    {
        using var console = new ConsoleHarness();
        var interrupt = new ManualInterruptSignal();
        var (host, gateway) = Create(fakeGateway =>
        {
            fakeGateway.LiveDiff = LiveDiffBasic();
            fakeGateway.EffectiveIncludesLiveDiff = true;
        });
        PressOnOutputConsole.Install(console, "Imported.", interrupt.Raise);
        var exitCode = -1;

        var escaped = await Record.ExceptionAsync(async () => exitCode = await host.RunAsync(console, interrupt, "ribbon", "import", "--input", WriteYaml(ExtendOnly()), "--yes"));

        var output = System.Text.RegularExpressions.Regex.Replace(console.Output, @"\s+", " ");
        Expect.True(escaped is null, $"REQ-18: no exception escapes a cancelled command. Escaped: <{escaped?.GetType().Name}: {escaped?.Message}>. Output: <{console.Output}>");
        Expect.Equal(1, interrupt.InterceptedPresses, $"REQ-18: Ctrl+C between the write and the publish is intercepted. Output: <{console.Output}>");
        Expect.Equal(0, interrupt.PressesThatEndTheProcess, $"REQ-18: it doesn't end the process, which would leave the ribbon unpublished without a word. Output: <{console.Output}>");
        Expect.Equal(1, exitCode, $"REQ-18: the cancelled import fails the command (exit code 1). Output: <{console.Output}>");
        Expect.Contains("was written but may not be published", output, $"REQ-18: the output says the ribbon was written and may not be published. Output: <{console.Output}>");
        Expect.Contains("Cancelled.", output, $"REQ-18: the command says it was cancelled. Output: <{console.Output}>");
        Expect.Equal(1, gateway.WriteAttempts.Count, $"REQ-18: the write worked, so it is not reset. Output: <{console.Output}>");
        Expect.Empty(host.Client.PublishEntityCalls, "REQ-18: the publish isn't sent once Ctrl+C has cancelled the token.");
        Expect.True(!interrupt.Window.IsOpen, "REQ-18: the window is closed once the command has ended.");
    }

    // REQ-18: the window is closed however the import ends, so Ctrl+C after it ends the process as for any other command: with --whatif (never opened), after a
    // declined prompt (never opened), with --no-publish (closed when the write ends), after the publish and read-back, and after a failed write (closed before the
    // error is printed). Each case presses at the last line the command prints and expects the press to be left to end the process.
    // Code path: ImportRibbonCommand (the window's opening in the write and closing in the publish, on a failure, without a publish and when the command returns).
    [Theory]
    [Trait("Requirement", "REQ-18")]
    [InlineData("whatif", "--whatif: nothing was written", 0)]
    [InlineData("declined", "Aborted.", 0)]
    [InlineData("no-publish", "Imported.", 0)]
    [InlineData("published", "Published.", 0)]
    [InlineData("write-failed", "Import failed", 1)]
    public async Task RibbonImport_OnceItHasEndedOrNeverWrote_LeavesCtrlCToEndTheProcess(string ending, string lastLine, int expectedExitCode)
    {
        using var console = ending == "declined" ? new ConsoleHarness("n") : new ConsoleHarness();
        var interrupt = new ManualInterruptSignal();
        var (host, _) = Create(fakeGateway =>
        {
            fakeGateway.LiveDiff = LiveDiffBasic();
            fakeGateway.EffectiveIncludesLiveDiff = true;
            if (ending == "write-failed")
            {
                fakeGateway.WriteFailure = new RibbonImportFailedException("Dataverse rejected it.");
            }
        });
        string[] options = ending switch
        {
            "whatif" => ["--whatif"],
            "declined" => [],
            "no-publish" => ["--yes", "--no-publish"],
            _ => ["--yes"],
        };
        PressOnOutputConsole.Install(console, lastLine, interrupt.Raise);

        var exitCode = await host.RunAsync(console, interrupt, ["ribbon", "import", "--input", WriteYaml(ExtendOnly()), .. options]);

        Expect.Equal(expectedExitCode, exitCode, $"REQ-18 ({ending}): the command ends as it would without the press. Output: <{console.Output}>");
        Expect.Equal(1, interrupt.PressesThatEndTheProcess, $"REQ-18 ({ending}): Ctrl+C at '{lastLine}' is left to end the process. Output: <{console.Output}>");
        Expect.Equal(0, interrupt.InterceptedPresses, $"REQ-18 ({ending}): it is not intercepted. Output: <{console.Output}>");
        Expect.True(!interrupt.Window.IsOpen, $"REQ-18 ({ending}): no window is left open. Output: <{console.Output}>");
    }

    // REQ-18: the window is open for exactly the write, the --solution step, the publish and the read-back (and between them), and closed for the preview's reads.
    // Code path: ImportRibbonCommand (ImportWindow opened by ApplyAsync, closed by PublishAsync) around RibbonImportService.ApplyAsync and PublishAsync.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task RibbonImport_HoldsTheInterruptWindowOpenFromTheWriteToTheReadBackButNotForThePreview()
    {
        using var console = new ConsoleHarness();
        var interrupt = new ManualInterruptSignal();
        var steps = new List<string>();
        var (host, gateway) = Create(fakeGateway =>
        {
            fakeGateway.LiveDiff = LiveDiffBasic();
            fakeGateway.EffectiveIncludesLiveDiff = true;
            fakeGateway.Membership = new SolutionEntityMembership(false, null);
            fakeGateway.OnRead = () => steps.Add($"read:{interrupt.Window.IsOpen}");
            fakeGateway.Effective = location =>
            {
                steps.Add($"effective:{interrupt.Window.IsOpen}");
                return Effective(location, liveDiffApplied: true);
            };
            fakeGateway.OnWriteStarted = _ => steps.Add($"write:{interrupt.Window.IsOpen}");
            fakeGateway.OnEnsureTableRibbonInSolution = () => steps.Add($"solution:{interrupt.Window.IsOpen}");
        });
        host.Client.OnPublishEntity = _ => steps.Add($"publish:{interrupt.Window.IsOpen}");

        var exitCode = await host.RunAsync(console, interrupt, "ribbon", "import", "--input", WriteYaml(ExtendOnly()), "--solution", "qadsolution", "--yes");

        Expect.Equal(0, exitCode, $"the import succeeds. Output: <{console.Output}>");
        Expect.Equal("read:False", steps[0], $"REQ-18: the preview's read runs outside the window, so Ctrl+C there ends the process. Steps: <{string.Join(", ", steps)}>.");
        Expect.True(steps.Where(step => step.StartsWith("effective:", StringComparison.Ordinal)).All(step => step == "effective:False"), $"REQ-18: so do the preview's effective ribbon reads. Steps: <{string.Join(", ", steps)}>.");
        Expect.Sequence(["write:True", "solution:True", "publish:True", "read:True"], steps.SkipWhile(step => !step.StartsWith("write:", StringComparison.Ordinal)).ToList(),
            "REQ-18: the write, the --solution step, the publish and the read-back all run inside the window.");
        Expect.Equal(1, gateway.Written.Count, "the write went through.");
        Expect.True(!interrupt.Window.IsOpen, "REQ-18: the window is closed once the import has succeeded.");
    }

    // REQ-18: a failed write is reset inside the window too, so a second Ctrl+C during the reset ends the process; the window is closed once the import has failed.
    // Code path: RibbonImportService.ApplyAsync (catch -> ResetUnpublishedLayerAsync) inside ImportRibbonCommand's window, closed by ApplyAsync's finally.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task RibbonImport_WhenTheWriteFails_HoldsTheWindowOpenForTheResetAndClosesIt()
    {
        using var console = new ConsoleHarness();
        var interrupt = new ManualInterruptSignal();
        var openAtWrite = new List<bool>();
        var (host, gateway) = Create(fakeGateway =>
        {
            fakeGateway.LiveDiff = LiveDiffBasic();
            fakeGateway.EffectiveIncludesLiveDiff = true;
            fakeGateway.FirstWriteFailure = new RibbonImportFailedException("rejected");
            fakeGateway.OnWriteStarted = _ => openAtWrite.Add(interrupt.Window.IsOpen);
        });

        var exitCode = await host.RunAsync(console, interrupt, "ribbon", "import", "--input", WriteYaml(ExtendOnly()), "--yes");

        Expect.Equal(1, exitCode, $"the failed import fails the command. Output: <{console.Output}>");
        Expect.Equal(2, gateway.WriteAttempts.Count, "the failed write is followed by the reset.");
        Expect.Sequence([true, true], openAtWrite, "REQ-18: the write and the reset both run inside the window.");
        Expect.True(!interrupt.Window.IsOpen, "REQ-18: the window is closed once the import has failed.");
    }

    // REQ-18: a read-back that finds the import ignored fails inside the window, and the window is closed afterwards.
    // Code path: RibbonImportService.PublishAsync (the read-back throws) inside ImportRibbonCommand's window, closed by PublishAsync's finally.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task RibbonImport_WhenTheReadBackFails_RunsItInsideTheWindowAndClosesIt()
    {
        using var console = new ConsoleHarness();
        var interrupt = new ManualInterruptSignal();
        var openAtRead = new List<bool>();
        var (host, _) = Create(fakeGateway =>
        {
            fakeGateway.LiveDiff = LiveDiffBasic();
            fakeGateway.EffectiveIncludesLiveDiff = true;
            fakeGateway.WritesAreIgnored = true;
            fakeGateway.OnRead = () => openAtRead.Add(interrupt.Window.IsOpen);
        });

        var exitCode = await host.RunAsync(console, interrupt, "ribbon", "import", "--input", WriteYaml(ExtendOnly()), "--yes");

        Expect.Equal(1, exitCode, $"an ignored import fails the command. Output: <{console.Output}>");
        Expect.Sequence([false, true], openAtRead, "REQ-18: the preview's read runs outside the window and the read-back inside it.");
        Expect.True(!interrupt.Window.IsOpen, "REQ-18: the window is closed when the read-back fails.");
    }

    // REQ-19 with REQ-18: Ctrl+C while the table is being made part of the --solution solution, after the write. The ribbon was written and is not rolled back; the output
    // says so and that the solution step was cancelled, not that it "failed (the error follows)", and the command ends with the "Cancelled" line and exit code 1.
    // Code path: CommandLineHost -> ImportRunner -> RibbonImportService.ApplyAsync (EnsureTableRibbonInSolutionAsync after WriteTableRibbonAsync).
    [Fact]
    [Trait("Requirement", "REQ-19")]
    public async Task RibbonImport_WhenCtrlCIsPressedDuringTheSolutionStep_SaysTheRibbonWasWrittenAndTheStepWasCancelledAndEndsCancelled()
    {
        using var console = new ConsoleHarness();
        var interrupt = new ManualInterruptSignal();
        var (host, gateway) = Create(fakeGateway =>
        {
            fakeGateway.LiveDiff = LiveDiffBasic();
            fakeGateway.EffectiveIncludesLiveDiff = true;
            fakeGateway.Membership = new SolutionEntityMembership(false, null);
            fakeGateway.OnEnsureTableRibbonInSolution = interrupt.Raise;
        });
        var exitCode = -1;

        var escaped = await Record.ExceptionAsync(async () => exitCode = await host.RunAsync(console, interrupt, "ribbon", "import", "--input", WriteYaml(ExtendOnly()), "--solution", "qadsolution", "--yes"));

        var output = System.Text.RegularExpressions.Regex.Replace(console.Output, @"\s+", " ");
        Expect.True(escaped is null, $"REQ-19: no exception escapes a cancelled command. Escaped: <{escaped?.GetType().Name}: {escaped?.Message}>. Output: <{console.Output}>");
        Expect.Equal(1, exitCode, $"REQ-19: a cancelled import fails the command (exit code 1). Output: <{console.Output}>");
        Expect.Contains("was written but not published, and not rolled back", output, $"REQ-19: the output says the ribbon was written and stays. Output: <{console.Output}>");
        Expect.Contains("qadsolution' was cancelled", output, $"REQ-19: and that the solution step was cancelled. Output: <{console.Output}>");
        Expect.True(!output.Contains("the error follows", StringComparison.Ordinal), $"REQ-19: a cancellation is not reported as a failed step. Output: <{console.Output}>");
        Expect.Contains("Cancelled", output, $"REQ-19: the command says it was cancelled. Output: <{console.Output}>");
        Expect.Equal(1, gateway.WriteAttempts.Count, $"REQ-19: the write worked, so it is not reset. Output: <{console.Output}>");
        PublishAssertions.NothingPublished(host.Client, "REQ-19: nothing is published.");
    }

    // ---- The plan names fragments by identity, not by merge key ----

    // REQ-14: a live diff that holds an in-place override of Assign (relabelled) and a moved copy of Assign has two different fragments with the merge key CustomAction:<Assign>.
    // A modify of Assign edits the moved copy (REQ-10, REQ-11), so a file holding only that modify changes the moved copy and (with --allow-removals) removes the in-place override;
    // the printed plan must tell the two lines apart by what they name, not only by their "*" and "- remove" prefixes, or the user can't tell which Assign fragment is going.
    // Code path: ImportRibbonCommand.PrintChanges printing RibbonPlanItem.Identity, which RibbonMergeEngine sets from RibbonFragment.Identity (the key, plus " (in place)" for the override).
    [Fact]
    [Trait("Requirement", "REQ-14")]
    public async Task RibbonImport_AModifyOfAControlWithAMovedCopyAndAnOverride_ChangesTheMovedCopyAndRemovesTheInPlaceOverrideOnDistinguishableLines()
    {
        var overrideOfAssign = new XElement("CustomAction", new XAttribute("Id", $"{Assign}.Override.CustomAction"), new XAttribute("Location", Assign), new XAttribute("Sequence", "33"),
            new XElement("CommandUIDefinition", ButtonOfAssign(button => button.SetAttributeValue("LabelText", "Reassign"))));
        var hideOfAssign = new XElement("HideCustomAction", new XAttribute("HideActionId", $"{Assign}.Hide"), new XAttribute("Location", Assign));
        var movedCopyOfAssign = new XElement("CustomAction", new XAttribute("Id", $"{Assign}.Moved.CustomAction"), new XAttribute("Location", SaveControlsLocation), new XAttribute("Sequence", "25"),
            new XElement("CommandUIDefinition", ButtonOfAssign(button => button.SetAttributeValue("Sequence", "25"))));
        var live = EmptyDiff();
        live.Element("CustomActions")!.Add(movedCopyOfAssign, overrideOfAssign, hideOfAssign);
        using var console = new ConsoleHarness();
        var (host, _) = Create(fakeGateway =>
        {
            fakeGateway.LiveDiff = live;
            EffectiveFollowsTheLiveDiff(fakeGateway);
        });
        var yaml = Definition(RibbonFixtures.Form(modify: [new RibbonElementChange { Id = Assign, Label = Label("Allocate") }]));

        var exitCode = await Run(host, console, yaml, "--whatif", "--allow-removals");

        Expect.Equal(0, exitCode, $"REQ-14: the preview should succeed. Output: <{console.Output}>");
        var lines = console.Output.Split('\n').Select(line => line.Trim()).ToList();
        var changedLines = lines.Where(line => line.StartsWith("* ", StringComparison.Ordinal) && line.Contains(Assign, StringComparison.Ordinal)).ToList();
        var removedLines = lines.Where(line => line.StartsWith("- remove ", StringComparison.Ordinal) && line.Contains(Assign, StringComparison.Ordinal) && !line.Contains("HideCustomAction", StringComparison.Ordinal)).ToList();
        Expect.Equal(1, changedLines.Count, $"REQ-14: the changed moved copy of Assign should be one '*' line. Output: <{console.Output}>");
        Expect.Equal(1, removedLines.Count, $"REQ-14: the removed in-place override of Assign should be one '- remove' line. Output: <{console.Output}>");

        // What each line names: the line without its action marker and without the annotations the command adds after it (the owner, the "live, not in the file" note).
        var changedName = changedLines[0]["* ".Length..].Replace($" (modify {Assign})", "", StringComparison.Ordinal).Trim();
        var removedName = removedLines[0]["- remove ".Length..].Replace(" (live, not in the file)", "", StringComparison.Ordinal).Trim();
        Expect.True(changedName != removedName,
            $"REQ-14: the changed fragment (the moved copy) and the removed one (the in-place override) are different fragments of Assign, so the two lines must name them differently. Both name <{changedName}>.");
    }

    private static XElement ButtonOfAssign(Action<XElement> change)
    {
        var copy = new XElement(Effective().FindControl(Assign)!.Value.Control.Element);
        copy.SetAttributeValue("SolutionUniqueName", null);
        change(copy);
        return copy;
    }

    // ---- A malformed import job read after the import was sent ----

    // The import was sent but the read of its job's data comes back malformed: the outcome is unknown. The command reports a failure (exit code 1) with the documented warning that
    // nothing was published, and no raw JsonException, FormatException or InvalidDataException escapes. Through the real gateway over FakeDataverseClient.
    // Code path: RibbonSolutionGateway.WriteTableRibbonAsync -> RibbonImportService.ApplyAsync (catch) -> ImportRunner.TryReport / ImportRibbonCommand.FormatDomainException.
    [Theory]
    [Trait("Requirement", "REQ-18")]
    [InlineData("json")]
    [InlineData("format")]
    [InlineData("invalid data")]
    public async Task RibbonImport_WhenTheImportJobDataCannotBeParsedAfterTheImportWasSent_FailsWithAClearMessageAndPublishesNothing(string kind)
    {
        using var console = new ConsoleHarness();
        var client = ClientServingTheFixtureTable();
        var jobDataReads = 0;
        client.ImportJobData = _ => ++jobDataReads == 1
            ? throw (kind switch
            {
                "json" => new System.Text.Json.JsonException("'<' is an invalid start of a value."),
                "format" => new FormatException("The job data could not be parsed."),
                _ => new InvalidDataException("The job data is not the expected XML."),
            })
            : Text("jobdata_success.xml");
        client.ImportJobStatusOf = _ => new ImportJobStatus(DateTimeOffset.UtcNow);
        var host = new RibbonCliHost { Client = client };
        var exitCode = -1;

        var escaped = await Record.ExceptionAsync(async () => exitCode = await Run(host, console, ExtendOnly(), "--yes"));

        Expect.True(escaped is null, $"REQ-18 ({kind}): no raw exception may escape the command. Escaped: <{escaped?.GetType().Name}: {escaped?.Message}>.");
        var output = System.Text.RegularExpressions.Regex.Replace(console.Output, @"\s+", " ");
        Expect.Equal(1, exitCode, $"REQ-18 ({kind}): an import that can't be confirmed fails the command. Output: <{console.Output}>");
        Expect.Contains("Nothing was published", output, $"REQ-18 ({kind}): the documented warning says nothing was published and what became of the unpublished layer. Output: <{console.Output}>");
        PublishAssertions.NothingPublished(client, $"REQ-18 ({kind}): nothing is published after an unconfirmed import.");
    }
}
