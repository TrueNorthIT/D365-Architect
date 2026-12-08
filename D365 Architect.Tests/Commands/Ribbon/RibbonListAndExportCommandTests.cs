using D365Architect.Services.Conversion;
using D365Architect.Services.Conversion.Models;
using D365Architect.Tests.TestSupport;
using Xunit;
using static D365Architect.Tests.TestSupport.RibbonFixtures;

namespace D365Architect.Tests.Commands.Ribbon;

/// <summary>
/// <c>ribbon list</c> (REQ-1) and <c>ribbon export</c> (REQ-2, REQ-13) through the real command tree (<see cref="RibbonCliHost"/>) with the ribbon gateway faked
/// (<see cref="FakeRibbonSolutionGateway"/>, real fixtures of the fictional table tn_example). <c>docs/ribbon-design.md</c>, "CLI surface": <c>list</c> prints the
/// effective ribbon tree (tabs, then groups, then controls with flyout items indented; id, raw label, sequence and command id), <c>export</c> writes
/// <c>&lt;dir&gt;/&lt;table&gt;.ribbon.yml</c> holding only the table's own diff, and says so, writing nothing, when the diff is empty.
/// In the "Console" collection because it swaps <c>AnsiConsole.Console</c>.
/// </summary>
[Collection(ConsoleCollection.Name)]
[Trait("Feature", "ribbons")]
public sealed class RibbonListAndExportCommandTests : IDisposable
{
    private readonly TempDirectory _output = new();

    private const string Table = RibbonFixtures.Table;

    public void Dispose() => _output.Dispose();

    private static RibbonCliHost Host(FakeRibbonSolutionGateway? gateway = null) => new() { Gateway = gateway ?? new FakeRibbonSolutionGateway() };

    // ---- ribbon list (REQ-1) ----

    // REQ-1: "`ribbon list` reads the effective ribbon": by default all three ribbons.
    // Code path: the ribbon list command -> IRibbonSolutionGateway.GetEffectiveRibbonAsync for each location.
    [Fact]
    [Trait("Requirement", "REQ-1")]
    public async Task RibbonList_ByDefault_ReadsAndShowsTheFormHomeGridAndSubGridRibbons()
    {
        using var console = new ConsoleHarness();
        var gateway = new FakeRibbonSolutionGateway();

        var exitCode = await Host(gateway).RunAsync(console, "ribbon", "list", "--table", Table);

        Expect.Equal(0, exitCode, $"REQ-1: ribbon list should succeed. Output: <{console.Output}>");
        Expect.Sequence([RibbonLocations.Form, RibbonLocations.HomeGrid, RibbonLocations.SubGrid], gateway.EffectiveCalls.Select(call => call.Location).OrderBy(location => location == RibbonLocations.Form ? 0 : location == RibbonLocations.HomeGrid ? 1 : 2).ToList(), "REQ-1: all three ribbons are read by default.");
        foreach (var tab in new[] { MainTab, "Mscrm.HomepageGrid.tn_example.MainTab", "Mscrm.SubGrid.tn_example.MainTab" })
        {
            Expect.Contains(tab, console.Output, $"REQ-1: the output should show the tab {tab}.");
        }
    }

    // REQ-1: the tree: tab, then its groups, then each group's controls; each control with id, label, sequence and command.
    [Fact]
    [Trait("Requirement", "REQ-1")]
    public async Task RibbonList_PrintsTheTreeOfTabGroupAndControlWithIdLabelSequenceAndCommand()
    {
        using var console = new ConsoleHarness();

        await Host().RunAsync(console, "ribbon", "list", "--table", Table, "--ribbon", "form");

        var output = console.Output;
        var tab = output.IndexOf(MainTab, StringComparison.Ordinal);
        var group = output.IndexOf(SaveGroup, StringComparison.Ordinal);
        var control = output.IndexOf(SaveAndClose, StringComparison.Ordinal);
        Expect.True(tab >= 0 && group > tab && control > group, $"REQ-1: the tab, its group and the group's control should appear in that order. Positions: tab {tab}, group {group}, control {control}. Output: <{output}>");
        var line = output.Split('\n').First(text => text.Contains(SaveAndClose, StringComparison.Ordinal));
        Expect.Contains("30", line, "REQ-1: the control's line should show its sequence (30).");
        Expect.Contains("Mscrm.SaveAndClosePrimary", line, "REQ-1: and its command id.");
        Expect.Contains("$Resources:Ribbon.Form.MainTab.Save.SaveAndClose", line, "REQ-1: and its label as given (a $Resources: token is shown raw).");
    }

