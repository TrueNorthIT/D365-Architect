using System.Xml;
using System.Xml.Linq;
using D365Architect.Services.Conversion.Models;

namespace D365Architect.Services.Conversion;

/// <summary>
/// <see cref="IRibbonExportService"/>: reads the table's own diff through a temporary solution
/// (<see cref="IRibbonSolutionGateway.ReadTableRibbonAsync"/>) and turns it into a
/// <see cref="RibbonDefinition"/> with <see cref="IRibbonDiffReader"/>. A table whose diff holds no
/// fragment (the default empty diff) gives null (REQ-2). When the diff adds controls to a container, the
/// table's three effective ribbons are read too, as import reads them (one <c>RetrieveEntityRibbon</c> per
/// ribbon), so the reader can tell which containers are groups.
/// </summary>
public sealed class RibbonExportService(IRibbonSolutionGateway gateway, IRibbonDiffReader reader) : IRibbonExportService
{
    public async Task<RibbonDefinition?> ExportAsync(Uri environmentUrl, string accessToken, string tableLogicalName, CancellationToken cancellationToken)
    {
        var ribbonDiffXml = await ReadTableRibbonAsync(environmentUrl, accessToken, tableLogicalName, cancellationToken);
        return await ToDefinitionAsync(environmentUrl, accessToken, tableLogicalName, ribbonDiffXml, cancellationToken);
    }

    private async Task<RibbonDefinition?> ToDefinitionAsync(Uri environmentUrl, string accessToken, string tableLogicalName, XElement ribbonDiffXml, CancellationToken cancellationToken)
    {
        if (IsEmptyDiff(ribbonDiffXml))
        {
            return null;
        }

        var effectiveRibbons = new Dictionary<string, EffectiveRibbon>(StringComparer.Ordinal);
        if (RibbonDiffReader.AddsControlsToAContainer(ribbonDiffXml))
        {
            foreach (var location in RibbonLocations.Names)
            {
                try
                {
                    effectiveRibbons[location] = await gateway.GetEffectiveRibbonAsync(environmentUrl, accessToken, tableLogicalName, location, cancellationToken);
                }
                catch (Exception failure) when (failure is TimeoutException or XmlException)
                {
                    throw new RibbonExportFailedException(tableLogicalName, failure);
                }
            }
        }

        return reader.Read(tableLogicalName, ribbonDiffXml, effectiveRibbons);
    }

    /// <summary>The temporary solution's export can time out; that is reported as a failure of the table's ribbon export.</summary>
    private async Task<XElement> ReadTableRibbonAsync(Uri environmentUrl, string accessToken, string tableLogicalName, CancellationToken cancellationToken)
    {
        try
        {
            return (await gateway.ReadTableRibbonAsync(environmentUrl, accessToken, tableLogicalName, cancellationToken)).RibbonDiffXml;
        }
        catch (TimeoutException failure)
        {
            throw new RibbonExportFailedException(tableLogicalName, failure);
        }
    }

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
