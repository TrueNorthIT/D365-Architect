using System.Xml.Linq;

namespace D365Architect.Services.Conversion;

/// <summary>
/// One of a table's ribbons as the platform renders it (the output of
/// <c>RetrieveEntityRibbon</c>, after every layer and customisation is applied), read
/// into tabs, groups and controls. Used by <c>ribbon list</c>, and by import to find
/// anchors, groups, sibling sequences and the controls a command is shared with.
/// Custom <c>$LocLabels:</c> labels are not resolved in this XML (prior-art observation,
/// unverified on Learn), so labels are carried as found.
/// </summary>
/// <param name="Location">The ribbon: "form", "homeGrid" or "subGrid".</param>
/// <param name="TabsContainerId">The <c>Id</c> of the <c>&lt;Tabs&gt;</c> element new tabs are added to (as "&lt;id&gt;._children"); null when this ribbon has none (e.g. a subgrid's contextual tabs).</param>
/// <param name="Tabs">Every tab, in document order.</param>
/// <param name="CommandIds">Every <c>CommandDefinition</c> id the ribbon has.</param>
/// <param name="EnableRuleIds">Every <c>EnableRule</c> id defined in its rule definitions.</param>
/// <param name="DisplayRuleIds">Every <c>DisplayRule</c> id defined in its rule definitions.</param>
/// <param name="Source">The whole document, for copying an element verbatim (see <see cref="RibbonDiffMerger"/>).</param>
public sealed record EffectiveRibbon(
    string Location,
    string? TabsContainerId,
    IReadOnlyList<EffectiveRibbonTab> Tabs,
    IReadOnlySet<string> CommandIds,
    IReadOnlySet<string> EnableRuleIds,
    IReadOnlySet<string> DisplayRuleIds,
    XElement Source)
{
    /// <summary>The control with this id (case-sensitive, as ribbon ids are), with its group and tab, or null. Menu items are found too; their group is the flyout's group.</summary>
    public (EffectiveRibbonControl Control, EffectiveRibbonGroup Group, EffectiveRibbonTab Tab)? FindControl(string controlId) => throw new NotImplementedException();

    /// <summary>The group with this id and its tab, or null.</summary>
    public (EffectiveRibbonGroup Group, EffectiveRibbonTab Tab)? FindGroup(string groupId) => throw new NotImplementedException();

    /// <summary>Every control (menu items included) whose <c>Command</c> is <paramref name="commandId"/>, in document order.</summary>
    public IReadOnlyList<EffectiveRibbonControl> ControlsUsingCommand(string commandId) => throw new NotImplementedException();
}

/// <param name="ScalingId">The tab's <c>&lt;Scaling&gt;</c> id (MaxSize entries are added at "&lt;id&gt;._children").</param>
/// <param name="MaxSizeSequences">The <c>Sequence</c> of each <c>&lt;MaxSize&gt;</c> in the tab's scaling, in document order.</param>
/// <param name="ScaleSequences">The <c>Sequence</c> of each <c>&lt;Scale&gt;</c>, in document order.</param>
public sealed record EffectiveRibbonTab(string Id, string? Title, int? Sequence, string? GroupsId, string? ScalingId, IReadOnlyList<int> MaxSizeSequences, IReadOnlyList<int> ScaleSequences, IReadOnlyList<EffectiveRibbonGroup> Groups);

/// <param name="ControlsId">The group's <c>&lt;Controls&gt;</c> id (controls are added at "&lt;id&gt;._children").</param>
public sealed record EffectiveRibbonGroup(string Id, string? Title, int? Sequence, string? Template, string? ControlsId, IReadOnlyList<EffectiveRibbonControl> Controls);

/// <param name="ElementName">The XML element name: Button, FlyoutAnchor, SplitButton, ...</param>
/// <param name="Label">The <c>LabelText</c> as found (a literal, a <c>$LocLabels:</c> or <c>$Resources:</c> token).</param>
/// <param name="MenuItems">A flyout or split button's menu controls, in document order; empty otherwise.</param>
/// <param name="Element">The control's own element, to copy for a modify.</param>
public sealed record EffectiveRibbonControl(string Id, string ElementName, string? Label, int? Sequence, string? Command, string? TemplateAlias, IReadOnlyList<EffectiveRibbonControl> MenuItems, XElement Element);

/// <summary>
/// Turns <c>RetrieveEntityRibbon</c>'s <c>CompressedEntityXml</c> into an
/// <see cref="EffectiveRibbon"/>. Pure: bytes or XML in, model out.
/// </summary>
public static class EffectiveRibbonParser
{
    /// <summary>
    /// Decompresses <c>CompressedEntityXml</c> (already base64-decoded). Learn's sample opens it
    /// as a ZIP package and reads the part "/RibbonXml.xml"
    /// (https://learn.microsoft.com/power-apps/developer/model-driven-apps/export-ribbon-definitions );
    /// prior art also met a part named "RibbonXml" and gzip/zlib streams, and UTF-16 text marked
    /// by a BOM, so all of those are accepted. Anything else throws <see cref="InvalidDataException"/>.
    /// </summary>
    public static string Decompress(byte[] compressedEntityXml) => throw new NotImplementedException();

    /// <summary>Reads one ribbon (<paramref name="location"/>) from decompressed ribbon XML retrieved with that location's filter.</summary>
    public static EffectiveRibbon Parse(string ribbonXml, string location) => throw new NotImplementedException();
}
