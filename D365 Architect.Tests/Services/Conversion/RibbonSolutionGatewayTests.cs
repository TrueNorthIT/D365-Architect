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
/// REQ-18 the temporary-solution read (the Default solution's publisher, a <c>tn_ribbon_</c> solution, the table added as component type 1 without
/// subcomponents, an unmanaged export, the solution always deleted), the import with the verdict rule (non-2xx, <c>succeeded</c> other than <c>success</c>, any
/// <c>result="failure"</c>), never a publish, the effective ribbon through <c>RetrieveEntityRibbon</c>, and the <c>--solution</c> membership calls (REQ-19). The wire
/// format of each call is in <c>DataverseClientRibbonTests</c>; the zip handling in <c>RibbonSolutionPackageTests</c>.
/// </summary>
[Trait("Feature", "ribbons")]
public sealed class RibbonSolutionGatewayTests
{
    private const string TempPrefix = "tn_ribbon_";

    private static readonly PublisherIdentity SolutionPublisher = new(new Guid("44444444-4444-4444-4444-444444444444"), "tnsolution", "ts");
    private static readonly PublisherIdentity DefaultPublisher = new(new Guid("66666666-6666-6666-6666-666666666666"), "DefaultPublisherorg", "org");

    private static FakeDataverseClient ClientWithTable(XElement? diff = null)
    {
        var client = new FakeDataverseClient();
        client.RibbonTableIdentities[Table] = Identity();
        client.SolutionPublishers["qadsolution"] = SolutionPublisher;
        client.SolutionPublishers["Default"] = DefaultPublisher;
        client.ExportSolution = (solution, _) => ExportedSolutionZip(solution, (SchemaName, diff ?? LiveDiffBasic()));
        client.ImportJobData = _ => Text("jobdata_success.xml");
        client.RetrieveEntityRibbon = RetrieveFromFixtures();
        return client;
    }

    private static RibbonSolutionGateway GatewayOver(FakeDataverseClient client, RecordingRibbonWarningReporter? warnings = null) => new(client, warnings ?? new RecordingRibbonWarningReporter());

    // ---- ReadTableRibbonsAsync ----

    // REQ-18, "Table diff (read)": create the temporary solution under the Default solution's publisher (never another solution's: open question 15), add the table (type 1, subcomponents not included), export it unmanaged, read it, delete it.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task ReadTableRibbonsAsync_UsesATemporarySolutionAndDeletesItAfterwards()
    {
        var client = ClientWithTable();

        var result = await GatewayOver(client).ReadTableRibbonsAsync(EnvironmentUrl, "token", [Table], CancellationToken.None);

        var created = client.CreateSolutionCalls.Single();
        Expect.True(created.UniqueName.StartsWith(TempPrefix, StringComparison.Ordinal), $"REQ-18: the temporary solution's name should start with '{TempPrefix}'. Actual: <{created.UniqueName}>.");
        Expect.Equal(DefaultPublisher.PublisherId, created.PublisherId, "REQ-18: it is created under the Default solution's publisher, which the write's package then carries.");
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

        var result = await GatewayOver(client).ReadTableRibbonsAsync(EnvironmentUrl, "token", [Table], CancellationToken.None);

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

        var result = await GatewayOver(client).ReadTableRibbonsAsync(EnvironmentUrl, "token", [Table], CancellationToken.None);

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

        var result = await GatewayOver(client).ReadTableRibbonsAsync(EnvironmentUrl, "token", [Table, "tn_other"], CancellationToken.None);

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

        var thrown = await Assert.ThrowsAsync<InvalidDataException>(() => GatewayOver(client).ReadTableRibbonsAsync(EnvironmentUrl, "token", ["tn_nothing"], CancellationToken.None));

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

        await Assert.ThrowsAsync<HttpRequestException>(() => GatewayOver(client).ReadTableRibbonsAsync(EnvironmentUrl, "token", [Table], CancellationToken.None));

        Expect.True(client.CreatedSolutions.Count == 0 && client.DeleteSolutionCalls.Count == 1, $"REQ-18: the temporary solution should be deleted even when the export throws. Calls: <{string.Join(", ", client.SolutionCallLog)}>.");
    }

    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task ReadTableRibbonsAsync_TwoReads_UseDifferentTemporarySolutionNames()
    {
        var client = ClientWithTable();
        var gateway = GatewayOver(client);

        await gateway.ReadTableRibbonsAsync(EnvironmentUrl, "token", [Table], CancellationToken.None);
        await gateway.ReadTableRibbonsAsync(EnvironmentUrl, "token", [Table], CancellationToken.None);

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
        var live = (await GatewayOver(client).ReadTableRibbonsAsync(EnvironmentUrl, "token", [Table], CancellationToken.None))[Table];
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

        await GatewayOver(client).WriteTableRibbonAsync(EnvironmentUrl, "token", live, LiveDiffFull(), Guid.NewGuid(), CancellationToken.None);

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

        await GatewayOver(client).WriteTableRibbonAsync(EnvironmentUrl, "token", live, LiveDiffFull(), Guid.NewGuid(), CancellationToken.None);

        Expect.Equal<Guid?>(client.ImportSolutionCalls.Single().ImportJobId, readJob, "REQ-18: the verdict is read from the job the import was started with.");
    }

