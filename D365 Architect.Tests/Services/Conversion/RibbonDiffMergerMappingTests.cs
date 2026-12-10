using System.Xml.Linq;
using D365Architect.Services.Conversion;
using D365Architect.Services.Conversion.Models;
using D365Architect.Tests.TestSupport;
using Xunit;
using static D365Architect.Tests.TestSupport.RibbonFixtures;

namespace D365Architect.Tests.Services.Conversion;

/// <summary>
/// How each YAML entry becomes <c>RibbonDiffXml</c> (<c>docs/ribbon-design.md</c>, "Mapping rules"), through <see cref="RibbonDiffMerger.Merge"/> against an
/// empty live diff, so <see cref="RibbonMergeResult.MergedDiff"/> is exactly what the YAML builds. Covers REQ-3 to REQ-12 and the live findings of
/// 2026-12-07: moves and relabels as hide + same-id copy (never an in-place override with a new Sequence), the copy stripped of
/// <c>SolutionUniqueName="System"</c>, a flyout without a command given a no-op command, new groups with MaxSize and Scale entries, parameters in written
/// order. The effective ribbon is the real form ribbon of the fictional table tn_example (<c>Fixtures/Ribbon/effective_form.xml</c>, trimmed): Save group
/// controls Save 10, Save and complete 20, Save and close 30, Save and new 40, then 45, 45, 50, 60, 70, 80; groups Save 10, ModernClient 11, Management 20
/// (no controls), Collaborate 40.
/// </summary>
[Trait("Feature", "ribbons")]
public sealed class RibbonDiffMergerMappingTests
{
    private const string Extend = "tn.tn_example.Form.Extend";
    private const string CollaborateControls = "Mscrm.Form.tn_example.MainTab.Collaborate.Controls._children";
    private const string Library = "tn_/scripts/tn_example.js";

    private static RibbonButton ExtendButton(Action<RibbonButtonBuilder>? configure = null)
    {
        var builder = new RibbonButtonBuilder { Id = Extend, Label = Label("Extend"), After = SaveAndClose, Command = JavaScriptCommand("TnExample.extend", Library, Crm("PrimaryControl")) };
        configure?.Invoke(builder);
        return builder.Build();
    }

    /// <summary>The model's properties are init-only, so a test changes one through this.</summary>
    private sealed class RibbonButtonBuilder
    {
        public string Id { get; set; } = Extend;
        public string? Type { get; set; }
        public RibbonLabel? Label { get; set; }
        public RibbonLabel? ToolTipTitle { get; set; }
        public RibbonLabel? ToolTip { get; set; }
        public RibbonLabel? Alt { get; set; }
        public string? Icon { get; set; }
        public string? LargeIcon { get; set; }
        public string? ModernImage { get; set; }
        public string? After { get; set; }
        public string? Before { get; set; }
        public string? Group { get; set; }
        public int? Sequence { get; set; }
        public string? TemplateAlias { get; set; }
        public RibbonCommand? Command { get; set; }
        public IReadOnlyList<RibbonMenuItem>? Items { get; set; }

        public RibbonButton Build() => new()
        {
            Id = Id, Type = Type, Label = Label, ToolTipTitle = ToolTipTitle, ToolTip = ToolTip, Alt = Alt, Icon = Icon, LargeIcon = LargeIcon, ModernImage = ModernImage,
            After = After, Before = Before, Group = Group, Sequence = Sequence, TemplateAlias = TemplateAlias, Command = Command, Items = Items,
        };
    }

    private static XElement MergeButton(Action<RibbonButtonBuilder>? configure = null) => MergeOk(Definition(Form(buttons: [ExtendButton(configure)])));

    /// <summary>Merges one form <c>modify:</c> entry; <paramref name="commands"/> is the file's top-level <c>commands:</c> list (none by default).</summary>
    private static XElement MergeModify(RibbonElementChange change, XElement? live = null, bool liveDiffApplied = false, IReadOnlyList<RibbonCommand>? commands = null) =>
        MergeOk(new RibbonDefinition { Table = Table, Ribbons = [Form(modify: [change])], Commands = commands }, live, liveDiffApplied);

    private static XElement ButtonOf(XElement diff, string customActionId = Extend + ".CustomAction") => Payload(CustomAction(diff, customActionId));

    // ---- REQ-3: before / after ----

    // REQ-3: "after: Mscrm.Form.tn_example.SaveAndClose puts it straight after Save & Close in the same group."
    // Code path: RibbonDiffMerger.Merge builds <CustomAction Id="X.CustomAction" Location="<group>.Controls._children"> holding the <Button>; the group is the anchor's,
    // the sequence the midpoint of Save and close (30) and Save and new (40).
    [Fact]
    [Trait("Requirement", "REQ-3")]
    public void Merge_ANewButtonAfterAnExistingOne_IsAddedToTheAnchorsGroupAtTheMidpoint()
    {
        var diff = MergeButton();

        var action = CustomAction(diff, "tn.tn_example.Form.Extend.CustomAction");
        Expect.Equal(SaveControlsLocation, AttributeOf(action, "Location") ?? "<null>", "REQ-3: the button should be added at the Save group's Controls, the anchor's group.");
        Expect.Equal("35", AttributeOf(action, "Sequence") ?? "<null>", "REQ-3: the CustomAction's Sequence should be the midpoint of Save and close (30) and Save and new (40).");
        var button = Payload(action);
        Expect.Equal("Button", button.Name.LocalName, "REQ-3: a plain button is a <Button>.");
        Expect.Equal(Extend, AttributeOf(button, "Id") ?? "<null>", "REQ-3: the control keeps the YAML id.");
        Expect.Equal("35", AttributeOf(button, "Sequence") ?? "<null>", "REQ-3: the button's own Sequence matches.");
        Expect.Equal("Extend", AttributeOf(button, "LabelText") ?? "<null>", "REQ-3: a literal label is written straight into LabelText.");
        Expect.Equal("o2", AttributeOf(button, "TemplateAlias") ?? "<null>", "a new control defaults to TemplateAlias o2 (docs/ribbon-design.md, \"Id schemes\").");
        Expect.Equal("tn.tn_example.Form.Extend.Command", AttributeOf(button, "Command") ?? "<null>", "a button's own command is \"<control id>.Command\".");
    }

    [Fact]
    [Trait("Requirement", "REQ-3")]
    public void Merge_ANewButtonBeforeAnExistingOne_IsAddedStraightBeforeIt()
    {
        var diff = MergeButton(button => { button.After = null; button.Before = SaveAndClose; });

        var action = CustomAction(diff, "tn.tn_example.Form.Extend.CustomAction");
        Expect.Equal(SaveControlsLocation, AttributeOf(action, "Location") ?? "<null>", "REQ-3: before Save and close means in the Save group.");
        Expect.Equal("25", AttributeOf(Payload(action), "Sequence") ?? "<null>", "REQ-3: the midpoint of Save and complete (20) and Save and close (30).");
    }

    // REQ-3: "in the same group" is the anchor's group, whichever group that is.
    [Fact]
    [Trait("Requirement", "REQ-3")]
    public void Merge_ANewButtonAfterAControlInAnotherGroup_GoesToThatGroup()
    {
        var diff = MergeButton(button => button.After = Assign);

        var action = CustomAction(diff, "tn.tn_example.Form.Extend.CustomAction");
        Expect.Equal(CollaborateControls, AttributeOf(action, "Location") ?? "<null>", "REQ-3: Assign is in the Collaborate group, so the new button belongs there.");
        Expect.Equal("34", AttributeOf(Payload(action), "Sequence") ?? "<null>", "REQ-3: the midpoint of Assign (33) and View hierarchy (35).");
    }

    // Sequence rule 1: ties keep document order and the next sibling is the next higher sequence (two controls at 45 in the real Save group).
    [Fact]
    [Trait("Requirement", "REQ-3")]
    public void Merge_AfterAControlThatSharesItsSequence_UsesTheNextHigherSequence()
    {
        var diff = MergeButton(button => button.After = "Mscrm.Form.tn_example.NewRecord");

        Expect.Equal("47", AttributeOf(ButtonOf(diff), "Sequence") ?? "<null>", "REQ-3: NewRecord and NewRecordForBPFEntity are both at 45 and the next sibling at 50, so the midpoint is 47.");
    }

    // Sequence rule 1: siblings are ordered by Sequence, not by the effective ribbon's document order.
    [Fact]
    [Trait("Requirement", "REQ-3")]
    public void Merge_TheEffectiveRibbonListsSiblingsOutOfSequenceOrder_StillPlacesBySequence()
    {
        var effective = XElement.Parse(Text("effective_form.xml"));
        var controls = effective.Descendants().Single(element => (string?)element.Attribute("Id") == "Mscrm.Form.tn_example.MainTab.Save.Controls");
        var reversed = controls.Elements().Reverse().ToList();
        controls.ReplaceNodes(reversed);
        var effectives = new Dictionary<string, EffectiveRibbon> { [RibbonLocations.Form] = EffectiveRibbonParser.Parse(effective.ToString(), RibbonLocations.Form) };

        var result = Merge(Definition(Form(buttons: [ExtendButton()])), effectives: effectives);

        Expect.True(result.Errors.Count == 0, $"REQ-3: no errors expected. Errors: <{Describe(result.Errors)}>.");
        Expect.Equal("35", AttributeOf(ButtonOf(result.MergedDiff), "Sequence") ?? "<null>", "REQ-3: with the Save group's controls listed in reverse, after Save and close should still be 35.");
    }

