using System.Xml.Linq;
using D365Architect.Services.Conversion;
using D365Architect.Services.Conversion.Models;
using D365Architect.Tests.TestSupport;
using Xunit;
using static D365Architect.Tests.TestSupport.RibbonFixtures;

namespace D365Architect.Tests.Services.Conversion;

/// <summary>
/// REQ-2 "<c>ribbon export</c> writes only what the table's own unmanaged diff contains" (<c>docs/ribbon-design.md</c>, "Export and round-trip"): the
/// live diff -> YAML direction, <see cref="RibbonDiffReader.Read"/>, given the effective ribbons as published with the diff applied (which say which containers are groups). It exports placement as <c>group</c> + <c>sequence</c>, keeps a
/// label in the form the diff has, and sends any fragment it can't model faithfully to <c>raw</c>. The property that matters is the round trip: for any live
/// diff D, merging Read(D) back into D reports no changes (REQ-16), so export then import never alters a table. Diffs are the real ones from the
/// 2026-12-07 spike (<c>Fixtures/Ribbon</c>).
/// </summary>
[Trait("Feature", "ribbons")]
public sealed class RibbonDiffReaderTests
{
    private static RibbonDefinition Read(XElement diff) => new RibbonDiffReader().Read(Table, diff, AllEffectivesAfter(diff));

    private static RibbonLocationDefinition RibbonOf(RibbonDefinition definition, string location) =>
        definition.Ribbons?.SingleOrDefault(ribbon => ribbon.Ribbon == location) ?? throw Failure($"REQ-2: expected a '{location}' ribbon entry. Ribbons: <{string.Join(", ", definition.Ribbons?.Select(ribbon => ribbon.Ribbon) ?? [])}>.");

    private static RibbonButton ButtonOf(RibbonLocationDefinition ribbon, string id) =>
        ribbon.Buttons?.SingleOrDefault(button => button.Id == id) ?? throw Failure($"REQ-2: expected a button '{id}' on the {ribbon.Ribbon} ribbon. Buttons: <{string.Join(", ", ribbon.Buttons?.Select(button => button.Id) ?? [])}>.");

    // REQ-2: "A table with one custom button exports one `buttons:` entry and nothing out-of-the-box."
    [Fact]
    [Trait("Requirement", "REQ-2")]
    public void Read_ADiffWithOneCustomButton_GivesOneButtonsEntryAndNothingElse()
    {
        const string diff = """<RibbonDiffXml><CustomActions><CustomAction Id="tn.tn_example.Form.Extend.CustomAction" Location="Mscrm.Form.tn_example.MainTab.Save.Controls._children" Sequence="35"><CommandUIDefinition><Button Id="tn.tn_example.Form.Extend" Command="tn.tn_example.Form.Extend.Command" Sequence="35" LabelText="Extend" TemplateAlias="o2" /></CommandUIDefinition></CustomAction></CustomActions><Templates><RibbonTemplates Id="Mscrm.Templates"></RibbonTemplates></Templates><CommandDefinitions><CommandDefinition Id="tn.tn_example.Form.Extend.Command"><EnableRules /><DisplayRules /><Actions><JavaScriptFunction FunctionName="TnExample.extend" Library="$webresource:tn_/scripts/tn_example.js"><CrmParameter Value="PrimaryControl" /></JavaScriptFunction></Actions></CommandDefinition></CommandDefinitions><RuleDefinitions><TabDisplayRules /><DisplayRules /><EnableRules /></RuleDefinitions><LocLabels /></RibbonDiffXml>""";

        var definition = Read(XElement.Parse(diff));

        Expect.Equal(Table, definition.Table, "REQ-2: the file names the table.");
        var ribbon = RibbonOf(definition, RibbonLocations.Form);
        Expect.Sequence([Extend], ribbon.Buttons!.Select(button => button.Id).ToList(), "REQ-2: exactly the one custom button.");
        Expect.True(ribbon.Hide is null or { Count: 0 } && ribbon.Modify is null or { Count: 0 } && ribbon.Groups is null or { Count: 0 }, "REQ-2: nothing but the button belongs to the ribbon entry.");
        Expect.Equal(1, definition.Ribbons!.Count, "REQ-2: only the ribbon the diff touches is listed.");
        Expect.True(definition.Commands is null or { Count: 0 }, "REQ-2: the button's own command is written inline on the button, not as a top-level command.");
        Expect.True(definition.Raw is null, "REQ-2: a fragment that maps to YAML is not duplicated in raw.");
    }

    private const string Extend = "tn.tn_example.Form.Extend";

    // REQ-2: placement is exported as group + sequence, never before/after (the diff stores only sequences).
    [Fact]
    [Trait("Requirement", "REQ-2")]
    public void Read_AButtonsPlacement_IsGroupAndSequenceNeverBeforeOrAfter()
    {
        var button = ButtonOf(RibbonOf(Read(LiveDiffBasic()), RibbonLocations.Form), "tn.tn_example.Form.Sample");

        Expect.Equal(SaveGroup, button.Group ?? "<null>", "REQ-2: the group is the Location without \".Controls._children\".");
        Expect.Equal(15, button.Sequence ?? -1, "REQ-2: the sequence the diff stores.");
        Expect.True(button.After is null && button.Before is null, "REQ-2: before/after are never exported.");
    }

