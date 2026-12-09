using D365Architect.Services.Schema;
using YamlDotNet.Serialization;

namespace D365Architect.Services.Conversion.Models;

/// <summary>
/// One condition of an enable or display rule: exactly one of the condition
/// properties below, plus the optional <see cref="Invert"/>/<see cref="Default"/>
/// every rule type takes (the schema's <c>StandardRuleAttributes</c>). Which
/// conditions an enable rule or a display rule may use follows the vendored ribbon
/// schema's <c>EnableRulesGroup</c>/<c>DisplayRulesGroup</c>; any other rule type is
/// written as raw XML (<see cref="RibbonRule.Xml"/>). Rule types:
/// https://learn.microsoft.com/power-apps/developer/model-driven-apps/define-ribbon-enable-rules
/// and https://learn.microsoft.com/power-apps/developer/model-driven-apps/define-ribbon-display-rules .
/// </summary>
public class RibbonRuleCondition
{
    /// <summary>The form's state (<c>FormStateRule</c>): Create, Existing, ReadOnly, Disabled or BulkEdit. Enable and display rules.</summary>
    [YamlMember(Order = 10)]
    [SchemaEnum(typeof(RibbonVocabulary), nameof(RibbonVocabulary.FormStates))]
    public string? FormState { get; init; }

    /// <summary>The form's type (<c>FormTypeRule</c>), e.g. Main or QuickCreate. Display rules only.</summary>
    [YamlMember(Order = 11)]
    [SchemaEnum(typeof(RibbonVocabulary), nameof(RibbonVocabulary.FormTypes))]
    public string? FormType { get; init; }

    /// <summary>The client (<c>CrmClientTypeRule</c>): Web or Outlook. Enable and display rules.</summary>
    [YamlMember(Order = 12)]
    [SchemaEnum(typeof(RibbonVocabulary), nameof(RibbonVocabulary.ClientTypes))]
    public string? ClientType { get; init; }

    /// <summary>How commands are presented (<c>CommandClientTypeRule</c>): Modern, Refresh or Legacy. Enable and display rules.</summary>
    [YamlMember(Order = 13)]
    [SchemaEnum(typeof(RibbonVocabulary), nameof(RibbonVocabulary.CommandClientTypes))]
    public string? CommandClientType { get; init; }

    /// <summary>The current table (<c>EntityRule</c>). Enable and display rules.</summary>
    [YamlMember(Order = 14)]
    public RibbonEntityCondition? Entity { get; init; }

    /// <summary>The user's privilege on a table (<c>EntityPrivilegeRule</c>). Display rules only.</summary>
    [YamlMember(Order = 15)]
    public RibbonEntityPrivilegeCondition? EntityPrivilege { get; init; }

    /// <summary>The user's privilege on the record (<c>RecordPrivilegeRule</c>). Enable rules only.</summary>
    [YamlMember(Order = 16)]
    public RibbonRecordPrivilegeCondition? RecordPrivilege { get; init; }

    /// <summary>A privilege that isn't on a table (<c>MiscellaneousPrivilegeRule</c>), e.g. prvExportToExcel. Display rules only.</summary>
    [YamlMember(Order = 17)]
    public RibbonMiscellaneousPrivilegeCondition? MiscellaneousPrivilege { get; init; }

    /// <summary>How many grid rows are selected (<c>SelectionCountRule</c>). Enable rules only.</summary>
    [YamlMember(Order = 18)]
    public RibbonSelectionCountCondition? SelectionCount { get; init; }

    /// <summary>A column's value on the record (<c>ValueRule</c>); the column must be on the form or grid. Enable and display rules.</summary>
    [YamlMember(Order = 19)]
    public RibbonValueCondition? Value { get; init; }

    /// <summary>A JavaScript function returning true/false or a Promise (<c>CustomRule</c>). Enable rules only.</summary>
    [YamlMember(Order = 20)]
    public RibbonCustomCondition? Custom { get; init; }

    /// <summary>An organisation setting (<c>OrganizationSettingRule</c>), e.g. IsSharepointEnabled. Display rules only.</summary>
    [YamlMember(Order = 21)]
    [SchemaEnum(typeof(RibbonVocabulary), nameof(RibbonVocabulary.OrganizationSettings))]
    public string? OrganizationSetting { get; init; }

