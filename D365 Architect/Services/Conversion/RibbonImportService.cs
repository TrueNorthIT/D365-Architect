using System.Xml.Linq;
using D365Architect.Infrastructure;
using D365Architect.Services.Conversion.Models;
using D365Architect.Services.Dataverse;

namespace D365Architect.Services.Conversion;

/// <summary>
/// <see cref="IRibbonImportService"/>: preview reads the
/// table's live diff and the effective ribbons the file names, merges (<see cref="IRibbonDiffMerger"/>)
/// and, with <c>--solution</c>, checks the table's membership; apply writes the merged diff and makes
/// the table part of the solution when it is absent; publish publishes the table and reads its diff
/// back, because Dataverse accepts a schema-invalid diff with a success and applies nothing
/// (<c>docs/ribbon-design.md</c>, "Table diff (write)"). Apply and publish each hold <paramref name="interruptWindow"/> open
/// from start to end, so the first Ctrl+C during the write, the rollback, the <c>--solution</c> step, the publish or the read-back
/// cancels the token instead of ending the process ("Rollback"); the preview runs outside it. Null (tests that don't press
/// Ctrl+C) opens no window.
/// </summary>
public sealed class RibbonImportService(IRibbonSolutionGateway gateway, IRibbonDiffMerger merger, IDataverseClient dataverseClient, IRibbonWarningReporter warnings, IInterruptWindow? interruptWindow = null) : IRibbonImportService
{
    /// <summary>As the options-taking overload with no solution and no removals: <c>ribbon import</c> always passes its options.</summary>
    public Task<RibbonImportPreview> PreviewAsync(Uri environmentUrl, string accessToken, RibbonDefinition input, CancellationToken cancellationToken) =>
        PreviewAsync(environmentUrl, accessToken, input, new RibbonImportOptions(null, AllowRemovals: false), cancellationToken);

    public async Task<RibbonImportPreview> PreviewAsync(Uri environmentUrl, string accessToken, RibbonDefinition ribbon, RibbonImportOptions options, CancellationToken cancellationToken)
    {
        var live = await gateway.ReadTableRibbonAsync(environmentUrl, accessToken, ribbon.Table, cancellationToken);

        var effectiveRibbons = new Dictionary<string, EffectiveRibbon>(StringComparer.Ordinal);
        foreach (var location in EffectiveRibbonsNeeded(ribbon))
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

        return new RibbonImportPreview(live, merge, options);
    }

    /// <summary>
    /// The ribbons whose effective ribbon the merge needs. Top-level <c>commands:</c> or <c>rules:</c> can be used by controls on any
    /// ribbon, so a file with either needs all three, for the shared command and rule warnings (decision 3) and the reference checks
    /// (errors 12 and 13). So does a command or rule defined inline (under a button, a menu item or a modify) with an <c>id</c> of its
    /// own, which can override one that controls on any ribbon use. Otherwise only the ribbons the file names: <c>RetrieveEntityRibbon</c>
    /// is slow, and the merger reports an unknown name itself (error 1).
    /// </summary>
    private static IEnumerable<string> EffectiveRibbonsNeeded(RibbonDefinition ribbon)
    {
        var hasTopLevelCommandsOrRules = ribbon.Commands is { Count: > 0 } || ribbon.Rules?.Enable is { Count: > 0 } || ribbon.Rules?.Display is { Count: > 0 };
        return hasTopLevelCommandsOrRules || InlineCommands(ribbon).Any(DefinesANamedCommandOrRule)
            ? RibbonLocations.Names
            : (ribbon.Ribbons ?? []).Select(entry => entry.Ribbon).Where(RibbonLocations.Names.Contains).Distinct(StringComparer.Ordinal);
    }

    /// <summary>Every command given under a button, a menu item or a modify, references included.</summary>
    private static IEnumerable<RibbonCommand> InlineCommands(RibbonDefinition ribbon) =>
        (ribbon.Ribbons ?? []).SelectMany(location =>
            (location.Buttons ?? []).SelectMany(button => (button.Items ?? []).Select(item => item.Command).Prepend(button.Command))
                .Concat((location.Modify ?? []).Select(change => change.Command)))
            .OfType<RibbonCommand>();