    // REQ-2 with REQ-7: "A label exports in the form the diff has": a LocLabel reference is a language map, a literal is a plain string.
    [Fact]
    [Trait("Requirement", "REQ-7")]
    public void Read_ALabelReferencingALocLabel_IsALanguageMap()
    {
        var button = ButtonOf(RibbonOf(Read(LiveDiffBasic()), RibbonLocations.Form), "tn.tn_example.Form.Sample");

        Expect.True(button.Label?.Translations is not null, "REQ-7: a $LocLabels: label exports as per-language values.");
        Expect.Equal("Sample Button", button.Label!.Translations![1033], "REQ-7: the 1033 title.");
        Expect.Equal("Bouton Sample", button.Label.Translations[1036], "REQ-7: the 1036 title.");
    }

    [Fact]
    [Trait("Requirement", "REQ-7")]
    public void Read_ALiteralLabel_IsAPlainString()
    {
        var button = ButtonOf(RibbonOf(Read(LiveDiffBasic()), RibbonLocations.HomeGrid), "tn.tn_example.HomeGrid.Sample");

        Expect.Equal("Grid Sample", button.Label?.Text ?? "<null>", "REQ-7: a literal LabelText exports as a plain string.");
        Expect.True(button.Label?.Translations is null, "REQ-7: and not as a map.");
    }

    // REQ-7: "a one-language map stays a map", so the choice round-trips.
    [Fact]
    [Trait("Requirement", "REQ-7")]
    public void Read_ALocLabelWithOneLanguage_StaysALanguageMap()
    {
        var diff = XElement.Parse(LiveDiffBasic().ToString().Replace("""<Title description="Bouton Sample" languagecode="1036" />""", "", StringComparison.Ordinal));

        var button = ButtonOf(RibbonOf(Read(diff), RibbonLocations.Form), "tn.tn_example.Form.Sample");

        Expect.True(button.Label?.Translations is { Count: 1 }, "REQ-7: a LocLabel with one title exports as a one-entry map, not as a plain string.");
    }

    // REQ-5: the command is written inline on the button with its parameters in the order the diff has (live finding: Crm, String, Crm).
    [Fact]
    [Trait("Requirement", "REQ-5")]
    public void Read_AButtonsJavaScriptCommand_KeepsItsParametersInOrder()
    {
        var button = ButtonOf(RibbonOf(Read(LiveDiffBasic()), RibbonLocations.Form), "tn.tn_example.Form.Sample");

        Expect.Equal("TnExample.log", button.Command?.Function ?? "<null>", "REQ-5: the function name.");
        Expect.Equal("tn_/example.js", button.Command?.Library ?? "<null>", "REQ-5: the library is exported without the $webresource: prefix, which import adds back.");
        Expect.Sequence(
            ["crm:PrimaryControl", "string:second-string", "crm:PrimaryEntityTypeName"],
            button.Command!.Parameters!.Select(parameter => parameter.Crm is not null ? $"crm:{parameter.Crm}" : $"string:{parameter.String}").ToList(),
            "REQ-5: parameters are exported in the order they are written.");
    }

    // REQ-8: a HideCustomAction is a `hide:` entry.
    [Fact]
    [Trait("Requirement", "REQ-8")]
    public void Read_AHideCustomAction_IsAHideEntry()
    {
        var ribbon = RibbonOf(Read(LiveDiffBasic()), RibbonLocations.Form);

        Expect.True(ribbon.Hide?.Contains(Deactivate) == true, $"REQ-8: the hidden control's id should be in hide. Hide: <{string.Join(", ", ribbon.Hide ?? [])}>.");
    }

    // REQ-10: an in-place override of an existing control is a `modify` entry with what it changed.
    [Fact]
    [Trait("Requirement", "REQ-10")]
    public void Read_AnInPlaceOverride_IsAModifyEntryWithItsLabel()
    {
        var change = RibbonOf(Read(LiveDiffBasic()), RibbonLocations.Form).Modify?.SingleOrDefault(change => change.Id == Assign);

        Expect.True(change is not null, "REQ-10: the Assign override should export as a modify entry.");
        Expect.Equal("Allocate", change!.Label?.Translations?[1033] ?? "<null>", "REQ-10: the new 1033 label.");
        Expect.Equal("Allouer", change.Label?.Translations?[1036] ?? "<null>", "REQ-10: the new 1036 label.");
    }

