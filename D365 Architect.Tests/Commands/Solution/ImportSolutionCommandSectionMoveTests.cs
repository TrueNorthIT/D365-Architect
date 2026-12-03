using System.Xml.Linq;
using D365Architect.Commands;
using D365Architect.Commands.Solution;
using D365Architect.Services.Conversion;
using D365Architect.Services.Conversion.Models;
using D365Architect.Services.Dataverse;
using D365Architect.Tests.TestSupport;
using Xunit;
using static D365Architect.Tests.TestSupport.FormPatchFixtures;
using static D365Architect.Tests.TestSupport.TeamFormFixtures;

namespace D365Architect.Tests.Commands.Solution;

/// <summary>
/// Issue #102 through <c>solution import</c>: a form file that moves the Team form's "Description" section to another
/// column of its tab (alone, or with an edit) is a change like any other: it is applied without
/// <c>--allow-unexpected</c> and the section is written once, in its new column, keeping its id. Runs
/// <see cref="ImportSolutionCommand.RunAsync"/> over a solution folder with only Dataverse
/// (<see cref="FakeDataverseClient"/>), sign-in and the console faked.
/// In the "Console" collection because it swaps <c>AnsiConsole.Console</c>; a prompt nobody answered fails the test.
/// </summary>
[Collection(ConsoleCollection.Name)]
public sealed class ImportSolutionCommandSectionMoveTests : IDisposable
{
    private const string Solution = "TNCore";
    private const string UnexpectedMessage = "outside what the YAML changed";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "d365architect-tests", Guid.NewGuid().ToString("N"));

    public ImportSolutionCommandSectionMoveTests() => Directory.CreateDirectory(Path.Combine(_root, "team"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private async Task<(int ExitCode, string Output, FakeDataverseClient Client)> ImportAsync(FormDefinition yaml)
    {
        File.WriteAllText(Path.Combine(_root, "team", $"{TeamFormName}.form.yml"), FormYamlSerializer.ToYaml(yaml));

        using var console = new ConsoleHarness();
        var client = new FakeDataverseClient
        {
            EntityExists = _ => true,
            SystemForm = new ExistingSystemForm(TeamFormId, TeamLive().ToString(SaveOptions.DisableFormatting), "team", TeamFormName),
        };
        var command = new ImportSolutionCommand(
            new TableCreateService(client),
            new TableImportService(client, new EntityJsonDefinitionReader(), new AttributeOptionSetFetcher(client)),
            new ViewImportService(client),
            new FormImportService(client, new FormJsonDefinitionReader()),
            new GlobalChoiceImportService(client),
            new SecurityImportService(client),
            new ImportRunner(new FakeAuthenticationService()));

        var exitCode = await command.RunAsync(new ImportSolutionCommand.Settings { Input = _root, Solution = Solution, Yes = true }, CancellationToken.None);
        return (exitCode, console.Output, client);
    }

    private static XElement Written(FakeDataverseClient client) => XElement.Parse(Assert.Single(client.UpdateSystemFormXmlCalls).FormXml);

    [Fact]
    public async Task SolutionImport_SectionMovedToAnotherColumnOfTheSameTab_AppliesItWithoutAllowUnexpected()
    {
        var (exitCode, output, client) = await ImportAsync(TeamModelOf(TeamLive()).WithSectionMovedTo("Description", "general", columnNumber: 2));

        Expect.Equal(0, exitCode, $"A section moved to another column should import without --allow-unexpected. Output: <{output}>");
        Expect.True(!output.Contains(UnexpectedMessage, StringComparison.Ordinal), $"The move is what the YAML asked for. Output: <{output}>");
        Assert.True(client.UpdateSystemFormXmlCalls.Count == 1, $"The form should be written once. Output: <{output}>");
        var written = Written(client);
        Expect.Sequence(["general/2"], WhereIs(written, "Description"), "'Description' should be written once, in column 2 of tab 'general'.");
        Expect.Equal("{510EDF68-06A4-4C18-8DE1-150251BD0A19}",
            (string?)written.Descendants("section").Single(element => (string?)element.Attribute("name") == "Description").Attribute("id"),
            "A moved section keeps its id.");
    }

    [Fact]
    public async Task SolutionImport_SectionMovedToAnotherColumnAndRelabelled_AppliesBothWithoutAllowUnexpected()
    {
        var yaml = TeamModelOf(TeamLive())
            .WithSectionMovedTo("Description", "general", columnNumber: 2)
            .EditSection("general", "Description", section => section.With(nameof(FormSection.Label), "ABOUT THIS TEAM"));

        var (exitCode, output, client) = await ImportAsync(yaml);

        Expect.Equal(0, exitCode, $"A moved and relabelled section should import without --allow-unexpected. Output: <{output}>");
        Expect.True(!output.Contains(UnexpectedMessage, StringComparison.Ordinal), $"Neither the move nor the edit is outside what the YAML changed. Output: <{output}>");
        Assert.True(client.UpdateSystemFormXmlCalls.Count == 1, $"The form should be written once. Output: <{output}>");
        var written = Written(client);
        Expect.Sequence(["general/2"], WhereIs(written, "Description"), "'Description' should be written once, in column 2 of tab 'general'.");
        Expect.Equal("ABOUT THIS TEAM",
            (string?)written.Descendants("section").Single(element => (string?)element.Attribute("name") == "Description").Element("labels")?.Element("label")?.Attribute("description"),
            "The edit should be written.");
    }
}