    // The sibling a new control is placed beside is whatever the live diff left in the effective ribbon: here Delete, which the live diff moved to sequence 25 in the Save group.
    [Fact]
    [Trait("Requirement", "REQ-3")]
    public void Merge_AfterAControlTheLiveDiffMoved_UsesItsMovedPosition()
    {
        var yaml = Definition(Form(buttons: [ExtendButton(button => button.After = Delete)]));

        var diff = MergeOk(yaml, LiveDiffFull(), liveDiffApplied: true);

        var action = CustomAction(diff, "tn.tn_example.Form.Extend.CustomAction");
        Expect.Equal(SaveControlsLocation, AttributeOf(action, "Location") ?? "<null>", "REQ-3: Delete now lives in the Save group, so the button goes there.");
        Expect.Equal("27", AttributeOf(Payload(action), "Sequence") ?? "<null>", "REQ-3: the midpoint of Delete's moved sequence 25 and Save and close (30).");
    }

    // ---- REQ-4: group + sequence ----

    // REQ-4: "group: …MainTab.Save, sequence: 45".
    [Fact]
    [Trait("Requirement", "REQ-4")]
    public void Merge_ANewButtonByGroupAndSequence_IsAddedToThatGroupAtThatSequence()
    {
        var diff = MergeButton(button => { button.After = null; button.Group = SaveGroup; button.Sequence = 45; });

        var action = CustomAction(diff, "tn.tn_example.Form.Extend.CustomAction");
        Expect.Equal(SaveControlsLocation, AttributeOf(action, "Location") ?? "<null>", "REQ-4: the button goes to the named group's Controls.");
        Expect.Equal("45", AttributeOf(action, "Sequence") ?? "<null>", "REQ-4: the explicit sequence is used as given, whatever the neighbours.");
        Expect.Equal("45", AttributeOf(Payload(action), "Sequence") ?? "<null>", "REQ-4: the button's own Sequence is the same.");
    }

    // REQ-4: "`group` without `sequence` places the control last in the group": the highest sequence (80) + 10.
    [Fact]
    [Trait("Requirement", "REQ-4")]
    public void Merge_ANewButtonByGroupAlone_IsPlacedLastInTheGroup()
    {
        var diff = MergeButton(button => { button.After = null; button.Group = SaveGroup; });

        Expect.Equal("90", AttributeOf(ButtonOf(diff), "Sequence") ?? "<null>", "REQ-4: last in the Save group is Open active stage's 80 + 10.");
    }

    // Sequence rule 5: an empty container gives 100 (the form's Management group has no controls).
    [Fact]
    [Trait("Requirement", "REQ-4")]
    public void Merge_ANewButtonInAnEmptyGroup_StartsAtOneHundred()
    {
        var diff = MergeButton(button => { button.After = null; button.Group = "Mscrm.Form.tn_example.MainTab.Management"; });

        var action = CustomAction(diff, "tn.tn_example.Form.Extend.CustomAction");
        Expect.Equal("Mscrm.Form.tn_example.MainTab.Management.Controls._children", AttributeOf(action, "Location") ?? "<null>", "REQ-4: the Management group's Controls.");
        Expect.Equal("100", AttributeOf(Payload(action), "Sequence") ?? "<null>", "REQ-4: the first control in an empty group is 100.");
    }

    // A command given as an existing command's id writes no definition of its own.
    [Fact]
    [Trait("Requirement", "REQ-4")]
    public void Merge_ACommandGivenAsAnExistingId_IsReferencedAndNotDefined()
    {
        var diff = MergeButton(button => button.Command = Reference("Mscrm.SavePrimary"));

        Expect.Equal("Mscrm.SavePrimary", AttributeOf(ButtonOf(diff), "Command") ?? "<null>", "the button should use the existing command.");
        Expect.Equal(0, diff.Element("CommandDefinitions")!.Elements().Count(), "a reference to an existing command should add no CommandDefinition.");
    }

    // A new control's TemplateAlias can be changed to match a group whose template has no o2 slot.
    [Fact]
    [Trait("Requirement", "REQ-4")]
    public void Merge_AnExplicitTemplateAlias_IsWrittenInsteadOfTheDefault()
    {
        var diff = MergeButton(button => button.TemplateAlias = "o1");

        Expect.Equal("o1", AttributeOf(ButtonOf(diff), "TemplateAlias") ?? "<null>", "an explicit templateAlias should replace the default o2.");
    }

    // ---- REQ-5: JavaScript command and parameters ----

    // REQ-5: "parameters: [PrimaryControl, "x"] → Complaint.extend(formContext, "x")": the command's JavaScriptFunction carries the parameters in the order given,
    // across mixed kinds (live finding: Crm, String, Crm).
    [Fact]
    [Trait("Requirement", "REQ-5")]
    public void Merge_ParametersAcrossMixedKinds_KeepTheirWrittenOrder()
    {
        var diff = MergeButton(button => button.Command = JavaScriptCommand("TnExample.log", Library, Crm("PrimaryControl"), StringParameter("second-string"), Crm("PrimaryEntityTypeName")));

        var function = Command(diff, "tn.tn_example.Form.Extend.Command").Element("Actions")!.Elements("JavaScriptFunction").Single();
        Expect.Equal("TnExample.log", AttributeOf(function, "FunctionName") ?? "<null>", "REQ-5: the function name.");
        Expect.Equal("$webresource:tn_/scripts/tn_example.js", AttributeOf(function, "Library") ?? "<null>", "REQ-5: the library gets the $webresource: prefix on import.");
        Expect.Sequence(
            ["CrmParameter=PrimaryControl", "StringParameter=second-string", "CrmParameter=PrimaryEntityTypeName"],
            function.Elements().Select(parameter => $"{parameter.Name.LocalName}={AttributeOf(parameter, "Value")}").ToList(),
            "REQ-5: parameters should be written in the order given, each as its own kind.");
    }

    [Fact]
    [Trait("Requirement", "REQ-5")]
    public void Merge_ParameterKinds_MapToTheirParameterElements()
    {
        var diff = MergeButton(button => button.Command = JavaScriptCommand("TnExample.log", Library, StringParameter("PrimaryControl"), new RibbonParameter { Int = 3 }, new RibbonParameter { Bool = true }, new RibbonParameter { Decimal = "1.50" }, Crm("SelectedControl")));

        var function = Command(diff, "tn.tn_example.Form.Extend.Command").Element("Actions")!.Element("JavaScriptFunction")!;
        Expect.Sequence(
            ["StringParameter=PrimaryControl", "IntParameter=3", "BoolParameter=true", "DecimalParameter=1.50", "CrmParameter=SelectedControl"],
            function.Elements().Select(parameter => $"{parameter.Name.LocalName}={AttributeOf(parameter, "Value")}").ToList(),
            "REQ-5: a quoted CrmParameter name is a string, integers are IntParameter, true/false BoolParameter, decimals DecimalParameter (text, no rounding).");
    }

    // The library prefix: added when missing, not doubled when present, never added to a platform path.
    [Theory]
    [Trait("Requirement", "REQ-5")]
    [InlineData("tn_/scripts/tn_example.js", "$webresource:tn_/scripts/tn_example.js")]
    [InlineData("$webresource:tn_/scripts/tn_example.js", "$webresource:tn_/scripts/tn_example.js")]
    [InlineData("/_static/_common/scripts/CommandBarActions.js", "/_static/_common/scripts/CommandBarActions.js")]
    public void Merge_ALibrary_IsPrefixedOnlyWhenItIsAWebResourceNameWithoutThePrefix(string library, string expected)
    {
        var diff = MergeButton(button => button.Command = JavaScriptCommand("TnExample.extend", library, Crm("PrimaryControl")));

        var function = Command(diff, "tn.tn_example.Form.Extend.Command").Element("Actions")!.Element("JavaScriptFunction")!;
        Expect.Equal(expected, AttributeOf(function, "Library") ?? "<null>", $"REQ-5: library '{library}'.");
    }

    // docs/ribbon-design.md, "Commands": the definition always carries <EnableRules/> and <DisplayRules/>, even empty, as the schema requires both.
    [Fact]
    [Trait("Requirement", "REQ-5")]
    public void Merge_ACommandWithNoRules_StillWritesEmptyEnableAndDisplayRules()
    {
        var diff = MergeButton();

        var command = Command(diff, "tn.tn_example.Form.Extend.Command");
        Expect.True(command.Element("EnableRules") is { HasElements: false }, "the command should carry an empty <EnableRules/>.");
        Expect.True(command.Element("DisplayRules") is { HasElements: false }, "the command should carry an empty <DisplayRules/>.");
        Expect.True(command.Element("Actions") is { } actions && actions.Elements().Count() == 1, "the command should carry its one JavaScript action.");
    }

    // ---- REQ-6: rules ----

    // REQ-6: "formState: Existing; ref: Mscrm.CanWritePrimary". Inline rules are named "<command id>.EnableRule.<n>", n counting the list's defined (non-ref) rules from 1.
    [Fact]
    [Trait("Requirement", "REQ-6")]
    public void Merge_EnableRulesAsYamlAndByRef_AreDefinedAndReferencedInOrder()
    {
        var command = JavaScriptCommand("TnExample.extend", Library, Crm("PrimaryControl"));
        var withRules = new RibbonCommand
        {
            Function = command.Function, Library = command.Library, Parameters = command.Parameters,
            EnableRules = [new RibbonRule { FormState = "Existing" }, new RibbonRule { Ref = "Mscrm.CanWritePrimary" }, new RibbonRule { ClientType = "Web" }],
        };

        var diff = MergeButton(button => button.Command = withRules);

        var referenced = Command(diff, "tn.tn_example.Form.Extend.Command").Element("EnableRules")!.Elements("EnableRule").Select(rule => AttributeOf(rule, "Id")).ToList();
        Expect.Sequence(["tn.tn_example.Form.Extend.Command.EnableRule.1", "Mscrm.CanWritePrimary", "tn.tn_example.Form.Extend.Command.EnableRule.2"], referenced!, "REQ-6: the command lists its rules in order (they are ANDed); a ref doesn't use up a number.");
        var formState = Rule(diff, "EnableRules", "tn.tn_example.Form.Extend.Command.EnableRule.1");
        Expect.Equal("Existing", AttributeOf(formState?.Element("FormStateRule") ?? new XElement("missing"), "State") ?? "<null>", "REQ-6: `formState: Existing` is a <FormStateRule State=\"Existing\"/>.");
        var clientType = Rule(diff, "EnableRules", "tn.tn_example.Form.Extend.Command.EnableRule.2");
        Expect.Equal("Web", AttributeOf(clientType?.Element("CrmClientTypeRule") ?? new XElement("missing"), "Type") ?? "<null>", "REQ-6: `clientType: Web` is a <CrmClientTypeRule Type=\"Web\"/>.");
        Expect.True(Rule(diff, "EnableRules", "Mscrm.CanWritePrimary") is null, "REQ-6: a ref points at an existing rule and must not define it again.");
    }

