using System.Xml.Linq;
using D365Architect.Commands;
using D365Architect.Commands.Solution;
using D365Architect.Services.Conversion;
using D365Architect.Services.Conversion.Models;
using D365Architect.Services.Dataverse;
using D365Architect.Tests.TestSupport;
using Xunit;
using static D365Architect.Tests.TestSupport.FormPatchFixtures;

namespace D365Architect.Tests.Commands.Solution;

/// <summary>
/// Issue #105, "form import: list kept items in the end-of-run summary", for forms imported through
/// <c>solution import</c>: a form file whose YAML drops a control that is live, run without <c>--allow-removals</c>,
/// keeps the control, and the run must list what it kept once publishing has finished, in the same wording the
/// no-change message uses (<c>N item(s) live but missing from the YAML were kept: ... — pass --allow-removals to remove them.</c>).
/// Whole runs of <see cref="ImportSolutionCommand.RunAsync"/> over a solution folder with only Dataverse
/// (<see cref="FakeDataverseClient"/>), sign-in and the console faked. The live form is <see cref="SmallLive"/>.
/// In the "Console" collection because it swaps <c>AnsiConsole.Console</c>; a prompt nobody answered fails the test.
/// </summary>
[Collection(ConsoleCollection.Name)]
public sealed class ImportSolutionCommandKeptItemsSummaryTests : IDisposable
{
    private const string Solution = "TNCore";
    private const string KeptMarker = "item(s) live but missing from the YAML were kept";
    private const string PublishedMarker = "Published.";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "d365architect-tests", Guid.NewGuid().ToString("N"));

    public ImportSolutionCommandKeptItemsSummaryTests() => Directory.CreateDirectory(Path.Combine(_root, "tn_test"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private static ImportSolutionCommand CreateCommand(FakeDataverseClient client) =>
        new(
            new TableCreateService(client),
            new TableImportService(client, new EntityJsonDefinitionReader(), new AttributeOptionSetFetcher(client)),
            new ViewImportService(client),
            new FormImportService(client, new FormJsonDefinitionReader()),
            new GlobalChoiceImportService(client),
            new SecurityImportService(client),
            new ImportRunner(new FakeAuthenticationService()));

    /// <summary>The table exists live, with the small live form on it; <paramref name="yaml"/> is the form file in the solution folder.</summary>
    private async Task<(int ExitCode, string Output, FakeDataverseClient Client)> RunSolutionImportAsync(FormDefinition yaml)
    {
        File.WriteAllText(Path.Combine(_root, "tn_test", "Small Form.form.yml"), FormYamlSerializer.ToYaml(yaml));

        using var console = new ConsoleHarness(); // --yes never prompts
        var client = new FakeDataverseClient { EntityExists = _ => true };
        client.SystemForm = new ExistingSystemForm(SmallFormId, SmallLive().ToString(SaveOptions.DisableFormatting), "tn_test", SmallFormName);

        var exitCode = await CreateCommand(client).RunAsync(
            new ImportSolutionCommand.Settings { Input = _root, Solution = Solution, Yes = true },
            CancellationToken.None);
        return (exitCode, console.Output, client);
    }

    private static FormDefinition WithEmailRenamed(FormDefinition form) =>
        form.EditControl("tn_email", control => control.With(nameof(FormControl.Label), "Email address"));

    /// <summary>The form file as a person leaves it: one label renamed (so there is something to import) and tn_fax deleted.</summary>
    private static FormDefinition FaxDeletedAndEmailRenamed() => WithEmailRenamed(ModelOf(SmallLive()).WithoutControl("tn_fax"));

    private static FormDefinition EmailRenamedOnly() => WithEmailRenamed(ModelOf(SmallLive()));

    // REQ-9: "The same summary appears when forms are imported through solution import."
    // Example: a solution folder whose form YAML drops a control -> the kept line appears after publishing.
    // Code path: ImportSolutionCommand.RunAsync -> SolutionImportFlow applies the form, publishes the table, and then the kept items are listed.
    [Fact]
    [Trait("Requirement", "REQ-9")]
    public async Task SolutionImport_FormYamlDropsAControlAndNoAllowRemovals_ListsTheKeptControlAfterPublishing()
    {
        var (exitCode, output, client) = await RunSolutionImportAsync(FaxDeletedAndEmailRenamed());

        Expect.Equal(0, exitCode, $"Keeping an item is not a failure, so the run should succeed. Output: <{output}>");
        Expect.Equal(1, client.UpdateSystemFormXmlCalls.Count, $"The changed form should have been written. Output: <{output}>");
        Expect.Contains(PublishedMarker, output, $"The table should have been published. Output: <{output}>");

        var published = output.LastIndexOf(PublishedMarker, StringComparison.Ordinal);
        var kept = output.IndexOf(KeptMarker, StringComparison.Ordinal);
        Expect.True(kept >= 0, $"REQ-9: solution import should list the control it kept. Output: <{output}>");
        Expect.True(kept > published, $"REQ-9: the kept-items line should appear after publishing (published at {published}, kept line at {kept}). Output: <{output}>");

        var line = output.Split('\n').Select(l => l.TrimEnd()).First(l => l.Contains(KeptMarker, StringComparison.Ordinal));
        Expect.Equal(
            "1 item(s) live but missing from the YAML were kept: control 'tn_fax' (section 'general/details') — pass --allow-removals to remove them.",
            line,
            $"REQ-9: the summary should use the existing kept-items wording and name control 'tn_fax'. Output: <{output}>");
    }

    // REQ-9 with REQ-8: a solution whose form only changes a label kept nothing, so there is no kept-items line.
    // Code path: as above; the summary is printed only when something was kept.
    [Fact]
    [Trait("Requirement", "REQ-9")]
    [Trait("Requirement", "REQ-8")]
    public async Task SolutionImport_FormYamlChangesOnlyALabel_PrintsNoKeptItemsLine()
    {
        var (exitCode, output, client) = await RunSolutionImportAsync(EmailRenamedOnly());

        Expect.Equal(0, exitCode, $"The run should succeed. Output: <{output}>");
        Expect.Equal(1, client.UpdateSystemFormXmlCalls.Count, $"The changed form should have been written. Output: <{output}>");
        Expect.True(!output.Contains(KeptMarker, StringComparison.Ordinal), $"REQ-8: nothing was kept, so no kept-items line should be printed. Output: <{output}>");
    }
}
