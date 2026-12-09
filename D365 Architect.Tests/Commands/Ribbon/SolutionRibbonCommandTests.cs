using D365Architect.Services.Conversion;
using D365Architect.Services.Conversion.Models;
using D365Architect.Services.Dataverse;
using D365Architect.Tests.TestSupport;
using Xunit;
using static D365Architect.Tests.TestSupport.RibbonFixtures;

namespace D365Architect.Tests.Commands.Ribbon;

/// <summary>
/// REQ-19: <c>solution export</c> writes <c>&lt;table&gt;/&lt;table&gt;.ribbon.yml</c> and <c>solution import</c> imports it, with <c>--solution</c> passed on (<c>docs/ribbon-design.md</c>,
/// "Solution export and import"), through the real command tree (<see cref="RibbonCliHost"/>). Export: the export service is faked and returns a canned
/// <see cref="SolutionExportResult"/> (how it is built is covered by <c>SolutionExportServiceRibbonTests</c>). Import: a folder holding just a table's ribbon file, over
/// <see cref="FakeRibbonSolutionGateway"/> (the stage order itself is pinned by <c>SolutionImportOrchestratorRibbonTests</c>).
/// In the "Console" collection because it swaps <c>AnsiConsole.Console</c>.
/// </summary>
[Collection(ConsoleCollection.Name)]
[Trait("Feature", "ribbons")]
public sealed class SolutionRibbonCommandTests : IDisposable
{
    private const string SolutionName = "qadsolution";
    private const string ExampleRibbon = "table: tn_example\nribbons:\n  - ribbon: form\n    hide:\n      - Mscrm.Form.tn_example.Deactivate\n";

    private sealed class CannedSolutionExport(SolutionExportResult result) : ISolutionExportService
    {
        public Task<SolutionExportResult> ExportSolutionAsync(Uri environmentUrl, string accessToken, string solutionUniqueName, CancellationToken cancellationToken, IReadOnlyCollection<string>? tables = null) =>
            Task.FromResult(result);
    }

    private readonly TempDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    // ---- solution export ----

    private Task<int> Export(ConsoleHarness console) =>
        new RibbonCliHost
        {
            SolutionExport = new CannedSolutionExport(new SolutionExportResult(
            [
                new SolutionExportEntity("tn_example", "logicalName: tn_example\n", [], [], RibbonYaml: ExampleRibbon),
                new SolutionExportEntity("tn_plain", "logicalName: tn_plain\n", [], [], RibbonYaml: null),
            ],
            ChoicesYaml: null)),
        }.RunAsync(console, "solution", "export", "--solution", SolutionName, "--output", _directory.Path);

    // REQ-19: "`solution export` writes `<table>/<table>.ribbon.yml` when the diff is non-empty": in each table's folder, as the export produced it.
    // Code path: ExportSolutionCommand writes SolutionExportEntity.RibbonYaml to <output>/<solution>/<table>/<table>.ribbon.yml.
    [Fact]
    [Trait("Requirement", "REQ-19")]
    public async Task SolutionExport_WritesATablesRibbonFileIntoItsFolder()
    {
        using var console = new ConsoleHarness();

        var exitCode = await Export(console);

        Expect.Equal(0, exitCode, $"REQ-19: solution export should succeed. Output: <{console.Output}>");
        var path = Path.Combine(_directory.Path, SolutionName, "tn_example", "tn_example.ribbon.yml");
        Expect.True(File.Exists(path), $"REQ-19: expected '{path}' to be written.");
        Expect.Equal(ExampleRibbon, File.ReadAllText(path), "REQ-19: the ribbon file's text should be what the export produced, unchanged.");
    }

