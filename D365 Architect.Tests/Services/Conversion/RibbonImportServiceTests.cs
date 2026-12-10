using System.Xml.Linq;
using D365Architect.Infrastructure;
using D365Architect.Services.Conversion;
using D365Architect.Services.Conversion.Models;
using D365Architect.Services.Dataverse;
using D365Architect.Tests.TestSupport;
using Xunit;
using static D365Architect.Tests.TestSupport.RibbonFixtures;

namespace D365Architect.Tests.Services.Conversion;

/// <summary>
/// <see cref="RibbonImportService"/> (<c>docs/ribbon-design.md</c>, "Merge algorithm", "Table diff (write)", "--solution membership"), with the real
/// <see cref="RibbonDiffMerger"/> over <see cref="FakeRibbonSolutionGateway"/> (the table's live diff and the effective ribbons) and <see cref="FakeDataverseClient"/> (publish):
/// preview reads the diff once and only the ribbons the file names, merges, and checks the <c>--solution</c> membership before anything is written (REQ-15, REQ-19);
/// apply writes the merged diff once (REQ-18); publish publishes the table and reads it back to catch an import Dataverse accepted but ignored (REQ-18).
/// </summary>
[Trait("Feature", "ribbons")]
public sealed class RibbonImportServiceTests
{
    private const string Extend = "tn.tn_example.Form.Extend";

    private static readonly RibbonImportOptions NoSolution = new(null, false);

    private static (RibbonImportService Service, FakeRibbonSolutionGateway Gateway, FakeDataverseClient Client) Create(Action<FakeRibbonSolutionGateway>? configure = null)
    {
        var gateway = new FakeRibbonSolutionGateway();
        configure?.Invoke(gateway);
        var client = new FakeDataverseClient();
        return (new RibbonImportService(gateway, new RibbonDiffMerger(), client, new RecordingRibbonWarningReporter()), gateway, client);
    }

    private static RibbonDefinition ExtendOnly(string label = "Extend") => Definition(Form(buttons: [new RibbonButton { Id = Extend, Label = Label(label), After = SaveAndClose, Command = JavaScriptCommand("TnExample.extend", "tn_/scripts/tn_example.js", Crm("PrimaryControl")) }]));

    private static Task<RibbonImportPreview> Preview(RibbonImportService service, RibbonDefinition yaml, RibbonImportOptions? options = null) =>
        service.PreviewAsync(EnvironmentUrl, "token", yaml, options ?? NoSolution, CancellationToken.None);

    // ---- Preview ----

    // REQ-15: preview merges the YAML into the table's live diff: one read of the table, the live diff in the preview, the merge's plan and merged diff in it.
    [Fact]
    [Trait("Requirement", "REQ-15")]
    public async Task PreviewAsync_ReadsTheLiveDiffOnceAndMergesTheYamlIntoIt()
    {
        var (service, gateway, _) = Create(fakeGateway => { fakeGateway.LiveDiff = LiveDiffBasic(); fakeGateway.EffectiveIncludesLiveDiff = true; });

        var preview = await Preview(service, ExtendOnly());

        Expect.True(gateway.ReadCalls.Count == 1 && gateway.ReadCalls[0] == Table, $"REQ-15: one read of the table's own diff, through the gateway's temporary solution. Reads: <{gateway.ReadCalls.Count}>.");
        Expect.True(Equivalent(preview.Live.RibbonDiffXml, LiveDiffBasic()), "REQ-15: the preview carries the live diff it merged into.");
        Expect.True(preview.Merge.Errors.Count == 0, $"REQ-15: no errors expected. Errors: <{Describe(preview.Merge.Errors)}>.");
        Expect.True(preview.Merge.HasChanges, "REQ-15: a new button is a change.");
        Expect.True(CustomActions(preview.Merge.MergedDiff).Any(action => AttributeOf(action, "Id") == Extend + ".CustomAction") && CustomActions(preview.Merge.MergedDiff).Any(action => AttributeOf(action, "Id") == "tn.tn_example.Form.Sample.CustomAction"), "REQ-15: the merged diff holds the new button and the live one the YAML didn't mention.");
    }

    // Only the ribbons the file names are read (RetrieveEntityRibbon is slow).
    [Fact]
    [Trait("Requirement", "REQ-1")]
    public async Task PreviewAsync_ReadsTheEffectiveRibbonOfEachRibbonTheFileNamesAndNoOther()
    {
        var (service, gateway, _) = Create();

        await Preview(service, ExtendOnly());

        Expect.Sequence([(Table, RibbonLocations.Form)], gateway.EffectiveCalls, "REQ-1: a file that names only the form ribbon reads only the form's effective ribbon.");
    }

    [Fact]
    [Trait("Requirement", "REQ-1")]
    public async Task PreviewAsync_AFileNamingTwoRibbons_ReadsBothEffectiveRibbons()
    {
        var (service, gateway, _) = Create();
        var yaml = Definition(Form(hide: [Deactivate]), new RibbonLocationDefinition { Ribbon = RibbonLocations.HomeGrid });

        await Preview(service, yaml);

        Expect.Sequence([RibbonLocations.Form, RibbonLocations.HomeGrid], gateway.EffectiveCalls.Select(call => call.Location).OrderBy(location => location, StringComparer.Ordinal).ToList(), "REQ-1: both ribbons the file names are read.");
    }

