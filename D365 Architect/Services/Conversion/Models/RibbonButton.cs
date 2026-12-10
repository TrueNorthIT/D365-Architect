using YamlDotNet.Serialization;

namespace D365Architect.Services.Conversion.Models;

/// <summary>
/// A new control this table adds to a ribbon: a button, a flyout (a button that
/// opens a menu of <see cref="Items"/>) or a split button (a button with its own
/// command plus a menu). Written as one <c>CustomAction</c> at
/// <c>&lt;group&gt;.Controls._children</c>
/// (https://learn.microsoft.com/power-apps/developer/model-driven-apps/define-custom-actions-modify-ribbon ).
///
/// Placement: exactly one of <see cref="After"/>, <see cref="Before"/> or
/// <see cref="Group"/>. Export always writes <see cref="Group"/> and
/// <see cref="Sequence"/>, since a placement relative to a neighbour is resolved to
/// a sequence on import and can't be read back.
/// </summary>
public sealed class RibbonButton
{
    /// <summary>
    /// The control's id, unique across the ribbon, e.g. "tn.tn_example.Form.Extend".
    /// Start it with your publisher prefix. Every id this tool generates for the
    /// button (its CustomAction, labels, command) is derived from it.
    /// </summary>
    [YamlMember(Order = 0)]
    public required string Id { get; init; }

    /// <summary>"button" (the default, omitted), "flyout" or "split".</summary>
    [YamlMember(Order = 1)]
    [Schema.SchemaEnum(typeof(RibbonVocabulary), nameof(RibbonVocabulary.ButtonTypes))]
    public string? Type { get; init; }

    /// <summary>The text shown on the button: a plain string, or a map of language code to text, e.g. {1033: Extend, 1036: Prolonger}.</summary>
    [YamlMember(Order = 2)]
    public RibbonLabel? Label { get; init; }

    /// <summary>The tooltip's heading. Omit for none.</summary>
    [YamlMember(Order = 3)]
    public RibbonLabel? ToolTipTitle { get; init; }

    /// <summary>The tooltip's text. Omit for none.</summary>
    [YamlMember(Order = 4)]
    public RibbonLabel? ToolTip { get; init; }

    /// <summary>Alternative text for the button (its <c>Alt</c>). Omit for none.</summary>
    [YamlMember(Order = 5)]
    public RibbonLabel? Alt { get; init; }

    /// <summary>The 16x16 icon: a web resource name, e.g. "tn_/icons/extend.svg" ($webresource: is added on import).</summary>
    [YamlMember(Order = 6)]
    public string? Icon { get; init; }

    /// <summary>The 32x32 icon, as <see cref="Icon"/>. Omit for none.</summary>
    [YamlMember(Order = 7)]
    public string? LargeIcon { get; init; }

    /// <summary>The Unified Interface icon (<c>ModernImage</c>): a Fluent icon name such as "Add", or a web resource name. Written as given, never prefixed.</summary>
    [YamlMember(Order = 8)]
    public string? ModernImage { get; init; }

    /// <summary>Place the button straight after this control, in the same group, e.g. "Mscrm.Form.tn_example.SaveAndClose".</summary>
    [YamlMember(Order = 9)]
    public string? After { get; init; }

    /// <summary>Place the button straight before this control, in the same group.</summary>
    [YamlMember(Order = 10)]
    public string? Before { get; init; }

    /// <summary>The group to put the button in, e.g. "Mscrm.Form.tn_example.MainTab.Save". Use with <see cref="Sequence"/>, or alone to place it last.</summary>
    [YamlMember(Order = 11)]
    public string? Group { get; init; }

    /// <summary>Position within the group (lower comes first). Only with <see cref="Group"/>; computed for <see cref="After"/>/<see cref="Before"/>.</summary>
    [YamlMember(Order = 12)]
    public int? Sequence { get; init; }

    /// <summary>
    /// The control's group-template slot (<c>TemplateAlias</c>). Omit for "o2". Only
    /// change it to match a group whose template has no "o2" slot.
    /// </summary>
    [YamlMember(Order = 13)]
    public string? TemplateAlias { get; init; }

    /// <summary>
    /// What clicking runs, and when the button shows and is enabled: the id of an
    /// existing command as a plain string, or a command written here. Optional for a
    /// flyout (its items carry the commands); required for a button or split button.
    /// </summary>
    [YamlMember(Order = 14)]
    public RibbonCommand? Command { get; init; }

    /// <summary>The menu's buttons, for a flyout or split button. At least one; not allowed on a plain button.</summary>
    [YamlMember(Order = 15)]
    public IReadOnlyList<RibbonMenuItem>? Items { get; init; }

    /// <summary>
    /// Only present when the live CustomAction's id isn't the one this tool would
    /// generate ("&lt;id&gt;.CustomAction"), e.g. one another tool created. Leave as exported.
    /// </summary>
    [YamlMember(Order = 16)]
    public string? CustomActionId { get; init; }
}

/// <summary>One button in a flyout or split button's menu. Menus nest one level only; a nested flyout is kept as raw XML.</summary>
public sealed class RibbonMenuItem
{
    /// <summary>The menu button's id, unique across the ribbon.</summary>
    [YamlMember(Order = 0)]
    public required string Id { get; init; }

    /// <summary>The text shown: a plain string or a map of language code to text.</summary>
    [YamlMember(Order = 1)]
    public RibbonLabel? Label { get; init; }

    /// <summary>The tooltip's heading. Omit for none.</summary>
    [YamlMember(Order = 2)]
    public RibbonLabel? ToolTipTitle { get; init; }

    /// <summary>The tooltip's text. Omit for none.</summary>
    [YamlMember(Order = 3)]
    public RibbonLabel? ToolTip { get; init; }

    /// <summary>Alternative text. Omit for none.</summary>
    [YamlMember(Order = 4)]
    public RibbonLabel? Alt { get; init; }

    /// <summary>The 16x16 icon, a web resource name.</summary>
    [YamlMember(Order = 5)]
    public string? Icon { get; init; }

    /// <summary>The 32x32 icon, a web resource name.</summary>
    [YamlMember(Order = 6)]
    public string? LargeIcon { get; init; }

    /// <summary>The Unified Interface icon: a Fluent icon name or a web resource name, written as given.</summary>
    [YamlMember(Order = 7)]
    public string? ModernImage { get; init; }

    /// <summary>Position in the menu. Omit to number items 10, 20, 30... in the order listed.</summary>
    [YamlMember(Order = 8)]
    public int? Sequence { get; init; }

    /// <summary>The id of an existing command, or a command written here. Required.</summary>
    [YamlMember(Order = 9)]
    public RibbonCommand? Command { get; init; }
}
