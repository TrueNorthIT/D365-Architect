using Spectre.Console;

namespace D365Architect.Commands.Solution;

/// <summary>One file `solution import` will preview: its path (for error messages) and how to preview it.</summary>
/// <param name="Path">The YAML file's path.</param>
/// <param name="PreviewAsync">Previews the file without prompting or writing; the bool is whether to print "No changes" if it's unchanged.</param>
public sealed record SolutionImportItem(string Path, Func<bool, CancellationToken, Task<PreparedImport>> PreviewAsync);

/// <summary>
/// The preview-all → confirm-once → apply-all flow behind `solution import`.
/// Every item is previewed first (<see cref="PreviewAsync"/>: diffs printed as
/// they go, unchanged ones silent unless <c>verbose</c>); then
/// <see cref="ConfirmAndApplyAsync"/> asks one question covering every
/// changed asset and applies them. <see cref="RunAsync"/> does both for a
/// list known up front; <c>solution import</c> previews one step at a time
/// as <see cref="Services.Conversion.SolutionImportOrchestrator"/> hands them
/// over, then confirms once at the end.
///
/// Failures: an item whose preview fails (or is refused by its own safety
/// gate, e.g. a form schema violation) is reported and never applied, but
/// doesn't stop the others being previewed. After the prompt the remaining
/// changed assets are still applied (same "one bad file doesn't block the
/// rest" behaviour as before); the prompt says how many failed and will be
/// skipped, and the exit code is non-zero if anything failed. There's no
/// cross-asset rollback.
///
/// Publishing waits until every change is applied, then publishes each
/// table (and the global choices) that had a change applied once, since a
/// table's publish is slow and covers all of its views and forms. A table
/// whose publish fails is reported and the rest still publish.
///
/// Once publishing has finished, every applied change that kept items for want
/// of <c>--allow-removals</c> is listed, one heading per form, so the run
/// doesn't end with those items scrolled out of view in the diffs above.
/// </summary>
public sealed class SolutionImportFlow(bool verbose)
{
    private readonly List<(SolutionImportItem Item, PreparedImport Prepared)> _changed = [];
    private readonly HashSet<string> _unchangedPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<PendingPublish> _publishes = [];
    private readonly List<KeptItems> _keptItems = [];
    private int _unchanged;
    private int _failed;
    private int _skipped;
    private int _publishFailed;

    public static async Task<int> RunAsync(IReadOnlyList<SolutionImportItem> items, bool yes, bool whatIf, bool verbose, Func<string, bool>? confirm, CancellationToken cancellationToken)
    {
        var flow = new SolutionImportFlow(verbose);
        foreach (var item in items)
        {
            await flow.PreviewAsync(item, cancellationToken);
        }

        return await flow.ConfirmAndApplyAsync(yes, whatIf, confirm, cancellationToken);
    }