    // "Delete the temporary solution. The import re-creates it under the name in solution.xml": after a write nothing is left.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task WriteTableRibbonAsync_DeletesTheTemporarySolutionTheImportCreated()
    {
        var (client, live) = await ReadLive();

        await GatewayOver(client).WriteTableRibbonAsync(EnvironmentUrl, "token", live, LiveDiffFull(), Guid.NewGuid(), CancellationToken.None);

        Expect.True(client.CreatedSolutions.Count == 0, $"REQ-18: the solution the import re-created should be deleted. Calls: <{string.Join(", ", client.SolutionCallLog)}>.");
        Expect.True(client.SolutionCallLog.Count == 2 && client.SolutionCallLog[0].StartsWith("import:", StringComparison.Ordinal) && client.SolutionCallLog[1].StartsWith("delete:", StringComparison.Ordinal), $"REQ-18: import, then delete. Calls: <{string.Join(", ", client.SolutionCallLog)}>.");
    }

    // REQ-18: Ctrl+C while the import package is being built, before anything is sent. The token is cancelled by the time the package is ready, so nothing is sent: no
    // ImportSolution call, no job to read, and no temporary solution to delete (the import never ran to create one). The cancellation is thrown as
    // RibbonImportNotSentException, which tells the import service there is nothing to wait for or reset.
    // Code path: RibbonSolutionGateway.WriteTableRibbonAsync (the token is checked once the package is built, before ImportSolutionAsync).
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task WriteTableRibbonAsync_WhenCancelledBeforeTheImportIsSent_SendsNothingAndDeletesNothing()
    {
        var (client, live) = await ReadLive();
        var jobDataReads = 0;
        client.ImportJobData = _ => { jobDataReads++; return Text("jobdata_success.xml"); };
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAsync<RibbonImportNotSentException>(() => GatewayOver(client).WriteTableRibbonAsync(EnvironmentUrl, "token", live, LiveDiffFull(), Guid.NewGuid(), cancellation.Token));

        Expect.Empty(client.ImportSolutionCalls, $"REQ-18: nothing is sent once the token is cancelled. Calls: <{string.Join(", ", client.SolutionCallLog)}>.");
        Expect.Equal(0, jobDataReads, "REQ-18: no import was started, so no job is read.");
        Expect.Empty(client.SolutionCallLog, $"REQ-18: and there is no temporary solution to delete. Calls: <{string.Join(", ", client.SolutionCallLog)}>.");
    }

    // The write never publishes: that is the import service's separate step.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task WriteTableRibbonAsync_NeverPublishes()
    {
        var (client, live) = await ReadLive();

        await GatewayOver(client).WriteTableRibbonAsync(EnvironmentUrl, "token", live, LiveDiffFull(), Guid.NewGuid(), CancellationToken.None);

        PublishAssertions.NothingPublished(client, "REQ-18: the write must not publish.");
    }

