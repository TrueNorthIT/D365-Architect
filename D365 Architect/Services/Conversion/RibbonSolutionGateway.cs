using System.IO.Compression;
using System.Xml.Linq;
using D365Architect.Services.Conversion.Models;
using D365Architect.Services.Dataverse;

namespace D365Architect.Services.Conversion;

/// <summary>
/// <see cref="IRibbonSolutionGateway"/> over <see cref="IDataverseClient"/>: the sequences in
/// <c>docs/ribbon-design.md</c> ("Table diff (read)", "Table diff (write)", "--solution membership").
/// Every temporary solution it makes is named <c>tn_ribbon_&lt;8 hex&gt;</c>, so an orphan left by a
/// crash can be found with <c>startswith(uniquename,'tn_ribbon_')</c>, and is deleted in a
/// <c>finally</c>.
/// </summary>
public sealed class RibbonSolutionGateway(IDataverseClient dataverseClient) : IRibbonSolutionGateway
{
    /// <summary>The unique-name prefix of every temporary solution (docs/ribbon-design.md, open question 16).</summary>
    public const string TemporarySolutionPrefix = "tn_ribbon_";

    /// <summary>The unique name of the solution every environment has; its publisher is the read-only fallback (open question 15).</summary>
    private const string DefaultSolutionUniqueName = "Default";

    // componenttype 1 = Entity, per the solutioncomponent componenttype option set:
    // https://learn.microsoft.com/power-apps/developer/data-platform/reference/entities/solutioncomponent
    private const int EntityComponentType = 1;

    public async Task<PublisherIdentity> ResolvePublisherAsync(Uri environmentUrl, string accessToken, string? solutionUniqueName, string? publisherUniqueName, bool forWrite, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(solutionUniqueName))
        {
            return await dataverseClient.TryGetSolutionPublisherAsync(environmentUrl, accessToken, solutionUniqueName, cancellationToken)
                ?? throw new SolutionNotFoundException(solutionUniqueName);
        }

        if (!string.IsNullOrWhiteSpace(publisherUniqueName))
        {
            return await dataverseClient.TryGetPublisherAsync(environmentUrl, accessToken, publisherUniqueName, cancellationToken)
                ?? throw new InvalidDataException($"No publisher named '{publisherUniqueName}' was found in this environment.");
        }

        if (forWrite)
        {
            throw new InvalidOperationException(
                "--publisher is required when --solution isn't given: the ribbon is written through a temporary solution, which needs the publisher of the layer it changes.");
        }

