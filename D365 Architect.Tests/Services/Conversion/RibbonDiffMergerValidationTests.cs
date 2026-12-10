using System.Xml.Linq;
using D365Architect.Services.Conversion;
using D365Architect.Services.Conversion.Models;
using D365Architect.Tests.TestSupport;
using Xunit;
using static D365Architect.Tests.TestSupport.RibbonFixtures;

namespace D365Architect.Tests.Services.Conversion;

/// <summary>
/// REQ-17 "Validation errors are collected and listed with their YAML path; the import is refused" (<c>docs/ribbon-design.md</c>, "Validation errors", numbered 1 to 28):
/// each test merges a file with one fault and expects <see cref="RibbonMergeResult.Errors"/> to say what is wrong, with the path of the entry. The expected text is
/// pinned to the id or value at fault and a word or two of the reason, so the wording can change without breaking a test. Also the schema check of generated and raw
/// fragments (<see cref="RibbonDiffValidator"/>, error 27): live, a schema-invalid diff imports as a silent success, so it must be caught before the import.
/// </summary>
[Trait("Feature", "ribbons")]
public sealed class RibbonDiffMergerValidationTests
{
    private const string Library = "tn_/scripts/tn_example.js";
    private const string Extend = "tn.tn_example.Form.Extend";

    private static RibbonButton Button(string id = Extend, string? after = SaveAndClose, string? group = null, int? sequence = null, RibbonCommand? command = null, string? type = null, IReadOnlyList<RibbonMenuItem>? items = null, RibbonLabel? label = null) => new()
    {
        Id = id, After = after, Group = group, Sequence = sequence, Type = type, Items = items, Label = label ?? Label("Extend"),
        Command = command ?? JavaScriptCommand("TnExample.extend", Library, Crm("PrimaryControl")),
    };

    private static RibbonDefinition Buttons(params RibbonButton[] buttons) => Definition(Form(buttons: buttons));

    private static RibbonCommand WithRules(IReadOnlyList<RibbonRule>? enable = null, IReadOnlyList<RibbonRule>? display = null) =>
        new() { Function = "TnExample.extend", Library = Library, Parameters = [Crm("PrimaryControl")], EnableRules = enable, DisplayRules = display };

    private static IReadOnlyList<RibbonValidationError> ErrorsOf(RibbonDefinition yaml, XElement? live = null, bool liveDiffApplied = false) => Merge(yaml, live, liveDiffApplied: liveDiffApplied).Errors;

    private static void AssertError(IReadOnlyList<RibbonValidationError> errors, string requirementNote, string pathContains, params string[] messageContains)
    {
        var matching = errors.Where(error => error.Path.Contains(pathContains, StringComparison.Ordinal)).ToList();
        Expect.True(matching.Count > 0, $"REQ-17 ({requirementNote}): expected an error whose path contains '{pathContains}'. Errors: <{Describe(errors)}>.");
        Expect.True(matching.Any(error => messageContains.All(part => error.Message.Contains(part, StringComparison.OrdinalIgnoreCase))),
            $"REQ-17 ({requirementNote}): expected the message to contain <{string.Join("> and <", messageContains)}>. Errors at that path: <{Describe(matching)}>.");
    }

    // REQ-17 error 1.
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Merge_ARibbonThatIsNotFormHomeGridOrSubGrid_IsRefused()
    {
        var yaml = Definition(new RibbonLocationDefinition { Ribbon = "forms", Hide = [Deactivate] });

        AssertError(ErrorsOf(yaml), "1 unknown ribbon", "ribbons", "forms");
    }

    // REQ-17 error 2.
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Merge_ARibbonListedTwice_IsRefused()
    {
        var yaml = Definition(Form(hide: [Deactivate]), Form(hide: [Delete]));

        AssertError(ErrorsOf(yaml), "2 duplicate ribbon", "ribbons", "form");
    }

    // REQ-17 error 3, with the example the design gives: "button Mscrm.Nonexistent not found on the form ribbon".
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Merge_AnAfterTargetThatDoesNotExist_IsRefusedNamingItAndTheRibbon()
    {
        var errors = ErrorsOf(Buttons(Button(after: "Mscrm.Nonexistent")));

        AssertError(errors, "3 after target", "after", "Mscrm.Nonexistent", "not found", "form");
        Expect.True(errors.Any(error => error.Path.Contains(Extend, StringComparison.Ordinal)), $"REQ-17: the path should name the button. Errors: <{Describe(errors)}>.");
    }

    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Merge_ABeforeTargetThatDoesNotExist_IsRefused()
    {
        var yaml = Buttons(new RibbonButton { Id = Extend, Before = "Mscrm.Nonexistent", Label = Label("Extend"), Command = JavaScriptCommand("TnExample.extend", Library) });

        AssertError(ErrorsOf(yaml), "3 before target", "before", "Mscrm.Nonexistent", "not found");
    }

