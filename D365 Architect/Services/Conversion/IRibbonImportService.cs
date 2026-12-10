using D365Architect.Services.Conversion.Models;

namespace D365Architect.Services.Conversion;

/// <summary>What <c>ribbon import</c> passes beyond the file itself.</summary>
/// <param name="SolutionUniqueName">The <c>--solution</c>: the solution the ribbon is made part of.</param>
/// <param name="AllowRemovals">Remove live fragments no YAML entry claims (REQ-14).</param>
public sealed record RibbonImportOptions(string? SolutionUniqueName, bool AllowRemovals);

/// <summary>
/// The previewed import of one <c>*.ribbon.yml</c>: what <see cref="IImportService{TInput,TPreview}.ApplyAsync"/>
/// writes, and what the command prints. <see cref="Merge"/>'s errors block the import (REQ-17);
/// <see cref="RibbonMergeResult.HasChanges"/> false means "No changes".
/// </summary>
public sealed record RibbonImportPreview(LiveTableRibbon Live, RibbonMergeResult Merge, RibbonImportOptions Options);

/// <summary>
/// Imports a <see cref="RibbonDefinition"/>: read the live diff and the effective ribbons it
/// names, merge, validate (<see cref="RibbonDiffValidator"/> on generated fragments), then on
/// apply write the merged diff (<see cref="IRibbonSolutionGateway.WriteTableRibbonAsync"/>) and,
/// with <c>--solution</c>, <see cref="IRibbonSolutionGateway.EnsureTableRibbonInSolutionAsync"/>.
/// Publishing is <see cref="PublishAsync"/>'s separate step, as for forms.
/// </summary>
public interface IRibbonImportService : IImportService<RibbonDefinition, RibbonImportPreview>
{
    /// <summary>As <see cref="IImportService{TInput,TPreview}.PreviewAsync"/>, with the command's options.</summary>
    Task<RibbonImportPreview> PreviewAsync(Uri environmentUrl, string accessToken, RibbonDefinition ribbon, RibbonImportOptions options, CancellationToken cancellationToken);

    /// <summary>Publishes the table (<see cref="Dataverse.IDataverseClient.PublishEntityAsync"/>), which publishes its ribbons too.</summary>
    Task PublishAsync(Uri environmentUrl, string accessToken, RibbonImportPreview preview, CancellationToken cancellationToken);
}

/// <summary>
/// Exports a table's own ribbon diff as a <see cref="RibbonDefinition"/> (REQ-2). A table whose
/// diff is empty (the default empty diff) gives null, so <c>ribbon export</c> says so and writes no file.
/// A timeout (<see cref="TimeoutException"/>) of a read, or an effective
/// ribbon that isn't well-formed XML (<see cref="System.Xml.XmlException"/>), is thrown as
/// <see cref="RibbonExportFailedException"/> naming the table; other failures are thrown as they are.
/// </summary>
public interface IRibbonExportService
{
    Task<RibbonDefinition?> ExportAsync(Uri environmentUrl, string accessToken, string tableLogicalName, CancellationToken cancellationToken);
}

/// <summary>
/// A ribbon export that a timeout or unparseable effective-ribbon XML stopped (the cause is <see cref="Exception.InnerException"/>).
/// Its message names the table: "Couldn't export the ribbon of 'X': cause".
/// </summary>
public sealed class RibbonExportFailedException(string tableLogicalName, Exception innerException)
    : Exception($"Couldn't export the ribbon of '{tableLogicalName}': {innerException.Message}", innerException)
{
    /// <summary>The table whose ribbon couldn't be exported.</summary>
    public string TableLogicalName { get; } = tableLogicalName;
}
