using YamlDotNet.Core;
using YamlDotNet.Serialization;

namespace D365Architect.Services.Conversion.Models;

/// <summary>
/// Parts of the table's ribbon diff kept as verbatim XML, one element per entry, by
/// the diff section they belong to. Export puts a fragment here when reading it into
/// YAML and building it back would not give the same XML (see "Export" in
/// <c>docs/ribbon-design.md</c>); import writes each one as given. Each entry is one
/// complete element of its section's kind; its id (or a HideCustomAction's Location)
/// is its identity for the merge, so it must not repeat an id the YAML also defines.
/// </summary>
public sealed class RibbonRawCustomizations
{
    /// <summary><c>&lt;CustomAction&gt;</c> and <c>&lt;HideCustomAction&gt;</c> elements.</summary>
    [YamlMember(Order = 0, ScalarStyle = ScalarStyle.Literal)]
    public IReadOnlyList<string>? CustomActions { get; init; }

    /// <summary><c>&lt;CommandDefinition&gt;</c> elements.</summary>
    [YamlMember(Order = 1, ScalarStyle = ScalarStyle.Literal)]
    public IReadOnlyList<string>? Commands { get; init; }

    /// <summary><c>&lt;TabDisplayRule&gt;</c> elements.</summary>
    [YamlMember(Order = 2, ScalarStyle = ScalarStyle.Literal)]
    public IReadOnlyList<string>? TabDisplayRules { get; init; }

    /// <summary><c>&lt;DisplayRule&gt;</c> elements.</summary>
    [YamlMember(Order = 3, ScalarStyle = ScalarStyle.Literal)]
    public IReadOnlyList<string>? DisplayRules { get; init; }

    /// <summary><c>&lt;EnableRule&gt;</c> elements.</summary>
    [YamlMember(Order = 4, ScalarStyle = ScalarStyle.Literal)]
    public IReadOnlyList<string>? EnableRules { get; init; }

    /// <summary><c>&lt;LocLabel&gt;</c> elements not owned by a YAML entry.</summary>
    [YamlMember(Order = 5, ScalarStyle = ScalarStyle.Literal)]
    public IReadOnlyList<string>? LocLabels { get; init; }

    /// <summary>
    /// The whole <c>&lt;Templates&gt;</c> element, only when it isn't the empty default
    /// <c>&lt;RibbonTemplates Id="Mscrm.Templates"/&gt;</c> (the default Learn gives for an
    /// empty diff). Absent means the default.
    /// </summary>
    [YamlMember(Order = 6, ScalarStyle = ScalarStyle.Literal)]
    public string? Templates { get; init; }
}