    // REQ-17 error 4: exactly one of before / after / group.
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Merge_ANewButtonWithNoPlacement_IsRefused()
    {
        AssertError(ErrorsOf(Buttons(Button(after: null))), "4 no placement", Extend, "after", "before", "group");
    }

    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Merge_ANewButtonWithAfterAndGroup_IsRefused()
    {
        AssertError(ErrorsOf(Buttons(Button(after: SaveAndClose, group: SaveGroup))), "4 two placements", Extend, "after", "group");
    }

    // REQ-17 error 5.
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Merge_AGroupThatIsNotOnTheRibbon_IsRefused()
    {
        AssertError(ErrorsOf(Buttons(Button(after: null, group: "Mscrm.Form.tn_example.MainTab.Nonexistent", sequence: 5))), "5 group", "group", "Mscrm.Form.tn_example.MainTab.Nonexistent", "not found");
    }

    // REQ-17 error 6: no gap. The form's Save group (10) and Modern client group (11) leave no room between them.
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Merge_APlacementBetweenTwoAdjacentSequences_IsRefusedAskingForASequence()
    {
        var group = new RibbonGroup { Id = "tn.tn_example.Form.Extensions", Tab = MainTab, Title = Label("Extensions"), After = SaveGroup };

        var errors = ErrorsOf(Definition(Form(groups: [group])));

        AssertError(errors, "6 no gap", "tn.tn_example.Form.Extensions", "sequence");
    }

    // REQ-17 error 7.
    [Theory]
    [Trait("Requirement", "REQ-17")]
    [InlineData(0)]
    [InlineData(-5)]
    public void Merge_ASequenceThatIsNotPositive_IsRefused(int sequence)
    {
        AssertError(ErrorsOf(Buttons(Button(after: null, group: SaveGroup, sequence: sequence))), $"7 sequence {sequence}", "sequence", "positive");
    }

    // REQ-17 error 7 applies to a flyout's or split button's menu items as much as to a button: "`sequence` not positive".
    // Given a menu item with sequence 0 or -5, the merge reports an error at that item's `sequence`, saying it must be positive.
    // Code path: RibbonDiffBuilder.RibbonScope (the menu item branch of the button build, RibbonDiffBuilder.Scope.cs) must check item.Sequence as it checks a button's.
    [Theory]
    [Trait("Requirement", "REQ-17")]
    [InlineData("flyout", 0)]
    [InlineData("flyout", -5)]
    [InlineData("split", 0)]
    [InlineData("split", -5)]
    public void Merge_AMenuItemWithASequenceThatIsNotPositive_IsRefused(string type, int sequence)
    {
        const string itemId = "tn.tn_example.Form.Extend.One";
        var items = new[] { new RibbonMenuItem { Id = itemId, Label = Label("One"), Sequence = sequence, Command = Reference("Mscrm.SavePrimary") } };
        var menuButton = Button(after: null, group: SaveGroup, sequence: 55, type: type, items: items, command: Reference("Mscrm.SavePrimary"));

        var errors = ErrorsOf(Buttons(menuButton));

        AssertError(errors, $"7 {type} menu item sequence {sequence}", $"{itemId}].sequence", "positive");
    }

    // REQ-17 error 8.
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Merge_TheSameIdTwiceInOneFile_IsRefused()
    {
        var errors = ErrorsOf(Buttons(Button(), Button(after: Save)));

        AssertError(errors, "8 duplicate id", Extend, "duplicate");
    }

    // REQ-17 error 9: a new id that is already an element of the effective ribbon would silently override it.
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Merge_ANewIdThatCollidesWithAnEffectiveRibbonElement_IsRefused()
    {
        AssertError(ErrorsOf(Buttons(Button(id: SaveAndClose, after: Save))), "9 collision", SaveAndClose, "already");
    }

    // REQ-17 error 10.
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Merge_AHideTargetThatDoesNotExist_IsRefused()
    {
        AssertError(ErrorsOf(Definition(Form(hide: ["Mscrm.Form.tn_example.Nonexistent"]))), "10 hide target", "hide", "Mscrm.Form.tn_example.Nonexistent", "not found");
    }

    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Merge_AModifyTargetThatDoesNotExist_IsRefused()
    {
        var yaml = Definition(Form(modify: [new RibbonElementChange { Id = "Mscrm.Form.tn_example.Nonexistent", Label = Label("X") }]));

        AssertError(ErrorsOf(yaml), "10 modify target", "modify", "Mscrm.Form.tn_example.Nonexistent", "not found");
    }

