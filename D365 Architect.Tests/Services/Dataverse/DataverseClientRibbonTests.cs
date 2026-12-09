using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using D365Architect.Services.Conversion.Models;
using D365Architect.Services.Dataverse;
using D365Architect.Tests.TestSupport;
using Xunit;
using static D365Architect.Tests.TestSupport.RibbonFixtures;

namespace D365Architect.Tests.Services.Dataverse;

/// <summary>
/// The ribbon calls on <see cref="DataverseClient"/> (<c>DataverseClient.Ribbon.cs</c>, <c>docs/ribbon-design.md</c>, "Dataverse read and write"): what each one puts on
/// the wire and how it reads the answer, with a recording <see cref="HttpMessageHandler"/> instead of Dataverse. The
/// <c>RetrieveEntityRibbon</c> URL is the form that worked live on 2026-12-07 (open question 12): the enum as an inline OData literal, not a bare number (a bare <c>7</c> is a 400).
/// </summary>
[Trait("Feature", "ribbons")]
public sealed class DataverseClientRibbonTests
{
    private sealed class Handler : HttpMessageHandler
    {
        public List<(HttpMethod Method, string PathAndQuery, string? Body, HttpRequestMessage Request)> Requests { get; } = [];
        public Func<HttpRequestMessage, HttpResponseMessage> Respond { get; set; } = _ => new HttpResponseMessage(HttpStatusCode.NoContent);

