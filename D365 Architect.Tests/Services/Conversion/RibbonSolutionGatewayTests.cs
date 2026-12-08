using System.Xml.Linq;
using D365Architect.Services.Conversion;
using D365Architect.Services.Conversion.Models;
using D365Architect.Services.Dataverse;
using D365Architect.Tests.TestSupport;
using Xunit;
using static D365Architect.Tests.TestSupport.RibbonFixtures;

namespace D365Architect.Tests.Services.Conversion;

/// <summary>
/// <see cref="RibbonSolutionGateway"/> over <see cref="FakeDataverseClient"/> (<c>docs/ribbon-design.md</c>, "Table diff (read)", "Table diff (write)", "--solution membership"):
/// REQ-18 the temporary-solution read (publisher from <c>--solution</c> else <c>--publisher</c>, a <c>tn_ribbon_</c> solution, the table added as component type 1 without
/// subcomponents, an unmanaged export, the solution always deleted), the import with the verdict rule (non-2xx, <c>succeeded</c> other than <c>success</c>, any
/// <c>result="failure"</c>), never a publish, the effective ribbon through <c>RetrieveEntityRibbon</c>, and the <c>--solution</c> membership calls (REQ-19). The wire
/// format of each call is in <c>DataverseClientRibbonTests</c>; the zip handling in <c>RibbonSolutionPackageTests</c>.
/// </summary>
[Trait("Feature", "ribbons")]
public sealed class RibbonSolutionGatewayTests
{
    private const string TempPrefix = "tn_ribbon_";

    private static readonly PublisherIdentity SolutionPublisher = new(new Guid("44444444-4444-4444-4444-444444444444"), "tnsolution", "ts");
    private static readonly PublisherIdentity NamedPublisher = new(new Guid("55555555-5555-5555-5555-555555555555"), "tnnamed", "tp");
    private static readonly PublisherIdentity DefaultPublisher = new(new Guid("66666666-6666-6666-6666-666666666666"), "DefaultPublisherorg", "org");

    private static FakeDataverseClient ClientWithTable(XElement? diff = null)
    {
        var client = new FakeDataverseClient();
        client.RibbonTableIdentities[Table] = Identity();
        client.SolutionPublishers["qadsolution"] = SolutionPublisher;
        client.SolutionPublishers["Default"] = DefaultPublisher;
        client.PublishersByUniqueName["tnnamed"] = NamedPublisher;
        client.ExportSolution = (solution, _) => ExportedSolutionZip(solution, (SchemaName, diff ?? LiveDiffBasic()));
        client.ImportJobData = _ => Text("jobdata_success.xml");
        client.RetrieveEntityRibbon = RetrieveFromFixtures();
        return client;
    }

    private static RibbonSolutionGateway GatewayOver(FakeDataverseClient client) => new(client);

    // ---- ResolvePublisherAsync ----

    // REQ-18: "publisher from `--solution` else `--publisher`": the solution's own publisher is used when --solution is given.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task ResolvePublisherAsync_WithASolution_IsThatSolutionsPublisher()
    {
        var publisher = await GatewayOver(ClientWithTable()).ResolvePublisherAsync(EnvironmentUrl, "token", "qadsolution", null, forWrite: true, CancellationToken.None);

        Expect.Equal(SolutionPublisher, publisher, "REQ-18: --solution supplies the publisher, which should be the Active layer's.");
    }

    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task ResolvePublisherAsync_WithASolutionAndAPublisher_UsesTheSolutionsPublisher()
    {
        var publisher = await GatewayOver(ClientWithTable()).ResolvePublisherAsync(EnvironmentUrl, "token", "qadsolution", "tnnamed", forWrite: true, CancellationToken.None);

        Expect.Equal(SolutionPublisher, publisher, "REQ-18: when --solution is given its publisher is used and --publisher is ignored.");
    }

    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task ResolvePublisherAsync_WithOnlyAPublisher_IsThatPublisher()
    {
        var publisher = await GatewayOver(ClientWithTable()).ResolvePublisherAsync(EnvironmentUrl, "token", null, "tnnamed", forWrite: true, CancellationToken.None);

        Expect.Equal(NamedPublisher, publisher, "REQ-18: without --solution, --publisher names the publisher.");
    }

