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
    private const int EndStep = 10;
    private const int EmptyContainerSequence = 100;

    /// <summary>Straight after <paramref name="anchor"/>: above it and below the next higher sibling.</summary>
    public static RibbonSequenceResult PlaceAfter(RibbonSibling anchor, IReadOnlyList<RibbonSibling> siblings, int? currentSequence, string containerId)
    {
        var next = siblings
            .Where(sibling => sibling.Sequence > anchor.Sequence)
            .OrderBy(sibling => sibling.Sequence)
            .FirstOrDefault();

        if (next is null)
        {
            return currentSequence is { } kept && kept > anchor.Sequence
                ? new RibbonSequenceResult(kept, null)
                : new RibbonSequenceResult(anchor.Sequence + EndStep, null);
        }

        return Between(anchor, next, currentSequence, containerId);
    }

    /// <summary>Straight before <paramref name="anchor"/>: below it and above the next lower sibling.</summary>
    public static RibbonSequenceResult PlaceBefore(RibbonSibling anchor, IReadOnlyList<RibbonSibling> siblings, int? currentSequence, string containerId)
    {
        var previous = siblings
            .Where(sibling => sibling.Sequence < anchor.Sequence)
            .OrderByDescending(sibling => sibling.Sequence)
            .FirstOrDefault();

        if (previous is null)
        {
            if (currentSequence is { } kept && kept >= 1 && kept < anchor.Sequence)
            {
                return new RibbonSequenceResult(kept, null);
            }

            var below = anchor.Sequence - EndStep;
            if (below >= 1)
            {
                return new RibbonSequenceResult(below, null);
            }

            var half = anchor.Sequence / 2;
            return half >= 1
                ? new RibbonSequenceResult(half, null)
                : new RibbonSequenceResult(null, $"no free sequence before {anchor.Id} ({anchor.Sequence}) in {containerId}, because sequences must be positive; set sequence explicitly");
        }

        return Between(previous, anchor, currentSequence, containerId);
    }

    /// <summary>After every sibling (highest + 10), or 100 when there are none.</summary>
    public static RibbonSequenceResult PlaceLast(IReadOnlyList<RibbonSibling> siblings, int? currentSequence)
    {
        if (siblings.Count == 0)
        {
            return new RibbonSequenceResult(currentSequence is { } kept && kept >= 1 ? kept : EmptyContainerSequence, null);
        }

        var highest = siblings.Max(sibling => sibling.Sequence);
        return currentSequence is { } current && current > highest
            ? new RibbonSequenceResult(current, null)
            : new RibbonSequenceResult(highest + EndStep, null);
    }

    private static RibbonSequenceResult Between(RibbonSibling lower, RibbonSibling upper, int? currentSequence, string containerId)
    {
        if (currentSequence is { } kept && kept > lower.Sequence && kept < upper.Sequence)
        {
            return new RibbonSequenceResult(kept, null);
        }

        if (upper.Sequence - lower.Sequence < 2)
        {
            return new RibbonSequenceResult(null, $"no free sequence between {lower.Id} ({lower.Sequence}) and {upper.Id} ({upper.Sequence}) in {containerId}; set sequence explicitly");
        }

        return new RibbonSequenceResult((int)Math.Floor((lower.Sequence + (double)upper.Sequence) / 2), null);
    }
}