    /// <summary>Only present when true: pass when the condition fails (<c>InvertResult</c>).</summary>
    [YamlMember(Order = 30)]
    public bool? Invert { get; init; }

    /// <summary>The result to use when the condition can't be evaluated (<c>Default</c>). Omit for the platform's own default.</summary>
    [YamlMember(Order = 31)]
    public bool? Default { get; init; }
}

/// <summary>
/// One entry of a command's <c>enableRules</c>/<c>displayRules</c>, or of the top-level
/// <c>rules</c>. Exactly one of:
/// <list type="bullet">
/// <item><see cref="Ref"/> — use an existing rule by id, e.g. Mscrm.CanWritePrimary (under a command only);</item>
/// <item>one condition (a <see cref="RibbonRuleCondition"/> property) — define a rule with that one condition;</item>
/// <item><see cref="Or"/> — define a rule that passes when any of its conditions does;</item>
/// <item><see cref="Xml"/> — define a rule as raw XML, for anything else.</item>
/// </list>
/// A defined rule's id is <see cref="Id"/>, or under a command
/// "&lt;command id&gt;.EnableRule.&lt;n&gt;"/".DisplayRule.&lt;n&gt;" (n counts that list's defined rules from 1).
/// </summary>
public sealed class RibbonRule : RibbonRuleCondition
{
    /// <summary>The id of an existing enable/display rule to use, unchanged. Nothing else may be set with it.</summary>
    [YamlMember(Order = 0)]
    public string? Ref { get; init; }

    /// <summary>The id of the rule this entry defines. Required in the top-level rules; optional under a command. Reusing an existing rule's id, in either place, overrides it, and the import warns.</summary>
    [YamlMember(Order = 1)]
    public string? Id { get; init; }

    /// <summary>Passes when any one of these conditions does (an <c>&lt;OrRule&gt;</c> with one <c>&lt;Or&gt;</c> per entry). At least two.</summary>
    [YamlMember(Order = 2)]
    public IReadOnlyList<RibbonRuleCondition>? Or { get; init; }

    /// <summary>
    /// The whole rule as raw XML: one <c>&lt;EnableRule Id="..."&gt;</c> or
    /// <c>&lt;DisplayRule Id="..."&gt;</c> element, matching the list it is in. Its Id is
    /// the rule's id; <see cref="Id"/> must be absent or equal.
    /// </summary>
    [YamlMember(Order = 3, ScalarStyle = YamlDotNet.Core.ScalarStyle.Literal)]
    public string? Xml { get; init; }
}

/// <summary>The top-level rule definitions, by kind.</summary>
public sealed class RibbonRuleDefinitions
{
    /// <summary>Enable rules defined (or overridden) by id. Absent when none.</summary>
    [YamlMember(Order = 0)]
    public IReadOnlyList<RibbonRule>? Enable { get; init; }

    /// <summary>Display rules defined (or overridden) by id. Absent when none.</summary>
    [YamlMember(Order = 1)]
    public IReadOnlyList<RibbonRule>? Display { get; init; }
}

/// <summary>An <c>EntityRule</c>: which table, and in what context.</summary>
public sealed class RibbonEntityCondition
{
    /// <summary>The table's logical name (<c>EntityName</c>). Omit for the current table.</summary>
    [YamlMember(Order = 0)]
    public string? Name { get; init; }

    /// <summary>PrimaryEntity or SelectedEntity (<c>AppliesTo</c>). Omit for the platform default.</summary>
    [YamlMember(Order = 1)]
    [SchemaEnum(typeof(RibbonVocabulary), nameof(RibbonVocabulary.AppliesTo))]
    public string? AppliesTo { get; init; }

    /// <summary>Where the table is shown (<c>Context</c>), e.g. Form or HomePageGrid. Omit for any.</summary>
    [YamlMember(Order = 2)]
    public string? Context { get; init; }
}

