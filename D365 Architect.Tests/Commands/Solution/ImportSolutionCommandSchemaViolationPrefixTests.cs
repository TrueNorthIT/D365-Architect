using System.Xml.Linq;
using D365Architect.Commands.Solution;
using D365Architect.Commands;
using D365Architect.Services.Conversion;
using D365Architect.Services.Conversion.Models;
using D365Architect.Services.Dataverse;
using D365Architect.Tests.TestSupport;
using Xunit;
using static D365Architect.Tests.TestSupport.FormPatchFixtures;

namespace D365Architect.Tests.Commands.Solution;

/// <summary>
/// Issue #108 for the forms path of <c>solution import</c>: a form file in a table folder is previewed through
/// <c>ImportFormCommand.PreviewAsync</c>, so its schema violations print as <c>[Safe]</c> (known-harmless) or <c>[Error]</c> (blocking),
/// blocking first, and which violations block a form, and the exit codes, do not change. Runs the real
/// <see cref="SolutionImportOrchestrator"/> and <see cref="ImportSolutionCommand.StepRunner"/>, with only Dataverse, sign-in and the
/// console faked. The live form is <see cref="SmallLive"/> (its root carries the known-harmless <c>headerdensity</c>).
/// In the "Console" collection because it swaps <c>AnsiConsole.Console</c>; a prompt nobody answered fails the test.
/// </summary>
[Collection(ConsoleCollection.Name)]
public sealed class ImportSolutionCommandSchemaViolationPrefixTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "d365architect-tests", Guid.NewGuid().ToString("N"));

    public ImportSolutionCommandSchemaViolationPrefixTests() => Directory.CreateDirectory(Path.Combine(_root, "tn_test"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private static FormDefinition LabelRenamed() => ModelOf(SmallLive())
        .EditControl("tn_email", c => c.With(nameof(FormControl.Label), "Email address"));

    private static FormDefinition LabelRenamedAndControlConflict() => ModelOf(SmallLive())
        .EditControl("tn_email", c => c
            .With(nameof(FormControl.Label), "Email address")
            .With(nameof(FormControl.Control), "SingleLineText")
            .With(nameof(FormControl.CustomControlId), "{11111111-2222-3333-4444-555555555555}"));

    private static ImportSolutionCommand.StepRunner CreateRunner(FakeDataverseClient client)
    {
        var command = new ImportSolutionCommand(
            new TableCreateService(client),
            new TableImportService(client, new EntityJsonDefinitionReader(), new AttributeOptionSetFetcher(client)),
            new ViewImportService(client),
            new FormImportService(client, new FormJsonDefinitionReader()),
            new GlobalChoiceImportService(client),
            new SecurityImportService(client),
            new ImportRunner(new FakeAuthenticationService()));
        return new ImportSolutionCommand.StepRunner(command, new ImportSolutionCommand.Settings { Input = "unused", Solution = "TNCore", Yes = true });
    }

    /// <summary>The table folder holds one form file for the small live form; returns what the run printed, its exit code and the fake Dataverse.</summary>
    private async Task<(int ExitCode, string Output, FakeDataverseClient Client)> RunAsync(FormDefinition yaml)
    {
        File.WriteAllText(Path.Combine(_root, "tn_test", "Small Form.form.yml"), FormYamlSerializer.ToYaml(yaml));

        using var console = new ConsoleHarness(); // --yes
        var client = new FakeDataverseClient
        {
            SystemForm = new ExistingSystemForm(SmallFormId, SmallLive().ToString(SaveOptions.DisableFormatting), "tn_test", SmallFormName),
        };
        var runner = CreateRunner(client);

        await new SolutionImportOrchestrator().RunAsync(_root, runner, CancellationToken.None);
        var exitCode = await runner.ConfirmAndApplyAsync(CancellationToken.None);
        return (exitCode, console.Output, client);
    }

    private static string Printed(string output) => SchemaViolationOutput.Show(SchemaViolationOutput.In(output));

    // REQ-15: "Harmless schema violations print as [Safe]" - and "Applies to ... forms imported through solution import."
    // Given a form file whose live form has headerdensity, the solution import plan prints that violation with the [Safe] prefix.
    // Code path: ImportSolutionCommand.PreviewStepAsync (ImportForm stage) -> ImportFormCommand.PrintChanges -> FormXmlValidationConsole.PrintViolations.
    [Fact]
    [Trait("Requirement", "REQ-15")]
    public async Task SolutionImport_FormWithHeaderDensityViolation_PrintsItWithSafePrefix()
    {
        var (_, output, _) = await RunAsync(LabelRenamed());

        var headerDensity = SchemaViolationOutput.In(output).Where(line => line.Text.Contains("'headerdensity'", StringComparison.Ordinal)).ToList();
        Expect.Equal(1, headerDensity.Count, $"Precondition: the live form's headerdensity attribute should be reported once. Violation lines: <{Printed(output)}>. Output: <{output}>");
        Expect.Equal("Safe", headerDensity[0].Prefix, $"REQ-15: solution import should print the known-harmless headerdensity violation with the [Safe] prefix. Violation lines: <{Printed(output)}>.");
    }

    // REQ-15 and REQ-16 for solution import: a form with headerdensity and a control setting both `control` and `customControlId`
    // prints one [Error] line (the control conflict) and one [Safe] line (headerdensity), the [Error] line first.
    [Fact]
    [Trait("Requirement", "REQ-15")]
    [Trait("Requirement", "REQ-16")]
    public async Task SolutionImport_OneBlockingAndOneHarmlessViolation_PrintsTheErrorLineThenTheSafeLine()
    {
        var (_, output, _) = await RunAsync(LabelRenamedAndControlConflict());

        var prefixes = SchemaViolationOutput.In(output).Select(line => line.Prefix).ToList();
        Expect.Sequence(["Error", "Safe"], prefixes, $"REQ-15/REQ-16: solution import should print one [Error] line then one [Safe] line. Violation lines: <{Printed(output)}>.");
    }

    // REQ-17: "a form with only headerdensity still imports with exit 0" - through solution import: the form is counted as changed and written.
    // Guard: passes before the change and must keep passing.
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public async Task SolutionImport_FormWithOnlyHarmlessViolation_StillImportsWithExitCodeZero()
    {
        var (exitCode, output, client) = await RunAsync(LabelRenamed());

        Expect.Equal(0, exitCode, $"REQ-17: a form with only the known-harmless headerdensity violation should still import. Output: <{output}>");
        Expect.Equal(1, client.UpdateSystemFormXmlCalls.Count, $"REQ-17: the form should be written once. Output: <{output}>");
    }

    // REQ-17: "Which violations block an import ... stay the same": through solution import a blocking violation still fails the form
    // (non-zero exit, nothing written). Guard: passes before the change and must keep passing.
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public async Task SolutionImport_FormWithBlockingViolation_StillFailsAndWritesNothing()
    {
        var (exitCode, output, client) = await RunAsync(LabelRenamedAndControlConflict());

        Expect.True(exitCode != 0, $"REQ-17: a blocking violation should still make solution import exit non-zero. Output: <{output}>");
        Expect.Equal(0, client.UpdateSystemFormXmlCalls.Count, $"REQ-17: nothing should be written when a blocking violation refuses the form. Output: <{output}>");
    }
}
