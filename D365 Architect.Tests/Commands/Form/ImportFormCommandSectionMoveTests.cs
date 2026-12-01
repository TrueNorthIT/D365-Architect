using System.Xml.Linq;
using D365Architect.Services.Conversion;
using D365Architect.Services.Conversion.Models;
using D365Architect.Services.Dataverse;
using D365Architect.Tests.TestSupport;
using Xunit;
using static D365Architect.Tests.TestSupport.TeamFormFixtures;

namespace D365Architect.Tests.Commands.Form;

/// <summary>
/// Issue #102 as a user meets it: <c>form import --input team.form.yml --yes</c> on a form whose YAML moves a section to
/// another column of the same tab (REQ-5) or to a different tab (REQ-6) must write the form without
/// <c>--allow-unexpected</c>. Confirmed live on 1.2.0: moving the Team form's "Description" section from column 1 to
/// column 2 printed "2 change(s) outside what the YAML changed" and refused the import. The real command tree, import
/// runner and <see cref="FormImportService"/> run; only Dataverse (<see cref="FakeDataverseClient"/>), sign-in and the
/// console are faked. The live form is <see cref="TeamFormFixtures.TeamLive"/>.
/// In the "Console" collection because the command tree writes to <c>AnsiConsole.Console</c>.
/// </summary>
[Collection(ConsoleCollection.Name)]
public sealed class ImportFormCommandSectionMoveTests : IDisposable
{
    private const string UnexpectedMessage = "outside what the YAML changed";

    private readonly TempDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    /// <summary>Runs <c>form import --input &lt;yaml&gt; --yes</c> plus <paramref name="extraArguments"/> against the Team form.</summary>
    private async Task<(int ExitCode, string Output, FakeDataverseClient Client)> ImportAsync(FormDefinition yaml, params string[] extraArguments)
    {
        var path = _directory.File("team.form.yml");
        File.WriteAllText(path, FormYamlSerializer.ToYaml(yaml));

        using var console = new ConsoleHarness(); // --yes never prompts
        var host = FormCliHost.SignedIn();
        host.Client.SystemForm = new ExistingSystemForm(TeamFormId, TeamLive().ToString(SaveOptions.DisableFormatting), "team", TeamFormName);

        var exitCode = await host.RunAsync(console, ["form", "import", "--input", path, "--yes", .. extraArguments]);
        return (exitCode, console.Output, host.Client);
    }

    private static XElement Written(FakeDataverseClient client) => XElement.Parse(Assert.Single(client.UpdateSystemFormXmlCalls).FormXml);

    private static FormDefinition TeamYaml() => TeamModelOf(TeamLive());

    // ---- REQ-5: a section moved to another column of the same tab ----

    // REQ-5 "Move 'Description' from column 1 to column 2 of the Team form: the diff shows the move and the import succeeds."
    // Given that YAML and no flags, `form import` exits 0 and does not refuse with the "outside what the YAML changed" message.
    // Code path: ImportFormCommand (Commands/Form/ImportFormCommand.cs) gating on FormPatchVerifier's Unexpected list.
    [Fact]
    public async Task FormImport_SectionMovedToAnotherColumnOfTheSameTab_SucceedsWithoutAllowUnexpected()
    {
        var (exitCode, output, _) = await ImportAsync(TeamYaml().WithSectionMovedTo("Description", "general", columnNumber: 2));

        Expect.Equal(0, exitCode, $"REQ-5: moving 'Description' from column 1 to column 2 should import without --allow-unexpected. Output: <{output}>");
        Expect.True(!output.Contains(UnexpectedMessage, StringComparison.Ordinal), $"REQ-5: a section move is what the YAML asked for, so it must not be reported as a change outside what the YAML changed. Output: <{output}>");
    }

    // REQ-5: given the same import, the form written to Dataverse has "Description" once, in column 2 of tab "general",
    // with its id {510EDF68-06A4-4C18-8DE1-150251BD0A19} unchanged.
    [Fact]
    public async Task FormImport_SectionMovedToAnotherColumnOfTheSameTab_WritesItInTheNewColumnKeepingItsId()
    {
        var (_, output, client) = await ImportAsync(TeamYaml().WithSectionMovedTo("Description", "general", columnNumber: 2));

        Assert.True(client.UpdateSystemFormXmlCalls.Count == 1, $"REQ-5: the import should write the form once. Output: <{output}>");
        var written = Written(client);
        Expect.Sequence(["general/2"], WhereIs(written, "Description"), "REQ-5: 'Description' should be on the written form exactly once, in column 2 of tab 'general'.");
        Expect.Equal("{510EDF68-06A4-4C18-8DE1-150251BD0A19}",
            (string?)written.Descendants("section").Single(s => (string?)s.Attribute("name") == "Description").Attribute("id"),
            "REQ-5: moving a section must keep its id, so the form's customisation history and scripts that reference it survive.");
    }

    // ---- REQ-6: a section moved to a different tab ----