        return await dataverseClient.TryGetSolutionPublisherAsync(environmentUrl, accessToken, DefaultSolutionUniqueName, cancellationToken)
            ?? throw new SolutionNotFoundException(DefaultSolutionUniqueName);
    }

    public async Task<IReadOnlyDictionary<string, LiveTableRibbon>> ReadTableRibbonsAsync(Uri environmentUrl, string accessToken, IReadOnlyList<string> tableLogicalNames, PublisherIdentity publisher, CancellationToken cancellationToken)
    {
        // Every table is resolved first, so a missing one is reported before anything is created.
        var identities = new List<EntitySolutionIdentity>();
        foreach (var tableLogicalName in tableLogicalNames)
        {
            identities.Add(await dataverseClient.TryGetEntitySolutionIdentityAsync(environmentUrl, accessToken, tableLogicalName, cancellationToken)
                ?? throw new InvalidDataException($"Table '{tableLogicalName}' was not found in this environment."));
        }

        var temporaryName = NewTemporarySolutionName();
        var temporaryId = await dataverseClient.CreateSolutionAsync(environmentUrl, accessToken, temporaryName, $"d365architect ribbon ({temporaryName})", publisher.PublisherId, cancellationToken);
        byte[] exportedZip;
        try
        {
            foreach (var identity in identities)
            {
                await dataverseClient.AddSolutionComponentAsync(environmentUrl, accessToken, identity.MetadataId, EntityComponentType, temporaryName,
                    addRequiredComponents: false, doNotIncludeSubcomponents: true, cancellationToken);
            }

            exportedZip = await dataverseClient.ExportSolutionAsync(environmentUrl, accessToken, temporaryName, managed: false, cancellationToken);
        }
        finally
        {
            await dataverseClient.DeleteSolutionAsync(environmentUrl, accessToken, temporaryId, CancellationToken.None);
        }

        var exportedTables = RibbonSolutionPackage.ReadTables(exportedZip);
        var result = new Dictionary<string, LiveTableRibbon>(StringComparer.OrdinalIgnoreCase);
        foreach (var identity in identities)
        {
            var exported = exportedTables.GetValueOrDefault(identity.SchemaName)
                ?? throw new InvalidDataException($"The export of '{temporaryName}' has no entry for table '{identity.LogicalName}' ({identity.SchemaName}).");
            result[identity.LogicalName] = new LiveTableRibbon(identity, exported.RibbonDiffXml, exported, exportedZip);
        }

        return result;
    }

    public async Task<EffectiveRibbon> GetEffectiveRibbonAsync(Uri environmentUrl, string accessToken, string tableLogicalName, string location, CancellationToken cancellationToken)
    {
        var compressed = await dataverseClient.RetrieveEntityRibbonAsync(environmentUrl, accessToken, tableLogicalName, RibbonLocations.ToLocationFilter(location), cancellationToken);
        return EffectiveRibbonParser.Parse(EffectiveRibbonParser.Decompress(compressed), location);
    }

    public async Task WriteTableRibbonAsync(Uri environmentUrl, string accessToken, LiveTableRibbon table, XElement mergedDiff, CancellationToken cancellationToken)
    {
        var package = RibbonSolutionPackage.BuildImportPackage(table.ExportedSolutionZip, new Dictionary<string, XElement>(StringComparer.Ordinal) { [table.Table.SchemaName] = mergedDiff });
        var temporaryName = SolutionUniqueNameOf(package);
        var importJobId = Guid.NewGuid();
        try
        {
            try
            {
                await dataverseClient.ImportSolutionAsync(environmentUrl, accessToken, package, importJobId, overwriteUnmanagedCustomizations: true, cancellationToken);
            }
            catch (HttpRequestException requestFailure)
            {
                throw new RibbonImportFailedException($"Dataverse rejected the ribbon import for '{table.Table.LogicalName}': {requestFailure.Message}");
            }

            var jobData = await dataverseClient.TryGetImportJobDataAsync(environmentUrl, accessToken, importJobId, cancellationToken)
                ?? throw new RibbonImportFailedException($"The import job {importJobId} for '{table.Table.LogicalName}' could not be read, so the import can't be confirmed.");
            var (succeeded, error) = RibbonSolutionPackage.ReadImportJobResult(jobData);
            if (!succeeded)
            {
                throw new RibbonImportFailedException($"Dataverse did not apply the ribbon import for '{table.Table.LogicalName}': {error ?? "the import job did not report success."}");
            }
        }
        finally
        {
            // The import re-creates the temporary solution named in solution.xml (live, open question 16), on success and on a job failure alike.
            await DeleteSolutionIfPresentAsync(environmentUrl, accessToken, temporaryName);
        }
    }

    public Task<SolutionEntityMembership> GetSolutionMembershipAsync(Uri environmentUrl, string accessToken, EntitySolutionIdentity table, string solutionUniqueName, CancellationToken cancellationToken) =>
        dataverseClient.GetSolutionEntityMembershipAsync(environmentUrl, accessToken, solutionUniqueName, table.LogicalName, cancellationToken);

    public Task EnsureTableRibbonInSolutionAsync(Uri environmentUrl, string accessToken, EntitySolutionIdentity table, string solutionUniqueName, CancellationToken cancellationToken) =>
        // Live (open question 1): the ribbon travels with the table component, and type 1 without subcomponents adds only Name, EntityInfo and RibbonDiffXml.
        dataverseClient.AddSolutionComponentAsync(environmentUrl, accessToken, table.MetadataId, EntityComponentType, solutionUniqueName,
            addRequiredComponents: false, doNotIncludeSubcomponents: true, cancellationToken);

    private async Task DeleteSolutionIfPresentAsync(Uri environmentUrl, string accessToken, string solutionUniqueName)
    {
        var solutionId = await dataverseClient.TryGetSolutionIdAsync(environmentUrl, accessToken, solutionUniqueName, CancellationToken.None);
        if (solutionId is { } existingId)
        {
            await dataverseClient.DeleteSolutionAsync(environmentUrl, accessToken, existingId, CancellationToken.None);
        }
    }

    private static string NewTemporarySolutionName() => TemporarySolutionPrefix + Guid.NewGuid().ToString("N")[..8];

    /// <summary>The <c>SolutionManifest/UniqueName</c> in a package's <c>solution.xml</c>: the solution an import of it creates.</summary>
    private static string SolutionUniqueNameOf(byte[] solutionZip)
    {
        using var archive = new ZipArchive(new MemoryStream(solutionZip), ZipArchiveMode.Read);
        var entry = archive.GetEntry("solution.xml") ?? throw new InvalidDataException("The ribbon import package has no solution.xml.");
        using var stream = entry.Open();
        var manifest = XDocument.Load(stream).Root?.Element("SolutionManifest");
        return (string?)manifest?.Element("UniqueName") ?? throw new InvalidDataException("The ribbon import package's solution.xml names no solution.");
    }
}