    // REQ-1: flyout items are listed under their flyout, indented.
    [Fact]
    [Trait("Requirement", "REQ-1")]
    public async Task RibbonList_AFlyoutsItemsAreIndentedUnderIt()
    {
        using var console = new ConsoleHarness();

        await Host().RunAsync(console, "ribbon", "list", "--table", Table, "--ribbon", "form");

        var lines = console.Output.Split('\n');
        var flyout = lines.First(text => text.Contains("Mscrm.Form.tn_example.AddConnection ", StringComparison.Ordinal) || text.TrimEnd().EndsWith("Mscrm.Form.tn_example.AddConnection", StringComparison.Ordinal));
        var item = lines.First(text => text.Contains("Mscrm.Form.tn_example.AddConnectionNew", StringComparison.Ordinal));
        static int Indent(string text) => text.Length - text.TrimStart().Length;
        Expect.True(Array.IndexOf(lines, item) > Array.IndexOf(lines, flyout) && Indent(item) > Indent(flyout), $"REQ-1: the menu item should come after its flyout and be indented further. Flyout: <{flyout}>. Item: <{item}>.");
    }

    [Fact]
    [Trait("Requirement", "REQ-1")]
    public async Task RibbonList_WithARibbonOption_ReadsOnlyThatRibbon()
    {
        using var console = new ConsoleHarness();
        var gateway = new FakeRibbonSolutionGateway();

        var exitCode = await Host(gateway).RunAsync(console, "ribbon", "list", "--table", Table, "--ribbon", "subGrid");

        Expect.Equal(0, exitCode, $"REQ-1: ribbon list --ribbon subGrid should succeed. Output: <{console.Output}>");
        Expect.Sequence([(Table, RibbonLocations.SubGrid)], gateway.EffectiveCalls, "REQ-1: only the subgrid ribbon is read.");
        Expect.Contains("Mscrm.SubGrid.tn_example.MainTab", console.Output, "REQ-1: and shown.");
    }

    [Fact]
    [Trait("Requirement", "REQ-17")]
    public async Task RibbonList_AnUnknownRibbonName_FailsNamingTheValidOnes()
    {
        using var console = new ConsoleHarness();

        var exitCode = await Host().RunAsync(console, "ribbon", "list", "--table", Table, "--ribbon", "forms");

        Expect.True(exitCode != 0, $"REQ-17: an unknown ribbon should fail. Output: <{console.Output}>");
        Expect.Contains("homeGrid", console.Output, "REQ-17: the message should list the valid ribbons.");
    }

    // ---- ribbon export (REQ-2) ----

    private string ExportedFile => Path.Combine(_output.Path, "tn_example.ribbon.yml");

    // REQ-2: "`ribbon export` writes only what the table's own unmanaged diff contains" to <dir>/<table>.ribbon.yml.
    // Code path: the ribbon export command -> IRibbonExportService.ExportAsync -> RibbonYamlSerializer.
    [Fact]
    [Trait("Requirement", "REQ-2")]
    public async Task RibbonExport_AWrittenFile_HoldsTheTablesOwnCustomisationsAsYaml()
    {
        using var console = new ConsoleHarness();
        var gateway = new FakeRibbonSolutionGateway { LiveDiff = LiveDiffBasic() };

        var exitCode = await Host(gateway).RunAsync(console, "ribbon", "export", "--table", Table, "--output", _output.Path, "--publisher", "tnexample");

        Expect.Equal(0, exitCode, $"REQ-2: ribbon export should succeed. Output: <{console.Output}>");
        Expect.True(File.Exists(ExportedFile), $"REQ-2: the file should be {ExportedFile}. Files: <{string.Join(", ", Directory.GetFiles(_output.Path))}>.");
        var definition = RibbonYamlDeserializer.FromYaml(File.ReadAllText(ExportedFile));
        Expect.Equal(Table, definition.Table, "REQ-2: the file names the table.");
        Expect.True(definition.Ribbons!.Single(ribbon => ribbon.Ribbon == RibbonLocations.Form).Buttons!.Any(button => button.Id == "tn.tn_example.Form.Sample"), "REQ-2: the table's own form button is in the file.");
    }