    // REQ-17 error 11: a control this file defines is edited through its own `buttons:` entry.
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Merge_AModifyOfAControlTheSameFileDefines_IsRefusedPointingAtItsButtonsEntry()
    {
        var yaml = Definition(Form(buttons: [Button()], modify: [new RibbonElementChange { Id = Extend, Label = Label("X") }]));

        AssertError(ErrorsOf(yaml), "11 modify own control", Extend, "buttons");
    }

    // REQ-17 error 12.
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Merge_ACommandReferenceThatDoesNotExist_IsRefused()
    {
        AssertError(ErrorsOf(Buttons(Button(command: Reference("tn.nonexistent.Command")))), "12 command reference", Extend, "tn.nonexistent.Command", "not found");
    }

    // REQ-17 error 13.
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Merge_ARuleReferenceThatDoesNotExist_IsRefused()
    {
        var command = WithRules(enable: [new RibbonRule { Ref = "tn.nonexistent.Rule" }]);

        AssertError(ErrorsOf(Buttons(Button(command: command))), "13 rule reference", Extend, "tn.nonexistent.Rule", "not found");
    }

    // REQ-17 error 14: a rule sets exactly one of ref, a condition, or, xml.
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Merge_ARuleThatSetsARefAndACondition_IsRefused()
    {
        var command = WithRules(enable: [new RibbonRule { Ref = "Mscrm.CanWritePrimary", FormState = "Existing" }]);

        AssertError(ErrorsOf(Buttons(Button(command: command))), "14 two kinds", Extend, "one of");
    }

    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Merge_ARuleThatSetsNothing_IsRefused()
    {
        var command = WithRules(enable: [new RibbonRule()]);

        AssertError(ErrorsOf(Buttons(Button(command: command))), "14 none", Extend, "one of");
    }

    // REQ-17 error 15: `custom` belongs in an enable rule only.
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Merge_ACustomRuleInADisplayList_IsRefused()
    {
        var command = WithRules(display: [new RibbonRule { Custom = new RibbonCustomCondition { Function = "TnExample.canExtend", Library = Library } }]);

        AssertError(ErrorsOf(Buttons(Button(command: command))), "15 custom in display", Extend, "custom", "display");
    }

    // REQ-17 error 16.
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Merge_AnOrWithOneCondition_IsRefused()
    {
        var command = WithRules(enable: [new RibbonRule { Or = [new RibbonRuleCondition { FormState = "Existing" }] }]);

        AssertError(ErrorsOf(Buttons(Button(command: command))), "16 or with one", Extend, "or", "two");
    }

    // REQ-17 error 17.
    [Theory]
    [Trait("Requirement", "REQ-17")]
    [InlineData(0)]
    [InlineData(-1033)]
    public void Merge_ALabelLanguageCodeThatIsNotPositive_IsRefused(int languageCode)
    {
        var yaml = Buttons(Button(label: Labels((languageCode, "Extend"))));

        AssertError(ErrorsOf(yaml), $"17 language {languageCode}", Extend, "language");
    }

    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Merge_AnEmptyLabel_IsRefused()
    {
        AssertError(ErrorsOf(Buttons(Button(label: Labels((1033, ""))))), "17 empty label", Extend, "label", "empty");
    }

    // REQ-17 error 18: raw XML that is malformed, or whose root is the wrong element for its list.
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Merge_MalformedRawXml_IsRefused()
    {
        var yaml = new RibbonDefinition { Table = Table, Raw = new RibbonRawCustomizations { CustomActions = ["<CustomAction Id=\"x\">"] } };

        AssertError(ErrorsOf(yaml), "18 malformed raw", "raw", "xml");
    }

    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Merge_RawXmlWithTheWrongRootElementForItsList_IsRefused()
    {
        var yaml = new RibbonDefinition { Table = Table, Raw = new RibbonRawCustomizations { Commands = ["""<EnableRule Id="tn.tn_example.Raw" />"""] } };

        AssertError(ErrorsOf(yaml), "18 wrong root", "raw", "CommandDefinition");
    }

    // REQ-17 error 19.
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Merge_ACrmParameterThatIsNotInTheList_IsRefusedNamingIt()
    {
        var command = JavaScriptCommand("TnExample.extend", Library, Crm("PrimaryControlz"));

        AssertError(ErrorsOf(Buttons(Button(command: command))), "19 crm parameter", Extend, "PrimaryControlz");
    }

