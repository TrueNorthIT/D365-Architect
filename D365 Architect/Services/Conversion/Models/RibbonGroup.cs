using YamlDotNet.Serialization;

namespace D365Architect.Services.Conversion.Models;

/// <summary>
/// A new group of controls in a tab: one <c>CustomAction</c> adding the
/// <c>&lt;Group&gt;</c> at <c>&lt;tab&gt;.Groups._children</c>, plus the
/// <c>&lt;MaxSize&gt;</c> every group needs in its tab's scaling (Learn: "Each
/// &lt;Tab&gt; element must contain one &lt;MaxSize&gt; in the &lt;Scaling&gt;",
/// https://learn.microsoft.com/power-apps/developer/model-driven-apps/define-scaling-ribbon-elements ).
/// Buttons go in it with <see cref="RibbonButton.Group"/> set to this group's id.
/// </summary>
public sealed class RibbonGroup
{
    /// <summary>The group's id, unique across the ribbon, e.g. "tn.tn_example.Form.Actions".</summary>
    [YamlMember(Order = 0)]
    public required string Id { get; init; }

    /// <summary>The tab to add the group to: an existing tab's id, or one of this ribbon's new tabs.</summary>
    [YamlMember(Order = 1)]
    public required string Tab { get; init; }

    /// <summary>The group's title: a plain string or a map of language code to text.</summary>
    [YamlMember(Order = 2)]
    public RibbonLabel? Title { get; init; }

    /// <summary>The group's description. Omit for none.</summary>
    [YamlMember(Order = 3)]
    public RibbonLabel? Description { get; init; }

    /// <summary>Place the group straight after this group in the same tab.</summary>
    [YamlMember(Order = 4)]
    public string? After { get; init; }

    /// <summary>Place the group straight before this group in the same tab.</summary>
    [YamlMember(Order = 5)]
    public string? Before { get; init; }

    /// <summary>Position within the tab. Omit (with no <see cref="After"/>/<see cref="Before"/>) to place it last.</summary>
    [YamlMember(Order = 6)]
    public int? Sequence { get; init; }

    /// <summary>The group template (<c>Template</c>). Omit for "Mscrm.Templates.Flexible2"; without a template none of the group's controls render.</summary>
    [YamlMember(Order = 7)]
    public string? Template { get; init; }

    /// <summary>The template layout the group shows at full width (its MaxSize <c>Size</c>, case-sensitive). Omit for "LargeMedium".</summary>
    [YamlMember(Order = 8)]
    public string? Size { get; init; }

    /// <summary>Only present when the live CustomAction's id isn't "&lt;id&gt;.CustomAction". Leave as exported.</summary>
    [YamlMember(Order = 9)]
    public string? CustomActionId { get; init; }
}

/// <summary>
/// A new tab: one <c>CustomAction</c> adding the <c>&lt;Tab&gt;</c> (with its empty
/// <c>Scaling</c> and <c>Groups</c>, both required by the schema) to the ribbon's
/// tab collection. Give it groups with <see cref="RibbonGroup.Tab"/> set to this id.
/// </summary>
public sealed class RibbonTab
{
    /// <summary>The tab's id, unique across the ribbon.</summary>
    [YamlMember(Order = 0)]
    public required string Id { get; init; }

    /// <summary>The tab's title: a plain string or a map of language code to text.</summary>
    [YamlMember(Order = 1)]
    public RibbonLabel? Title { get; init; }

    /// <summary>The tab's description. Omit for none.</summary>
    [YamlMember(Order = 2)]
    public RibbonLabel? Description { get; init; }

    /// <summary>Place the tab straight after this tab.</summary>
    [YamlMember(Order = 3)]
    public string? After { get; init; }

    /// <summary>Place the tab straight before this tab.</summary>
    [YamlMember(Order = 4)]
    public string? Before { get; init; }

    /// <summary>Position among the tabs. Omit (with no <see cref="After"/>/<see cref="Before"/>) to place it last.</summary>
    [YamlMember(Order = 5)]
    public int? Sequence { get; init; }

    /// <summary>The id of a command whose rules decide when the tab shows. Omit for always.</summary>
    [YamlMember(Order = 6)]
    public string? Command { get; init; }

    /// <summary>Only present when the live CustomAction's id isn't "&lt;id&gt;.CustomAction". Leave as exported.</summary>
    [YamlMember(Order = 7)]
    public string? CustomActionId { get; init; }
}
