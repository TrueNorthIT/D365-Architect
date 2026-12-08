using D365Architect.Services.Conversion;
using D365Architect.Tests.TestSupport;
using Xunit;

namespace D365Architect.Tests.Services.Conversion;

/// <summary>
/// The sequence rules of <c>docs/ribbon-design.md</c> ("Sequence rules"), which place a new or moved ribbon element relative to its siblings:
/// REQ-3 ("A new button can be placed before or after an existing button": <c>after: Mscrm.Form.tn_example.SaveAndClose</c> puts it straight
/// after Save &amp; Close in the same group) and REQ-4 (placed by group and an explicit sequence, otherwise last). Pure:
/// <see cref="RibbonSequenceCalculator"/> takes the siblings (any order, never the element being placed) and gives the sequence to write, or an error.
/// Sibling values below follow the real Save group of the form ribbon (Save 10, Save and complete 20, Save and close 30, Save and new 40).
/// </summary>
[Trait("Feature", "ribbons")]
public sealed class RibbonSequenceCalculatorTests
{
    private const string Container = "Mscrm.Form.tn_example.MainTab.Save";

    private static readonly RibbonSibling Save = new("Mscrm.Form.tn_example.Save", 10);
    private static readonly RibbonSibling SaveAsComplete = new("Mscrm.Form.tn_example.SaveAsComplete", 20);
    private static readonly RibbonSibling SaveAndClose = new("Mscrm.Form.tn_example.SaveAndClose", 30);
    private static readonly RibbonSibling SaveAndNew = new("Mscrm.Form.tn_example.SaveAndNew", 40);

    private static readonly RibbonSibling[] SaveGroup = [Save, SaveAsComplete, SaveAndClose, SaveAndNew];

    private static void AssertSequence(int expected, RibbonSequenceResult result, string because)
    {
        Expect.True(result.Error is null, $"{because} Expected sequence {expected} but got the error <{result.Error}>.");
        Expect.Equal<int?>(expected, result.Sequence, because);
    }

    // REQ-3: "after: Mscrm.Form.tn_example.SaveAndClose puts it straight after Save & Close in the same group."
    // Rule 2: after A gives floor((A + next) / 2), next being the next higher sibling by Sequence.
    // Code path: RibbonSequenceCalculator.PlaceAfter.
    [Fact]
    [Trait("Requirement", "REQ-3")]
    public void PlaceAfter_BetweenTheAnchorAndTheNextSibling_GivesTheMidpoint()
    {
        var result = RibbonSequenceCalculator.PlaceAfter(SaveAndClose, SaveGroup, currentSequence: null, Container);

        AssertSequence(35, result, "REQ-3: straight after Save and close (30), whose next sibling is Save and new (40), the midpoint is 35.");
    }

    // Rule 2: the midpoint is floored, so an odd distance still gives a whole number strictly between the neighbours.
    [Fact]
    [Trait("Requirement", "REQ-3")]
    public void PlaceAfter_AnOddDistanceToTheNextSibling_FloorsTheMidpoint()
    {
        var result = RibbonSequenceCalculator.PlaceAfter(SaveAndClose, [SaveAndClose, new RibbonSibling("next", 41)], currentSequence: null, Container);

        AssertSequence(35, result, "REQ-3: between 30 and 41 the midpoint 35.5 should be floored to 35.");
    }

    // Rule 2: "A + 10 if A is last".
    [Fact]
    [Trait("Requirement", "REQ-3")]
    public void PlaceAfter_TheLastSibling_GivesTenMoreThanTheAnchor()
    {
        var result = RibbonSequenceCalculator.PlaceAfter(SaveAndNew, SaveGroup, currentSequence: null, Container);

        AssertSequence(50, result, "REQ-3: after the last control (Save and new, 40) the sequence should be 40 + 10.");
    }

    // Rule 1: siblings are ordered by Sequence, not by the order they are given in (the effective ribbon's document order isn't sequence order).
    [Fact]
    [Trait("Requirement", "REQ-3")]
    public void PlaceAfter_SiblingsGivenOutOfSequenceOrder_StillUsesTheNextHigherSequence()
    {
        var shuffled = new[] { SaveAndNew, Save, SaveAndClose, SaveAsComplete };

        var result = RibbonSequenceCalculator.PlaceAfter(SaveAndClose, shuffled, currentSequence: null, Container);

        AssertSequence(35, result, "REQ-3: the next sibling is found by Sequence, whatever order the siblings were listed in.");
    }