    // REQ-17 error 20.
    [Theory]
    [Trait("Requirement", "REQ-17")]
    [InlineData("TnExample..extend")]
    [InlineData("1Example.extend")]
    [InlineData("TnExample extend")]
    public void Merge_AFunctionThatIsNotAJavaScriptIdentifierPath_IsRefused(string function)
    {
        var command = JavaScriptCommand(function, Library, Crm("PrimaryControl"));

        AssertError(ErrorsOf(Buttons(Button(command: command))), $"20 function '{function}'", Extend, "function");
    }

    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Merge_AFunctionWithoutALibrary_IsRefused()
    {
        var command = new RibbonCommand { Function = "TnExample.extend" };

        AssertError(ErrorsOf(Buttons(Button(command: command))), "20 no library", Extend, "library");
    }

    // REQ-17 error 21.
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Merge_AFlyoutWithoutItems_IsRefused()
    {
        AssertError(ErrorsOf(Buttons(Button(after: null, group: SaveGroup, sequence: 55, type: "flyout", command: Reference("Mscrm.SavePrimary")))), "21 flyout, no items", Extend, "items");
    }

    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Merge_ItemsOnAPlainButton_AreRefused()
    {
        var items = new[] { new RibbonMenuItem { Id = "tn.tn_example.Form.Extend.One", Command = Reference("Mscrm.SavePrimary") } };

        AssertError(ErrorsOf(Buttons(Button(items: items))), "21 items on a button", Extend, "items");
    }

    // REQ-17 error 23 is in RibbonDiffMergerMappingTests (REQ-12). Error 24: a modify can't move a control to another ribbon, so a home-grid group is not a target for a form control.
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Merge_AModifyThatMovesAControlToAGroupOfAnotherRibbon_IsRefused()
    {
        var yaml = Definition(Form(modify: [new RibbonElementChange { Id = Assign, Group = "Mscrm.HomepageGrid.tn_example.MainTab.Management", Sequence = 5 }]));

        var errors = ErrorsOf(yaml);

        // Error 24 has its own message ("a modify moving a control to another ribbon"), so it can't be mistaken for error 5, "group not found on that ribbon".
        AssertError(errors, "24 move to another ribbon", Assign, "another ribbon", "Mscrm.HomepageGrid.tn_example.MainTab.Management");
        var moveError = errors.First(error => error.Path.Contains(Assign, StringComparison.Ordinal));
        Expect.True(!moveError.Message.Contains("not found", StringComparison.OrdinalIgnoreCase), $"REQ-17 (24): the message should say the move crosses to another ribbon, not that the group was 'not found' (that is error 5). Message: <{moveError.Message}>.");
    }

    // REQ-17: a control the table's own diff hides is absent from RetrieveEntityRibbon (hidden controls are not in the effective ribbon), so it can't be an anchor or a
    // modify target. The refusal says it is hidden and what to do, rather than the misleading "not found" (error 3 / error 10).
    // Code path: RibbonDiffBuilder.RibbonScope anchor resolution (after/before) and BuildModify must consult the live diff's hides before reporting "not found".
    [Theory]
    [Trait("Requirement", "REQ-17")]
    [InlineData("after")]
    [InlineData("before")]
    public void Merge_APlacementRelativeToAButtonTheTableHides_IsRefusedSayingItIsHidden(string anchorKey)
    {
        var button = new RibbonButton
        {
            Id = Extend,
            Label = Label("Extend"),
            After = anchorKey == "after" ? Deactivate : null,
            Before = anchorKey == "before" ? Deactivate : null,
            Command = JavaScriptCommand("TnExample.extend", Library, Crm("PrimaryControl")),
        };

        var errors = ErrorsOf(Buttons(button), LiveDiffBasic(), liveDiffApplied: true);

        AssertError(errors, $"3 {anchorKey} a hidden button", anchorKey, Deactivate, "hidden", "visible");
    }

    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Merge_AModifyOfAButtonTheTableHides_IsRefusedSayingItIsHidden()
    {
        var yaml = Definition(Form(modify: [new RibbonElementChange { Id = Deactivate, Label = Label("Close") }]));

        var errors = ErrorsOf(yaml, LiveDiffBasic(), liveDiffApplied: true);

        AssertError(errors, "10 modify of a hidden button", Deactivate, "hidden");
    }

    // REQ-17: a control this very file hides is as absent from the ribbon as one the live diff hides, so the same refusals apply within one file (error 3 / error 10).
    // A file that hides Assign and also modifies it would otherwise write a hide and an override that cancel each other.
    // Code path: RibbonDiffBuilder.RibbonScope.BuildModify and anchor resolution treat this file's own `hide:` entries (hiddenByThisFile) as hidden, as they treat the live diff's.
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Merge_AModifyOfAButtonTheSameFileHides_IsRefusedSayingItIsHidden()
    {
        var yaml = Definition(Form(hide: [Assign], modify: [new RibbonElementChange { Id = Assign, Label = Label("Allocate") }]));

        var errors = ErrorsOf(yaml);

        AssertError(errors, "10 modify of a button this file hides", Assign, "hidden");
    }

