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

    private static RibbonDefinition ExtendOnly() => Definition(Form(buttons: [new RibbonButton { Id = Extend, Label = Label("Extend"), After = SaveAndClose, Command = Js("TnExample.extend", "tn_/scripts/tn_example.js", Crm("PrimaryControl")) }]));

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
        Expect.True(CustomActions(gateway.Written[0].Diff).Any(action => Attr(action, "Id") == Extend + ".CustomAction"), "REQ-13: and holds the new button.");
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
            buttons: [new RibbonButton { Id = Extend, Label = Labels((1033, "Extend"), (1036, "Prolonger")), After = SaveAndClose, Command = Js("TnExample.extend", "tn_/scripts/tn_example.js", Crm("PrimaryControl")) }],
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
        Expect.True(CustomActions(gateway.Written.Single().Diff).Any(action => Attr(action, "Id") == "tn.tn_example.Form.Sample.CustomAction"), "REQ-15: the live Sample button is still in what was written.");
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
        Expect.True(CustomActions(written).All(action => Attr(action, "Id") != "tn.tn_example.Form.Sample.CustomAction"), "REQ-14: the unclaimed Sample button should be removed from what is written.");
        Expect.True(CustomActions(written).Any(action => Attr(action, "Id") == Extend + ".CustomAction"), "REQ-14: the new button is written.");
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
            buttons: [new RibbonButton { Id = Extend, Label = Label("Extend"), After = "Mscrm.Nonexistent", Command = Js("TnExample.extend", "tn_/scripts/tn_example.js", Crm("PrimaryControl")) }],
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
}