    // REQ-6: an `or:` rule is one <OrRule> with an <Or> per condition.
    [Fact]
    [Trait("Requirement", "REQ-6")]
    public void Merge_AnOrRule_BecomesOneOrRuleWithAnOrPerCondition()
    {
        var withOr = new RibbonCommand { Function = "TnExample.extend", Library = Library, DisplayRules = [new RibbonRule { Or = [new RibbonRuleCondition { FormState = "Existing" }, new RibbonRuleCondition { FormState = "ReadOnly" }] }] };

        var diff = MergeButton(button => button.Command = withOr);

        var rule = Rule(diff, "DisplayRules", "tn.tn_example.Form.Extend.Command.DisplayRule.1");
        var ors = rule?.Element("OrRule")?.Elements("Or").ToList() ?? [];
        Expect.Sequence(["Existing", "ReadOnly"], ors.Select(condition => AttributeOf(condition.Element("FormStateRule") ?? new XElement("missing"), "State") ?? "<null>").ToList(), "REQ-6: one <Or> per condition, each holding its rule, in order.");
    }

    // REQ-6: "or given as raw XML": one whole rule element is written as given (Id and all).
    [Fact]
    [Trait("Requirement", "REQ-6")]
    public void Merge_ARuleGivenAsRawXml_IsCopiedVerbatimAndReferenced()
    {
        const string xml = """<EnableRule Id="tn.tn_example.Form.Extend.Command.EnableRule.7"><CustomRule FunctionName="TnExample.canExtend" Library="$webresource:tn_/scripts/tn_example.js" Default="false"><CrmParameter Value="PrimaryControl" /></CustomRule></EnableRule>""";
        var withXml = new RibbonCommand { Function = "TnExample.extend", Library = Library, EnableRules = [new RibbonRule { Xml = xml }] };

        var diff = MergeButton(button => button.Command = withXml);

        Expect.True(Rule(diff, "EnableRules", "tn.tn_example.Form.Extend.Command.EnableRule.7") is { } written && Equivalent(written, XElement.Parse(xml)), "REQ-6: the raw rule should be in RuleDefinitions unchanged.");
        Expect.Sequence(["tn.tn_example.Form.Extend.Command.EnableRule.7"], Command(diff, "tn.tn_example.Form.Extend.Command").Element("EnableRules")!.Elements().Select(rule => AttributeOf(rule, "Id")!).ToList(), "REQ-6: the command should reference the raw rule by its own id.");
    }

    // The rule mapping table: each YAML condition is its XML rule, in the list it is allowed in; invert and default become attributes.
    [Fact]
    [Trait("Requirement", "REQ-6")]
    public void Merge_ConditionKinds_MapToTheirRuleElementsAndAttributes()
    {
        var command = new RibbonCommand
        {
            Function = "TnExample.extend", Library = Library,
            EnableRules =
            [
                new RibbonRule { SelectionCount = new RibbonSelectionCountCondition { Min = 1, Max = 3, AppliesTo = "SelectedEntity" } },
                new RibbonRule { Value = new RibbonValueCondition { Field = "statecode", Value = "0" } },
                new RibbonRule { FormState = "Existing", Invert = true, Default = false },
            ],
            DisplayRules = [new RibbonRule { FormType = "Main" }, new RibbonRule { EntityPrivilege = new RibbonEntityPrivilegeCondition { Privilege = "Write", Depth = "Basic" } }],
        };

        var diff = MergeButton(button => button.Command = command);

        var selection = Rule(diff, "EnableRules", "tn.tn_example.Form.Extend.Command.EnableRule.1")!.Element("SelectionCountRule")!;
        Expect.Sequence(["1", "3", "SelectedEntity"], [AttributeOf(selection, "Minimum")!, AttributeOf(selection, "Maximum")!, AttributeOf(selection, "AppliesTo")!], "REQ-6: selectionCount is <SelectionCountRule Minimum Maximum AppliesTo>.");
        var value = Rule(diff, "EnableRules", "tn.tn_example.Form.Extend.Command.EnableRule.2")!.Element("ValueRule")!;
        Expect.Sequence(["statecode", "0"], [AttributeOf(value, "Field")!, AttributeOf(value, "Value")!], "REQ-6: value is <ValueRule Field Value>.");
        var inverted = Rule(diff, "EnableRules", "tn.tn_example.Form.Extend.Command.EnableRule.3")!.Element("FormStateRule")!;
        Expect.Sequence(["true", "false"], [AttributeOf(inverted, "InvertResult")!, AttributeOf(inverted, "Default")!], "REQ-6: invert and default become InvertResult and Default.");
        Expect.Equal("Main", AttributeOf(Rule(diff, "DisplayRules", "tn.tn_example.Form.Extend.Command.DisplayRule.1")!.Element("FormTypeRule")!, "Type") ?? "<null>", "REQ-6: formType is a display <FormTypeRule Type>.");
        var privilege = Rule(diff, "DisplayRules", "tn.tn_example.Form.Extend.Command.DisplayRule.2")!.Element("EntityPrivilegeRule")!;
        Expect.Sequence(["Write", "Basic"], [AttributeOf(privilege, "PrivilegeType")!, AttributeOf(privilege, "PrivilegeDepth")!], "REQ-6: entityPrivilege is <EntityPrivilegeRule PrivilegeType PrivilegeDepth>.");
    }

    // Table-level `rules:` define a rule by id; reusing an existing id overrides that rule.
    [Fact]
    [Trait("Requirement", "REQ-9")]
    public void Merge_ATableLevelRule_IsWrittenUnderItsId()
    {
        var yaml = new RibbonDefinition
        {
            Table = Table,
            Rules = new RibbonRuleDefinitions { Enable = [new RibbonRule { Id = "Mscrm.CanWritePrimary", FormState = "Existing" }], Display = [new RibbonRule { Id = "tn.tn_example.NotClosed", Value = new RibbonValueCondition { Field = "statecode", Value = "0" } }] },
        };

        var diff = MergeOk(yaml);

        Expect.True(Rule(diff, "EnableRules", "Mscrm.CanWritePrimary") is not null, "REQ-9: a table-level rule with an existing id overrides that rule, so it should be written under that id.");
        Expect.True(Rule(diff, "DisplayRules", "tn.tn_example.NotClosed") is not null, "REQ-6: a table-level display rule should be written under its id.");
    }

    // ---- REQ-7: labels ----

    // REQ-7: "label: {1033: Extend, 1036: Prolonger}" is a <LocLabel> referenced as $LocLabels:<id>.
    [Fact]
    [Trait("Requirement", "REQ-7")]
    public void Merge_ALabelPerLanguage_BecomesALocLabelReferencedFromTheButton()
    {
        var diff = MergeButton(button => button.Label = Labels((1036, "Prolonger"), (1033, "Extend")));

        Expect.Equal("$LocLabels:tn.tn_example.Form.Extend.LabelText", AttributeOf(ButtonOf(diff), "LabelText") ?? "<null>", "REQ-7: the attribute should reference the LocLabel.");
        var titles = LocLabel(diff, "tn.tn_example.Form.Extend.LabelText").Element("Titles")!.Elements("Title").Select(title => $"{AttributeOf(title, "languagecode")}={AttributeOf(title, "description")}").ToList();
        Expect.Sequence(["1033=Extend", "1036=Prolonger"], titles, "REQ-7: one <Title languagecode description> per language, in ascending language order.");
    }

    // REQ-7: a map with one language stays a LocLabel (so the choice round-trips).
    [Fact]
    [Trait("Requirement", "REQ-7")]
    public void Merge_ALabelWithOneLanguage_IsStillALocLabel()
    {
        var diff = MergeButton(button => button.Label = Labels((1033, "Extend")));

        Expect.Equal("$LocLabels:tn.tn_example.Form.Extend.LabelText", AttributeOf(ButtonOf(diff), "LabelText") ?? "<null>", "REQ-7: a one-language map is a LocLabel, not a literal.");
    }

    // REQ-7: a literal label is written into the attribute and needs no LocLabel.
    [Fact]
    [Trait("Requirement", "REQ-7")]
    public void Merge_ALiteralLabel_NeedsNoLocLabel()
    {
        var diff = MergeButton();

        Expect.Equal(0, diff.Element("LocLabels")!.Elements().Count(), "REQ-7: a literal label should add no LocLabel.");
    }

    // REQ-7: "Labels, tooltips and titles accept a single string or per-language values": the attribute names are LabelText, ToolTipTitle, ToolTipDescription, Alt.
    [Fact]
    [Trait("Requirement", "REQ-7")]
    public void Merge_TooltipsAndAltTextPerLanguage_UseTheirOwnLocLabels()
    {
        var diff = MergeButton(button =>
        {
            button.ToolTipTitle = Labels((1033, "Extend"), (1036, "Prolonger"));
            button.ToolTip = Labels((1033, "Extend the due date"), (1036, "Prolonger l'echeance"));
            button.Alt = Labels((1033, "Extend alt"), (1036, "Prolonger alt"));
        });

        var button = ButtonOf(diff);
        Expect.Equal("$LocLabels:tn.tn_example.Form.Extend.ToolTipTitle", AttributeOf(button, "ToolTipTitle") ?? "<null>", "REQ-7: toolTipTitle -> ToolTipTitle.");
        Expect.Equal("$LocLabels:tn.tn_example.Form.Extend.ToolTipDescription", AttributeOf(button, "ToolTipDescription") ?? "<null>", "REQ-7: toolTip -> ToolTipDescription.");
        Expect.Equal("$LocLabels:tn.tn_example.Form.Extend.Alt", AttributeOf(button, "Alt") ?? "<null>", "REQ-7: alt -> Alt.");
        foreach (var id in new[] { "ToolTipTitle", "ToolTipDescription", "Alt" })
        {
            Expect.Equal(2, LocLabel(diff, $"tn.tn_example.Form.Extend.{id}").Element("Titles")!.Elements("Title").Count(), $"REQ-7: the {id} LocLabel should carry both languages.");
        }
    }