    // REQ-19 with REQ-2: a table with an empty diff gets no ribbon file, but keeps its table file.
    [Fact]
    [Trait("Requirement", "REQ-19")]
    public async Task SolutionExport_ATableWithoutRibbonCustomisationsGetsNoRibbonFile()
    {
        using var console = new ConsoleHarness();

        await Export(console);

        Expect.True(File.Exists(Path.Combine(_directory.Path, SolutionName, "tn_example", "tn_example.ribbon.yml")), "REQ-19: tn_example has ribbon customisations, so its ribbon file should be written (the contrast with tn_plain below).");
        Expect.True(!File.Exists(Path.Combine(_directory.Path, SolutionName, "tn_plain", "tn_plain.ribbon.yml")), "REQ-2/REQ-19: tn_plain has no ribbon customisations, so no ribbon file is written.");
        Expect.True(File.Exists(Path.Combine(_directory.Path, SolutionName, "tn_plain", "tn_plain.table.yml")), "the table's own file should still be written.");
    }

    private sealed class PlainTableExport : ITableExportService
    {
        public Task<string> ExportTableAsync(Uri environmentUrl, string accessToken, string entityLogicalName, string? solutionUniqueName, CancellationToken cancellationToken) =>
            Task.FromResult($"logicalName: {entityLogicalName}\n");
    }

    private sealed class NoViewExport : IViewExportService
    {
        public Task<IReadOnlyList<ExportedView>> ExportViewsAsync(Uri environmentUrl, string accessToken, string entityLogicalName, string? solutionUniqueName, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ExportedView>>([]);
    }

    private sealed class NoFormExport : IFormExportService
    {
        public Task<IReadOnlyList<ExportedForm>> ExportFormsAsync(Uri environmentUrl, string accessToken, string entityLogicalName, string? solutionUniqueName, Guid? formId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ExportedForm>>([]);

        public Task<IReadOnlyList<FormSummary>> ListFormsAsync(Uri environmentUrl, string accessToken, string entityLogicalName, string? solutionUniqueName, CancellationToken cancellationToken) => throw new NotImplementedException();

        public ExportedForm ExportFormFromXml(string path, string entityLogicalName, string? type) => throw new NotImplementedException();
    }

    private sealed class NoChoiceExport : IGlobalChoiceExportService
    {
        public Task<string> ExportGlobalChoicesAsync(Uri environmentUrl, string accessToken, string? solutionUniqueName, CancellationToken cancellationToken) =>
            Task.FromResult(GlobalChoiceYamlSerializer.ToYaml([]));
    }

    // REQ-19 with REQ-2: solution export reads every table's ribbon, and with it the effective ribbons of a table whose diff adds controls to a container, before it writes
    // any file. When one table's effective ribbon can't be read, the whole export stops with the error and exit code 1, and nothing is written: not that table's files, and
    // not the other tables' either, so the folder is never left half-exported.
    // Code path: SolutionExportService.ExportSolutionAsync (RibbonExportService.ExportManyAsync, before ExportSolutionCommand writes) and ExportSolutionCommand's catch.
    [Fact]
    [Trait("Requirement", "REQ-19")]
    public async Task SolutionExport_WhenOneTablesEffectiveRibbonCannotBeRead_StopsWithTheErrorAndWritesNothing()
    {
        using var console = new ConsoleHarness();
        var gateway = new FakeRibbonSolutionGateway
        {
            LiveDiff = LiveDiffBasic(),
            Effective = location => location == RibbonLocations.SubGrid ? throw new HttpRequestException("Dataverse request failed (503 ServiceUnavailable): try again") : Effective(location),
        };
        var dataverse = new FakeDataverseClient { SolutionEntityLogicalNames = _ => ["tn_example", "tn_other"] };
        var solutionExport = new SolutionExportService(dataverse, new PlainTableExport(), new NoViewExport(), new NoFormExport(), new NoChoiceExport(), new FakeSecurityExportService(),
            new RibbonExportService(gateway, new RibbonDiffReader()));
        var exitCode = -1;

        var escaped = await Record.ExceptionAsync(async () => exitCode = await new RibbonCliHost { Gateway = gateway, SolutionExport = solutionExport }
            .RunAsync(console, "solution", "export", "--solution", SolutionName, "--output", _directory.Path));

        Expect.True(escaped is null, $"REQ-19: the failure is reported by the command, not thrown. Escaped: <{escaped?.GetType().Name}: {escaped?.Message}>. Output: <{console.Output}>");
        Expect.Equal(1, exitCode, $"REQ-19: a failed ribbon read fails the export. Output: <{console.Output}>");
        Expect.Contains("503 ServiceUnavailable", console.Output, "REQ-19: the output gives the error.");
        var written = Directory.Exists(_directory.Path) ? Directory.GetFiles(_directory.Path, "*", SearchOption.AllDirectories) : [];
        Expect.Empty(written, $"REQ-19: nothing is written, for any table. Written: <{string.Join(", ", written)}>.");
    }

