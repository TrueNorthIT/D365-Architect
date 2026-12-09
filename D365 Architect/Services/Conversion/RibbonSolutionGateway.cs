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
/// <c>finally</c>. A failed delete is reported to <see cref="IRibbonWarningReporter"/>, naming the
/// solution, and never replaces the read's or write's own outcome.
/// </summary>
public sealed class RibbonSolutionGateway(IDataverseClient dataverseClient, IRibbonWarningReporter warnings) : IRibbonSolutionGateway
{
    /// <summary>The unique-name prefix of every temporary solution (docs/ribbon-design.md, open question 16).</summary>
    public const string TemporarySolutionPrefix = "tn_ribbon_";

    /// <summary>The unique name of the solution every environment has; its publisher is the one every temporary solution is created under (open question 15).</summary>
    private const string DefaultSolutionUniqueName = "Default";

    public async Task<IReadOnlyDictionary<string, LiveTableRibbon>> ReadTableRibbonsAsync(Uri environmentUrl, string accessToken, IReadOnlyList<string> tableLogicalNames, CancellationToken cancellationToken)
    {
        // Every table is resolved first, so a missing one is reported before anything is created.
        var identities = new List<EntitySolutionIdentity>();
        foreach (var tableLogicalName in tableLogicalNames)
        {
            identities.Add(await dataverseClient.TryGetEntitySolutionIdentityAsync(environmentUrl, accessToken, tableLogicalName, cancellationToken)
                ?? throw new InvalidDataException($"Table '{tableLogicalName}' was not found in this environment."));
        }

        // The publisher makes no difference to what is read or written (live, open question 15), so every temporary
        // solution, and the package a write builds from its export, uses the Default solution's publisher.
        var publisher = await dataverseClient.TryGetSolutionPublisherAsync(environmentUrl, accessToken, DefaultSolutionUniqueName, cancellationToken)
            ?? throw new SolutionNotFoundException(DefaultSolutionUniqueName);

        var temporaryName = NewTemporarySolutionName();
        var temporaryId = await dataverseClient.CreateSolutionAsync(environmentUrl, accessToken, temporaryName, $"d365architect ribbon ({temporaryName})", publisher.PublisherId, cancellationToken);
        byte[] exportedZip;
        try
        {
            foreach (var identity in identities)
            {
                await dataverseClient.AddSolutionComponentAsync(environmentUrl, accessToken, identity.MetadataId, SolutionComponentTypes.Entity, temporaryName,
                    addRequiredComponents: false, doNotIncludeSubcomponents: true, cancellationToken);
            }

            exportedZip = await dataverseClient.ExportSolutionAsync(environmentUrl, accessToken, temporaryName, managed: false, cancellationToken);
        }
        finally
        {
            await DeleteTemporarySolutionAsync(temporaryName, () => dataverseClient.DeleteSolutionAsync(environmentUrl, accessToken, temporaryId, CancellationToken.None));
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

    public async Task WriteTableRibbonAsync(Uri environmentUrl, string accessToken, LiveTableRibbon table, XElement mergedDiff, Guid importJobId, CancellationToken cancellationToken)
    {
        var package = RibbonSolutionPackage.BuildImportPackage(table.ExportedSolutionZip, new Dictionary<string, XElement>(StringComparer.Ordinal) { [table.Table.SchemaName] = mergedDiff });
        var temporaryName = SolutionUniqueNameOf(package);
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

            string? jobData;
            try
            {
                jobData = await dataverseClient.TryGetImportJobDataAsync(environmentUrl, accessToken, importJobId, cancellationToken);
            }
            catch (Exception readFailure) when (readFailure is System.Text.Json.JsonException or FormatException or InvalidDataException)
            {
                // The import was sent, but what came back for its job can't be parsed: its outcome is unknown, as after a failed job read over HTTP.
                throw new RibbonImportFailedException(
                    $"The import job {importJobId} for '{table.Table.LogicalName}' could not be parsed ({readFailure.Message}), so the import can't be confirmed.", readFailure)
                {
                    OutcomeUnknown = true,
                };
            }

            if (jobData is null)
            {
                throw new RibbonImportFailedException($"The import job {importJobId} for '{table.Table.LogicalName}' could not be read, so the import can't be confirmed.");
            }

            var (succeeded, error) = RibbonSolutionPackage.ReadImportJobResult(jobData);
            if (!succeeded)
            {
                throw new RibbonImportFailedException($"Dataverse did not apply the ribbon import for '{table.Table.LogicalName}': {error ?? "the import job did not report success."}");
            }
        }
        finally
        {
            // The import re-creates the temporary solution named in solution.xml (live, open question 16), on success and on a job failure alike.
            await DeleteTemporarySolutionAsync(temporaryName, () => DeleteSolutionIfPresentAsync(environmentUrl, accessToken, temporaryName));
        }
    }

    /// <summary>How long <see cref="WaitForImportJobToFinishAsync"/> waits between checks of the job.</summary>
    internal TimeSpan ImportJobPollInterval { get; init; } = TimeSpan.FromSeconds(5);

    public async Task<bool> WaitForImportJobToFinishAsync(Uri environmentUrl, string accessToken, Guid importJobId, TimeSpan maximumWait, CancellationToken cancellationToken)
    {
        var deadline = DateTimeOffset.UtcNow + maximumWait;
        while (true)
        {
            try
            {
                if (await dataverseClient.TryGetImportJobStatusAsync(environmentUrl, accessToken, importJobId, cancellationToken) is { IsFinished: true })
                {
                    return true;
                }
            }
            catch (Exception readFailure) when (readFailure is HttpRequestException or TimeoutException or FormatException or System.Text.Json.JsonException)
            {
                // Not readable, or not parseable (a malformed response), this time: the status is unknown and the job is not confirmed
                // finished, so keep checking until the deadline. The caller is handling the import's own error and must not get this one.
            }

            if (DateTimeOffset.UtcNow + ImportJobPollInterval > deadline)
            {
                return false;
            }

            await Task.Delay(ImportJobPollInterval, cancellationToken);
        }
    }

    public Task<SolutionEntityMembership> GetSolutionMembershipAsync(Uri environmentUrl, string accessToken, EntitySolutionIdentity table, string solutionUniqueName, CancellationToken cancellationToken) =>
        dataverseClient.GetSolutionEntityMembershipAsync(environmentUrl, accessToken, solutionUniqueName, table.LogicalName, cancellationToken);

    public Task EnsureTableRibbonInSolutionAsync(Uri environmentUrl, string accessToken, EntitySolutionIdentity table, string solutionUniqueName, CancellationToken cancellationToken) =>
        // Live (open question 1): the ribbon travels with the table component, and type 1 without subcomponents adds only Name, EntityInfo and RibbonDiffXml.
        dataverseClient.AddSolutionComponentAsync(environmentUrl, accessToken, table.MetadataId, SolutionComponentTypes.Entity, solutionUniqueName,
            addRequiredComponents: false, doNotIncludeSubcomponents: true, cancellationToken);

    /// <summary>
    /// Runs a temporary solution's delete from a <c>finally</c>. It never throws: on a failure path the real error is
    /// what the user needs, and on success the read or write already happened, so a failed delete is a warning naming
    /// the solution, which can then be deleted by hand.
    /// </summary>
    private async Task DeleteTemporarySolutionAsync(string temporaryName, Func<Task> delete)
    {
        try
        {
            await delete();
        }
        catch (Exception deleteFailure)
        {
            warnings.Warn($"The temporary solution '{temporaryName}' could not be deleted ({deleteFailure.Message}). Delete it by hand; deleting it doesn't change the table.");
        }
    }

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
