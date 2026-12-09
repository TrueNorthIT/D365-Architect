using System.Xml.Linq;
using D365Architect.Services.Conversion;
using D365Architect.Services.Conversion.Models;
using D365Architect.Tests.TestSupport;
using Xunit;
using static D365Architect.Tests.TestSupport.RibbonFixtures;

namespace D365Architect.Tests.Services.Conversion;

/// <summary>
/// <see cref="RibbonExportService"/> over <see cref="FakeRibbonSolutionGateway"/>: which containers export treats as groups, so that a control added to one is written
/// with <c>group:</c> (<c>docs/ribbon-design.md</c>, "Export"). A container is a group when the table's effective ribbons have a group whose <c>Controls</c> is that
/// container, or when it is a group the diff itself adds as a structured entry; its id's shape doesn't count. Whatever export writes must build back to the same
/// diff (REQ-2 + REQ-16) and rebuild it in an environment that doesn't have it yet (REQ-2).
/// </summary>
[Trait("Feature", "ribbons")]
public sealed class RibbonExportServiceTests
{
    private static XElement DiffOf(params XElement[] customActions)
    {
        var diff = EmptyDiff();
        diff.Element("CustomActions")!.Add(customActions);
        return diff;
    }

    private static XElement ButtonIn(string id, string location, int sequence, string command) =>
        new("CustomAction", new XAttribute("Id", $"{id}.CustomAction"), new XAttribute("Location", location), new XAttribute("Sequence", sequence),
            new XElement("CommandUIDefinition", new XElement("Button", new XAttribute("Id", id), new XAttribute("Command", command), new XAttribute("Sequence", sequence),
                new XAttribute("LabelText", id[(id.LastIndexOf('.') + 1)..]), new XAttribute("TemplateAlias", "o2"))));

    /// <summary>The effective ribbon of each location after applying each diff in turn to the fixture: other layers first, then the table's own diff.</summary>
    private static IReadOnlyDictionary<string, EffectiveRibbon> EffectivesWith(params XElement[] layers) =>
        RibbonLocations.Names.ToDictionary(location => location, location => EffectiveRibbonParser.Parse(
            layers.Aggregate(Text(EffectiveFileName(location)), (effectiveXml, layer) => ApplyDiff(effectiveXml, layer)), location));

    /// <summary>Exports <paramref name="live"/> as the table's diff, with <paramref name="effectives"/> as what <c>RetrieveEntityRibbon</c> returns for it.</summary>
    private static async Task<RibbonDefinition> Export(XElement live, IReadOnlyDictionary<string, EffectiveRibbon> effectives)
    {
        var gateway = new FakeRibbonSolutionGateway { LiveDiff = live, Effective = location => effectives[location] };
        var exported = await new RibbonExportService(gateway, new RibbonDiffReader()).ExportAsync(EnvironmentUrl, "token", Table, CancellationToken.None);
        return exported ?? throw Failure("expected the diff to export to a file.");
    }

    private static RibbonButton? ExportedButton(RibbonDefinition exported, string id) =>
        exported.Ribbons?.SelectMany(ribbon => ribbon.Buttons ?? []).FirstOrDefault(button => button.Id == id);

    private static string DescribePlan(RibbonMergeResult result) => string.Join(" | ", result.Plan.Select(item => $"{item.Action} {item.Identity}"));

    /// <summary>REQ-2 + REQ-16: merging the export back into the diff it came from changes nothing.</summary>
    private static void ExpectMergingBackChangesNothing(RibbonDefinition exported, XElement live, IReadOnlyDictionary<string, EffectiveRibbon> effectives, string requirement)
    {
        var result = Merge(exported, live, effectives: effectives);
        Expect.True(result.Errors.Count == 0, $"{requirement}: the export merges back into its own diff without errors. Errors: <{Describe(result.Errors)}>. Exported: <{RibbonYamlSerializer.ToYaml(exported)}>.");
        Expect.True(!result.HasChanges && result.Plan.Count == 0, $"{requirement}: and changes nothing. Plan: <{DescribePlan(result)}>.");
    }

