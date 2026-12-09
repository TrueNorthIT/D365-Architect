using System.Xml.Linq;
using D365Architect.Services.Conversion;
using D365Architect.Services.Dataverse;

namespace D365Architect.Tests.TestSupport;

/// <summary>
/// A hand-written <see cref="IRibbonSolutionGateway"/> for the command and import-service tests: one table (<c>tn_example</c>, fixtures
/// from <see cref="RibbonFixtures"/>) whose live diff is <see cref="LiveDiff"/>, and a record of every call. It follows the interface's
/// documented contract (an unknown table is an <see cref="InvalidDataException"/> naming it), so a command test sees what the real gateway would give it. A successful write is
/// visible to the next read at once (as if published); set <see cref="WritesAreIgnored"/> to model an import Dataverse reports as a
/// success but does not apply. How the real gateway talks to Dataverse is covered by <c>RibbonSolutionGatewayTests</c> against
/// <see cref="FakeDataverseClient"/>.
/// </summary>
internal sealed class FakeRibbonSolutionGateway : IRibbonSolutionGateway
{
    public XElement LiveDiff { get; set; } = RibbonFixtures.EmptyDiff();

    /// <summary>False when the table doesn't exist: reads throw <see cref="InvalidDataException"/>.</summary>
    public bool TableExists { get; set; } = true;

    /// <summary>The effective ribbons to answer with; the fixtures when unset. Key: location.</summary>
    public Func<string, EffectiveRibbon>? Effective { get; set; }

    /// <summary>True when the effective ribbon fixtures already include <c>live_diff_full.xml</c>.</summary>
    public bool EffectiveIncludesLiveDiff { get; set; }

    public SolutionEntityMembership Membership { get; set; } = new(IsInSolution: false, RootComponentBehavior: null);

    /// <summary>When set, every <see cref="WriteTableRibbonAsync"/> throws this instead of writing, as a rejected import does.</summary>
    public Exception? WriteFailure { get; set; }

    /// <summary>When set, only the first <see cref="WriteTableRibbonAsync"/> throws this; later writes (the reset) succeed.</summary>
    public Exception? FirstWriteFailure { get; set; }

    /// <summary>When true a write is accepted but not applied: later reads still return the old diff.</summary>
    public bool WritesAreIgnored { get; set; }

    /// <summary>When set, <see cref="GetSolutionMembershipAsync"/> throws this once a write has been attempted (the check after the write), as a failing Dataverse call does. The check in preview, before any write, still answers.</summary>
    public Exception? MembershipCheckAfterWriteFailure { get; set; }

    /// <summary>When set, <see cref="EnsureTableRibbonInSolutionAsync"/> throws this instead of adding the table to the solution.</summary>
    public Exception? EnsureFailure { get; set; }

    /// <summary>
    /// Runs when <see cref="GetSolutionMembershipAsync"/> is called once a write has been attempted (the check after the write), before the token is looked at: a test
    /// cancels its token here to model Ctrl+C arriving during that check. A cancelled token then throws <see cref="OperationCanceledException"/>, as an HTTP call does.
    /// </summary>
    public Action? OnMembershipCheckAfterWrite { get; set; }

    /// <summary>
    /// Runs at the start of every <see cref="EnsureTableRibbonInSolutionAsync"/>, before the token is looked at: a test cancels its token here to model Ctrl+C arriving
    /// while the table is added to the solution. A cancelled token then throws <see cref="OperationCanceledException"/>, as an HTTP call does.
    /// </summary>
    public Action? OnEnsureTableRibbonInSolution { get; set; }

    /// <summary>Runs at the start of every <see cref="WriteTableRibbonAsync"/>, given the attempt's number (1 for the first), before the token is looked at: a test cancels its token here to model Ctrl+C arriving while the write is in flight.</summary>
    public Action<int>? OnWriteStarted { get; set; }

    /// <summary>What <see cref="WaitForImportJobToFinishAsync"/> answers: whether the import job reports finished in time.</summary>
    public bool ImportJobFinishes { get; set; } = true;

    /// <summary>One call of <see cref="WriteTableRibbonAsync"/>: the diff it carried, its job id, and the token it was given.</summary>
    /// <param name="TokenCanBeCancelled">Whether the token could be cancelled at all (a bounded token can; <see cref="CancellationToken.None"/> can't).</param>
    /// <param name="TokenWasCancelled">Whether the token was already cancelled when the write began.</param>
    /// <param name="Succeeded">Whether the write was applied.</param>
    public sealed record WriteAttempt(string Table, XElement Diff, Guid ImportJobId, bool TokenCanBeCancelled, bool TokenWasCancelled, bool Succeeded);

    /// <summary>One call of <see cref="WaitForImportJobToFinishAsync"/>.</summary>
    public sealed record ImportJobWait(Guid ImportJobId, TimeSpan MaximumWait, bool TokenWasCancelled);