    // REQ-9 (decision 3): a command defined inline under an id of its own can override a command controls on any ribbon use, as a top-level one can, so all three
    // effective ribbons are read for the shared command warning, though the file names only the form ribbon. An inline command under the generated id doesn't need them.
    // Code path: RibbonImportService.EffectiveRibbonsNeeded.
    [Theory]
    [Trait("Requirement", "REQ-9")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PreviewAsync_AnInlineCommandWithAnIdOfItsOwn_ReadsAllThreeEffectiveRibbons(bool commandHasAnId)
    {
        var (service, gateway, _) = Create();
        var command = new RibbonCommand { Id = commandHasAnId ? "Mscrm.SavePrimary" : null, Function = "TnExample.save", Library = "tn_/scripts/tn_example.js" };
        var yaml = Definition(Form(modify: [new RibbonElementChange { Id = Assign, Command = command }]));

        await Preview(service, yaml);

        var expected = commandHasAnId ? RibbonLocations.Names.Order(StringComparer.Ordinal).ToList() : [RibbonLocations.Form];
        Expect.Sequence(expected, gateway.EffectiveCalls.Select(call => call.Location).Order(StringComparer.Ordinal).ToList(),
            commandHasAnId ? "REQ-9: an inline command with its own id reads every ribbon's effective ribbon." : "REQ-1: an inline command under the generated id reads only the ribbons the file names.");
    }

    // REQ-17: the merge's errors are carried in the preview (they block the import); nothing is written by a preview.
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public async Task PreviewAsync_AFileWithAnError_CarriesTheErrorAndWritesNothing()
    {
        var (service, gateway, client) = Create();
        var yaml = Definition(Form(hide: ["Mscrm.Form.tn_example.Nonexistent"]));

        var preview = await Preview(service, yaml);

        Expect.True(preview.Merge.Errors.Any(error => error.Message.Contains("Mscrm.Form.tn_example.Nonexistent", StringComparison.Ordinal)), $"REQ-17: the preview should carry the merge's errors. Errors: <{Describe(preview.Merge.Errors)}>.");
        Expect.True(gateway.Written.Count == 0 && client.PublishEntityCalls.Count == 0, "a preview never writes or publishes.");
    }

    // The options travel with the preview, for apply's --solution step.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task PreviewAsync_KeepsTheOptionsOnThePreview()
    {
        var (service, _, _) = Create();

        var preview = await Preview(service, ExtendOnly(), new RibbonImportOptions("qadsolution", AllowRemovals: false));

        Expect.Equal("qadsolution", preview.Options.SolutionUniqueName ?? "<null>", "REQ-18: the options are kept on the preview.");
    }

    // REQ-14: --allow-removals reaches the merge.
    [Fact]
    [Trait("Requirement", "REQ-14")]
    public async Task PreviewAsync_WithAllowRemovals_PlansTheRemovalOfUnclaimedLiveFragments()
    {
        var (service, _, _) = Create(fakeGateway => { fakeGateway.LiveDiff = LiveDiffBasic(); fakeGateway.EffectiveIncludesLiveDiff = true; });

        var preview = await Preview(service, ExtendOnly(), new RibbonImportOptions(null, AllowRemovals: true));

        Expect.True(preview.Merge.Plan.Any(item => item.Action == RibbonPlanAction.Remove), "REQ-14: --allow-removals should turn the unclaimed live fragments into removals.");
    }

    // ---- A file with only top-level commands: and/or rules: (no ribbons:) ----

    // An override of Mscrm.AddConnectionForm (used by the Add connection split button and its menu item on the form ribbon) whose enable rule is defined nowhere.
    private static RibbonDefinition CommandsOnlyOverridingTheSharedCommand(params RibbonRule[] enableRules) => new()
    {
        Table = Table,
        Commands = [new RibbonCommand { Id = "Mscrm.AddConnectionForm", Function = "TnExample.addConnection", Library = "tn_/scripts/tn_example.js", Parameters = [Crm("PrimaryControl")], EnableRules = enableRules.Length == 0 ? null : enableRules }],
    };

    // REQ-9 (decision 3): overriding a shared command warns, listing the other controls that use it, whether or not the file has a `ribbons:` list. Without one the effective
    // ribbons are still needed to know who shares the command.
    // Code path: RibbonImportService.PreviewAsync (the effective ribbons are read only for the ribbons the file lists) and RibbonDiffBuilder.hasEffectiveScope.
    [Fact]
    [Trait("Requirement", "REQ-9")]
    public async Task PreviewAsync_AFileWithOnlyACommandOverride_StillWarnsAboutTheControlsSharingTheCommand()
    {
        var (service, _, _) = Create();

        var preview = await Preview(service, CommandsOnlyOverridingTheSharedCommand());

        var warning = preview.Merge.Warnings.FirstOrDefault(text => text.Contains("Mscrm.AddConnectionForm", StringComparison.Ordinal));
        Expect.True(warning is not null, $"REQ-9: a commands-only file that overrides a shared command should warn. Warnings: <{string.Join(" | ", preview.Merge.Warnings)}>. Errors: <{Describe(preview.Merge.Errors)}>.");
        Expect.Contains("Mscrm.Form.tn_example.AddConnectionNew", warning, "REQ-9: the warning lists the menu item that uses the command.");
    }

    // REQ-17 error 13: "Rule `ref` not found", for a file with no `ribbons:` list as for any other.
    // Code path: RibbonDiffBuilder.ResolvePendingReferences, which has no verdict (so no error) when no effective ribbon was read.
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public async Task PreviewAsync_AFileWithOnlyACommandWhoseRuleRefDoesNotExist_IsRefusedWithAnErrorNamingTheRule()
    {
        var (service, _, _) = Create();

        var preview = await Preview(service, CommandsOnlyOverridingTheSharedCommand(new RibbonRule { Ref = "tn.does.not.Exist" }));

        var error = preview.Merge.Errors.FirstOrDefault(candidate => candidate.Message.Contains("tn.does.not.Exist", StringComparison.Ordinal));
        Expect.True(error is not null, $"REQ-17 (13): the unknown rule should be refused. Errors: <{Describe(preview.Merge.Errors)}>.");
        Expect.Contains("not found", error!.Message, "REQ-17 (13): the error says the rule was not found.");
    }

    // The same for a file with only table-level rules: overriding a rule that commands share warns, listing what uses it.
    [Fact]
    [Trait("Requirement", "REQ-9")]
    public async Task PreviewAsync_AFileWithOnlyARuleOverride_StillWarnsAboutTheCommandsSharingTheRule()
    {
        var (service, _, _) = Create();
        var yaml = new RibbonDefinition
        {
            Table = Table,
            Rules = new RibbonRuleDefinitions { Enable = [new RibbonRule { Id = "Mscrm.FormStateExistingOrReadOnlyOrDisabled", FormState = "Existing" }] },
        };

        var preview = await Preview(service, yaml);

        Expect.True(preview.Merge.Warnings.Any(text => text.Contains("Mscrm.FormStateExistingOrReadOnlyOrDisabled", StringComparison.Ordinal)), $"REQ-9: a rules-only file that overrides a shared rule should warn. Warnings: <{string.Join(" | ", preview.Merge.Warnings)}>. Errors: <{Describe(preview.Merge.Errors)}>.");
    }

    // ---- --solution membership (REQ-19, decision 1) ----

    [Fact]
    [Trait("Requirement", "REQ-19")]
    public async Task PreviewAsync_WithASolution_ChecksTheTablesMembershipDuringPreview()
    {
        var (service, gateway, _) = Create();

        await Preview(service, ExtendOnly(), new RibbonImportOptions("qadsolution", false));

        Expect.Sequence([(Table, "qadsolution")], gateway.MembershipCalls, "REQ-19: membership is checked in preview, so a refusal happens before anything is written.");
    }

    [Fact]
    [Trait("Requirement", "REQ-19")]
    public async Task PreviewAsync_WithoutASolution_DoesNotCheckMembership()
    {
        var (service, gateway, _) = Create();

        await Preview(service, ExtendOnly());

        Expect.True(gateway.MembershipCalls.Count == 0, "REQ-19: without --solution there is nothing to check.");
    }

    // REQ-17 error 28: the table is in the solution as a shell (behaviour 2), which is untested live, so it is refused.
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public async Task PreviewAsync_ATableInTheSolutionAsAShell_IsRefusedWithAnError()
    {
        var (service, _, _) = Create(fakeGateway => fakeGateway.Membership = new SolutionEntityMembership(true, 2));

        var preview = await Preview(service, ExtendOnly(), new RibbonImportOptions("qadsolution", false));

        Expect.True(preview.Merge.Errors.Any(error => error.Message.Contains("shell", StringComparison.OrdinalIgnoreCase) || error.Message.Contains("behaviour 2", StringComparison.OrdinalIgnoreCase)), $"REQ-17 (error 28): a table in the solution as a shell should be an error. Errors: <{Describe(preview.Merge.Errors)}>.");
    }

    // ---- Apply ----

    // REQ-18: apply writes the merged diff once, as the table's whole unmanaged diff.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task ApplyAsync_WritesTheMergedDiffOnceThroughTheGateway()
    {
        var (service, gateway, _) = Create();
        var preview = await Preview(service, ExtendOnly());

        await service.ApplyAsync(EnvironmentUrl, "token", preview, CancellationToken.None);

        var written = gateway.Written.Single();
        Expect.Equal(Table, written.Table, "REQ-18: the table.");
        Expect.True(Equivalent(written.Diff, preview.Merge.MergedDiff), "REQ-18: the merged diff the preview showed is what is written.");
    }

    // Apply doesn't publish: that is its separate step, as for forms (--no-publish skips only it).
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task ApplyAsync_DoesNotPublish()
    {
        var (service, _, client) = Create();
        var preview = await Preview(service, ExtendOnly());

        await service.ApplyAsync(EnvironmentUrl, "token", preview, CancellationToken.None);

        PublishAssertions.NothingPublished(client, "REQ-18: apply writes only; publishing is PublishAsync.");
    }

    // REQ-19, decision 1: the table absent from the solution is added after the write.
    [Fact]
    [Trait("Requirement", "REQ-19")]
    public async Task ApplyAsync_ATableAbsentFromTheSolution_IsAddedToItAfterTheWrite()
    {
        var (service, gateway, _) = Create(fakeGateway => fakeGateway.Membership = new SolutionEntityMembership(false, null));
        var preview = await Preview(service, ExtendOnly(), new RibbonImportOptions("qadsolution", false));

        await service.ApplyAsync(EnvironmentUrl, "token", preview, CancellationToken.None);

        Expect.Sequence([(Table, "qadsolution")], gateway.EnsureCalls, "REQ-19: the table is added to the named solution.");
        Expect.Equal(1, gateway.Written.Count, "REQ-19: and the ribbon is written.");
    }

    // Behaviour 0, 1 or null: the ribbon already travels with the solution, so nothing more is done.
    [Theory]
    [Trait("Requirement", "REQ-19")]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(null)]
    public async Task ApplyAsync_ATableAlreadyInTheSolution_IsNotAddedAgain(int? behaviour)
    {
        var (service, gateway, _) = Create(fakeGateway => fakeGateway.Membership = new SolutionEntityMembership(true, behaviour));
        var preview = await Preview(service, ExtendOnly(), new RibbonImportOptions("qadsolution", false));

        await service.ApplyAsync(EnvironmentUrl, "token", preview, CancellationToken.None);

        Expect.True(gateway.EnsureCalls.Count == 0, $"REQ-19: a table already in the solution (behaviour {behaviour?.ToString() ?? "null"}) needs no further step. Live, the ribbon travels with it.");
        Expect.Equal(1, gateway.Written.Count, "REQ-19: the ribbon is still written.");
    }

