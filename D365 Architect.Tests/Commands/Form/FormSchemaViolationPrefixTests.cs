using System.Xml.Linq;
using D365Architect.Services.Conversion;
using D365Architect.Services.Conversion.Models;
using D365Architect.Services.Dataverse;
using D365Architect.Tests.TestSupport;
using Xunit;
using static D365Architect.Tests.TestSupport.FormPatchFixtures;

namespace D365Architect.Tests.Commands.Form;

/// <summary>
/// Issue #108, through the real command tree: <c>form import</c> and <c>form build-xml</c> print a known-harmless schema violation
/// as <c>[Safe]</c>, a blocking one as <c>[Error]</c>, blocking ones first; and which violations block an import, and the exit codes,
/// do not change. Only Dataverse, sign-in and the console are faked. (The forms path of <c>solution import</c> is covered by
/// <c>ImportSolutionCommandSchemaViolationPrefixTests</c>; the print rule itself by <see cref="FormXmlValidationConsoleTests"/>.)
///
/// The live form is <see cref="SmallLive"/>, whose root carries <c>headerdensity</c>, an attribute the vendored schema does not declare
/// and <see cref="FormXmlValidationMessage.IsKnownHarmless"/> allows. A blocking violation comes from a control that sets both
/// <c>control</c> and <c>customControlId</c> (<c>FormControlValidator</c>, reached by <c>form import</c>) or, for <c>form build-xml</c>,
/// from an undeclared attribute that is not on the allowlist.
/// In the "Console" collection because the command tree writes to <c>AnsiConsole.Console</c>.
/// </summary>
[Collection(ConsoleCollection.Name)]
public sealed class FormSchemaViolationPrefixTests : IDisposable
{
    private readonly TempDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    /// <summary>The live form edited so there is something to import (one label renamed), with nothing wrong in the YAML.</summary>
    private static FormDefinition LabelRenamed() => ModelOf(SmallLive())
        .EditControl("tn_email", c => c.With(nameof(FormControl.Label), "Email address"));

    /// <summary>The same edit, plus tn_email setting both <c>control</c> and <c>customControlId</c>: a blocking violation.</summary>
    private static FormDefinition LabelRenamedAndControlConflict() => ModelOf(SmallLive())
        .EditControl("tn_email", c => c
            .With(nameof(FormControl.Label), "Email address")
            .With(nameof(FormControl.Control), "SingleLineText")
            .With(nameof(FormControl.CustomControlId), "{11111111-2222-3333-4444-555555555555}"));

    /// <summary>Runs <c>form import --input &lt;yaml&gt; --yes</c> plus <paramref name="extraArguments"/> against the small live form.</summary>
    private Task<(int ExitCode, string Output, FakeDataverseClient Client)> ImportAsync(FormDefinition yaml, params string[] extraArguments) =>
        ImportAgainstLiveAsync(SmallLive(), yaml, extraArguments);

    private async Task<(int ExitCode, string Output, FakeDataverseClient Client)> ImportAgainstLiveAsync(XElement liveForm, FormDefinition yaml, params string[] extraArguments)
    {
        var path = _directory.File("form.form.yml");
        File.WriteAllText(path, FormYamlSerializer.ToYaml(yaml));

        using var console = new ConsoleHarness(); // --yes never prompts
        var host = FormCliHost.SignedIn();
        host.Client.SystemForm = new ExistingSystemForm(SmallFormId, liveForm.ToString(SaveOptions.DisableFormatting), "tn_test", SmallFormName);

        var exitCode = await host.RunAsync(console, ["form", "import", "--input", path, "--yes", .. extraArguments]);
        return (exitCode, console.Output, host.Client);
    }

    private static string Printed(string output) => SchemaViolationOutput.Show(SchemaViolationOutput.In(output));

    // ---- REQ-15: form import ----

    // REQ-15: "Harmless schema violations print as [Safe]".
    // Given a form whose root has headerdensity, `form import` prints that violation's line with the [Safe] prefix, not [Error].
    // Code path: ImportFormCommand.PrintChanges -> FormXmlValidationConsole.PrintViolations.
    [Fact]
    [Trait("Requirement", "REQ-15")]
    public async Task FormImport_HeaderDensityViolation_IsPrintedWithSafePrefix()
    {
        var (_, output, _) = await ImportAsync(LabelRenamed());

        var headerDensity = SchemaViolationOutput.In(output).Where(line => line.Text.Contains("'headerdensity'", StringComparison.Ordinal)).ToList();
        Expect.Equal(1, headerDensity.Count, $"Precondition: the live form's headerdensity attribute should be reported once. Violation lines: <{Printed(output)}>.");
        Expect.Equal("Safe", headerDensity[0].Prefix, $"REQ-15: the known-harmless headerdensity violation should print with the [Safe] prefix. Violation lines: <{Printed(output)}>.");
    }