    // Rule 1: out-of-the-box siblings can share a sequence (two controls at 45 in the real form Save group); the next sibling is the next higher value.
    [Fact]
    [Trait("Requirement", "REQ-3")]
    public void PlaceAfter_SiblingsThatShareASequence_UseTheNextHigherValue()
    {
        var siblings = new[] { new RibbonSibling("a", 40), new RibbonSibling("b", 45), new RibbonSibling("c", 45), new RibbonSibling("d", 50) };

        var result = RibbonSequenceCalculator.PlaceAfter(new RibbonSibling("b", 45), siblings, currentSequence: null, Container);

        AssertSequence(47, result, "REQ-3: after a control at 45 with the next higher sibling at 50 the midpoint is 47, despite the other control also at 45.");
    }

    // Rule 3: before B gives floor((prev + B) / 2).
    [Fact]
    [Trait("Requirement", "REQ-3")]
    public void PlaceBefore_BetweenThePreviousSiblingAndTheAnchor_GivesTheMidpoint()
    {
        var result = RibbonSequenceCalculator.PlaceBefore(SaveAndClose, SaveGroup, currentSequence: null, Container);

        AssertSequence(25, result, "REQ-3: straight before Save and close (30), whose previous sibling is Save and complete (20), the midpoint is 25.");
    }

    // Rule 3: "B - 10 if B is first".
    [Fact]
    [Trait("Requirement", "REQ-3")]
    public void PlaceBefore_TheFirstSibling_GivesTenLessThanTheAnchor()
    {
        var result = RibbonSequenceCalculator.PlaceBefore(new RibbonSibling("first", 30), [new RibbonSibling("first", 30), new RibbonSibling("second", 40)], currentSequence: null, Container);

        AssertSequence(20, result, "REQ-3: before the first control (30) the sequence should be 30 - 10.");
    }

    // Rule 3: "If that is below 1, it gives floor(B / 2)": a sequence must stay positive.
    [Fact]
    [Trait("Requirement", "REQ-3")]
    public void PlaceBefore_TheFirstSiblingTooLowToSubtractTen_GivesHalfTheAnchor()
    {
        var result = RibbonSequenceCalculator.PlaceBefore(Save, SaveGroup, currentSequence: null, Container);

        AssertSequence(5, result, "REQ-3: before the first control (10), 10 - 10 is not positive, so the sequence should be floor(10 / 2) = 5.");
    }

    // Rule 4: "No integer gap (the neighbours are adjacent) is an error suggesting an explicit sequence. Siblings are never renumbered."
    // The error is worded for the user and names both neighbours, their sequences and the group (see RibbonSequenceResult).
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void PlaceAfter_AdjacentNeighbours_ReturnsAnErrorAskingForAnExplicitSequence()
    {
        var result = RibbonSequenceCalculator.PlaceAfter(Save, [Save, new RibbonSibling("Mscrm.Form.tn_example.SaveAndClose", 11)], currentSequence: null, Container);

        Expect.True(result.Sequence is null, $"REQ-17: with no free sequence between 10 and 11 no sequence should be chosen, but got {result.Sequence}.");
        var error = result.Error ?? "";
        Expect.Contains("Mscrm.Form.tn_example.Save", error, "REQ-17: the error should name the anchor.");
        Expect.Contains("Mscrm.Form.tn_example.SaveAndClose", error, "REQ-17: the error should name the next sibling.");
        Expect.Contains("(10)", error, "REQ-17: the error should give the anchor's sequence.");
        Expect.Contains("(11)", error, "REQ-17: the error should give the next sibling's sequence.");
        Expect.Contains(Container, error, "REQ-17: the error should name the group.");
        Expect.Contains("sequence", error, "REQ-17: the error should tell the user to set sequence explicitly.");
    }

