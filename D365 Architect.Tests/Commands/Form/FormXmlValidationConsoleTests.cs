using System.Xml.Schema;
using D365Architect.Commands.Form;
using D365Architect.Services.Conversion;
using D365Architect.Tests.TestSupport;
using Xunit;

namespace D365Architect.Tests.Commands.Form;

/// <summary>
/// Issue #108: how <see cref="FormXmlValidationConsole.PrintViolations"/> prints schema violations. A violation that
/// <see cref="FormXmlValidationMessage.IsKnownHarmless"/> prints as <c>[Safe]</c>; one that is not keeps its .NET
/// severity as the prefix (<c>[Error]</c>, or <c>[Warning]</c>); blocking violations are listed before harmless ones.
/// This helper is the one place <c>form import</c>, <c>form build-xml</c> and the forms path of <c>solution import</c> all print
/// through, so the per-command tests (<see cref="FormSchemaViolationPrefixTests"/>,
/// <c>ImportSolutionCommandSchemaViolationPrefixTests</c>) prove the wiring and these prove the rule.
///
/// Decision on <see cref="XmlSeverityType.Warning"/>: the prefix says whether a violation blocks, so only
/// <c>IsKnownHarmless</c> decides <c>[Safe]</c>, whatever the severity. A Warning that is not known-harmless blocks an import
/// like any other, so it is listed with the blocking violations and keeps its <c>[Warning]</c> prefix (its current text).
/// A known-harmless violation is <c>[Safe]</c> even when .NET reports it as a Warning.
///
/// In the "Console" collection because the helper writes to <c>AnsiConsole.Console</c>.
/// </summary>
[Collection(ConsoleCollection.Name)]
public sealed class FormXmlValidationConsoleTests
{
    private const string HarmlessMessage = "The 'headerdensity' attribute is not declared.";
    private const string BlockingMessage = "The 'someunrecognisedattribute' attribute is not declared.";

    private static FormXmlValidationMessage Violation(string message, XmlSeverityType severity = XmlSeverityType.Error, int position = 7) =>
        new(severity, 1, position, message, "<form />", 0);

    private static IReadOnlyList<ViolationLine> Print(params FormXmlValidationMessage[] violations)
    {
        using var console = new ConsoleHarness();
        FormXmlValidationConsole.PrintViolations(violations);
        return SchemaViolationOutput.In(console.Output);
    }

    // REQ-15: "Harmless schema violations print as [Safe]".
    // Given a known-harmless violation (whatever .NET called its severity), PrintViolations prints its line with the [Safe] prefix and the
    // rest of the line unchanged: `[Safe] Line 1, position 7: The 'headerdensity' attribute is not declared.`
    // Code path: FormXmlValidationConsole.PrintViolations (D365 Architect/Commands/Form/FormXmlValidationConsole.cs).
    [Theory]
    [Trait("Requirement", "REQ-15")]
    [InlineData(HarmlessMessage, XmlSeverityType.Error)]
    [InlineData("The 'showinformselector' attribute is not declared.", XmlSeverityType.Error)]
    [InlineData("The element 'parameters' has invalid child element 'UClientNotesConfigurationJSON'.", XmlSeverityType.Error)]
    [InlineData(HarmlessMessage, XmlSeverityType.Warning)]
    public void PrintViolations_KnownHarmlessViolation_PrintsWithSafePrefix(string message, XmlSeverityType severity)
    {
        var lines = Print(Violation(message, severity));

        var line = Assert.Single(lines);
        Expect.Equal("Safe", line.Prefix, $"REQ-15: a known-harmless violation (severity {severity}) should print with the [Safe] prefix. Printed: <{SchemaViolationOutput.Show(lines)}>.");
        Expect.Equal($"Line 1, position 7: {message}", line.Text, "REQ-15: only the prefix changes; the position and the validator's message should still be printed.");
    }

    // REQ-15: "blocking ones as [Error]".
    // Given a violation that is not known-harmless and .NET calls an Error, PrintViolations prints it with the [Error] prefix.
    // Guard: passes before the change and must keep passing.
    [Fact]
    [Trait("Requirement", "REQ-15")]
    public void PrintViolations_BlockingErrorViolation_PrintsWithErrorPrefix()
    {
        var lines = Print(Violation(BlockingMessage));

        var line = Assert.Single(lines);
        Expect.Equal("Error", line.Prefix, $"REQ-15: a blocking violation should print with the [Error] prefix. Printed: <{SchemaViolationOutput.Show(lines)}>.");
        Expect.Equal($"Line 1, position 7: {BlockingMessage}", line.Text, "REQ-15: the position and the validator's message should still be printed.");
    }

    // REQ-15 (Warning decision): a Warning-severity violation that is NOT known-harmless blocks an import, so it is not [Safe];
    // it keeps its current [Warning] prefix. Guard: passes before the change and must keep passing.
    [Fact]
    [Trait("Requirement", "REQ-15")]
    public void PrintViolations_BlockingWarningViolation_KeepsItsWarningPrefix()
    {
        var lines = Print(Violation(BlockingMessage, XmlSeverityType.Warning));

        var line = Assert.Single(lines);
        Expect.Equal("Warning", line.Prefix, $"REQ-15: a Warning that is not known-harmless should keep its [Warning] prefix, not become [Safe]. Printed: <{SchemaViolationOutput.Show(lines)}>.");
    }

    // REQ-16: "Blocking violations are listed before harmless ones".
    // Given a harmless violation reported first and a blocking one second (document order), PrintViolations lists the blocking one first.
    [Fact]
    [Trait("Requirement", "REQ-16")]
    public void PrintViolations_HarmlessReportedBeforeBlocking_ListsTheBlockingViolationFirst()
    {
        var lines = Print(Violation(HarmlessMessage, position: 7), Violation(BlockingMessage, position: 90));

        Expect.Sequence(["Error", "Safe"], lines.Select(line => line.Prefix).ToList(),
            $"REQ-16: the [Error] line should be listed before the [Safe] line. Printed: <{SchemaViolationOutput.Show(lines)}>.");
        Expect.Contains("'someunrecognisedattribute'", lines[0].Text, "REQ-16: the first line should be the blocking violation.");
    }

    // REQ-16: every blocking violation (Error or Warning severity) is listed before any harmless one, however the input interleaves them.
    [Fact]
    [Trait("Requirement", "REQ-16")]
    public void PrintViolations_InterleavedBlockingAndHarmless_ListsEveryBlockingViolationBeforeAnyHarmlessOne()
    {
        var lines = Print(
            Violation(HarmlessMessage, position: 7),
            Violation(BlockingMessage, position: 20),
            Violation("The 'showinformselector' attribute is not declared.", position: 40),
            Violation("The 'anotherbadattribute' attribute is not declared.", XmlSeverityType.Warning, position: 60));

        var firstSafe = lines.ToList().FindIndex(line => line.Prefix == "Safe");
        var lastBlocking = lines.ToList().FindLastIndex(line => line.Prefix != "Safe");
        Expect.Equal(4, lines.Count, $"All four violations should be printed. Printed: <{SchemaViolationOutput.Show(lines)}>.");
        Expect.True(lastBlocking < firstSafe,
            $"REQ-16: every blocking line ([Error]/[Warning]) should come before the first [Safe] line. Printed: <{SchemaViolationOutput.Show(lines)}>.");
        Expect.Equal(2, lines.Count(line => line.Prefix == "Safe"), $"REQ-15: exactly the two known-harmless violations should be [Safe]. Printed: <{SchemaViolationOutput.Show(lines)}>.");
    }
}
