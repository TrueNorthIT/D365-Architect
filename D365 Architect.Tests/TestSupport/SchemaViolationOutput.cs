using System.Text.RegularExpressions;

namespace D365Architect.Tests.TestSupport;

/// <summary>One printed schema-violation line: the bracketed prefix (<c>Error</c>, <c>Safe</c>, <c>Warning</c>) and the rest of the line.</summary>
internal sealed record ViolationLine(string Prefix, string Text);

/// <summary>
/// Reads the per-violation lines of a command's captured console output (issue #108), in the order they were printed.
/// A violation line starts (after indentation) with its bracketed prefix, e.g.
/// <c>[Safe] Line 1, position 7: The 'headerdensity' attribute is not declared.</c>; the snippet line under it,
/// the heading and every other line are ignored.
/// </summary>
internal static class SchemaViolationOutput
{
    private static readonly Regex ViolationLinePattern = new(@"^[ \t]*\[(?<prefix>Error|Safe|Warning)\][ \t]*(?<text>[^\r\n]*)", RegexOptions.Multiline | RegexOptions.CultureInvariant);

    public static IReadOnlyList<ViolationLine> In(string output) =>
        ViolationLinePattern.Matches(output)
            .Select(match => new ViolationLine(match.Groups["prefix"].Value, match.Groups["text"].Value.TrimEnd()))
            .ToList();

    /// <summary>The lines as <c>[Prefix] text</c>, joined, for assertion messages.</summary>
    public static string Show(IEnumerable<ViolationLine> lines) =>
        string.Join(" || ", lines.Select(line => $"[{line.Prefix}] {line.Text}"));
}
