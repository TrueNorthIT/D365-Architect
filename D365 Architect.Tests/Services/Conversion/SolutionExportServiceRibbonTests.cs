using D365Architect.Services.Conversion;
using D365Architect.Services.Conversion.Models;
using D365Architect.Tests.TestSupport;
using Xunit;
using static D365Architect.Tests.TestSupport.RibbonFixtures;

namespace D365Architect.Tests.Services.Conversion;

/// <summary>
/// REQ-19 "<c>solution export</c> writes <c>&lt;table&gt;/&lt;table&gt;.ribbon.yml</c> when the table's diff is non-empty" (<c>docs/ribbon-design.md</c>, "Solution export and import"):
/// how <see cref="SolutionExportService"/> composes <see cref="IRibbonExportService"/> (a hand-written fake here; its own behaviour is in <c>RibbonSolutionGatewayTests</c> and
/// <c>RibbonDiffReaderTests</c>): all the solution's tables go through one <see cref="IRibbonExportService.ExportManyAsync"/> call, and a table's ribbon file lands on its
/// <see cref="SolutionExportEntity.RibbonYaml"/>, null for a table whose diff is empty. The other services are fakes that do nothing.
/// </summary>
[Trait("Feature", "ribbons")]
public sealed class SolutionExportServiceRibbonTests
{
    private sealed class NoTableExport : ITableExportService
    {
        public Task<string> ExportTableAsync(Uri environmentUrl, string accessToken, string entityLogicalName, string? solutionUniqueName, CancellationToken cancellationToken) =>
            Task.FromResult($"logicalName: {entityLogicalName}");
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

    private sealed class FakeRibbonExportService : IRibbonExportService
    {
        public Dictionary<string, RibbonDefinition?> Definitions { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<(IReadOnlyList<string> Tables, string Solution)> ManyCalls { get; } = [];

        public Task<RibbonDefinition?> ExportAsync(Uri environmentUrl, string accessToken, string tableLogicalName, string? solutionUniqueName, string? publisherUniqueName, CancellationToken cancellationToken) =>
            throw new NotImplementedException("solution export reads every table through ExportManyAsync.");

        public Task<IReadOnlyDictionary<string, RibbonDefinition?>> ExportManyAsync(Uri environmentUrl, string accessToken, IReadOnlyList<string> tableLogicalNames, string solutionUniqueName, CancellationToken cancellationToken)
        {
            ManyCalls.Add((tableLogicalNames, solutionUniqueName));
            IReadOnlyDictionary<string, RibbonDefinition?> result = tableLogicalNames.ToDictionary(name => name, name => Definitions.GetValueOrDefault(name), StringComparer.OrdinalIgnoreCase);
            return Task.FromResult(result);
        }
    }

    private static (SolutionExportService Service, FakeRibbonExportService Ribbons) CreateService(params string[] tables)
    {
        var ribbons = new FakeRibbonExportService();
        var dataverse = new FakeDataverseClient { SolutionEntityLogicalNames = _ => tables };
        return (new SolutionExportService(dataverse, new NoTableExport(), new NoViewExport(), new NoFormExport(), new NoChoiceExport(), new FakeSecurityExportService(), ribbons), ribbons);
    }

    private static RibbonDefinition ExampleDefinition(string table) => new()
    {
        Table = table,
        Ribbons = [new RibbonLocationDefinition { Ribbon = RibbonLocations.Form, Hide = [Deactivate] }],
    };

    // REQ-19: a table with a non-empty diff gets its ribbon file, as YAML text; one with an empty diff gets none.
    // Code path: SolutionExportService.ExportSolutionAsync -> IRibbonExportService.ExportManyAsync -> RibbonYamlSerializer.ToYaml -> SolutionExportEntity.RibbonYaml.
    [Fact]
    [Trait("Requirement", "REQ-19")]
    public async Task ExportSolutionAsync_GivesATableWithACustomisedRibbonItsRibbonYamlAndNoneToATableWithoutOne()
    {
        var (service, ribbons) = CreateService("tn_example", "tn_plain");
        ribbons.Definitions["tn_example"] = ExampleDefinition("tn_example");

        var result = await service.ExportSolutionAsync(EnvironmentUrl, "token", "qad", CancellationToken.None);

        var withRibbon = result.Entities.Single(entity => entity.EntityLogicalName == "tn_example");
        Expect.Equal(RibbonYamlSerializer.ToYaml(ExampleDefinition("tn_example")), withRibbon.RibbonYaml ?? "<null>", "REQ-19: tn_example's entry should carry its ribbon file's YAML.");
        Expect.True(result.Entities.Single(entity => entity.EntityLogicalName == "tn_plain").RibbonYaml is null, "REQ-19/REQ-2: a table with an empty diff has no ribbon file, never an empty one.");
    }

    // REQ-19: "through one temporary solution": one call for all the tables, naming the solution being exported.
    [Fact]
    [Trait("Requirement", "REQ-19")]
    public async Task ExportSolutionAsync_ReadsEveryTablesRibbonThroughOneExportManyCall()
    {
        var (service, ribbons) = CreateService("tn_example", "tn_plain");

        await service.ExportSolutionAsync(EnvironmentUrl, "token", "qad", CancellationToken.None);

        var call = Assert.Single(ribbons.ManyCalls);
        Expect.Sequence(["tn_example", "tn_plain"], call.Tables.OrderBy(name => name, StringComparer.Ordinal).ToList(), "REQ-19: all the solution's tables are read in one call.");
        Expect.Equal("qad", call.Solution, "REQ-19: the solution being exported supplies the temporary solution's publisher.");
    }

    // `solution export --table x` exports only x's folder, so only x's ribbon is read.
    [Fact]
    [Trait("Requirement", "REQ-19")]
    public async Task ExportSolutionAsync_LimitedToATable_ReadsOnlyThatTablesRibbon()
    {
        var (service, ribbons) = CreateService("tn_example", "tn_plain");
        ribbons.Definitions["tn_example"] = ExampleDefinition("tn_example");

        var result = await service.ExportSolutionAsync(EnvironmentUrl, "token", "qad", CancellationToken.None, ["TN_EXAMPLE"]);

        var call = Assert.Single(ribbons.ManyCalls);
        Expect.Sequence(["tn_example"], call.Tables.Select(name => name.ToLowerInvariant()).ToList(), "REQ-19: only the named table's ribbon is read.");
        Expect.True(Assert.Single(result.Entities).RibbonYaml is not null, "REQ-19: and carried on its entry.");
    }
}
