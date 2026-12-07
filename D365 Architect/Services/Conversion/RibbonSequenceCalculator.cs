namespace D365Architect.Services.Conversion;

/// <summary>A sibling of the element being placed: its id and <c>Sequence</c>.</summary>
public sealed record RibbonSibling(string Id, int Sequence);

/// <summary>
/// The outcome of placing one element: the <see cref="Sequence"/> to write, or why none
/// fits (<see cref="Error"/>, worded for the user, e.g. "no free sequence between
/// Mscrm.Form.tn_example.Save (40) and Mscrm.Form.tn_example.SaveAndClose (41) in group
/// Mscrm.Form.tn_example.MainTab.Save; set sequence explicitly"). Exactly one is set.
/// </summary>
public sealed record RibbonSequenceResult(int? Sequence, string? Error);

/// <summary>
/// Chooses the <c>Sequence</c> for an element placed relative to its siblings, by the
/// rules in <c>docs/ribbon-design.md</c> ("Sequence rules"). Pure. Learn only says a
/// value between the neighbours' is needed
/// (https://learn.microsoft.com/power-apps/developer/model-driven-apps/define-custom-actions-modify-ribbon );
/// the midpoint, the ±10 at the ends, 100 in an empty container, never renumbering
/// siblings and keeping a still-valid current value are this tool's decisions.
///
/// <paramref name="siblings"/> never contains the element being placed, and may be in
/// any order. <paramref name="currentSequence"/> is the element's sequence in the live
/// diff, when it has one: kept whenever it still satisfies the placement, so importing
/// the same file twice gives the same value (REQ-16).
/// </summary>
public static class RibbonSequenceCalculator
{
    /// <summary>Straight after <paramref name="anchor"/>: above it and below the next higher sibling.</summary>
    public static RibbonSequenceResult PlaceAfter(RibbonSibling anchor, IReadOnlyList<RibbonSibling> siblings, int? currentSequence, string containerId) => throw new NotImplementedException();

    /// <summary>Straight before <paramref name="anchor"/>: below it and above the next lower sibling.</summary>
    public static RibbonSequenceResult PlaceBefore(RibbonSibling anchor, IReadOnlyList<RibbonSibling> siblings, int? currentSequence, string containerId) => throw new NotImplementedException();

    /// <summary>After every sibling (highest + 10), or 100 when there are none.</summary>
    public static RibbonSequenceResult PlaceLast(IReadOnlyList<RibbonSibling> siblings, int? currentSequence) => throw new NotImplementedException();
}
