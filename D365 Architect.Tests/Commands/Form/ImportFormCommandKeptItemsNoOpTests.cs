using System.Xml.Linq;
using D365Architect.Commands;
using D365Architect.Commands.Form;
using D365Architect.Services.Conversion;
using D365Architect.Services.Conversion.Models;
using D365Architect.Services.Dataverse;
using D365Architect.Tests.TestSupport;
using Xunit;
using static D365Architect.Tests.TestSupport.FormPatchFixtures;

namespace D365Architect.Tests.Commands.Form;

/// <summary>
/// Issue #106 (split from #103): when the only difference between the YAML and the live form is something kept because
/// <c>--allow-removals</c> wasn't passed, <c>form import</c> must say so instead of reporting "No changes". Covers the
/// no-op path only: the form's <c>SkipBeforePrinting</c> in <see cref="ImportFormCommand"/> (src
/// <c>Commands/Form/ImportFormCommand.cs</c>), reached through the real <see cref="ImportRunner"/>. The summary printed after
/// "Published." is issue #105 and is not tested here.
///
/// The live form is <see cref="SmallLive"/>; the YAML is its unedited export, optionally with controls deleted. Only Dataverse
/// (<see cref="FakeDataverseClient"/>), sign-in and the console are faked. In the "Console" collection because the command
/// tree writes to <c>AnsiConsole.Console</c>.
/// </summary>
[Collection(ConsoleCollection.Name)]
public sealed class ImportFormCommandKeptItemsNoOpTests : IDisposable
{
    private readonly TempDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    private string WriteYaml(FormDefinition yaml)
    {
        var path = _directory.File("form.form.yml");
        File.WriteAllText(path, FormYamlSerializer.ToYaml(yaml));
        return path;
    }

    private static ExistingSystemForm LiveForm() =>
        new(SmallFormId, SmallLive().ToString(SaveOptions.DisableFormatting), "tn_test", SmallFormName);

    /// <summary>Runs <c>form import --input &lt;yaml&gt;</c> plus <paramref name="extraArguments"/> through the command tree against the small live form.</summary>
    private async Task<(int ExitCode, string Output, FakeDataverseClient Client)> ImportAsync(FormDefinition yaml, params string[] extraArguments)
    {
        var path = WriteYaml(yaml);

        using var console = new ConsoleHarness(); // a no-op import must never prompt
        var host = FormCliHost.SignedIn();
        host.Client.SystemForm = LiveForm();

        var exitCode = await host.RunAsync(console, ["form", "import", "--input", path, .. extraArguments]);
        return (exitCode, console.Output, host.Client);
    }

    /// <summary>The unedited export of the live form: nothing differs.</summary>
    private static FormDefinition UneditedExport() => ModelOf(SmallLive());

    /// <summary>The only edit is deleting tn_fax from the YAML, so the only difference from live is one kept control.</summary>
    private static FormDefinition FaxDeleted() => ModelOf(SmallLive()).WithoutControl("tn_fax");

    // ---- REQ-10 ----

    // REQ-10: "When the only difference is kept items, `--whatif` names them and doesn't say 'No changes'."
    // Example: `description` deleted from the YAML, nothing else -> "Nothing to import. 1 item(s) live but missing from the YAML will be kept: ...".
    // Given tn_fax deleted from the YAML and nothing else changed, `form import --whatif` (ImportFormCommand, no-op path) prints
    // "Nothing to import. 1 item(s) live but missing from the YAML will be kept: control 'tn_fax' ..." and exits 0.
    [Fact]
    [Trait("Requirement", "REQ-10")]
    public async Task WhatIf_OnlyDifferenceIsAKeptControl_StatesTheItemWillBeKept()
    {
        var (exitCode, output, client) = await ImportAsync(FaxDeleted(), "--whatif");

        Expect.Equal(0, exitCode, $"REQ-10: --whatif should still exit 0 when items are kept. Output: <{output}>");
        Expect.Contains("Nothing to import.", output, "REQ-10: --whatif should say there is nothing to import.");
        Expect.Contains("1 item(s) live but missing from the YAML will be kept", output, "REQ-10: --whatif should state how many live items will be kept ('will be kept', not 'were kept').");
        Expect.Contains("tn_fax", output, "REQ-10: --whatif should name the kept control.");
        Expect.Contains("--allow-removals", output, "REQ-10: --whatif should tell the user how to remove the kept item.");
        Expect.Empty(client.UpdateSystemFormXmlCalls, "REQ-10: --whatif must not write the form.");
    }

