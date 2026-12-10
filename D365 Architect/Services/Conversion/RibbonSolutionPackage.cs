using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace D365Architect.Services.Conversion;

/// <summary>
/// One table as found in an exported unmanaged solution's <c>customizations.xml</c>
/// (<c>ImportExportXml/Entities/Entity</c> whose <c>Name</c> is the table's SchemaName).
/// </summary>
/// <param name="SchemaName">The <c>&lt;Name&gt;</c>, exact casing.</param>
/// <param name="RibbonDiffXml">The table's <c>&lt;RibbonDiffXml&gt;</c>; the empty default diff when the element is absent.</param>
public sealed record ExportedTableRibbon(string SchemaName, XElement RibbonDiffXml);

/// <summary>
/// Pure solution-zip handling for the ribbon flow: reading tables out of an export, and
/// building the package that writes merged diffs back. Bytes in, bytes or XML out; the
/// calls that move them are <see cref="IRibbonSolutionGateway"/>'s.
/// </summary>
public static class RibbonSolutionPackage
{
    private const string SolutionPart = "solution.xml";
    private const string CustomizationsPart = "customizations.xml";
    private const string ContentTypesPart = "[Content_Types].xml";

    /// <summary>
    /// The empty diff, as Learn gives it for removing all of a table's unmanaged ribbon
    /// customisations
    /// (https://learn.microsoft.com/troubleshoot/power-platform/power-apps/create-and-use-apps/remove-an-unmanaged-layer-for-ribbon ):
    /// empty CustomActions, Templates with an empty <c>RibbonTemplates Id="Mscrm.Templates"</c>,
    /// CommandDefinitions, RuleDefinitions (TabDisplayRules, DisplayRules, EnableRules) and LocLabels.
    /// The template is written unselfclosed, as Dataverse stores it.
    /// </summary>
    public static XElement EmptyDiff() => new(
        "RibbonDiffXml",
        new XElement("CustomActions"),
        new XElement("Templates", EmptyRibbonTemplates()),
        new XElement("CommandDefinitions"),
        new XElement("RuleDefinitions", new XElement("TabDisplayRules"), new XElement("DisplayRules"), new XElement("EnableRules")),
        new XElement("LocLabels"));

    /// <summary>The default <c>&lt;RibbonTemplates Id="Mscrm.Templates"&gt;&lt;/RibbonTemplates&gt;</c>.</summary>
    internal static XElement EmptyRibbonTemplates() => new("RibbonTemplates", new XAttribute("Id", "Mscrm.Templates"), string.Empty);

    /// <summary>Every table in an exported solution zip, keyed by SchemaName (ordinal). Throws <see cref="InvalidDataException"/> when the zip has no customizations.xml.</summary>
    public static IReadOnlyDictionary<string, ExportedTableRibbon> ReadTables(byte[] exportedSolutionZip)
    {
        var customizations = ReadCustomizations(exportedSolutionZip);
        var tables = new Dictionary<string, ExportedTableRibbon>(StringComparer.Ordinal);
        foreach (var entity in customizations.Root?.Element("Entities")?.Elements("Entity") ?? [])
        {
            var schemaName = entity.Element("Name")?.Value.Trim();
            if (string.IsNullOrEmpty(schemaName))
            {
                continue;
            }

            tables[schemaName] = new ExportedTableRibbon(schemaName, entity.Element("RibbonDiffXml") is { } diff ? new XElement(diff) : EmptyDiff());
        }

        return tables;
    }

    /// <summary>
    /// The package that writes <paramref name="mergedDiff"/> as the diff of the table whose SchemaName is
    /// <paramref name="schemaName"/>: the exported zip's own <c>solution.xml</c> and <c>[Content_Types].xml</c>
    /// byte for byte, and a <c>customizations.xml</c> whose <c>Entities</c> holds only that table, with only
    /// its exported <c>&lt;Name&gt;</c> and the merged <c>&lt;RibbonDiffXml&gt;</c>. <c>EntityInfo</c> is
    /// left out (live: the ribbon applies and the table's columns, names and settings are
    /// untouched; see "Table diff (write)" in <c>docs/ribbon-design.md</c>). Any other table of the
    /// export is left out. Every other top-level section of customizations.xml except
    /// <c>Languages</c> is emptied, so the import touches nothing but the table's ribbon.
    /// </summary>
    /// <exception cref="InvalidDataException">The zip has no customizations.xml or solution.xml.</exception>
    /// <exception cref="ArgumentException">The export doesn't hold the table.</exception>
    public static byte[] BuildImportPackage(byte[] exportedSolutionZip, string schemaName, XElement mergedDiff)
    {
        var customizations = ReadCustomizations(exportedSolutionZip);
        var root = customizations.Root ?? throw new InvalidDataException("customizations.xml has no root element.");
        var exportedEntity = (root.Element("Entities")?.Elements("Entity") ?? []).FirstOrDefault(candidate => candidate.Element("Name")?.Value.Trim() == schemaName)
            ?? throw new ArgumentException($"The exported solution doesn't hold the table {schemaName}.", nameof(schemaName));
        var writtenEntity = new XElement("Entity", new XElement(exportedEntity.Element("Name")!), new XElement(mergedDiff));

        foreach (var section in root.Elements().ToList())
        {
            if (section.Name.LocalName == "Entities")
            {
                section.ReplaceNodes(writtenEntity);
            }
            else if (section.Name.LocalName != "Languages")
            {
                section.RemoveNodes();
            }
        }

        using var output = new MemoryStream();
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        using (var source = OpenZip(exportedSolutionZip))
        {
            CopyEntry(source, archive, SolutionPart);
            WriteXml(archive, CustomizationsPart, customizations);
            CopyEntry(source, archive, ContentTypesPart);
        }

        return output.ToArray();
    }