    /// <summary>Runs <c>solution export</c> of a solution holding tn_example over the real ribbon gateway on <paramref name="client"/>, returning the exit code and what escaped.</summary>
    private async Task<(int ExitCode, Exception? Escaped)> ExportOverTheRealRibbonGateway(ConsoleHarness console, FakeDataverseClient client)
    {
        client.SolutionEntityLogicalNames = _ => ["tn_example"];
        var ribbonExport = new RibbonExportService(new RibbonSolutionGateway(client, new RecordingRibbonWarningReporter()), new RibbonDiffReader());
        var solutionExport = new SolutionExportService(client, new PlainTableExport(), new NoViewExport(), new NoFormExport(), new NoChoiceExport(), new FakeSecurityExportService(), ribbonExport);
        var exitCode = -1;
        var escaped = await Record.ExceptionAsync(async () => exitCode = await new RibbonCliHost { Client = client, SolutionExport = solutionExport }
            .RunAsync(console, "solution", "export", "--solution", SolutionName, "--output", _directory.Path));
        return (exitCode, escaped);
    }

    private void ExpectNothingWritten(string requirementNote)
    {
        var written = Directory.Exists(_directory.Path) ? Directory.GetFiles(_directory.Path, "*", SearchOption.AllDirectories) : [];
        Expect.Empty(written, $"{requirementNote}: nothing is written, not even the table file read before the ribbon. Written: <{string.Join(", ", written)}>.");
    }

    private static byte[] Gzip(string text)
    {
        using var compressed = new MemoryStream();
        using (var gzip = new System.IO.Compression.GZipStream(compressed, System.IO.Compression.CompressionMode.Compress))
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(text);
            gzip.Write(bytes, 0, bytes.Length);
        }

        return compressed.ToArray();
    }

    // REQ-19 with REQ-2: an effective ribbon that isn't well-formed XML (EffectiveRibbonParser.Parse throws XmlException) is a failed read like any other: solution export
    // stops with an error naming the cause and exit code 1, not an unhandled exception, and nothing is written.
    // Code path: RibbonSolutionGateway.GetEffectiveRibbonAsync under SolutionExportService.ExportSolutionAsync, and ExportSolutionCommand's catch.
    [Fact]
    [Trait("Requirement", "REQ-19")]
    public async Task SolutionExport_WhenOneTablesEffectiveRibbonIsNotWellFormedXml_FailsClearlyAndWritesNothing()
    {
        using var console = new ConsoleHarness();
        var client = ClientServingTheFixtureTable();
        client.RetrieveEntityRibbon = (_, _) => Gzip("<RibbonDefinition><UI><Ribbon>");

        var (exitCode, escaped) = await ExportOverTheRealRibbonGateway(console, client);

        Expect.True(escaped is null, $"REQ-19: the failure is reported by the command, not thrown. Escaped: <{escaped?.GetType().Name}: {escaped?.Message}>. Output: <{console.Output}>");
        Expect.Equal(1, exitCode, $"REQ-19: an unreadable effective ribbon fails the export. Output: <{console.Output}>");
        Expect.Contains("Couldn't export the ribbon of 'tn_example'", console.Output, "REQ-19: the output names the table whose ribbon couldn't be exported.");
        Expect.Contains("Unexpected end of file", console.Output, "REQ-19: and why.");
        ExpectNothingWritten("REQ-19");
    }

