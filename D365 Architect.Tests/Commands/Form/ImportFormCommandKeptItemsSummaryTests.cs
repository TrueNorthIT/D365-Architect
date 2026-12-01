using System.Xml.Linq;
using D365Architect.Services.Conversion;
using D365Architect.Services.Conversion.Models;
using D365Architect.Services.Dataverse;
using D365Architect.Tests.TestSupport;
using Xunit;
using static D365Architect.Tests.TestSupport.FormPatchFixtures;

namespace D365Architect.Tests.Commands.Form;

/// <summary>
/// Issue #105, "form import: list kept items in the end-of-run summary". When the YAML leaves out something that is
/// live on the form and <c>--allow-removals</c> is not passed, the item is kept. Today that is reported once, inside
/// the diff (<c>~ would remove ... — kept; pass --allow-removals to remove it</c>), and the run then ends on
/// "Published." In a long diff the line scrolls out of view, so the run must finish by listing everything it kept,
/// in the same wording the no-change path already uses (<c>ImportFormCommand</c>'s <c>SkipBeforePrinting</c>):
/// <c>N item(s) live but missing from the YAML were kept: ... — pass --allow-removals to remove them.</c>
///
/// The real command tree, <see cref="ImportRunner"/> and <see cref="FormImportService"/> run; only Dataverse
/// (<see cref="FakeDataverseClient"/>), sign-in and the console are faked. The live form is <see cref="SmallLive"/>.
/// What the no-change (<c>--whatif</c>) path says about kept items is covered by the #106 tests, not here.
/// In the "Console" collection because the command tree writes to <c>AnsiConsole.Console</c>.
/// </summary>
[Collection(ConsoleCollection.Name)]
public sealed class ImportFormCommandKeptItemsSummaryTests : IDisposable
{
    private const string KeptMarker = "item(s) live but missing from the YAML were kept";
    private const string PublishedMarker = "Published.";

    private readonly TempDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    /// <summary>Runs <c>form import --input &lt;yaml&gt; --yes</c> plus <paramref name="extraArguments"/> against the small live form.</summary>
    private async Task<(int ExitCode, string Output, FakeDataverseClient Client)> ImportAsync(FormDefinition yaml, params string[] extraArguments)
    {
        var path = _directory.File("form.form.yml");
        File.WriteAllText(path, FormYamlSerializer.ToYaml(yaml));

        using var console = new ConsoleHarness(); // --yes never prompts
        var host = FormCliHost.SignedIn();
        host.Client.SystemForm = new ExistingSystemForm(SmallFormId, SmallLive().ToString(SaveOptions.DisableFormatting), "tn_test", SmallFormName);

        var exitCode = await host.RunAsync(console, ["form", "import", "--input", path, "--yes", .. extraArguments]);
        return (exitCode, console.Output, host.Client);
    }

    private static FormDefinition WithEmailRenamed(FormDefinition form) =>
        form.EditControl("tn_email", control => control.With(nameof(FormControl.Label), "Email address"));

    /// <summary>The YAML a person edits: one label renamed (so there is something to import) and tn_fax deleted.</summary>
    private static FormDefinition FaxDeletedAndEmailRenamed() => WithEmailRenamed(ModelOf(SmallLive()).WithoutControl("tn_fax"));

    /// <summary>The YAML with both tn_fax and tn_phone deleted, and a label renamed.</summary>
    private static FormDefinition FaxAndPhoneDeletedAndEmailRenamed() => WithEmailRenamed(ModelOf(SmallLive()).WithoutControl("tn_fax").WithoutControl("tn_phone"));

    /// <summary>The YAML with a label renamed and nothing deleted.</summary>
    private static FormDefinition EmailRenamedOnly() => WithEmailRenamed(ModelOf(SmallLive()));

    private static string LastLineOf(string output) =>
        output.Split('\n').Select(line => line.TrimEnd()).Where(line => line.Length > 0).Last();

    /// <summary>The kept-items line, or an empty string when the run printed none (so the assertion that follows reports it).</summary>
    private static string KeptLineOf(string output) =>
        output.Split('\n').Select(line => line.TrimEnd()).FirstOrDefault(line => line.Contains(KeptMarker, StringComparison.Ordinal)) ?? "";

    // REQ-7: "After 'Published.', the run lists every item kept because --allow-removals wasn't passed."
    // Example: tn_fax deleted from the YAML plus a label change -> the output ends with
    // "1 item(s) live but missing from the YAML were kept: control 'tn_fax' (section 'general/details') — pass --allow-removals to remove them."
    // Code path: ImportFormCommand (via ImportRunner.RunAsync) prints the kept items from FormImportPreview.PatchReport.WouldRemove after the publish step.
    [Fact]
    [Trait("Requirement", "REQ-7")]
    public async Task FormImport_FieldDeletedFromTheYamlAndNoAllowRemovals_EndsWithTheKeptItemsLineAfterPublished()
    {
        var (_, output, _) = await ImportAsync(FaxDeletedAndEmailRenamed());

        Expect.Contains(PublishedMarker, output, $"The label change should have been imported and published. Output: <{output}>");
        Expect.Equal(
            "1 item(s) live but missing from the YAML were kept: control 'tn_fax' (section 'general/details') — pass --allow-removals to remove them.",
            LastLineOf(output),
            $"REQ-7: the run should end with the kept-items summary naming control 'tn_fax', using the same wording as the no-change message. Output: <{output}>");
    }