    /// <summary>
    /// REQ-2: importing the export into an environment without the table's diff rebuilds each of the diff's custom actions, or those of
    /// <paramref name="customActionIds"/> when given (a modify of a platform control carries only the attributes the model has, so a diff
    /// with one isn't rebuilt byte for byte; see docs/ribbon-design.md, "Export and round-trip").
    /// </summary>
    private static void ExpectRebuiltFromAnEmptyDiff(RibbonDefinition exported, XElement live, IReadOnlyDictionary<string, EffectiveRibbon> effectives, string requirement, params string[] customActionIds)
    {
        var result = Merge(exported, EmptyDiff(), effectives: effectives);
        Expect.True(result.Errors.Count == 0, $"{requirement}: the export imports into an empty diff without errors. Errors: <{Describe(result.Errors)}>. Exported: <{RibbonYamlSerializer.ToYaml(exported)}>.");
        var rebuilt = CustomActions(result.MergedDiff);
        var missing = CustomActions(live)
            .Where(original => customActionIds.Length == 0 || customActionIds.Contains(AttributeOf(original, "Id")))
            .Where(original => !rebuilt.Any(candidate => Equivalent(candidate, original)))
            .Select(original => AttributeOf(original, "Id"))
            .ToList();
        Expect.True(missing.Count == 0, $"{requirement}: every custom action of the diff is rebuilt. Missing or different: <{string.Join(", ", missing)}>. Rebuilt: <{DescribeCustomActions(result.MergedDiff)}>.");
    }

    // REQ-2: the effective ribbons only say which containers are groups, so a diff that adds no control to a container (here only a hide) is exported without them:
    // RetrieveEntityRibbon is slow, and export makes no call to it for such a diff.
    // Code path: RibbonExportService.ToDefinitionAsync (RibbonDiffReader.AddsControlsToAContainer decides whether the effective ribbons are read).
    [Fact]
    [Trait("Requirement", "REQ-2")]
    public async Task Export_AHideOnlyDiff_ReadsNoEffectiveRibbon()
    {
        var live = DiffOf(new XElement("HideCustomAction", new XAttribute("HideActionId", $"{Deactivate}.Hide"), new XAttribute("Location", Deactivate)));
        var gateway = new FakeRibbonSolutionGateway { LiveDiff = live };

        var exported = await new RibbonExportService(gateway, new RibbonDiffReader()).ExportAsync(EnvironmentUrl, "token", Table, CancellationToken.None);

        Expect.True(exported is not null, "REQ-2: the hide is exported.");
        Expect.Empty(gateway.EffectiveCalls, $"REQ-2: no effective ribbon is read for a diff that adds no control to a container. Calls: <{string.Join(", ", gateway.EffectiveCalls)}>.");
    }

    // REQ-2: a menu container whose id has the shape of a platform group's (two parts after the table) is still a menu, not a group: here a flyout another layer adds,
    // whose menu's Controls id is "Mscrm.Form.tn_example.MainTab.Flows.Controls". A button the table's diff adds to that menu can't be placed with `group:` (import only
    // places into groups), so it stays in raw, and the export still round-trips.
    // Code path: RibbonDiffReading.ReadCustomAction (which containers are groups) via RibbonExportService.
    [Fact]
    [Trait("Requirement", "REQ-2")]
    public async Task Export_AButtonInAMenuWhoseIdLooksLikeAGroup_StaysInRawAndRoundTrips()
    {
        const string Flyout = "Mscrm.Form.tn_example.MainTab.Flows";
        const string FlowItem = "tn.tn_example.Form.FlowItem";
        var otherLayer = DiffOf(new XElement("CustomAction", new XAttribute("Id", "other.Flows.CustomAction"), new XAttribute("Location", SaveControlsLocation), new XAttribute("Sequence", "90"),
            new XElement("CommandUIDefinition", new XElement("FlyoutAnchor", new XAttribute("Id", Flyout), new XAttribute("Sequence", "90"), new XAttribute("LabelText", "Flows"),
                new XAttribute("TemplateAlias", "o1"), new XAttribute("PopulateDynamically", "false"),
                new XElement("Menu", new XAttribute("Id", $"{Flyout}.Menu"),
                    new XElement("MenuSection", new XAttribute("Id", $"{Flyout}.MenuSection"), new XAttribute("Sequence", "10"), new XAttribute("DisplayMode", "Menu16"),
                        new XElement("Controls", new XAttribute("Id", $"{Flyout}.Controls"))))))));
        var live = DiffOf(ButtonIn(FlowItem, $"{Flyout}.Controls._children", 10, "Mscrm.SavePrimary"));

        var exported = await Export(live, EffectivesWith(otherLayer, live));

        Expect.True(ExportedButton(exported, FlowItem) is null, $"REQ-2: a button in a menu is not exported as a button in a group. Exported: <{RibbonYamlSerializer.ToYaml(exported)}>.");
        Expect.True((exported.Raw?.CustomActions ?? []).Any(action => action.Contains(FlowItem, StringComparison.Ordinal)), $"REQ-2: it is kept in raw. Exported: <{RibbonYamlSerializer.ToYaml(exported)}>.");
        ExpectMergingBackChangesNothing(exported, live, EffectivesWith(otherLayer, live), "REQ-2");
        ExpectRebuiltFromAnEmptyDiff(exported, live, EffectivesWith(otherLayer), "REQ-2");
    }