    // Live: a broken reference is a 204 with succeeded="warning" and a result="failure" entry. It must be an error carrying the errortext.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task WriteTableRibbonAsync_AJobWithAFailureEntry_ThrowsRibbonImportFailedWithTheErrorText()
    {
        var (client, live) = await ReadLive();
        client.ImportJobData = _ => Text("jobdata_failure_entry.xml");

        var thrown = await Assert.ThrowsAsync<RibbonImportFailedException>(() => GatewayOver(client).WriteTableRibbonAsync(EnvironmentUrl, "token", live, LiveDiffFull(), Guid.NewGuid(), CancellationToken.None));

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

        var thrown = await Assert.ThrowsAsync<RibbonImportFailedException>(() => GatewayOver(client).WriteTableRibbonAsync(EnvironmentUrl, "token", live, LiveDiffFull(), Guid.NewGuid(), CancellationToken.None));

        Expect.Contains("root component", thrown.Message, "REQ-18: the 400's reason should reach the user.");
    }

    // No job row at all: the result can't be known, so it isn't reported as a success.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task WriteTableRibbonAsync_WhenTheImportJobCannotBeRead_IsAFailure()
    {
        var (client, live) = await ReadLive();
        client.ImportJobData = _ => null;

        await Assert.ThrowsAsync<RibbonImportFailedException>(() => GatewayOver(client).WriteTableRibbonAsync(EnvironmentUrl, "token", live, LiveDiffFull(), Guid.NewGuid(), CancellationToken.None));
    }

    // REQ-18: the import was sent, but what came back for its job can't be parsed, so whether it applied is unknown: the failure says so (OutcomeUnknown), which is what
    // makes the reset wait for the job, as after a timeout, instead of racing an import that may still be running.
    // Code path: RibbonSolutionGateway.WriteTableRibbonAsync (the catch around TryGetImportJobDataAsync).
    [Theory]
    [Trait("Requirement", "REQ-18")]
    [InlineData("json")]
    [InlineData("format")]
    [InlineData("invalid data")]
    public async Task WriteTableRibbonAsync_WhenTheImportJobDataCannotBeParsed_ThrowsAFailureWhoseOutcomeIsUnknown(string kind)
    {
        var (client, live) = await ReadLive();
        client.ImportJobData = _ => throw (kind switch
        {
            "json" => new System.Text.Json.JsonException("'<' is an invalid start of a value."),
            "format" => new FormatException("The job data could not be parsed."),
            _ => new InvalidDataException("The job data is not the expected XML."),
        });

        var thrown = await Assert.ThrowsAsync<RibbonImportFailedException>(() => GatewayOver(client).WriteTableRibbonAsync(EnvironmentUrl, "token", live, LiveDiffFull(), Guid.NewGuid(), CancellationToken.None));

        Expect.True(thrown.OutcomeUnknown, $"REQ-18 ({kind}): an import whose job data can't be parsed has an unknown outcome, so the reset waits for its job. Message: <{thrown.Message}>.");
    }

    // The import runs under the job id the caller gives, so the caller can check that job after a timeout.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task WriteTableRibbonAsync_ImportsUnderTheJobIdItIsGiven()
    {
        var (client, live) = await ReadLive();
        var importJobId = Guid.NewGuid();

        await GatewayOver(client).WriteTableRibbonAsync(EnvironmentUrl, "token", live, LiveDiffFull(), importJobId, CancellationToken.None);

        Expect.Equal(importJobId, client.ImportSolutionCalls.Single().ImportJobId, "REQ-18: ImportSolution is given the caller's ImportJobId.");
    }

    // ---- WaitForImportJobToFinishAsync ----

    private static RibbonSolutionGateway QuicklyPollingGatewayOver(FakeDataverseClient client) => new(client, new RecordingRibbonWarningReporter()) { ImportJobPollInterval = TimeSpan.FromMilliseconds(1) };