    // REQ-10: "... doesn't say 'No changes'."
    // Given the same input as above, the output of `form import --whatif` must not contain "No changes", because live still differs from the YAML.
    [Fact]
    [Trait("Requirement", "REQ-10")]
    public async Task WhatIf_OnlyDifferenceIsAKeptControl_DoesNotSayNoChanges()
    {
        var (_, output, _) = await ImportAsync(FaxDeleted(), "--whatif");

        Expect.True(!output.Contains("No changes", StringComparison.OrdinalIgnoreCase),
            $"REQ-10: 'No changes' reads as 'in sync', but the live form still holds a control the YAML dropped. Output: <{output}>");
    }

    // REQ-10 / issue #106: "When items are kept, `--whatif` states that first".
    // Given the same input, the first line `form import --whatif` prints after the "Looking up ..." progress line is the
    // "Nothing to import" statement (no "No changes" lead-in before it).
    [Fact]
    [Trait("Requirement", "REQ-10")]
    public async Task WhatIf_OnlyDifferenceIsAKeptControl_LeadsWithNothingToImport()
    {
        var (_, output, _) = await ImportAsync(FaxDeleted(), "--whatif");

        var firstResultLine = output
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault(line => !line.StartsWith("Looking up", StringComparison.Ordinal));
        Expect.True(firstResultLine is not null && firstResultLine.StartsWith("Nothing to import", StringComparison.Ordinal),
            $"REQ-10: the kept-items statement should come first, starting 'Nothing to import'. First line was: <{firstResultLine}>. Output: <{output}>");
    }

    // REQ-10 boundary: more than one kept item. Given tn_fax and tn_street (on another tab) both deleted from the YAML and nothing
    // else changed, `form import --whatif` counts both ("2 item(s)") and names both.
    [Fact]
    [Trait("Requirement", "REQ-10")]
    public async Task WhatIf_TwoControlsKept_CountsAndNamesBoth()
    {
        var (exitCode, output, _) = await ImportAsync(ModelOf(SmallLive()).WithoutControl("tn_fax").WithoutControl("tn_street"), "--whatif");

        Expect.Equal(0, exitCode, $"REQ-10: --whatif should exit 0. Output: <{output}>");
        Expect.Contains("2 item(s) live but missing from the YAML will be kept", output, "REQ-10: the count should cover every kept item.");
        Expect.Contains("tn_fax", output, "REQ-10: the first kept control should be named.");
        Expect.Contains("tn_street", output, "REQ-10: the second kept control should be named.");
        Expect.True(!output.Contains("No changes", StringComparison.OrdinalIgnoreCase), $"REQ-10: kept items mean the form is not 'No changes'. Output: <{output}>");
    }

    // REQ-10 / issue #106: "Applies to the no-op path of a real import as well as `--whatif`. Exit code stays 0."
    // Given tn_fax deleted from the YAML and nothing else changed, `form import --yes` (ImportFormCommand, no-op path) does not say
    // "No changes", says nothing is to be imported, names the kept control, writes nothing and exits 0. Tense is not pinned for a real
    // import: the issue only requires that the same no-change message no longer claims "No changes".
    [Fact]
    [Trait("Requirement", "REQ-10")]
    public async Task RealImport_OnlyDifferenceIsAKeptControl_StatesTheItemIsKeptInsteadOfNoChanges()
    {
        var (exitCode, output, client) = await ImportAsync(FaxDeleted(), "--yes");

        Expect.Equal(0, exitCode, $"REQ-10: a real import that has only kept items to report should exit 0. Output: <{output}>");
        Expect.True(!output.Contains("No changes", StringComparison.OrdinalIgnoreCase),
            $"REQ-10: a real import should not say 'No changes' while the live form still holds a control the YAML dropped. Output: <{output}>");
        Expect.Contains("Nothing to import", output, "REQ-10: a real import should still say there is nothing to import.");
        Expect.Contains("live but missing from the YAML", output, "REQ-10: a real import should state that live items missing from the YAML were kept.");
        Expect.Contains("tn_fax", output, "REQ-10: a real import should name the kept control.");
        Expect.Empty(client.UpdateSystemFormXmlCalls, "REQ-10: nothing to import means the form must not be written.");
        PublishAssertions.NothingPublished(client, "REQ-10: nothing was imported, so nothing should be published.");
    }

