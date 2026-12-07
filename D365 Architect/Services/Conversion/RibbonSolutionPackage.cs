using System.Xml.Linq;

namespace D365Architect.Services.Conversion;

/// <summary>
/// One table as found in an exported unmanaged solution's <c>customizations.xml</c>
/// (<c>ImportExportXml/Entities/Entity</c> whose <c>Name</c> is the table's SchemaName).
/// </summary>
/// <param name="SchemaName">The <c>&lt;Name&gt;</c>, exact casing.</param>
/// <param name="RibbonDiffXml">The table's <c>&lt;RibbonDiffXml&gt;</c>; the empty default diff when the element is absent.</param>
/// <param name="EntityInfo">The table's <c>&lt;EntityInfo&gt;</c> exactly as exported, reused by <see cref="RibbonSolutionPackage.BuildImportPackage"/>.</param>
public sealed record ExportedTableRibbon(string SchemaName, XElement RibbonDiffXml, XElement EntityInfo);

/// <summary>
/// Pure solution-zip handling for the ribbon flow: reading tables out of an export, and
/// building the package that writes merged diffs back. Bytes in, bytes or XML out; the
/// calls that move them are <see cref="IRibbonSolutionGateway"/>'s.
/// </summary>
public static class RibbonSolutionPackage
{
    /// <summary>
    /// The empty diff, as Learn gives it for removing all of a table's unmanaged ribbon
    /// customisations
    /// (https://learn.microsoft.com/troubleshoot/power-platform/power-apps/create-and-use-apps/remove-an-unmanaged-layer-for-ribbon ):
    /// empty CustomActions, Templates with an empty <c>RibbonTemplates Id="Mscrm.Templates"</c>,
    /// CommandDefinitions, RuleDefinitions (TabDisplayRules, DisplayRules, EnableRules) and LocLabels.
    /// </summary>
    public static XElement EmptyDiff() => throw new NotImplementedException();

    /// <summary>Every table in an exported solution zip, keyed by SchemaName (ordinal). Throws <see cref="InvalidDataException"/> when the zip has no customizations.xml.</summary>
    public static IReadOnlyDictionary<string, ExportedTableRibbon> ReadTables(byte[] exportedSolutionZip) => throw new NotImplementedException();

    /// <summary>
    /// The package that writes <paramref name="mergedDiffs"/> (by SchemaName): the exported
    /// zip's own <c>solution.xml</c> and <c>[Content_Types].xml</c> unchanged, and a
    /// <c>customizations.xml</c> whose <c>Entities</c> holds, per table, only
    /// <c>&lt;Name&gt;</c>, the exported <c>&lt;EntityInfo&gt;</c> (minus its
    /// <c>attributes</c>, see "Write" in <c>docs/ribbon-design.md</c>) and the merged
    /// <c>&lt;RibbonDiffXml&gt;</c>. Every other top-level section of customizations.xml is
    /// emptied, so the import touches nothing but these tables' ribbons.
    /// </summary>
    public static byte[] BuildImportPackage(byte[] exportedSolutionZip, IReadOnlyDictionary<string, XElement> mergedDiffs) => throw new NotImplementedException();

    /// <summary>
    /// Whether an import job's <c>data</c> reports success: its root's <c>succeeded</c>
    /// attribute is "success". Prior-art observation only: Learn documents
    /// <c>importjob.data</c> as "Unstructured data associated with the import job"
    /// (https://learn.microsoft.com/power-apps/developer/data-platform/reference/entities/importjob ).
    /// Returns the first error text found when it failed.
    /// </summary>
    public static (bool Succeeded, string? Error) ReadImportJobResult(string importJobData) => throw new NotImplementedException();
}