    // REQ-11: a moved control (hide + same-id copy) is one modify entry with group and sequence, and not also a hide.
    [Fact]
    [Trait("Requirement", "REQ-11")]
    public void Read_AHideAndSameIdCopy_IsOneModifyEntryWithGroupAndSequence()
    {
        var ribbon = RibbonOf(Read(LiveDiffFull()), RibbonLocations.Form);

        var change = ribbon.Modify?.SingleOrDefault(change => change.Id == Delete);
        Expect.True(change is not null, $"REQ-11: the moved Delete should export as a modify entry. Modify: <{string.Join(", ", ribbon.Modify?.Select(change => change.Id) ?? [])}>.");
        Expect.Equal(SaveGroup, change!.Group ?? "<null>", "REQ-11: the group it was moved to.");
        Expect.Equal(25, change.Sequence ?? -1, "REQ-11: the sequence it was moved to.");
        Expect.True(ribbon.Hide?.Contains(Delete) != true, "REQ-11: the hide that belongs to a move must not also be listed under hide.");
    }

    // REQ-12: a group, a flyout and a split button in the shape this tool writes (each control its own CustomAction in the group's Controls, the flyout with its
    // generated no-op command) come back as a groups entry and buttons with items. The diff is built by the merge from YAML, so it is exactly what import writes.
    [Fact]
    [Trait("Requirement", "REQ-12")]
    public void Read_AGroupAFlyoutAndASplitButton_AreStructuredEntries()
    {
        const string sampleGroup = "tn.tn_example.Form.SampleGroup";
        const string sampleFlyout = "tn.tn_example.Form.SampleFlyout";
        const string sampleSplit = "tn.tn_example.Form.SampleSplit";
        var group = new RibbonGroup { Id = sampleGroup, Tab = MainTab, After = "Mscrm.Form.tn_example.MainTab.Management", Title = Label("Sample Group") };
        var flyout = new RibbonButton
        {
            Id = sampleFlyout,
            Type = "flyout",
            Label = Label("Sample Flyout"),
            Group = sampleGroup,
            Items =
            [
                new RibbonMenuItem { Id = sampleFlyout + ".One", Label = Label("Flyout One"), Command = Reference("Mscrm.SavePrimary") },
                new RibbonMenuItem { Id = sampleFlyout + ".Two", Label = Label("Flyout Two"), Command = Reference("Mscrm.SavePrimary") },
            ],
        };
        var split = new RibbonButton
        {
            Id = sampleSplit,
            Type = "split",
            Label = Label("Sample Split"),
            After = sampleFlyout,
            Command = Reference("Mscrm.SavePrimary"),
            Items = [new RibbonMenuItem { Id = sampleSplit + ".Alpha", Label = Label("Split Alpha"), Command = Reference("Mscrm.SavePrimary") }],
        };
        var built = MergeOk(Definition(Form(buttons: [flyout, split], groups: [group])));

        var definition = Read(built);

        var ribbon = RibbonOf(definition, RibbonLocations.Form);
        Expect.True(ribbon.Groups?.Any(readGroup => readGroup.Id == sampleGroup) == true, $"REQ-12: the group should be a groups entry. Groups: <{string.Join(", ", ribbon.Groups?.Select(readGroup => readGroup.Id) ?? [])}>.");
        var readFlyout = ButtonOf(ribbon, sampleFlyout);
        Expect.Equal("flyout", readFlyout.Type ?? "<null>", "REQ-12: a FlyoutAnchor exports as type flyout.");
        Expect.Sequence([sampleFlyout + ".One", sampleFlyout + ".Two"], readFlyout.Items!.Select(item => item.Id).ToList(), "REQ-12: the menu items, in order.");
        Expect.Equal("split", ButtonOf(ribbon, sampleSplit).Type ?? "<null>", "REQ-12: a SplitButton exports as type split.");
        Expect.True(definition.Raw?.CustomActions is null or { Count: 0 }, $"REQ-2: what the tool itself writes should all map to YAML, nothing to raw. Raw: <{string.Join(" | ", definition.Raw?.CustomActions ?? [])}>.");
    }

    // REQ-2: a group written by another tool, with its controls nested inside the group's own CustomAction and a flyout that has no Command (the SampleGroup of
    // live_diff_full.xml), is kept verbatim in raw.customActions and is not a groups entry. This tool writes each control as its own CustomAction and always gives a
    // flyout a command, so a nested group or a commandless flyout can't be rebuilt to the same XML; under "structured only if Build(Read(fragment)) is
    // XML-equivalent" it has to stay raw.
    [Fact]
    [Trait("Requirement", "REQ-2")]
    public void Read_AGroupBuiltByAnotherTool_IsKeptInRaw()
    {
        const string sampleGroupAction = "tn.tn_example.Form.SampleGroup.CustomAction";
        var live = LiveDiffFull();
        var original = CustomAction(live, sampleGroupAction);

        var definition = Read(live);

        var kept = definition.Raw?.CustomActions?.Select(XElement.Parse).Where(action => AttributeOf(action, "Id") == sampleGroupAction).ToList() ?? [];
        Expect.True(kept.Count == 1 && Equivalent(kept[0], original), $"REQ-2: the nested group's CustomAction should be in raw.customActions exactly as it is. Raw: <{string.Join(" | ", definition.Raw?.CustomActions ?? [])}>.");
        var ribbon = RibbonOf(definition, RibbonLocations.Form);
        Expect.True(ribbon.Groups?.Any(group => group.Id == "tn.tn_example.Form.SampleGroup") != true, "REQ-2: and not also as a groups entry.");
        Expect.True(ribbon.Buttons?.Any(button => button.Id.StartsWith("tn.tn_example.Form.SampleFlyout", StringComparison.Ordinal) || button.Id == "tn.tn_example.Form.SampleSplit") != true, "REQ-2: nor its nested controls as buttons entries.");
    }

