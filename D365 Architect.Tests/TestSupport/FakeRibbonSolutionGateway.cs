using System.Xml.Linq;
using D365Architect.Services.Conversion;
using D365Architect.Services.Dataverse;

namespace D365Architect.Tests.TestSupport;

/// <summary>
/// A hand-written <see cref="IRibbonSolutionGateway"/> for the command and import-service tests: one table (<c>tn_example</c>, fixtures
/// from <see cref="RibbonFixtures"/>) whose live diff is <see cref="LiveDiff"/>, and a record of every call. It follows the interface's
/// documented contract (<see cref="ResolvePublisherAsync"/> refuses a write with neither solution nor publisher; an unknown table is an
/// <see cref="InvalidDataException"/> naming it), so a command test sees what the real gateway would give it. A successful write is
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

    /// <summary>When set, <see cref="WriteTableRibbonAsync"/> throws this instead of writing, as a rejected import does.</summary>
    public Exception? WriteFailure { get; set; }

    /// <summary>When true a write is accepted but not applied: later reads still return the old diff.</summary>
    public bool WritesAreIgnored { get; set; }

    public List<(string? Solution, string? Publisher, bool ForWrite)> ResolveCalls { get; } = [];
    public List<IReadOnlyList<string>> ReadCalls { get; } = [];
    public List<(string Table, string Location)> EffectiveCalls { get; } = [];
    public List<(string Table, XElement Diff)> Written { get; } = [];
    public List<(string Table, string Solution)> MembershipCalls { get; } = [];
    public List<(string Table, string Solution)> EnsureCalls { get; } = [];

    public Task<PublisherIdentity> ResolvePublisherAsync(Uri environmentUrl, string accessToken, string? solutionUniqueName, string? publisherUniqueName, bool forWrite, CancellationToken cancellationToken)
    {
        ResolveCalls.Add((solutionUniqueName, publisherUniqueName, forWrite));
        if (solutionUniqueName is null && publisherUniqueName is null && forWrite)
        {
            throw new InvalidOperationException("--publisher is required when --solution isn't given");
        }

        return Task.FromResult(RibbonFixtures.Publisher with { UniqueName = publisherUniqueName ?? solutionUniqueName ?? "default" });
    }

    public Task<IReadOnlyDictionary<string, LiveTableRibbon>> ReadTableRibbonsAsync(Uri environmentUrl, string accessToken, IReadOnlyList<string> tableLogicalNames, PublisherIdentity publisher, CancellationToken cancellationToken)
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

    public Task WriteTableRibbonAsync(Uri environmentUrl, string accessToken, LiveTableRibbon table, XElement mergedDiff, CancellationToken cancellationToken)
    {
        if (WriteFailure is not null)
        {
            throw WriteFailure;
        }

        Written.Add((table.Table.LogicalName, mergedDiff));
        if (!WritesAreIgnored)
        {
            LiveDiff = mergedDiff;
        }

        return Task.CompletedTask;
    }

    public Task<SolutionEntityMembership> GetSolutionMembershipAsync(Uri environmentUrl, string accessToken, EntitySolutionIdentity table, string solutionUniqueName, CancellationToken cancellationToken)
    {
        MembershipCalls.Add((table.LogicalName, solutionUniqueName));
        return Task.FromResult(Membership);
    }

    public Task EnsureTableRibbonInSolutionAsync(Uri environmentUrl, string accessToken, EntitySolutionIdentity table, string solutionUniqueName, CancellationToken cancellationToken)
    {
        EnsureCalls.Add((table.LogicalName, solutionUniqueName));
        return Task.CompletedTask;
    }

    private static string SchemaNameOf(string logicalName) => logicalName == RibbonFixtures.Table ? RibbonFixtures.SchemaName : logicalName;
}