    // REQ-7: the summary comes "After 'Published.'", not before "Importing..." or in the middle of the diff.
    // Code path: as above; the line is printed once publishing has finished.
    [Fact]
    [Trait("Requirement", "REQ-7")]
    public async Task FormImport_FieldDeletedFromTheYamlAndNoAllowRemovals_PrintsTheKeptItemsLineOnlyAfterPublished()
    {
        var (_, output, _) = await ImportAsync(FaxDeletedAndEmailRenamed());

        var published = output.LastIndexOf(PublishedMarker, StringComparison.Ordinal);
        var kept = output.IndexOf(KeptMarker, StringComparison.Ordinal);
        Expect.True(published >= 0, $"The form should have been published. Output: <{output}>");
        Expect.True(kept > published, $"REQ-7: the kept-items line should come after 'Published.' (published at {published}, kept line at {kept}). Output: <{output}>");
    }

    // REQ-7: "...lists every item kept".
    // Example: tn_fax and tn_phone both deleted -> one summary, "2 item(s) ... kept:", naming both controls.
    // Code path: ImportFormCommand's summary over every entry of FormImportPreview.PatchReport.WouldRemove.
    [Fact]
    [Trait("Requirement", "REQ-7")]
    public async Task FormImport_TwoFieldsDeletedFromTheYamlAndNoAllowRemovals_ListsBothInOneKeptItemsLine()
    {
        var (_, output, _) = await ImportAsync(FaxAndPhoneDeletedAndEmailRenamed());

        var line = KeptLineOf(output);
        Expect.True(line.Length > 0, $"REQ-7: the run should print one kept-items line after publishing, but printed none. Output: <{output}>");
        Expect.True(line.StartsWith("2 item(s) live but missing from the YAML were kept: ", StringComparison.Ordinal), $"REQ-7: the summary should count both kept items. Line: <{line}>. Output: <{output}>");
        Expect.Contains("control 'tn_fax'", line, $"REQ-7: the summary should name control 'tn_fax'. Line: <{line}>");
        Expect.Contains("control 'tn_phone'", line, $"REQ-7: the summary should name control 'tn_phone'. Line: <{line}>");
        Expect.True(line.EndsWith("— pass --allow-removals to remove them.", StringComparison.Ordinal), $"REQ-7: the summary should end with the existing 'pass --allow-removals' hint. Line: <{line}>");
    }

    // REQ-7: "...and still exits 0." Keeping items is the designed behaviour, not a failure.
    // Code path: ImportFormCommand.RunAsync returning ImportRunner's exit code, unaffected by the kept items.
    [Fact]
    [Trait("Requirement", "REQ-7")]
    public async Task FormImport_FieldDeletedFromTheYamlAndNoAllowRemovals_StillExitsZero()
    {
        var (exitCode, output, client) = await ImportAsync(FaxDeletedAndEmailRenamed());

        Expect.Contains(KeptMarker, output, $"REQ-7: the run should list what it kept, so this test is about a run that kept something. Output: <{output}>");
        Expect.Equal(0, exitCode, $"REQ-7: keeping an item is not a failure, so the exit code should stay 0. Output: <{output}>");
        Expect.Equal(1, client.UpdateSystemFormXmlCalls.Count, "The import should still have written the form.");
    }

    // REQ-8: "No kept-items line is printed when nothing was kept."
    // Example: label change only -> the output ends at "Published."
    // Code path: ImportFormCommand prints the summary only when FormImportPreview.PatchReport.WouldRemove is non-empty.
    [Fact]
    [Trait("Requirement", "REQ-8")]
    public async Task FormImport_LabelChangeOnly_EndsAtPublishedWithNoKeptItemsLine()
    {
        var (exitCode, output, _) = await ImportAsync(EmailRenamedOnly());

        Expect.Equal(0, exitCode, $"The import should succeed. Output: <{output}>");
        Expect.Equal(PublishedMarker, LastLineOf(output), $"REQ-8: with nothing kept the output should end at 'Published.'. Output: <{output}>");
        Expect.True(!output.Contains(KeptMarker, StringComparison.Ordinal), $"REQ-8: no kept-items line should be printed when nothing was kept. Output: <{output}>");
    }

    // REQ-8: with --allow-removals the item is removed, not kept, so there is nothing to list.
    // Code path: as above; with AllowRemovals the removed item is not a kept one.
    [Fact]
    [Trait("Requirement", "REQ-8")]
    public async Task FormImport_FieldDeletedFromTheYamlWithAllowRemovals_EndsAtPublishedWithNoKeptItemsLine()
    {
        var (exitCode, output, _) = await ImportAsync(FaxDeletedAndEmailRenamed(), "--allow-removals");

        Expect.Equal(0, exitCode, $"The import should succeed. Output: <{output}>");
        Expect.Equal(PublishedMarker, LastLineOf(output), $"REQ-8: the field was removed rather than kept, so the output should end at 'Published.'. Output: <{output}>");
        Expect.True(!output.Contains(KeptMarker, StringComparison.Ordinal), $"REQ-8: nothing was kept under --allow-removals, so no kept-items line should be printed. Output: <{output}>");
    }
}
