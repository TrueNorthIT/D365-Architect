using System.Xml.Linq;
using D365Architect.Services.Conversion;
using D365Architect.Services.Conversion.Models;
using D365Architect.Tests.TestSupport;
using Xunit;
using static D365Architect.Tests.TestSupport.RibbonFixtures;

namespace D365Architect.Tests.Services.Conversion;

/// <summary>
/// How <see cref="RibbonDiffMerger.Merge"/> treats the table's live diff (<c>docs/ribbon-design.md</c>, "Merge algorithm" and "Removal semantics"):
/// REQ-14 removals only with <c>--allow-removals</c>, REQ-15 merge into the live diff and never overwrite it, REQ-16 importing the same file
/// twice gives no changes (including when only order or whitespace differ, as Dataverse sorts every section by id). Live diffs are the real
/// ones from the 2026-12-07 spike (<c>Fixtures/Ribbon/live_diff_basic.xml</c>: a form button, a grid button, a relabelled Assign, a hidden Deactivate;
/// <c>live_diff_full.xml</c> adds moves, a group, a flyout, a split button).
/// </summary>
[Trait("Feature", "ribbons")]
public sealed class RibbonDiffMergerMergeTests
{
    private const string Extend = "tn.tn_example.Form.Extend";
    private const string Library = "tn_/scripts/tn_example.js";

    private static RibbonButton ExtendButton(string? label = "Extend") => new RibbonButton
    {
        Id = Extend,
        Label = label is null ? null : Label(label),
        After = SaveAndClose,
        Command = JavaScriptCommand("TnExample.extend", Library, Crm("PrimaryControl")),
    };

    private static RibbonDefinition ExtendOnly(string? label = "Extend") => Definition(Form(buttons: [ExtendButton(label)]));

    private static bool HasAction(XElement diff, string customActionId) => CustomActions(diff).Any(action => AttributeOf(action, "Id") == customActionId);

    // ---- REQ-15: merge, never overwrite ----

    // REQ-15: "`ribbon import` merges into the live diff." Live fragments no YAML entry mentions are all still in the merged diff (kept, not dropped).
    // Code path: RibbonDiffMerger.Merge step 4 (unclaimed live fragments are kept).
    [Fact]
    [Trait("Requirement", "REQ-15")]
    public void Merge_AFileThatDoesNotMentionTheLiveFragments_KeepsEveryOneOfThem()
    {
        var live = LiveDiffBasic();

        var result = Merge(ExtendOnly(), live, liveDiffApplied: true);

        Expect.True(result.Errors.Count == 0, $"REQ-15: no errors expected. Errors: <{Describe(result.Errors)}>.");
        var kept = FragmentKeys(live).Except(FragmentKeys(result.MergedDiff)).ToList();
        Expect.True(kept.Count == 0, $"REQ-15: every live fragment should survive the merge. Missing from the merged diff: <{string.Join(", ", kept)}>.");
        Expect.True(Equivalent(CustomAction(result.MergedDiff, "Mscrm.Form.tn_example.Assign.Override.CustomAction"), CustomAction(live, "Mscrm.Form.tn_example.Assign.Override.CustomAction")), "REQ-15: a kept live fragment should be unchanged.");
        Expect.True(HasAction(result.MergedDiff, Extend + ".CustomAction"), "REQ-15: the YAML's own button should be added alongside.");
    }

