using D365Architect.Services.Conversion;
using D365Architect.Tests.TestSupport;
using Xunit;

namespace D365Architect.Tests.Services.Conversion;

/// <summary>
/// REQ-19 "<c>solution import</c> imports each table's ribbon file" (<c>docs/ribbon-design.md</c>, "Solution export and import"): the stage ordering in
/// <see cref="SolutionImportOrchestrator"/>, with a recording <see cref="ISolutionImportStepRunner"/> as in <c>SolutionImportOrchestratorSecurityTests</c>. A table folder's
/// <c>*.ribbon.yml</c> is a <see cref="SolutionImportStage.ImportRibbon"/> step after its forms and before its security file: table, view, form, ribbon, security, then roles/.
/// </summary>
[Trait("Feature", "ribbons")]
public sealed class SolutionImportOrchestratorRibbonTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "d365architect-tests", Guid.NewGuid().ToString("N"));

    public SolutionImportOrchestratorRibbonTests()
    {
        Write("tn_project/tn_project.table.yml", TableCreateFixtures.TableYaml());
        Write("tn_project/Active projects.view.yml", "name: Active projects\n");
        Write("tn_project/Main.form.yml", "name: Main\n");
        Write("tn_project/tn_project.ribbon.yml", "table: tn_project\n");
        Write("tn_project/tn_project.security.yml", "table: tn_project\nroles: []\n");
        Write("tn_task/tn_task.table.yml", "entity: tn_task\n");
        Write("tn_task/tn_task.ribbon.yml", "table: tn_task\n");
        Write("roles/his-user.role.yml", "name: HIS User\n");
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private void Write(string relativePath, string content)
    {
        var path = Path.Combine(_root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private sealed class RecordingRunner : ISolutionImportStepRunner
    {
        public List<string> Log { get; } = [];

        public Task<SolutionTableCreateResult> CreateTablesAsync(IReadOnlyList<string> tableAssetPaths, CancellationToken cancellationToken)
        {
            Log.Add($"CreateTables:{string.Join(",", tableAssetPaths.Select(Path.GetFileName))}");
            return Task.FromResult(new SolutionTableCreateResult(SolutionImportStepOutcome.Succeeded, []));
        }

        public Task<SolutionImportStepOutcome> RunAsync(SolutionImportStage stage, string assetPath, CancellationToken cancellationToken)
        {
            Log.Add($"{stage}:{Path.GetFileName(assetPath)}");
            return Task.FromResult(SolutionImportStepOutcome.Succeeded);
        }

        public void ReportSkipped(SolutionImportStage stage, string assetPath, string tableLogicalName) => Log.Add($"Skipped {stage}:{Path.GetFileName(assetPath)}");
    }

    // REQ-19: the order is table, then view, then form, then ribbon, then security, then roles/.
    // Code path: SolutionImportOrchestrator.RunAsync -> ISolutionImportStepRunner.RunAsync(ImportRibbon, path).
    [Fact]
    [Trait("Requirement", "REQ-19")]
    public async Task RunAsync_ImportsATablesRibbonFileAfterItsFormsAndBeforeItsSecurityFile()
    {
        var runner = new RecordingRunner();

        await new SolutionImportOrchestrator().RunAsync(_root, runner, CancellationToken.None);

        Expect.Sequence(
            [
                "CreateTables:tn_project.table.yml,tn_task.table.yml",
                "ImportTable:tn_project.table.yml",
                "ImportView:Active projects.view.yml",
                "ImportForm:Main.form.yml",
                "ImportRibbon:tn_project.ribbon.yml",
                "ImportSecurity:tn_project.security.yml",
                "ImportTable:tn_task.table.yml",
                "ImportRibbon:tn_task.ribbon.yml",
                "ImportRole:his-user.role.yml",
            ],
            runner.Log,
            "REQ-19: each table folder is table, views, forms, ribbon, security; roles come after all the table folders.");
    }

    // `--table` limits to the named table's folder, ribbon included.
    [Fact]
    [Trait("Requirement", "REQ-19")]
    public async Task RunAsync_LimitedToATable_ImportsOnlyThatTablesRibbonFile()
    {
        var runner = new RecordingRunner();

        await new SolutionImportOrchestrator().RunAsync(_root, runner, ["tn_task"], CancellationToken.None);

        Expect.Sequence(["CreateTables:tn_task.table.yml", "ImportTable:tn_task.table.yml", "ImportRibbon:tn_task.ribbon.yml"], runner.Log, "REQ-19: with --table only that table's folder is imported, its ribbon file included.");
    }

    // A folder that holds only a ribbon file (the table already exists and isn't described here) is still imported.
    [Fact]
    [Trait("Requirement", "REQ-19")]
    public async Task RunAsync_AFolderWithOnlyARibbonFile_StillImportsIt()
    {
        File.Delete(Path.Combine(_root, "tn_task", "tn_task.table.yml"));
        var runner = new RecordingRunner();

        await new SolutionImportOrchestrator().RunAsync(_root, runner, ["tn_task"], CancellationToken.None);

        Expect.True(runner.Log.Contains("ImportRibbon:tn_task.ribbon.yml"), $"REQ-19: the ribbon file alone should still be imported. Log: <{string.Join(" | ", runner.Log)}>.");
    }
}