/// <summary>An <c>EntityPrivilegeRule</c>.</summary>
public sealed class RibbonEntityPrivilegeCondition
{
    /// <summary>The privilege (<c>PrivilegeType</c>): Create, Read, Write, Delete, Assign, Share, Append or AppendTo.</summary>
    [YamlMember(Order = 0)]
    [SchemaEnum(typeof(RibbonVocabulary), nameof(RibbonVocabulary.PrivilegeTypes))]
    public required string Privilege { get; init; }

    /// <summary>The depth needed (<c>PrivilegeDepth</c>): None, Basic, Local, Deep or Global.</summary>
    [YamlMember(Order = 1)]
    [SchemaEnum(typeof(RibbonVocabulary), nameof(RibbonVocabulary.PrivilegeDepths))]
    public required string Depth { get; init; }

    /// <summary>The table (<c>EntityName</c>). Omit for the current table.</summary>
    [YamlMember(Order = 2)]
    public string? Entity { get; init; }

    /// <summary>PrimaryEntity or SelectedEntity. Omit for the platform default.</summary>
    [YamlMember(Order = 3)]
    [SchemaEnum(typeof(RibbonVocabulary), nameof(RibbonVocabulary.AppliesTo))]
    public string? AppliesTo { get; init; }
}

/// <summary>A <c>RecordPrivilegeRule</c>.</summary>
public sealed class RibbonRecordPrivilegeCondition
{
    /// <summary>The privilege (<c>PrivilegeType</c>) on the record.</summary>
    [YamlMember(Order = 0)]
    [SchemaEnum(typeof(RibbonVocabulary), nameof(RibbonVocabulary.PrivilegeTypes))]
    public required string Privilege { get; init; }

    /// <summary>Only PrimaryEntity is allowed by the schema. Omit for the platform default.</summary>
    [YamlMember(Order = 1)]
    public string? AppliesTo { get; init; }
}

/// <summary>A <c>MiscellaneousPrivilegeRule</c>.</summary>
public sealed class RibbonMiscellaneousPrivilegeCondition
{
    /// <summary>The privilege's name (<c>PrivilegeName</c>), e.g. prvExportToExcel.</summary>
    [YamlMember(Order = 0)]
    public required string Name { get; init; }

    /// <summary>The depth needed. Omit for the platform default.</summary>
    [YamlMember(Order = 1)]
    [SchemaEnum(typeof(RibbonVocabulary), nameof(RibbonVocabulary.PrivilegeDepths))]
    public string? Depth { get; init; }
}

/// <summary>A <c>SelectionCountRule</c>.</summary>
public sealed class RibbonSelectionCountCondition
{
    /// <summary>The fewest rows that must be selected (<c>Minimum</c>). Omit for no minimum.</summary>
    [YamlMember(Order = 0)]
    public int? Min { get; init; }

    /// <summary>The most rows that may be selected (<c>Maximum</c>). Omit for no maximum.</summary>
    [YamlMember(Order = 1)]
    public int? Max { get; init; }

    /// <summary>PrimaryEntity or SelectedEntity. Omit for the platform default.</summary>
    [YamlMember(Order = 2)]
    [SchemaEnum(typeof(RibbonVocabulary), nameof(RibbonVocabulary.AppliesTo))]
    public string? AppliesTo { get; init; }
}

/// <summary>A <c>ValueRule</c>.</summary>
public sealed class RibbonValueCondition
{
    /// <summary>The column's logical name (<c>Field</c>).</summary>
    [YamlMember(Order = 0)]
    public required string Field { get; init; }

    /// <summary>The value to compare with (<c>Value</c>), as text; a choice column compares its integer value.</summary>
    [YamlMember(Order = 1)]
    public required string Value { get; init; }
}

/// <summary>A <c>CustomRule</c>: a JavaScript function deciding the rule.</summary>
public sealed class RibbonCustomCondition
{
    /// <summary>The function, e.g. "Complaint.canExtend".</summary>
    [YamlMember(Order = 0)]
    public required string Function { get; init; }

    /// <summary>The web resource holding it ($webresource: is added on import).</summary>
    [YamlMember(Order = 1)]
    public required string Library { get; init; }

    /// <summary>Arguments, in order, as for a command's parameters.</summary>
    [YamlMember(Order = 2)]
    public IReadOnlyList<RibbonParameter>? Parameters { get; init; }
}