    // REQ-7: a group's title takes the same two forms.
    [Fact]
    [Trait("Requirement", "REQ-7")]
    public void Merge_AGroupTitlePerLanguage_BecomesALocLabel()
    {
        var group = new RibbonGroup { Id = "tn.tn_example.Form.Extensions", Tab = MainTab, After = "Mscrm.Form.tn_example.MainTab.Management", Title = Labels((1033, "Extensions"), (1036, "Extensions FR")) };

        var diff = MergeOk(Definition(Form(groups: [group])));

        Expect.Equal("$LocLabels:tn.tn_example.Form.Extensions.Title", AttributeOf(Payload(CustomAction(diff, "tn.tn_example.Form.Extensions.CustomAction")), "Title") ?? "<null>", "REQ-7: the group's Title should reference its LocLabel.");
        Expect.Equal(2, LocLabel(diff, "tn.tn_example.Form.Extensions.Title").Element("Titles")!.Elements("Title").Count(), "REQ-7: both languages should be in the LocLabel.");
    }

    // ---- REQ-8: hide ----

    // REQ-8: "hide: [Mscrm.Form.tn_complaint.Deactivate]" is a HideCustomAction. The schema form is HideActionId + Location, never CommandUIElementId.
    [Fact]
    [Trait("Requirement", "REQ-8")]
    public void Merge_AHiddenButton_IsAHideCustomActionWithHideActionIdAndLocation()
    {
        var diff = MergeOk(Definition(Form(hide: [Deactivate])));

        var hide = HideOf(diff, Deactivate);
        Expect.True(hide is not null, $"REQ-8: expected a HideCustomAction with Location '{Deactivate}'. The CustomActions are: <{DescribeCustomActions(diff)}>.");
        Expect.Equal("Mscrm.Form.tn_example.Deactivate.Hide", AttributeOf(hide!, "HideActionId") ?? "<null>", "REQ-8: HideActionId is \"<id>.Hide\".");
        Expect.True(hide!.Attribute("CommandUIElementId") is null, "REQ-8: the hide must use the schema's Location, never CommandUIElementId.");
    }

    // The target of a hide may already be hidden by the live diff (and so absent from the effective ribbon): that is not "not found".
    [Fact]
    [Trait("Requirement", "REQ-8")]
    public void Merge_HidingAButtonTheLiveDiffAlreadyHides_IsAcceptedAndNotRewritten()
    {
        var result = Merge(Definition(Form(hide: [Deactivate])), LiveDiffFull(), liveDiffApplied: true);

        Expect.True(result.Errors.Count == 0, $"REQ-8: Deactivate is hidden by the live diff, so it is missing from the effective ribbon but is not an unknown id. Errors: <{Describe(result.Errors)}>.");
        Expect.True(result.MergedDiff.Element("CustomActions")!.Elements("HideCustomAction").Count(hide => AttributeOf(hide, "Location") == Deactivate) == 1, "REQ-8: exactly one hide for Deactivate, the live one kept as it is.");
    }

    // ---- REQ-9: override a command or its rules ----

    // REQ-9: "Overriding Save & Close's command with an extra display rule": a top-level `commands:` entry with the existing id replaces that command.
    [Fact]
    [Trait("Requirement", "REQ-9")]
    public void Merge_ACommandOverride_IsWrittenUnderTheExistingCommandId()
    {
        var yaml = new RibbonDefinition
        {
            Table = Table,
            Commands = [new RibbonCommand { Id = "Mscrm.SaveAndClosePrimary", Function = "XrmCore.Commands.Save.saveAndCloseForm", Library = "/_static/_common/scripts/CommandBarActions.js", Parameters = [Crm("PrimaryControl")], EnableRules = [new RibbonRule { Ref = "Mscrm.AvailableOnForm" }, new RibbonRule { Ref = "Mscrm.CanSavePrimary" }], DisplayRules = [new RibbonRule { Ref = "Mscrm.CanWritePrimary" }] }],
        };

        var diff = MergeOk(yaml);

        var command = Command(diff, "Mscrm.SaveAndClosePrimary");
        Expect.Sequence(["Mscrm.AvailableOnForm", "Mscrm.CanSavePrimary"], command.Element("EnableRules")!.Elements().Select(rule => AttributeOf(rule, "Id")!).ToList(), "REQ-9: the override's enable rules.");
        Expect.Sequence(["Mscrm.CanWritePrimary"], command.Element("DisplayRules")!.Elements().Select(rule => AttributeOf(rule, "Id")!).ToList(), "REQ-9: the extra display rule.");
        Expect.Equal("/_static/_common/scripts/CommandBarActions.js", AttributeOf(command.Element("Actions")!.Element("JavaScriptFunction")!, "Library") ?? "<null>", "a library that starts with / is a platform path and is never prefixed.");
    }

    // Decision 3: overriding a command other controls share warns, listing them. It is not a block.
    // Mscrm.AddConnectionForm is used by the Add connection split button and its menu item in the real form ribbon.
    [Fact]
    [Trait("Requirement", "REQ-9")]
    public void Merge_OverridingACommandOtherControlsShare_WarnsWithEachOfThem()
    {
        var yaml = new RibbonDefinition
        {
            Table = Table,
            Ribbons = [Form()],
            Commands = [new RibbonCommand { Id = "Mscrm.AddConnectionForm", Function = "TnExample.addConnection", Library = Library, Parameters = [Crm("PrimaryControl")] }],
        };

        var result = Merge(yaml);

        Expect.True(result.Errors.Count == 0, $"REQ-9: sharing is a warning, not an error. Errors: <{Describe(result.Errors)}>.");
        var warning = result.Warnings.FirstOrDefault(warning => warning.Contains("Mscrm.AddConnectionForm", StringComparison.Ordinal));
        Expect.True(warning is not null, $"REQ-9: expected a warning naming the shared command. Warnings: <{string.Join(" | ", result.Warnings)}>.");
        Expect.Contains("Mscrm.Form.tn_example.AddConnection", warning, "REQ-9: the warning should list the split button that uses the command.");
        Expect.Contains("Mscrm.Form.tn_example.AddConnectionNew", warning, "REQ-9: the warning should list the menu item that uses the command.");
        Expect.True(result.MergedDiff.Element("CommandDefinitions")!.Elements().Any(command => AttributeOf(command, "Id") == "Mscrm.AddConnectionForm"), "REQ-9: the override is still written.");
    }

    // ---- Shared command and rule warnings (decision 3): they fire when the import adds or changes a shared command or rule, and name the CONTROLS that use it ----

    private const string SharedCommand = "Mscrm.AddConnectionForm";
    private const string SharedRule = "Mscrm.FormStateExistingOrReadOnlyOrDisabled";

    private static RibbonDefinition OverridingTheSharedCommand(string function) => new()
    {
        Table = Table,
        Ribbons = [Form()],
        Commands = [new RibbonCommand { Id = SharedCommand, Function = function, Library = Library, Parameters = [Crm("PrimaryControl")] }],
    };

    private static RibbonDefinition OverridingTheSharedRule(string formState) => new()
    {
        Table = Table,
        Ribbons = [Form()],
        Rules = new RibbonRuleDefinitions { Enable = [new RibbonRule { Id = SharedRule, FormState = formState }] },
    };

    private static string WarningsAbout(RibbonMergeResult result, string id) =>
        string.Join(" | ", result.Warnings.Where(warning => warning.Contains(id, StringComparison.Ordinal)));

    // REQ-9: "The same applies to `rules:` entries with an existing rule id": the warning lists every other CONTROL in the effective ribbons that ends up using the rule
    // (through a command that lists it), as the command warning does, so a user can see what the override changes on screen. Mscrm.AddConnectionForm lists the rule, and
    // the Add connection split button and its menu item use that command.
    // Code path: RibbonDiffBuilder.BuildTopLevelRules (the warning today names the commands that use the rule).
    [Fact]
    [Trait("Requirement", "REQ-9")]
    public void Merge_OverridingARuleOtherCommandsShare_WarnsNamingTheControlsThatUseIt()
    {
        var result = Merge(OverridingTheSharedRule("Existing"));

        Expect.True(result.Errors.Count == 0, $"REQ-9: sharing is a warning, not an error. Errors: <{Describe(result.Errors)}>.");
        var warning = WarningsAbout(result, SharedRule);
        Expect.True(warning.Length > 0, $"REQ-9: expected a warning naming the shared rule {SharedRule}. Warnings: <{string.Join(" | ", result.Warnings)}>.");
        Expect.Contains("Mscrm.Form.tn_example.AddConnection", warning, "REQ-9: the rule warning should list the split button whose command uses the rule.");
        Expect.Contains("Mscrm.Form.tn_example.AddConnectionNew", warning, "REQ-9: the rule warning should list the menu item whose command uses the rule.");
    }