    // A failed write is not followed by the membership step: nothing is added to a solution for an import that didn't happen.
    [Fact]
    [Trait("Requirement", "REQ-19")]
    public async Task ApplyAsync_WhenTheWriteFails_DoesNotAddTheTableToTheSolution()
    {
        var (service, gateway, _) = Create(fakeGateway => { fakeGateway.Membership = new SolutionEntityMembership(false, null); fakeGateway.WriteFailure = new RibbonImportFailedException("broken reference"); });
        var preview = await Preview(service, ExtendOnly(), new RibbonImportOptions("qadsolution", false));

        await Assert.ThrowsAsync<RibbonImportFailedException>(() => service.ApplyAsync(EnvironmentUrl, "token", preview, CancellationToken.None));

        Expect.True(gateway.EnsureCalls.Count == 0, "REQ-19: the solution is untouched after a failed import.");
    }

    // ---- Rollback after a failed or unconfirmed write ("Table diff (write)") ----

    private static (RibbonImportService Service, FakeRibbonSolutionGateway Gateway, FakeDataverseClient Client, RecordingRibbonWarningReporter Warnings) CreateRecordingWarnings(Action<FakeRibbonSolutionGateway> configure)
    {
        var gateway = new FakeRibbonSolutionGateway { LiveDiff = LiveDiffBasic(), EffectiveIncludesLiveDiff = true };
        configure(gateway);
        var client = new FakeDataverseClient();
        var warnings = new RecordingRibbonWarningReporter();
        return (new RibbonImportService(gateway, new RibbonDiffMerger(), client, warnings), gateway, client, warnings);
    }