    // A job that has finished (completedon set) is reported finished; it is asked for by the id given.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task WaitForImportJobToFinishAsync_AFinishedJob_IsTrue()
    {
        var client = ClientWithTable();
        var importJobId = Guid.NewGuid();
        client.ImportJobStatusOf = _ => new ImportJobStatus(DateTimeOffset.UtcNow);

        var finished = await QuicklyPollingGatewayOver(client).WaitForImportJobToFinishAsync(EnvironmentUrl, "token", importJobId, TimeSpan.FromMinutes(1), CancellationToken.None);

        Expect.True(finished, "REQ-18: a job with completedon set has finished.");
        Expect.Sequence([importJobId], client.ImportJobStatusCalls, "REQ-18: the job is read by the id given, once.");
    }

    // A job still running is checked again until it finishes.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task WaitForImportJobToFinishAsync_AJobThatFinishesLater_IsCheckedAgainUntilItHas()
    {
        var client = ClientWithTable();
        client.ImportJobStatusOf = _ => new ImportJobStatus(client.ImportJobStatusCalls.Count >= 3 ? DateTimeOffset.UtcNow : null);

        var finished = await QuicklyPollingGatewayOver(client).WaitForImportJobToFinishAsync(EnvironmentUrl, "token", Guid.NewGuid(), TimeSpan.FromMinutes(1), CancellationToken.None);

        Expect.True(finished, "REQ-18: the job finished on the third check.");
        Expect.Equal(3, client.ImportJobStatusCalls.Count, "REQ-18: checked until finished, then no more.");
    }

    // Still running, not there yet, or not readable when the time is up: not confirmed finished.
    [Theory]
    [InlineData("running")]
    [InlineData("missing")]
    [InlineData("unreadable")]
    [Trait("Requirement", "REQ-18")]
    public async Task WaitForImportJobToFinishAsync_AJobNotConfirmedFinishedInTime_IsFalse(string state)
    {
        var client = ClientWithTable();
        client.ImportJobStatusOf = state switch
        {
            "running" => _ => new ImportJobStatus(null),
            "missing" => _ => null,
            _ => _ => throw new HttpRequestException("Dataverse request failed (503 ServiceUnavailable)"),
        };

        var finished = await QuicklyPollingGatewayOver(client).WaitForImportJobToFinishAsync(EnvironmentUrl, "token", Guid.NewGuid(), TimeSpan.FromMilliseconds(50), CancellationToken.None);

        Expect.True(!finished, $"REQ-18: a job that is {state} can't be assumed finished.");
        Expect.True(client.ImportJobStatusCalls.Count >= 1, $"REQ-18: the job is checked at least once ({state}).");
    }

    // A status the client can't parse (a malformed response: FormatException or JsonException) is "status unknown", like one that can't be read: the job is not confirmed
    // finished, so the answer is false, and the caller (which is handling the import's own error) is not handed a parse failure.
    // Code path: RibbonSolutionGateway.WaitForImportJobToFinishAsync (the catch around TryGetImportJobStatusAsync).
    [Theory]
    [InlineData("format")]
    [InlineData("json")]
    [Trait("Requirement", "REQ-18")]
    public async Task WaitForImportJobToFinishAsync_AStatusThatCannotBeParsed_IsNotConfirmedFinishedAndDoesNotThrow(string kind)
    {
        var client = ClientWithTable();
        client.ImportJobStatusOf = _ => throw (kind == "format" ? new FormatException("The status could not be parsed.") : new System.Text.Json.JsonException("The status could not be parsed."));

        var finished = await QuicklyPollingGatewayOver(client).WaitForImportJobToFinishAsync(EnvironmentUrl, "token", Guid.NewGuid(), TimeSpan.FromMilliseconds(50), CancellationToken.None);

        Expect.True(!finished, $"REQ-18 ({kind}): a status that can't be parsed can't confirm the job finished.");
        Expect.True(client.ImportJobStatusCalls.Count >= 1, $"REQ-18 ({kind}): the job is checked at least once.");
    }

    // ---- Clean-up failures: never replace the real outcome ----

    private static string TemporarySolutionOf(FakeDataverseClient client) =>
        client.SolutionCallLog.Select(call => call[(call.IndexOf(':') + 1)..]).First(name => name.StartsWith(TempPrefix, StringComparison.Ordinal));

    private static void ExpectAWarningNaming(RecordingRibbonWarningReporter warnings, string temporarySolution, string because) =>
        Expect.True(warnings.Warnings.Any(warning => warning.Contains(temporarySolution, StringComparison.Ordinal)), $"{because} Warnings: <{string.Join(" | ", warnings.Warnings)}>.");