    // REQ-17 error 25: "`ribbon import` with neither `--solution` nor `--publisher`".
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public async Task ResolvePublisherAsync_ForAWriteWithNeither_IsRefusedSayingPublisherIsRequired()
    {
        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => GatewayOver(ClientWithTable()).ResolvePublisherAsync(EnvironmentUrl, "token", null, null, forWrite: true, CancellationToken.None));

        Expect.Contains("--publisher", thrown.Message, "REQ-17: the message should tell the user to pass --publisher (or --solution).");
    }

    // Open question 15: a read with neither uses the Default solution's publisher.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task ResolvePublisherAsync_ForAReadWithNeither_IsTheDefaultSolutionsPublisher()
    {
        var publisher = await GatewayOver(ClientWithTable()).ResolvePublisherAsync(EnvironmentUrl, "token", null, null, forWrite: false, CancellationToken.None);

        Expect.Equal(DefaultPublisher, publisher, "REQ-18: a read with neither option uses the Default solution's publisher.");
    }

    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task ResolvePublisherAsync_AnUnknownSolution_ThrowsSolutionNotFoundNamingIt()
    {
        var thrown = await Assert.ThrowsAsync<SolutionNotFoundException>(() => GatewayOver(ClientWithTable()).ResolvePublisherAsync(EnvironmentUrl, "token", "nothing", null, forWrite: true, CancellationToken.None));

        Expect.Contains("nothing", thrown.Message, "REQ-18: the message should name the solution that wasn't found.");
    }

    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task ResolvePublisherAsync_AnUnknownPublisher_ThrowsNamingIt()
    {
        var thrown = await Assert.ThrowsAsync<InvalidDataException>(() => GatewayOver(ClientWithTable()).ResolvePublisherAsync(EnvironmentUrl, "token", null, "nothing", forWrite: true, CancellationToken.None));

        Expect.Contains("nothing", thrown.Message, "REQ-18: the message should name the publisher that wasn't found.");
    }

    // ---- ReadTableRibbonsAsync ----

    // REQ-18, "Table diff (read)": create the temporary solution under the publisher, add the table (type 1, subcomponents not included), export it unmanaged, read it, delete it.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task ReadTableRibbonsAsync_UsesATemporarySolutionAndDeletesItAfterwards()
    {
        var client = ClientWithTable();

        var result = await GatewayOver(client).ReadTableRibbonsAsync(EnvironmentUrl, "token", [Table], SolutionPublisher, CancellationToken.None);

        var created = client.CreateSolutionCalls.Single();
        Expect.True(created.UniqueName.StartsWith(TempPrefix, StringComparison.Ordinal), $"REQ-18: the temporary solution's name should start with '{TempPrefix}'. Actual: <{created.UniqueName}>.");
        Expect.Equal(SolutionPublisher.PublisherId, created.PublisherId, "REQ-18: it is created under the resolved publisher.");
        var added = client.AddSolutionComponentCalls.Single();
        Expect.Equal((Identity().MetadataId, 1, created.UniqueName, false, true), added, "REQ-18: the table's MetadataId is added as component type 1, with required components not added and subcomponents not included.");
        Expect.Sequence([(created.UniqueName, false)], client.ExportSolutionCalls, "REQ-18: the temporary solution is exported unmanaged.");
        Expect.Sequence([$"create:{created.UniqueName}", $"add:{created.UniqueName}", $"export:{created.UniqueName}", $"delete:{created.UniqueName}"], client.SolutionCallLog, "REQ-18: create, add, export, delete, in that order.");
        Expect.True(client.CreatedSolutions.Count == 0, "REQ-18: nothing is left behind.");
        Expect.Equal(1, result.Count, "one table read.");
    }

    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task ReadTableRibbonsAsync_ReturnsTheTablesOwnDiffIdentityAndTheExport()
    {
        var client = ClientWithTable(LiveDiffFull());

        var result = await GatewayOver(client).ReadTableRibbonsAsync(EnvironmentUrl, "token", [Table], SolutionPublisher, CancellationToken.None);

        var live = result[Table];
        Expect.Equal(Identity(), live.Table, "REQ-18: the table's identity is carried with its diff.");
        Expect.True(Equivalent(live.RibbonDiffXml, LiveDiffFull()), "REQ-18: the table's own diff, as exported.");
        Expect.Equal(SchemaName, live.Exported.SchemaName, "REQ-18: the exported entry is the table's, by SchemaName.");
        Expect.True(live.ExportedSolutionZip.Length > 0 && ZipEntryNames(live.ExportedSolutionZip).Contains("customizations.xml"), "REQ-18: the export's zip is kept as the base of the write.");
    }

    // A table with no RibbonDiffXml in the export reads as the empty diff.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task ReadTableRibbonsAsync_ATableWithNoCustomisations_HasTheEmptyDiff()
    {
        var client = ClientWithTable();
        client.ExportSolution = (solution, _) => ExportedSolutionZip(solution, (SchemaName, null));

        var result = await GatewayOver(client).ReadTableRibbonsAsync(EnvironmentUrl, "token", [Table], SolutionPublisher, CancellationToken.None);

        Expect.True(Equivalent(result[Table].RibbonDiffXml, EmptyDiff()), "REQ-2: a table with no customisations has the empty default diff.");
    }

    // Solution export reads every table through one temporary solution.
    [Fact]
    [Trait("Requirement", "REQ-19")]
    public async Task ReadTableRibbonsAsync_SeveralTables_UseOneTemporarySolutionAndOneExport()
    {
        var client = ClientWithTable();
        var otherId = new Guid("77777777-7777-7777-7777-777777777777");
        client.RibbonTableIdentities["tn_other"] = new EntitySolutionIdentity("tn_other", "tn_Other", otherId);
        client.ExportSolution = (solution, _) => ExportedSolutionZip(solution, (SchemaName, LiveDiffBasic()), ("tn_Other", LiveDiffFull()));

        var result = await GatewayOver(client).ReadTableRibbonsAsync(EnvironmentUrl, "token", [Table, "tn_other"], SolutionPublisher, CancellationToken.None);

        Expect.Equal(1, client.CreateSolutionCalls.Count, "REQ-19: one temporary solution for all the tables.");
        Expect.Equal(1, client.ExportSolutionCalls.Count, "REQ-19: one export.");
        Expect.Sequence([Identity().MetadataId, otherId], client.AddSolutionComponentCalls.Select(call => call.ComponentId).ToList(), "REQ-19: each table is added.");
        Expect.True(Equivalent(result["tn_other"].RibbonDiffXml, LiveDiffFull()) && Equivalent(result[Table].RibbonDiffXml, LiveDiffBasic()), "REQ-19: each table gets its own diff, keyed by logical name.");
    }

    // REQ-17 error 26: "Table not found".
    [Fact]
    [Trait("Requirement", "REQ-17")]
    public async Task ReadTableRibbonsAsync_ATableThatDoesNotExist_ThrowsNamingItAndCreatesNothing()
    {
        var client = ClientWithTable();

        var thrown = await Assert.ThrowsAsync<InvalidDataException>(() => GatewayOver(client).ReadTableRibbonsAsync(EnvironmentUrl, "token", ["tn_nothing"], SolutionPublisher, CancellationToken.None));

        Expect.Contains("tn_nothing", thrown.Message, "REQ-17: the message should name the table.");
        Expect.True(client.CreateSolutionCalls.Count == 0, "REQ-17: nothing should be created for a table that isn't there.");
    }

    // "Delete the temporary solution in a finally": also when the export fails.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task ReadTableRibbonsAsync_WhenTheExportFails_StillDeletesTheTemporarySolution()
    {
        var client = ClientWithTable();
        client.ExportSolution = (_, _) => throw new HttpRequestException("export failed");

        await Assert.ThrowsAsync<HttpRequestException>(() => GatewayOver(client).ReadTableRibbonsAsync(EnvironmentUrl, "token", [Table], SolutionPublisher, CancellationToken.None));

        Expect.True(client.CreatedSolutions.Count == 0 && client.DeleteSolutionCalls.Count == 1, $"REQ-18: the temporary solution should be deleted even when the export throws. Calls: <{string.Join(", ", client.SolutionCallLog)}>.");
    }

    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task ReadTableRibbonsAsync_TwoReads_UseDifferentTemporarySolutionNames()
    {
        var client = ClientWithTable();
        var gateway = GatewayOver(client);

        await gateway.ReadTableRibbonsAsync(EnvironmentUrl, "token", [Table], SolutionPublisher, CancellationToken.None);
        await gateway.ReadTableRibbonsAsync(EnvironmentUrl, "token", [Table], SolutionPublisher, CancellationToken.None);

        Expect.Equal(2, client.CreateSolutionCalls.Select(call => call.UniqueName).Distinct().Count(), "REQ-18: each read uses a fresh solution name, so two runs never collide.");
    }

    // ---- GetEffectiveRibbonAsync ----

    // REQ-1: each ribbon is read with its own RibbonLocationFilter; the answer is decompressed and parsed.
    [Theory]
    [Trait("Requirement", "REQ-1")]
    [InlineData(RibbonLocations.Form, "Form")]
    [InlineData(RibbonLocations.HomeGrid, "HomepageGrid")]
    [InlineData(RibbonLocations.SubGrid, "SubGrid")]
    public async Task GetEffectiveRibbonAsync_AsksForTheLocationsFilterAndParsesTheAnswer(string location, string filter)
    {
        var client = ClientWithTable();

        var ribbon = await GatewayOver(client).GetEffectiveRibbonAsync(EnvironmentUrl, "token", Table, location, CancellationToken.None);

        Expect.Sequence([(Table, filter)], client.RetrieveEntityRibbonCalls, $"REQ-1: the {location} ribbon is asked for with RibbonLocationFilter '{filter}'.");
        Expect.Equal(location, ribbon.Location, "REQ-1: the parsed ribbon carries its location.");
        Expect.True(ribbon.Tabs.Count > 0, "REQ-1: and its tabs.");
    }

    // ---- WriteTableRibbonAsync ----

    private static async Task<(FakeDataverseClient Client, LiveTableRibbon Live)> ReadLive(XElement? diff = null)
    {
        var client = ClientWithTable(diff);
        var live = (await GatewayOver(client).ReadTableRibbonsAsync(EnvironmentUrl, "token", [Table], SolutionPublisher, CancellationToken.None))[Table];
        client.SolutionCallLog.Clear();
        client.CreateSolutionCalls.Clear();
        client.DeleteSolutionCalls.Clear();
        client.AddSolutionComponentCalls.Clear();
        client.ExportSolutionCalls.Clear();
        return (client, live);
    }

    // REQ-18: the package built from the export carries the merged diff; the import overwrites unmanaged customisations under a new job id.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task WriteTableRibbonAsync_ImportsAPackageHoldingTheMergedDiffWithOverwriteAndAJobId()
    {
        var (client, live) = await ReadLive();

        await GatewayOver(client).WriteTableRibbonAsync(EnvironmentUrl, "token", live, LiveDiffFull(), CancellationToken.None);

        var import = client.ImportSolutionCalls.Single();
        Expect.True(import.OverwriteUnmanagedCustomizations, "REQ-18: OverwriteUnmanagedCustomizations is true.");
        Expect.True(import.ImportJobId != Guid.Empty, "REQ-18: a new ImportJobId is passed.");
        var written = RibbonSolutionPackage.ReadTables(import.Zip)[SchemaName].RibbonDiffXml;
        Expect.True(Equivalent(written, LiveDiffFull()), "REQ-18: the imported package holds the merged diff.");
    }

    // The result is read under the same job id the import was given.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task WriteTableRibbonAsync_ReadsTheImportJobItGave()
    {
        var (client, live) = await ReadLive();
        Guid? readJob = null;
        client.ImportJobData = id => { readJob = id; return Text("jobdata_success.xml"); };

        await GatewayOver(client).WriteTableRibbonAsync(EnvironmentUrl, "token", live, LiveDiffFull(), CancellationToken.None);

        Expect.Equal<Guid?>(client.ImportSolutionCalls.Single().ImportJobId, readJob, "REQ-18: the verdict is read from the job the import was started with.");
    }

    // "Delete the temporary solution. The import re-creates it under the name in solution.xml": after a write nothing is left.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task WriteTableRibbonAsync_DeletesTheTemporarySolutionTheImportCreated()
    {
        var (client, live) = await ReadLive();

        await GatewayOver(client).WriteTableRibbonAsync(EnvironmentUrl, "token", live, LiveDiffFull(), CancellationToken.None);

        Expect.True(client.CreatedSolutions.Count == 0, $"REQ-18: the solution the import re-created should be deleted. Calls: <{string.Join(", ", client.SolutionCallLog)}>.");
        Expect.True(client.SolutionCallLog.Count == 2 && client.SolutionCallLog[0].StartsWith("import:", StringComparison.Ordinal) && client.SolutionCallLog[1].StartsWith("delete:", StringComparison.Ordinal), $"REQ-18: import, then delete. Calls: <{string.Join(", ", client.SolutionCallLog)}>.");
    }

    // The write never publishes: that is the import service's separate step.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task WriteTableRibbonAsync_NeverPublishes()
    {
        var (client, live) = await ReadLive();

        await GatewayOver(client).WriteTableRibbonAsync(EnvironmentUrl, "token", live, LiveDiffFull(), CancellationToken.None);

        PublishAssertions.NothingPublished(client, "REQ-18: the write must not publish.");
    }

    // Live: a broken reference is a 204 with succeeded="warning" and a result="failure" entry. It must be an error carrying the errortext.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task WriteTableRibbonAsync_AJobWithAFailureEntry_ThrowsRibbonImportFailedWithTheErrorText()
    {
        var (client, live) = await ReadLive();
        client.ImportJobData = _ => Text("jobdata_failure_entry.xml");

        var thrown = await Assert.ThrowsAsync<RibbonImportFailedException>(() => GatewayOver(client).WriteTableRibbonAsync(EnvironmentUrl, "token", live, LiveDiffFull(), CancellationToken.None));

        Expect.Contains("tn.nonexistent.Command", thrown.Message, "REQ-18: the Dataverse errortext should reach the user.");
        Expect.True(client.CreatedSolutions.Count == 0, "REQ-18: the temporary solution is deleted after a failed import too.");
        PublishAssertions.NothingPublished(client, "REQ-18: a failed import must not publish.");
    }

    // Live: a rejected package is a synchronous 400; the same exception type, with the message.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task WriteTableRibbonAsync_ARejectedPackage_ThrowsRibbonImportFailedWithTheMessage()
    {
        var (client, live) = await ReadLive();
        client.ImportSolutionFailure = new HttpRequestException("Dataverse request failed (400 BadRequest): not declared in the solution file as a root component");

        var thrown = await Assert.ThrowsAsync<RibbonImportFailedException>(() => GatewayOver(client).WriteTableRibbonAsync(EnvironmentUrl, "token", live, LiveDiffFull(), CancellationToken.None));

        Expect.Contains("root component", thrown.Message, "REQ-18: the 400's reason should reach the user.");
    }

    // No job row at all: the result can't be known, so it isn't reported as a success.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task WriteTableRibbonAsync_WhenTheImportJobCannotBeRead_IsAFailure()
    {
        var (client, live) = await ReadLive();
        client.ImportJobData = _ => null;

        await Assert.ThrowsAsync<RibbonImportFailedException>(() => GatewayOver(client).WriteTableRibbonAsync(EnvironmentUrl, "token", live, LiveDiffFull(), CancellationToken.None));
    }

    // ---- Membership (REQ-19, decision 1) ----

    [Fact]
    [Trait("Requirement", "REQ-19")]
    public async Task GetSolutionMembershipAsync_ReturnsWhatDataverseHoldsForTheTableInTheSolution()
    {
        var client = ClientWithTable();
        client.EntityMembership = (solution, table) => solution == "qadsolution" && table == Table ? new SolutionEntityMembership(true, 1) : new SolutionEntityMembership(false, null);

        var membership = await GatewayOver(client).GetSolutionMembershipAsync(EnvironmentUrl, "token", Identity(), "qadsolution", CancellationToken.None);

        Expect.Equal(new SolutionEntityMembership(true, 1), membership, "REQ-19: the table is asked about by logical name in the named solution.");
    }

    // Decision 1: a table absent from the solution is added with type 1, DoNotIncludeSubcomponents true and AddRequiredComponents false.
    [Fact]
    [Trait("Requirement", "REQ-19")]
    public async Task EnsureTableRibbonInSolutionAsync_AddsTheTableWithoutSubcomponentsToTheNamedSolution()
    {
        var client = ClientWithTable();

        await GatewayOver(client).EnsureTableRibbonInSolutionAsync(EnvironmentUrl, "token", Identity(), "qadsolution", CancellationToken.None);

        Expect.Equal((Identity().MetadataId, 1, "qadsolution", false, true), client.AddSolutionComponentCalls.Single(), "REQ-19: AddSolutionComponent type 1, the table's MetadataId, subcomponents not included, required components not added.");
    }
}