    private static Exception FailureOfKind(string kind) => kind switch
    {
        "rejected" => new RibbonImportFailedException("Dataverse did not apply the ribbon import: broken reference"),
        "timeout" => new TimeoutException("Dataverse didn't answer POST /api/data/v9.2/ImportSolution within 600 seconds."),
        "status check" => new HttpRequestException("Dataverse request failed (503 ServiceUnavailable): try again"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    private static string DescribeWarnings(RecordingRibbonWarningReporter warnings) => string.Join(" | ", warnings.Warnings);

    // After a failed write the unpublished layer may hold part of the change, so the diff the table had before (Live.RibbonDiffXml) is imported again.
    // This holds for a rejected import, a timeout and a failed status check; the original error is what is thrown, and nothing is published.
    [Theory]
    [InlineData("rejected")]
    [InlineData("timeout")]
    [InlineData("status check")]
    [Trait("Requirement", "REQ-18")]
    public async Task ApplyAsync_WhenTheWriteFails_ResetsTheUnpublishedLayerToThePreImportDiffAndRethrowsTheOriginalError(string kind)
    {
        var failure = FailureOfKind(kind);
        var (service, gateway, client, warnings) = CreateRecordingWarnings(fake => fake.FirstWriteFailure = failure);
        var preview = await Preview(service, ExtendOnly());

        var thrown = await Assert.ThrowsAnyAsync<Exception>(() => service.ApplyAsync(EnvironmentUrl, "token", preview, CancellationToken.None));

        Expect.True(ReferenceEquals(failure, thrown), $"REQ-18 ({kind}): the original error must be what is reported. Thrown: <{thrown.GetType().Name}: {thrown.Message}>.");
        Expect.Equal(2, gateway.WriteAttempts.Count, $"REQ-18 ({kind}): the failed write should be followed by one reset write. Warnings: <{DescribeWarnings(warnings)}>.");
        Expect.True(XNode.DeepEquals(gateway.WriteAttempts[1].Diff, preview.Live.RibbonDiffXml), $"REQ-18 ({kind}): the reset writes exactly the diff the table had before the import.");
        Expect.True(gateway.WriteAttempts[1].Succeeded, $"REQ-18 ({kind}): the reset write is applied.");
        Expect.True(gateway.WriteAttempts[1].ImportJobId != gateway.WriteAttempts[0].ImportJobId, $"REQ-18 ({kind}): the reset is a new import job.");
        Expect.True(warnings.Warnings.Any(warning => warning.Contains("reset", StringComparison.Ordinal)), $"REQ-18 ({kind}): the user is told the layer was reset. Warnings: <{DescribeWarnings(warnings)}>.");
        PublishAssertions.NothingPublished(client, $"REQ-18 ({kind}): nothing is published after a failed write.");
    }

    // A timeout or a failed status check leaves the import possibly still running on the server, so its job is checked (by the id the write was given) before the reset.
    // A rejected import has finished (its job was read), so it needs no wait.
    [Theory]
    [InlineData("rejected", false)]
    [InlineData("timeout", true)]
    [InlineData("status check", true)]
    [Trait("Requirement", "REQ-18")]
    public async Task ApplyAsync_WhenTheOutcomeIsUnknown_WaitsForTheImportJobBeforeTheReset(string kind, bool expectWait)
    {
        var (service, gateway, _, _) = CreateRecordingWarnings(fake => fake.FirstWriteFailure = FailureOfKind(kind));
        var preview = await Preview(service, ExtendOnly());

        await Assert.ThrowsAnyAsync<Exception>(() => service.ApplyAsync(EnvironmentUrl, "token", preview, CancellationToken.None));

        if (expectWait)
        {
            var wait = Assert.Single(gateway.ImportJobWaits);
            Expect.Equal(gateway.WriteAttempts[0].ImportJobId, wait.ImportJobId, $"REQ-18 ({kind}): the job checked is the one the failed write was started with.");
            Expect.True(wait.MaximumWait > TimeSpan.Zero, $"REQ-18 ({kind}): the wait is bounded, and not zero.");
        }
        else
        {
            Expect.Empty(gateway.ImportJobWaits, $"REQ-18 ({kind}): a rejected import has finished; no wait is needed.");
        }
    }

    // When the job can't be confirmed finished, a reset could race the import still running: nothing more is written, and the user is told how to check.
    [Theory]
    [InlineData("timeout")]
    [InlineData("status check")]
    [Trait("Requirement", "REQ-18")]
    public async Task ApplyAsync_WhenTheImportJobNeverFinishes_DoesNotResetAndWarnsToCheckBeforePublishing(string kind)
    {
        var failure = FailureOfKind(kind);
        var (service, gateway, client, warnings) = CreateRecordingWarnings(fake => { fake.FirstWriteFailure = failure; fake.ImportJobFinishes = false; });
        var preview = await Preview(service, ExtendOnly());

        var thrown = await Assert.ThrowsAnyAsync<Exception>(() => service.ApplyAsync(EnvironmentUrl, "token", preview, CancellationToken.None));

        Expect.True(ReferenceEquals(failure, thrown), $"REQ-18 ({kind}): the original error must be what is reported. Thrown: <{thrown.GetType().Name}: {thrown.Message}>.");
        Expect.Equal(1, gateway.WriteAttempts.Count, $"REQ-18 ({kind}): no reset while the import may still be running.");
        var warning = warnings.Warnings.SingleOrDefault(text => text.Contains("unpublished ribbon layer", StringComparison.Ordinal)) ?? "";
        Expect.Contains("ribbon export", warning, $"REQ-18 ({kind}): the warning says how to check. Warnings: <{DescribeWarnings(warnings)}>.");
        Expect.Contains("ribbon import", warning, $"REQ-18 ({kind}): and how to put it right. Warnings: <{DescribeWarnings(warnings)}>.");
        Expect.Contains("publish", warning, $"REQ-18 ({kind}): before publishing anything. Warnings: <{DescribeWarnings(warnings)}>.");
        PublishAssertions.NothingPublished(client, $"REQ-18 ({kind}): nothing is published.");
    }

    // Ctrl+C while the write is in flight: the caller's token is cancelled once the write has started, so the reset runs (and waits for the job) on a token of
    // its own, which is bounded but not cancelled, and the cancellation is still what is thrown.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task ApplyAsync_WhenCancelled_StillResetsOnATokenOfItsOwnAndRethrowsTheCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        var (service, gateway, client, warnings) = CreateRecordingWarnings(fake => fake.OnWriteStarted = attempt =>
        {
            if (attempt == 1)
            {
                cancellation.Cancel();
            }
        });
        var preview = await Preview(service, ExtendOnly());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ApplyAsync(EnvironmentUrl, "token", preview, cancellation.Token));