    // The warning is about what the import adds or changes: changing an override that is already live (published) warns again.
    // Code path: RibbonDiffBuilder.BuildTopLevelCommand (the warning is suppressed when the live diff already holds the command).
    [Fact]
    [Trait("Requirement", "REQ-9")]
    public void Merge_ChangingAnAlreadyLiveOverrideOfASharedCommand_WarnsAgainWithEachControl()
    {
        var live = MergeOk(OverridingTheSharedCommand("TnExample.addConnection"));

        var result = Merge(OverridingTheSharedCommand("TnExample.addConnectionDifferently"), live);

        Expect.True(result.Errors.Count == 0 && result.HasChanges, $"REQ-9: the changed override is an ordinary change. Errors: <{Describe(result.Errors)}>. HasChanges: <{result.HasChanges}>.");
        var warning = WarningsAbout(result, SharedCommand);
        Expect.True(warning.Length > 0, $"REQ-9: changing an already-live override of a shared command should warn again. Warnings: <{string.Join(" | ", result.Warnings)}>.");
        Expect.Contains("Mscrm.Form.tn_example.AddConnectionNew", warning, "REQ-9: and list the controls that use the command.");
    }

    [Fact]
    [Trait("Requirement", "REQ-9")]
    public void Merge_ChangingAnAlreadyLiveOverrideOfASharedRule_WarnsAgain()
    {
        var live = MergeOk(OverridingTheSharedRule("Existing"));

        var result = Merge(OverridingTheSharedRule("ReadOnly"), live);

        Expect.True(result.Errors.Count == 0 && result.HasChanges, $"REQ-9: the changed override is an ordinary change. Errors: <{Describe(result.Errors)}>. HasChanges: <{result.HasChanges}>.");
        Expect.True(WarningsAbout(result, SharedRule).Length > 0, $"REQ-9: changing an already-live override of a shared rule should warn again. Warnings: <{string.Join(" | ", result.Warnings)}>.");
    }

    // Importing the same file again changes nothing, so it warns about nothing (REQ-16: a second import reports "No changes").
    [Fact]
    [Trait("Requirement", "REQ-16")]
    public void Merge_ReimportingAnUnchangedOverrideOfASharedCommand_DoesNotWarn()
    {
        var yaml = OverridingTheSharedCommand("TnExample.addConnection");
        var live = MergeOk(yaml);

        var result = Merge(yaml, live);

        Expect.True(result.Errors.Count == 0 && !result.HasChanges, $"REQ-16: the same file again is no change. Errors: <{Describe(result.Errors)}>. Plan: <{string.Join(" | ", result.Plan.Select(item => $"{item.Action} {item.Identity}"))}>.");
        Expect.True(result.Warnings.Count == 0, $"REQ-16: an unchanged shared command override should not warn again. Warnings: <{string.Join(" | ", result.Warnings)}>.");
    }

    [Fact]
    [Trait("Requirement", "REQ-16")]
    public void Merge_ReimportingAnUnchangedOverrideOfASharedRule_DoesNotWarn()
    {
        var yaml = OverridingTheSharedRule("Existing");
        var live = MergeOk(yaml);

        var result = Merge(yaml, live);

        Expect.True(result.Errors.Count == 0 && !result.HasChanges, $"REQ-16: the same file again is no change. Errors: <{Describe(result.Errors)}>. Plan: <{string.Join(" | ", result.Plan.Select(item => $"{item.Action} {item.Identity}"))}>.");
        Expect.True(result.Warnings.Count == 0, $"REQ-16: an unchanged shared rule override should not warn again. Warnings: <{string.Join(" | ", result.Warnings)}>.");
    }

    // ---- The same warning for a command defined inline, under a control: it replaces a shared command for every control that uses it just as a top-level `commands:` entry does ----

    // Mscrm.SavePrimary is used by the platform's Save button (Mscrm.Form.tn_example.Save) in the form ribbon. Giving it an `id` and a function under a control
    // overrides it for that button too.
    private const string SharedSaveCommand = "Mscrm.SavePrimary";
    private const string ControlUsingTheSharedSaveCommand = "Mscrm.Form.tn_example.Save";

    private static RibbonCommand InlineOverrideOfTheSharedSaveCommand() => new() { Id = SharedSaveCommand, Function = "TnExample.save", Library = Library, Parameters = [Crm("PrimaryControl")] };

    private static void ExpectTheSharedCommandWarning(RibbonMergeResult result, string requirement, string where)
    {
        Expect.True(result.Errors.Count == 0, $"{requirement} ({where}): an inline override of a shared command is a warning, not an error. Errors: <{Describe(result.Errors)}>.");
        Expect.True(result.HasChanges, $"{requirement} ({where}): the import adds the command, so it has changes. Plan: <{string.Join(" | ", result.Plan.Select(item => $"{item.Action} {item.Identity}"))}>.");
        var warning = WarningsAbout(result, SharedSaveCommand);
        Expect.True(warning.Length > 0, $"{requirement} ({where}): expected a warning naming the shared command {SharedSaveCommand}, as a top-level `commands:` entry gets. Plan: <{string.Join(" | ", result.Plan.Select(item => $"{item.Action} {item.Identity}"))}>. Warnings: <{string.Join(" | ", result.Warnings)}>.");
        Expect.Contains(ControlUsingTheSharedSaveCommand, warning, $"{requirement} ({where}): the warning should list the other control that uses the command.");
    }

    // REQ-9: "Overriding a command other controls share warns, listing them": a `modify` whose `command:` defines an existing command id inline.
    // Code path: RibbonDiffBuilder.BuildCommand, called from RibbonScope.BuildModify as from BuildTopLevelCommand, gives the shared command warning wherever the command is defined.
    [Fact]
    [Trait("Requirement", "REQ-9")]
    public void Merge_AModifyThatDefinesASharedCommandInline_WarnsListingTheControlsThatUseIt()
    {
        var result = Merge(Definition(Form(modify: [new RibbonElementChange { Id = Assign, Command = InlineOverrideOfTheSharedSaveCommand() }])));

        ExpectTheSharedCommandWarning(result, "REQ-9", "modify");
    }

    // REQ-9: the same for a new button whose `command:` defines an existing command id inline.
    // Code path: RibbonDiffBuilder.BuildCommand called from RibbonScope.BuildButton.
    [Fact]
    [Trait("Requirement", "REQ-9")]
    public void Merge_ANewButtonThatDefinesASharedCommandInline_WarnsListingTheControlsThatUseIt()
    {
        var result = Merge(Definition(Form(buttons: [new RibbonButton { Id = "tn.tn_example.Form.Mine", Label = Label("Mine"), Group = SaveGroup, Command = InlineOverrideOfTheSharedSaveCommand() }])));

        ExpectTheSharedCommandWarning(result, "REQ-9", "new button");
    }

    // REQ-9: the same for a menu item of a new flyout.
    // Code path: RibbonDiffBuilder.BuildCommand called from RibbonScope for a flyout's `items`.
    [Fact]
    [Trait("Requirement", "REQ-9")]
    public void Merge_AMenuItemThatDefinesASharedCommandInline_WarnsListingTheControlsThatUseIt()
    {
        var flyout = new RibbonButton
        {
            Id = "tn.tn_example.Form.Flyout",
            Type = "flyout",
            Label = Label("Flyout"),
            Group = SaveGroup,
            Items = [new RibbonMenuItem { Id = "tn.tn_example.Form.Flyout.Item", Label = Label("Item"), Command = InlineOverrideOfTheSharedSaveCommand() }],
        };

        var result = Merge(Definition(Form(buttons: [flyout])));

        ExpectTheSharedCommandWarning(result, "REQ-9", "menu item");
    }

    // REQ-16: as for a top-level command, an inline override that is already live and unchanged is no change, so it doesn't warn again. Regression guard for the fix above.
    [Fact]
    [Trait("Requirement", "REQ-16")]
    public void Merge_ReimportingAnUnchangedInlineOverrideOfASharedCommand_DoesNotWarn()
    {
        var yaml = Definition(Form(modify: [new RibbonElementChange { Id = Assign, Command = InlineOverrideOfTheSharedSaveCommand() }]));
        var live = MergeOk(yaml);

        var result = Merge(yaml, live, effectives: EffectivesAfter(yaml, live));

        Expect.True(result.Errors.Count == 0 && !result.HasChanges, $"REQ-16: the same file again is no change. Errors: <{Describe(result.Errors)}>. Plan: <{string.Join(" | ", result.Plan.Select(item => $"{item.Action} {item.Identity}"))}>.");
        Expect.True(result.Warnings.Count == 0, $"REQ-16: an unchanged inline override of a shared command should not warn again. Warnings: <{string.Join(" | ", result.Warnings)}>.");
    }

    // REQ-9: a command defined inline under a control lists the OTHER controls that use it: the control it is defined under is the one being changed, so it isn't listed.
    // Here the inline command of the Add connection split button overrides Mscrm.AddConnectionForm, which its menu item uses too.
    // Code path: RibbonDiffBuilder.ControlsUsing (ownControlId).
    [Fact]
    [Trait("Requirement", "REQ-9")]
    public void Merge_AModifyThatDefinesItsOwnSharedCommandInline_ListsTheOtherControlsButNotItself()
    {
        const string SplitButton = "Mscrm.Form.tn_example.AddConnection";
        var command = new RibbonCommand { Id = SharedCommand, Function = "TnExample.addConnection", Library = Library, Parameters = [Crm("PrimaryControl")] };

        var result = Merge(Definition(Form(modify: [new RibbonElementChange { Id = SplitButton, Command = command }])));

        Expect.True(result.Errors.Count == 0, $"REQ-9: an inline override of a shared command is a warning, not an error. Errors: <{Describe(result.Errors)}>.");
        var warning = WarningsAbout(result, SharedCommand);
        Expect.Contains("Mscrm.Form.tn_example.AddConnectionNew (form)", warning, $"REQ-9: the warning lists the menu item that also uses the command. Warnings: <{string.Join(" | ", result.Warnings)}>.");
        Expect.True(!warning.Contains($"{SplitButton} (form)", StringComparison.Ordinal), $"REQ-9: the control the command is defined under is not one of the 'other' controls. Warning: <{warning}>.");
    }

