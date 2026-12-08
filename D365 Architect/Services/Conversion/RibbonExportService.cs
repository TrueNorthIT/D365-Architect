using System.Xml.Linq;
using D365Architect.Services.Conversion.Models;

namespace D365Architect.Services.Conversion;

/// <summary>
/// <see cref="IRibbonExportService"/>: reads each table's own diff through one temporary solution
/// (<see cref="IRibbonSolutionGateway.ReadTableRibbonsAsync"/>) and turns it into a
/// <see cref="RibbonDefinition"/> with <see cref="IRibbonDiffReader"/>. A table whose diff holds no
/// fragment (the default empty diff) gives null (REQ-2).
/// </summary>
public sealed class RibbonExportService(IRibbonSolutionGateway gateway, IRibbonDiffReader reader) : IRibbonExportService
{
    public async Task<RibbonDefinition?> ExportAsync(Uri environmentUrl, string accessToken, string tableLogicalName, string? solutionUniqueName, string? publisherUniqueName, CancellationToken cancellationToken)
    {
        var publisher = await gateway.ResolvePublisherAsync(environmentUrl, accessToken, solutionUniqueName, publisherUniqueName, forWrite: false, cancellationToken);
        var tables = await gateway.ReadTableRibbonsAsync(environmentUrl, accessToken, [tableLogicalName], publisher, cancellationToken);
        return ToDefinition(tableLogicalName, tables[tableLogicalName].RibbonDiffXml);
    }

    public async Task<IReadOnlyDictionary<string, RibbonDefinition?>> ExportManyAsync(Uri environmentUrl, string accessToken, IReadOnlyList<string> tableLogicalNames, string solutionUniqueName, CancellationToken cancellationToken)
    {
        var result = new Dictionary<string, RibbonDefinition?>(StringComparer.OrdinalIgnoreCase);
        if (tableLogicalNames.Count == 0)
        {
            return result;
        }

        var publisher = await gateway.ResolvePublisherAsync(environmentUrl, accessToken, solutionUniqueName, null, forWrite: false, cancellationToken);
        var tables = await gateway.ReadTableRibbonsAsync(environmentUrl, accessToken, tableLogicalNames, publisher, cancellationToken);
        foreach (var tableLogicalName in tableLogicalNames)
        {
            result[tableLogicalName] = ToDefinition(tableLogicalName, tables[tableLogicalName].RibbonDiffXml);
        }

        return result;
    }

    private RibbonDefinition? ToDefinition(string tableLogicalName, XElement ribbonDiffXml) =>
        IsEmptyDiff(ribbonDiffXml) ? null : reader.Read(tableLogicalName, ribbonDiffXml);

    /// <summary>
    /// True when the diff holds no fragment: no custom action, command, rule or label, and only the default empty
    /// <c>RibbonTemplates Id="Mscrm.Templates"</c> (Learn's empty diff, see <see cref="RibbonSolutionPackage.EmptyDiff"/>).
    /// </summary>
    internal static bool IsEmptyDiff(XElement ribbonDiffXml)
    {
        foreach (var section in ribbonDiffXml.Elements())
        {
            switch (section.Name.LocalName)
            {
                case "Templates":
                    if (section.Elements().Any(template => template.Name.LocalName != "RibbonTemplates" || template.HasElements))
                    {
                        return false;
                    }

                    break;
                case "RuleDefinitions":
                    if (section.Elements().Any(rules => rules.HasElements))
                    {
                        return false;
                    }

                    break;
                default:
                    if (section.HasElements)
                    {
                        return false;
                    }

                    break;
            }
        }

        return true;
    }
}