    // Rule 4, the boundary: a gap of two leaves exactly one whole number between the neighbours, so there is no error.
    [Fact]
    [Trait("Requirement", "REQ-3")]
    public void PlaceAfter_NeighboursTwoApart_UsesTheOneFreeSequenceBetweenThem()
    {
        var result = RibbonSequenceCalculator.PlaceAfter(new RibbonSibling("a", 40), [new RibbonSibling("a", 40), new RibbonSibling("b", 42)], currentSequence: null, Container);

        AssertSequence(41, result, "REQ-3: 41 is the only whole number between 40 and 42, so it should be chosen rather than reporting no gap.");
    }

    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void PlaceBefore_AdjacentNeighbours_ReturnsAnErrorAskingForAnExplicitSequence()
    {
        var result = RibbonSequenceCalculator.PlaceBefore(new RibbonSibling("b", 41), [new RibbonSibling("a", 40), new RibbonSibling("b", 41)], currentSequence: null, Container);

        Expect.True(result.Sequence is null, $"REQ-17: with no free sequence between 40 and 41 no sequence should be chosen, but got {result.Sequence}.");
        Expect.Contains("sequence", result.Error ?? "", "REQ-17: the error should tell the user to set sequence explicitly.");
    }

    // Rule 5: "Empty container gives 100."
    [Fact]
    [Trait("Requirement", "REQ-4")]
    public void PlaceLast_AnEmptyContainer_GivesOneHundred()
    {
        var result = RibbonSequenceCalculator.PlaceLast([], currentSequence: null);

        AssertSequence(100, result, "REQ-4: a group with no controls yet should start at 100.");
    }

    // Rule 5: "Group alone gives last + 10" (REQ-4: `group` without `sequence` places the control last in the group).
    [Fact]
    [Trait("Requirement", "REQ-4")]
    public void PlaceLast_AfterTheHighestSibling_GivesTenMore()
    {
        var shuffled = new[] { SaveAndNew, Save, SaveAndClose };

        var result = RibbonSequenceCalculator.PlaceLast(shuffled, currentSequence: null);

        AssertSequence(50, result, "REQ-4: last in the group should be the highest sequence (40) + 10, whatever order the siblings were listed in.");
    }

    // Rule 6: stability. A live sequence that still lies strictly between the same neighbours is kept, which makes a second import a no-op (REQ-16).
    [Fact]
    [Trait("Requirement", "REQ-16")]
    public void PlaceAfter_ACurrentSequenceStillBetweenTheNeighbours_IsKept()
    {
        var result = RibbonSequenceCalculator.PlaceAfter(SaveAndClose, SaveGroup, currentSequence: 33, Container);

        AssertSequence(33, result, "REQ-16: 33 is still between Save and close (30) and Save and new (40), so it should be kept rather than recomputed as 35.");
    }

    [Fact]
    [Trait("Requirement", "REQ-16")]
    public void PlaceBefore_ACurrentSequenceStillBetweenTheNeighbours_IsKept()
    {
        var result = RibbonSequenceCalculator.PlaceBefore(SaveAndClose, SaveGroup, currentSequence: 27, Container);

        AssertSequence(27, result, "REQ-16: 27 is still between Save and complete (20) and Save and close (30), so it should be kept rather than recomputed as 25.");
    }

    // Rule 6: a current sequence that no longer satisfies the placement (it is not strictly between the neighbours) is replaced.
    [Theory]
    [Trait("Requirement", "REQ-16")]
    [InlineData(30)]
    [InlineData(40)]
    [InlineData(45)]
    [InlineData(12)]
    public void PlaceAfter_ACurrentSequenceOutsideTheNeighbours_IsRecomputed(int stale)
    {
        var result = RibbonSequenceCalculator.PlaceAfter(SaveAndClose, SaveGroup, currentSequence: stale, Container);

        AssertSequence(35, result, $"REQ-16: {stale} is not strictly between 30 and 40, so the placement should be recomputed.");
    }

    // Rule 6 for a control placed last: a current sequence above every sibling is kept; one that isn't above them all is replaced.
    [Fact]
    [Trait("Requirement", "REQ-16")]
    public void PlaceLast_ACurrentSequenceAboveEverySibling_IsKept()
    {
        var result = RibbonSequenceCalculator.PlaceLast(SaveGroup, currentSequence: 85);

        AssertSequence(85, result, "REQ-16: 85 is still after every sibling (highest 40), so it should be kept rather than recomputed as 50.");
    }

    [Fact]
    [Trait("Requirement", "REQ-16")]
    public void PlaceLast_ACurrentSequenceNoLongerAfterEverySibling_IsRecomputed()
    {
        var result = RibbonSequenceCalculator.PlaceLast(SaveGroup, currentSequence: 35);

        AssertSequence(50, result, "REQ-16: 35 is below Save and new (40), so the control is no longer last and the placement should be recomputed as 50.");
    }
}