    [Theory]
    [Trait("Requirement", "REQ-17")]
    [InlineData("after")]
    [InlineData("before")]
    public void Merge_APlacementRelativeToAButtonTheSameFileHides_IsRefusedSayingItIsHidden(string anchorKey)
    {
        var button = new RibbonButton
        {
            Id = Extend,
            Label = Label("Extend"),
            After = anchorKey == "after" ? Save : null,
            Before = anchorKey == "before" ? Save : null,
            Command = JavaScriptCommand("TnExample.extend", Library, Crm("PrimaryControl")),
        };

        var errors = ErrorsOf(Definition(Form(buttons: [button], hide: [Save])));

        AssertError(errors, $"3 {anchorKey} a button this file hides", anchorKey, Save, "hidden");
    }

    // REQ-17: a group this file hides is as absent from the ribbon as a hidden control, so nothing can be placed into it: a new button whose `group:` is that group, or a
    // modify that moves a control into it, is refused saying the group is hidden (error 5: "not found" would hide the reason).
    // Code path: RibbonDiffBuilder.RibbonScope.Place (a control's container).
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Merge_ANewButtonInAGroupTheSameFileHides_IsRefusedSayingTheGroupIsHidden()
    {
        var yaml = Definition(Form(buttons: [Button(after: null, group: SaveGroup)], hide: [SaveGroup]));

        var errors = ErrorsOf(yaml);

        AssertError(errors, "5 a button in a group this file hides", "group", SaveGroup, "hidden");
    }

    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Merge_AModifyMovingAControlIntoAGroupTheSameFileHides_IsRefusedSayingTheGroupIsHidden()
    {
        var yaml = Definition(Form(hide: [SaveGroup], modify: [new RibbonElementChange { Id = Assign, Group = SaveGroup }]));

        var errors = ErrorsOf(yaml);

        AssertError(errors, "5 a move into a group this file hides", "group", SaveGroup, "hidden");
    }

    // REQ-17: the same for a group the table's live diff hides (and the file doesn't mention): the effective ribbon no longer has it, and the refusal says it is hidden rather than "not found".
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Merge_ANewButtonInAGroupTheTableHides_IsRefusedSayingTheGroupIsHidden()
    {
        var live = EmptyDiff();
        live.Element("CustomActions")!.Add(new XElement("HideCustomAction", new XAttribute("HideActionId", $"{SaveGroup}.Hide"), new XAttribute("Location", SaveGroup)));
        var yaml = Definition(Form(buttons: [Button(after: null, group: SaveGroup)]));

        var errors = Merge(yaml, live, effectives: AllEffectivesAfter(live)).Errors;

        AssertError(errors, "5 a button in a group the table hides", "group", SaveGroup, "hidden");
    }

    // REQ-17: placing a control after or before a control that sits in a group this file hides would put it into that hidden group, as `group:` would. The anchor itself
    // isn't hidden, so the refusal names the group it is in and says that group is hidden (error 3), for a new button and for a modify that moves a control alike.
    // Code path: RibbonDiffBuilder.RibbonScope.Place (after FindAnchor: the anchor's container against this file's hide entries).
    [Theory]
    [Trait("Requirement", "REQ-17")]
    [InlineData("after")]
    [InlineData("before")]
    public void Merge_ANewButtonPlacedAgainstAControlInAGroupTheSameFileHides_IsRefusedSayingTheGroupIsHidden(string anchorKey)
    {
        var button = new RibbonButton
        {
            Id = Extend,
            Label = Label("Extend"),
            After = anchorKey == "after" ? SaveAndClose : null,
            Before = anchorKey == "before" ? SaveAndClose : null,
            Command = JavaScriptCommand("TnExample.extend", Library, Crm("PrimaryControl")),
        };
        var yaml = Definition(Form(buttons: [button], hide: [SaveGroup]));

        var errors = ErrorsOf(yaml);

        AssertError(errors, $"3 {anchorKey} a control in a group this file hides", $"buttons[{Extend}].{anchorKey}", SaveGroup, "hidden");
    }

    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Merge_AModifyMovingAControlAfterAControlInAGroupTheSameFileHides_IsRefusedSayingTheGroupIsHidden()
    {
        var yaml = Definition(Form(hide: [SaveGroup], modify: [new RibbonElementChange { Id = Assign, After = SaveAndClose }]));

        var errors = ErrorsOf(yaml);

        AssertError(errors, "3 a move after a control in a group this file hides", $"modify[{Assign}].after", SaveGroup, "hidden");
    }

