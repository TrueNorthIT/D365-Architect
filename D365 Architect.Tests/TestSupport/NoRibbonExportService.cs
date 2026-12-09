using D365Architect.Services.Conversion;
using D365Architect.Services.Conversion.Models;

namespace D365Architect.Tests.TestSupport;

/// <summary>An <see cref="IRibbonExportService"/> for which every table's ribbon diff is empty, for <c>solution export</c> tests that aren't about ribbons.</summary>
internal sealed class NoRibbonExportService : IRibbonExportService
{
    public Task<RibbonDefinition?> ExportAsync(Uri environmentUrl, string accessToken, string tableLogicalName, CancellationToken cancellationToken) =>
        Task.FromResult<RibbonDefinition?>(null);

    public Task<IReadOnlyDictionary<string, RibbonDefinition?>> ExportManyAsync(Uri environmentUrl, string accessToken, IReadOnlyList<string> tableLogicalNames, CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<string, RibbonDefinition?> result = tableLogicalNames.ToDictionary(name => name, name => (RibbonDefinition?)null, StringComparer.OrdinalIgnoreCase);
        return Task.FromResult(result);
    }
}