    /// <summary>Previews one item and holds on to it if it changed. Never prompts or writes; an exception is reported as a failure.</summary>
    public async Task<ImportOutcome> PreviewAsync(SolutionImportItem item, CancellationToken cancellationToken)
    {
        PreparedImport prepared;
        try
        {
            prepared = await item.PreviewAsync(verbose, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            ErrorConsole.Print($"'{item.Path}' failed: {ex.Message}");
            prepared = PreparedImport.Failed;
        }

        switch (prepared.Outcome)
        {
            case ImportOutcome.Changed:
                _changed.Add((item, prepared));
                break;
            case ImportOutcome.Unchanged:
                _unchanged++;
                _unchangedPaths.Add(item.Path);
                break;
            default:
                _failed++;
                break;
        }

        if (prepared.Outcome != ImportOutcome.Unchanged || prepared.PrintedOutput)
        {
            AnsiConsole.WriteLine();
        }

        return prepared.Outcome;
    }

    /// <summary>Adds a publish for something already written outside the flow (a table the create stage created), to run with the others once every change is applied.</summary>
    public void AddPublish(PendingPublish publish) => _publishes.Add(publish);

    /// <summary>Counts an asset that was never previewed (its table would be created first under <c>--whatif</c>), for the summary.</summary>
    public void CountSkipped() => _skipped++;

    /// <summary>
    /// Fails an item already previewed (changed or unchanged) because of something only visible across items - e.g. two security files
    /// disagreeing about one privilege. A failed item is never applied and counts as failed in the summary and exit code.
    /// </summary>
    public void MarkFailed(string path)
    {
        var index = _changed.FindIndex(c => string.Equals(c.Item.Path, path, StringComparison.OrdinalIgnoreCase));
        if (index >= 0)
        {
            _changed.RemoveAt(index);
            _failed++;
        }
        else if (_unchangedPaths.Remove(path))
        {
            _unchanged--;
            _failed++;
        }
    }

    /// <summary>Asks once (unless <c>yes</c>; never under <c>whatIf</c>) and applies every changed asset previewed so far. Returns the exit code.</summary>
    public async Task<int> ConfirmAndApplyAsync(bool yes, bool whatIf, Func<string, bool>? confirm, CancellationToken cancellationToken)
    {
        confirm ??= message => AnsiConsole.Confirm(message, defaultValue: false);

        if (_changed.Count == 0)
        {
            await PublishAsync(cancellationToken);
            PrintSummary(0, written: true);
            return ExitCode;
        }

        if (whatIf)
        {
            AnsiConsole.MarkupLine("[grey]--whatif: nothing was written.[/]");
            PrintSummary(_changed.Count, written: false);
            return ExitCode;
        }

        if (!yes)
        {
            var prompt = $"Import {_changed.Count} change{(_changed.Count == 1 ? "" : "s")}?"
                + (_failed > 0 ? $" ({_failed} failed and will be skipped)" : "");
            if (!confirm(prompt))
            {
                AnsiConsole.MarkupLine("[yellow]Aborted.[/] Nothing was written.");
                PrintSummary(_changed.Count, written: false);
                return ExitCode;
            }
        }

        var applied = 0;
        foreach (var (item, prepared) in _changed)
        {
            bool ok;
            try
            {
                ok = await prepared.ApplyAsync!(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                ErrorConsole.Print($"'{item.Path}' failed: {ex.Message}");
                ok = false;
            }

            if (ok)
            {
                applied++;
                if (prepared.Publish is { } publish)
                {
                    _publishes.Add(publish);
                }

                if (prepared.KeptItems is { } keptItems)
                {
                    _keptItems.Add(keptItems);
                }
            }
            else
            {
                _failed++;
            }

            AnsiConsole.WriteLine();
        }

        await PublishAsync(cancellationToken);
        PrintKeptItems();
        PrintSummary(applied, written: true);
        return ExitCode;
    }

    /// <summary>Lists what the applied changes kept for want of <c>--allow-removals</c>: a heading per form, then its kept-items line.</summary>
    private void PrintKeptItems()
    {
        if (_keptItems.Count == 0)
        {
            return;
        }

        foreach (var keptItems in _keptItems)
        {
            AnsiConsole.MarkupLine($"[bold]Kept in {keptItems.Subject.EscapeMarkup()}:[/]");
            ImportRunner.PrintKeptItems(keptItems);
        }

        AnsiConsole.WriteLine();
    }

    /// <summary>Publishes each target once, in the order its first change was applied.</summary>
    private async Task PublishAsync(CancellationToken cancellationToken)
    {
        var publishes = _publishes.DistinctBy(p => p.Target, StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var publish in publishes)
        {
            bool ok;
            try
            {
                ok = await publish.PublishAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                ErrorConsole.Print($"Publishing '{publish.Target}' failed: {ex.Message}");
                ok = false;
            }

            if (!ok)
            {
                _publishFailed++;
            }
        }

        if (publishes.Count > 0)
        {
            AnsiConsole.WriteLine();
        }
    }

    private int ExitCode => _failed == 0 && _publishFailed == 0 ? 0 : 1;

    // Written is false after --whatif or an aborted prompt, where nothing was applied: the count is what would change.
    private void PrintSummary(int changed, bool written)
    {
        var colour = ExitCode == 0 ? "green" : "yellow";
        var changedText = written ? $"{changed} changed" : $"{changed} would change";
        var skippedText = _skipped > 0 ? $", {_skipped} skipped" : "";
        var publishFailedText = _publishFailed > 0 ? $", {_publishFailed} failed to publish" : "";
        AnsiConsole.MarkupLine($"[{colour}]{changedText}, {_unchanged} unchanged, {_failed} failed{skippedText}{publishFailedText}[/]");
    }
}