    public List<IReadOnlyList<string>> ReadCalls { get; } = [];
    public List<(string Table, string Location)> EffectiveCalls { get; } = [];
    public List<(string Table, XElement Diff)> Written { get; } = [];
    public List<WriteAttempt> WriteAttempts { get; } = [];
    public List<ImportJobWait> ImportJobWaits { get; } = [];
    public List<(string Table, string Solution)> MembershipCalls { get; } = [];
    public List<(string Table, string Solution)> EnsureCalls { get; } = [];

    public Task<IReadOnlyDictionary<string, LiveTableRibbon>> ReadTableRibbonsAsync(Uri environmentUrl, string accessToken, IReadOnlyList<string> tableLogicalNames, CancellationToken cancellationToken)
    {
        ReadCalls.Add(tableLogicalNames);
        if (!TableExists)
        {
            throw new InvalidDataException($"The table '{tableLogicalNames[0]}' doesn't exist in this environment.");
        }

        IReadOnlyDictionary<string, LiveTableRibbon> result = tableLogicalNames.ToDictionary(name => name, name => RibbonFixtures.LiveTable(LiveDiff, name, SchemaNameOf(name)), StringComparer.OrdinalIgnoreCase);
        return Task.FromResult(result);
    }

    public Task<EffectiveRibbon> GetEffectiveRibbonAsync(Uri environmentUrl, string accessToken, string tableLogicalName, string location, CancellationToken cancellationToken)
    {
        EffectiveCalls.Add((tableLogicalName, location));
        return Task.FromResult(Effective?.Invoke(location) ?? RibbonFixtures.Effective(location, EffectiveIncludesLiveDiff));
    }

    /// <summary>
    /// Writes as a solution import would. A cancelled token throws <see cref="OperationCanceledException"/>, as an HTTP call does;
    /// <see cref="WriteFailure"/> fails every write and <see cref="FirstWriteFailure"/> only the first. Every attempt, failed or not, is
    /// in <see cref="WriteAttempts"/>.
    /// </summary>
    public Task WriteTableRibbonAsync(Uri environmentUrl, string accessToken, LiveTableRibbon table, XElement mergedDiff, Guid importJobId, CancellationToken cancellationToken)
    {
        var isFirst = WriteAttempts.Count == 0;
        OnWriteStarted?.Invoke(WriteAttempts.Count + 1);
        var failure = cancellationToken.IsCancellationRequested
            ? new OperationCanceledException(cancellationToken)
            : WriteFailure ?? (isFirst ? FirstWriteFailure : null);
        WriteAttempts.Add(new WriteAttempt(table.Table.LogicalName, new XElement(mergedDiff), importJobId, cancellationToken.CanBeCanceled, cancellationToken.IsCancellationRequested, failure is null));
        if (failure is not null)
        {
            throw failure;
        }

        Written.Add((table.Table.LogicalName, mergedDiff));
        if (!WritesAreIgnored)
        {
            LiveDiff = mergedDiff;
        }

        return Task.CompletedTask;
    }

    public Task<bool> WaitForImportJobToFinishAsync(Uri environmentUrl, string accessToken, Guid importJobId, TimeSpan maximumWait, CancellationToken cancellationToken)
    {
        ImportJobWaits.Add(new ImportJobWait(importJobId, maximumWait, cancellationToken.IsCancellationRequested));
        return Task.FromResult(ImportJobFinishes);
    }

    public Task<SolutionEntityMembership> GetSolutionMembershipAsync(Uri environmentUrl, string accessToken, EntitySolutionIdentity table, string solutionUniqueName, CancellationToken cancellationToken)
    {
        MembershipCalls.Add((table.LogicalName, solutionUniqueName));
        if (WriteAttempts.Count > 0 && OnMembershipCheckAfterWrite is not null)
        {
            OnMembershipCheckAfterWrite();
            cancellationToken.ThrowIfCancellationRequested();
        }

        if (MembershipCheckAfterWriteFailure is not null && WriteAttempts.Count > 0)
        {
            throw MembershipCheckAfterWriteFailure;
        }

        return Task.FromResult(Membership);
    }

    public Task EnsureTableRibbonInSolutionAsync(Uri environmentUrl, string accessToken, EntitySolutionIdentity table, string solutionUniqueName, CancellationToken cancellationToken)
    {
        EnsureCalls.Add((table.LogicalName, solutionUniqueName));
        if (OnEnsureTableRibbonInSolution is not null)
        {
            OnEnsureTableRibbonInSolution();
            cancellationToken.ThrowIfCancellationRequested();
        }

        if (EnsureFailure is not null)
        {
            throw EnsureFailure;
        }

        return Task.CompletedTask;
    }

    private static string SchemaNameOf(string logicalName) => logicalName == RibbonFixtures.Table ? RibbonFixtures.SchemaName : logicalName;
}