    // REQ-12 (amended): a new tab never renders, so a live diff's tab (stored by an earlier attempt) can't be a `tabs:` entry that import would then refuse. It is kept verbatim.
    [Fact]
    [Trait("Requirement", "REQ-12")]
    public void Read_ATabInTheLiveDiff_IsKeptInRawAndNotAsATabsEntry()
    {
        var definition = Read(LiveDiffFull());

        Expect.True(definition.Ribbons!.All(ribbon => ribbon.Tabs is null or { Count: 0 }), "REQ-12: tabs: is refused on import, so export must not write it.");
        Expect.True(definition.Raw?.CustomActions?.Any(xml => xml.Contains("tn.tn_example.Form.SampleTab.CustomAction", StringComparison.Ordinal)) == true, "REQ-2: the tab's CustomAction should be kept verbatim in raw.customActions.");
    }

    // REQ-2: "A fragment becomes structured YAML only if Build(Read(fragment)) is XML-equivalent; otherwise it goes verbatim to raw."
    [Fact]
    [Trait("Requirement", "REQ-2")]
    public void Read_AButtonWithAnAttributeTheModelHasNoKeyFor_GoesVerbatimToRaw()
    {
        const string action = """<CustomAction Id="tn.tn_example.Form.Styled.CustomAction" Location="Mscrm.Form.tn_example.MainTab.Save.Controls._children" Sequence="85"><CommandUIDefinition><Button Id="tn.tn_example.Form.Styled" Command="Mscrm.SavePrimary" Sequence="85" LabelText="Styled" Image16by16Class="tn-example-icon" TemplateAlias="o2" /></CommandUIDefinition></CustomAction>""";
        var diff = EmptyDiff();
        diff.Element("CustomActions")!.Add(XElement.Parse(action));

        var definition = Read(diff);

        Expect.True(definition.Raw?.CustomActions?.Count == 1 && Equivalent(XElement.Parse(definition.Raw.CustomActions[0]), XElement.Parse(action)), "REQ-2: the fragment the model can't rebuild exactly should be in raw.customActions as it is.");
        Expect.True(definition.Ribbons is null || definition.Ribbons.All(ribbon => ribbon.Buttons is null or { Count: 0 }), "REQ-2: and not also as a button.");
    }

    // REQ-2: the empty diff exports as a definition with nothing in it (the export service then writes no file).
    [Fact]
    [Trait("Requirement", "REQ-2")]
    public void Read_TheEmptyDiff_GivesADefinitionWithNothingInIt()
    {
        var definition = Read(EmptyDiff());

        Expect.Equal(Table, definition.Table, "REQ-2: the table name is still set.");
        Expect.True(definition.Ribbons is null or { Count: 0 } && definition.Commands is null or { Count: 0 } && definition.Raw is null, "REQ-2: an empty diff has nothing to export.");
    }

    // REQ-2: the default empty template is not exported; `raw.templates` appears only for a template that isn't the default.
    [Fact]
    [Trait("Requirement", "REQ-2")]
    public void Read_TheDefaultEmptyTemplate_IsNotExported()
    {
        var definition = Read(LiveDiffBasic());

        Expect.True(definition.Raw?.Templates is null, "REQ-2: raw.templates is written only when it isn't the default empty RibbonTemplates.");
    }

    // The round trip, REQ-2 + REQ-16: "for any live diff D, merging Read(D) into D gives back D with no changes".
    // Code path: RibbonDiffReader.Read, then RibbonDiffMerger.Merge(Read(D), D, effective ribbons as published with D applied).
    [Theory]
    [Trait("Requirement", "REQ-2")]
    [InlineData("live_diff_basic.xml")]
    [InlineData("live_diff_full.xml")]
    public void Read_ThenMerge_IntoTheSameDiff_ReportsNoChanges(string fixture)
    {
        var live = Xml(fixture);
        var definition = Read(live);

        var result = Merge(definition, live, liveDiffApplied: true);

        Expect.True(result.Errors.Count == 0, $"REQ-2: the exported YAML should import cleanly. Errors: <{Describe(result.Errors)}>.");
        Expect.True(!result.HasChanges, $"REQ-2/REQ-16: importing what was just exported should change nothing. Plan: <{string.Join(" | ", result.Plan.Select(planItem => $"{planItem.Action} {planItem.Identity}"))}>.");
        Expect.True(result.Plan.Count == 0, $"REQ-2: every live fragment should be claimed by an exported entry, so nothing is 'would remove'. Plan: <{string.Join(" | ", result.Plan.Select(planItem => $"{planItem.Action} {planItem.Identity}"))}>.");
    }