    // REQ-17: the same for a group the table's live diff hides, when the anchor is a control that diff added to that group: the effective ribbon has neither, but the live
    // diff says where the anchor was added, so the refusal names the hidden group rather than saying the anchor is "not found".
    // Code path: RibbonDiffBuilder.RibbonScope.AnchorNotFoundMessage (the live diff's location of the anchor, and its hides).
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Merge_ANewButtonPlacedAgainstAControlTheTableAddedToAGroupItHides_IsRefusedSayingTheGroupIsHidden()
    {
        const string Sample = "tn.tn_example.Form.InSave";
        var live = EmptyDiff();
        live.Element("CustomActions")!.Add(
            new XElement("CustomAction", new XAttribute("Id", $"{Sample}.CustomAction"), new XAttribute("Location", SaveControlsLocation), new XAttribute("Sequence", "70"),
                new XElement("CommandUIDefinition", new XElement("Button", new XAttribute("Id", Sample), new XAttribute("Command", "Mscrm.SavePrimary"), new XAttribute("Sequence", "70"),
                    new XAttribute("LabelText", "In save"), new XAttribute("TemplateAlias", "o2")))),
            new XElement("HideCustomAction", new XAttribute("HideActionId", $"{SaveGroup}.Hide"), new XAttribute("Location", SaveGroup)));
        var yaml = Definition(Form(buttons: [Button(after: Sample)]));

        var errors = Merge(yaml, live, effectives: AllEffectivesAfter(live)).Errors;

        AssertError(errors, "3 after a control in a group the table hides", $"buttons[{Extend}].after", SaveGroup, "hidden");
    }

    // REQ-17: "hidden" is said only of an id on the ribbon being built. The live diff's hides cover the whole table, so a form group or control it hides, named from the
    // home grid ribbon, gets the home grid's usual "not found" refusal (errors 3, 5 and 10), not one saying it is hidden: hidden or not, it was never on that ribbon.
    // Code path: RibbonDiffBuilder.RibbonScope.ContainerNotFoundMessage, AnchorNotFoundMessage and BuildModify (only an id of this ribbon is reported as hidden).
    [Theory]
    [Trait("Requirement", "REQ-17")]
    [InlineData("group")]
    [InlineData("after")]
    [InlineData("modify")]
    public void Merge_AHomeGridEntryNamingAFormIdTheTableHides_IsRefusedAsNotFoundOnTheHomeGridNotAsHidden(string entryKind)
    {
        const string HomeGridButton = "tn.tn_example.HomepageGrid.Extend";
        var live = EmptyDiff();
        live.Element("CustomActions")!.Add(
            new XElement("HideCustomAction", new XAttribute("HideActionId", $"{SaveGroup}.Hide"), new XAttribute("Location", SaveGroup)),
            new XElement("HideCustomAction", new XAttribute("HideActionId", $"{Deactivate}.Hide"), new XAttribute("Location", Deactivate)));
        var homeGrid = entryKind switch
        {
            "group" => new RibbonLocationDefinition { Ribbon = RibbonLocations.HomeGrid, Buttons = [Button(id: HomeGridButton, after: null, group: SaveGroup)] },
            "after" => new RibbonLocationDefinition { Ribbon = RibbonLocations.HomeGrid, Buttons = [Button(id: HomeGridButton, after: Deactivate)] },
            _ => new RibbonLocationDefinition { Ribbon = RibbonLocations.HomeGrid, Modify = [new RibbonElementChange { Id = Deactivate, Label = Label("Close") }] },
        };
        var (path, named) = entryKind switch
        {
            "group" => ($"ribbons[{RibbonLocations.HomeGrid}].buttons[{HomeGridButton}].group", SaveGroup),
            "after" => ($"ribbons[{RibbonLocations.HomeGrid}].buttons[{HomeGridButton}].after", Deactivate),
            _ => ($"ribbons[{RibbonLocations.HomeGrid}].modify[{Deactivate}]", Deactivate),
        };

        var errors = Merge(Definition(homeGrid), live, effectives: AllEffectivesAfter(live)).Errors;

        var atPath = errors.Where(error => error.Path.Contains(path, StringComparison.Ordinal)).ToList();
        Expect.True(atPath.Count > 0, $"REQ-17 ({entryKind}): the home grid entry naming {named} is refused. Errors: <{Describe(errors)}>.");
        Expect.True(atPath.All(error => error.Message.Contains(named, StringComparison.Ordinal) && error.Message.Contains("not found on the homeGrid ribbon", StringComparison.Ordinal)),
            $"REQ-17 ({entryKind}): the refusal says {named} isn't on the home grid ribbon. Errors at that path: <{Describe(atPath)}>.");
        Expect.True(atPath.All(error => !error.Message.Contains("hidden", StringComparison.OrdinalIgnoreCase)),
            $"REQ-17 ({entryKind}): and doesn't say it is hidden, since the hide is on the form ribbon. Errors at that path: <{Describe(atPath)}>.");
    }