    // REQ-19: the ribbon read exports a temporary solution, which can take up to the transaction timeout. When it times out (TimeoutException), solution export stops
    // with an error naming the cause and exit code 1, not an unhandled exception, and nothing is written.
    // Code path: RibbonSolutionGateway.ReadTableRibbonsAsync (ExportSolutionAsync) under SolutionExportService.ExportSolutionAsync, and ExportSolutionCommand's catch.
    [Fact]
    [Trait("Requirement", "REQ-19")]
    public async Task SolutionExport_WhenTheRibbonReadsTemporarySolutionExportTimesOut_FailsClearlyAndWritesNothing()
    {
        using var console = new ConsoleHarness();
        var client = ClientServingTheFixtureTable();
        client.ExportSolution = (_, _) => throw new TimeoutException("Dataverse didn't answer POST /api/data/v9.2/ExportSolution within 600 seconds.");

        var (exitCode, escaped) = await ExportOverTheRealRibbonGateway(console, client);

        Expect.True(escaped is null, $"REQ-19: the failure is reported by the command, not thrown. Escaped: <{escaped?.GetType().Name}: {escaped?.Message}>. Output: <{console.Output}>");
        Expect.Equal(1, exitCode, $"REQ-19: a timed-out ribbon read fails the export. Output: <{console.Output}>");
        Expect.Contains("Couldn't export the ribbon of 'tn_example'", console.Output, "REQ-19: the output names the table whose ribbon couldn't be exported.");
        Expect.Contains("within 600 seconds", console.Output, "REQ-19: and why.");
        ExpectNothingWritten("REQ-19");
    }

    private sealed class TimingOutTableExport : ITableExportService
    {
        public Task<string> ExportTableAsync(Uri environmentUrl, string accessToken, string entityLogicalName, string? solutionUniqueName, CancellationToken cancellationToken) =>
            throw new TimeoutException("Dataverse didn't answer GET /api/data/v9.2/EntityDefinitions within 100 seconds.");
    }

    // Only the ribbon read's failures are the ribbon feature's to report. A timeout of any other read during solution export (here the table's own export) is left as
    // develop leaves it: it isn't caught by the ribbon's handler, so it escapes the command as before (the test host propagates exceptions) and gets no ribbon message.
    // Code path: SolutionExportService.ExportSolutionAsync (ITableExportService.ExportTableAsync) and ExportSolutionCommand's catches.
    [Fact]
    [Trait("Requirement", "REQ-19")]
    public async Task SolutionExport_WhenANonRibbonReadTimesOut_TheTimeoutEscapesAsOnDevelop()
    {
        using var console = new ConsoleHarness();
        var gateway = new FakeRibbonSolutionGateway();
        var dataverse = new FakeDataverseClient { SolutionEntityLogicalNames = _ => ["tn_example"] };
        var solutionExport = new SolutionExportService(dataverse, new TimingOutTableExport(), new NoViewExport(), new NoFormExport(), new NoChoiceExport(), new FakeSecurityExportService(),
            new RibbonExportService(gateway, new RibbonDiffReader()));

        var escaped = await Record.ExceptionAsync(() => new RibbonCliHost { Gateway = gateway, SolutionExport = solutionExport }
            .RunAsync(console, "solution", "export", "--solution", SolutionName, "--output", _directory.Path));

        Expect.True(escaped is TimeoutException, $"REQ-19: a table read's timeout escapes the command, as on develop. Escaped: <{escaped?.GetType().Name}: {escaped?.Message}>. Output: <{console.Output}>");
        Expect.True(!console.Output.Contains("Couldn't export", StringComparison.Ordinal), $"REQ-19: the ribbon's handler doesn't report it. Output: <{console.Output}>");
    }

    // ---- solution import ----

    private string WriteRibbonFolder(RibbonDefinition definition)
    {
        var folder = Path.Combine(_directory.Path, "import");
        Directory.CreateDirectory(Path.Combine(folder, "tn_example"));
        File.WriteAllText(Path.Combine(folder, "tn_example", "tn_example.ribbon.yml"), RibbonYamlSerializer.ToYaml(definition));
        return folder;
    }

    private static RibbonDefinition ExtendButtonFile() => Definition(RibbonFixtures.Form(buttons: [new RibbonButton { Id = "tn.tn_example.Form.Extend", Label = Label("Extend"), After = SaveAndClose, Command = JavaScriptCommand("TnExample.extend", "tn_/scripts/tn_example.js", Crm("PrimaryControl")) }]));

