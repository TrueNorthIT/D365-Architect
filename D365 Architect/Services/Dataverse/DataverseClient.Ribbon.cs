using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace D365Architect.Services.Dataverse;

/// <summary>
/// The ribbon calls (see <see cref="IDataverseClient"/>'s "Ribbons" section and
/// docs/ribbon-design.md, "Dataverse read and write"). Each goes through the private
/// <c>SendAsync(request, timeout, ct)</c> so it keeps its timeout: the solution export and
/// import use <see cref="TransactionTimeout"/>, because a synchronous <c>ImportSolution</c>
/// took 20 to 40 seconds live and can take longer on a busy environment.
/// </summary>
public sealed partial class DataverseClient
{
    // componenttype 1 = Entity, per the solutioncomponent componenttype option set:
    // https://learn.microsoft.com/power-apps/developer/data-platform/reference/entities/solutioncomponent
    private const int EntityComponentType = 1;

    public async Task<byte[]> RetrieveEntityRibbonAsync(Uri environmentUrl, string accessToken, string entityLogicalName, string locationFilter, CancellationToken cancellationToken)
    {
        // The enum is an inline OData literal; a bare number is rejected with a 400 (live, docs/ribbon-design.md open question 3).
        var relativePath = $"RetrieveEntityRibbon(EntityName='{EscapeODataString(entityLogicalName)}',RibbonLocationFilter=Microsoft.Dynamics.CRM.RibbonLocationFilters'{EscapeODataString(locationFilter)}')";

        using var request = CreateRequest(environmentUrl, relativePath, accessToken);
        using var response = await SendAsync(request, RequestTimeout, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        var compressed = document.RootElement.GetProperty("CompressedEntityXml").GetString()
            ?? throw new InvalidDataException($"RetrieveEntityRibbon returned no CompressedEntityXml for '{entityLogicalName}'.");
        return Convert.FromBase64String(compressed);
    }

    public Task RegenerateRibbonMetadataAsync(Uri environmentUrl, string accessToken, CancellationToken cancellationToken) =>
        PostActionAsync(environmentUrl, "RegenerateRibbonMetadataForAllEntities", accessToken, new JsonObject(), cancellationToken);

    public async Task<EntitySolutionIdentity?> TryGetEntitySolutionIdentityAsync(Uri environmentUrl, string accessToken, string entityLogicalName, CancellationToken cancellationToken)
    {
        var relativePath = $"EntityDefinitions(LogicalName='{EscapeODataString(entityLogicalName)}')?$select=LogicalName,SchemaName,MetadataId";

        using var request = CreateRequest(environmentUrl, relativePath, accessToken);
        using var response = await SendAsync(request, RequestTimeout, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await EnsureSuccessAsync(response, cancellationToken);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        var root = document.RootElement;
        return new EntitySolutionIdentity(
            root.GetProperty("LogicalName").GetString()!,
            root.GetProperty("SchemaName").GetString()!,
            root.GetProperty("MetadataId").GetGuid());
    }

    public async Task<PublisherIdentity?> TryGetSolutionPublisherAsync(Uri environmentUrl, string accessToken, string solutionUniqueName, CancellationToken cancellationToken)
    {
        var relativePath = "solutions?$select=solutionid,uniquename" +
            $"&$filter=uniquename eq '{EscapeODataString(solutionUniqueName)}'" +
            "&$expand=publisherid($select=publisherid,uniquename,customizationprefix)";

        using var request = CreateRequest(environmentUrl, relativePath, accessToken);
        using var response = await SendAsync(request, RequestTimeout, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        var rows = document.RootElement.GetProperty("value").EnumerateArray().ToList();
        if (rows.Count == 0)
        {
            return null;
        }

        return rows[0].TryGetProperty("publisherid", out var publisher) && publisher.ValueKind == JsonValueKind.Object
            ? ReadPublisher(publisher)
            : throw new InvalidDataException($"Dataverse returned solution '{solutionUniqueName}' without its publisher.");
    }

    public async Task<Guid> CreateSolutionAsync(Uri environmentUrl, string accessToken, string uniqueName, string friendlyName, Guid publisherId, CancellationToken cancellationToken)
    {
        var body = new JsonObject
        {
            ["uniquename"] = uniqueName,
            ["friendlyname"] = friendlyName,
            ["version"] = "1.0.0.0",
            ["publisherid@odata.bind"] = $"/publishers({publisherId})",
        };

        using var request = CreateRequest(environmentUrl, "solutions", accessToken, HttpMethod.Post);
        request.Content = JsonContent.Create(body);
        using var response = await SendAsync(request, RequestTimeout, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);

        return ReadEntityIdHeader(response)
            ?? throw new InvalidDataException($"Dataverse created solution '{uniqueName}' but returned no OData-EntityId.");
    }

    public async Task DeleteSolutionAsync(Uri environmentUrl, string accessToken, Guid solutionId, CancellationToken cancellationToken)
    {
        using var request = CreateRequest(environmentUrl, $"solutions({solutionId})", accessToken, HttpMethod.Delete);
        using var response = await SendAsync(request, RequestTimeout, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return;
        }

        await EnsureSuccessAsync(response, cancellationToken);
    }

    public async Task AddSolutionComponentAsync(Uri environmentUrl, string accessToken, Guid componentId, int componentType, string solutionUniqueName, bool addRequiredComponents, bool doNotIncludeSubcomponents, CancellationToken cancellationToken)
    {
        var body = new JsonObject
        {
            ["ComponentId"] = componentId.ToString(),
            ["ComponentType"] = componentType,
            ["SolutionUniqueName"] = solutionUniqueName,
            ["AddRequiredComponents"] = addRequiredComponents,
            ["DoNotIncludeSubcomponents"] = doNotIncludeSubcomponents,
        };

        await PostActionAsync(environmentUrl, "AddSolutionComponent", accessToken, body, cancellationToken);
    }

    public async Task<byte[]> ExportSolutionAsync(Uri environmentUrl, string accessToken, string solutionUniqueName, bool managed, CancellationToken cancellationToken)
    {
        var body = new JsonObject
        {
            ["SolutionName"] = solutionUniqueName,
            ["Managed"] = managed,
        };

        using var request = CreateRequest(environmentUrl, "ExportSolution", accessToken, HttpMethod.Post);
        request.Content = JsonContent.Create(body);
        using var response = await SendAsync(request, TransactionTimeout, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        var exported = document.RootElement.GetProperty("ExportSolutionFile").GetString()
            ?? throw new InvalidDataException($"ExportSolution returned no file for '{solutionUniqueName}'.");
        return Convert.FromBase64String(exported);
    }

    public async Task ImportSolutionAsync(Uri environmentUrl, string accessToken, byte[] solutionZip, Guid importJobId, bool overwriteUnmanagedCustomizations, CancellationToken cancellationToken)
    {
        var body = new JsonObject
        {
            ["CustomizationFile"] = Convert.ToBase64String(solutionZip),
            ["ImportJobId"] = importJobId.ToString(),
            ["OverwriteUnmanagedCustomizations"] = overwriteUnmanagedCustomizations,
            ["PublishWorkflows"] = false,
        };

        using var request = CreateRequest(environmentUrl, "ImportSolution", accessToken, HttpMethod.Post);
        request.Content = JsonContent.Create(body);
        using var response = await SendAsync(request, TransactionTimeout, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public async Task<string?> TryGetImportJobDataAsync(Uri environmentUrl, string accessToken, Guid importJobId, CancellationToken cancellationToken)
    {
        using var request = CreateRequest(environmentUrl, $"importjobs({importJobId})?$select=data", accessToken);
        using var response = await SendAsync(request, RequestTimeout, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await EnsureSuccessAsync(response, cancellationToken);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        return document.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.String
            ? data.GetString()
            : null;
    }

    public async Task<ImportJobStatus?> TryGetImportJobStatusAsync(Uri environmentUrl, string accessToken, Guid importJobId, CancellationToken cancellationToken)
    {
        using var request = CreateRequest(environmentUrl, $"importjobs({importJobId})?$select=completedon", accessToken);
        using var response = await SendAsync(request, RequestTimeout, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await EnsureSuccessAsync(response, cancellationToken);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        return new ImportJobStatus(document.RootElement.TryGetProperty("completedon", out var completedOn) && completedOn.ValueKind == JsonValueKind.String
            ? completedOn.GetDateTimeOffset()
            : null);
    }

    public async Task<SolutionEntityMembership> GetSolutionEntityMembershipAsync(Uri environmentUrl, string accessToken, string solutionUniqueName, string entityLogicalName, CancellationToken cancellationToken)
    {
        var solutionId = await TryGetSolutionIdAsync(environmentUrl, accessToken, solutionUniqueName, cancellationToken)
            ?? throw new SolutionNotFoundException(solutionUniqueName);
        var entityMetadataId = await TryGetEntityMetadataIdAsync(environmentUrl, accessToken, entityLogicalName, cancellationToken);
        if (entityMetadataId is null)
        {
            return new SolutionEntityMembership(false, null);
        }

        var relativePath = $"solutioncomponents?$filter=_solutionid_value eq {solutionId} and componenttype eq {EntityComponentType} and objectid eq {entityMetadataId}&$select=rootcomponentbehavior";

        using var request = CreateRequest(environmentUrl, relativePath, accessToken);
        using var response = await SendAsync(request, RequestTimeout, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        var rows = document.RootElement.GetProperty("value").EnumerateArray().ToList();
        if (rows.Count == 0)
        {
            return new SolutionEntityMembership(false, null);
        }

        var behaviour = rows[0].TryGetProperty("rootcomponentbehavior", out var behaviourValue) && behaviourValue.ValueKind == JsonValueKind.Number
            ? behaviourValue.GetInt32()
            : (int?)null;
        return new SolutionEntityMembership(true, behaviour);
    }

    private static PublisherIdentity ReadPublisher(JsonElement publisher) => new(
        publisher.GetProperty("publisherid").GetGuid(),
        publisher.GetProperty("uniquename").GetString()!,
        publisher.GetProperty("customizationprefix").GetString() ?? string.Empty);

    /// <summary>The id at the end of a create's <c>OData-EntityId</c> header (<c>.../solutions(&lt;id&gt;)</c>), or null without one.</summary>
    private static Guid? ReadEntityIdHeader(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("OData-EntityId", out var values))
        {
            return null;
        }

        var entityId = values.First();
        var open = entityId.LastIndexOf('(');
        var close = entityId.LastIndexOf(')');
        return open >= 0 && close > open && Guid.TryParse(entityId[(open + 1)..close], out var id) ? id : null;
    }

    /// <summary>An OData string literal's content: a single quote is doubled, then the whole is URL-escaped.</summary>
    private static string EscapeODataString(string value) => Uri.EscapeDataString(value.Replace("'", "''", StringComparison.Ordinal));
}
