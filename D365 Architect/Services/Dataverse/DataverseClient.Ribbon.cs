namespace D365Architect.Services.Dataverse;

/// <summary>
/// The ribbon calls (see <see cref="IDataverseClient"/>'s "Ribbons" section and
/// docs/ribbon-design.md). Not implemented yet: every member throws until the ribbon
/// builders fill them in, each through the private <c>SendAsync(request, timeout, ct)</c>
/// so it keeps its timeout.
/// </summary>
public sealed partial class DataverseClient
{
    public Task<byte[]> RetrieveEntityRibbonAsync(Uri environmentUrl, string accessToken, string entityLogicalName, string locationFilter, CancellationToken cancellationToken) => throw new NotImplementedException();

    public Task<EntitySolutionIdentity?> TryGetEntitySolutionIdentityAsync(Uri environmentUrl, string accessToken, string entityLogicalName, CancellationToken cancellationToken) => throw new NotImplementedException();

    public Task<PublisherIdentity?> TryGetPublisherAsync(Uri environmentUrl, string accessToken, string publisherUniqueName, CancellationToken cancellationToken) => throw new NotImplementedException();

    public Task<PublisherIdentity?> TryGetSolutionPublisherAsync(Uri environmentUrl, string accessToken, string solutionUniqueName, CancellationToken cancellationToken) => throw new NotImplementedException();

    public Task<Guid> CreateSolutionAsync(Uri environmentUrl, string accessToken, string uniqueName, string friendlyName, Guid publisherId, CancellationToken cancellationToken) => throw new NotImplementedException();

    public Task DeleteSolutionAsync(Uri environmentUrl, string accessToken, Guid solutionId, CancellationToken cancellationToken) => throw new NotImplementedException();

    public Task AddSolutionComponentAsync(Uri environmentUrl, string accessToken, Guid componentId, int componentType, string solutionUniqueName, bool addRequiredComponents, bool doNotIncludeSubcomponents, CancellationToken cancellationToken) => throw new NotImplementedException();

    public Task<byte[]> ExportSolutionAsync(Uri environmentUrl, string accessToken, string solutionUniqueName, bool managed, CancellationToken cancellationToken) => throw new NotImplementedException();

    public Task ImportSolutionAsync(Uri environmentUrl, string accessToken, byte[] solutionZip, Guid importJobId, bool overwriteUnmanagedCustomizations, CancellationToken cancellationToken) => throw new NotImplementedException();

    public Task<string?> TryGetImportJobDataAsync(Uri environmentUrl, string accessToken, Guid importJobId, CancellationToken cancellationToken) => throw new NotImplementedException();

    public Task<SolutionEntityMembership> GetSolutionEntityMembershipAsync(Uri environmentUrl, string accessToken, string solutionUniqueName, string entityLogicalName, CancellationToken cancellationToken) => throw new NotImplementedException();
}