    // REQ-19: "`solution import --whatif` shows the diff and writes nothing."
    [Fact]
    [Trait("Requirement", "REQ-19")]
    public async Task SolutionImport_WhatIf_ShowsTheRibbonDiffAndWritesNothing()
    {
        using var console = new ConsoleHarness();
        var gateway = new FakeRibbonSolutionGateway();
        var host = new RibbonCliHost { Gateway = gateway };

        var exitCode = await host.RunAsync(console, "solution", "import", "--input", WriteRibbonFolder(ExtendButtonFile()), "--solution", SolutionName, "--whatif");

        Expect.Equal(0, exitCode, $"REQ-19: --whatif should succeed. Output: <{console.Output}>");
        Expect.Contains("tn.tn_example.Form.Extend", console.Output, "REQ-19: the ribbon diff should be shown.");
        Expect.True(gateway.Written.Count == 0, "REQ-19: --whatif writes nothing.");
        PublishAssertions.NothingPublished(host.Client, "REQ-19: --whatif publishes nothing.");
    }

    // REQ-19: "the stage passes the solution's name as `--solution`": the table is added to it. The table is read through a temporary solution twice (preview, then the read-back after publish).
    [Fact]
    [Trait("Requirement", "REQ-19")]
    public async Task SolutionImport_Yes_ImportsTheRibbonFileWithTheSolutionNamePassedAsSolution()
    {
        using var console = new ConsoleHarness();
        var gateway = new FakeRibbonSolutionGateway();
        var host = new RibbonCliHost { Gateway = gateway };

        var exitCode = await host.RunAsync(console, "solution", "import", "--input", WriteRibbonFolder(ExtendButtonFile()), "--solution", SolutionName, "--yes");

        Expect.Equal(0, exitCode, $"REQ-19: --yes should import without asking. Output: <{console.Output}>");
        Expect.Equal(1, gateway.Written.Count, "REQ-19: the ribbon is written once.");
        Expect.Equal(2, gateway.ReadCalls.Count, "REQ-18: the table is read twice, once to preview and once to check the write after publishing.");
        Expect.Sequence([("tn_example", SolutionName)], gateway.EnsureCalls, "REQ-19: and the table is added to the solution.");
        Expect.Sequence(["tn_example"], host.Client.PublishEntityCalls, "REQ-18: solution import publishes the table as other stages do.");
    }

    // The one question solution import always asks, once for the whole run.
    [Fact]
    [Trait("Requirement", "REQ-19")]
    public async Task SolutionImport_AsksOnceAndImportsOnConfirmation()
    {
        using var console = new ConsoleHarness("y");
        var gateway = new FakeRibbonSolutionGateway();

        var exitCode = await new RibbonCliHost { Gateway = gateway }.RunAsync(console, "solution", "import", "--input", WriteRibbonFolder(ExtendButtonFile()), "--solution", SolutionName);

        Expect.Equal(0, exitCode, $"REQ-19: confirming once should import. Output: <{console.Output}>");
        Expect.Equal(1, gateway.Written.Count, "REQ-19: the ribbon is written after the single confirmation.");
    }

    // REQ-19 with REQ-16: a ribbon file that already matches the table is "no changes" for the solution import too.
    [Fact]
    [Trait("Requirement", "REQ-19")]
    public async Task SolutionImport_ARibbonFileThatAlreadyMatches_WritesNothing()
    {
        using var console = new ConsoleHarness();
        var yaml = ExtendButtonFile();
        var built = MergeOk(yaml);
        var gateway = new FakeRibbonSolutionGateway { LiveDiff = built };
        gateway.Effective = location => EffectiveRibbonParser.Parse(ApplyDiff(Text(EffectiveFileName(location)), built), location);

        var exitCode = await new RibbonCliHost { Gateway = gateway }.RunAsync(console, "solution", "import", "--input", WriteRibbonFolder(yaml), "--solution", SolutionName, "--yes");

        Expect.Equal(0, exitCode, $"REQ-19: nothing to import is not a failure. Output: <{console.Output}>");
        Expect.True(gateway.Written.Count == 0, "REQ-19/REQ-16: nothing is written when the table already has the file's ribbon.");
    }