    // REQ-15: "blocking ones as [Error]".
    // Given a control that sets both `control` and `customControlId`, `form import` prints that violation with the [Error] prefix.
    // Guard: passes before the change and must keep passing.
    [Fact]
    [Trait("Requirement", "REQ-15")]
    public async Task FormImport_ControlAndCustomControlIdBothSet_IsPrintedWithErrorPrefix()
    {
        var (_, output, _) = await ImportAsync(LabelRenamedAndControlConflict());

        var conflict = SchemaViolationOutput.In(output).Where(line => line.Text.Contains("both 'control'", StringComparison.Ordinal)).ToList();
        Expect.Equal(1, conflict.Count, $"Precondition: the control/customControlId conflict should be reported once. Violation lines: <{Printed(output)}>.");
        Expect.Equal("Error", conflict[0].Prefix, $"REQ-15: the blocking violation should print with the [Error] prefix. Violation lines: <{Printed(output)}>.");
    }

    // REQ-15 example: "a form with headerdensity and a control that sets both control and customControlId: one [Error] line and one [Safe] line."
    [Fact]
    [Trait("Requirement", "REQ-15")]
    public async Task FormImport_OneBlockingAndOneHarmlessViolation_PrintsOneErrorLineAndOneSafeLine()
    {
        var (_, output, _) = await ImportAsync(LabelRenamedAndControlConflict());

        var lines = SchemaViolationOutput.In(output);
        Expect.Equal(1, lines.Count(line => line.Prefix == "Error"), $"REQ-15: exactly one violation (the control conflict) should print as [Error]. Violation lines: <{Printed(output)}>.");
        Expect.Equal(1, lines.Count(line => line.Prefix == "Safe"), $"REQ-15: exactly one violation (headerdensity) should print as [Safe]. Violation lines: <{Printed(output)}>.");
    }

    // ---- REQ-16: form import ----

    // REQ-16: "Blocking violations are listed before harmless ones. Example: same form: the [Error] line comes first."
    // The example form itself: [Error] (control conflict) then [Safe] (headerdensity). The control conflict is reported ahead of the
    // schema violations, so this alone cannot prove the ordering; the next test does.
    [Fact]
    [Trait("Requirement", "REQ-16")]
    public async Task FormImport_OneBlockingAndOneHarmlessViolation_ListsTheErrorLineFirst()
    {
        var (_, output, _) = await ImportAsync(LabelRenamedAndControlConflict());

        var prefixes = SchemaViolationOutput.In(output).Select(line => line.Prefix).ToList();
        Expect.Sequence(["Error", "Safe"], prefixes, $"REQ-16: the [Error] line should come first, then the [Safe] line. Violation lines: <{Printed(output)}>.");
    }

    // REQ-16: ordering proof for `form import`. The live form also carries an attribute the schema does not declare and the allowlist does
    // not cover, on the root AFTER headerdensity, so the validator reports [headerdensity (harmless), someunrecognisedattribute (blocking)]
    // and the blocking one must still be listed first.
    [Fact]
    [Trait("Requirement", "REQ-16")]
    public async Task FormImport_BlockingViolationReportedAfterAHarmlessOne_ListsTheErrorLineFirst()
    {
        var live = SmallLive();
        live.SetAttributeValue("someunrecognisedattribute", "x");

        var (_, output, _) = await ImportAgainstLiveAsync(live, ModelOf(live).EditControl("tn_email", c => c.With(nameof(FormControl.Label), "Email address")));

        var prefixes = SchemaViolationOutput.In(output).Select(line => line.Prefix).ToList();
        Expect.Sequence(["Error", "Safe"], prefixes, $"REQ-16: the [Error] line (someunrecognisedattribute) should come before the [Safe] line (headerdensity). Violation lines: <{Printed(output)}>.");
    }

    // ---- REQ-17: form import (guards: which violations block, and the exit codes, do not change) ----

    // REQ-17: "a form with only headerdensity still imports with exit 0." Guard: passes before the change and must keep passing.
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public async Task FormImport_OnlyHarmlessViolation_StillImportsWithExitCodeZero()
    {
        var (exitCode, output, client) = await ImportAsync(LabelRenamed());

        Expect.Equal(0, exitCode, $"REQ-17: a form with only the known-harmless headerdensity violation should still import. Output: <{output}>");
        Expect.Equal(1, client.UpdateSystemFormXmlCalls.Count, $"REQ-17: the form should be written once. Output: <{output}>");
    }

    // REQ-17: "Which violations block an import ... stay the same": a blocking violation still refuses the import (exit 1, nothing written).
    // Guard: passes before the change and must keep passing.
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public async Task FormImport_BlockingViolation_StillRefusesWithExitCodeOneAndWritesNothing()
    {
        var (exitCode, output, client) = await ImportAsync(LabelRenamedAndControlConflict());

        Expect.Equal(1, exitCode, $"REQ-17: a blocking violation should still make form import exit 1. Output: <{output}>");
        Expect.Contains("Refusing to import", output, "REQ-17: the refusal message should still be printed.");
        Expect.Equal(0, client.UpdateSystemFormXmlCalls.Count, $"REQ-17: nothing should be written when a blocking violation refuses the import. Output: <{output}>");
    }

