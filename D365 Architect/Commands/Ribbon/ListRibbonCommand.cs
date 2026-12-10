using System.ComponentModel;
using D365Architect.Services.Authentication;
using D365Architect.Services.Conversion;
using D365Architect.Services.Conversion.Models;
using Spectre.Console;
using Spectre.Console.Cli;

namespace D365Architect.Commands.Ribbon;

/// <summary>
/// `d365architect ribbon list --table account [--ribbon form|homeGrid|subGrid]` (REQ-1)
/// Prints a table's ribbons as the platform renders them (<c>RetrieveEntityRibbon</c>, every layer
/// applied), not the YAML: each tab, its groups, and each group's controls with flyout and split
/// menu items indented under them. Each line carries the element's id, its label as given (a
/// <c>$Resources:</c> or <c>$LocLabels:</c> token is shown raw), its sequence and its command id.
/// All three ribbons by default. Read-only, and needs no publisher.
/// </summary>
public sealed class ListRibbonCommand(IAuthenticationService authenticationService, IRibbonSolutionGateway gateway)
    : AsyncCommand<ListRibbonCommand.Settings>
{
    public sealed class Settings : CommandSettings
    {
        [CommandOption("-t|--table <LOGICAL_NAME>")]
        [Description("Logical name of the table whose ribbons to show, e.g. account")]
        public required string Table { get; init; }

        [CommandOption("-r|--ribbon <RIBBON>")]
        [Description("Show only this ribbon: 'form', 'homeGrid' or 'subGrid'. All three by default.")]
        public string? Ribbon { get; init; }
    }

    protected override async Task<int> ExecuteAsync(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        // Checked here rather than in Settings.Validate so the message goes through the same console as every other error.
        if (settings.Ribbon is not null && !RibbonLocations.Names.Contains(settings.Ribbon))
        {
            ErrorConsole.Print($"Unknown ribbon '{settings.Ribbon}'. Expected one of: {string.Join(", ", RibbonLocations.Names)}.");
            return 1;
        }

        var locations = settings.Ribbon is null ? RibbonLocations.Names : [settings.Ribbon];
        try
        {
            var auth = await authenticationService.GetCurrentContextAsync(cancellationToken);
            foreach (var location in locations)
            {
                var ribbon = await AnsiConsole.Status().StartAsync($"Reading the {location} ribbon of '{settings.Table}'...",
                    async _ => await gateway.GetEffectiveRibbonAsync(auth.EnvironmentUrl, auth.AccessToken, settings.Table, location, cancellationToken));
                Print(ribbon);
            }

            return 0;
        }
        catch (AuthenticationRequiredException exception)
        {
            ErrorConsole.Print(exception);
            return 1;
        }
        catch (Exception exception) when (exception is HttpRequestException or InvalidDataException or TimeoutException)
        {
            ErrorConsole.Print($"Couldn't read the ribbons of '{settings.Table}': {exception.Message}");
            return 1;
        }
    }

    private static void Print(EffectiveRibbon ribbon)
    {
        AnsiConsole.MarkupLine($"[bold]{ribbon.Location.EscapeMarkup()} ribbon[/]");
        foreach (var tab in ribbon.Tabs)
        {
            AnsiConsole.MarkupLine(Line(1, "tab", tab.Id, tab.Title, tab.Sequence, command: null));
            foreach (var group in tab.Groups)
            {
                AnsiConsole.MarkupLine(Line(2, "group", group.Id, group.Title, group.Sequence, command: null));
                foreach (var control in group.Controls)
                {
                    PrintControl(control, depth: 3);
                }
            }
        }

        AnsiConsole.WriteLine();
    }

    private static void PrintControl(EffectiveRibbonControl control, int depth)
    {
        AnsiConsole.MarkupLine(Line(depth, control.ElementName, control.Id, control.Label, control.Sequence, control.Command));
        foreach (var item in control.MenuItems)
        {
            PrintControl(item, depth + 1);
        }
    }

    /// <summary>One line of the tree: indented two spaces per level, then the kind, the id and whichever of label, sequence and command the element has.</summary>
    private static string Line(int depth, string kind, string id, string? label, int? sequence, string? command)
    {
        var parts = new List<string> { $"{kind} {id}" };
        if (label is not null)
        {
            parts.Add($"label {label}");
        }

        if (sequence is not null)
        {
            parts.Add($"sequence {sequence}");
        }

        if (command is not null)
        {
            parts.Add($"command {command}");
        }

        return new string(' ', depth * 2) + string.Join("  ", parts).EscapeMarkup();
    }
}