    // REQ-9: a rule defined inline under a command lists the OTHER commands that use it: the command it is defined under is the one being changed, so it isn't listed.
    // Here the inline command Mscrm.AddConnectionForm defines the shared rule under its own id.
    // Code path: RibbonDiffBuilder.WarnIfASharedRuleChanges (ownCommandId).
    [Fact]
    [Trait("Requirement", "REQ-9")]
    public void Merge_AnInlineCommandThatDefinesASharedRuleItUses_DoesNotListItselfAmongTheCommandsUsingTheRule()
    {
        var command = new RibbonCommand
        {
            Id = SharedCommand, Function = "TnExample.addConnection", Library = Library, Parameters = [Crm("PrimaryControl")],
            EnableRules = [new RibbonRule { Id = SharedRule, FormState = "Existing" }],
        };

        var result = Merge(Definition(Form(modify: [new RibbonElementChange { Id = "Mscrm.Form.tn_example.AddConnection", Command = command }])));

        Expect.True(result.Errors.Count == 0, $"REQ-9: an inline override of a shared rule is a warning, not an error. Errors: <{Describe(result.Errors)}>.");
        var ruleWarnings = result.Warnings.Where(warning => warning.Contains($"existing rule {SharedRule}", StringComparison.Ordinal)).ToList();
        Expect.True(ruleWarnings.All(warning => !warning.Contains(SharedCommand, StringComparison.Ordinal)),
            $"REQ-9: the command the rule is defined under is not one of the 'other' commands that use it. Rule warnings: <{string.Join(" | ", ruleWarnings)}>.");
    }

    // Microsoft Learn (define-ribbon-display-rules): a value rule in a subGrid display rule doesn't work for updated subgrids, so the import warns. Regression guard.
    // Code path: RibbonDiffBuilder.BuildCondition (the isSubGrid branch for a Value condition in a display rule).
    [Fact]
    [Trait("Requirement", "REQ-6")]
    public void Merge_AValueRuleInASubGridDisplayRule_WarnsThatItDoesNotWorkForUpdatedSubgrids()
    {
        var command = new RibbonCommand
        {
            Function = "TnExample.extend",
            Library = Library,
            Parameters = [Crm("PrimaryControl")],
            DisplayRules = [new RibbonRule { Value = new RibbonValueCondition { Field = "statecode", Value = "0" } }],
        };
        var subGridButton = new RibbonButton { Id = "tn.tn_example.SubGrid.Extend", Label = Label("Extend"), Group = "Mscrm.SubGrid.tn_example.MainTab.Management", Sequence = 5, Command = command };
        var yaml = Definition(new RibbonLocationDefinition { Ribbon = RibbonLocations.SubGrid, Buttons = [subGridButton] });

        var result = Merge(yaml);

        Expect.True(result.Errors.Count == 0, $"REQ-6: the value rule is allowed in a display rule. Errors: <{Describe(result.Errors)}>.");
        var warning = result.Warnings.FirstOrDefault(text => text.Contains("subGrid", StringComparison.Ordinal));
        Expect.True(warning is not null, $"REQ-6: expected a warning about a value rule in a subGrid display rule. Warnings: <{string.Join(" | ", result.Warnings)}>.");
        Expect.Contains("value rule", warning, "REQ-6: the warning names the value rule.");
    }

    // REQ-9 for one button: `modify: [{id, command}]` points that control at another command, in place (an override at the control's own Location). The
    // replacement command is defined in the same file under the top-level `commands:`, as docs/examples/tn_example.ribbon.yml does; a reference to a command
    // defined nowhere is refused (Merge_ACommandReferenceThatDoesNotExist_IsRefused).
    [Fact]
    [Trait("Requirement", "REQ-9")]
    public void Merge_ModifyingAButtonsCommand_OverridesThatButtonOnly()
    {
        const string guardedDelete = "tn.tn_example.Shared.GuardedDelete";
        var guardedDeleteCommand = new RibbonCommand { Id = guardedDelete, Function = "TnExample.guardedDelete", Library = Library, Parameters = [Crm("PrimaryControl")] };

        var diff = MergeModify(new RibbonElementChange { Id = Delete, Command = Reference(guardedDelete) }, liveDiffApplied: false, commands: [guardedDeleteCommand]);

        var action = CustomAction(diff, "Mscrm.Form.tn_example.Delete.Override.CustomAction");
        Expect.Equal(Delete, AttributeOf(action, "Location") ?? "<null>", "REQ-9: an override's Location is the control's own id.");
        var button = Payload(action);
        Expect.Equal(Delete, AttributeOf(button, "Id") ?? "<null>", "REQ-9: the copy keeps the control's id.");
        Expect.Equal(guardedDelete, AttributeOf(button, "Command") ?? "<null>", "REQ-9: the copy points at the new command.");
        Expect.Equal("70", AttributeOf(button, "Sequence") ?? "<null>", "REQ-9: the control stays where it was (Delete is 70 in the Save group).");
        Expect.True(HideOf(diff, Delete) is null, "REQ-9: changing only the command is not a move, so nothing is hidden.");
        Command(diff, guardedDelete); // fails, listing the ids that are there, when the replacement command is missing
    }

    // ---- REQ-10: relabel / re-icon, staying where it was ----

    // REQ-10: "Relabel "Assign" to "Allocate", same position." In place: an override at the control's own Location with the original's sequence and every other
    // attribute copied, minus the effective ribbon's SolutionUniqueName="System" (not part of the diff schema).
    [Fact]
    [Trait("Requirement", "REQ-10")]
    public void Merge_RelabellingAnExistingButton_OverridesItInPlaceKeepingItsPositionAndOtherAttributes()
    {
        var diff = MergeModify(new RibbonElementChange { Id = Assign, Label = Label("Allocate") });

        var action = CustomAction(diff, "Mscrm.Form.tn_example.Assign.Override.CustomAction");
        Expect.Equal(Assign, AttributeOf(action, "Location") ?? "<null>", "REQ-10: the override's Location is the control's own id (docs/ribbon-design.md, \"Mapping rules\").");
        var copy = Payload(action);
        Expect.Equal("Allocate", AttributeOf(copy, "LabelText") ?? "<null>", "REQ-10: the new label.");
        Expect.Equal("33", AttributeOf(copy, "Sequence") ?? "<null>", "REQ-10: same position, so the original's sequence (33) is kept.");
        Expect.True(copy.Attribute("SolutionUniqueName") is null, "the copy must strip SolutionUniqueName=\"System\", which isn't part of the diff schema.");
        var original = Effective().FindControl(Assign)!.Value.Control.Element;
        foreach (var attribute in original.Attributes().Where(attribute => attribute.Name != "SolutionUniqueName" && attribute.Name != "LabelText"))
        {
            Expect.Equal(attribute.Value, AttributeOf(copy, attribute.Name.LocalName) ?? "<missing>", $"REQ-10: attribute {attribute.Name.LocalName} should be copied from the effective ribbon unchanged.");
        }

        Expect.True(HideOf(diff, Assign) is null, "REQ-10: a relabel that stays put is not a move, so nothing is hidden.");
    }

    // REQ-10 with per-language values: a LocLabel named after the control, as the live Assign override has (LabelText -> $LocLabels:<id>.LabelText).
    [Fact]
    [Trait("Requirement", "REQ-10")]
    public void Merge_RelabellingPerLanguage_UsesALocLabelNamedAfterTheControl()
    {
        var diff = MergeModify(new RibbonElementChange { Id = Assign, Label = Labels((1033, "Allocate"), (1036, "Allouer")) });

        var copy = Payload(CustomAction(diff, "Mscrm.Form.tn_example.Assign.Override.CustomAction"));
        Expect.Equal("$LocLabels:Mscrm.Form.tn_example.Assign.LabelText", AttributeOf(copy, "LabelText") ?? "<null>", "REQ-10: the label references its LocLabel.");
        Expect.Equal(2, LocLabel(diff, "Mscrm.Form.tn_example.Assign.LabelText").Element("Titles")!.Elements("Title").Count(), "REQ-10: both languages are written.");
    }

    // REQ-10: "given a new icon": web resource names get the $webresource: prefix, a ModernImage is written as given.
    [Fact]
    [Trait("Requirement", "REQ-10")]
    public void Merge_AGivenNewIcon_ReplacesTheIconAttributesOnly()
    {
        var diff = MergeModify(new RibbonElementChange { Id = Assign, Icon = "tn_/icons/allocate16.png", LargeIcon = "tn_/icons/allocate32.png", ModernImage = "Assign" });

        var copy = Payload(CustomAction(diff, "Mscrm.Form.tn_example.Assign.Override.CustomAction"));
        Expect.Equal("$webresource:tn_/icons/allocate16.png", AttributeOf(copy, "Image16by16") ?? "<null>", "REQ-10: icon -> Image16by16 with the $webresource: prefix.");
        Expect.Equal("$webresource:tn_/icons/allocate32.png", AttributeOf(copy, "Image32by32") ?? "<null>", "REQ-10: largeIcon -> Image32by32 with the $webresource: prefix.");
        Expect.Equal("Assign", AttributeOf(copy, "ModernImage") ?? "<null>", "REQ-10: modernImage is written as given.");
        Expect.Equal("Mscrm.AssignPrimaryRecord", AttributeOf(copy, "Command") ?? "<null>", "REQ-10: the command is unchanged.");
        Expect.Equal("33", AttributeOf(copy, "Sequence") ?? "<null>", "REQ-10: the position is unchanged.");
    }

    // ---- REQ-11: move ----