    // The same property for a diff made by the merge itself, so what import writes can always be exported.
    [Fact]
    [Trait("Requirement", "REQ-2")]
    public void Read_ADiffTheMergeBuilt_MergesBackWithNoChanges()
    {
        var yaml = Definition(Form(
            buttons: [new RibbonButton { Id = Extend, Label = Labels((1033, "Extend"), (1036, "Prolonger")), After = SaveAndClose, Command = JavaScriptCommand("TnExample.extend", "tn_/scripts/tn_example.js", Crm("PrimaryControl"), StringParameter("x")) }],
            hide: [Deactivate],
            modify: [new RibbonElementChange { Id = Assign, Label = Label("Allocate") }]));
        var built = MergeOk(yaml);

        var result = Merge(Read(built), built, effectives: EffectivesAfter(yaml, built));

        Expect.True(result.Errors.Count == 0 && !result.HasChanges, $"REQ-2: Read then Merge of an imported diff should change nothing. Errors: <{Describe(result.Errors)}>. Plan: <{string.Join(" | ", result.Plan.Select(planItem => $"{planItem.Action} {planItem.Identity}"))}>.");
    }

    // The raw route round-trips too, including the fragment's own formatting differences (whitespace is not a change).
    [Fact]
    [Trait("Requirement", "REQ-2")]
    public void Read_ThenMerge_AFragmentKeptInRaw_ReportsNoChanges()
    {
        const string action = """<CustomAction Id="tn.tn_example.Form.Styled.CustomAction" Location="Mscrm.Form.tn_example.MainTab.Save.Controls._children" Sequence="85"><CommandUIDefinition><Button Id="tn.tn_example.Form.Styled" Command="Mscrm.SavePrimary" Sequence="85" LabelText="Styled" Image16by16Class="tn-example-icon" TemplateAlias="o2" /></CommandUIDefinition></CustomAction>""";
        var live = EmptyDiff();
        live.Element("CustomActions")!.Add(XElement.Parse(action));

        var result = Merge(Read(live), live);

        Expect.True(result.Errors.Count == 0, $"REQ-2: raw content should import cleanly. Errors: <{Describe(result.Errors)}>.");
        Expect.True(!result.HasChanges, $"REQ-2: a raw fragment written back as it was should be no change. Plan: <{string.Join(" | ", result.Plan.Select(planItem => $"{planItem.Action} {planItem.Identity}"))}>.");
    }

    // ---- Export must keep everything of a control the live diff changes more than once, and everything an override changes ----

    private const string OverrideLabel = "Allocate here";

    /// <summary>The effective form ribbon's own copy of <paramref name="controlId"/> as the builder copies it for the diff (no SolutionUniqueName), then changed by <paramref name="change"/>.</summary>
    private static XElement ButtonCopyOf(string controlId, Action<XElement> change)
    {
        var copy = new XElement(Effective().FindControl(controlId)!.Value.Control.Element);
        copy.SetAttributeValue("SolutionUniqueName", null);
        change(copy);
        return copy;
    }

    /// <summary>An in-place override of a control: a CustomAction at the control's own Location, as <c>modify</c> without a move writes it.</summary>
    private static XElement OverrideOf(XElement button) =>
        new("CustomAction",
            new XAttribute("Id", $"{AttributeOf(button, "Id")}.Override.CustomAction"),
            new XAttribute("Location", AttributeOf(button, "Id")!),
            new XAttribute("Sequence", AttributeOf(button, "Sequence")!),
            new XElement("CommandUIDefinition", button));

    /// <summary>A moved copy of a control: a CustomAction in a group's Controls, as <c>modify</c> with a placement writes it (the hide is separate).</summary>
    private static XElement MovedCopyOf(XElement button) =>
        new("CustomAction",
            new XAttribute("Id", $"{AttributeOf(button, "Id")}.Moved.CustomAction"),
            new XAttribute("Location", SaveControlsLocation),
            new XAttribute("Sequence", AttributeOf(button, "Sequence")!),
            new XElement("CommandUIDefinition", button));

    private static XElement HideElementFor(string controlId) =>
        new("HideCustomAction", new XAttribute("HideActionId", $"{controlId}.Hide"), new XAttribute("Location", controlId));

    private static XElement DiffOf(params XElement[] customActions)
    {
        var diff = EmptyDiff();
        diff.Element("CustomActions")!.Add(customActions);
        return diff;
    }

    private static string DescribeFragments(IEnumerable<XElement> fragments) =>
        string.Join(" | ", fragments.Select(fragment => fragment.ToString(SaveOptions.DisableFormatting)));

    private static string DescribePlan(RibbonMergeResult result) => string.Join(" | ", result.Plan.Select(item => $"{item.Action} {item.Identity}"));