    // REQ-2: a real platform group whose id doesn't have the usual shape (live: Mscrm.SubGrid.account.FolderTracking, one part after the table) is a group all the same:
    // a button the table's diff adds to it is exported with `group:`, and round-trips.
    // Code path: RibbonDiffReading.ReadCustomAction (which containers are groups) via RibbonExportService.
    [Fact]
    [Trait("Requirement", "REQ-2")]
    public async Task Export_AButtonInAPlatformGroupWithAnUnusualId_IsExportedWithItsGroupAndRoundTrips()
    {
        const string FolderTracking = "Mscrm.SubGrid.tn_example.FolderTracking";
        const string Track = "tn.tn_example.SubGrid.Track";
        var platformGroup = DiffOf(new XElement("CustomAction", new XAttribute("Id", "platform.FolderTracking.CustomAction"), new XAttribute("Location", "Mscrm.SubGrid.tn_example.MainTab.Groups._children"), new XAttribute("Sequence", "20"),
            new XElement("CommandUIDefinition", new XElement("Group", new XAttribute("Id", FolderTracking), new XAttribute("Command", "Mscrm.Enabled"), new XAttribute("Sequence", "20"),
                new XAttribute("Title", "Folder tracking"), new XAttribute("Template", "Mscrm.Templates.Flexible2"),
                new XElement("Controls", new XAttribute("Id", $"{FolderTracking}.Controls"))))));
        var live = DiffOf(ButtonIn(Track, $"{FolderTracking}.Controls._children", 10, "Mscrm.NewRecordFromGrid"));

        var exported = await Export(live, EffectivesWith(platformGroup, live));

        var button = ExportedButton(exported, Track);
        Expect.True(button is not null, $"REQ-2: a button in a platform group is exported as a structured button. Exported: <{RibbonYamlSerializer.ToYaml(exported)}>.");
        Expect.Equal(FolderTracking, button!.Group, "REQ-2: placed by its group.");
        ExpectMergingBackChangesNothing(exported, live, EffectivesWith(platformGroup, live), "REQ-2");
        ExpectRebuiltFromAnEmptyDiff(exported, live, EffectivesWith(platformGroup), "REQ-2");
    }

    // REQ-2: a group the diff adds whose controls are inline can't be structured, so it is kept in raw; a button the diff adds to that group separately must then not be
    // written with `group:` either, since an import can only place into a group the file adds as a structured entry or the ribbon already has. Imported into an empty diff,
    // the export rebuilds the group and the button.
    // Code path: RibbonDiffReading (the groups a control can be placed into) via RibbonExportService.
    [Fact]
    [Trait("Requirement", "REQ-2")]
    public async Task Export_AButtonInACustomGroupKeptInRaw_ImportsIntoAnEmptyDiff()
    {
        const string InSampleGroup = "tn.tn_example.Form.InSampleGroup";
        var live = LiveDiffFull();
        live.Element("CustomActions")!.Add(ButtonIn(InSampleGroup, "tn.tn_example.Form.SampleGroup.Controls._children", 40, "Mscrm.SavePrimary"));

        var exported = await Export(live, EffectivesWith(live));

        Expect.True(ExportedButton(exported, InSampleGroup)?.Group is null, $"REQ-2: a button in a group kept in raw is not written with group:. Exported: <{RibbonYamlSerializer.ToYaml(exported)}>.");
        ExpectMergingBackChangesNothing(exported, live, EffectivesWith(live), "REQ-2");
        ExpectRebuiltFromAnEmptyDiff(exported, live, EffectivesWith(), "REQ-2", "tn.tn_example.Form.SampleGroup.CustomAction", $"{InSampleGroup}.CustomAction");
    }
}