    // REQ-17: the same for an anchor the live diff added to a form group it hides: named from the home grid ribbon, the group being hidden says nothing about the home grid
    // (the hide is on the form ribbon), so the refusal is the home grid's "not found" (error 3), not "is in group ..., which is hidden".
    // Code path: RibbonDiffBuilder.RibbonScope.AnchorNotFoundMessage (the anchor's group in the live diff is hidden only when that group is on this ribbon).
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Merge_AHomeGridButtonPlacedAgainstAControlTheTableAddedToAFormGroupItHides_IsRefusedAsNotFoundOnTheHomeGridNotAsHidden()
    {
        const string Sample = "tn.tn_example.Form.InSave";
        const string HomeGridButton = "tn.tn_example.HomepageGrid.Extend";
        var live = EmptyDiff();
        live.Element("CustomActions")!.Add(
            new XElement("CustomAction", new XAttribute("Id", $"{Sample}.CustomAction"), new XAttribute("Location", SaveControlsLocation), new XAttribute("Sequence", "70"),
                new XElement("CommandUIDefinition", new XElement("Button", new XAttribute("Id", Sample), new XAttribute("Command", "Mscrm.SavePrimary"), new XAttribute("Sequence", "70"),
                    new XAttribute("LabelText", "In save"), new XAttribute("TemplateAlias", "o2")))),
            new XElement("HideCustomAction", new XAttribute("HideActionId", $"{SaveGroup}.Hide"), new XAttribute("Location", SaveGroup)));
        var homeGrid = new RibbonLocationDefinition { Ribbon = RibbonLocations.HomeGrid, Buttons = [Button(id: HomeGridButton, after: Sample)] };
        var path = $"ribbons[{RibbonLocations.HomeGrid}].buttons[{HomeGridButton}].after";

        var errors = Merge(Definition(homeGrid), live, effectives: AllEffectivesAfter(live)).Errors;

        var atPath = errors.Where(error => error.Path.Contains(path, StringComparison.Ordinal)).ToList();
        Expect.True(atPath.Count > 0, $"REQ-17: the home grid button placed after {Sample} is refused. Errors: <{Describe(errors)}>.");
        Expect.True(atPath.All(error => error.Message.Contains(Sample, StringComparison.Ordinal) && error.Message.Contains("not found on the homeGrid ribbon", StringComparison.Ordinal)),
            $"REQ-17: the refusal says {Sample} isn't on the home grid ribbon. Errors at that path: <{Describe(atPath)}>.");
        Expect.True(atPath.All(error => !error.Message.Contains("hidden", StringComparison.OrdinalIgnoreCase)),
            $"REQ-17: and doesn't say its group is hidden, since that hide is on the form ribbon. Errors at that path: <{Describe(atPath)}>.");
    }

    // REQ-17: an entry placed after another entry of the file whose own placement failed can't be placed either, but the anchor is there (in the file, and for a modify
    // on the ribbon too), so "not found" would be wrong. The follow-on error says it depends on the anchor's failed placement, and the anchor's own error is still listed.
    // Code path: RibbonDiffBuilder.RibbonScope.Place (FindAnchor resolving an anchor that is another entry of the file, whose placement failed).
    [Theory]
    [Trait("Requirement", "REQ-17")]
    [InlineData("button")]
    [InlineData("modify")]
    public void Merge_AButtonPlacedAfterAnEntryWhosePlacementFailed_SaysItDependsOnThatEntryNotThatItIsNotFound(string anchorEntry)
    {
        const string Second = "tn.tn_example.Form.Second";
        var anchorId = anchorEntry == "button" ? Extend : Assign;
        var yaml = anchorEntry == "button"
            ? Definition(Form(buttons: [Button(id: Extend, after: "Mscrm.Nonexistent"), Button(id: Second, after: Extend)]))
            : Definition(Form(buttons: [Button(id: Second, after: Assign)], modify: [new RibbonElementChange { Id = Assign, After = "Mscrm.Nonexistent" }]));

        var errors = ErrorsOf(yaml);

        var anchorPath = anchorEntry == "button" ? $"buttons[{Extend}].after" : $"modify[{Assign}].after";
        AssertError(errors, $"3 the {anchorEntry} anchor's own error", anchorPath, "Mscrm.Nonexistent");
        var followOn = errors.Where(error => error.Path.Contains($"buttons[{Second}].after", StringComparison.Ordinal)).ToList();
        Expect.True(followOn.Count > 0, $"REQ-17 ({anchorEntry}): the button placed after {anchorId} can't be placed either. Errors: <{Describe(errors)}>.");
        Expect.True(followOn.All(error => error.Message.Contains(anchorId, StringComparison.Ordinal) && error.Message.Contains("its own error", StringComparison.Ordinal)),
            $"REQ-17 ({anchorEntry}): the follow-on error names {anchorId} and points at that entry's own error. Errors at that path: <{Describe(followOn)}>.");
        Expect.True(followOn.All(error => !error.Message.Contains("not found", StringComparison.OrdinalIgnoreCase)),
            $"REQ-17 ({anchorEntry}): and doesn't say {anchorId} is not found, since it is there. Errors at that path: <{Describe(followOn)}>.");
    }

