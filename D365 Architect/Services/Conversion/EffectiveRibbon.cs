using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace D365Architect.Services.Conversion;

/// <summary>
/// One of a table's ribbons as the platform renders it (the output of
/// <c>RetrieveEntityRibbon</c>, after every layer and customisation is applied), read
/// into tabs, groups and controls. Used by <c>ribbon list</c>, and by import to find
/// anchors, groups, sibling sequences and the controls a command is shared with.
/// Custom <c>$LocLabels:</c> labels are not resolved in this XML (live: the output has no
/// <c>LocLabels</c>), so labels are carried as found.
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
    private IReadOnlySet<string>? allElementIds;

    /// <summary>The control with this id (case-sensitive, as ribbon ids are), with its group and tab, or null. Menu items are found too; their group is the flyout's group.</summary>
    public (EffectiveRibbonControl Control, EffectiveRibbonGroup Group, EffectiveRibbonTab Tab)? FindControl(string controlId)
    {
        foreach (var tab in Tabs)
        {
            foreach (var group in tab.Groups)
            {
                if (FindInControls(group.Controls, controlId) is { } control)
                {
                    return (control, group, tab);
                }
            }
        }

        return null;
    }

    /// <summary>The group with this id and its tab, or null.</summary>
    public (EffectiveRibbonGroup Group, EffectiveRibbonTab Tab)? FindGroup(string groupId)
    {
        foreach (var tab in Tabs)
        {
            if (tab.Groups.FirstOrDefault(group => group.Id == groupId) is { } found)
            {
                return (found, tab);
            }
        }

        return null;
    }

    /// <summary>The tab with this id, or null.</summary>
    public EffectiveRibbonTab? FindTab(string tabId) => Tabs.FirstOrDefault(tab => tab.Id == tabId);

    /// <summary>Every control (menu items included) whose <c>Command</c> is <paramref name="commandId"/>, in document order.</summary>
    public IReadOnlyList<EffectiveRibbonControl> ControlsUsingCommand(string commandId) =>
        Source.Descendants()
            .Where(element => element.Parent is { Name.LocalName: "Controls" } && (string?)element.Attribute("Command") == commandId && element.Attribute("Id") is not null)
            .Select(element => FindControl((string)element.Attribute("Id")!)?.Control)
            .OfType<EffectiveRibbonControl>()
            .ToList();

    /// <summary>Whether any element of the ribbon (tab, group, control, container, scaling entry...) has this <c>Id</c>.</summary>
    public bool HasElement(string id)
    {
        allElementIds ??= Source.Descendants()
            .Select(element => (string?)element.Attribute("Id"))
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);
        return allElementIds.Contains(id);
    }

    private static EffectiveRibbonControl? FindInControls(IReadOnlyList<EffectiveRibbonControl> controls, string controlId)
    {
        foreach (var control in controls)
        {
            if (control.Id == controlId)
            {
                return control;
            }

            if (FindInControls(control.MenuItems, controlId) is { } menuItem)
            {
                return menuItem;
            }
        }

        return null;
    }
}

/// <summary>A tab of an <see cref="EffectiveRibbon"/>.</summary>
/// <param name="Id">The tab's id.</param>
/// <param name="Title">Its <c>Title</c> as found, or null.</param>
/// <param name="Sequence">Its <c>Sequence</c>, or null.</param>
/// <param name="GroupsId">The tab's <c>&lt;Groups&gt;</c> id (groups are added at "&lt;id&gt;._children").</param>
/// <param name="ScalingId">The tab's <c>&lt;Scaling&gt;</c> id (MaxSize entries are added at "&lt;id&gt;._children").</param>
/// <param name="MaxSizeSequences">The <c>Sequence</c> of each <c>&lt;MaxSize&gt;</c> in the tab's scaling, in document order.</param>
/// <param name="ScaleSequences">The <c>Sequence</c> of each <c>&lt;Scale&gt;</c>, in document order.</param>
/// <param name="Groups">The tab's groups, by sequence.</param>
public sealed record EffectiveRibbonTab(string Id, string? Title, int? Sequence, string? GroupsId, string? ScalingId, IReadOnlyList<int> MaxSizeSequences, IReadOnlyList<int> ScaleSequences, IReadOnlyList<EffectiveRibbonGroup> Groups);

