using System.Net;
using System.Text.Json.Nodes;
using D365Architect.Services.Dataverse;
using D365Architect.Tests.TestSupport;
using Xunit;

namespace D365Architect.Tests.Services.Dataverse;

/// <summary>
/// Issue #100 - how <see cref="DataverseClient"/> reads and writes the systemform <c>formpresentation</c> column:
/// the three form reads <c>$select</c> it (so export and import can see it) and map it onto
/// <see cref="ExistingSystemForm.FormPresentation"/>, and <see cref="DataverseClient.UpdateSystemFormPresentationAsync"/> PATCHes it.
/// Whether Dataverse actually honours a PATCH of <c>formpresentation</c> on an existing form can only be proved live.
/// </summary>
public sealed class DataverseClientFormPresentationTests
{
    private static readonly Uri EnvironmentUrl = new("https://example.crm.dynamics.com");
    private static readonly Guid FormId = new("22222222-2222-4222-8222-222222222222");

    private sealed class CannedHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }
        public string? RequestBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            RequestBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(status) { Content = new StringContent(body) };
        }
    }

    private static (DataverseClient Client, CannedHandler Handler) Client(HttpStatusCode status, string body)
    {
        var handler = new CannedHandler(status, body);
        return (new DataverseClient(new HttpClient(handler)), handler);
    }

    private static string Decoded(CannedHandler handler) => Uri.UnescapeDataString(handler.Request!.RequestUri!.PathAndQuery);

    private static string SystemFormJson(int formPresentation) =>
        new JsonObject
        {
            ["formid"] = FormId.ToString(),
            ["formxml"] = "<form />",
            ["objecttypecode"] = "contact",
            ["name"] = "Contact",
            ["formpresentation"] = formPresentation,
        }.ToJsonString();

    // ---- reads: the column is asked for ----

    // REQ-3: export reads systemforms through GetFormDefinitionsJsonAsync; the column must be in its $select or it never arrives.
    [Fact]
    [Trait("Feature", "form-presentation")]
    [Trait("Requirement", "REQ-3")]
    public async Task GetFormDefinitionsJsonAsync_AsksForFormPresentation()
    {
        var (client, handler) = Client(HttpStatusCode.OK, """{"value":[]}""");

        await client.GetFormDefinitionsJsonAsync(EnvironmentUrl, "token", "contact", CancellationToken.None);

        Expect.Contains("formpresentation", Decoded(handler), "REQ-3: the systemforms export query should $select formpresentation so the YAML can state a non-default presentation.");
    }

    // REQ-4: import compares against the live value, read by id...
    [Fact]
    [Trait("Feature", "form-presentation")]
    [Trait("Requirement", "REQ-4")]
    public async Task TryGetSystemFormByIdAsync_ReturnsTheLiveFormPresentation()
    {
        var (client, handler) = Client(HttpStatusCode.OK, SystemFormJson(formPresentation: 0));

        var form = await client.TryGetSystemFormByIdAsync(EnvironmentUrl, "token", FormId, CancellationToken.None);

        Expect.Contains("formpresentation", Decoded(handler), "REQ-4: the by-id read should $select formpresentation.");
        Expect.Equal(0, form!.FormPresentation, "REQ-4: ExistingSystemForm.FormPresentation should be the live value (0, classic).");
    }

    // ...or by table, name and type.
    [Fact]
    [Trait("Feature", "form-presentation")]
    [Trait("Requirement", "REQ-4")]
    public async Task FindSystemFormsAsync_ReturnsTheLiveFormPresentation()
    {
        var (client, handler) = Client(HttpStatusCode.OK, $$"""{"value":[{{SystemFormJson(formPresentation: 2)}}]}""");

        var forms = await client.FindSystemFormsAsync(EnvironmentUrl, "token", "contact", "Contact", 2, CancellationToken.None);

        Expect.Contains("formpresentation", Decoded(handler), "REQ-4: the by-name read should $select formpresentation.");
        Expect.Equal(2, Assert.Single(forms).FormPresentation, "REQ-4: ExistingSystemForm.FormPresentation should be the live value (2, converted IC).");
    }

    // ---- writes ----

    // REQ-4: a PATCH to the form, body formpresentation only, with the solution header when given.
    [Fact]
    [Trait("Feature", "form-presentation")]
    [Trait("Requirement", "REQ-4")]
    public async Task UpdateSystemFormPresentationAsync_PatchesFormPresentationToTheForm()
    {
        var (client, handler) = Client(HttpStatusCode.NoContent, "{}");

        await client.UpdateSystemFormPresentationAsync(EnvironmentUrl, "token", FormId, 1, solutionUniqueName: "TableCreateTest", CancellationToken.None);

        Expect.Equal("PATCH", handler.Request!.Method.Method, "REQ-4: updating the presentation of an existing form should be a PATCH.");
        Expect.Contains($"systemforms({FormId})", handler.Request.RequestUri!.AbsolutePath, "REQ-4: the PATCH should target the form by id.");
        Expect.Equal(1, (int?)JsonNode.Parse(handler.RequestBody!)!["formpresentation"], "REQ-4: the body should carry formpresentation = 1.");
        Expect.True(handler.Request.Headers.TryGetValues("MSCRM.SolutionUniqueName", out var values) && values.Single() == "TableCreateTest", "REQ-4: the PATCH should carry MSCRM.SolutionUniqueName when a solution is given.");
    }
}
