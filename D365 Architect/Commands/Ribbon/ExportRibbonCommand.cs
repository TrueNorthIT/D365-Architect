using System.ComponentModel;
using D365Architect.Services.Authentication;
using D365Architect.Services.Conversion;
using D365Architect.Services.Dataverse;
using Spectre.Console;
using Spectre.Console.Cli;

namespace D365Architect.Commands.Ribbon;

/// <summary>
/// `d365architect ribbon export --table account [--output DIR]` (REQ-2)
/// Writes <c>&lt;DIR&gt;/&lt;table&gt;.ribbon.yml</c> holding only the table's own unmanaged ribbon
/// diff, read through a temporary solution (there is no Web API read for it) under the Default
/// solution's publisher. A table with no ribbon customisations writes no file and says so. The
/// read sees the published diff only.
/// </summary>
public sealed class ExportRibbonCommand(IAuthenticationService authenticationService, IRibbonExportService ribbonExportService)
    : AsyncCommand<ExportRibbonCommand.Settings>
{
    public sealed class Settings : CommandSettings
    {
        [CommandOption("-t|--table <LOGICAL_NAME>")]
        [Description("Logical name of the table whose ribbon customisations to export, e.g. account")]
        public required string Table { get; init; }

        [CommandOption("-o|--output <DIRECTORY>")]
        [Description("Directory to write <table>.ribbon.yml into. Defaults to the current directory.")]
        public string? Output { get; init; }
    }

    protected override async Task<int> ExecuteAsync(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        try
        {
            var auth = await authenticationService.GetCurrentContextAsync(cancellationToken);

            var definition = await AnsiConsole.Status().StartAsync($"Exporting the ribbon customisations of '{settings.Table}' through a temporary solution...",
                async _ => await ribbonExportService.ExportAsync(auth.EnvironmentUrl, auth.AccessToken, settings.Table, cancellationToken));

            if (definition is null)
            {
                ErrorConsole.Warn($"{settings.Table} has no ribbon customisations. Nothing was written.");
                return 0;
            }

            var outputDirectory = settings.Output ?? ".";
            Directory.CreateDirectory(outputDirectory);
            var outputPath = Path.Combine(outputDirectory, $"{settings.Table}.ribbon.yml");
            await File.WriteAllTextAsync(outputPath, RibbonYamlSerializer.ToYaml(definition), cancellationToken);
            AnsiConsole.MarkupLine($"[green]Exported.[/] Wrote {outputPath.EscapeMarkup()}");
            return 0;
        }
        catch (AuthenticationRequiredException exception)
        {
            ErrorConsole.Print(exception);
            return 1;
        }
        catch (RibbonExportFailedException exception)
        {
            ErrorConsole.Print($"{exception.Message}");
            return 1;
        }
        catch (Exception exception) when (exception is SolutionNotFoundException or InvalidDataException or InvalidOperationException or HttpRequestException or TimeoutException or System.Xml.XmlException)
        {
            ErrorConsole.Print($"Couldn't export the ribbon of '{settings.Table}': {exception.Message}");
            return 1;
        }
    }
}
