using D365Architect.Services.Conversion;
using D365Architect.Services.Conversion.Models;
using D365Architect.Tests.TestSupport;
using Xunit;
using static D365Architect.Tests.TestSupport.RibbonFixtures;

namespace D365Architect.Tests.Services.Conversion;

/// <summary>
/// REQ-1 "<c>ribbon list</c> reads the effective ribbon" and the anchors every placement needs (<c>docs/ribbon-design.md</c>, "Effective ribbon"):
/// <see cref="EffectiveRibbonParser"/> over the real <c>RetrieveEntityRibbon</c> output of the fictional table tn_example (<c>Fixtures/Ribbon/effective_*.xml</c>, trimmed):
/// the compressed answer (<c>RibbonXml.xml</c> in a ZIP), the tab/group/control tree with sequences, controls found by id, and which controls use a command.
/// </summary>
[Trait("Feature", "ribbons")]
public sealed class EffectiveRibbonParserTests
{
    // ---- Decompress ----

    // Live: the ZIP has entries RibbonXml.xml (no leading slash) and [Content_Types].xml.
    [Fact]
    [Trait("Requirement", "REQ-1")]
    public void Decompress_TheZipRetrieveEntityRibbonReturns_GivesTheRibbonXml()
    {
        var xml = EffectiveRibbonParser.Decompress(CompressedRibbon(RibbonLocations.Form));

        Expect.True(xml.Contains("<RibbonDefinitions", StringComparison.Ordinal), "REQ-1: the decompressed text should be the RibbonDefinitions document.");
        Expect.True(xml.Contains("Mscrm.Form.tn_example.MainTab", StringComparison.Ordinal), "REQ-1: and hold the form's tab.");
    }

    // Learn names the part "/RibbonXml.xml" with a leading slash; live it has none. Both are read.
    [Fact]
    [Trait("Requirement", "REQ-1")]
    public void Decompress_ThePartNamedWithALeadingSlash_IsReadToo()
    {
        var xml = EffectiveRibbonParser.Decompress(CompressedRibbon(RibbonLocations.Form, partName: "/RibbonXml.xml"));

        Expect.True(xml.Contains("<RibbonDefinitions", StringComparison.Ordinal), "REQ-1: a leading slash on the part name shouldn't matter.");
    }

    [Fact]
    [Trait("Requirement", "REQ-1")]
    public void Decompress_AZipWithoutTheRibbonPart_ThrowsInvalidData()
    {
        var zip = Zip(("Other.xml", "<x />"));

        Assert.Throws<InvalidDataException>(() => EffectiveRibbonParser.Decompress(zip));
    }

    // ---- Parse: the form ribbon ----

    [Fact]
    [Trait("Requirement", "REQ-1")]
    public void Parse_TheFormRibbon_HasItsLocationAndTabsContainer()
    {
        var ribbon = Effective(RibbonLocations.Form);

        Expect.Equal("form", ribbon.Location, "REQ-1: the location the ribbon was read for.");
        Expect.Equal("Mscrm.Tabs", ribbon.TabsContainerId ?? "<null>", "REQ-1: form tabs sit in Mscrm.Tabs.");
        Expect.True(ribbon.Tabs.Any(tab => tab.Id == MainTab), $"REQ-1: the form's main tab should be listed. Tabs: <{string.Join(", ", ribbon.Tabs.Select(tab => tab.Id))}>.");
    }

    // Real data: groups Save 10, ModernClient 11, Management 20, Collaborate 40, listed by sequence.
    [Fact]
    [Trait("Requirement", "REQ-1")]
    public void Parse_TheMainTab_ListsItsGroupsWithTheirSequencesAndContainerIds()
    {
        var tab = Effective(RibbonLocations.Form).Tabs.Single(tab => tab.Id == MainTab);

        Expect.Equal(10, tab.Sequence ?? -1, "REQ-1: the tab's sequence.");
        Expect.Equal(MainTab + ".Groups", tab.GroupsId ?? "<null>", "REQ-1: the container new groups are added to.");
        Expect.Equal(MainTab + ".Scaling", tab.ScalingId ?? "<null>", "REQ-12: the container a new group's MaxSize and Scale go to.");
        Expect.Sequence(
            ["Mscrm.Form.tn_example.MainTab.Save=10", "Mscrm.Form.tn_example.MainTab.ModernClient=11", "Mscrm.Form.tn_example.MainTab.Management=20", "Mscrm.Form.tn_example.MainTab.Collaborate=40"],
            tab.Groups.Select(group => $"{group.Id}={group.Sequence}").ToList(),
            "REQ-1: the groups, in order, with their sequences.");
    }

