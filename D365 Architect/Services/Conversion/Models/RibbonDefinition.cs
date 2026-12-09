using YamlDotNet.Serialization;

namespace D365Architect.Services.Conversion.Models;

/// <summary>
/// Curated YAML shape for one table's own classic ribbon customisations
/// (the table's unmanaged <c>&lt;RibbonDiffXml&gt;</c>), written as
/// <c>&lt;table&gt;.ribbon.yml</c>. It describes only what this table's diff
/// adds, hides, overrides or changes, never the whole effective ribbon: a table
/// with one custom button exports one <c>buttons:</c> entry and nothing
/// out-of-the-box.
///
/// The contract (id schemes, sequence rules, the merge, what is kept) is
/// <c>docs/ribbon-design.md</c>; the doc comments here are the editor tooltips.
/// Import merges this file into the live diff rather than replacing it, because
/// the imported <c>RibbonDiffXml</c> replaces the table's whole unmanaged ribbon
/// diff (Microsoft Learn, "Remove an active unmanaged layer of the ribbon":
/// https://learn.microsoft.com/troubleshoot/power-platform/power-apps/create-and-use-apps/remove-an-unmanaged-layer-for-ribbon ).
/// Classic ribbons only (form, home grid, subgrid); modern commanding is out of scope.
/// </summary>
public sealed class RibbonDefinition
{
    /// <summary>Logical name of the table whose ribbon diff this is, e.g. "tn_example".</summary>
    [YamlMember(Alias = "table", Order = 0)]
    public required string Table { get; init; }

    /// <summary>
    /// What this table adds, hides or changes on each of its ribbons: one entry per
    /// ribbon (form, homeGrid, subGrid), each listed at most once. Absent when the
    /// table's diff touches no ribbon element (e.g. it only overrides commands).
    /// </summary>
    [YamlMember(Order = 1)]
    public IReadOnlyList<RibbonLocationDefinition>? Ribbons { get; init; }

    /// <summary>
    /// Command definitions not owned by one button of this file: an override of an
    /// existing command (same id as the out-of-the-box one, which replaces it for
    /// every button that uses it), or a command several buttons share by id. A
    /// button's own command is written under that button instead. Absent when none.
    /// </summary>
    [YamlMember(Order = 2)]
    public IReadOnlyList<RibbonCommand>? Commands { get; init; }

    /// <summary>
    /// Enable and display rules defined by id at table level: overrides of an
    /// existing rule (same id) and rules several commands reference with <c>ref</c>.
    /// A rule written under one command is defined there instead. Absent when none.
    /// </summary>
    [YamlMember(Order = 3)]
    public RibbonRuleDefinitions? Rules { get; init; }

    /// <summary>
    /// Parts of the diff this file can't express as YAML (another tool's markup,
    /// a control type this tool doesn't model), kept as verbatim XML so they
    /// survive export and import unchanged. Edit with care. Absent when none.
    /// </summary>
    [YamlMember(Order = 4)]
    public RibbonRawCustomizations? Raw { get; init; }
}

/// <summary>What one table changes on one of its ribbons.</summary>
public sealed class RibbonLocationDefinition
{
    /// <summary>
    /// Which ribbon: "form" (the record form's command bar), "homeGrid" (the table's
    /// main list) or "subGrid" (the table shown in a subgrid or associated view). The
    /// same names as <c>ribbon list --ribbon</c>.
    /// </summary>
    [YamlMember(Order = 0)]
    [Schema.SchemaEnum(typeof(RibbonLocations), nameof(RibbonLocations.Names))]
    public required string Ribbon { get; init; }

    /// <summary>Not supported: any entry is refused (error 23), because a new tab never renders. Add a group to an existing tab instead.</summary>
    [YamlMember(Order = 1)]
    public IReadOnlyList<RibbonTab>? Tabs { get; init; }

    /// <summary>New groups, each in an existing tab or one of <see cref="Tabs"/>. Absent when none.</summary>
    [YamlMember(Order = 2)]
    public IReadOnlyList<RibbonGroup>? Groups { get; init; }

    /// <summary>New buttons, flyouts and split buttons. Absent when none.</summary>
    [YamlMember(Order = 3)]
    public IReadOnlyList<RibbonButton>? Buttons { get; init; }

    /// <summary>
    /// Ids of existing ribbon elements to remove at runtime (a <c>HideCustomAction</c>
    /// each), e.g. "Mscrm.Form.tn_example.Deactivate". Absent when none.
    /// </summary>
    [YamlMember(Order = 4)]
    public IReadOnlyList<string>? Hide { get; init; }

    /// <summary>
    /// Changes to existing buttons this table doesn't own: a new label, tooltip or
    /// icon (staying where it is), a new position, or a different command. Absent when none.
    /// </summary>
    [YamlMember(Order = 5)]
    public IReadOnlyList<RibbonElementChange>? Modify { get; init; }
}

/// <summary>
/// The three classic ribbons a table has, by the name this tool uses for each, and
/// the matching <c>RibbonLocationFilters</c> value for <c>RetrieveEntityRibbon</c>
/// (Form = 1, HomepageGrid = 2, SubGrid = 4 per
/// https://learn.microsoft.com/power-apps/developer/data-platform/webapi/reference/ribbonlocationfilters ).
/// </summary>
public static class RibbonLocations
{
    public const string Form = "form";
    public const string HomeGrid = "homeGrid";
    public const string SubGrid = "subGrid";

    /// <summary>Every valid <see cref="RibbonLocationDefinition.Ribbon"/> value, in the order sections are written.</summary>
    public static IReadOnlyList<string> Names { get; } = [Form, HomeGrid, SubGrid];

    /// <summary>The ribbon a platform id belongs to by its prefix (<c>Mscrm.Form.</c>, <c>Mscrm.HomepageGrid.</c>, <c>Mscrm.SubGrid.</c>), or null for any other id.</summary>
    public static string? OfPlatformId(string id) =>
        id.StartsWith("Mscrm.Form.", StringComparison.Ordinal) ? Form
        : id.StartsWith("Mscrm.HomepageGrid.", StringComparison.Ordinal) ? HomeGrid
        : id.StartsWith("Mscrm.SubGrid.", StringComparison.Ordinal) ? SubGrid
        : null;

    /// <summary>The <c>RibbonLocationFilters</c> member name for a ribbon name (matched exactly, as YAML is case-sensitive).</summary>
    public static string ToLocationFilter(string ribbon) => ribbon switch
    {
        Form => "Form",
        HomeGrid => "HomepageGrid",
        SubGrid => "SubGrid",
        _ => throw new ArgumentOutOfRangeException(nameof(ribbon), ribbon, $"Expected one of: {string.Join(", ", Names)}."),
    };
}
