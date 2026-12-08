using System.Xml.Linq;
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

    private static readonly RibbonImportOptions Publisher = new(null, "tnexample", false);

    private static (RibbonImportService Service, FakeRibbonSolutionGateway Gateway, FakeDataverseClient Client) Create(Action<FakeRibbonSolutionGateway>? configure = null)
    {
        var gateway = new FakeRibbonSolutionGateway();
        configure?.Invoke(gateway);
        var client = new FakeDataverseClient();
        return (new RibbonImportService(gateway, new RibbonDiffMerger(), client), gateway, client);
    }

    private static RibbonDefinition ExtendOnly(string label = "Extend") => Definition(Form(buttons: [new RibbonButton { Id = Extend, Label = Label(label), After = SaveAndClose, Command = Js("TnExample.extend", "tn_/scripts/tn_example.js", Crm("PrimaryControl")) }]));

    private static Task<RibbonImportPreview> Preview(RibbonImportService service, RibbonDefinition yaml, RibbonImportOptions? options = null) =>
        service.PreviewAsync(EnvironmentUrl, "token", yaml, options ?? Publisher, CancellationToken.None);

    // ---- Preview ----

    // REQ-15: preview merges the YAML into the table's live diff: one read of the table, the live diff in the preview, the merge's plan and merged diff in it.
    [Fact]
    [Trait("Requirement", "REQ-15")]
    public async Task PreviewAsync_ReadsTheLiveDiffOnceAndMergesTheYamlIntoIt()
    {
        var (service, gateway, _) = Create(g => { g.LiveDiff = LiveDiffBasic(); g.EffectiveIncludesLiveDiff = true; });

        var preview = await Preview(service, ExtendOnly());

        Expect.True(gateway.ReadCalls.Count == 1 && gateway.ReadCalls[0].SequenceEqual([Table]), $"REQ-15: one read of the table's own diff, through the gateway's temporary solution. Reads: <{gateway.ReadCalls.Count}>.");
        Expect.True(Equivalent(preview.Live.RibbonDiffXml, LiveDiffBasic()), "REQ-15: the preview carries the live diff it merged into.");
        Expect.True(preview.Merge.Errors.Count == 0, $"REQ-15: no errors expected. Errors: <{Describe(preview.Merge.Errors)}>.");
        Expect.True(preview.Merge.HasChanges, "REQ-15: a new button is a change.");
        Expect.True(CustomActions(preview.Merge.MergedDiff).Any(a => Attr(a, "Id") == Extend + ".CustomAction") && CustomActions(preview.Merge.MergedDiff).Any(a => Attr(a, "Id") == "tn.tn_example.Form.Sample.CustomAction"), "REQ-15: the merged diff holds the new button and the live one the YAML didn't mention.");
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

    // The options travel with the preview, and the publisher is resolved for a write (error 25 comes from the gateway's rule).
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task PreviewAsync_ResolvesThePublisherForAWriteFromTheOptions()
    {
        var (service, gateway, _) = Create();

        var preview = await Preview(service, ExtendOnly(), new RibbonImportOptions("qadsolution", null, AllowRemovals: false));

        Expect.Sequence([("qadsolution", (string?)null, true)], gateway.ResolveCalls, "REQ-18: the solution is passed, and the publisher is resolved for a write.");
        Expect.Equal("qadsolution", preview.Options.SolutionUniqueName ?? "<null>", "REQ-18: the options are kept on the preview.");
    }

    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task PreviewAsync_WithNeitherSolutionNorPublisher_IsRefusedBeforeAnythingIsRead()
    {
        var (service, gateway, _) = Create();

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => Preview(service, ExtendOnly(), new RibbonImportOptions(null, null, false)));

        Expect.Contains("--publisher", thrown.Message, "REQ-17 (error 25): the message says --publisher is required.");
        Expect.True(gateway.ReadCalls.Count == 0, "REQ-17: nothing is read, created or exported when the options are incomplete.");
    }

    // REQ-14: --allow-removals reaches the merge.
    [Fact]
    [Trait("Requirement", "REQ-14")]
    public async Task PreviewAsync_WithAllowRemovals_PlansTheRemovalOfUnclaimedLiveFragments()
    {
        var (service, _, _) = Create(g => { g.LiveDiff = LiveDiffBasic(); g.EffectiveIncludesLiveDiff = true; });

        var preview = await Preview(service, ExtendOnly(), new RibbonImportOptions(null, "tnexample", AllowRemovals: true));

        Expect.True(preview.Merge.Plan.Any(item => item.Action == RibbonPlanAction.Remove), "REQ-14: --allow-removals should turn the unclaimed live fragments into removals.");
    }

    // ---- --solution membership (REQ-19, decision 1) ----

    [Fact]
    [Trait("Requirement", "REQ-19")]
    public async Task PreviewAsync_WithASolution_ChecksTheTablesMembershipDuringPreview()
    {
        var (service, gateway, _) = Create();

        await Preview(service, ExtendOnly(), new RibbonImportOptions("qadsolution", null, false));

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
        var (service, _, _) = Create(g => g.Membership = new SolutionEntityMembership(true, 2));

        var preview = await Preview(service, ExtendOnly(), new RibbonImportOptions("qadsolution", null, false));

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
        var (service, gateway, _) = Create(g => g.Membership = new SolutionEntityMembership(false, null));
        var preview = await Preview(service, ExtendOnly(), new RibbonImportOptions("qadsolution", null, false));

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
        var (service, gateway, _) = Create(g => g.Membership = new SolutionEntityMembership(true, behaviour));
        var preview = await Preview(service, ExtendOnly(), new RibbonImportOptions("qadsolution", null, false));

        await service.ApplyAsync(EnvironmentUrl, "token", preview, CancellationToken.None);

        Expect.True(gateway.EnsureCalls.Count == 0, $"REQ-19: a table already in the solution (behaviour {behaviour?.ToString() ?? "null"}) needs no further step. Live, the ribbon travels with it.");
        Expect.Equal(1, gateway.Written.Count, "REQ-19: the ribbon is still written.");
    }

    // A failed write is not followed by the membership step: nothing is added to a solution for an import that didn't happen.
    [Fact]
    [Trait("Requirement", "REQ-19")]
    public async Task ApplyAsync_WhenTheWriteFails_DoesNotAddTheTableToTheSolution()
    {
        var (service, gateway, _) = Create(g => { g.Membership = new SolutionEntityMembership(false, null); g.WriteFailure = new RibbonImportFailedException("broken reference"); });
        var preview = await Preview(service, ExtendOnly(), new RibbonImportOptions("qadsolution", null, false));

        await Assert.ThrowsAsync<RibbonImportFailedException>(() => service.ApplyAsync(EnvironmentUrl, "token", preview, CancellationToken.None));

        Expect.True(gateway.EnsureCalls.Count == 0, "REQ-19: the solution is untouched after a failed import.");
    }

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
        var (service, _, _) = Create(g => g.WritesAreIgnored = true);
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

    // ---- The whole flow ----

    // REQ-16 at service level: import a file, apply, publish; the effective ribbon then shows it; the next preview of the same file has no changes.
    [Fact]
    [Trait("Requirement", "REQ-16")]
    public async Task Import_TheSameFileTwice_TheSecondPreviewHasNoChanges()
    {
        FakeRibbonSolutionGateway? holder = null;
        var (service, gateway, _) = Create(g =>
        {
            holder = g;
            g.Effective = location => EffectiveRibbonParser.Parse(ApplyDiff(Text(EffectiveFileName(location)), holder!.LiveDiff), location);
        });
        var yaml = Definition(Form(
            buttons: [new RibbonButton { Id = Extend, Label = Labels((1033, "Extend"), (1036, "Prolonger")), After = SaveAndClose, Command = Js("TnExample.extend", "tn_/scripts/tn_example.js", Crm("PrimaryControl")) }],
            hide: [Deactivate],
            modify: [new RibbonElementChange { Id = Assign, After = Save, Label = Label("Allocate") }]));
        var first = await Preview(service, yaml);
        Expect.True(first.Merge.Errors.Count == 0 && first.Merge.HasChanges, $"REQ-16: the first import should have changes. Errors: <{Describe(first.Merge.Errors)}>.");
        await service.ApplyAsync(EnvironmentUrl, "token", first, CancellationToken.None);
        await service.PublishAsync(EnvironmentUrl, "token", first, CancellationToken.None);

        var second = await Preview(service, yaml);

        Expect.True(second.Merge.Errors.Count == 0, $"REQ-16: the second preview should merge. Errors: <{Describe(second.Merge.Errors)}>.");
        Expect.True(!second.Merge.HasChanges, $"REQ-16: importing the same file again should be 'No changes'. Plan: <{string.Join(" | ", second.Merge.Plan.Select(i => $"{i.Action} {i.FragmentKey}"))}>.");
        Expect.Equal(1, gateway.Written.Count, "REQ-16: nothing more was written.");
    }
}
