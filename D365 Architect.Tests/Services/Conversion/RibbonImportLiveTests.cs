using D365Architect.Services.Conversion;
using D365Architect.Services.Conversion.Models;
using D365Architect.Services.Dataverse;
using D365Architect.Tests.TestSupport;
using Xunit;

namespace D365Architect.Tests.Services.Conversion;

/// <summary>
/// The ribbon import end to end against a real environment (what the fakes can't prove): the temporary-solution read and write, the import verdict, the publish, the read-back,
/// the export of what was imported, and that a second import of the same file reports no changes. Live test: skipped unless <see cref="LiveDataverse.Settings"/> is set
/// (see docs/DEVELOPING.md). It makes its own table, solution and the script web resource the button's command uses (named <c>&lt;prefix&gt;_lt...</c>; Dataverse
/// rejects a ribbon whose command library doesn't exist), imports a ribbon into the table with <c>--solution</c> semantics, and deletes all three in
/// <see cref="DisposeAsync"/>, pass or fail. Takes several minutes: a table create is 14 to 40 s, a solution import 20 to 40 s each way.
/// </summary>
[Trait("Category", "Live")]
[Trait("Feature", "ribbons")]
[Collection(LiveCollection.Name)]
public sealed class RibbonImportLiveTests : IAsyncLifetime
{
    private static readonly TimeSpan TestTimeout = TimeSpan.FromMinutes(15);

    private string? _table;
    private Guid? _solutionId;
    private Guid? _webResourceId;
    private LiveDataverse? _live;

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        if (_live is null)
        {
            return;
        }

        var failures = new List<Exception>();
        if (_table is not null)
        {
            try
            {
                await _live.DeleteTableAsync(_table, CancellationToken.None);
            }
            catch (Exception exception)
            {
                failures.Add(exception);
            }
        }

        // After the table: while the table's ribbon uses the web resource, the web resource can't be deleted.
        if (_webResourceId is { } webResourceId)
        {
            try
            {
                await _live.DeleteWebResourceAsync(webResourceId, CancellationToken.None);
            }
            catch (Exception webResourceDeleteFailure)
            {
                failures.Add(webResourceDeleteFailure);
            }
        }

        if (_solutionId is { } solutionId)
        {
            try
            {
                await _live.DeleteSolutionAsync(solutionId, CancellationToken.None);
            }
            catch (Exception exception)
            {
                failures.Add(exception);
            }
        }

        _live.Dispose();
        if (failures.Count > 0)
        {
            throw new AggregateException("Live test clean-up failed; delete the leftover <prefix>_lt* components by hand.", failures);
        }
    }

    // REQ-13 to REQ-19 in one run: import a button, publish, read it back through export, import the same file again.
    // Code path: RibbonImportService (RibbonSolutionGateway over the real DataverseClient), RibbonExportService, RibbonDiffMerger.
    [LiveFact]
    [Trait("Requirement", "REQ-18")]
    public async Task RibbonImport_ANewButton_IsPublishedExportedAndASecondImportHasNoChanges()
    {
        using var timeout = new CancellationTokenSource(TestTimeout);
        var cancellationToken = timeout.Token;
        _live = await LiveDataverse.ConnectAsync(cancellationToken);
        var solution = _live.NewName();
        _solutionId = await _live.CreateSolutionAsync(solution, cancellationToken);
        _table = _live.NewName("t");
        await new TableCreateService(_live.Client).ApplyAllAsync(
            _live.EnvironmentUrl,
            _live.AccessToken,
            [await new TableCreateService(_live.Client).PreviewAsync(_live.EnvironmentUrl, _live.AccessToken, LiveTable(_table), cancellationToken)],
            solution,
            cancellationToken);

        // The button's command library must exist, or Dataverse rejects the import ("is dependent on Web resource").
        var library = $"{_live.NewName()}/scripts/live_test.js";
        _webResourceId = await _live.CreateScriptWebResourceAsync(library, "var LiveTest = { extend: function (primaryControl) { } };", cancellationToken);

        var gateway = new RibbonSolutionGateway(_live.Client, new RecordingRibbonWarningReporter());
        var importService = new RibbonImportService(gateway, new RibbonDiffMerger(), _live.Client, new RecordingRibbonWarningReporter());
        var exportService = new RibbonExportService(gateway, new RibbonDiffReader());
        var buttonId = $"{_live.Prefix}.{_table}.Form.Extend";
        var yaml = new RibbonDefinition
        {
            Table = _table,
            Ribbons =
            [
                new RibbonLocationDefinition
                {
                    Ribbon = RibbonLocations.Form,
                    Buttons =
                    [
                        new RibbonButton
                        {
                            Id = buttonId,
                            Label = new RibbonLabel { Text = "Extend" },
                            Group = $"Mscrm.Form.{_table}.MainTab.Save",
                            Sequence = 55,
                            Command = new RibbonCommand { Function = "LiveTest.extend", Library = library, Parameters = [new RibbonParameter { Crm = "PrimaryControl" }] },
                        },
                    ],
                },
            ],
        };
        var options = new RibbonImportOptions(solution, AllowRemovals: false);

        var preview = await importService.PreviewAsync(_live.EnvironmentUrl, _live.AccessToken, yaml, options, cancellationToken);
        Expect.True(preview.Merge.Errors.Count == 0, $"REQ-17: the file should merge cleanly against the real effective ribbon. Errors: <{string.Join(" | ", preview.Merge.Errors.Select(error => $"{error.Path}: {error.Message}"))}>.");
        Expect.True(preview.Merge.HasChanges, "REQ-15: the first import of a new button has changes.");
        await importService.ApplyAsync(_live.EnvironmentUrl, _live.AccessToken, preview, cancellationToken);
        await importService.PublishAsync(_live.EnvironmentUrl, _live.AccessToken, preview, cancellationToken);

        var exported = await exportService.ExportAsync(_live.EnvironmentUrl, _live.AccessToken, _table, cancellationToken);
        Expect.True(exported?.Ribbons?.SingleOrDefault(ribbon => ribbon.Ribbon == RibbonLocations.Form)?.Buttons?.Any(button => button.Id == buttonId) == true, "REQ-2: the imported button should be exported from the table's own diff.");

        var second = await importService.PreviewAsync(_live.EnvironmentUrl, _live.AccessToken, yaml, options, cancellationToken);
        Expect.True(second.Merge.Errors.Count == 0 && !second.Merge.HasChanges, $"REQ-16: importing the same file again should report no changes. Errors: <{string.Join(" | ", second.Merge.Errors.Select(error => error.Message))}>. Plan: <{string.Join(" | ", second.Merge.Plan.Select(planItem => $"{planItem.Action} {planItem.FragmentKey}"))}>.");
    }

    private EntityDefinition LiveTable(string logicalName) => new()
    {
        LogicalName = logicalName,
        SchemaName = logicalName,
        DisplayName = $"Live test {logicalName}",
        PluralDisplayName = $"Live tests {logicalName}",
        OwnershipType = "UserOwned",
        PrimaryNameAttribute = $"{_live!.Prefix}_name",
        Attributes = [new AttributeDefinition { Name = $"{_live.Prefix}_name", Type = "String", SchemaName = $"{_live.Prefix}_name", DisplayName = "Name" }],
    };
}