    // REQ-11: "Move Assign to after Save." Live finding: an in-place override with a new Sequence does NOT move the control, so a move is a HideCustomAction of the original
    // plus a copy that KEEPS the original id, added to the target group at the new sequence.
    [Fact]
    [Trait("Requirement", "REQ-11")]
    public void Merge_MovingAButtonAfterAnotherGroupsButton_HidesTheOriginalAndAddsASameIdCopyThere()
    {
        var diff = MergeModify(new RibbonElementChange { Id = Assign, After = Save });

        var hide = HideOf(diff, Assign);
        Expect.True(hide is not null, $"REQ-11: the original must be hidden. CustomActions: <{DescribeCustomActions(diff)}>.");
        Expect.Equal("Mscrm.Form.tn_example.Assign.Hide", AttributeOf(hide!, "HideActionId") ?? "<null>", "REQ-11: HideActionId is \"<id>.Hide\".");
        var action = CustomAction(diff, "Mscrm.Form.tn_example.Assign.Moved.CustomAction");
        Expect.Equal(SaveControlsLocation, AttributeOf(action, "Location") ?? "<null>", "REQ-11: the copy is added to Save's group.");
        var copy = Payload(action);
        Expect.Equal(Assign, AttributeOf(copy, "Id") ?? "<null>", "REQ-11: the copy keeps the original element id (live: a renamed copy is not needed).");
        Expect.Equal("15", AttributeOf(copy, "Sequence") ?? "<null>", "REQ-11: after Save (10), before Save and complete (20).");
        Expect.Equal("15", AttributeOf(action, "Sequence") ?? "<null>", "REQ-11: the CustomAction carries the same sequence.");
        Expect.True(copy.Attribute("SolutionUniqueName") is null, "the copy must strip SolutionUniqueName=\"System\".");
        Expect.Equal("Mscrm.AssignPrimaryRecord", AttributeOf(copy, "Command") ?? "<null>", "the copy keeps the original's command.");
        Expect.True(CustomActions(diff).All(action => AttributeOf(action, "Location") != Assign), "REQ-11: no CustomAction may override the control in place, because a new Sequence there doesn't move it.");
    }

    // The same, within one group: still hide + copy, never an in-place override with a new Sequence.
    [Fact]
    [Trait("Requirement", "REQ-11")]
    public void Merge_MovingAButtonWithinItsOwnGroup_IsAlsoHideAndCopy()
    {
        var diff = MergeModify(new RibbonElementChange { Id = Delete, After = SaveAndClose });

        Expect.True(HideOf(diff, Delete) is not null, "REQ-11: a move within the same group still hides the original.");
        var copy = Payload(CustomAction(diff, "Mscrm.Form.tn_example.Delete.Moved.CustomAction"));
        Expect.Equal("35", AttributeOf(copy, "Sequence") ?? "<null>", "REQ-11: after Save and close (30), before Save and new (40); the control being moved is not one of its own neighbours.");
        Expect.Equal(Delete, AttributeOf(copy, "Id") ?? "<null>", "REQ-11: the copy keeps the id.");
    }

    // REQ-11 by group + sequence: a move to another group at a given position.
    [Fact]
    [Trait("Requirement", "REQ-11")]
    public void Merge_MovingAButtonToAnotherGroupBySequence_AddsTheCopyToThatGroup()
    {
        var diff = MergeModify(new RibbonElementChange { Id = Delete, Group = "Mscrm.Form.tn_example.MainTab.Collaborate", Sequence = 36 });

        var action = CustomAction(diff, "Mscrm.Form.tn_example.Delete.Moved.CustomAction");
        Expect.Equal(CollaborateControls, AttributeOf(action, "Location") ?? "<null>", "REQ-11: the copy goes to the Collaborate group.");
        Expect.Equal("36", AttributeOf(Payload(action), "Sequence") ?? "<null>", "REQ-11: at the sequence given.");
        Expect.True(HideOf(diff, Delete) is not null, "REQ-11: the original is hidden.");
    }

    // REQ-10 + REQ-11 together, as the committed example does for Assign: the moved copy carries the new label.
    [Fact]
    [Trait("Requirement", "REQ-11")]
    public void Merge_RelabellingAndMovingTogether_GivesTheMovedCopyTheNewLabel()
    {
        var diff = MergeModify(new RibbonElementChange { Id = Assign, Label = Label("Allocate"), After = Save });

        var copy = Payload(CustomAction(diff, "Mscrm.Form.tn_example.Assign.Moved.CustomAction"));
        Expect.Equal("Allocate", AttributeOf(copy, "LabelText") ?? "<null>", "REQ-10/11: the moved copy has the new label.");
        Expect.True(CustomActions(diff).All(action => AttributeOf(action, "Id") != "Mscrm.Form.tn_example.Assign.Override.CustomAction"), "REQ-11: a move is one hide + one copy, with no separate override.");
    }

    // ---- REQ-12: groups, flyouts, split buttons, tabs ----

    private static RibbonGroup ExtensionsGroup(Action<RibbonGroupBuilder>? configure = null)
    {
        var builder = new RibbonGroupBuilder();
        configure?.Invoke(builder);
        return builder.Build();
    }

    private sealed class RibbonGroupBuilder
    {
        public string Id { get; set; } = "tn.tn_example.Form.Extensions";
        public string? After { get; set; } = "Mscrm.Form.tn_example.MainTab.Management";
        public string? Before { get; set; }
        public int? Sequence { get; set; }

        public RibbonGroup Build() => new() { Id = Id, Tab = MainTab, Title = Label("Extensions"), After = After, Before = Before, Sequence = Sequence };
    }

    // REQ-12: "New groups ... can be added." A new group on an existing tab is a Group in the tab's Groups, with a MaxSize and a Scale in the tab's Scaling
    // (each group needs both; live: a new group with LargeMedium and Popup rendered).
    [Fact]
    [Trait("Requirement", "REQ-12")]
    public void Merge_ANewGroup_AddsTheGroupItsControlsContainerAndItsScalingEntries()
    {
        var diff = MergeOk(Definition(Form(groups: [ExtensionsGroup()])));

        var groupAction = CustomAction(diff, "tn.tn_example.Form.Extensions.CustomAction");
        Expect.Equal("Mscrm.Form.tn_example.MainTab.Groups._children", AttributeOf(groupAction, "Location") ?? "<null>", "REQ-12: the group is added to the tab's Groups.");
        Expect.Equal("30", AttributeOf(groupAction, "Sequence") ?? "<null>", "REQ-12: after Management (20) and before Collaborate (40).");
        var group = Payload(groupAction);
        Expect.Equal("Group", group.Name.LocalName, "REQ-12: the payload is a <Group>.");
        Expect.Equal("tn.tn_example.Form.Extensions", AttributeOf(group, "Id") ?? "<null>", "REQ-12: the group id.");
        Expect.Equal("Mscrm.Templates.Flexible2", AttributeOf(group, "Template") ?? "<null>", "REQ-12: without a template none of the group's controls render, so the default is Flexible2.");
        Expect.Equal("Extensions", AttributeOf(group, "Title") ?? "<null>", "REQ-12: the title.");
        Expect.Equal("tn.tn_example.Form.Extensions.Controls", AttributeOf(group.Element("Controls") ?? new XElement("missing"), "Id") ?? "<null>", "REQ-12: the group holds a <Controls Id=\"<group>.Controls\">.");

        var maxSizeAction = CustomAction(diff, "tn.tn_example.Form.Extensions.MaxSize.CustomAction");
        Expect.Equal("Mscrm.Form.tn_example.MainTab.Scaling._children", AttributeOf(maxSizeAction, "Location") ?? "<null>", "REQ-12: the MaxSize is added to the tab's Scaling.");
        var maxSize = Payload(maxSizeAction);
        Expect.Sequence(["MaxSize", "tn.tn_example.Form.Extensions.MaxSize", "tn.tn_example.Form.Extensions", "LargeMedium"], [maxSize.Name.LocalName, AttributeOf(maxSize, "Id")!, AttributeOf(maxSize, "GroupId")!, AttributeOf(maxSize, "Size")!], "REQ-12: <MaxSize Id GroupId Size=\"LargeMedium\">.");
        var scaleAction = CustomAction(diff, "tn.tn_example.Form.Extensions.Scale.CustomAction");
        var scale = Payload(scaleAction);
        Expect.Sequence(["Scale", "tn.tn_example.Form.Extensions.Scale", "tn.tn_example.Form.Extensions", "Popup"], [scale.Name.LocalName, AttributeOf(scale, "Id")!, AttributeOf(scale, "GroupId")!, AttributeOf(scale, "Size")!], "REQ-12: <Scale Id GroupId Size=\"Popup\"> so the group can collapse.");

        var tab = Effective().FindGroup("Mscrm.Form.tn_example.MainTab.Save")!.Value.Tab;
        Expect.True(int.Parse(AttributeOf(maxSize, "Sequence")!) > 0 && !tab.MaxSizeSequences.Contains(int.Parse(AttributeOf(maxSize, "Sequence")!)), $"REQ-12: the MaxSize's sequence should be positive and not collide with the tab's existing MaxSize sequences ({string.Join(", ", tab.MaxSizeSequences)}).");
        Expect.True(int.Parse(AttributeOf(scale, "Sequence")!) > 0 && !tab.ScaleSequences.Contains(int.Parse(AttributeOf(scale, "Sequence")!)), $"REQ-12: the Scale's sequence should be positive and not collide with the tab's existing Scale sequences ({string.Join(", ", tab.ScaleSequences)}).");
    }

    [Fact]
    [Trait("Requirement", "REQ-12")]
    public void Merge_ANewGroupWithNoPlacement_IsPlacedLastInTheTab()
    {
        var diff = MergeOk(Definition(Form(groups: [ExtensionsGroup(group => group.After = null)])));

        Expect.Equal("50", AttributeOf(CustomAction(diff, "tn.tn_example.Form.Extensions.CustomAction"), "Sequence") ?? "<null>", "REQ-12: last in the tab is Collaborate's 40 + 10.");
    }

    [Fact]
    [Trait("Requirement", "REQ-12")]
    public void Merge_ANewGroupBeforeAnotherGroup_IsPlacedBetweenItAndThePreviousOne()
    {
        var diff = MergeOk(Definition(Form(groups: [ExtensionsGroup(group => { group.After = null; group.Before = "Mscrm.Form.tn_example.MainTab.Collaborate"; })])));

        Expect.Equal("30", AttributeOf(CustomAction(diff, "tn.tn_example.Form.Extensions.CustomAction"), "Sequence") ?? "<null>", "REQ-12: between Management (20) and Collaborate (40).");
    }