    /// <summary>
    /// Whether an import job's <c>data</c> reports success, and every error text when it
    /// doesn't. Learn documents <c>importjob.data</c> only as "Unstructured data associated
    /// with the import job"
    /// (https://learn.microsoft.com/power-apps/developer/data-platform/reference/entities/importjob );
    /// the rule is the live finding of 2026-12-07: the root's <c>succeeded</c> is a word
    /// (success, warning or failure), and a broken reference is reported as
    /// <c>succeeded="warning"</c> with <c>&lt;result result="failure" errortext="..."&gt;</c>
    /// entries while the ribbon is not applied. So the import failed when <c>succeeded</c>
    /// isn't "success" or any result entry is a failure; the error is each failure's
    /// <c>errortext</c>, one per line. A schema-invalid diff looks like a success here; only
    /// local validation and the read-back catch it.
    /// </summary>
    public static (bool Succeeded, string? Error) ReadImportJobResult(string importJobData)
    {
        XElement root;
        try
        {
            root = XElement.Parse(importJobData);
        }
        catch (XmlException exception)
        {
            return (false, $"The import job data isn't readable XML: {exception.Message}");
        }

        var succeeded = (string?)root.Attribute("succeeded");
        var failures = root.Descendants("result")
            .Where(result => string.Equals((string?)result.Attribute("result"), "failure", StringComparison.OrdinalIgnoreCase))
            .Select(result => (string?)result.Attribute("errortext") is { Length: > 0 } text ? text : $"Error code {(string?)result.Attribute("errorcode") ?? "unknown"}.")
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (string.Equals(succeeded, "success", StringComparison.OrdinalIgnoreCase) && failures.Count == 0)
        {
            return (true, null);
        }

        return failures.Count > 0
            ? (false, string.Join(Environment.NewLine, failures))
            : (false, $"The import job reported succeeded=\"{succeeded ?? "(missing)"}\" with no error text.");
    }

    /// <summary>
    /// The <c>SolutionManifest/UniqueName</c> in a solution zip's <c>solution.xml</c>. For an export and the package
    /// <see cref="BuildImportPackage"/> builds from it (which keeps its <c>solution.xml</c>), that is the temporary solution the import creates.
    /// </summary>
    /// <exception cref="InvalidDataException">The zip has no solution.xml, or it names no solution.</exception>
    public static string SolutionUniqueNameOf(byte[] solutionZip)
    {
        using var archive = OpenZip(solutionZip);
        var entry = archive.GetEntry(SolutionPart) ?? throw new InvalidDataException("The ribbon import package has no solution.xml.");
        using var stream = entry.Open();
        var manifest = XDocument.Load(stream).Root?.Element("SolutionManifest");
        return (string?)manifest?.Element("UniqueName") ?? throw new InvalidDataException("The ribbon import package's solution.xml names no solution.");
    }

    private static XDocument ReadCustomizations(byte[] solutionZip)
    {
        using var archive = OpenZip(solutionZip);
        var entry = archive.GetEntry(CustomizationsPart) ?? throw new InvalidDataException("The solution zip has no customizations.xml.");
        using var stream = entry.Open();
        using var reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true);
        try
        {
            return XDocument.Parse(reader.ReadToEnd());
        }
        catch (XmlException exception)
        {
            throw new InvalidDataException($"customizations.xml isn't well-formed XML: {exception.Message}", exception);
        }
    }

    private static ZipArchive OpenZip(byte[] zip)
    {
        try
        {
            return new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
        }
        catch (InvalidDataException exception)
        {
            throw new InvalidDataException("The solution isn't a readable zip.", exception);
        }
    }

    private static void CopyEntry(ZipArchive source, ZipArchive target, string name)
    {
        var entry = source.GetEntry(name) ?? throw new InvalidDataException($"The solution zip has no {name}.");
        using var input = entry.Open();
        using var output = target.CreateEntry(name).Open();
        input.CopyTo(output);
    }

    private static void WriteXml(ZipArchive archive, string name, XDocument document)
    {
        using var stream = archive.CreateEntry(name).Open();
        using var writer = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = false });
        document.Declaration = new XDeclaration("1.0", "utf-8", null);
        document.Save(writer);
    }
}