    // REQ-6 "Move a section from General to Details: the diff shows the move and the import succeeds."
    // Given 'Description' moved from tab "general" to tab "details" in the YAML and no flags, `form import` exits 0 and
    // does not refuse with the "outside what the YAML changed" message.
    [Fact]
    public async Task FormImport_SectionMovedToADifferentTab_SucceedsWithoutAllowUnexpected()
    {
        var (exitCode, output, _) = await ImportAsync(TeamYaml().WithSectionMovedTo("Description", "details", columnNumber: 1));

        Expect.Equal(0, exitCode, $"REQ-6: moving 'Description' from tab 'general' to tab 'details' should import without --allow-unexpected. Output: <{output}>");
        Expect.True(!output.Contains(UnexpectedMessage, StringComparison.Ordinal), $"REQ-6: a section move between tabs is what the YAML asked for, so it must not be reported as a change outside what the YAML changed. Output: <{output}>");
    }

    // REQ-6: given the same import, the written form has "Description" once, in tab "details", with its id unchanged.
    [Fact]
    public async Task FormImport_SectionMovedToADifferentTab_WritesItInTheNewTabKeepingItsId()
    {
        var (_, output, client) = await ImportAsync(TeamYaml().WithSectionMovedTo("Description", "details", columnNumber: 1));

        Assert.True(client.UpdateSystemFormXmlCalls.Count == 1, $"REQ-6: the import should write the form once. Output: <{output}>");
        var written = Written(client);
        Expect.Sequence(["details/1"], WhereIs(written, "Description"), "REQ-6: 'Description' should be on the written form exactly once, in tab 'details'.");
        Expect.Equal("{510EDF68-06A4-4C18-8DE1-150251BD0A19}",
            (string?)written.Descendants("section").Single(s => (string?)s.Attribute("name") == "Description").Attribute("id"),
            "REQ-6: moving a section must keep its id.");
    }

    // ---- guards: a genuine add or remove is still classified as it is today ----

    // Guard: a new section with a new name imports without any flag (it is what the YAML asked for) and is written once.
    [Fact]
    public async Task FormImport_NewSectionWithANewName_SucceedsWithoutAnyFlagAndIsWritten()
    {
        var (exitCode, output, client) = await ImportAsync(TeamYaml().WithSectionAppended(NotesSection(), "general", columnNumber: 2));

        Expect.Equal(0, exitCode, $"Guard: adding a new section should import without any flag. Output: <{output}>");
        Expect.Sequence(["general/2"], WhereIs(Written(client), "Notes"), "Guard: the new section 'Notes' should be written once, in column 2 of tab 'general'.");
    }

    // Guard: a section deleted from the YAML is listed under "would remove" and stays on the form (in its original place)
    // unless --allow-removals is passed, exactly as for a deleted field.
    [Fact]
    public async Task FormImport_SectionDeletedFromTheYaml_PlanListsItAsWouldRemoveAndItStaysOnTheForm()
    {
        // Another change is needed for there to be something to write: rename a label.
        var yaml = TeamYaml().WithoutSection("Description").EditControl("name", control => control.With(nameof(FormControl.Label), "Team name"));

        var (exitCode, output, client) = await ImportAsync(yaml);

        Expect.Equal(0, exitCode, $"Guard: the import should succeed. Output: <{output}>");
        Expect.Contains("would remove", output.ToLowerInvariant(), "Guard: a section missing from the YAML should be listed as 'would remove'.");
        Expect.Contains("Description", output, "Guard: the plan should name the section it would remove.");
        Expect.Sequence(["general/1"], WhereIs(Written(client), "Description"), "Guard: without --allow-removals the deleted section must stay on the form, where it was.");
    }

    // Guard: with --allow-removals the deleted section is removed from the written form.
    [Fact]
    public async Task FormImport_SectionDeletedFromTheYamlWithAllowRemovals_RemovesItFromTheForm()
    {
        var (exitCode, output, client) = await ImportAsync(TeamYaml().WithoutSection("Description"), "--allow-removals");

        Expect.Equal(0, exitCode, $"Guard: the import should succeed. Output: <{output}>");
        Expect.Empty(WhereIs(Written(client), "Description"), "Guard: with --allow-removals the deleted section should be removed from the form.");
    }

    // Guard (stops a name-blind fix): 'Description' deleted and a differently named 'Notes' added in another column is a
    // removal plus an addition, not a move: 'Description' is still listed as "would remove" and stays on the form.
    [Fact]
    public async Task FormImport_OneSectionDeletedAndADifferentlyNamedSectionAddedInAnotherColumn_StillListsTheDeletedOneAsWouldRemove()
    {
        var yaml = TeamYaml().WithoutSection("Description").WithSectionAppended(NotesSection(), "general", columnNumber: 2);

        var (exitCode, output, client) = await ImportAsync(yaml);

        Expect.Equal(0, exitCode, $"Guard: the import should succeed. Output: <{output}>");
        Expect.Contains("would remove", output.ToLowerInvariant(), "Guard: the deleted section should still be listed as 'would remove'.");
        var written = Written(client);
        Expect.Sequence(["general/1"], WhereIs(written, "Description"), "Guard: the deleted section is kept, in its original place; it was not 'moved' to the new section.");
        Expect.Sequence(["general/2"], WhereIs(written, "Notes"), "Guard: the new section is written.");
    }
}