    // REQ-12: "A flyout "Actions" with two child buttons". A flyout is a FlyoutAnchor whose Menu > MenuSection > Controls holds the items, numbered 10, 20 by default.
    [Fact]
    [Trait("Requirement", "REQ-12")]
    public void Merge_AFlyoutWithTwoChildButtons_BuildsMenuSectionAndControls()
    {
        var flyout = ExtendButton(button =>
        {
            button.Id = "tn.tn_example.Form.Actions";
            button.Type = "flyout";
            button.Label = Label("Actions");
            button.After = null;
            button.Group = SaveGroup;
            button.Sequence = 55;
            button.Command = Reference("Mscrm.SavePrimary");
            button.Items =
            [
                new RibbonMenuItem { Id = "tn.tn_example.Form.Actions.Escalate", Label = Label("Escalate"), Command = JavaScriptCommand("TnExample.escalate", Library, Crm("PrimaryControl")) },
                new RibbonMenuItem { Id = "tn.tn_example.Form.Actions.Withdraw", Label = Label("Withdraw"), Command = Reference("Mscrm.SavePrimary") },
            ];
        });

        var diff = MergeOk(Definition(Form(buttons: [flyout])));

        var anchor = Payload(CustomAction(diff, "tn.tn_example.Form.Actions.CustomAction"));
        Expect.Equal("FlyoutAnchor", anchor.Name.LocalName, "REQ-12: a flyout is a <FlyoutAnchor>.");
        Expect.Equal("Actions", AttributeOf(anchor, "LabelText") ?? "<null>", "REQ-12: the flyout's label.");
        var menu = anchor.Element("Menu")!;
        Expect.Equal("tn.tn_example.Form.Actions.Menu", AttributeOf(menu, "Id") ?? "<null>", "REQ-12: <Menu Id=\"<id>.Menu\">.");
        var section = menu.Element("MenuSection")!;
        Expect.Sequence(["tn.tn_example.Form.Actions.MenuSection", "10", "Menu16"], [AttributeOf(section, "Id")!, AttributeOf(section, "Sequence")!, AttributeOf(section, "DisplayMode")!], "REQ-12: <MenuSection Id=\"<id>.MenuSection\" Sequence=\"10\" DisplayMode=\"Menu16\">.");
        var controls = section.Element("Controls")!;
        Expect.Equal("tn.tn_example.Form.Actions.MenuSection.Controls", AttributeOf(controls, "Id") ?? "<null>", "REQ-12: <Controls Id=\"<id>.MenuSection.Controls\">.");
        Expect.Sequence(["tn.tn_example.Form.Actions.Escalate=10", "tn.tn_example.Form.Actions.Withdraw=20"], controls.Elements("Button").Select(button => $"{AttributeOf(button, "Id")}={AttributeOf(button, "Sequence")}").ToList(), "REQ-12: the two child buttons, numbered 10 and 20 in the order listed.");
        Expect.Equal("tn.tn_example.Form.Actions.Escalate.Command", AttributeOf(controls.Elements("Button").First(), "Command") ?? "<null>", "REQ-12: a child's own command is \"<item id>.Command\".");
        Expect.True(Command(diff, "tn.tn_example.Form.Actions.Escalate.Command").Element("Actions")!.Elements("JavaScriptFunction").Any(), "REQ-12: the child's command is defined.");
    }

    // Live finding (open question 10): a FlyoutAnchor with no Command does not render, so one without a command gets a generated no-op command (empty rules, empty <Actions/>).
    [Fact]
    [Trait("Requirement", "REQ-12")]
    public void Merge_AFlyoutWithoutACommand_GetsAGeneratedNoOpCommand()
    {
        var flyout = ExtendButton(button =>
        {
            button.Id = "tn.tn_example.Form.Actions";
            button.Type = "flyout";
            button.After = null;
            button.Group = SaveGroup;
            button.Command = null;
            button.Items = [new RibbonMenuItem { Id = "tn.tn_example.Form.Actions.One", Command = Reference("Mscrm.SavePrimary") }];
        });

        var diff = MergeOk(Definition(Form(buttons: [flyout])));

        Expect.Equal("tn.tn_example.Form.Actions.Command", AttributeOf(Payload(CustomAction(diff, "tn.tn_example.Form.Actions.CustomAction")), "Command") ?? "<null>", "REQ-12: the flyout should point at a generated command, or it will not render.");
        var command = Command(diff, "tn.tn_example.Form.Actions.Command");
        Expect.True(!command.Element("EnableRules")!.HasElements && !command.Element("DisplayRules")!.HasElements && !command.Element("Actions")!.HasElements, "REQ-12: the generated command has empty rules and an empty <Actions/>.");
    }

    // REQ-12: a split button is a SplitButton with its own command plus the menu.
    [Fact]
    [Trait("Requirement", "REQ-12")]
    public void Merge_ASplitButton_IsASplitButtonWithItsCommandAndMenu()
    {
        var split = ExtendButton(button =>
        {
            button.Id = "tn.tn_example.Form.Decide";
            button.Type = "split";
            button.After = null;
            button.Group = SaveGroup;
            button.Command = Reference("Mscrm.SavePrimary");
            button.Items = [new RibbonMenuItem { Id = "tn.tn_example.Form.Decide.Approve", Label = Label("Approve"), Command = Reference("Mscrm.SavePrimary") }];
        });

        var diff = MergeOk(Definition(Form(buttons: [split])));

        var control = Payload(CustomAction(diff, "tn.tn_example.Form.Decide.CustomAction"));
        Expect.Equal("SplitButton", control.Name.LocalName, "REQ-12: a split button is a <SplitButton>.");
        Expect.Equal("Mscrm.SavePrimary", AttributeOf(control, "Command") ?? "<null>", "REQ-12: the split button keeps its own command.");
        Expect.Equal(1, control.Descendants("Button").Count(), "REQ-12: its menu holds the child button.");
    }

    // Controls added to a new group, placed in dependency order: an entry anchored on another new entry sees that entry's sequence.
    // An empty container (the new group) gives 100, and "after" the flyout then gives 110.
    [Fact]
    [Trait("Requirement", "REQ-12")]
    public void Merge_ButtonsInANewGroup_AreSequencedFromTheEmptyGroupAndEachOther()
    {
        var flyout = ExtendButton(button => { button.Id = "tn.tn_example.Form.Actions"; button.Type = "flyout"; button.After = null; button.Group = "tn.tn_example.Form.Extensions"; button.Command = null; button.Items = [new RibbonMenuItem { Id = "tn.tn_example.Form.Actions.One", Command = Reference("Mscrm.SavePrimary") }]; });
        var split = ExtendButton(button => { button.Id = "tn.tn_example.Form.Decide"; button.Type = "split"; button.After = "tn.tn_example.Form.Actions"; button.Command = Reference("Mscrm.SavePrimary"); button.Items = [new RibbonMenuItem { Id = "tn.tn_example.Form.Decide.Approve", Command = Reference("Mscrm.SavePrimary") }]; });

        var diff = MergeOk(Definition(Form(buttons: [split, flyout], groups: [ExtensionsGroup()])));

        var flyoutAction = CustomAction(diff, "tn.tn_example.Form.Actions.CustomAction");
        var splitAction = CustomAction(diff, "tn.tn_example.Form.Decide.CustomAction");
        Expect.Equal("tn.tn_example.Form.Extensions.Controls._children", AttributeOf(flyoutAction, "Location") ?? "<null>", "REQ-12: the flyout goes into the new group's Controls.");
        Expect.Equal("100", AttributeOf(flyoutAction, "Sequence") ?? "<null>", "REQ-12: the first control in the new, empty group is 100.");
        Expect.Equal("tn.tn_example.Form.Extensions.Controls._children", AttributeOf(splitAction, "Location") ?? "<null>", "REQ-12: the split button follows its anchor into the same group.");
        Expect.Equal("110", AttributeOf(splitAction, "Sequence") ?? "<null>", "REQ-12: after the flyout (100) as the last control is 110, even though the split button is listed first.");
    }

    // REQ-12 (amended, user-approved): "New tabs are NOT supported: `tabs:` is rejected with a clear error (live test showed they never render)" (validation error 23).
    [Fact]
    [Trait("Requirement", "REQ-12")]
    public void Merge_ATabsEntry_IsRejectedWithAClearError()
    {
        var yaml = Definition(Form(tabs: [new RibbonTab { Id = "tn.tn_example.Form.Extra", Title = Label("Extra") }]));

        var result = Merge(yaml);

        Expect.True(result.Errors.Count > 0, "REQ-12: `tabs:` should be refused, because a new tab is stored but never renders.");
        var error = result.Errors.FirstOrDefault(error => error.Path.Contains("tabs", StringComparison.Ordinal));
        Expect.True(error is not null, $"REQ-12: the error should locate the tabs entry. Errors: <{Describe(result.Errors)}>.");
        Expect.True(error!.Message.Contains("tab", StringComparison.OrdinalIgnoreCase) && error.Message.Contains("render", StringComparison.OrdinalIgnoreCase), $"REQ-12: the message should say that tabs aren't supported because they don't render. Message: <{error.Message}>.");
    }

    // ---- The effective ribbon seen by the merge ----

    // A modify target that is only in the effective ribbon because the live diff moved it there (its original place is hidden) is still found.
    [Fact]
    [Trait("Requirement", "REQ-10")]
    public void Merge_ModifyingAButtonTheLiveDiffHasMoved_IsAccepted()
    {
        var result = Merge(Definition(Form(modify: [new RibbonElementChange { Id = Delete, Label = Label("Remove") }])), LiveDiffFull(), liveDiffApplied: true);

        Expect.True(result.Errors.Count == 0, $"REQ-10: Delete exists (the live diff moved it to the Save group), so modifying it is not an unknown id. Errors: <{Describe(result.Errors)}>.");
    }
}