    // REQ-14 through solution import: its --allow-removals is passed to the ribbon stage, so a live button the file doesn't claim is removed with it and kept without it.
    // Code path: ImportSolutionCommand.PreviewStepAsync (ImportRibbon stage) -> ImportRibbonCommand.Settings.AllowRemovals -> RibbonMergeEngine.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Requirement", "REQ-14")]
    public async Task SolutionImport_AllowRemovals_DecidesWhetherAnUnclaimedLiveButtonIsRemoved(bool allowRemovals)
    {
        using var console = new ConsoleHarness();
        var gateway = new FakeRibbonSolutionGateway { LiveDiff = LiveDiffBasic(), EffectiveIncludesLiveDiff = true };
        string[] arguments = ["solution", "import", "--input", WriteRibbonFolder(ExtendButtonFile()), "--solution", SolutionName, "--yes", .. allowRemovals ? new[] { "--allow-removals" } : []];

        var exitCode = await new RibbonCliHost { Gateway = gateway }.RunAsync(console, arguments);

        Expect.Equal(0, exitCode, $"REQ-14: the import should succeed (--allow-removals {allowRemovals}). Output: <{console.Output}>");
        var written = Assert.Single(gateway.Written).Diff;
        var sampleKept = CustomActions(written).Any(action => AttributeOf(action, "Id") == "tn.tn_example.Form.Sample.CustomAction");
        Expect.True(sampleKept != allowRemovals, allowRemovals
            ? "REQ-14: with --allow-removals the live Sample button, which the file doesn't claim, is removed."
            : "REQ-14: without --allow-removals the live Sample button is kept.");
        Expect.True(CustomActions(written).Any(action => AttributeOf(action, "Id") == "tn.tn_example.Form.Extend.CustomAction"), "REQ-19: the file's own button is written either way.");
    }

    // ---- the command bar reminder ----

    // Live finding: the form's command bar can lag behind a published ribbon change, so a run that published a ribbon ends with one reminder.
    private const string PublishReminder = "The form's command bar can take up to 15 minutes to show ribbon changes. If it hasn't by then, run 'ribbon regenerate-metadata', then clear the browser's site data for the environment and reload.";

    // REQ-18 with solution import publishing each table once: a table whose view and ribbon both change still gets the ribbon's own publish,
    // with its read-back and the reminder, as well as the publish the view's change asks for.
    // Code path: ImportRibbonCommand's PublishTarget ("<table> ribbon") differs from the view's (the table), so SolutionImportFlow.PublishAsync runs both.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task SolutionImport_AViewChangeAndARibbonChangeOnOneTable_RunsTheRibbonsPublishAndReadBackAsWellAsTheTablePublish()
    {
        using var console = new ConsoleHarness();
        var gateway = new FakeRibbonSolutionGateway();
        var host = new RibbonCliHost { Gateway = gateway, Client = new FakeDataverseClient { EntityExists = _ => true } };
        var folder = WriteRibbonFolder(ExtendButtonFile());
        var savedQueryId = new Guid("00000000-0000-0000-0000-000000000001");
        File.WriteAllText(
            Path.Combine(folder, "tn_example", "tn_example view.view.yml"),
            ViewYamlSerializer.ToYaml(ViewFormCreateFixtures.ViewOf(
                name: "tn_example view",
                entity: "tn_example",
                fetchXml: "<fetch version=\"1.0\" mapping=\"logical\"><entity name=\"tn_example\"><attribute name=\"tn_exampleid\" /></entity></fetch>",
                savedQueryId: savedQueryId)));
        host.Client.SavedQueriesById[savedQueryId] = new ExistingSavedQuery(savedQueryId, null, "<fetch>old</fetch>", null);

        var exitCode = await host.RunAsync(console, "solution", "import", "--input", folder, "--solution", SolutionName, "--yes");

        Expect.Equal(0, exitCode, $"the run should succeed. Output: <{console.Output}>");
        Expect.Equal(1, host.Client.UpdateSavedQueryCalls.Count, "the view's change should be applied.");
        Expect.Equal(1, gateway.Written.Count, "the ribbon's change should be applied.");
        Expect.Sequence(["tn_example", "tn_example"], host.Client.PublishEntityCalls, "REQ-18: the table is published for the view's change and again by the ribbon's own publish.");
        Expect.Equal(2, gateway.ReadCalls.Count, "REQ-18: the table's ribbon is read twice, once to preview and once to check the write after the ribbon's publish.");
        Expect.Equal(1, console.Output.Split(PublishReminder).Length - 1, $"the ribbon was published, so the reminder is printed once. Output: <{console.Output}>");
    }