    // REQ-17: "All are collected, and the import is refused with every reason listed."
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Merge_AFileWithSeveralFaults_ListsEveryOne()
    {
        var yaml = Definition(Form(buttons: [Button(after: "Mscrm.Nonexistent")], hide: ["Mscrm.Form.tn_example.Nonexistent"]));

        var errors = ErrorsOf(yaml);

        Expect.True(errors.Count >= 2, $"REQ-17: both the unknown anchor and the unknown hide target should be listed. Errors: <{Describe(errors)}>.");
        AssertError(errors, "collected: after", "after", "Mscrm.Nonexistent");
        AssertError(errors, "collected: hide", "hide", "Mscrm.Form.tn_example.Nonexistent");
    }

    // A valid file has no errors and no warnings. The positive counterpart of every test above.
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Merge_AValidFile_HasNoErrorsAndNoWarnings()
    {
        var result = Merge(Buttons(Button()));

        Expect.True(result.Errors.Count == 0 && result.Warnings.Count == 0, $"REQ-17: a valid button should merge cleanly. Errors: <{Describe(result.Errors)}>. Warnings: <{string.Join(" | ", result.Warnings)}>.");
    }

    // ---- Schema validation of generated and raw fragments (REQ-17 error 27, live finding) ----

    // Live: an XSD-invalid diff imports with succeeded="success" and changes nothing, so the schema failure has to be caught here. Here, a raw CustomAction with an unknown <Buttonz>.
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Merge_ARawFragmentThatFailsTheRibbonSchema_IsRefusedWithTheSchemaMessage()
    {
        const string raw = """<CustomAction Id="tn.tn_example.Form.Bad.CustomAction" Location="Mscrm.Form.tn_example.MainTab.Save.Controls._children" Sequence="85"><CommandUIDefinition><Buttonz Id="tn.tn_example.Form.Bad" Command="Mscrm.SavePrimary" Sequence="85" LabelText="Bad" TemplateAlias="o2" /></CommandUIDefinition></CustomAction>""";
        var yaml = new RibbonDefinition { Table = Table, Raw = new RibbonRawCustomizations { CustomActions = [raw] } };

        var errors = ErrorsOf(yaml);

        Expect.True(errors.Count > 0, "REQ-17: a raw fragment that fails the schema must be refused, because Dataverse would accept it and ignore it.");
        Expect.True(errors.Any(error => error.Message.Contains("Buttonz", StringComparison.Ordinal)), $"REQ-17: the schema message naming the unknown element should be shown. Errors: <{Describe(errors)}>.");
    }

    // The validator on its own: a diff Dataverse accepted is clean, a diff with an unknown element is reported with that element.
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Validate_ARealLiveDiff_HasNoMessages()
    {
        var messages = RibbonDiffValidator.Validate(LiveDiffFull());

        Expect.True(messages.Count == 0, $"REQ-17: a diff Dataverse stored should validate against RibbonEntityDiffXmlType. Messages: <{string.Join(" | ", messages.Select(message => message.ToString()))}>.");
    }

    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Validate_TheEmptyDiff_HasNoMessages()
    {
        var messages = RibbonDiffValidator.Validate(EmptyDiff());

        Expect.True(messages.Count == 0, $"REQ-17: the empty default diff is schema-valid. Messages: <{string.Join(" | ", messages.Select(message => message.ToString()))}>.");
    }

    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void Validate_ADiffWithAnUnknownElement_ReportsItByName()
    {
        var messages = RibbonDiffValidator.Validate(Xml("diff_invalid_schema.xml"));

        Expect.True(messages.Count > 0, "REQ-17: the diff with <Buttonz> must fail the schema.");
        Expect.True(messages.Any(message => message.ToString().Contains("Buttonz", StringComparison.Ordinal)), $"REQ-17: the message should name the unknown element. Messages: <{string.Join(" | ", messages.Select(message => message.ToString()))}>.");
    }
}
