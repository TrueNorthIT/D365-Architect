using System.ComponentModel;
using D365Architect.Services.Authentication;
using D365Architect.Services.Dataverse;
using Spectre.Console;
using Spectre.Console.Cli;

namespace D365Architect.Commands.Ribbon;

/// <summary>
/// `d365architect ribbon regenerate-metadata [--yes]`
/// Starts ribbon metadata regeneration for the whole environment, the same call as Command Checker's
/// "Regenerate ribbon metadata" button (<see cref="IDataverseClient.RegenerateRibbonMetadataAsync"/>). It clears the
/// server-side delay before a form's command bar shows a published ribbon change. Because it affects every table and runs
/// for several minutes, it says so and asks for confirmation unless <c>--yes</c>. The call returns no operation id, so the
/// command reports only that regeneration has started.
/// </summary>
public sealed class RegenerateRibbonMetadataCommand(IAuthenticationService authenticationService, IDataverseClient dataverseClient)
    : AsyncCommand<RegenerateRibbonMetadataCommand.Settings>
{
    public sealed class Settings : CommandSettings
    {
        [CommandOption("-y|--yes")]
        [Description("Skip the confirmation prompt and start the regeneration immediately.")]
        public bool Yes { get; init; }
    }

    protected override async Task<int> ExecuteAsync(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        try
        {
            var auth = await authenticationService.GetCurrentContextAsync(cancellationToken);

            AnsiConsole.MarkupLine($"This regenerates the ribbon metadata of every table in {auth.EnvironmentUrl.ToString().EscapeMarkup()} and runs in the background for several minutes.");
            if (!settings.Yes && !AnsiConsole.Confirm("Regenerate the ribbon metadata now?", defaultValue: false))
            {
                AnsiConsole.MarkupLine("[yellow]Aborted.[/] Nothing was changed.");
                return 0;
            }

            await AnsiConsole.Status().StartAsync("Starting ribbon metadata regeneration...",
                async _ => await dataverseClient.RegenerateRibbonMetadataAsync(auth.EnvironmentUrl, auth.AccessToken, cancellationToken));

            AnsiConsole.MarkupLine("[green]Regeneration has started.[/] It runs in the background for several minutes; then clear the browser's site data for the environment and reload the form.");
            return 0;
        }
        catch (AuthenticationRequiredException exception)
        {
            ErrorConsole.Print(exception);
            return 1;
        }
        catch (Exception exception) when (exception is HttpRequestException or TimeoutException)
        {
            ErrorConsole.Print($"Couldn't start ribbon metadata regeneration: {exception.Message}");
            return 1;
        }
    }
}
