using D365Architect.Services.Schema;
using YamlDotNet.Serialization;

namespace D365Architect.Services.Conversion.Models;

/// <summary>
/// A ribbon command (<c>&lt;CommandDefinition&gt;</c>): what a control runs and the
/// enable/display rules deciding when it is usable and visible
/// (https://learn.microsoft.com/power-apps/developer/model-driven-apps/define-ribbon-commands ).
///
/// In YAML either a plain string, the id of an existing command to use as it is
/// (<c>command: Mscrm.SavePrimary</c>; <see cref="IsReference"/>), or a mapping that
/// defines the command. Under a button the id may be left out ("&lt;control id&gt;.Command"
/// is used); in the top-level <c>commands</c> list it is required. Reusing an
/// existing command's id, at top level or under a control, overrides that command
/// for every control using it, and the import warns, listing those controls.
///
/// One JavaScript function per command; a command with several actions or a URL
/// action is kept as raw XML. The definition always carries <c>&lt;EnableRules/&gt;</c>
/// and <c>&lt;DisplayRules/&gt;</c>, empty or not, as the schema requires both.
/// </summary>
[SchemaPlainStringShorthand]
public sealed class RibbonCommand
{
    /// <summary>The command's id. Required in the top-level commands list; under a control, omit for "&lt;control id&gt;.Command".</summary>
    [YamlMember(Order = 0)]
    public string? Id { get; init; }

    /// <summary>The JavaScript function to run, e.g. "Complaint.extend". Omit for a command with no action (e.g. one only deciding a flyout's visibility).</summary>
    [YamlMember(Order = 1)]
    public string? Function { get; init; }

    /// <summary>The web resource holding <see cref="Function"/>, e.g. "tn_/scripts/complaint.js" ($webresource: is added on import). Required with <see cref="Function"/>.</summary>
    [YamlMember(Order = 2)]
    public string? Library { get; init; }

    /// <summary>
    /// The arguments passed to <see cref="Function"/>, in this order: a page value such as
    /// PrimaryControl (the form context) or SelectedControl (the grid context), a quoted
    /// string, a number or true/false. See <see cref="RibbonParameter"/>.
    /// </summary>
    [YamlMember(Order = 3)]
    public IReadOnlyList<RibbonParameter>? Parameters { get; init; }

    /// <summary>Enable rules, all of which must pass for the control to be enabled (hidden on the command bar otherwise). Absent when none.</summary>
    [YamlMember(Order = 4)]
    public IReadOnlyList<RibbonRule>? EnableRules { get; init; }

    /// <summary>Display rules, all of which must pass for the control to show. Absent when none.</summary>
    [YamlMember(Order = 5)]
    public IReadOnlyList<RibbonRule>? DisplayRules { get; init; }

    /// <summary>True when the YAML gave a plain string: use the existing command <see cref="Id"/> unchanged, write no definition.</summary>
    [YamlIgnore]
    public bool IsReference { get; init; }
}

/// <summary>
/// One argument of a JavaScript action or custom rule, passed in the order listed
/// (Learn: parameters "must be included in the order expected by the function",
/// https://learn.microsoft.com/power-apps/developer/model-driven-apps/define-ribbon-actions ).
///
/// YAML shorthand, resolved by YAML's own scalar rules: an unquoted value that is a
/// CrmParameter name (PrimaryControl, SelectedControl, FirstPrimaryItemId, ...) is a
/// <c>&lt;CrmParameter&gt;</c>; any other string, quoted or not, a
/// <c>&lt;StringParameter&gt;</c>; an unquoted integer an <c>&lt;IntParameter&gt;</c>;
/// unquoted true/false a <c>&lt;BoolParameter&gt;</c>. A quoted "PrimaryControl" is a
/// string. A decimal, or anything ambiguous, uses the mapping form with exactly one key:
/// {crm: ...}, {string: ...}, {int: ...}, {bool: ...} or {decimal: "1.50"}.
/// </summary>
[SchemaPlainStringShorthand(AlsoIntegerOrBoolean = true, SuggestionsProviderType = typeof(RibbonVocabulary), SuggestionsMemberName = nameof(RibbonVocabulary.CrmParameters))]
public sealed class RibbonParameter
{
    /// <summary>A page value (<c>CrmParameter</c>), e.g. PrimaryControl.</summary>
    [YamlMember(Order = 0)]
    [SchemaEnum(typeof(RibbonVocabulary), nameof(RibbonVocabulary.CrmParameterValues))]
    public string? Crm { get; init; }

    /// <summary>A string (<c>StringParameter</c>).</summary>
    [YamlMember(Alias = "string", Order = 1)]
    public string? String { get; init; }

    /// <summary>An integer (<c>IntParameter</c>).</summary>
    [YamlMember(Alias = "int", Order = 2)]
    public int? Int { get; init; }

    /// <summary>True or false (<c>BoolParameter</c>).</summary>
    [YamlMember(Alias = "bool", Order = 3)]
    public bool? Bool { get; init; }

    /// <summary>A decimal (<c>DecimalParameter</c>), kept as written so "1.50" round-trips exactly.</summary>
    [YamlMember(Alias = "decimal", Order = 4)]
    public string? Decimal { get; init; }
}