    [Fact]
    [Trait("Requirement", "REQ-19")]
    public async Task SolutionImport_AfterPublishingARibbon_PrintsTheCommandBarReminderOnceAtTheEnd()
    {
        using var console = new ConsoleHarness();
        var host = new RibbonCliHost { Gateway = new FakeRibbonSolutionGateway() };

        var exitCode = await host.RunAsync(console, "solution", "import", "--input", WriteRibbonFolder(ExtendButtonFile()), "--solution", SolutionName, "--yes");

        Expect.Equal(0, exitCode, $"REQ-19: --yes should import. Output: <{console.Output}>");
        Expect.Equal(1, console.Output.Split(PublishReminder).Length - 1, $"The reminder is printed once for the run. Output: <{console.Output}>");
        Expect.True(console.Output.IndexOf("1 changed", StringComparison.Ordinal) < console.Output.IndexOf(PublishReminder, StringComparison.Ordinal), $"The reminder comes after the run's summary. Output: <{console.Output}>");
    }

    [Fact]
    [Trait("Requirement", "REQ-19")]
    public async Task SolutionImport_WithNoPublish_DoesNotPrintTheCommandBarReminder()
    {
        using var console = new ConsoleHarness();
        var gateway = new FakeRibbonSolutionGateway();
        var host = new RibbonCliHost { Gateway = gateway };

        var exitCode = await host.RunAsync(console, "solution", "import", "--input", WriteRibbonFolder(ExtendButtonFile()), "--solution", SolutionName, "--yes", "--no-publish");

        Expect.Equal(0, exitCode, $"REQ-19: --no-publish should still import. Output: <{console.Output}>");
        Expect.Equal(1, gateway.Written.Count, "REQ-19: the ribbon is written.");
        Expect.True(!console.Output.Contains(PublishReminder, StringComparison.Ordinal), $"Nothing was published, so no reminder. Output: <{console.Output}>");
    }

    [Fact]
    [Trait("Requirement", "REQ-19")]
    public async Task SolutionImport_WithWhatIf_DoesNotPrintTheCommandBarReminder()
    {
        using var console = new ConsoleHarness();
        var host = new RibbonCliHost { Gateway = new FakeRibbonSolutionGateway() };

        var exitCode = await host.RunAsync(console, "solution", "import", "--input", WriteRibbonFolder(ExtendButtonFile()), "--solution", SolutionName, "--whatif");

        Expect.Equal(0, exitCode, $"REQ-19: --whatif should succeed. Output: <{console.Output}>");
        Expect.True(!console.Output.Contains(PublishReminder, StringComparison.Ordinal), $"--whatif publishes nothing, so no reminder. Output: <{console.Output}>");
    }

    [Fact]
    [Trait("Requirement", "REQ-19")]
    public async Task SolutionImport_ARibbonFileThatAlreadyMatches_DoesNotPrintTheCommandBarReminder()
    {
        using var console = new ConsoleHarness();
        var yaml = ExtendButtonFile();
        var built = MergeOk(yaml);
        var gateway = new FakeRibbonSolutionGateway { LiveDiff = built };
        gateway.Effective = location => EffectiveRibbonParser.Parse(ApplyDiff(Text(EffectiveFileName(location)), built), location);

        var exitCode = await new RibbonCliHost { Gateway = gateway }.RunAsync(console, "solution", "import", "--input", WriteRibbonFolder(yaml), "--solution", SolutionName, "--yes");

        Expect.Equal(0, exitCode, $"REQ-19: nothing to import is not a failure. Output: <{console.Output}>");
        Expect.True(!console.Output.Contains(PublishReminder, StringComparison.Ordinal), $"Nothing was published, so no reminder. Output: <{console.Output}>");
    }
}