        Expect.Equal(2, gateway.WriteAttempts.Count, $"REQ-18: the cancelled write should be followed by a reset. Warnings: <{DescribeWarnings(warnings)}>.");
        var reset = gateway.WriteAttempts[1];
        Expect.True(!reset.TokenWasCancelled && reset.Succeeded, "REQ-18: the reset runs on a token that isn't cancelled.");
        Expect.True(reset.TokenCanBeCancelled, "REQ-18: the reset's token is bounded by a time limit.");
        Expect.True(XNode.DeepEquals(reset.Diff, preview.Live.RibbonDiffXml), "REQ-18: the reset writes exactly the pre-import diff.");
        Expect.Equal(1, gateway.ImportJobWaits.Count, $"REQ-18: the cancelled import may still be running on the server, so its job is waited for once before the reset. Warnings: <{DescribeWarnings(warnings)}>.");
        Expect.True(gateway.ImportJobWaits.All(wait => !wait.TokenWasCancelled), "REQ-18: the wait for the cancelled import's job isn't cancelled either.");
        PublishAssertions.NothingPublished(client, "REQ-18: nothing is published after a cancelled write.");
    }

    // REQ-18: a cancellation before the import is sent (a token already cancelled when ApplyAsync begins) writes nothing, so there is nothing to reset: no write, no wait for an
    // import job that was never started, and no warning that the layer may still change. The cancellation is what is thrown.
    // Code path: RibbonImportService.ApplyAsync (before WriteTableRibbonAsync).
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task ApplyAsync_WhenCancelledBeforeTheImportIsSent_WritesNothingResetsNothingAndRethrowsTheCancellation()
    {
        var (service, gateway, client, warnings) = CreateRecordingWarnings(_ => { });
        var preview = await Preview(service, ExtendOnly());
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ApplyAsync(EnvironmentUrl, "token", preview, cancellation.Token));

        Expect.Empty(gateway.WriteAttempts, $"REQ-18: nothing is sent once the token is cancelled, so there is nothing to reset. Warnings: <{DescribeWarnings(warnings)}>.");
        Expect.Empty(gateway.ImportJobWaits, "REQ-18: no import job was started, so none is waited for.");
        Expect.Empty(warnings.Warnings, $"REQ-18: nothing was written, so there is no warning about the unpublished layer. Warnings: <{DescribeWarnings(warnings)}>.");
        PublishAssertions.NothingPublished(client, "REQ-18: nothing is published.");
    }

    // REQ-18: Ctrl+C while the gateway builds the import package, after ApplyAsync's own check: the gateway sees the cancellation before sending anything and says so
    // (RibbonImportNotSentException). Nothing was sent, so as for a cancellation before the write there is no reset, no wait for an import job that was never started and
    // no warning that the layer may still change; the cancellation is what is thrown. (How the gateway decides is in RibbonSolutionGatewayTests.)
    // Code path: RibbonImportService.ApplyAsync (the catch around WriteTableRibbonAsync lets RibbonImportNotSentException through).
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task ApplyAsync_WhenTheGatewayReportsTheImportWasNotSent_ResetsNothingWaitsForNoJobAndRethrowsTheCancellation()
    {
        var notSent = new RibbonImportNotSentException(new CancellationToken(canceled: true));
        var (service, gateway, client, warnings) = CreateRecordingWarnings(fake => fake.FirstWriteFailure = notSent);
        var preview = await Preview(service, ExtendOnly());

        var thrown = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ApplyAsync(EnvironmentUrl, "token", preview, CancellationToken.None));

        Expect.True(ReferenceEquals(notSent, thrown), $"REQ-18: the cancellation is what is thrown. Thrown: <{thrown.GetType().Name}: {thrown.Message}>.");
        Expect.Equal(1, gateway.WriteAttempts.Count, $"REQ-18: nothing was sent, so there is no reset write. Warnings: <{DescribeWarnings(warnings)}>.");
        Expect.Empty(gateway.ImportJobWaits, "REQ-18: no import job was started, so none is waited for.");
        Expect.Empty(warnings.Warnings, $"REQ-18: nothing was written, so there is no warning about the unpublished layer. Warnings: <{DescribeWarnings(warnings)}>.");
        PublishAssertions.NothingPublished(client, "REQ-18: nothing is published.");
    }

    // REQ-18: when the import's job can't be confirmed finished, the temporary solution the import creates may be left behind (it is deleted when the write ends, and
    // the import may create it again after that), so the warning names it for the user to delete if it remains.
    // Code path: RibbonImportService.ResetUnpublishedLayerAsync (the wait gave up).
    [Theory]
    [InlineData("timeout")]
    [InlineData("status check")]
    [Trait("Requirement", "REQ-18")]
    public async Task ApplyAsync_WhenTheImportJobNeverFinishes_NamesTheTemporarySolutionInTheWarning(string kind)
    {
        var (service, _, _, warnings) = CreateRecordingWarnings(fake => { fake.FirstWriteFailure = FailureOfKind(kind); fake.ImportJobFinishes = false; });
        var preview = await Preview(service, ExtendOnly());
        var temporarySolution = SolutionUniqueNameOf(preview.Live.ExportedSolutionZip);

        await Assert.ThrowsAnyAsync<Exception>(() => service.ApplyAsync(EnvironmentUrl, "token", preview, CancellationToken.None));

        var warning = warnings.Warnings.SingleOrDefault(text => text.Contains("unpublished ribbon layer", StringComparison.Ordinal)) ?? "";
        Expect.Contains(temporarySolution, warning, $"REQ-18 ({kind}): the warning names the temporary solution the import may leave behind. Warnings: <{DescribeWarnings(warnings)}>.");
    }

    // REQ-18: Ctrl+C while publishing: the ribbon was written (the "Imported" line says so), but whether the publish went through is unknown, and nothing is rolled
    // back. The user is told so, as when a --solution step fails after the write, and the cancellation is what is thrown.
    // Code path: RibbonImportService.PublishAsync.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task PublishAsync_WhenCancelled_WarnsThatTheRibbonWasWrittenButMayNotBePublished()
    {
        var (service, _, client, warnings) = CreateRecordingWarnings(_ => { });
        var preview = await Preview(service, ExtendOnly());
        await service.ApplyAsync(EnvironmentUrl, "token", preview, CancellationToken.None);
        using var cancellation = new CancellationTokenSource();
        client.OnPublishEntity = _ => cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.PublishAsync(EnvironmentUrl, "token", preview, cancellation.Token));

        var warning = warnings.Warnings.SingleOrDefault(text => text.Contains("may not be published", StringComparison.Ordinal)) ?? "";
        Expect.Contains("was written", warning, $"REQ-18: the warning says the ribbon was written. Warnings: <{DescribeWarnings(warnings)}>.");
        Expect.Contains(Table, warning, $"REQ-18: and names the table to publish. Warnings: <{DescribeWarnings(warnings)}>.");
    }

    // A reset that fails too doesn't replace the original error: it is an extra warning.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task ApplyAsync_WhenTheResetFailsToo_RethrowsTheOriginalErrorAndWarnsThatTheResetFailed()
    {
        var failure = new TimeoutException("the import timed out");
        var (service, gateway, _, warnings) = CreateRecordingWarnings(fake => fake.WriteFailure = failure);
        var preview = await Preview(service, ExtendOnly());

        var thrown = await Assert.ThrowsAnyAsync<Exception>(() => service.ApplyAsync(EnvironmentUrl, "token", preview, CancellationToken.None));

        Expect.True(ReferenceEquals(failure, thrown), $"REQ-18: the original error must be what is reported. Thrown: <{thrown.GetType().Name}: {thrown.Message}>.");
        Expect.Equal(2, gateway.WriteAttempts.Count, "REQ-18: the reset was attempted.");
        Expect.True(warnings.Warnings.Any(warning => warning.Contains("also failed", StringComparison.Ordinal)), $"REQ-18: the failed reset is a warning. Warnings: <{DescribeWarnings(warnings)}>.");
    }

    // ---- A pre-publish step failing after the write succeeded ----

    // The write is applied (the table's unpublished layer holds the new ribbon), so when the --solution steps that follow it fail, the user must be told the ribbon was
    // written but not published, as well as getting the original error: otherwise "import failed" reads as "nothing changed". Not rolled back: the write itself worked.
    // Code path: RibbonImportService.ApplyAsync (GetSolutionMembershipAsync / EnsureTableRibbonInSolutionAsync after WriteTableRibbonAsync).
    [Theory]
    [InlineData("membership check")]
    [InlineData("adding the table to the solution")]
    [Trait("Requirement", "REQ-19")]
    public async Task ApplyAsync_WhenAStepAfterTheWriteFails_WarnsThatTheRibbonWasWrittenButNotPublishedAndRethrowsTheOriginalError(string failingStep)
    {
        var failure = new HttpRequestException("Dataverse request failed (503 ServiceUnavailable): try again");
        var (service, gateway, client, warnings) = CreateRecordingWarnings(fake =>
        {
            fake.Membership = new SolutionEntityMembership(false, null);
            if (failingStep == "membership check")
            {
                fake.MembershipCheckAfterWriteFailure = failure;
            }
            else
            {
                fake.EnsureFailure = failure;
            }
        });
        var preview = await Preview(service, ExtendOnly(), new RibbonImportOptions("qadsolution", false));

        var thrown = await Assert.ThrowsAnyAsync<Exception>(() => service.ApplyAsync(EnvironmentUrl, "token", preview, CancellationToken.None));

        Expect.True(ReferenceEquals(failure, thrown), $"REQ-19 ({failingStep}): the original error must still be what is reported. Thrown: <{thrown.GetType().Name}: {thrown.Message}>.");
        Expect.Equal(1, gateway.Written.Count, $"REQ-19 ({failingStep}): the ribbon itself was written.");
        Expect.True(warnings.Warnings.Any(warning => warning.Contains("written", StringComparison.OrdinalIgnoreCase) && warning.Contains("not published", StringComparison.OrdinalIgnoreCase)),
            $"REQ-19 ({failingStep}): the user should be warned that the ribbon was written but not published. Warnings: <{DescribeWarnings(warnings)}>.");
        PublishAssertions.NothingPublished(client, $"REQ-19 ({failingStep}): nothing is published when the import did not finish.");
    }

    // REQ-19 with REQ-18: Ctrl+C during the --solution step that follows the write is a cancellation, not a failure of that step. The ribbon was written and is not rolled
    // back, so the user is told so, in the words used when Ctrl+C stops the publish, and is not told the step "failed (the error follows)": what follows is "Cancelled.".
    // The cancellation is what is thrown.
    // Code path: RibbonImportService.ApplyAsync (GetSolutionMembershipAsync / EnsureTableRibbonInSolutionAsync after WriteTableRibbonAsync).
    [Theory]
    [InlineData("membership check")]
    [InlineData("adding the table to the solution")]
    [Trait("Requirement", "REQ-19")]
    public async Task ApplyAsync_WhenCancelledDuringTheSolutionStepAfterTheWrite_WarnsThatTheRibbonWasWrittenAndTheStepWasCancelled(string cancelledStep)
    {
        using var cancellation = new CancellationTokenSource();
        var (service, gateway, client, warnings) = CreateRecordingWarnings(fake =>
        {
            fake.Membership = new SolutionEntityMembership(false, null);
            if (cancelledStep == "membership check")
            {
                fake.OnMembershipCheckAfterWrite = cancellation.Cancel;
            }
            else
            {
                fake.OnEnsureTableRibbonInSolution = cancellation.Cancel;
            }
        });
        var preview = await Preview(service, ExtendOnly(), new RibbonImportOptions("qadsolution", false));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ApplyAsync(EnvironmentUrl, "token", preview, cancellation.Token));

        Expect.Equal(1, gateway.Written.Count, $"REQ-19 ({cancelledStep}): the ribbon itself was written.");
        var warning = warnings.Warnings.SingleOrDefault(text => text.Contains("was written", StringComparison.Ordinal)) ?? "";
        Expect.Contains("not rolled back", warning, $"REQ-19 ({cancelledStep}): the user is told the written ribbon stays. Warnings: <{DescribeWarnings(warnings)}>.");
        Expect.Contains("cancelled", warning, $"REQ-19 ({cancelledStep}): and that the solution step was cancelled. Warnings: <{DescribeWarnings(warnings)}>.");
        Expect.True(!warnings.Warnings.Any(text => text.Contains("failed", StringComparison.Ordinal)), $"REQ-19 ({cancelledStep}): a cancellation is not reported as a failure. Warnings: <{DescribeWarnings(warnings)}>.");
        PublishAssertions.NothingPublished(client, $"REQ-19 ({cancelledStep}): nothing is published.");
    }

    // ---- An unreadable import job status must not mask the import's own error ----

    private static (RibbonImportService Service, FakeDataverseClient Client, RecordingRibbonWarningReporter Warnings) CreateOverTheRealGateway()
    {
        var client = ClientServingTheFixtureTable();
        var warnings = new RecordingRibbonWarningReporter();
        var gateway = new RibbonSolutionGateway(client, warnings) { ImportJobPollInterval = TimeSpan.FromMilliseconds(1) };
        return (new RibbonImportService(gateway, new RibbonDiffMerger(), client, warnings), client, warnings);
    }

    // The import times out, so the reset waits for its job. The first read of the job's status can't be parsed (a malformed response is a FormatException or a
    // JsonException, not an HTTP failure). That is "status unknown", like an unreachable status: the status is read again, the job is then seen to have finished, and the
    // reset goes ahead. The original timeout is what the user sees, not the parse failure, and the reset is not reported as having failed.
    // Without the handling, the parse failure leaves the wait at once, which the reset reports as "also failed": the second read and the reset never happen, which is
    // what the assertions on the status reads, the second import and the warnings tell apart from the handled case.
    // Code path: RibbonSolutionGateway.WaitForImportJobToFinishAsync (treats HttpRequestException, TimeoutException, FormatException and JsonException from TryGetImportJobStatusAsync as "status unknown" and reads again).
    [Theory]
    [InlineData("format")]
    [InlineData("json")]
    [Trait("Requirement", "REQ-18")]
    public async Task ApplyAsync_WhenTheImportJobStatusCannotBeParsed_ReadsTheStatusAgainResetsAndReportsTheOriginalImportErrorNotTheParseFailure(string kind)
    {
        var (service, client, warnings) = CreateOverTheRealGateway();
        var preview = await Preview(service, ExtendOnly());
        var importFailure = new TimeoutException("Dataverse didn't answer POST /api/data/v9.2/ImportSolution within 600 seconds.");
        client.ImportSolutionFailure = importFailure;
        client.ImportJobStatusOf = _ =>
        {
            if (client.ImportJobStatusCalls.Count == 1)
            {
                throw kind == "format" ? new FormatException("The status could not be parsed.") : new System.Text.Json.JsonException("The status could not be parsed.");
            }

            // Once the job is seen to have finished, the reset's own import goes through.
            client.ImportSolutionFailure = null;
            return new ImportJobStatus(DateTimeOffset.UtcNow);
        };

        var thrown = await Assert.ThrowsAnyAsync<Exception>(() => service.ApplyAsync(EnvironmentUrl, "token", preview, CancellationToken.None));

        Expect.True(ReferenceEquals(importFailure, thrown), $"REQ-18 ({kind}): the original import error must be what is reported, not the status parse failure. Thrown: <{thrown.GetType().Name}: {thrown.Message}>. Warnings: <{DescribeWarnings(warnings)}>.");
        Expect.Equal(2, client.ImportJobStatusCalls.Count, $"REQ-18 ({kind}): a status that can't be parsed counts as unknown and is read again, so the job is read twice. Warnings: <{DescribeWarnings(warnings)}>.");
        Expect.Equal(2, client.ImportSolutionCalls.Count, $"REQ-18 ({kind}): once the job has finished the unpublished layer is reset by importing the pre-import diff, so the package is sent twice. Warnings: <{DescribeWarnings(warnings)}>.");
        Expect.True(warnings.Warnings.Any(warning => warning.Contains("was reset", StringComparison.Ordinal)), $"REQ-18 ({kind}): the user is told the layer was reset. Warnings: <{DescribeWarnings(warnings)}>.");
        Expect.True(!warnings.Warnings.Any(warning => warning.Contains("also failed", StringComparison.Ordinal)), $"REQ-18 ({kind}): the reset did not fail, so no warning says it did. Warnings: <{DescribeWarnings(warnings)}>.");
    }

    // The import was sent and accepted, but the read of its job's data comes back malformed (not JSON, not the expected XML, not valid data). The import's outcome is then unknown,
    // exactly as when the job read fails over HTTP ("a failed job read", docs/ribbon-design.md, "Rollback"): the reset waits for the job and imports the pre-import diff again,
    // the user is told nothing was published, and the exception that comes out is one of the documented ones, never the raw parse failure.
    // Code path: RibbonSolutionGateway.WriteTableRibbonAsync (TryGetImportJobDataAsync, RibbonSolutionPackage.ReadImportJobResult) and RibbonImportService.ApplyAsync's catch.
    [Theory]
    [InlineData("json")]
    [InlineData("format")]
    [InlineData("invalid data")]
    [Trait("Requirement", "REQ-18")]
    public async Task ApplyAsync_WhenTheImportJobDataCannotBeParsedAfterTheImportWasSent_TreatsTheImportAsUnconfirmedAndResets(string kind)
    {
        var (service, client, warnings) = CreateOverTheRealGateway();
        var preview = await Preview(service, ExtendOnly());
        var jobDataReads = 0;
        client.ImportJobData = _ => ++jobDataReads == 1 ? throw MalformedJobDataFailure(kind) : Text("jobdata_success.xml");
        client.ImportJobStatusOf = _ => new ImportJobStatus(DateTimeOffset.UtcNow);

        var thrown = await Assert.ThrowsAnyAsync<Exception>(() => service.ApplyAsync(EnvironmentUrl, "token", preview, CancellationToken.None));

        Expect.True(thrown is RibbonImportFailedException or HttpRequestException or TimeoutException,
            $"REQ-18 ({kind}): the parse failure must not escape as it is; the import is reported as unconfirmed with one of the documented failures. Thrown: <{thrown.GetType().Name}: {thrown.Message}>.");
        Expect.Equal(2, client.ImportSolutionCalls.Count, $"REQ-18 ({kind}): the unpublished layer is reset by importing the pre-import diff after the unconfirmed import. Warnings: <{DescribeWarnings(warnings)}>.");
        Expect.True(warnings.Warnings.Any(warning => warning.StartsWith("Nothing was published", StringComparison.Ordinal)), $"REQ-18 ({kind}): the user is told nothing was published and what became of the layer. Warnings: <{DescribeWarnings(warnings)}>.");
        PublishAssertions.NothingPublished(client, $"REQ-18 ({kind}): nothing is published after an unconfirmed import.");
    }

    private static Exception MalformedJobDataFailure(string kind) => kind switch
    {
        "json" => new System.Text.Json.JsonException("'<' is an invalid start of a value."),
        "format" => new FormatException("The job data could not be parsed."),
        "invalid data" => new InvalidDataException("The job data is not the expected XML."),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    // ---- Publish and read-back ----

    // REQ-18: publish publishes the table (which publishes its ribbons too).
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task PublishAsync_PublishesTheTable()
    {
        var (service, _, client) = Create();
        var preview = await Preview(service, ExtendOnly());
        await service.ApplyAsync(EnvironmentUrl, "token", preview, CancellationToken.None);

        await service.PublishAsync(EnvironmentUrl, "token", preview, CancellationToken.None);

        Expect.Sequence([Table], client.PublishEntityCalls, "REQ-18: PublishXml for the table.");
    }

    // Live finding: an import Dataverse accepts and ignores (a schema-invalid diff) reports success. The read-back after publish is the only check that catches it.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task PublishAsync_WhenTheLiveDiffIsNotTheMergedDiff_FailsBecauseTheImportWasIgnored()
    {
        var (service, _, _) = Create(fakeGateway => fakeGateway.WritesAreIgnored = true);
        var preview = await Preview(service, ExtendOnly());
        await service.ApplyAsync(EnvironmentUrl, "token", preview, CancellationToken.None);

        var thrown = await Assert.ThrowsAsync<RibbonImportFailedException>(() => service.PublishAsync(EnvironmentUrl, "token", preview, CancellationToken.None));

        Expect.True(thrown.Message.Contains("Extend", StringComparison.Ordinal) || thrown.Message.Contains("not applied", StringComparison.OrdinalIgnoreCase) || thrown.Message.Contains("ignored", StringComparison.OrdinalIgnoreCase), $"REQ-18: the message should say the import was not applied. Message: <{thrown.Message}>.");
    }

    // The read-back compares by equivalence: it reads the diff again after the publish.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task PublishAsync_ReadsTheDiffBackAfterPublishing()
    {
        var (service, gateway, _) = Create();
        var preview = await Preview(service, ExtendOnly());
        await service.ApplyAsync(EnvironmentUrl, "token", preview, CancellationToken.None);
        var readsBefore = gateway.ReadCalls.Count;

        await service.PublishAsync(EnvironmentUrl, "token", preview, CancellationToken.None);

        Expect.Equal(readsBefore + 1, gateway.ReadCalls.Count, "REQ-18: one read-back of the table's diff after the publish.");
    }

    // ---- The interrupt window ----

    // docs/ribbon-design.md "Rollback": the first Ctrl+C is intercepted (cancels the token instead of ending the process) only while the import writes, rolls back, makes
    // the table part of the solution, publishes or reads back, so the import holds the interrupt window open over exactly those steps and leaves it however they end.

    private static (RibbonImportService Service, FakeRibbonSolutionGateway Gateway, FakeDataverseClient Client, InterruptWindow Window) CreateWithInterruptWindow(Action<FakeRibbonSolutionGateway> configure)
    {
        var gateway = new FakeRibbonSolutionGateway { LiveDiff = LiveDiffBasic(), EffectiveIncludesLiveDiff = true };
        configure(gateway);
        var client = new FakeDataverseClient();
        var window = new InterruptWindow();
        return (new RibbonImportService(gateway, new RibbonDiffMerger(), client, new RecordingRibbonWarningReporter(), window), gateway, client, window);
    }

    // Code path: RibbonImportService.ApplyAsync (the window around WriteTableRibbonAsync and the --solution step).
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task ApplyAsync_HoldsTheInterruptWindowOpenForTheWriteAndTheSolutionStepAndLeavesItOnSuccess()
    {
        var openAt = new List<string>();
        InterruptWindow? window = null;
        var (service, gateway, _, created) = CreateWithInterruptWindow(fake =>
        {
            fake.Membership = new SolutionEntityMembership(false, null);
            fake.OnRead = () => openAt.Add($"read:{window!.IsOpen}");
            fake.Effective = location =>
            {
                openAt.Add($"effective:{window!.IsOpen}");
                return Effective(location, liveDiffApplied: true);
            };
            fake.OnWriteStarted = _ => openAt.Add($"write:{window!.IsOpen}");
            fake.OnEnsureTableRibbonInSolution = () => openAt.Add($"solution:{window!.IsOpen}");
        });
        window = created;
        var preview = await Preview(service, ExtendOnly(), new RibbonImportOptions("qadsolution", false));

        await service.ApplyAsync(EnvironmentUrl, "token", preview, CancellationToken.None);

        Expect.True(openAt.Where(step => step.StartsWith("read:", StringComparison.Ordinal) || step.StartsWith("effective:", StringComparison.Ordinal)).All(step => step.EndsWith(":False", StringComparison.Ordinal)),
            $"REQ-18: the preview runs outside the window, so Ctrl+C there ends the process. Steps: <{string.Join(", ", openAt)}>.");
        Expect.True(openAt.Contains("write:True"), $"REQ-18: the write runs inside the window. Steps: <{string.Join(", ", openAt)}>.");
        Expect.True(openAt.Contains("solution:True"), $"REQ-18: so does the --solution step after it. Steps: <{string.Join(", ", openAt)}>.");
        Expect.Equal(1, gateway.Written.Count, "the write went through.");
        Expect.True(!window.IsOpen, "REQ-18: the window is left once the import has succeeded.");
    }

    // Code path: RibbonImportService.ApplyAsync (catch -> ResetUnpublishedLayerAsync, inside the window).
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task ApplyAsync_WhenTheWriteFails_HoldsTheWindowOpenForTheResetAndLeavesIt()
    {
        var openAtWrite = new List<bool>();
        InterruptWindow? window = null;
        var (service, gateway, _, created) = CreateWithInterruptWindow(fake =>
        {
            fake.FirstWriteFailure = new RibbonImportFailedException("rejected");
            fake.OnWriteStarted = _ => openAtWrite.Add(window!.IsOpen);
        });
        window = created;
        var preview = await Preview(service, ExtendOnly());

        await Assert.ThrowsAsync<RibbonImportFailedException>(() => service.ApplyAsync(EnvironmentUrl, "token", preview, CancellationToken.None));

        Expect.Equal(2, gateway.WriteAttempts.Count, "the failed write is followed by the reset.");
        Expect.Sequence([true, true], openAtWrite, "REQ-18: the write and the reset both run inside the window.");
        Expect.True(!window.IsOpen, "REQ-18: the window is left once the failed import has been reset.");
    }

    // Code path: RibbonImportService.ApplyAsync (catch of the cancellation -> ResetUnpublishedLayerAsync, inside the window).
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task ApplyAsync_WhenCancelled_HoldsTheWindowOpenForTheResetAndLeavesIt()
    {
        using var cancellation = new CancellationTokenSource();
        var openAtWrite = new List<bool>();
        InterruptWindow? window = null;
        var (service, gateway, _, created) = CreateWithInterruptWindow(fake => fake.OnWriteStarted = attempt =>
        {
            openAtWrite.Add(window!.IsOpen);
            if (attempt == 1)
            {
                cancellation.Cancel();
            }
        });
        window = created;
        var preview = await Preview(service, ExtendOnly());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ApplyAsync(EnvironmentUrl, "token", preview, cancellation.Token));

        Expect.Equal(2, gateway.WriteAttempts.Count, "the cancelled write is followed by the reset.");
        Expect.Sequence([true, true], openAtWrite, "REQ-18: the cancelled write and the reset both run inside the window, so a second Ctrl+C during the reset ends the process.");
        Expect.True(!window.IsOpen, "REQ-18: the window is left once the cancelled import has been reset.");
    }

    // Code path: RibbonImportService.PublishAsync (the window around PublishEntityAsync and the read-back).
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task PublishAsync_HoldsTheInterruptWindowOpenForThePublishAndTheReadBackAndLeavesItOnSuccess()
    {
        var openAt = new List<string>();
        var (service, gateway, client, window) = CreateWithInterruptWindow(_ => { });
        var preview = await Preview(service, ExtendOnly());
        await service.ApplyAsync(EnvironmentUrl, "token", preview, CancellationToken.None);
        client.OnPublishEntity = _ => openAt.Add($"publish:{window.IsOpen}");
        gateway.OnRead = () => openAt.Add($"read-back:{window.IsOpen}");

        await service.PublishAsync(EnvironmentUrl, "token", preview, CancellationToken.None);

        Expect.Sequence(["publish:True", "read-back:True"], openAt, "REQ-18: the publish and the read-back run inside the window.");
        Expect.True(!window.IsOpen, "REQ-18: the window is left once the publish has succeeded.");
    }

    // Code path: RibbonImportService.PublishAsync (the read-back finds the import ignored and throws, inside the window).
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task PublishAsync_WhenTheReadBackFails_LeavesTheInterruptWindow()
    {
        var openAtReadBack = new List<bool>();
        var (service, gateway, _, window) = CreateWithInterruptWindow(fake => fake.WritesAreIgnored = true);
        var preview = await Preview(service, ExtendOnly());
        await service.ApplyAsync(EnvironmentUrl, "token", preview, CancellationToken.None);
        gateway.OnRead = () => openAtReadBack.Add(window.IsOpen);

        await Assert.ThrowsAsync<RibbonImportFailedException>(() => service.PublishAsync(EnvironmentUrl, "token", preview, CancellationToken.None));

        Expect.Sequence([true], openAtReadBack, "REQ-18: the read-back runs inside the window.");
        Expect.True(!window.IsOpen, "REQ-18: the window is left when the read-back fails.");
    }

    // Code path: RibbonImportService.PublishAsync (catch of the cancellation, inside the window).
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task PublishAsync_WhenCancelled_LeavesTheInterruptWindow()
    {
        using var cancellation = new CancellationTokenSource();
        var openAtPublish = new List<bool>();
        var (service, _, client, window) = CreateWithInterruptWindow(_ => { });
        var preview = await Preview(service, ExtendOnly());
        await service.ApplyAsync(EnvironmentUrl, "token", preview, CancellationToken.None);
        client.OnPublishEntity = _ =>
        {
            openAtPublish.Add(window.IsOpen);
            cancellation.Cancel();
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.PublishAsync(EnvironmentUrl, "token", preview, cancellation.Token));

        Expect.Sequence([true], openAtPublish, "REQ-18: the publish runs inside the window.");
        Expect.True(!window.IsOpen, "REQ-18: the window is left when the publish is cancelled.");
    }

    // ---- The whole flow ----

    // REQ-16 at service level: import a file, apply, publish; the effective ribbon then shows it; the next preview of the same file has no changes.
    [Fact]
    [Trait("Requirement", "REQ-16")]
    public async Task Import_TheSameFileTwice_TheSecondPreviewHasNoChanges()
    {
        FakeRibbonSolutionGateway? holder = null;
        var (service, gateway, _) = Create(fakeGateway =>
        {
            holder = fakeGateway;
            fakeGateway.Effective = location => EffectiveRibbonParser.Parse(ApplyDiff(Text(EffectiveFileName(location)), holder!.LiveDiff), location);
        });
        var yaml = Definition(Form(
            buttons: [new RibbonButton { Id = Extend, Label = Labels((1033, "Extend"), (1036, "Prolonger")), After = SaveAndClose, Command = JavaScriptCommand("TnExample.extend", "tn_/scripts/tn_example.js", Crm("PrimaryControl")) }],
            hide: [Deactivate],
            modify: [new RibbonElementChange { Id = Assign, After = Save, Label = Label("Allocate") }]));
        var first = await Preview(service, yaml);
        Expect.True(first.Merge.Errors.Count == 0 && first.Merge.HasChanges, $"REQ-16: the first import should have changes. Errors: <{Describe(first.Merge.Errors)}>.");
        await service.ApplyAsync(EnvironmentUrl, "token", first, CancellationToken.None);
        await service.PublishAsync(EnvironmentUrl, "token", first, CancellationToken.None);

        var second = await Preview(service, yaml);

        Expect.True(second.Merge.Errors.Count == 0, $"REQ-16: the second preview should merge. Errors: <{Describe(second.Merge.Errors)}>.");
        Expect.True(!second.Merge.HasChanges, $"REQ-16: importing the same file again should be 'No changes'. Plan: <{string.Join(" | ", second.Merge.Plan.Select(planItem => $"{planItem.Action} {planItem.Identity}"))}>.");
        Expect.Equal(1, gateway.Written.Count, "REQ-16: nothing more was written.");
    }
}