    // The plan the import prints: what is new, and what is kept without being in the YAML ("~ would remove").
    [Fact]
    [Trait("Requirement", "REQ-15")]
    public void Merge_APlan_ListsTheNewButtonAsAnAddAndTheUnclaimedLiveButtonsAsKept()
    {
        var result = Merge(ExtendOnly(), LiveDiffBasic(), liveDiffApplied: true);

        Expect.True(result.Plan.Any(item => item.Action == RibbonPlanAction.Add && item.FragmentKey.Contains(Extend, StringComparison.Ordinal)), $"REQ-15: the new button should be planned as an Add. Plan: <{DescribePlan(result)}>.");
        Expect.True(result.Plan.Any(item => item.Action == RibbonPlanAction.KeptNotInYaml && item.FragmentKey.Contains("tn.tn_example.Form.Sample", StringComparison.Ordinal)), $"REQ-14: the live Sample button, which no YAML entry claims, should be planned as KeptNotInYaml. Plan: <{DescribePlan(result)}>.");
        Expect.True(result.Plan.All(item => item.Action != RibbonPlanAction.Remove), $"REQ-14: nothing is removed without --allow-removals. Plan: <{DescribePlan(result)}>.");
        Expect.True(result.HasChanges, "REQ-15: adding a button is a change.");
    }

    // A YAML entry that matches a live fragment by key replaces only that fragment (the relabelled Assign override), the rest is kept.
    [Fact]
    [Trait("Requirement", "REQ-15")]
    public void Merge_AYamlEntryForALiveButton_ReplacesOnlyThatButtonsFragments()
    {
        var yaml = Definition(Form(modify: [new RibbonElementChange { Id = Assign, Label = Label("Reassign") }]));

        var result = Merge(yaml, LiveDiffBasic(), liveDiffApplied: true);

        Expect.True(result.Errors.Count == 0, $"REQ-15: modifying a control the live diff already overrides is allowed. Errors: <{Describe(result.Errors)}>.");
        var copy = Payload(CustomAction(result.MergedDiff, "Mscrm.Form.tn_example.Assign.Override.CustomAction"));
        Expect.Equal("Reassign", AttributeOf(copy, "LabelText") ?? "<null>", "REQ-15: the override should now carry the new literal label.");
        Expect.Equal("33", AttributeOf(copy, "Sequence") ?? "<null>", "REQ-15: the live copy was the base, so the position it already had is kept.");
        Expect.True(HasAction(result.MergedDiff, "tn.tn_example.Form.Sample.CustomAction"), "REQ-15: the Sample button the YAML doesn't mention is kept.");
    }

    // ---- REQ-14: removals ----

    // REQ-14: "`--allow-removals` removes live fragments no YAML entry claims": with it, the Sample button, its command and its LocLabel are gone.
    [Fact]
    [Trait("Requirement", "REQ-14")]
    public void Merge_WithAllowRemovals_DropsEveryLiveFragmentNoYamlEntryClaims()
    {
        var result = Merge(ExtendOnly(), LiveDiffBasic(), allowRemovals: true, liveDiffApplied: true);

        Expect.True(result.Errors.Count == 0, $"REQ-14: no errors expected. Errors: <{Describe(result.Errors)}>.");
        Expect.True(!HasAction(result.MergedDiff, "tn.tn_example.Form.Sample.CustomAction"), "REQ-14: the unclaimed Sample button should be removed.");
        Expect.True(result.MergedDiff.Element("CommandDefinitions")!.Elements().All(command => AttributeOf(command, "Id") != "tn.tn_example.Form.Sample.Command"), "REQ-14: its command should be removed with it.");
        Expect.True(result.MergedDiff.Element("LocLabels")!.Elements().All(label => AttributeOf(label, "Id") != "tn.tn_example.Form.Sample.LabelText"), "REQ-14: and its LocLabel.");
        Expect.True(HideOf(result.MergedDiff, Deactivate) is null, "REQ-14: an unclaimed live hide is removed too.");
        Expect.True(result.Plan.Any(item => item.Action == RibbonPlanAction.Remove && item.FragmentKey.Contains("tn.tn_example.Form.Sample", StringComparison.Ordinal)), $"REQ-14: the plan should list the Sample button as a Remove. Plan: <{DescribePlan(result)}>.");
        Expect.True(HasAction(result.MergedDiff, Extend + ".CustomAction"), "REQ-14: the YAML's own button is still added.");
    }

