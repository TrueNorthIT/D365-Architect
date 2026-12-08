using System.Text.Json.Nodes;
using D365Architect.Commands;
using D365Architect.Tests.TestSupport;
using Spectre.Console.Cli;
using Xunit;

namespace D365Architect.Tests.Commands.Ribbon;

/// <summary>
/// The command-line surface of the ribbon asset (<c>docs/ribbon-design.md</c>, "CLI surface" and "JSON schema"), driven through a real <see cref="CommandApp"/> configured by
/// <see cref="CommandAppConfiguration"/> (as <c>Program.cs</c> uses it), the same way <c>SecurityCommandLineTests</c> does: the <c>ribbon</c> branch offers
/// <c>list</c>, <c>export</c> and <c>import</c> with their options (REQ-1, REQ-2, REQ-13, REQ-14, REQ-18, REQ-19), and REQ-20 <c>schema export --for ribbon</c> writes the JSON schema.
/// In the "Console" collection because it swaps <c>AnsiConsole.Console</c>.
/// </summary>
[Collection(ConsoleCollection.Name)]
[Trait("Feature", "ribbons")]
public sealed class RibbonCommandLineTests : IDisposable
{
    private readonly TempDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    private static CommandApp BuildApp(ConsoleHarness console)
    {
        var app = new CommandApp();
        app.Configure(config =>
        {
            config.ConfigureConsole(console.Console);
            CommandAppConfiguration.Configure(config);
        });
        return app;
    }

    public static TheoryData<string, string, string> OptionsOffered => new()
    {
        { "list", "--table", "REQ-1: ribbon list --table names the table." },
        { "list", "--ribbon", "REQ-1: ribbon list --ribbon limits to form, homeGrid or subGrid." },
        { "export", "--table", "REQ-2: ribbon export --table names the table." },
        { "export", "--output", "REQ-2: ribbon export writes <dir>/<table>.ribbon.yml under --output." },
        { "export", "--solution", "REQ-18: ribbon export --solution chooses the temporary solution's publisher." },
        { "export", "--publisher", "REQ-18: ribbon export --publisher chooses the temporary solution's publisher." },
        { "import", "--input", "REQ-13: ribbon import --input takes the *.ribbon.yml file." },
        { "import", "--solution", "REQ-19: ribbon import --solution names the solution the ribbon becomes part of." },
        { "import", "--publisher", "REQ-18: ribbon import --publisher is required without --solution." },
        { "import", "--whatif", "REQ-13: ribbon import --whatif shows the diff and writes nothing." },
        { "import", "--yes", "REQ-13: ribbon import --yes skips the prompt." },
        { "import", "--no-publish", "REQ-18: ribbon import --no-publish skips publishing." },
        { "import", "--allow-removals", "REQ-14: ribbon import --allow-removals lets live fragments the file doesn't claim be removed." },
    };

    // Code path: the [CommandOption] attributes on the ribbon list/export/import Settings, registered by the ribbon branch in CommandAppConfiguration.
    [Theory]
    [Trait("Requirement", "REQ-13")]
    [MemberData(nameof(OptionsOffered))]
    public async Task RibbonCommand_OffersTheOption(string command, string option, string because)
    {
        using var console = new ConsoleHarness();

        var exitCode = await BuildApp(console).RunAsync(["ribbon", command, "--help"]);

        Expect.Equal(0, exitCode, $"'ribbon {command} --help' should succeed. Output: <{console.Output}>");
        Expect.Contains(option, console.Output, $"{because} 'ribbon {command}' should offer {option}.");
    }

    [Fact]
    [Trait("Requirement", "REQ-1")]
    public async Task Ribbon_OffersListExportAndImport()
    {
        using var console = new ConsoleHarness();

        var exitCode = await BuildApp(console).RunAsync(["ribbon", "--help"]);

        Expect.Equal(0, exitCode, $"'ribbon --help' should succeed. Output: <{console.Output}>");
        foreach (var command in new[] { "list", "export", "import" })
        {
            Expect.Contains(command, console.Output, $"REQ-1: the ribbon branch should offer '{command}'.");
        }
    }

    // REQ-20: "`schema export --for ribbon` produces a JSON schema": written to --output, a YAML mapping at the top level.
    [Fact]
    [Trait("Requirement", "REQ-20")]
    public async Task SchemaExport_ForRibbon_WritesAJsonSchema()
    {
        using var console = new ConsoleHarness();
        var output = _directory.File("ribbon.schema.json");

        var exitCode = await BuildApp(console).RunAsync(["schema", "export", "--for", "ribbon", "--output", output]);

        Expect.Equal(0, exitCode, $"REQ-20: 'schema export --for ribbon' should succeed. Output: <{console.Output}>");
        Expect.True(File.Exists(output), $"REQ-20: the schema should be written to '{output}'.");
        var schema = JsonNode.Parse(File.ReadAllText(output))!;
        Expect.Equal("https://json-schema.org/draft/2020-12/schema", (string)schema["$schema"]!, "REQ-20: the file should be a JSON Schema.");
        Expect.Equal("object", (string)schema["type"]!, "REQ-20: a ribbon file is a YAML mapping at the top level.");
    }

    // REQ-20: the written schema is the one that flags `ribbon: forms`.
    [Fact]
    [Trait("Requirement", "REQ-20")]
    public async Task SchemaExport_ForRibbon_RestrictsTheRibbonNameToFormHomeGridAndSubGrid()
    {
        using var console = new ConsoleHarness();
        var output = _directory.File("ribbon.schema.json");

        var exitCode = await BuildApp(console).RunAsync(["schema", "export", "--for", "ribbon", "--output", output]);

        Expect.True(exitCode == 0 && File.Exists(output), $"REQ-20: schema export --for ribbon should write the schema. Exit code {exitCode}. Output: <{console.Output}>");
        var names = JsonNode.Parse(File.ReadAllText(output))!["properties"]!["ribbons"]!["items"]!["properties"]!["ribbon"]!["enum"]!.AsArray().Select(value => (string)value!).OrderBy(name => name, StringComparer.Ordinal).ToList();
        Expect.Sequence(["form", "homeGrid", "subGrid"], names, "REQ-20: ribbon should accept only form, homeGrid or subGrid, so an editor flags 'ribbon: forms'.");
    }

    // The error for an unknown --for names the valid asset types, including ribbon.
    [Fact]
    [Trait("Requirement", "REQ-20")]
    public async Task SchemaExport_ForAnUnknownTypeInsteadOfRibbon_StillFailsListingRibbonAmongTheValidTypes()
    {
        using var console = new ConsoleHarness();

        var exitCode = await BuildApp(console).RunAsync(["schema", "export", "--for", "nothing", "--output", _directory.File("x.json")]);

        Expect.True(exitCode != 0, "an unknown asset type should fail.");
        Expect.Contains("ribbon", console.Output, "REQ-20: the list of valid asset types should include 'ribbon'.");
    }
}
