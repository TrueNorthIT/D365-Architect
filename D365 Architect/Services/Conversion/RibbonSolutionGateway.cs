using System.Xml.Linq;
using D365Architect.Services.Dataverse;

namespace D365Architect.Services.Conversion;

/// <summary>
/// <see cref="IRibbonSolutionGateway"/> over <see cref="IDataverseClient"/>. Not implemented yet: every member
/// throws until the ribbon import is built (sequences in <c>docs/ribbon-design.md</c>, "Dataverse read and write").
/// </summary>
public sealed class RibbonSolutionGateway(IDataverseClient dataverseClient) : IRibbonSolutionGateway
{
    public Task<PublisherIdentity> ResolvePublisherAsync(Uri environmentUrl, string accessToken, string? solutionUniqueName, string? publisherUniqueName, bool forWrite, CancellationToken cancellationToken) => throw new NotImplementedException();

    public Task<IReadOnlyDictionary<string, LiveTableRibbon>> ReadTableRibbonsAsync(Uri environmentUrl, string accessToken, IReadOnlyList<string> tableLogicalNames, PublisherIdentity publisher, CancellationToken cancellationToken) => throw new NotImplementedException();

    public Task<EffectiveRibbon> GetEffectiveRibbonAsync(Uri environmentUrl, string accessToken, string tableLogicalName, string location, CancellationToken cancellationToken) => throw new NotImplementedException();

    public Task WriteTableRibbonAsync(Uri environmentUrl, string accessToken, LiveTableRibbon table, XElement mergedDiff, CancellationToken cancellationToken) => throw new NotImplementedException();

    public Task<SolutionEntityMembership> GetSolutionMembershipAsync(Uri environmentUrl, string accessToken, EntitySolutionIdentity table, string solutionUniqueName, CancellationToken cancellationToken) => throw new NotImplementedException();

    public Task EnsureTableRibbonInSolutionAsync(Uri environmentUrl, string accessToken, EntitySolutionIdentity table, string solutionUniqueName, CancellationToken cancellationToken) => throw new NotImplementedException();
}