    /// <summary>
    /// Merges the exported file into an EMPTY live diff, against the effective ribbons the file's own entries name (the table as it is
    /// before D was imported), and fails unless every CustomAction and hide of <paramref name="original"/> comes back equivalent.
    /// This is what a second environment sees when the exported YAML is imported there.
    /// </summary>
    private static void ExpectEveryCustomActionRebuiltFromAnEmptyDiff(XElement original, RibbonDefinition exported, string requirement)
    {
        var result = Merge(exported, EmptyDiff());

        Expect.True(result.Errors.Count == 0, $"{requirement}: the exported YAML should import cleanly into an empty diff. Errors: <{Describe(result.Errors)}>.");
        var rebuilt = result.MergedDiff.Element("CustomActions")!.Elements().ToList();
        var different = original.Element("CustomActions")!.Elements()
            .Where(fragment => !rebuilt.Any(candidate => RibbonDiffFragments.AreEquivalent(fragment, candidate)))
            .ToList();
        Expect.True(different.Count == 0, $"{requirement}: importing Read(D) into an empty diff should rebuild every fragment of D. Missing or different: <{DescribeFragments(different)}>. Rebuilt: <{DescribeFragments(rebuilt)}>.");
    }

    // The live diff holds, for Assign, a hide, a moved copy (optionally also relabelled) and an in-place override. The moved copy and the override share the key CustomAction:<Assign>.
    private static XElement AssignHiddenMovedAndOverridden(bool movedCopyAlsoRelabelled) => DiffOf(
        OverrideOf(ButtonCopyOf(Assign, button =>
        {
            button.SetAttributeValue("LabelText", "Reassign");
            button.SetAttributeValue("Image16by16", "$webresource:tn_/icons/reassign16.png");
            button.SetAttributeValue("Command", "Mscrm.SavePrimary");
        })),
        HideElementFor(Assign),
        MovedCopyOf(ButtonCopyOf(Assign, button =>
        {
            if (movedCopyAlsoRelabelled)
            {
                button.SetAttributeValue("LabelText", OverrideLabel);
            }

            button.SetAttributeValue("Sequence", "25");
        })));

    // REQ-2 + REQ-16: "for any live diff D, merging Read(D) into D gives back D with no changes", and with nothing listed as 'would remove', even when D holds
    // two CustomActions that share a key (a moved copy of Assign and an override of Assign) beside the hide.
    // Code path: RibbonDiffReading (fragmentsByKey.TryAdd, the claimed-key check in ReadCustomAction, ReadRaw's key filter) via RibbonDiffReader.Read.
    [Theory]
    [Trait("Requirement", "REQ-2")]
    [InlineData(true)]
    [InlineData(false)]
    public void Read_ThenMerge_AControlHiddenMovedAndOverriddenInTheLiveDiff_ReportsNoChangesAndRemovesNothing(bool movedCopyAlsoRelabelled)
    {
        var live = AssignHiddenMovedAndOverridden(movedCopyAlsoRelabelled);

        var result = Merge(Read(live), live, liveDiffApplied: true);

        Expect.True(result.Errors.Count == 0, $"REQ-2: the exported YAML should import cleanly. Errors: <{Describe(result.Errors)}>.");
        Expect.True(!result.HasChanges, $"REQ-2/REQ-16: importing what was just exported should change nothing. Plan: <{DescribePlan(result)}>.");
        Expect.True(result.Plan.Count == 0, $"REQ-2: every live fragment (the hide, the moved copy and the override of Assign) should be claimed by an exported entry, so nothing is 'would remove'. Plan: <{DescribePlan(result)}>.");
    }

    // REQ-2: "A fragment becomes structured YAML only if Build(Read(fragment)) is XML-equivalent; otherwise it goes verbatim to raw": nothing of D may be left out.
    // Code path: RibbonDiffReading.Read: a fragment that shares a key with one already claimed must still be exported, as an entry or in raw.
    [Theory]
    [Trait("Requirement", "REQ-2")]
    [InlineData(true)]
    [InlineData(false)]
    public void Read_AControlHiddenMovedAndOverriddenInTheLiveDiff_LeavesNothingOfTheDiffOutOfTheYaml(bool movedCopyAlsoRelabelled)
    {
        var live = AssignHiddenMovedAndOverridden(movedCopyAlsoRelabelled);

        var exported = Read(live);

        ExpectEveryCustomActionRebuiltFromAnEmptyDiff(live, exported, "REQ-2");
    }

    // REQ-10: an in-place override of an existing control carries every attribute the override sets, not only its label.
    // Code path: RibbonDiffReading.ReadCustomAction (the in-place override branch builds RibbonElementChange from Id and Label only).
    [Fact]
    [Trait("Requirement", "REQ-10")]
    public void Read_AnInPlaceOverrideThatChangesCommandAndIcons_ExportsEveryChangeSoImportingItElsewhereRebuildsTheOverride()
    {
        var live = DiffOf(OverrideOf(ButtonCopyOf(Assign, button =>
        {
            button.SetAttributeValue("LabelText", "Allocate");
            button.SetAttributeValue("ToolTipTitle", "Allocate this record");
            button.SetAttributeValue("ToolTipDescription", "Allocate the record to someone else");
            button.SetAttributeValue("Alt", "Allocate");
            button.SetAttributeValue("Command", "Mscrm.SavePrimary");
            button.SetAttributeValue("Image16by16", "$webresource:tn_/icons/allocate16.png");
            button.SetAttributeValue("Image32by32", "$webresource:tn_/icons/allocate32.png");
            button.SetAttributeValue("ModernImage", "Refresh");
        })));

        var exported = Read(live);

        ExpectEveryCustomActionRebuiltFromAnEmptyDiff(live, exported, "REQ-10");
    }

