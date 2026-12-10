using Spectre.Console.Cli;

namespace D365Architect.Commands.Ribbon;

/// <summary>
/// Owns the `ribbon` branch: creates it and registers every sub-command
/// under it, colocated with the command classes themselves. Called from
/// <see cref="CommandAppConfiguration"/> like any other top-level registration.
/// </summary>
internal static class RibbonCommands
{
    public static void Configure(IConfigurator config)
    {
        config.AddBranch<CommandSettings>("ribbon", branch =>
        {
            branch.SetDescription("Work with a table's classic ribbon customisations (form, home grid and subgrid command bars).");

            branch.AddCommand<ListRibbonCommand>("list")
                .WithDescription("Shows a table's ribbons as the platform renders them: tabs, groups and controls with id, label, sequence and command.")
                .WithExample("ribbon", "list", "--table", "account")
                .WithExample("ribbon", "list", "--table", "account", "--ribbon", "form");

            branch.AddCommand<ExportRibbonCommand>("export")
                .WithDescription("Saves a table's own ribbon customisations (its unmanaged RibbonDiffXml) as <table>.ribbon.yml. Writes nothing when the table has none.")
                .WithExample("ribbon", "export", "--table", "account");

            branch.AddCommand<ImportRibbonCommand>("import")
                .WithDescription("Merges a *.ribbon.yml file into the table's live ribbon diff and writes it back through a temporary solution, after showing a diff and asking for confirmation.")
                .WithExample("ribbon", "import", "--input", "account.ribbon.yml", "--solution", "examplesolution");

            branch.AddCommand<RegenerateRibbonMetadataCommand>("regenerate-metadata")
                .WithDescription("Starts ribbon metadata regeneration for the whole environment (Command Checker's \"Regenerate ribbon metadata\"), for when a form's command bar still shows an old ribbon after a publish. Asks for confirmation first.")
                .WithExample("ribbon", "regenerate-metadata")
                .WithExample("ribbon", "regenerate-metadata", "--yes");
        });
    }
}