    // REQ-2 with REQ-16: the file written is what import reads back with no changes.
    [Fact]
    [Trait("Requirement", "REQ-2")]
    public async Task RibbonExport_TheFileItWrites_MergesBackIntoTheSameDiffWithNoChanges()
    {
        using var console = new ConsoleHarness();
        var gateway = new FakeRibbonSolutionGateway { LiveDiff = LiveDiffFull() };
        await Host(gateway).RunAsync(console, "ribbon", "export", "--table", Table, "--output", _output.Path, "--publisher", "tnexample");

        var result = Merge(RibbonYamlDeserializer.FromYaml(File.ReadAllText(ExportedFile)), LiveDiffFull(), liveDiffApplied: true);

        Expect.True(result.Errors.Count == 0 && !result.HasChanges, $"REQ-2/REQ-16: exporting then importing should change nothing. Errors: <{Describe(result.Errors)}>. Plan: <{string.Join(" | ", result.Plan.Select(i => $"{i.Action} {i.FragmentKey}"))}>.");
    }

    // REQ-2: "An empty diff writes no file." and the command says so.
    [Fact]
    [Trait("Requirement", "REQ-2")]
    public async Task RibbonExport_ATableWithNoCustomisations_SaysSoAndWritesNoFile()
    {
        using var console = new ConsoleHarness();

        var exitCode = await Host().RunAsync(console, "ribbon", "export", "--table", Table, "--output", _output.Path, "--publisher", "tnexample");

        Expect.Equal(0, exitCode, $"REQ-2: an empty ribbon is not an error. Output: <{console.Output}>");
        Expect.Contains("tn_example has no ribbon customisations", console.Output, "REQ-2: the command should say the table has no ribbon customisations.");
        Expect.True(!File.Exists(ExportedFile), "REQ-2: and write no file.");
    }

    // "--solution/--publisher only choose the temporary solution's publisher" (a read).
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task RibbonExport_SolutionAndPublisher_OnlyChooseThePublisherOfTheTemporarySolution()
    {
        using var console = new ConsoleHarness();
        var gateway = new FakeRibbonSolutionGateway { LiveDiff = LiveDiffBasic() };

        await Host(gateway).RunAsync(console, "ribbon", "export", "--table", Table, "--output", _output.Path, "--solution", "qadsolution", "--publisher", "tnexample");

        Expect.Sequence([("qadsolution", (string?)"tnexample", false)], gateway.ResolveCalls, "REQ-18: both are passed on, for a read.");
        Expect.Equal(0, gateway.Written.Count, "REQ-18: an export never writes to Dataverse.");
    }

    // Open question 15: an export with neither is still possible (it reads with the Default solution's publisher).
    [Fact]
    [Trait("Requirement", "REQ-2")]
    public async Task RibbonExport_WithNeitherSolutionNorPublisher_StillExports()
    {
        using var console = new ConsoleHarness();
        var gateway = new FakeRibbonSolutionGateway { LiveDiff = LiveDiffBasic() };

        var exitCode = await Host(gateway).RunAsync(console, "ribbon", "export", "--table", Table, "--output", _output.Path);

        Expect.Equal(0, exitCode, $"REQ-2: a read needs no publisher option. Output: <{console.Output}>");
        Expect.Sequence([((string?)null, (string?)null, false)], gateway.ResolveCalls, "REQ-2: the read resolves the Default solution's publisher.");
        Expect.True(File.Exists(ExportedFile), "REQ-2: the file is written.");
    }

    // REQ-17 error 26: a table that doesn't exist is named.
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public async Task RibbonExport_ATableThatDoesNotExist_FailsNamingIt()
    {
        using var console = new ConsoleHarness();
        var gateway = new FakeRibbonSolutionGateway { TableExists = false };

        var exitCode = await Host(gateway).RunAsync(console, "ribbon", "export", "--table", "tn_nothing", "--output", _output.Path, "--publisher", "tnexample");

        Expect.True(exitCode != 0, $"REQ-17: a missing table should fail. Output: <{console.Output}>");
        Expect.Contains("tn_nothing", console.Output, "REQ-17: the output should name the table.");
    }
}