    // REQ-10: a label-only override (what Read exported before) still rebuilds from the effective ribbon. Regression guard.
    [Fact]
    [Trait("Requirement", "REQ-10")]
    public void Read_AnInPlaceOverrideThatOnlyRelabels_StillRebuildsFromAnEmptyDiff()
    {
        var live = DiffOf(OverrideOf(ButtonCopyOf(Assign, button => button.SetAttributeValue("LabelText", "Allocate"))));

        ExpectEveryCustomActionRebuiltFromAnEmptyDiff(live, Read(live), "REQ-10");
    }

    // REQ-11: a move whose copy also changes the control (here its label and command) exports those changes with the group and sequence.
    // Code path: RibbonDiffReading.ReadCustomAction (the move branch builds RibbonElementChange from Id, Group and Sequence only).
    [Fact]
    [Trait("Requirement", "REQ-11")]
    public void Read_AMoveThatAlsoChangesLabelAndCommand_ExportsEveryChangeSoImportingItElsewhereRebuildsTheMove()
    {
        var live = DiffOf(
            HideElementFor(Delete),
            MovedCopyOf(ButtonCopyOf(Delete, button =>
            {
                button.SetAttributeValue("Sequence", "25");
                button.SetAttributeValue("LabelText", "Remove record");
                button.SetAttributeValue("Command", "Mscrm.SavePrimary");
            })));

        var exported = Read(live);

        ExpectEveryCustomActionRebuiltFromAnEmptyDiff(live, exported, "REQ-11");
    }

    // REQ-11: a plain move (hide + same-id copy, nothing else changed) rebuilds from the effective ribbon. Regression guard.
    [Fact]
    [Trait("Requirement", "REQ-11")]
    public void Read_APlainMove_StillRebuildsFromAnEmptyDiff()
    {
        var live = DiffOf(HideElementFor(Delete), MovedCopyOf(ButtonCopyOf(Delete, button => button.SetAttributeValue("Sequence", "25"))));

        ExpectEveryCustomActionRebuiltFromAnEmptyDiff(live, Read(live), "REQ-11");
    }

    // ---- Second review: a button in a platform menu, an overridden group, and the order of an override and a move ----

    /// <summary>Merges <paramref name="exported"/> back into <paramref name="live"/>, against the effective ribbons as they are once <paramref name="live"/> is published, and expects nothing to change and nothing to be listed as 'would remove'.</summary>
    private static void ExpectMergingBackIntoTheSameDiffChangesNothing(XElement live, RibbonDefinition exported, string requirement)
    {
        var result = Merge(exported, live, effectives: EffectivesAfter(exported, live));

        Expect.True(result.Errors.Count == 0, $"{requirement}: importing what was just exported should not be refused. Errors: <{Describe(result.Errors)}>. YAML: <{RibbonYamlSerializer.ToYaml(exported)}>.");
        Expect.True(!result.HasChanges, $"{requirement}: importing what was just exported should change nothing. Plan: <{DescribePlan(result)}>.");
        Expect.True(result.Plan.Count == 0, $"{requirement}: every live fragment should be claimed by an exported entry, so nothing is 'would remove'. Plan: <{DescribePlan(result)}>.");
    }

    private const string AddConnectionMenuControlsLocation = "Mscrm.Form.tn_example.AddConnection.Controls._children";

    // A custom button added to the menu of the platform's Add connection split button: the CustomAction's Location is the menu's Controls container, which is
    // not a group, so the export can't write it as `group:`.
    private static XElement DiffWithAButtonInThePlatformAddConnectionMenu() => DiffOf(
        new XElement("CustomAction",
            new XAttribute("Id", "tn.tn_example.Form.ConnectionItem.CustomAction"),
            new XAttribute("Location", AddConnectionMenuControlsLocation),
            new XAttribute("Sequence", "50"),
            new XElement("CommandUIDefinition",
                new XElement("Button",
                    new XAttribute("Id", "tn.tn_example.Form.ConnectionItem"),
                    new XAttribute("Command", "Mscrm.SavePrimary"),
                    new XAttribute("Sequence", "50"),
                    new XAttribute("LabelText", "Connect to a partner"),
                    new XAttribute("TemplateAlias", "o2")))));