    [Fact]
    [Trait("Requirement", "REQ-1")]
    public void Parse_TheSaveGroup_ListsItsControlsInSequenceOrderWithTheirCommands()
    {
        var group = Effective(RibbonLocations.Form).FindGroup(SaveGroup)!.Value.Group;

        Expect.Equal(SaveGroup + ".Controls", group.ControlsId ?? "<null>", "REQ-4: the container a new control is added to is the group's Controls.");
        Expect.Sequence([10, 20, 30, 40, 45, 45, 50, 60, 70, 80], group.Controls.Select(control => control.Sequence ?? -1).ToList(), "REQ-1: the Save group's controls with their real sequences.");
        var saveAndClose = group.Controls.Single(control => control.Id == SaveAndClose);
        Expect.Equal("Mscrm.SaveAndClosePrimary", saveAndClose.Command ?? "<null>", "REQ-1: the control's command id.");
        Expect.Equal("Button", saveAndClose.ElementName, "REQ-1: the element kind.");
        Expect.Equal("$Resources:Ribbon.Form.MainTab.Save.SaveAndClose", saveAndClose.Label ?? "<null>", "REQ-1: the label as given, a $Resources: token.");
        Expect.Equal("o1", saveAndClose.TemplateAlias ?? "<null>", "REQ-4: the template alias.");
    }

    [Fact]
    [Trait("Requirement", "REQ-1")]
    public void Parse_AFlyoutAndItsMenuItems_AreOneControlWithMenuItems()
    {
        var found = Effective(RibbonLocations.Form).FindControl("Mscrm.Form.tn_example.AddConnection");

        Expect.True(found is not null, "REQ-1: the split button should be found.");
        var control = found!.Value.Control;
        Expect.True(control.MenuItems.Any(item => item.Id == "Mscrm.Form.tn_example.AddConnectionNew"), $"REQ-1: the menu items belong to the control. Items: <{string.Join(", ", control.MenuItems.Select(item => item.Id))}>.");
    }

    // ---- Find ----

    [Fact]
    [Trait("Requirement", "REQ-3")]
    public void FindControl_ByIdOfAControlInAnotherGroup_ReturnsItWithItsGroupAndTab()
    {
        var found = Effective(RibbonLocations.Form).FindControl(Assign);

        Expect.True(found is not null, "REQ-3: Assign should be found anywhere on the ribbon.");
        Expect.Equal(Assign, found!.Value.Control.Id, "REQ-3: the control.");
        Expect.Equal("Mscrm.Form.tn_example.MainTab.Collaborate", found.Value.Group.Id, "REQ-3: the group that holds it.");
        Expect.Equal(MainTab, found.Value.Tab.Id, "REQ-3: and the tab.");
        Expect.Equal(33, found.Value.Control.Sequence ?? -1, "REQ-3: its sequence.");
    }

    [Fact]
    [Trait("Requirement", "REQ-3")]
    public void FindControl_AMenuItem_IsFoundToo()
    {
        var found = Effective(RibbonLocations.Form).FindControl("Mscrm.Form.tn_example.AddConnectionNew");

        Expect.True(found is not null, "REQ-3: an item inside a flyout or split button can be an anchor too.");
    }

    [Fact]
    [Trait("Requirement", "REQ-17")]
    public void FindControl_AnIdThatIsNotOnTheRibbon_IsNull()
    {
        Expect.True(Effective(RibbonLocations.Form).FindControl("Mscrm.Nonexistent") is null, "REQ-17: an unknown control is null, which becomes 'not found'.");
    }

    [Fact]
    [Trait("Requirement", "REQ-4")]
    public void FindGroup_ByGroupId_ReturnsTheGroupAndItsTab()
    {
        var found = Effective(RibbonLocations.Form).FindGroup("Mscrm.Form.tn_example.MainTab.Collaborate");

        Expect.True(found is not null, "REQ-4: a group can be named for placement.");
        Expect.Equal(MainTab, found!.Value.Tab.Id, "REQ-4: with its tab.");
        Expect.True(Effective(RibbonLocations.Form).FindGroup("Mscrm.Nonexistent") is null, "REQ-17: an unknown group is null.");
    }

    // Decision 3: overriding a command other controls share must list them. Real data: Mscrm.AddConnectionForm is used by the split button and its menu item.
    [Fact]
    [Trait("Requirement", "REQ-9")]
    public void ControlsUsingCommand_ASharedCommand_ListsEveryControlThatUsesIt()
    {
        var users = Effective(RibbonLocations.Form).ControlsUsingCommand("Mscrm.AddConnectionForm");

        Expect.Sequence(
            ["Mscrm.Form.tn_example.AddConnection", "Mscrm.Form.tn_example.AddConnectionNew"],
            users.Select(control => control.Id).OrderBy(id => id, StringComparer.Ordinal).ToList(),
            "REQ-9: the split button and its menu item both use Mscrm.AddConnectionForm.");
    }