    // REQ-14: the removal of a fragment that a kept entry still references is refused (validation error 22). Here the YAML's button points at the live Sample command, which
    // --allow-removals would otherwise drop.
    [Fact]
    [Trait("Requirement", "REQ-14")]
    public void Merge_RemovingACommandThatAYamlButtonStillUses_IsAnErrorNamingIt()
    {
        var button = new RibbonButton { Id = Extend, Label = Label("Extend"), After = SaveAndClose, Command = Reference("tn.tn_example.Form.Sample.Command") };

        var result = Merge(Definition(Form(buttons: [button])), LiveDiffBasic(), allowRemovals: true, liveDiffApplied: true);

        Expect.True(result.Errors.Any(error => error.Message.Contains("tn.tn_example.Form.Sample.Command", StringComparison.Ordinal)), $"REQ-14/REQ-17: the error should name the command that is still referenced. Errors: <{Describe(result.Errors)}>.");
    }

    // The same reference without --allow-removals resolves against the kept live command.
    [Fact]
    [Trait("Requirement", "REQ-15")]
    public void Merge_AButtonThatUsesALiveCommand_ResolvesItAgainstTheLiveDiff()
    {
        var button = new RibbonButton { Id = Extend, Label = Label("Extend"), After = SaveAndClose, Command = Reference("tn.tn_example.Form.Sample.Command") };

        var result = Merge(Definition(Form(buttons: [button])), LiveDiffBasic(), liveDiffApplied: true);

        Expect.True(result.Errors.Count == 0, $"REQ-15: a command that exists in the live diff is a valid reference. Errors: <{Describe(result.Errors)}>.");
    }

    // ---- REQ-14: two live fragments with one key ----

    private const string AssignOverrideId = "Mscrm.Form.tn_example.Assign.Override.CustomAction";
    private const string AssignMoveId = "Mscrm.Form.tn_example.Assign.Move.CustomAction";

    /// <summary>
    /// The basic live diff plus a moved copy of Assign (in the Save group). The in-place override (Location = Assign) and the copy (payload Id = Assign)
    /// both key to <c>CustomAction:Mscrm.Form.tn_example.Assign</c>.
    /// </summary>
    private static XElement LiveDiffWithAssignOverriddenAndMoved()
    {
        var live = LiveDiffBasic();
        live.Element("CustomActions")!.Add(XElement.Parse($"""<CustomAction Id="{AssignMoveId}" Location="Mscrm.Form.tn_example.MainTab.Save.Controls._children" Sequence="45"><CommandUIDefinition><Button Id="{Assign}" Command="Mscrm.AssignPrimaryRecord" Sequence="45" LabelText="Moved Assign" TemplateAlias="o1" /></CommandUIDefinition></CustomAction>"""));
        return live;
    }

    /// <summary>The YAML claims the shared key through a raw copy of the live in-place override (and the LocLabel it uses).</summary>
    private static RibbonDefinition ClaimingTheAssignOverride(XElement live) => new()
    {
        Table = Table,
        Raw = new RibbonRawCustomizations
        {
            CustomActions = [CustomAction(live, AssignOverrideId).ToString(SaveOptions.DisableFormatting)],
            LocLabels = [LocLabel(live, "Mscrm.Form.tn_example.Assign.LabelText").ToString(SaveOptions.DisableFormatting)],
        },
    };

