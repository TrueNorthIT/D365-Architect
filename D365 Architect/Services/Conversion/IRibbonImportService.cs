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
/// Exports tables' own ribbon diffs as <see cref="RibbonDefinition"/>s (REQ-2). A table whose
/// diff is empty (the default empty diff) gives null, so <c>ribbon export</c> says so and
/// <c>solution export</c> writes no file for it. A timeout (<see cref="TimeoutException"/>) of a read, or an effective
/// ribbon that isn't well-formed XML (<see cref="System.Xml.XmlException"/>), is thrown as
/// <see cref="RibbonExportFailedException"/> naming the table(s); other failures are thrown as they are.
/// </summary>
public interface IRibbonExportService
{
    /// <summary>One table.</summary>
    Task<RibbonDefinition?> ExportAsync(Uri environmentUrl, string accessToken, string tableLogicalName, CancellationToken cancellationToken);

    /// <summary>Several tables through one temporary solution (what <c>solution export</c> uses), keyed by logical name; null values for empty diffs.</summary>
    Task<IReadOnlyDictionary<string, RibbonDefinition?>> ExportManyAsync(Uri environmentUrl, string accessToken, IReadOnlyList<string> tableLogicalNames, CancellationToken cancellationToken);
}

/// <summary>
/// A ribbon export that a timeout or unparseable effective-ribbon XML stopped (the cause is <see cref="Exception.InnerException"/>).
/// Its message names the table, or the tables of a temporary solution read together: "Couldn't export the ribbon of 'X': cause".
/// </summary>
public sealed class RibbonExportFailedException(IReadOnlyList<string> tableLogicalNames, Exception innerException)
    : Exception($"Couldn't export the {(tableLogicalNames.Count == 1 ? "ribbon" : "ribbons")} of {string.Join(", ", tableLogicalNames.Select(table => $"'{table}'"))}: {innerException.Message}", innerException)
{
    /// <summary>The table(s) whose ribbon couldn't be exported.</summary>
    public IReadOnlyList<string> TableLogicalNames { get; } = tableLogicalNames;
}