    [Fact]
    [Trait("Requirement", "REQ-9")]
    public void ControlsUsingCommand_ACommandNoControlUses_IsEmpty()
    {
        Expect.Empty(Effective(RibbonLocations.Form).ControlsUsingCommand("tn.nothing.Command"), "REQ-9: a command no control uses lists nothing.");
    }

    // ---- Commands and rules ----

    // Live: the effective ribbon includes commands and rules, so references to existing ones resolve against it.
    [Fact]
    [Trait("Requirement", "REQ-6")]
    public void Parse_TheCommandAndRuleIds_AreAvailableForReferences()
    {
        var ribbon = Effective(RibbonLocations.Form);

        Expect.True(ribbon.CommandIds.Contains("Mscrm.SavePrimary"), "REQ-9: an existing command id resolves.");
        Expect.True(ribbon.EnableRuleIds.Contains("Mscrm.CanWritePrimary") || ribbon.EnableRuleIds.Count > 0, "REQ-6: the enable rule ids are listed.");
        Expect.True(ribbon.DisplayRuleIds.Count > 0, "REQ-6: the display rule ids are listed.");
        Expect.True(!ribbon.CommandIds.Contains("tn.nothing.Command"), "an unknown id doesn't resolve.");
    }

    // ---- The other ribbons ----

    // Live: the home grid's tab is in the same Tabs container, with its own ids.
    [Fact]
    [Trait("Requirement", "REQ-1")]
    public void Parse_TheHomeGridRibbon_HasItsOwnTab()
    {
        var ribbon = Effective(RibbonLocations.HomeGrid);

        Expect.Equal("homeGrid", ribbon.Location, "REQ-1: the location.");
        Expect.Equal("Mscrm.Tabs", ribbon.TabsContainerId ?? "<null>", "REQ-1: home grid tabs sit in Mscrm.Tabs too.");
        Expect.True(ribbon.Tabs.Any(tab => tab.Id == "Mscrm.HomepageGrid.tn_example.MainTab"), $"REQ-1: the grid's main tab. Tabs: <{string.Join(", ", ribbon.Tabs.Select(tab => tab.Id))}>.");
    }

    // Live: the subgrid ribbon has no Mscrm.Tabs entry: its tab sits in a ContextualGroup, so there is no tabs container.
    [Fact]
    [Trait("Requirement", "REQ-1")]
    public void Parse_TheSubGridRibbon_HasItsTabInAContextualGroupAndNoTabsContainer()
    {
        var ribbon = Effective(RibbonLocations.SubGrid);

        Expect.Equal("subGrid", ribbon.Location, "REQ-1: the location.");
        Expect.True(ribbon.TabsContainerId is null, $"REQ-1: the subgrid ribbon has no Mscrm.Tabs container. Actual: <{ribbon.TabsContainerId}>.");
        Expect.True(ribbon.Tabs.Any(tab => tab.Id == "Mscrm.SubGrid.tn_example.MainTab"), $"REQ-1: the subgrid's tab is still listed. Tabs: <{string.Join(", ", ribbon.Tabs.Select(tab => tab.Id))}>.");
    }

    // The effective ribbon with the live diff applied shows the moved control where it now is (live: hidden originals are absent).
    [Fact]
    [Trait("Requirement", "REQ-3")]
    public void Parse_TheRibbonAfterTheLiveDiff_HasTheMovedControlInItsNewGroup()
    {
        var ribbon = Effective(RibbonLocations.Form, liveDiffApplied: true);

        var found = ribbon.FindControl(Delete);
        Expect.True(found is not null, "REQ-3: the moved Delete exists in the effective ribbon.");
        Expect.Equal(SaveGroup, found!.Value.Group.Id, "REQ-3: in the Save group where the live diff moved it.");
        Expect.Equal(25, found.Value.Control.Sequence ?? -1, "REQ-3: at sequence 25.");
        Expect.True(ribbon.FindControl(Deactivate) is null, "REQ-8: a control the live diff hides is absent from the effective ribbon.");
    }

    [Fact]
    [Trait("Requirement", "REQ-1")]
    public void Parse_ThroughDecompress_GivesTheSameRibbonAsParsingTheText()
    {
        var viaZip = EffectiveRibbonParser.Parse(EffectiveRibbonParser.Decompress(CompressedRibbon(RibbonLocations.Form)), RibbonLocations.Form);

        Expect.Equal(Effective(RibbonLocations.Form).CommandIds.Count, viaZip.CommandIds.Count, "REQ-1: reading through the ZIP gives the same commands as reading the XML directly.");
    }
}