    // REQ-14: a live fragment is never dropped without --allow-removals. When the YAML claims a key two live fragments share, the one it doesn't replace is unclaimed,
    // so it is kept and planned as KeptNotInYaml like any other unclaimed fragment.
    [Fact]
    [Trait("Requirement", "REQ-14")]
    public void Merge_AKeyTwoLiveFragmentsShare_KeepsTheOneTheYamlDoesNotReplaceWithoutAllowRemovals()
    {
        var live = LiveDiffWithAssignOverriddenAndMoved();

        var result = Merge(ClaimingTheAssignOverride(live), live, liveDiffApplied: true);

        Expect.True(result.Errors.Count == 0, $"REQ-14: no errors expected. Errors: <{Describe(result.Errors)}>.");
        Expect.True(HasAction(result.MergedDiff, AssignMoveId), $"REQ-14: the moved copy, which no YAML entry replaces, must not disappear without --allow-removals. Merged: <{DescribeCustomActions(result.MergedDiff)}>.");
        Expect.True(Equivalent(CustomAction(result.MergedDiff, AssignMoveId), CustomAction(live, AssignMoveId)), "REQ-14: the kept copy is unchanged.");
        Expect.True(HasAction(result.MergedDiff, AssignOverrideId), "REQ-15: the override the YAML claims is still there.");
        Expect.True(result.Plan.Any(item => item.Action == RibbonPlanAction.KeptNotInYaml && item.FragmentKey == $"CustomAction:{Assign}"), $"REQ-14: the moved copy should be planned as KeptNotInYaml. Plan: <{DescribePlan(result)}>.");
    }

    // REQ-14: with --allow-removals the fragment the YAML doesn't replace is removed, and the plan says so.
    [Fact]
    [Trait("Requirement", "REQ-14")]
    public void Merge_AKeyTwoLiveFragmentsShare_RemovesTheOneTheYamlDoesNotReplaceOnlyWithAllowRemovalsAndPlansIt()
    {
        var live = LiveDiffWithAssignOverriddenAndMoved();

        var result = Merge(ClaimingTheAssignOverride(live), live, allowRemovals: true, liveDiffApplied: true);

        Expect.True(result.Errors.Count == 0, $"REQ-14: no errors expected. Errors: <{Describe(result.Errors)}>.");
        Expect.True(!HasAction(result.MergedDiff, AssignMoveId), $"REQ-14: with --allow-removals the unclaimed copy is removed. Merged: <{DescribeCustomActions(result.MergedDiff)}>.");
        Expect.True(HasAction(result.MergedDiff, AssignOverrideId), "REQ-15: the override the YAML claims is kept.");
        Expect.True(result.Plan.Any(item => item.Action == RibbonPlanAction.Remove && item.FragmentKey == $"CustomAction:{Assign}"), $"REQ-14: the removal must be in the plan. Plan: <{DescribePlan(result)}>.");
    }

    // ---- REQ-16: idempotence ----

