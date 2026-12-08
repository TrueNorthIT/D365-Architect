using D365Architect.Services.Conversion.Models;
using D365Architect.Services.Dataverse;

namespace D365Architect.Services.Conversion;

public sealed class SolutionExportService(
    IDataverseClient dataverseClient,
    ITableExportService tableExportService,
    IViewExportService viewExportService,
    IFormExportService formExportService,
    IGlobalChoiceExportService globalChoiceExportService,
    ISecurityExportService securityExportService,
    IRibbonExportService? ribbonExportService = null) : ISolutionExportService
{
    public async Task<SolutionExportResult> ExportSolutionAsync(Uri environmentUrl, string accessToken, string solutionUniqueName, CancellationToken cancellationToken, IReadOnlyCollection<string>? tables = null)
    {
        var entityLogicalNames = await dataverseClient.TryGetSolutionEntityLogicalNamesAsync(environmentUrl, accessToken, solutionUniqueName, cancellationToken)
            ?? throw new SolutionNotFoundException(solutionUniqueName);

        if (tables is { Count: > 0 })
        {
            entityLogicalNames = SolutionTableFilter.Select(entityLogicalNames, tables, $"in solution '{solutionUniqueName}'");
        }

        // Security is limited exactly as the tables are: --table gives only those tables' security files and no role files.
        var security = await securityExportService.ExportSecurityAsync(environmentUrl, accessToken, solutionUniqueName, tables is { Count: > 0 } ? entityLogicalNames : null, roles: null, cancellationToken);
        var securityByTable = security.Tables.ToDictionary(t => t.TableLogicalName, t => t.Yaml, StringComparer.OrdinalIgnoreCase);

        // Every table's ribbon through one temporary solution under the exported solution's own publisher (REQ-19); null for an empty diff, so no file is written.
        IReadOnlyDictionary<string, RibbonDefinition?> ribbonsByTable = ribbonExportService is null || entityLogicalNames.Count == 0
            ? new Dictionary<string, RibbonDefinition?>()
            : await ribbonExportService.ExportManyAsync(environmentUrl, accessToken, entityLogicalNames, solutionUniqueName, cancellationToken);

        var entities = new List<SolutionExportEntity>();
        foreach (var entityLogicalName in entityLogicalNames)
        {
            var tableYaml = await tableExportService.ExportTableAsync(environmentUrl, accessToken, entityLogicalName, solutionUniqueName, cancellationToken);
            var views = await viewExportService.ExportViewsAsync(environmentUrl, accessToken, entityLogicalName, solutionUniqueName, cancellationToken);

            // formId: null — every form this solution customizes on the
            // table, not one chosen interactively the way `form export`'s
            // own command layer narrows it down to a single pick.
            var forms = await formExportService.ExportFormsAsync(environmentUrl, accessToken, entityLogicalName, solutionUniqueName, formId: null, cancellationToken);

            var ribbon = ribbonsByTable.GetValueOrDefault(entityLogicalName);
            entities.Add(new SolutionExportEntity(entityLogicalName, tableYaml, views, forms, securityByTable.GetValueOrDefault(entityLogicalName),
                ribbon is null ? null : RibbonYamlSerializer.ToYaml(ribbon)));
        }

        // A table-limited export never touches choices: they belong to the
        // solution, not to any table.
        if (tables is { Count: > 0 })
        {
            return new SolutionExportResult(entities, null, security.Roles);
        }

        var choicesYaml = await globalChoiceExportService.ExportGlobalChoicesAsync(environmentUrl, accessToken, solutionUniqueName, cancellationToken);

        // A solution that customizes no global choices still gets a valid
        // (empty-list) YAML string back from the call above — parsed here
        // just to tell the two apart, so the caller writes no choices.yml
        // at all rather than one containing just "[]".
        var hasChoices = GlobalChoiceYamlDeserializer.FromYaml(choicesYaml).Count > 0;

        return new SolutionExportResult(entities, hasChoices ? choicesYaml : null, security.Roles);
    }
}
