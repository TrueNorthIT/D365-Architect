using System.Xml.Linq;
using D365Architect.Services.Conversion.Models;
using D365Architect.Services.Dataverse;

namespace D365Architect.Services.Conversion;

/// <summary>
/// <see cref="IRibbonImportService"/>: preview resolves the temporary solution's publisher, reads the
/// table's live diff and the effective ribbons the file names, merges (<see cref="IRibbonDiffMerger"/>)
/// and, with <c>--solution</c>, checks the table's membership; apply writes the merged diff and makes
/// the table part of the solution when it is absent; publish publishes the table and reads its diff
/// back, because Dataverse accepts a schema-invalid diff with a success and applies nothing
/// (<c>docs/ribbon-design.md</c>, "Table diff (write)").
/// </summary>
public sealed class RibbonImportService(IRibbonSolutionGateway gateway, IRibbonDiffMerger merger, IDataverseClient dataverseClient) : IRibbonImportService
{
    /// <summary>As the options-taking overload with no options, which a write refuses (validation error 25): <c>ribbon import</c> always passes its options.</summary>
    public Task<RibbonImportPreview> PreviewAsync(Uri environmentUrl, string accessToken, RibbonDefinition input, CancellationToken cancellationToken) =>
        PreviewAsync(environmentUrl, accessToken, input, new RibbonImportOptions(null, null, AllowRemovals: false), cancellationToken);

    public async Task<RibbonImportPreview> PreviewAsync(Uri environmentUrl, string accessToken, RibbonDefinition ribbon, RibbonImportOptions options, CancellationToken cancellationToken)
    {
        // Resolved first, so missing options (error 25) are refused before anything is read or created.
        var publisher = await gateway.ResolvePublisherAsync(environmentUrl, accessToken, options.SolutionUniqueName, options.PublisherUniqueName, forWrite: true, cancellationToken);
        var live = (await gateway.ReadTableRibbonsAsync(environmentUrl, accessToken, [ribbon.Table], publisher, cancellationToken))[ribbon.Table];

        // Only the ribbons the file names: RetrieveEntityRibbon is slow, and the merger reports an unknown name itself (error 1).
        var effectiveRibbons = new Dictionary<string, EffectiveRibbon>(StringComparer.Ordinal);
        foreach (var location in (ribbon.Ribbons ?? []).Select(entry => entry.Ribbon).Where(RibbonLocations.Names.Contains).Distinct(StringComparer.Ordinal))
        {
            effectiveRibbons[location] = await gateway.GetEffectiveRibbonAsync(environmentUrl, accessToken, ribbon.Table, location, cancellationToken);
        }

        var merge = merger.Merge(new RibbonMergeInput(ribbon, live.RibbonDiffXml, effectiveRibbons, options.AllowRemovals));

        if (!string.IsNullOrWhiteSpace(options.SolutionUniqueName))
        {
            var membership = await gateway.GetSolutionMembershipAsync(environmentUrl, accessToken, live.Table, options.SolutionUniqueName, cancellationToken);
            if (membership is { IsInSolution: true, RootComponentBehavior: ShellOnlyBehaviour })
            {
                merge = merge with
                {
                    Errors =
                    [
                        .. merge.Errors,
                        new RibbonValidationError("--solution",
                            $"Table '{ribbon.Table}' is in solution '{options.SolutionUniqueName}' as a shell (behaviour 2, include as shell only). Whether its ribbon travels with a shell is untested, so the import is refused."),
                    ],
                };
            }
        }

        var preview = new RibbonImportPreview(live, merge, options);
        _resolvedPublishers.AddOrUpdate(preview, publisher);
        return preview;
    }

    /// <summary>
    /// The publisher each preview resolved, so the read-back after publish reuses it rather than resolving it again: one
    /// resolution per import run. Keyed by the preview instance (weakly, so a finished preview is not kept alive); the
    /// <see cref="RibbonImportPreview"/> record itself is a frozen contract and has no place for it.
    /// </summary>
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<RibbonImportPreview, PublisherIdentity> _resolvedPublishers = new();

    public async Task ApplyAsync(Uri environmentUrl, string accessToken, RibbonImportPreview preview, CancellationToken cancellationToken)
    {
        if (preview.Merge.Errors.Count > 0)
        {
            throw new InvalidOperationException($"The ribbon import for '{preview.Live.Table.LogicalName}' has {preview.Merge.Errors.Count} error(s) and can't be applied.");
        }

        try
        {
            await gateway.WriteTableRibbonAsync(environmentUrl, accessToken, preview.Live, preview.Merge.MergedDiff, cancellationToken);
        }
        catch (RibbonImportFailedException failure)
        {
            throw new RibbonImportFailedException($"{failure.Message} {await ResetUnpublishedLayerAsync(environmentUrl, accessToken, preview)}");
        }

        if (!string.IsNullOrWhiteSpace(preview.Options.SolutionUniqueName))
        {
            // Asked again rather than carried from preview: only "absent" needs a step, and that must be true now (behaviour 0, 1 or null: the ribbon travels already, live).
            var membership = await gateway.GetSolutionMembershipAsync(environmentUrl, accessToken, preview.Live.Table, preview.Options.SolutionUniqueName, cancellationToken);
            if (!membership.IsInSolution)
            {
                await gateway.EnsureTableRibbonInSolutionAsync(environmentUrl, accessToken, preview.Live.Table, preview.Options.SolutionUniqueName, cancellationToken);
            }
        }
    }