    /// <summary>Whether a command defines itself under an id of its own, or defines a rule under one (a reference to either defines nothing).</summary>
    private static bool DefinesANamedCommandOrRule(RibbonCommand command) =>
        !command.IsReference
        && (command.Id is not null || (command.EnableRules ?? []).Concat(command.DisplayRules ?? []).Any(rule => rule.Ref is null && (rule.Id is not null || rule.Xml is not null)));

    public async Task ApplyAsync(Uri environmentUrl, string accessToken, RibbonImportPreview preview, CancellationToken cancellationToken)
    {
        if (preview.Merge.Errors.Count > 0)
        {
            throw new InvalidOperationException($"The ribbon import for '{preview.Live.Table.LogicalName}' has {preview.Merge.Errors.Count} error(s) and can't be applied.");
        }

        using var window = interruptWindow?.Open();

        // Cancelled before anything is sent: nothing was written, so there is nothing to reset and no import job to wait for.
        // The gateway checks again once the package is built (RibbonImportNotSentException), which passes through for the same reason.
        cancellationToken.ThrowIfCancellationRequested();
        var importJobId = Guid.NewGuid();
        try
        {
            await gateway.WriteTableRibbonAsync(environmentUrl, accessToken, preview.Live, preview.Merge.MergedDiff, importJobId, cancellationToken);
        }
        catch (Exception failure) when (failure is (RibbonImportFailedException or TimeoutException or HttpRequestException or OperationCanceledException) and not RibbonImportNotSentException)
        {
            // A rejected import has finished (its job was read). After a timeout, a failed or unparseable job read or a cancellation
            // the import may still be running on the server, so its job must be seen to finish before the reset.
            var importHasFinished = failure is RibbonImportFailedException { OutcomeUnknown: false };
            await ResetUnpublishedLayerAsync(environmentUrl, accessToken, preview, importHasFinished ? null : importJobId);
            throw;
        }

        if (string.IsNullOrWhiteSpace(preview.Options.SolutionUniqueName))
        {
            return;
        }

        try
        {
            // Asked again rather than carried from preview: only "absent" needs a step, and that must be true now (behaviour 0, 1 or null: the ribbon travels already, live).
            var membership = await gateway.GetSolutionMembershipAsync(environmentUrl, accessToken, preview.Live.Table, preview.Options.SolutionUniqueName, cancellationToken);
            if (!membership.IsInSolution)
            {
                await gateway.EnsureTableRibbonInSolutionAsync(environmentUrl, accessToken, preview.Live.Table, preview.Options.SolutionUniqueName, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Ctrl+C during the solution step is not a failure of it ("Cancelled." follows, not an error), and whether the step went through is unknown.
            var table = preview.Live.Table.LogicalName;
            warnings.Warn(
                $"The ribbon of '{table}' was written but not published, and not rolled back: making it part of solution '{preview.Options.SolutionUniqueName}' was cancelled, so it may not be part of it. " +
                $"Run 'ribbon import' again, or publish '{table}' to apply the ribbon without the solution step.");
            throw;
        }
        catch (Exception)
        {
            // The write itself worked, so the table's unpublished layer holds the new ribbon: "import failed" alone would read as "nothing changed".
            var table = preview.Live.Table.LogicalName;
            warnings.Warn(
                $"The ribbon of '{table}' was written but not published, and not rolled back: making it part of solution '{preview.Options.SolutionUniqueName}' failed (the error follows). " +
                $"Run 'ribbon import' again, or publish '{table}' to apply the ribbon without the solution step.");
            throw;
        }
    }

    public async Task PublishAsync(Uri environmentUrl, string accessToken, RibbonImportPreview preview, CancellationToken cancellationToken)
    {
        using var window = interruptWindow?.Open();
        var table = preview.Live.Table.LogicalName;
        XElement readBackDiff;
        try
        {
            await dataverseClient.PublishEntityAsync(environmentUrl, accessToken, table, cancellationToken);

            // The read-back: the only check that catches an import Dataverse reported as a success but ignored (live, open question 4).
            readBackDiff = (await gateway.ReadTableRibbonAsync(environmentUrl, accessToken, table, cancellationToken)).RibbonDiffXml;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Ctrl+C after the write: the ribbon is in the unpublished layer either way, and whether the publish went through is unknown.
            warnings.Warn(
                $"The ribbon of '{table}' was written but may not be published, and not rolled back: the publish was cancelled. " +
                $"Publish '{table}' to apply it, or run 'ribbon import' again.");
            throw;
        }

        var missing = RibbonDiffComparison.MissingFragments(preview.Merge.MergedDiff, readBackDiff);
        if (missing.Count > 0 || !RibbonDiffComparison.Equivalent(preview.Merge.MergedDiff, readBackDiff))
        {
            var detail = missing.Count > 0 ? $" Missing after publish: {string.Join(", ", missing)}." : " The published diff differs from the one imported.";
            throw new RibbonImportFailedException(
                $"The ribbon import for '{table}' was accepted by Dataverse but not applied.{detail} Dataverse ignores a diff it can't use (for example one that fails the ribbon schema) without reporting an error.");
        }
    }

    /// <summary><c>rootcomponentbehavior</c> 2, "Include As Shell Only" (validation error 28).</summary>
    private const int ShellOnlyBehaviour = 2;

    /// <summary>How long the reset waits for an unconfirmed import's job to finish before giving up on the reset.</summary>
    internal static readonly TimeSpan ImportJobWaitLimit = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The reset's own time limit, wait and re-import together. It doesn't use the caller's token, which may be the
    /// cancellation that caused the reset, so this is what bounds it: the wait plus the re-import's 10-minute transaction timeout.
    /// </summary>
    internal static readonly TimeSpan ResetTimeLimit = ImportJobWaitLimit + TimeSpan.FromMinutes(10);

    /// <summary>
    /// After a failed import the unpublished layer may hold part of the change, which the next publish would apply.
    /// Re-importing the diff as it was before resets it (docs/ribbon-design.md, "Table diff (write)"). When
    /// <paramref name="unconfirmedImportJobId"/> is given the import may still be running, so the reset waits for that job to
    /// finish and is skipped if it doesn't. Best effort: what happened is reported as a warning, and never replaces the
    /// import's own error, which the caller rethrows.
    /// </summary>
    private async Task ResetUnpublishedLayerAsync(Uri environmentUrl, string accessToken, RibbonImportPreview preview, Guid? unconfirmedImportJobId)
    {
        var table = preview.Live.Table.LogicalName;
        using var resetTimeLimit = new CancellationTokenSource(ResetTimeLimit);
        try
        {
            if (unconfirmedImportJobId is { } importJobId
                && !await gateway.WaitForImportJobToFinishAsync(environmentUrl, accessToken, importJobId, ImportJobWaitLimit, resetTimeLimit.Token))
            {
                // The write deleted the temporary solution the import creates, but an import still running can create it again afterwards.
                var temporarySolution = RibbonSolutionPackage.SolutionUniqueNameOf(preview.Live.ExportedSolutionZip);
                warnings.Warn(
                    $"Nothing was published, but the import into '{table}' could not be confirmed as finished, so it may still change the table's unpublished ribbon layer, and the layer was not reset. " +
                    $"Before publishing anything, run 'ribbon import' again to overwrite that layer; 'ribbon export' shows the published ribbon to compare with. " +
                    $"If the temporary solution '{temporarySolution}' is still there once the import has finished, delete it by hand; deleting it doesn't change the table.");
                return;
            }

            await gateway.WriteTableRibbonAsync(environmentUrl, accessToken, preview.Live, preview.Live.RibbonDiffXml, Guid.NewGuid(), resetTimeLimit.Token);
            warnings.Warn("Nothing was published, and the table's unpublished ribbon layer was reset to the diff it had before.");
        }
        catch (Exception resetFailure)
        {
            // Any failure of the reset is reported this way, so it never replaces the import's own error.
            warnings.Warn($"Nothing was published. Resetting the table's unpublished ribbon layer also failed ({resetFailure.Message}); don't publish '{table}' until its ribbon is imported again successfully.");
        }
    }
}

/// <summary>
/// Compares two <c>&lt;RibbonDiffXml&gt;</c> documents the way Dataverse stores them (live, docs/ribbon-design.md open
/// question 9): whitespace and empty-element form don't count, and neither does the order of a section's children,
/// since Dataverse sorts each section by id. Order inside a fragment (a function's parameters, for example) does count,
/// except for the rule references inside a command: rules in a list are ANDed, so their order doesn't change what the
/// command does, and it is ignored (those lists share the <c>EnableRules</c>/<c>DisplayRules</c> names with the rule sections).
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