    // A failed export is the error the user sees, even when deleting the temporary solution afterwards fails too; the leftover solution is named in a warning.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task ReadTableRibbonsAsync_WhenTheExportAndTheDeleteBothFail_ThrowsTheExportFailureAndWarnsNamingTheSolution()
    {
        var client = ClientWithTable();
        var warnings = new RecordingRibbonWarningReporter();
        client.ExportSolution = (_, _) => throw new HttpRequestException("export failed");
        client.DeleteSolutionFailure = new HttpRequestException("delete failed");

        var thrown = await Assert.ThrowsAsync<HttpRequestException>(() => GatewayOver(client, warnings).ReadTableRibbonsAsync(EnvironmentUrl, "token", [Table], CancellationToken.None));

        Expect.Equal("export failed", thrown.Message, "REQ-18: the clean-up failure must not replace the export's error.");
        ExpectAWarningNaming(warnings, TemporarySolutionOf(client), "REQ-18: the temporary solution left behind should be named so it can be deleted by hand.");
    }

    // The read worked, so a failed delete is a warning, not a failed command.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task ReadTableRibbonsAsync_WhenOnlyTheDeleteFails_ReturnsTheDiffAndWarnsNamingTheSolution()
    {
        var client = ClientWithTable();
        var warnings = new RecordingRibbonWarningReporter();
        client.DeleteSolutionFailure = new HttpRequestException("delete failed");

        var result = await GatewayOver(client, warnings).ReadTableRibbonsAsync(EnvironmentUrl, "token", [Table], CancellationToken.None);

        Expect.True(Equivalent(result[Table].RibbonDiffXml, LiveDiffBasic()), "REQ-18: the diff is still returned.");
        ExpectAWarningNaming(warnings, TemporarySolutionOf(client), "REQ-18: the temporary solution left behind should be named in a warning.");
    }

    // A failed import keeps Dataverse's reason when the clean-up fails too: the delete, or the lookup before it.
    [Theory]
    [InlineData("delete")]
    [InlineData("lookup")]
    [Trait("Requirement", "REQ-18")]
    public async Task WriteTableRibbonAsync_WhenTheImportFailsAndTheCleanUpFails_ThrowsTheImportFailureAndWarnsNamingTheSolution(string failingStep)
    {
        var (client, live) = await ReadLive();
        var warnings = new RecordingRibbonWarningReporter();
        client.ImportJobData = _ => Text("jobdata_failure_entry.xml");
        if (failingStep == "delete")
        {
            client.DeleteSolutionFailure = new HttpRequestException("delete failed");
        }
        else
        {
            client.SolutionIdLookupFailure = new TimeoutException("lookup timed out");
        }

        var thrown = await Assert.ThrowsAsync<RibbonImportFailedException>(() => GatewayOver(client, warnings).WriteTableRibbonAsync(EnvironmentUrl, "token", live, LiveDiffFull(), Guid.NewGuid(), CancellationToken.None));

        Expect.Contains("tn.nonexistent.Command", thrown.Message, $"REQ-18: Dataverse's reason must survive a failed clean-up ({failingStep}).");
        ExpectAWarningNaming(warnings, TemporarySolutionOf(client), $"REQ-18: the temporary solution left behind ({failingStep} failed) should be named in a warning.");
    }

    // The write succeeded, so a failed delete is a warning, not a failed command.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task WriteTableRibbonAsync_WhenOnlyTheDeleteFails_SucceedsAndWarnsNamingTheSolution()
    {
        var (client, live) = await ReadLive();
        var warnings = new RecordingRibbonWarningReporter();
        client.DeleteSolutionFailure = new HttpRequestException("delete failed");

        await GatewayOver(client, warnings).WriteTableRibbonAsync(EnvironmentUrl, "token", live, LiveDiffFull(), Guid.NewGuid(), CancellationToken.None);

        ExpectAWarningNaming(warnings, TemporarySolutionOf(client), "REQ-18: the temporary solution left behind should be named in a warning.");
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
