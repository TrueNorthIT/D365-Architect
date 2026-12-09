using System.ComponentModel;
using D365Architect.Services.Conversion;
using D365Architect.Services.Conversion.Models;
using D365Architect.Services.Dataverse;
using Spectre.Console;
using Spectre.Console.Cli;

namespace D365Architect.Commands.Ribbon;

/// <summary>
/// `d365architect ribbon import --input account.ribbon.yml [--solution NAME] [--yes] [--whatif] [--no-publish] [--allow-removals]`
/// Merges a <c>*.ribbon.yml</c> into the table's live unmanaged ribbon diff (read through a
/// temporary solution) and writes the merged diff back by importing a solution package: the
/// imported diff replaces the table's whole diff, so the file is never written on its own (REQ-15).
///
/// Before anything is written it prints the plan (<c>+</c> add, <c>*</c> change, <c>- remove</c>,
/// <c>~ would remove</c> for a live fragment the file doesn't claim, which is kept unless
/// <c>--allow-removals</c>), any warnings (a shared command or rule being overridden, listing the
/// other controls that use it), and a line diff of the live and merged diff, pretty-printed. A
/// validation error blocks the import and lists every reason with its YAML path (REQ-17).
/// <c>--whatif</c> stops after the diff and <c>--yes</c> skips the prompt (REQ-13).
///
/// The temporary solution is created under the Default solution's publisher, which has no effect on
/// the ribbon that is written. With <c>--solution</c> the table is added to that solution (without its
/// subcomponents) when it isn't already in it, so the ribbon travels with the solution; a table in
/// it as a shell is refused. After a successful import the table is published and its diff read
/// back, which catches an import Dataverse reported as a success but ignored. A failed import is
/// never published. With <c>--no-publish</c> a warning says that later reads and imports see only
/// the published diff. After a publish a one-line reminder (<see cref="PrintPublishReminder"/>) says
/// the form's command bar can be slow to show the change and what to do when it stays stale.
/// The shared flow is <see cref="ImportRunner"/>'s; <see cref="PreviewAsync"/> is what
/// <c>solution import</c> uses, which prints that reminder once per run instead of once per table. There
/// the ribbon's publish and read-back run apart from the table's other publish, so a table with a
/// ribbon change and another change is published twice.
/// </summary>
public sealed class ImportRibbonCommand(IRibbonImportService ribbonImportService, ImportRunner importRunner)
    : AsyncCommand<ImportRibbonCommand.Settings>
{
    public sealed class Settings : PublishableImportSettings
    {
        [CommandOption("-s|--solution <UNIQUE_NAME>")]
        [Description("Unique name of the solution the ribbon becomes part of: the table is added to it (without subcomponents) when it isn't in it yet.")]
        public string? Solution { get; init; }

        [CommandOption("--allow-removals")]
        [Description("Remove live ribbon customisations of the table that the file doesn't mention. Off by default: they're kept and listed as 'would remove', so leaving something out of the file never deletes it by accident.")]
        public bool AllowRemovals { get; init; }
    }

    protected override Task<int> ExecuteAsync(CommandContext context, Settings settings, CancellationToken cancellationToken) =>
        RunAsync(settings, cancellationToken);

    public Task<int> RunAsync(Settings settings, CancellationToken cancellationToken) =>
        importRunner.RunAsync(settings, new OptionsAwareImport(ribbonImportService, OptionsOf(settings)), BuildSpec(settings, PrintPublishReminder), cancellationToken);

    /// <summary>
    /// Previews without prompting or writing: the first half of <see cref="RunAsync"/>, for <c>solution import</c>. The reminder isn't
    /// printed per table: <paramref name="onPublished"/> runs instead once the ribbon is published, so the caller can print it once.
    /// </summary>
    public Task<PreparedImport> PreviewAsync(Settings settings, bool printUnchanged, Action onPublished, CancellationToken cancellationToken) =>
        importRunner.PreviewAsync(settings, new OptionsAwareImport(ribbonImportService, OptionsOf(settings)), BuildSpec(settings, onPublished), printUnchanged, cancellationToken);

    /// <summary>Printed after a ribbon is published: the published ribbon is right at once, but the form's command bar can take a while to show it.</summary>
    public static void PrintPublishReminder() =>
        ErrorConsole.Warn($"The form's command bar can take up to 15 minutes to show ribbon changes. If it hasn't by then, run 'ribbon regenerate-metadata', then clear the browser's site data for the environment and reload.");

    private static RibbonImportOptions OptionsOf(Settings settings) => new(settings.Solution, settings.AllowRemovals);

    private ImportFlowSpec<Settings, RibbonDefinition, RibbonImportPreview> BuildSpec(Settings settings, Action onPublished) => new()
    {
        ReadInputAsync = ReadFileAsync,

        SubjectName = ribbon => $"{ribbon.Table} ribbon",

        PreviewStatusMessage = ribbon => $"Reading the ribbon of '{ribbon.Table}' through a temporary solution and merging the file into it...",

        SkipBeforePrinting = preview => preview.Merge.HasChanges || preview.Merge.Errors.Count > 0
            ? null
            : KeptSummary(preview) is { } kept
                ? $"the table's ribbon already matches the file. Nothing to import. {kept}"
                : "the table's ribbon already matches the file. Nothing to import.",

        PrintChanges = PrintChanges,

        BlockReason = (_, preview) => preview.Merge.Errors.Count > 0
            ? $"{preview.Merge.Errors.Count} error(s) above. Nothing was written."
            : null,

        ApplyStatusMessage = "Importing the ribbon through a temporary solution...",

        ApplyAsync = (auth, preview, cancellationToken) => ribbonImportService.ApplyAsync(auth.EnvironmentUrl, auth.AccessToken, preview, cancellationToken),

        PrintSuccess = (ribbon, preview) =>
        {
            AnsiConsole.MarkupLine($"[green]Imported.[/] The ribbon of '{ribbon.Table.EscapeMarkup()}' was written.");
            if (settings.NoPublish)
            {
                ErrorConsole.Warn($"Not published (--no-publish). Later reads and imports of this table's ribbon see only the published diff, so publish '{ribbon.Table}' before importing its ribbon again, or the next import will overwrite this pending change.");
            }
        },

        PublishAsync = (auth, preview, cancellationToken) => ribbonImportService.PublishAsync(auth.EnvironmentUrl, auth.AccessToken, preview, cancellationToken),

        // Its own target, not the table's: solution import publishes each target once, and a table's plain publish would skip the read-back.
        PublishTarget = preview => $"{preview.Live.Table.LogicalName} ribbon",

        PrintPublished = (_, _) => onPublished(),

        FormatDomainException = (exception, ribbon) => exception switch
        {
            RibbonImportFailedException => $"[red]Import failed:[/] {exception.Message.EscapeMarkup()}",
            SolutionNotFoundException or InvalidDataException or InvalidOperationException or TimeoutException => $"[red]{exception.Message.EscapeMarkup()}[/]",
            _ => null,
        },
    };

    /// <summary>Reads the file; null (reported, so the import fails before anything is read or written) when it can't be read or names no table.</summary>
    private static async Task<RibbonDefinition?> ReadFileAsync(Settings settings, CancellationToken cancellationToken)
    {
        var ribbon = await YamlFileReader.TryReadAsync(settings.Input, "ribbon", RibbonYamlDeserializer.FromYaml, cancellationToken);
        if (ribbon is not null && string.IsNullOrWhiteSpace(ribbon.Table))
        {
            ErrorConsole.Print($"'{settings.Input}' can't be imported. table: the file has no table; add 'table: <logical name>' at the top. Nothing was written.");
            return null;
        }

        return ribbon;
    }

    /// <summary>The plan, the warnings and the diff, or only the errors when the file can't be imported.</summary>
    private static void PrintChanges(RibbonImportPreview preview)
    {
        var merge = preview.Merge;
        if (merge.Errors.Count > 0)
        {
            foreach (var error in merge.Errors)
            {
                ErrorConsole.Print($"  {error.Path}: {error.Message}");
            }

            AnsiConsole.WriteLine();
            return;
        }

        foreach (var item in merge.Plan)
        {
            var owner = item.Owner is null ? "" : $" ({item.Owner})";
            switch (item.Action)
            {
                case RibbonPlanAction.Add:
                    AnsiConsole.MarkupLine($"[green]{$"+ {item.Identity}{owner}".EscapeMarkup()}[/]");
                    break;
                case RibbonPlanAction.Change:
                    AnsiConsole.MarkupLine($"[yellow]{$"* {item.Identity}{owner}".EscapeMarkup()}[/]");
                    break;
                case RibbonPlanAction.Remove:
                    AnsiConsole.MarkupLine($"[red]{$"- remove {item.Identity}".EscapeMarkup()}[/] (live, not in the file)");
                    break;
                case RibbonPlanAction.KeptNotInYaml:
                    // Only without --allow-removals: with it, the merge plans every unclaimed live fragment as Remove.
                    AnsiConsole.MarkupLine($"[yellow]{$"~ would remove {item.Identity}".EscapeMarkup()}[/] (live, not in the file) — kept; pass --allow-removals to remove it");
                    break;
            }
        }

        if (merge.Plan.Count > 0)
        {
            AnsiConsole.WriteLine();
        }

        foreach (var warning in merge.Warnings)
        {
            ErrorConsole.Warn($"Warning: {warning}");
        }

        if (merge.Warnings.Count > 0)
        {
            AnsiConsole.WriteLine();
        }

        DiffConsole.PrintDiff(TextDiff.Compute(DiffConsole.PrettyPrintXml(merge.ComparableLiveDiff.ToString()), DiffConsole.PrettyPrintXml(merge.MergedDiff.ToString())));
        AnsiConsole.WriteLine();
    }

    /// <summary>For a "No changes" line: how many live fragments the file doesn't mention were kept, or null when none.</summary>
    private static string? KeptSummary(RibbonImportPreview preview)
    {
        var kept = preview.Merge.Plan.Where(item => item.Action == RibbonPlanAction.KeptNotInYaml).Select(item => item.Identity).ToList();
        return kept.Count == 0
            ? null
            : $"{kept.Count} live fragment(s) not in the file were kept: {string.Join(", ", kept).EscapeMarkup()}. Pass --allow-removals to remove them.";
    }

    /// <summary>Passes the command's options to the preview, which the shared import runner doesn't know about.</summary>
    private sealed class OptionsAwareImport(IRibbonImportService inner, RibbonImportOptions options) : IImportService<RibbonDefinition, RibbonImportPreview>
    {
        public Task<RibbonImportPreview> PreviewAsync(Uri environmentUrl, string accessToken, RibbonDefinition input, CancellationToken cancellationToken) =>
            inner.PreviewAsync(environmentUrl, accessToken, input, options, cancellationToken);

        public Task ApplyAsync(Uri environmentUrl, string accessToken, RibbonImportPreview preview, CancellationToken cancellationToken) =>
            inner.ApplyAsync(environmentUrl, accessToken, preview, cancellationToken);
    }
}