        public (HttpMethod Method, string PathAndQuery, string? Body, HttpRequestMessage Request) Single => Requests.Single();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add((request.Method, Uri.UnescapeDataString(request.RequestUri!.PathAndQuery), body, request));
            return Respond(request);
        }
    }

    private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) => new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static (DataverseClient Client, Handler Handler) Create(Func<HttpRequestMessage, HttpResponseMessage>? respond = null)
    {
        var handler = new Handler();
        if (respond is not null)
        {
            handler.Respond = respond;
        }

        return (new DataverseClient(new HttpClient(handler)), handler);
    }

    private static readonly Guid SomeId = new("33333333-3333-3333-3333-333333333333");

    // ---- RetrieveEntityRibbon ----

    // REQ-1/REQ-10: the effective ribbon is a GET of the function with the table and the location as an inline OData enum literal.
    // Code path: DataverseClient.RetrieveEntityRibbonAsync. Live: 'Form', 'HomepageGrid', 'SubGrid' and 'All' work; a bare 7 is a 400.
    [Theory]
    [Trait("Requirement", "REQ-1")]
    [InlineData("Form")]
    [InlineData("HomepageGrid")]
    [InlineData("SubGrid")]
    public async Task RetrieveEntityRibbonAsync_GetsTheFunctionWithTheLocationAsAnInlineEnumLiteral(string filter)
    {
        var (client, handler) = Create(_ => Json($$"""{"CompressedEntityXml":"{{Convert.ToBase64String([1, 2, 3])}}"}"""));

        await client.RetrieveEntityRibbonAsync(EnvironmentUrl, "token", Table, filter, CancellationToken.None);

        var request = handler.Single;
        Expect.Equal("GET", request.Method.Method, "RetrieveEntityRibbon is a function, so a GET.");
        Expect.Contains($"RetrieveEntityRibbon(EntityName='{Table}',RibbonLocationFilter=Microsoft.Dynamics.CRM.RibbonLocationFilters'{filter}')", request.PathAndQuery, $"the URL should be the form that worked live. Actual: <{request.PathAndQuery}>.");
        Expect.True(request.PathAndQuery.StartsWith("/api/data/v9.2/", StringComparison.Ordinal), $"the call is on the v9.2 Web API. Actual: <{request.PathAndQuery}>.");
        Expect.Equal("Bearer token", request.Request.Headers.Authorization?.ToString() ?? "<none>", "the call carries the bearer token.");
    }

    // The response's CompressedEntityXml is base64 of the ZIP; the client hands back the decoded, still compressed bytes.
    [Fact]
    [Trait("Requirement", "REQ-1")]
    public async Task RetrieveEntityRibbonAsync_ReturnsTheBase64DecodedBytesOfCompressedEntityXml()
    {
        var zip = CompressedRibbon(RibbonLocations.Form);
        var (client, _) = Create(_ => Json($$"""{"@odata.context":"x","CompressedEntityXml":"{{Convert.ToBase64String(zip)}}"}"""));

        var bytes = await client.RetrieveEntityRibbonAsync(EnvironmentUrl, "token", Table, "Form", CancellationToken.None);

        Expect.Equal(Convert.ToBase64String(zip), Convert.ToBase64String(bytes), "the decoded ZIP should come back unchanged.");
        Expect.True(ZipEntryNames(bytes).Contains("RibbonXml.xml"), "and it is a ZIP holding RibbonXml.xml.");
    }

    [Fact]
    [Trait("Requirement", "REQ-1")]
    public async Task RetrieveEntityRibbonAsync_AFailedRequest_ThrowsWithTheStatusAndBody()
    {
        var (client, _) = Create(_ => Json("""{"error":{"message":"The entity 'nothing' does not exist."}}""", HttpStatusCode.NotFound));

        var thrown = await Assert.ThrowsAsync<HttpRequestException>(() => client.RetrieveEntityRibbonAsync(EnvironmentUrl, "token", "nothing", "Form", CancellationToken.None));

        Expect.Contains("does not exist", thrown.Message, "the Dataverse message should reach the user.");
    }

    // ---- RegenerateRibbonMetadataForAllEntities ----

    // The regeneration is the unbound action Command Checker's "Regenerate ribbon metadata" posts (captured from its request): a POST with an empty JSON body.
    // Code path: DataverseClient.RegenerateRibbonMetadataAsync.
    [Fact]
    public async Task RegenerateRibbonMetadataAsync_PostsTheUnboundActionWithAnEmptyBody()
    {
        var (client, handler) = Create();

        await client.RegenerateRibbonMetadataAsync(EnvironmentUrl, "token", CancellationToken.None);

        var request = handler.Single;
        Expect.Equal("POST", request.Method.Method, "RegenerateRibbonMetadataForAllEntities is an action, so a POST.");
        Expect.Equal("/api/data/v9.2/RegenerateRibbonMetadataForAllEntities", request.PathAndQuery, "to the unbound action on the v9.2 Web API, with no parameters in the URL.");
        Expect.Equal("{}", request.Body ?? "<none>", "the body is an empty JSON object.");
        Expect.Equal("Bearer token", request.Request.Headers.Authorization?.ToString() ?? "<none>", "the call carries the bearer token.");
    }

    [Fact]
    public async Task RegenerateRibbonMetadataAsync_AFailedRequest_ThrowsWithTheStatusAndBody()
    {
        var (client, _) = Create(_ => Json("""{"error":{"message":"Principal user is missing prvPublishCustomization privilege."}}""", HttpStatusCode.Forbidden));

        var thrown = await Assert.ThrowsAsync<HttpRequestException>(() => client.RegenerateRibbonMetadataAsync(EnvironmentUrl, "token", CancellationToken.None));

        Expect.Contains("prvPublishCustomization", thrown.Message, "the Dataverse message should reach the caller.");
    }

    // ---- Identities ----

    // The table's identity: LogicalName, SchemaName and MetadataId in one GET of EntityDefinitions; 404 is "no such table".
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task TryGetEntitySolutionIdentityAsync_ReadsLogicalNameSchemaNameAndMetadataId()
    {
        var (client, handler) = Create(_ => Json($$"""{"LogicalName":"tn_example","SchemaName":"tn_Example","MetadataId":"{{SomeId}}"}"""));

        var identity = await client.TryGetEntitySolutionIdentityAsync(EnvironmentUrl, "token", Table, CancellationToken.None);

        Expect.Equal(new EntitySolutionIdentity("tn_example", "tn_Example", SomeId), identity, "the identity should carry the SchemaName with its exact casing, which customizations.xml keys the table by.");
        Expect.Contains($"EntityDefinitions(LogicalName='{Table}')", handler.Single.PathAndQuery, "the table is read from its EntityDefinition.");
        foreach (var column in new[] { "LogicalName", "SchemaName", "MetadataId" })
        {
            Expect.Contains(column, handler.Single.PathAndQuery, $"$select should name {column}.");
        }
    }

    [Fact]
    [Trait("Requirement", "REQ-17")]
    public async Task TryGetEntitySolutionIdentityAsync_ATableThatDoesNotExist_IsNull()
    {
        var (client, _) = Create(_ => Json("""{"error":{"message":"not found"}}""", HttpStatusCode.NotFound));

        var identity = await client.TryGetEntitySolutionIdentityAsync(EnvironmentUrl, "token", "tn_nothing", CancellationToken.None);

        Expect.True(identity is null, "REQ-17 (error 26): a 404 means the table is not there, which is reported as null.");
    }

    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task TryGetSolutionPublisherAsync_ReadsThePublisherOfTheSolution()
    {
        var (client, handler) = Create(_ => Json($$$"""{"value":[{"solutionid":"{{{Guid.NewGuid()}}}","uniquename":"qadsolution","publisherid":{"publisherid":"{{{SomeId}}}","uniquename":"tnexample","customizationprefix":"tn"}}]}"""));

        var publisher = await client.TryGetSolutionPublisherAsync(EnvironmentUrl, "token", "qadsolution", CancellationToken.None);

        Expect.Equal(new PublisherIdentity(SomeId, "tnexample", "tn"), publisher, "the solution's own publisher is returned.");
        Expect.Contains("solutions?", handler.Single.PathAndQuery, "the solution is looked up in the solutions table.");
        Expect.Contains("uniquename eq 'qadsolution'", handler.Single.PathAndQuery, "by unique name.");
    }

    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task TryGetSolutionPublisherAsync_NoSuchSolution_IsNull()
    {
        var (client, _) = Create(_ => Json("""{"value":[]}"""));

        Expect.True(await client.TryGetSolutionPublisherAsync(EnvironmentUrl, "token", "nothing", CancellationToken.None) is null, "an unknown solution is null.");
    }

    // ---- The temporary solution ----

    // docs/ribbon-design.md "Table diff (read)" step 3: POST solutions with uniquename, friendlyname, version and the publisher bound; the id comes from OData-EntityId.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task CreateSolutionAsync_PostsTheSolutionBoundToItsPublisherAndReturnsTheIdFromTheEntityIdHeader()
    {
        var (client, handler) = Create(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.NoContent);
            response.Headers.Add("OData-EntityId", $"https://test.crm.dynamics.com/api/data/v9.2/solutions({SomeId})");
            return response;
        });
        var publisherId = Guid.NewGuid();

        var id = await client.CreateSolutionAsync(EnvironmentUrl, "token", "tn_ribbon_0000abcd", "Ribbon temporary", publisherId, CancellationToken.None);

        Expect.Equal(SomeId, id, "the new solution's id is read from OData-EntityId.");
        var request = handler.Single;
        Expect.Equal("POST", request.Method.Method, "creating is a POST.");
        Expect.True(request.PathAndQuery.EndsWith("/api/data/v9.2/solutions", StringComparison.Ordinal), $"to the solutions table. Actual: <{request.PathAndQuery}>.");
        var body = JsonNode.Parse(request.Body!)!.AsObject();
        Expect.Equal("tn_ribbon_0000abcd", (string?)body["uniquename"], "the unique name.");
        Expect.Equal("Ribbon temporary", (string?)body["friendlyname"], "the friendly name.");
        Expect.True(!string.IsNullOrWhiteSpace((string?)body["version"]), "a solution needs a version.");
        Expect.Equal($"/publishers({publisherId})", (string?)body["publisherid@odata.bind"], "the publisher is bound by reference.");
    }

    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task DeleteSolutionAsync_DeletesTheSolutionById()
    {
        var (client, handler) = Create();

        await client.DeleteSolutionAsync(EnvironmentUrl, "token", SomeId, CancellationToken.None);

        Expect.Equal("DELETE", handler.Single.Method.Method, "removing the container is a DELETE.");
        Expect.True(handler.Single.PathAndQuery.EndsWith($"/solutions({SomeId})", StringComparison.Ordinal), $"of that solution. Actual: <{handler.Single.PathAndQuery}>.");
    }

    // The interface says 404 is fine: the solution is already gone, so a cleanup that runs twice doesn't throw.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task DeleteSolutionAsync_ASolutionThatIsAlreadyGone_DoesNotThrow()
    {
        var (client, _) = Create(_ => Json("""{"error":{"message":"gone"}}""", HttpStatusCode.NotFound));

        await client.DeleteSolutionAsync(EnvironmentUrl, "token", SomeId, CancellationToken.None);
    }

    // The component: type 1 (table), subcomponents NOT included, required components not added (live finding).
    [Fact]
    [Trait("Requirement", "REQ-19")]
    public async Task AddSolutionComponentAsync_PostsTheActionWithTheComponentTheTypeAndBothFlags()
    {
        var (client, handler) = Create();

        await client.AddSolutionComponentAsync(EnvironmentUrl, "token", SomeId, 1, "tn_ribbon_0000abcd", addRequiredComponents: false, doNotIncludeSubcomponents: true, CancellationToken.None);

        var request = handler.Single;
        Expect.Equal("POST", request.Method.Method, "AddSolutionComponent is an action, so a POST.");
        Expect.True(request.PathAndQuery.EndsWith("/api/data/v9.2/AddSolutionComponent", StringComparison.Ordinal), $"to the unbound action. Actual: <{request.PathAndQuery}>.");
        var body = JsonNode.Parse(request.Body!)!.AsObject();
        Expect.Equal(SomeId.ToString(), (string?)body["ComponentId"], "ComponentId is the table's MetadataId.");
        Expect.Equal(1, (int?)body["ComponentType"], "ComponentType 1 is a table.");
        Expect.Equal("tn_ribbon_0000abcd", (string?)body["SolutionUniqueName"], "the solution to add to.");
        Expect.Equal(false, (bool?)body["AddRequiredComponents"], "required components are not added.");
        Expect.Equal(true, (bool?)body["DoNotIncludeSubcomponents"], "subcomponents are not included, so the export holds only Name, EntityInfo and RibbonDiffXml.");
    }

    // ExportSolution: Managed false, the zip comes back from ExportSolutionFile.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task ExportSolutionAsync_PostsTheActionAndReturnsTheDecodedZip()
    {
        var zip = ExportedSolutionZip("tn_ribbon_0000abcd", (SchemaName, null));
        var (client, handler) = Create(_ => Json($$"""{"ExportSolutionFile":"{{Convert.ToBase64String(zip)}}"}"""));

        var bytes = await client.ExportSolutionAsync(EnvironmentUrl, "token", "tn_ribbon_0000abcd", managed: false, CancellationToken.None);

        Expect.Equal(Convert.ToBase64String(zip), Convert.ToBase64String(bytes), "the decoded solution zip is returned.");
        var request = handler.Single;
        Expect.True(request.PathAndQuery.EndsWith("/api/data/v9.2/ExportSolution", StringComparison.Ordinal), $"ExportSolution is an unbound action. Actual: <{request.PathAndQuery}>.");
        var body = JsonNode.Parse(request.Body!)!.AsObject();
        Expect.Equal("tn_ribbon_0000abcd", (string?)body["SolutionName"], "the solution to export.");
        Expect.Equal(false, (bool?)body["Managed"], "an unmanaged export is the one that carries the table's own diff.");
    }

    // ImportSolution: CustomizationFile as base64, the job id, OverwriteUnmanagedCustomizations as given, workflows not published.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task ImportSolutionAsync_PostsThePackageWithTheJobIdAndTheOverwriteFlag()
    {
        var zip = ExportedSolutionZip("tn_ribbon_0000abcd", (SchemaName, null));
        var (client, handler) = Create();
        var jobId = Guid.NewGuid();

        await client.ImportSolutionAsync(EnvironmentUrl, "token", zip, jobId, overwriteUnmanagedCustomizations: true, CancellationToken.None);

        var request = handler.Single;
        Expect.True(request.PathAndQuery.EndsWith("/api/data/v9.2/ImportSolution", StringComparison.Ordinal), $"ImportSolution is an unbound action. Actual: <{request.PathAndQuery}>.");
        var body = JsonNode.Parse(request.Body!)!.AsObject();
        Expect.Equal(Convert.ToBase64String(zip), (string?)body["CustomizationFile"], "the package, base64 encoded.");
        Expect.Equal(jobId.ToString(), (string?)body["ImportJobId"], "the job id the caller will read the result under.");
        Expect.Equal(true, (bool?)body["OverwriteUnmanagedCustomizations"], "an unmanaged ribbon diff is overwritten.");
        Expect.Equal(false, (bool?)body["PublishWorkflows"], "workflows are not published.");
    }

    // "Uses the long transaction timeout, not the ordinary request timeout": a call slower than TransactionTimeout is cut off with a TimeoutException.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task ImportSolutionAsync_IsGivenTheLongTransactionTimeoutNotTheOrdinaryOne()
    {
        var handler = new SlowHandler();
        var client = new DataverseClient(new HttpClient(handler)) { TransactionTimeout = TimeSpan.FromMilliseconds(50) };

        await Assert.ThrowsAsync<TimeoutException>(() => client.ImportSolutionAsync(EnvironmentUrl, "token", [1], Guid.NewGuid(), true, CancellationToken.None));
    }

    private sealed class SlowHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }
    }

    // A rejected package is a 400: the call throws with Dataverse's message (a root component missing from solution.xml).
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task ImportSolutionAsync_ARejectedPackage_ThrowsWithTheDataverseMessage()
    {
        var (client, _) = Create(_ => Json("""{"error":{"message":"component of type 1 is not declared in the solution file as a root component"}}""", HttpStatusCode.BadRequest));

        var thrown = await Assert.ThrowsAsync<HttpRequestException>(() => client.ImportSolutionAsync(EnvironmentUrl, "token", [1], Guid.NewGuid(), true, CancellationToken.None));

        Expect.Contains("root component", thrown.Message, "the 400's message should reach the caller.");
    }

    // The import job's data column: the XML the import result is read from.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task TryGetImportJobDataAsync_ReadsTheDataColumnOfTheJob()
    {
        var jobId = Guid.NewGuid();
        var data = Text("jobdata_success.xml");
        var (client, handler) = Create(_ => Json(new JsonObject { ["data"] = data, ["importjobid"] = jobId.ToString() }.ToJsonString()));

        var read = await client.TryGetImportJobDataAsync(EnvironmentUrl, "token", jobId, CancellationToken.None);

        Expect.Equal(data, read, "the job's data XML is returned as it is.");
        Expect.Contains($"importjobs({jobId})", handler.Single.PathAndQuery, "the job is read by id.");
        Expect.Contains("data", handler.Single.PathAndQuery, "$select asks for the data column.");
    }

    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task TryGetImportJobDataAsync_NoSuchJob_IsNull()
    {
        var (client, _) = Create(_ => Json("""{"error":{"message":"not found"}}""", HttpStatusCode.NotFound));

        Expect.True(await client.TryGetImportJobDataAsync(EnvironmentUrl, "token", Guid.NewGuid(), CancellationToken.None) is null, "a missing job is null.");
    }

    // The job's completedon: set once the import has finished, null while it runs.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task TryGetImportJobStatusAsync_ReadsTheCompletedOnColumnOfTheJob()
    {
        var jobId = Guid.NewGuid();
        var (client, handler) = Create(_ => Json(new JsonObject { ["completedon"] = "2026-12-08T10:15:30Z", ["importjobid"] = jobId.ToString() }.ToJsonString()));

        var status = await client.TryGetImportJobStatusAsync(EnvironmentUrl, "token", jobId, CancellationToken.None);

        Expect.Equal<DateTimeOffset?>(new DateTimeOffset(2026, 12, 8, 10, 15, 30, TimeSpan.Zero), status?.CompletedOn, "completedon is read.");
        Expect.True(status?.IsFinished == true, "a job with completedon has finished.");
        Expect.Contains($"importjobs({jobId})", handler.Single.PathAndQuery, "the job is read by id.");
        Expect.Contains("completedon", handler.Single.PathAndQuery, "$select asks for completedon.");
    }

    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task TryGetImportJobStatusAsync_AJobStillRunning_IsNotFinished()
    {
        var (client, _) = Create(_ => Json("""{"completedon":null}"""));

        var status = await client.TryGetImportJobStatusAsync(EnvironmentUrl, "token", Guid.NewGuid(), CancellationToken.None);

        Expect.True(status is { IsFinished: false }, "a job without completedon is still running.");
    }

    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task TryGetImportJobStatusAsync_NoSuchJob_IsNull()
    {
        var (client, _) = Create(_ => Json("""{"error":{"message":"not found"}}""", HttpStatusCode.NotFound));

        Expect.True(await client.TryGetImportJobStatusAsync(EnvironmentUrl, "token", Guid.NewGuid(), CancellationToken.None) is null, "a missing job is null.");
    }

    // ---- Membership ----

    private static Func<HttpRequestMessage, HttpResponseMessage> MembershipAnswers(string componentsJson) => request =>
    {
        var path = Uri.UnescapeDataString(request.RequestUri!.PathAndQuery);
        if (path.Contains("EntityDefinitions", StringComparison.Ordinal))
        {
            return Json($$"""{"MetadataId":"{{SomeId}}","LogicalName":"tn_example","SchemaName":"tn_Example"}""");
        }

        if (path.Contains("solutioncomponents", StringComparison.Ordinal))
        {
            return Json(componentsJson);
        }

        return Json($$"""{"value":[{"solutionid":"{{Guid.NewGuid()}}","uniquename":"qadsolution"}]}""");
    };

    // The table is in the solution with "Do not include subcomponents" (behaviour 1).
    [Fact]
    [Trait("Requirement", "REQ-19")]
    public async Task GetSolutionEntityMembershipAsync_ATableAddedWithoutSubcomponents_IsInTheSolutionWithBehaviourOne()
    {
        var (client, _) = Create(MembershipAnswers("""{"value":[{"rootcomponentbehavior":1}]}"""));

        var membership = await client.GetSolutionEntityMembershipAsync(EnvironmentUrl, "token", "qadsolution", Table, CancellationToken.None);

        Expect.Equal(new SolutionEntityMembership(true, 1), membership, "REQ-19: the table is a component, with the root component behaviour Dataverse holds.");
    }

    [Fact]
    [Trait("Requirement", "REQ-19")]
    public async Task GetSolutionEntityMembershipAsync_ATableWithSubcomponents_IsInTheSolutionWithBehaviourZero()
    {
        var (client, _) = Create(MembershipAnswers("""{"value":[{"rootcomponentbehavior":0}]}"""));

        var membership = await client.GetSolutionEntityMembershipAsync(EnvironmentUrl, "token", "qadsolution", Table, CancellationToken.None);

        Expect.Equal(new SolutionEntityMembership(true, 0), membership, "REQ-19: behaviour 0 (include subcomponents) is reported as such.");
    }

    // A component row that predates the field has no rootcomponentbehavior: in the solution, behaviour null.
    [Fact]
    [Trait("Requirement", "REQ-19")]
    public async Task GetSolutionEntityMembershipAsync_AComponentWithoutTheBehaviourField_IsInTheSolutionWithNull()
    {
        var (client, _) = Create(MembershipAnswers("""{"value":[{"rootcomponentbehavior":null}]}"""));

        var membership = await client.GetSolutionEntityMembershipAsync(EnvironmentUrl, "token", "qadsolution", Table, CancellationToken.None);

        Expect.Equal(new SolutionEntityMembership(true, null), membership, "REQ-19: an older component row is in the solution with no behaviour.");
    }

    [Fact]
    [Trait("Requirement", "REQ-19")]
    public async Task GetSolutionEntityMembershipAsync_ATableThatIsNotAComponent_IsNotInTheSolution()
    {
        var (client, _) = Create(MembershipAnswers("""{"value":[]}"""));

        var membership = await client.GetSolutionEntityMembershipAsync(EnvironmentUrl, "token", "qadsolution", Table, CancellationToken.None);

        Expect.Equal(new SolutionEntityMembership(false, null), membership, "REQ-19: no component row means the table is not in the solution.");
    }
}