    // REQ-17: --allow-schema-violations still lets a blocking violation through (exit 0, form written). Guard: passes before the change.
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public async Task FormImport_BlockingViolationWithAllowSchemaViolations_StillImportsWithExitCodeZero()
    {
        var (exitCode, output, client) = await ImportAsync(LabelRenamedAndControlConflict(), "--allow-schema-violations");

        Expect.Equal(0, exitCode, $"REQ-17: --allow-schema-violations should still let a blocking violation through. Output: <{output}>");
        Expect.Equal(1, client.UpdateSystemFormXmlCalls.Count, $"REQ-17: the form should be written once. Output: <{output}>");
    }

    // ---- form build-xml --base ----

    /// <summary>A base form file with headerdensity (harmless) and, when <paramref name="withBlockingAttribute"/>, an undeclared attribute that is not on the allowlist.</summary>
    private string WriteBaseForm(bool withBlockingAttribute)
    {
        var form = SmallLive();
        if (withBlockingAttribute)
        {
            form.SetAttributeValue("someunrecognisedattribute", "x");
        }

        var path = _directory.File("base.xml");
        File.WriteAllText(path, form.ToString(SaveOptions.DisableFormatting));
        return path;
    }

    private async Task<(int ExitCode, string Output, string OutputPath)> BuildAsync(string basePath)
    {
        var yamlPath = _directory.File("input.form.yml");
        File.WriteAllText(yamlPath, FormYamlSerializer.ToYaml(LabelRenamed()));
        var outputPath = _directory.File("out.xml");

        using var console = new ConsoleHarness();
        var (host, _) = FormCliHost.NotSignedIn();
        var exitCode = await host.RunAsync(console, "form", "build-xml", "--input", yamlPath, "--base", basePath, "-o", outputPath);
        return (exitCode, console.Output, outputPath);
    }

    // REQ-15: `form build-xml` prints a known-harmless violation (headerdensity on the base form) with the [Safe] prefix.
    // Code path: BuildFormXmlCommand.BuildOnLocalBaseAsync -> FormXmlValidationConsole.PrintViolations.
    [Fact]
    [Trait("Requirement", "REQ-15")]
    public async Task FormBuildXml_HeaderDensityViolation_IsPrintedWithSafePrefix()
    {
        var (_, output, _) = await BuildAsync(WriteBaseForm(withBlockingAttribute: false));

        var headerDensity = SchemaViolationOutput.In(output).Where(line => line.Text.Contains("'headerdensity'", StringComparison.Ordinal)).ToList();
        Expect.Equal(1, headerDensity.Count, $"Precondition: the base form's headerdensity attribute should be reported once. Violation lines: <{Printed(output)}>.");
        Expect.Equal("Safe", headerDensity[0].Prefix, $"REQ-15: form build-xml should print the known-harmless headerdensity violation with the [Safe] prefix. Violation lines: <{Printed(output)}>.");
    }

    // REQ-15 and REQ-16 for `form build-xml`: with a harmless violation (headerdensity) and a blocking one (an undeclared attribute that is
    // not on the allowlist), it prints one [Error] line and one [Safe] line, the [Error] line first. Both attributes are on the form's root,
    // so the validator reports them in attribute order, headerdensity first today.
    [Fact]
    [Trait("Requirement", "REQ-15")]
    [Trait("Requirement", "REQ-16")]
    public async Task FormBuildXml_OneBlockingAndOneHarmlessViolation_PrintsTheErrorLineThenTheSafeLine()
    {
        var (_, output, _) = await BuildAsync(WriteBaseForm(withBlockingAttribute: true));

        var prefixes = SchemaViolationOutput.In(output).Select(line => line.Prefix).ToList();
        Expect.Sequence(["Error", "Safe"], prefixes, $"REQ-15/REQ-16: form build-xml should print one [Error] line then one [Safe] line. Violation lines: <{Printed(output)}>.");
    }

    // REQ-17: `form build-xml` never blocks on a violation: with a blocking one it still writes the file and exits 0. Guard: passes before the change.
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public async Task FormBuildXml_BlockingViolation_StillWritesTheFileWithExitCodeZero()
    {
        var (exitCode, output, outputPath) = await BuildAsync(WriteBaseForm(withBlockingAttribute: true));

        Expect.Equal(0, exitCode, $"REQ-17: form build-xml should still exit 0 when a violation is printed. Output: <{output}>");
        Expect.True(File.Exists(outputPath), $"REQ-17: form build-xml should still write <{outputPath}> whatever it prints. Output: <{output}>");
    }
}