/// <summary>A group of an <see cref="EffectiveRibbonTab"/>.</summary>
/// <param name="Id">The group's id.</param>
/// <param name="Title">Its <c>Title</c> as found, or null.</param>
/// <param name="Sequence">Its <c>Sequence</c>, or null.</param>
/// <param name="Template">Its <c>Template</c>, or null.</param>
/// <param name="ControlsId">The group's <c>&lt;Controls&gt;</c> id (controls are added at "&lt;id&gt;._children").</param>
/// <param name="Controls">The group's controls, by sequence.</param>
public sealed record EffectiveRibbonGroup(string Id, string? Title, int? Sequence, string? Template, string? ControlsId, IReadOnlyList<EffectiveRibbonControl> Controls);

/// <summary>A control of an <see cref="EffectiveRibbonGroup"/>, or a menu item of one.</summary>
/// <param name="Id">The control's id.</param>
/// <param name="ElementName">The XML element name: Button, FlyoutAnchor, SplitButton, ...</param>
/// <param name="Label">The <c>LabelText</c> as found (a literal, a <c>$LocLabels:</c> or <c>$Resources:</c> token).</param>
/// <param name="Sequence">Its <c>Sequence</c>, or null.</param>
/// <param name="Command">The id of the command it runs, or null.</param>
/// <param name="TemplateAlias">Its <c>TemplateAlias</c>, or null.</param>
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
    /// live the part is "RibbonXml.xml" without the slash, and prior art also met a part named
    /// "RibbonXml" and gzip/zlib streams, and UTF-16 text marked by a BOM, so all of those are
    /// accepted. Anything else throws <see cref="InvalidDataException"/>.
    /// </summary>
    public static string Decompress(byte[] compressedEntityXml)
    {
        ArgumentNullException.ThrowIfNull(compressedEntityXml);

        if (StartsWith(compressedEntityXml, (byte)'P', (byte)'K'))
        {
            return ReadRibbonPart(compressedEntityXml);
        }

        if (StartsWith(compressedEntityXml, 0x1F, 0x8B))
        {
            return Inflate(new GZipStream(new MemoryStream(compressedEntityXml), CompressionMode.Decompress));
        }

        if (StartsWith(compressedEntityXml, 0x78))
        {
            return Inflate(new ZLibStream(new MemoryStream(compressedEntityXml), CompressionMode.Decompress));
        }

        throw new InvalidDataException("CompressedEntityXml is neither a ZIP package nor a gzip or zlib stream.");
    }

    /// <summary>
    /// Reads one ribbon (<paramref name="location"/>) from decompressed ribbon XML retrieved with that location's filter.
    /// Groups and controls are listed by <c>Sequence</c> (ties keep document order, controls without one come last),
    /// because document order is not the order they show in.
    /// </summary>
    public static EffectiveRibbon Parse(string ribbonXml, string location)
    {
        var root = XElement.Parse(ribbonXml);
        var definition = root.Name.LocalName == "RibbonDefinition" ? root : root.Element("RibbonDefinition") ?? root;
        var ribbon = definition.Element("UI")?.Element("Ribbon");

        var tabsContainer = ribbon?.Element("Tabs");
        var tabsContainerId = tabsContainer is not null && tabsContainer.Elements("Tab").Any() ? (string?)tabsContainer.Attribute("Id") : null;

        var tabs = (ribbon?.Descendants("Tab") ?? []).Select(ParseTab).ToList();

        var rules = definition.Element("RuleDefinitions");
        return new EffectiveRibbon(
            location,
            tabsContainerId,
            tabs,
            IdsOf(definition.Element("CommandDefinitions")?.Elements("CommandDefinition")),
            IdsOf(rules?.Element("EnableRules")?.Elements("EnableRule")),
            IdsOf(rules?.Element("DisplayRules")?.Elements("DisplayRule")),
            root);
    }

    private static bool StartsWith(byte[] bytes, params byte[] prefix) =>
        bytes.Length >= prefix.Length && bytes.AsSpan(0, prefix.Length).SequenceEqual(prefix);

    private static string ReadRibbonPart(byte[] zip)
    {
        try
        {
            using var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
            var entry = archive.Entries.FirstOrDefault(candidate => IsRibbonPart(candidate.FullName))
                ?? throw new InvalidDataException($"The ribbon ZIP has no RibbonXml.xml part. It holds: {string.Join(", ", archive.Entries.Select(candidate => candidate.FullName))}.");
            using var stream = entry.Open();
            return ReadText(stream);
        }
        catch (Exception exception) when (exception is IOException or NotSupportedException)
        {
            throw new InvalidDataException("CompressedEntityXml could not be read as a ZIP package.", exception);
        }
    }

    private static bool IsRibbonPart(string entryName)
    {
        var name = entryName.TrimStart('/');
        return name.Equals("RibbonXml.xml", StringComparison.OrdinalIgnoreCase) || name.Equals("RibbonXml", StringComparison.OrdinalIgnoreCase);
    }

    private static string Inflate(Stream decompressor)
    {
        try
        {
            using (decompressor)
            {
                return ReadText(decompressor);
            }
        }
        catch (IOException exception)
        {
            throw new InvalidDataException("CompressedEntityXml could not be decompressed.", exception);
        }
    }

    /// <summary>Reads the text, honouring a UTF-8 or UTF-16 byte order mark and defaulting to UTF-8.</summary>
    private static string ReadText(Stream stream)
    {
        using var reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    private static IReadOnlySet<string> IdsOf(IEnumerable<XElement>? elements) =>
        (elements ?? []).Select(element => (string?)element.Attribute("Id")).OfType<string>().ToHashSet(StringComparer.Ordinal);

    private static EffectiveRibbonTab ParseTab(XElement tab)
    {
        var scaling = tab.Element("Scaling");
        var groups = tab.Element("Groups");
        return new EffectiveRibbonTab(
            (string?)tab.Attribute("Id") ?? "",
            (string?)tab.Attribute("Title"),
            SequenceOf(tab),
            (string?)groups?.Attribute("Id"),
            (string?)scaling?.Attribute("Id"),
            (scaling?.Elements("MaxSize") ?? []).Select(SequenceOf).OfType<int>().ToList(),
            (scaling?.Elements("Scale") ?? []).Select(SequenceOf).OfType<int>().ToList(),
            BySequence((groups?.Elements("Group") ?? []).Select(ParseGroup), group => group.Sequence));
    }

    private static EffectiveRibbonGroup ParseGroup(XElement group)
    {
        var controls = group.Element("Controls");
        return new EffectiveRibbonGroup(
            (string?)group.Attribute("Id") ?? "",
            (string?)group.Attribute("Title"),
            SequenceOf(group),
            (string?)group.Attribute("Template"),
            (string?)controls?.Attribute("Id"),
            ParseControls(controls));
    }

    private static IReadOnlyList<EffectiveRibbonControl> ParseControls(XElement? controls) =>
        BySequence((controls?.Elements() ?? []).Where(element => element.Attribute("Id") is not null).Select(ParseControl), control => control.Sequence);

    private static EffectiveRibbonControl ParseControl(XElement control)
    {
        var menuItems = control.Element("Menu")?.Elements("MenuSection").SelectMany(section => ParseControls(section.Element("Controls"))).ToList() ?? [];
        return new EffectiveRibbonControl(
            (string)control.Attribute("Id")!,
            control.Name.LocalName,
            (string?)control.Attribute("LabelText"),
            SequenceOf(control),
            (string?)control.Attribute("Command"),
            (string?)control.Attribute("TemplateAlias"),
            menuItems,
            control);
    }

    /// <summary>Stable sort by sequence (ties keep document order), items without one last.</summary>
    private static IReadOnlyList<TItem> BySequence<TItem>(IEnumerable<TItem> items, Func<TItem, int?> sequenceOf) =>
        items.OrderBy(item => sequenceOf(item) is null ? 1 : 0).ThenBy(item => sequenceOf(item) ?? 0).ToList();

    private static int? SequenceOf(XElement element) =>
        int.TryParse((string?)element.Attribute("Sequence"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var sequence) ? sequence : null;
}
