using D365Architect.Services.Conversion.Models;

namespace D365Architect.Services.Conversion;

/// <summary>
/// <see cref="IRibbonExportService"/>: reads each table's own diff through a temporary solution and turns it into a
/// <see cref="RibbonDefinition"/> with <see cref="IRibbonDiffReader"/>. Not implemented yet: every member throws.
/// </summary>
public sealed class RibbonExportService(IRibbonSolutionGateway gateway, IRibbonDiffReader reader) : IRibbonExportService
{
    public Task<RibbonDefinition?> ExportAsync(Uri environmentUrl, string accessToken, string tableLogicalName, string? solutionUniqueName, string? publisherUniqueName, CancellationToken cancellationToken) => throw new NotImplementedException();

    public Task<IReadOnlyDictionary<string, RibbonDefinition?>> ExportManyAsync(Uri environmentUrl, string accessToken, IReadOnlyList<string> tableLogicalNames, string solutionUniqueName, CancellationToken cancellationToken) => throw new NotImplementedException();
}