    // Shared path: `solution import --verbose` previews each form through ImportFormCommand.PreviewAsync(printUnchanged: true), which
    // is where the "No changes" line is printed for a form. Given the same kept-only form, that preview must not print "No changes",
    // and must still be an Unchanged outcome (nothing to apply). Tested at this level so the solution import flow is covered without
    // a whole solution folder. See the Untested note on solution import without --verbose.
    [Fact]
    [Trait("Requirement", "REQ-10")]
    public async Task Preview_OnlyDifferenceIsAKeptControl_WhenUnchangedOutputIsRequested_DoesNotSayNoChangesAndStaysUnchanged()
    {
        var path = WriteYaml(FaxDeleted());
        var client = new FakeDataverseClient { SystemForm = LiveForm() };
        var command = new ImportFormCommand(new FormImportService(client, new FormJsonDefinitionReader()), new ImportRunner(new FakeAuthenticationService()));

        using var console = new ConsoleHarness();
        var prepared = await command.PreviewAsync(new ImportFormCommand.Settings { Input = path }, printUnchanged: true, CancellationToken.None);

        Expect.Equal(ImportOutcome.Unchanged, prepared.Outcome, $"A form with only kept items has nothing to apply. Output: <{console.Output}>");
        Expect.True(!console.Output.Contains("No changes", StringComparison.OrdinalIgnoreCase),
            $"REQ-10: the preview shared with solution import --verbose should not say 'No changes' when items are kept. Output: <{console.Output}>");
        Expect.Contains("tn_fax", console.Output, "REQ-10: the preview shared with solution import --verbose should name the kept control.");
    }

    // ---- REQ-11 ----

    // REQ-11: "'No changes' appears only when the live form matches the YAML and nothing was kept."
    // Example: unedited export re-imported -> "No changes".
    // Given the unedited export of the live form, `form import --whatif` prints "No changes", says nothing about kept items and exits 0.
    // Passes today: it guards the case the fix must not break.
    [Fact]
    [Trait("Requirement", "REQ-11")]
    public async Task WhatIf_UneditedExport_SaysNoChangesAndMentionsNothingKept()
    {
        var (exitCode, output, client) = await ImportAsync(UneditedExport(), "--whatif");

        Expect.Equal(0, exitCode, $"REQ-11: an in-sync form should exit 0. Output: <{output}>");
        Expect.Contains("No changes", output, "REQ-11: an unedited export re-imported should say 'No changes'.");
        Expect.True(!output.Contains("will be kept", StringComparison.OrdinalIgnoreCase) && !output.Contains("were kept", StringComparison.OrdinalIgnoreCase),
            $"REQ-11: nothing was kept, so nothing should be reported as kept. Output: <{output}>");
        Expect.Empty(client.UpdateSystemFormXmlCalls, "REQ-11: an in-sync form must not be written.");
    }

    // REQ-11: same, for the no-op path of a real import. Given the unedited export, `form import --yes` prints "No changes" and exits 0.
    [Fact]
    [Trait("Requirement", "REQ-11")]
    public async Task RealImport_UneditedExport_SaysNoChangesAndMentionsNothingKept()
    {
        var (exitCode, output, client) = await ImportAsync(UneditedExport(), "--yes");

        Expect.Equal(0, exitCode, $"REQ-11: an in-sync form should exit 0. Output: <{output}>");
        Expect.Contains("No changes", output, "REQ-11: an unedited export re-imported should say 'No changes'.");
        Expect.True(!output.Contains("will be kept", StringComparison.OrdinalIgnoreCase) && !output.Contains("were kept", StringComparison.OrdinalIgnoreCase),
            $"REQ-11: nothing was kept, so nothing should be reported as kept. Output: <{output}>");
        Expect.Empty(client.UpdateSystemFormXmlCalls, "REQ-11: an in-sync form must not be written.");
    }
}