    public async Task PublishAsync(Uri environmentUrl, string accessToken, RibbonImportPreview preview, CancellationToken cancellationToken)
    {
        var table = preview.Live.Table.LogicalName;
        await dataverseClient.PublishEntityAsync(environmentUrl, accessToken, table, cancellationToken);

        // The read-back: the only check that catches an import Dataverse reported as a success but ignored (live, open question 4).
        // The preview's publisher; resolved here only for a preview this service didn't build.
        var publisher = _resolvedPublishers.TryGetValue(preview, out var previewPublisher)
            ? previewPublisher
            : await gateway.ResolvePublisherAsync(environmentUrl, accessToken, preview.Options.SolutionUniqueName, preview.Options.PublisherUniqueName, forWrite: true, cancellationToken);
        var readBack = (await gateway.ReadTableRibbonsAsync(environmentUrl, accessToken, [table], publisher, cancellationToken))[table];
        var missing = RibbonDiffComparison.MissingFragments(preview.Merge.MergedDiff, readBack.RibbonDiffXml);
        if (missing.Count > 0 || !RibbonDiffComparison.Equivalent(preview.Merge.MergedDiff, readBack.RibbonDiffXml))
        {
            var detail = missing.Count > 0 ? $" Missing after publish: {string.Join(", ", missing)}." : " The published diff differs from the one imported.";
            throw new RibbonImportFailedException(
                $"The ribbon import for '{table}' was accepted by Dataverse but not applied.{detail} Dataverse ignores a diff it can't use (for example one that fails the ribbon schema) without reporting an error.");
        }
    }

    /// <summary><c>rootcomponentbehavior</c> 2, "Include As Shell Only" (validation error 28).</summary>
    private const int ShellOnlyBehaviour = 2;

    /// <summary>
    /// After a failed import the unpublished layer may hold part of the change, which the next publish would apply.
    /// Re-importing the diff as it was before resets it (docs/ribbon-design.md, "Table diff (write)" step 3). Best effort:
    /// returns the sentence to add to the failure message.
    /// </summary>
    private async Task<string> ResetUnpublishedLayerAsync(Uri environmentUrl, string accessToken, RibbonImportPreview preview)
    {
        try
        {
            await gateway.WriteTableRibbonAsync(environmentUrl, accessToken, preview.Live, preview.Live.RibbonDiffXml, CancellationToken.None);
            return "Nothing was published, and the table's unpublished ribbon layer was reset to the diff it had before.";
        }
        catch (Exception resetFailure) when (resetFailure is RibbonImportFailedException or HttpRequestException or TimeoutException)
        {
            return $"Nothing was published. Resetting the table's unpublished ribbon layer also failed ({resetFailure.Message}); don't publish the table until the ribbon is imported again successfully.";
        }
    }
}

/// <summary>
/// Compares two <c>&lt;RibbonDiffXml&gt;</c> documents the way Dataverse stores them (live, docs/ribbon-design.md open
/// question 9): whitespace and empty-element form don't count, and neither does the order of a section's children,
/// since Dataverse sorts each section by id. Order inside a fragment (parameters, rules) does count.
/// </summary>
internal static class RibbonDiffComparison
{
    /// <summary>The sections whose children Dataverse reorders.</summary>
    private static readonly HashSet<string> UnorderedSections = new(StringComparer.Ordinal)
    {
        "CustomActions", "CommandDefinitions", "LocLabels", "TabDisplayRules", "DisplayRules", "EnableRules",
    };

    public static bool Equivalent(XElement left, XElement right) => XNode.DeepEquals(Canonical(left), Canonical(right));

    /// <summary>A short name (kind and id) for each fragment of <paramref name="expected"/>'s sections that <paramref name="actual"/> doesn't hold an equivalent of.</summary>
    public static IReadOnlyList<string> MissingFragments(XElement expected, XElement actual)
    {
        var actualFragments = SectionFragments(actual).Select(fragment => Canonical(fragment).ToString(SaveOptions.DisableFormatting)).ToHashSet(StringComparer.Ordinal);
        return SectionFragments(expected)
            .Where(fragment => !actualFragments.Contains(Canonical(fragment).ToString(SaveOptions.DisableFormatting)))
            .Select(Describe)
            .ToList();
    }

    private static IEnumerable<XElement> SectionFragments(XElement diff) =>
        diff.Descendants().Where(element => UnorderedSections.Contains(element.Name.LocalName)).SelectMany(section => section.Elements());

    private static string Describe(XElement fragment)
    {
        var id = (string?)fragment.Attribute("Id") ?? (string?)fragment.Attribute("HideActionId") ?? (string?)fragment.Attribute("TabCommand") ?? (string?)fragment.Attribute("Location") ?? "?";
        return $"{fragment.Name.LocalName} {id}";
    }

    private static XElement Canonical(XElement element)
    {
        var children = element.Elements().Select(Canonical);
        if (UnorderedSections.Contains(element.Name.LocalName))
        {
            children = children.OrderBy(child => child.ToString(SaveOptions.DisableFormatting), StringComparer.Ordinal);
        }

        var text = element.HasElements ? null : element.Value.Trim();
        return new XElement(element.Name, element.Attributes(), element.HasElements ? children.ToList() : (string.IsNullOrEmpty(text) ? null : text));
    }
}