    private static RibbonDefinition DefinitionFor(string kind) => kind switch
    {
        "button" => ExtendOnly(),
        "perLanguageLabel" => Definition(Form(buttons: [new RibbonButton { Id = Extend, Label = Labels((1033, "Extend"), (1036, "Prolonger")), After = SaveAndClose, Command = JavaScriptCommand("TnExample.extend", Library, Crm("PrimaryControl")) }])),
        "hide" => Definition(Form(hide: [Deactivate])),
        "relabel" => Definition(Form(modify: [new RibbonElementChange { Id = Assign, Label = Label("Allocate") }])),
        "move" => Definition(Form(modify: [new RibbonElementChange { Id = Assign, After = Save }])),
        "group" => Definition(Form(groups: [new RibbonGroup { Id = "tn.tn_example.Form.Extensions", Tab = MainTab, Title = Label("Extensions"), After = "Mscrm.Form.tn_example.MainTab.Management" }])),
        "flyout" => Definition(Form(buttons: [new RibbonButton { Id = "tn.tn_example.Form.Actions", Type = "flyout", Label = Label("Actions"), Group = SaveGroup, Sequence = 55, Items = [new RibbonMenuItem { Id = "tn.tn_example.Form.Actions.One", Label = Label("One"), Command = Reference("Mscrm.SavePrimary") }] }])),
        "commandOverride" => new RibbonDefinition { Table = Table, Commands = [new RibbonCommand { Id = "Mscrm.SaveAndClosePrimary", Function = "XrmCore.Commands.Save.saveAndCloseForm", Library = "/_static/_common/scripts/CommandBarActions.js", Parameters = [Crm("PrimaryControl")], EnableRules = [new RibbonRule { Ref = "Mscrm.CanSavePrimary" }], DisplayRules = [new RibbonRule { FormState = "Existing" }] }] },
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    // REQ-16: "importing the same file twice makes no changes the second time." The second merge sees the first merge's diff as the live diff and the effective ribbon
    // as the platform would then render it (RibbonFixtures.EffectivesAfter).
    // Code path: RibbonDiffMerger.Merge, a matched fragment is replaced only when the rebuilt one is not XML-equivalent; every id is derived from YAML ids.
    [Theory]
    [Trait("Requirement", "REQ-16")]
    [InlineData("button")]
    [InlineData("perLanguageLabel")]
    [InlineData("hide")]
    [InlineData("relabel")]
    [InlineData("move")]
    [InlineData("group")]
    [InlineData("flyout")]
    [InlineData("commandOverride")]
    public void Merge_TheSameFileASecondTime_ReportsNoChanges(string kind)
    {
        var yaml = DefinitionFor(kind);
        var first = Merge(yaml);
        Expect.True(first.Errors.Count == 0, $"REQ-16 ({kind}): the first import should merge. Errors: <{Describe(first.Errors)}>.");
        Expect.True(first.HasChanges, $"REQ-16 ({kind}): the first import into an empty diff should have changes.");

        var second = Merge(yaml, first.MergedDiff, effectives: EffectivesAfter(yaml, first.MergedDiff));

        Expect.True(second.Errors.Count == 0, $"REQ-16 ({kind}): the second import should merge too. Errors: <{Describe(second.Errors)}>.");
        Expect.True(!second.HasChanges, $"REQ-16 ({kind}): importing the same file again should report no changes. Plan: <{DescribePlan(second)}>.");
        Expect.True(second.Plan.All(item => item.Action is RibbonPlanAction.KeptNotInYaml), $"REQ-16 ({kind}): the plan should have no Add, Change or Remove line. Plan: <{DescribePlan(second)}>.");
    }

    // REQ-16 and "merge is order-insensitive": Dataverse hands the diff back sorted by id with its own whitespace, and that is not a change.
    [Fact]
    [Trait("Requirement", "REQ-16")]
    public void Merge_ALiveDiffThatDiffersOnlyInOrderAndWhitespace_ReportsNoChanges()
    {
        var yaml = Definition(Form(buttons: [ExtendButton()], hide: [Deactivate]));
        var first = Merge(yaml);
        var shuffled = XElement.Parse(first.MergedDiff.ToString(SaveOptions.None));
        shuffled.Element("CustomActions")!.ReplaceNodes(shuffled.Element("CustomActions")!.Elements().Reverse());
        shuffled.Element("CommandDefinitions")!.ReplaceNodes(shuffled.Element("CommandDefinitions")!.Elements().Reverse());

        var second = Merge(yaml, XElement.Parse(shuffled.ToString(SaveOptions.None)), effectives: EffectivesAfter(yaml, first.MergedDiff));

        Expect.True(!second.HasChanges, $"REQ-16: a live diff with the same fragments in another order should be no change. Plan: <{DescribePlan(second)}>.");
    }

    // REQ-16: a real edit is still a change, and only for the fragment it touches.
    [Fact]
    [Trait("Requirement", "REQ-16")]
    public void Merge_AnEditedLabel_IsOneChangeToTheButtonsFragment()
    {
        var first = Merge(ExtendOnly("Extend"));

        var second = Merge(ExtendOnly("Extend now"), first.MergedDiff, effectives: EffectivesAfter(ExtendOnly("Extend now"), first.MergedDiff));

        Expect.True(second.HasChanges, "REQ-16: a different label is a change.");
        var changes = second.Plan.Where(item => item.Action is not RibbonPlanAction.KeptNotInYaml).ToList();
        Expect.True(changes.Count == 1 && changes[0].Action == RibbonPlanAction.Change && changes[0].FragmentKey.Contains(Extend, StringComparison.Ordinal), $"REQ-16: exactly the button's fragment should be planned as a Change. Plan: <{DescribePlan(second)}>.");
    }

    // ---- Shape of the merged diff (live findings) ----

    // docs/ribbon-design.md, "Merge algorithm": section order follows the XSD, and Dataverse stores the empty template as <RibbonTemplates Id="Mscrm.Templates"></RibbonTemplates>.
    [Fact]
    [Trait("Requirement", "REQ-15")]
    public void Merge_TheMergedDiff_HasEverySectionInSchemaOrder()
    {
        var diff = MergeOk(ExtendOnly());

        Expect.Sequence(["CustomActions", "Templates", "CommandDefinitions", "RuleDefinitions", "LocLabels"], diff.Elements().Select(element => element.Name.LocalName).ToList(), "the root's sections follow the XSD order, all present even when empty.");
        Expect.Sequence(["TabDisplayRules", "DisplayRules", "EnableRules"], diff.Element("RuleDefinitions")!.Elements().Select(element => element.Name.LocalName).ToList(), "RuleDefinitions holds TabDisplayRules, DisplayRules and EnableRules, always all three.");
        Expect.Equal("Mscrm.Templates", AttributeOf(diff.Element("Templates")!.Element("RibbonTemplates")!, "Id") ?? "<null>", "the empty template group is the default RibbonTemplates Id=\"Mscrm.Templates\".");
    }

    // Live: each section is stored sorted by id, CustomActions by Id and HideActionId interleaved, so the merged diff is written in that order (ordinal).
    [Fact]
    [Trait("Requirement", "REQ-16")]
    public void Merge_EachSectionOfTheMergedDiff_IsSortedByIdOrdinally()
    {
        var yaml = Definition(Form(buttons: [ExtendButton()], hide: [Deactivate], modify: [new RibbonElementChange { Id = Assign, Label = Labels((1033, "Allocate"), (1036, "Allouer")) }]));

        var diff = MergeOk(yaml, LiveDiffBasic(), liveDiffApplied: true);

        var actionIds = diff.Element("CustomActions")!.Elements().Select(element => AttributeOf(element, "Id") ?? AttributeOf(element, "HideActionId")!).ToList();
        Expect.Sequence(actionIds.OrderBy(id => id, StringComparer.Ordinal).ToList(), actionIds, "CustomActions should be sorted by Id (HideActionId for a hide), ordinal.");
        var commandIds = diff.Element("CommandDefinitions")!.Elements().Select(element => AttributeOf(element, "Id")!).ToList();
        Expect.Sequence(commandIds.OrderBy(id => id, StringComparer.Ordinal).ToList(), commandIds, "CommandDefinitions should be sorted by Id, ordinal.");
        var labelIds = diff.Element("LocLabels")!.Elements().Select(element => AttributeOf(element, "Id")!).ToList();
        Expect.Sequence(labelIds.OrderBy(id => id, StringComparer.Ordinal).ToList(), labelIds, "LocLabels should be sorted by Id, ordinal.");
    }

    // Determinism: "the same input always gives byte-identical output".
    [Fact]
    [Trait("Requirement", "REQ-16")]
    public void Merge_TheSameInputTwice_GivesByteIdenticalOutput()
    {
        var yaml = Definition(Form(buttons: [ExtendButton()], hide: [Deactivate]));

        var first = Merge(yaml, LiveDiffBasic(), liveDiffApplied: true);
        var second = Merge(yaml, LiveDiffBasic(), liveDiffApplied: true);

        Expect.Equal(first.MergedDiff.ToString(SaveOptions.DisableFormatting), second.MergedDiff.ToString(SaveOptions.DisableFormatting), "REQ-16: the merge is deterministic.");
    }

    // A live fragment the YAML claims through `raw:` is kept as the raw XML says, and not reported as unclaimed.
    [Fact]
    [Trait("Requirement", "REQ-15")]
    public void Merge_ARawCustomAction_IsWrittenAsGivenAndNotReportedAsUnclaimed()
    {
        const string raw = """<CustomAction Id="tn.tn_example.Form.Legacy.CustomAction" Location="Mscrm.Form.tn_example.MainTab.Save.Controls._children" Sequence="85"><CommandUIDefinition><Button Id="tn.tn_example.Form.Legacy" Command="Mscrm.SavePrimary" Sequence="85" LabelText="Legacy" TemplateAlias="o2" /></CommandUIDefinition></CustomAction>""";
        var yaml = new RibbonDefinition { Table = Table, Raw = new RibbonRawCustomizations { CustomActions = [raw] } };

        var result = Merge(yaml);

        Expect.True(result.Errors.Count == 0, $"REQ-15: a valid raw CustomAction should merge. Errors: <{Describe(result.Errors)}>.");
        Expect.True(Equivalent(CustomAction(result.MergedDiff, "tn.tn_example.Form.Legacy.CustomAction"), XElement.Parse(raw)), "REQ-15: the raw fragment should be written as given.");
    }

    private static string DescribePlan(RibbonMergeResult result) => string.Join(" | ", result.Plan.Select(item => $"{item.Action} {item.FragmentKey}"));

    // ---- The committed example (docs/examples/tn_example.ribbon.yml) ----

    private static RibbonDefinition CommittedExample() =>
        RibbonYamlDeserializer.FromYaml(File.ReadAllText(Path.Combine(RepositoryRoot.Path, "docs", "examples", "tn_example.ribbon.yml")));

    // The example file is the user's starting point, so it has to import: against the fixture table it merges with no errors. The example has top-level `commands:` and `rules:`,
    // so the real import reads the effective ribbon of all three locations for it (RibbonImportService.EffectiveRibbonsNeeded): form, homeGrid and subGrid, though it names only
    // the first two. The merge is given the same three, so that its reference checks and shared command warnings see what they see in a real import.
    // Code path: RibbonDiffMerger.Merge over docs/examples/tn_example.ribbon.yml; either the file or the sequence rules (RibbonSequenceCalculator) must change.
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Merge_TheCommittedExample_MergesAgainstTheFixtureTableWithoutErrors()
    {
        var result = Merge(CommittedExample(), effectives: AllEffectives());

        Expect.True(result.Errors.Count == 0, $"REQ-17: docs/examples/tn_example.ribbon.yml should merge into an empty live diff against the fixtures without errors. Errors: <{Describe(result.Errors)}>.");
    }

    // REQ-16: importing the example, then importing it again once published, reports no changes. The second merge sees the first one's result as the live diff, and the
    // effective ribbons (all three, as above) with that diff applied (what the platform returns after the publish).
    [Fact]
    [Trait("Requirement", "REQ-16")]
    public void Merge_TheCommittedExampleTwice_TheSecondMergeReportsNoChanges()
    {
        var example = CommittedExample();
        var firstResult = Merge(example, effectives: AllEffectives());
        Expect.True(firstResult.Errors.Count == 0, $"REQ-16: the example should merge the first time. Errors: <{Describe(firstResult.Errors)}>.");

        var second = Merge(example, firstResult.MergedDiff, effectives: AllEffectivesAfter(firstResult.MergedDiff));

        Expect.True(second.Errors.Count == 0, $"REQ-16: the example should merge a second time. Errors: <{Describe(second.Errors)}>.");
        Expect.True(!second.HasChanges, $"REQ-16: importing the example again should report no changes. Plan: <{DescribePlan(second)}>.");
    }
}
