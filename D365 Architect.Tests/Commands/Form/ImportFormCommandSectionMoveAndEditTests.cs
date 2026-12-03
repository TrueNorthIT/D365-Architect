using System.Xml.Linq;
using D365Architect.Services.Conversion;
using D365Architect.Services.Conversion.Models;
using D365Architect.Services.Dataverse;
using D365Architect.Tests.TestSupport;
using Xunit;
using static D365Architect.Tests.TestSupport.FormPatchFixtures;
using static D365Architect.Tests.TestSupport.TeamFormFixtures;

namespace D365Architect.Tests.Commands.Form;

/// <summary>
/// Issue #102: <c>form import --yes</c> on a YAML that moves the Team form's "Description" section to column 2 and also
/// edits it must write the form without <c>--allow-unexpected</c>, with the section once, in its new column, keeping its
/// id and carrying the edit. Only Dataverse, sign-in and the console are faked.
/// In the "Console" collection because the command tree writes to <c>AnsiConsole.Console</c>.
/// </summary>
[Collection(ConsoleCollection.Name)]
public sealed class ImportFormCommandSectionMoveAndEditTests : IDisposable
{
    private const string UnexpectedMessage = "outside what the YAML changed";

    private readonly TempDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    [Fact]
    public async Task FormImport_SectionMovedToAnotherColumnAndRelabelled_SucceedsAndWritesTheEditInTheNewColumn()
    {
        var yaml = TeamModelOf(TeamLive())
            .WithSectionMovedTo("Description", "general", columnNumber: 2)
            .EditSection("general", "Description", section => section.With(nameof(FormSection.Label), "ABOUT THIS TEAM"));
        var path = _directory.File("team.form.yml");
        File.WriteAllText(path, FormYamlSerializer.ToYaml(yaml));

        using var console = new ConsoleHarness();
        var host = FormCliHost.SignedIn();
        host.Client.SystemForm = new ExistingSystemForm(TeamFormId, TeamLive().ToString(SaveOptions.DisableFormatting), "team", TeamFormName);

        var exitCode = await host.RunAsync(console, ["form", "import", "--input", path, "--yes"]);

        Expect.Equal(0, exitCode, $"A moved and relabelled section should import without --allow-unexpected. Output: <{console.Output}>");
        Expect.True(!console.Output.Contains(UnexpectedMessage, StringComparison.Ordinal), $"Neither the move nor the edit is outside what the YAML changed. Output: <{console.Output}>");
        var written = XElement.Parse(Assert.Single(host.Client.UpdateSystemFormXmlCalls).FormXml);
        Expect.Sequence(["general/2"], WhereIs(written, "Description"), "'Description' should be written once, in column 2 of tab 'general'.");
        var section = written.Descendants("section").Single(element => (string?)element.Attribute("name") == "Description");
        Expect.Equal("{510EDF68-06A4-4C18-8DE1-150251BD0A19}", (string?)section.Attribute("id"), "A moved section keeps its id.");
        Expect.Equal("ABOUT THIS TEAM", (string?)section.Element("labels")?.Element("label")?.Attribute("description"), "The edit should be written.");
    }
}
