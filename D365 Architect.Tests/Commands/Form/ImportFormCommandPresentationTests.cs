using System.Xml.Linq;
using D365Architect.Services.Conversion;
using D365Architect.Services.Conversion.Models;
using D365Architect.Services.Dataverse;
using D365Architect.Tests.TestSupport;
using Xunit;
using static D365Architect.Tests.TestSupport.FormPatchFixtures;

namespace D365Architect.Tests.Commands.Form;

/// <summary>
/// Issue #100, REQ-4 - <c>form import</c> as a user meets it when only the form's presentation differs: the real command tree,
/// import runner and <see cref="FormImportService"/> run; only Dataverse (<see cref="FakeDataverseClient"/>), sign-in and the
/// console are faked. The live form is <see cref="SmallLive"/> and the YAML is that same form unchanged apart from
/// <c>formPresentation</c>, so presentation is the only possible difference.
///
/// The plan is expected to show the change as a line naming <c>formPresentation</c> with the live and new names
/// (ClassicForm, AirForm); the exact wording is the developer's choice, so these tests look for those three words.
/// In the "Console" collection because the command tree writes to <c>AnsiConsole.Console</c>.
/// </summary>
[Collection(ConsoleCollection.Name)]
public sealed class ImportFormCommandPresentationTests : IDisposable
{
    private readonly TempDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    private async Task<(int ExitCode, string Output, FakeDataverseClient Client)> ImportAsync(int livePresentation, string? yamlPresentation, params string[] extraArguments)
    {
        var yaml = ModelOf(SmallLive()).With(nameof(FormDefinition.FormPresentation), yamlPresentation);
        var path = _directory.File("form.form.yml");
        File.WriteAllText(path, FormYamlSerializer.ToYaml(yaml));

        using var console = new ConsoleHarness(); // --yes and --whatif never prompt
        var host = FormCliHost.SignedIn();
        host.Client.SystemForm = new ExistingSystemForm(SmallFormId, SmallLive().ToString(SaveOptions.DisableFormatting), "tn_test", SmallFormName, FormPresentation: livePresentation);

        var exitCode = await host.RunAsync(console, ["form", "import", "--input", path, .. extraArguments]);
        return (exitCode, console.Output, host.Client);
    }

    // REQ-4 "existing classic form, YAML without `formPresentation`: `--whatif` shows the change to modern".
    // Code path: ImportFormCommand's ImportFlowSpec (SkipBeforePrinting/PrintChanges) over a FormImportPreview whose presentation differs.
    [Fact]
    [Trait("Feature", "form-presentation")]
    [Trait("Requirement", "REQ-4")]
    public async Task FormImport_WhatIfOnAClassicFormWhoseYamlHasNoFormPresentation_ShowsTheChangeToModernAndWritesNothing()
    {
        var (exitCode, output, client) = await ImportAsync(livePresentation: 0, yamlPresentation: null, "--whatif");

        Expect.Equal(0, exitCode, $"REQ-4: --whatif should succeed. Output: <{output}>");
        Expect.True(!output.Contains("Nothing to import", StringComparison.OrdinalIgnoreCase), $"REQ-4: a presentation change is not 'nothing to import'. Output: <{output}>");
        Expect.Contains("formPresentation", output, "REQ-4: the plan should name the formPresentation property that changes.");
        Expect.Contains("ClassicForm", output, "REQ-4: the plan should show the live value (ClassicForm).");
        Expect.Contains("AirForm", output, "REQ-4: the plan should show the new value (AirForm, modern).");
        Expect.Empty(client.UpdateSystemFormPresentationCalls, "REQ-4: --whatif must not write the presentation.");
        Expect.Empty(client.UpdateSystemFormXmlCalls, "REQ-4: --whatif must not write the form.");
    }

    // REQ-4 "the import writes 1".
    [Fact]
    [Trait("Feature", "form-presentation")]
    [Trait("Requirement", "REQ-4")]
    public async Task FormImport_YesOnAClassicFormWhoseYamlHasNoFormPresentation_WritesFormPresentation1()
    {
        var (exitCode, output, client) = await ImportAsync(livePresentation: 0, yamlPresentation: null, "--yes");

        Expect.Equal(0, exitCode, $"REQ-4: the import should succeed. Output: <{output}>");
        var write = Assert.Single(client.UpdateSystemFormPresentationCalls);
        Expect.Equal(SmallFormId, write.FormId, "REQ-4: the presentation should be written to the existing form.");
        Expect.Equal(1, write.FormPresentation, "REQ-4: leaving formPresentation out of the YAML of a classic form should write formpresentation = 1.");
    }

    // REQ-4: leaving it out means modern, so a form that already is modern has nothing to import.
    [Fact]
    [Trait("Feature", "form-presentation")]
    [Trait("Requirement", "REQ-4")]
    public async Task FormImport_YesOnAModernFormWhoseYamlHasNoFormPresentation_HasNothingToImport()
    {
        var (exitCode, output, client) = await ImportAsync(livePresentation: 1, yamlPresentation: null, "--yes");

        Expect.Equal(0, exitCode, $"REQ-4: the import should succeed. Output: <{output}>");
        Expect.Contains("Nothing to import", output, "REQ-4: an already-modern form with no formPresentation in the YAML should report nothing to import.");
        Expect.Empty(client.UpdateSystemFormPresentationCalls, "REQ-4: no presentation write should be made.");
    }

    // REQ-4 the other way: the YAML asks for classic on a modern form; the plan names both, and the import writes 0.
    [Fact]
    [Trait("Feature", "form-presentation")]
    [Trait("Requirement", "REQ-4")]
    public async Task FormImport_YesOnAModernFormWhoseYamlSaysClassicForm_ShowsTheChangeAndWritesFormPresentation0()
    {
        var (exitCode, output, client) = await ImportAsync(livePresentation: 1, yamlPresentation: "ClassicForm", "--yes");

        Expect.Equal(0, exitCode, $"REQ-4: the import should succeed. Output: <{output}>");
        Expect.Contains("formPresentation", output, "REQ-4: the plan should name the formPresentation property that changes.");
        Expect.Equal(0, Assert.Single(client.UpdateSystemFormPresentationCalls).FormPresentation, "REQ-4: formPresentation: ClassicForm should be written as formpresentation = 0.");
    }
}
