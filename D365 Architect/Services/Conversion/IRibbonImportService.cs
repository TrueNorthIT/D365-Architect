using D365Architect.Services.Conversion.Models;

namespace D365Architect.Services.Conversion;

/// <summary>What <c>ribbon import</c> passes beyond the file itself.</summary>
/// <param name="SolutionUniqueName">The <c>--solution</c>: the temporary solution's publisher comes from it, and the ribbon is made part of it.</param>
/// <param name="PublisherUniqueName">The <c>--publisher</c>, required without <c>--solution</c>.</param>
/// <param name="AllowRemovals">Remove live fragments no YAML entry claims (REQ-14).</param>
public sealed record RibbonImportOptions(string? SolutionUniqueName, string? PublisherUniqueName, bool AllowRemovals);

/// <summary>
/// The previewed import of one <c>*.ribbon.yml</c>: what <see cref="IRibbonImportService.ApplyAsync(Uri, string, RibbonImportPreview, CancellationToken)"/>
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
/// <c>solution export</c> writes no file for it.
/// </summary>
public interface IRibbonExportService
{
    /// <summary>One table. <paramref name="solutionUniqueName"/>/<paramref name="publisherUniqueName"/> only choose the temporary solution's publisher (see <see cref="IRibbonSolutionGateway.ResolvePublisherAsync"/>).</summary>
    Task<RibbonDefinition?> ExportAsync(Uri environmentUrl, string accessToken, string tableLogicalName, string? solutionUniqueName, string? publisherUniqueName, CancellationToken cancellationToken);

    /// <summary>Several tables through one temporary solution (what <c>solution export</c> uses), keyed by logical name; null values for empty diffs.</summary>
    Task<IReadOnlyDictionary<string, RibbonDefinition?>> ExportManyAsync(Uri environmentUrl, string accessToken, IReadOnlyList<string> tableLogicalNames, string solutionUniqueName, CancellationToken cancellationToken);
}

/// <summary>The YAML text of a <see cref="RibbonDefinition"/>, with the label, parameter and command shorthands (see each model's doc comment).</summary>
internal static class RibbonYamlSerializer
{
    public static string ToYaml(RibbonDefinition definition) => throw new NotImplementedException();
}

/// <summary>Reads a <c>*.ribbon.yml</c>; the inverse of <see cref="RibbonYamlSerializer"/>.</summary>
internal static class RibbonYamlDeserializer
{
    public static RibbonDefinition FromYaml(string yaml) => throw new NotImplementedException();
}
