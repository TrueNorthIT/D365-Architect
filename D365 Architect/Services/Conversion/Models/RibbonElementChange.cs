using YamlDotNet.Serialization;

namespace D365Architect.Services.Conversion.Models;

/// <summary>
/// A change to an existing control this table's diff doesn't add (usually an
/// out-of-the-box button). Only the properties given change; the rest are copied
/// from the base element: the table's own live copy of the control when its diff
/// has one (the moved copy for a move, the in-place override otherwise), else the
/// control as the effective ribbon has it.
///
/// Relabel, new icon or new command, staying where it is: one <c>CustomAction</c>
/// whose <c>Location</c> is the control's own id, carrying the changed copy under
/// the same id (Learn: "If you want to replace an existing ribbon element with a
/// custom ribbon element, you can overwrite that element by specifying a
/// CustomAction.Location value identical to the existing element",
/// https://learn.microsoft.com/power-apps/developer/model-driven-apps/define-custom-actions-modify-ribbon ).
/// A move (after/before, or group/sequence, within the control's group or to
/// another): a <c>HideCustomAction</c> of the control plus a copy added to the
/// target group's controls that keeps the control's id, because an in-place
/// override with a new sequence doesn't reorder it (see the design doc). When the
/// live diff has both a moved copy and an in-place override of the control, a
/// change edits the move.
/// </summary>
public sealed class RibbonElementChange
{
    /// <summary>The existing control's id, e.g. "Mscrm.Form.tn_example.Assign".</summary>
    [YamlMember(Order = 0)]
    public required string Id { get; init; }

    /// <summary>A new label: a plain string or a map of language code to text. Omit to keep the current one.</summary>
    [YamlMember(Order = 1)]
    public RibbonLabel? Label { get; init; }

    /// <summary>A new tooltip heading. Omit to keep the current one.</summary>
    [YamlMember(Order = 2)]
    public RibbonLabel? ToolTipTitle { get; init; }

    /// <summary>A new tooltip text. Omit to keep the current one.</summary>
    [YamlMember(Order = 3)]
    public RibbonLabel? ToolTip { get; init; }

    /// <summary>New alternative text. Omit to keep the current one.</summary>
    [YamlMember(Order = 4)]
    public RibbonLabel? Alt { get; init; }

    /// <summary>A new 16x16 icon, a web resource name. Omit to keep the current one.</summary>
    [YamlMember(Order = 5)]
    public string? Icon { get; init; }

    /// <summary>A new 32x32 icon, a web resource name. Omit to keep the current one.</summary>
    [YamlMember(Order = 6)]
    public string? LargeIcon { get; init; }

    /// <summary>A new Unified Interface icon. Omit to keep the current one.</summary>
    [YamlMember(Order = 7)]
    public string? ModernImage { get; init; }

    /// <summary>Move the control straight after this control (which may be in another group).</summary>
    [YamlMember(Order = 8)]
    public string? After { get; init; }

    /// <summary>Move the control straight before this control (which may be in another group).</summary>
    [YamlMember(Order = 9)]
    public string? Before { get; init; }

    /// <summary>Move the control to this group (with <see cref="Sequence"/>, or alone to place it last). Export writes this for a control moved to another group.</summary>
    [YamlMember(Order = 10)]
    public string? Group { get; init; }

    /// <summary>A new position: in <see cref="Group"/> if given, else in the control's own group. Omit (with no <see cref="After"/>/<see cref="Before"/>/<see cref="Group"/>) to keep its position.</summary>
    [YamlMember(Order = 11)]
    public int? Sequence { get; init; }

    /// <summary>
    /// Point the control at a different command: an existing command's id, or a command
    /// written here. A command written here under the id of an existing command replaces
    /// it for every control that uses it, as a top-level <c>commands</c> entry does, and
    /// the import warns, listing those controls.
    /// </summary>
    [YamlMember(Order = 12)]
    public RibbonCommand? Command { get; init; }

    /// <summary>Only present when the live CustomAction's id isn't the generated one. Leave as exported.</summary>
    [YamlMember(Order = 13)]
    public string? CustomActionId { get; init; }
}