    // REQ-2 + REQ-16: "for any live diff D, merging Read(D) into D gives back D with no changes". A button in an existing flyout or split button's menu exports as something the
    // import accepts: a menu item if the YAML model has one for it, otherwise raw. It must not become `buttons:` with `group: Mscrm.Form.tn_example.AddConnection`, which is not a group.
    // Code path: RibbonDiffReading.ReadCustomAction via RibbonDiffReader.Read: a Location ending in ".Controls._children" becomes a button's `group` only when it is the Controls of a group (groupIdsByControlsId).
    [Fact]
    [Trait("Requirement", "REQ-2")]
    public void Read_ThenMerge_AButtonAddedToAPlatformMenu_IntoTheSameDiff_ReportsNoChangesAndRemovesNothing()
    {
        var live = DiffWithAButtonInThePlatformAddConnectionMenu();

        ExpectMergingBackIntoTheSameDiffChangesNothing(live, Read(live), "REQ-2");
    }

    // REQ-2: "A fragment becomes structured YAML only if Build(Read(fragment)) is XML-equivalent; otherwise it goes verbatim to raw": importing Read(D) into another
    // environment (an empty diff) must rebuild the button in the menu, with no "group ... not found".
    // Code path: RibbonDiffReading (as above); a menu is not a group the builder can place into.
    [Fact]
    [Trait("Requirement", "REQ-2")]
    public void Read_AButtonAddedToAPlatformMenu_RebuildsFromAnEmptyDiff()
    {
        var live = DiffWithAButtonInThePlatformAddConnectionMenu();

        ExpectEveryCustomActionRebuiltFromAnEmptyDiff(live, Read(live), "REQ-2");
    }

    // An in-place override of the platform's Save group that only changes its title: the CustomAction's Location is the group itself and its payload is a Group.
    private static XElement DiffWithTheSaveGroupRetitled(string title)
    {
        var group = new XElement(Effective().Source.Descendants("Group").First(element => AttributeOf(element, "Id") == SaveGroup));
        foreach (var element in group.DescendantsAndSelf())
        {
            element.SetAttributeValue("SolutionUniqueName", null);
        }

        group.SetAttributeValue("Title", title);
        group.SetAttributeValue("TabSequence", null);
        return DiffOf(new XElement("CustomAction",
            new XAttribute("Id", $"{SaveGroup}.Override.CustomAction"),
            new XAttribute("Location", SaveGroup),
            new XAttribute("Sequence", AttributeOf(group, "Sequence")!),
            new XElement("CommandUIDefinition", group)));
    }

    // REQ-2 + REQ-10: an in-place override of a group (here the Save group retitled "Saving") must not be lost on export: importing Read(D) into an empty diff reproduces it,
    // either as a structured entry that rebuilds the override or verbatim in raw. Exporting it as `modify` of the group with only its command (a modify takes controls, not groups) loses the title.
    // Code path: RibbonDiffReading.ReadCustomAction: the in-place override branch makes a `modify` only of a control (ControlElementNames); an override of a group or tab goes to raw.
    [Fact]
    [Trait("Requirement", "REQ-2")]
    public void Read_AnInPlaceOverrideOfAGroup_RebuildsFromAnEmptyDiffWithItsChange()
    {
        var live = DiffWithTheSaveGroupRetitled("Saving");

        ExpectEveryCustomActionRebuiltFromAnEmptyDiff(live, Read(live), "REQ-2");
    }

    // REQ-2 + REQ-16: and merging the export back into the same diff keeps the override as it is.
    [Fact]
    [Trait("Requirement", "REQ-2")]
    public void Read_ThenMerge_AnInPlaceOverrideOfAGroup_IntoTheSameDiff_ReportsNoChangesAndRemovesNothing()
    {
        var live = DiffWithTheSaveGroupRetitled("Saving");

        ExpectMergingBackIntoTheSameDiffChangesNothing(live, Read(live), "REQ-2");
    }

    // REQ-2: "Read(D) into an empty diff reproduces D" must not depend on the order the live diff lists its fragments in. Here the in-place override of Assign differs from
    // the effective button only in an attribute the YAML model has no key for (TemplateAlias), and the moved copy only in its Sequence: so the override has no modelled change of
    // its own. Read(D) must keep both the override and the move, whichever of the two the live diff lists first, with no "duplicate id".
    // Code path: RibbonDiffReading.Read reads added elements (moved copies included) before in-place overrides, whatever the diff's order, then ReadCustomAction via RibbonDiffReader.Read.
    [Theory]
    [Trait("Requirement", "REQ-2")]
    [InlineData(true)]
    [InlineData(false)]
    public void Read_AnOverrideAndAMovedCopyOfOneControlWithTheSameModelledAttributes_RebuildFromAnEmptyDiffWhicheverIsListedFirst(bool overrideListedFirst)
    {
        var overrideOfAssign = OverrideOf(ButtonCopyOf(Assign, button => button.SetAttributeValue("TemplateAlias", "o2")));
        var movedCopyOfAssign = MovedCopyOf(ButtonCopyOf(Assign, button => button.SetAttributeValue("Sequence", "25")));
        var live = overrideListedFirst
            ? DiffOf(overrideOfAssign, HideElementFor(Assign), movedCopyOfAssign)
            : DiffOf(movedCopyOfAssign, HideElementFor(Assign), overrideOfAssign);

        ExpectEveryCustomActionRebuiltFromAnEmptyDiff(live, Read(live), "REQ-2");
    }
}
