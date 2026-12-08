using D365Architect.Services.Conversion.Models;

namespace D365Architect.Services.Conversion;

/// <summary>
/// <see cref="IRibbonImportService"/>: preview merges the YAML into the live diff, apply writes it, publish publishes the table
/// and reads the diff back. Not implemented yet: every member throws (see <c>docs/ribbon-design.md</c>).
/// </summary>
public sealed class RibbonImportService(IRibbonSolutionGateway gateway, IRibbonDiffMerger merger, Dataverse.IDataverseClient dataverseClient) : IRibbonImportService
{
    public Task<RibbonImportPreview> PreviewAsync(Uri environmentUrl, string accessToken, RibbonDefinition input, CancellationToken cancellationToken) => throw new NotImplementedException();

    public Task<RibbonImportPreview> PreviewAsync(Uri environmentUrl, string accessToken, RibbonDefinition ribbon, RibbonImportOptions options, CancellationToken cancellationToken) => throw new NotImplementedException();

    public Task ApplyAsync(Uri environmentUrl, string accessToken, RibbonImportPreview preview, CancellationToken cancellationToken) => throw new NotImplementedException();

    public Task PublishAsync(Uri environmentUrl, string accessToken, RibbonImportPreview preview, CancellationToken cancellationToken) => throw new NotImplementedException();
}
