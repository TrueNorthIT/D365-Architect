using System.ComponentModel;
using System.Text.Encodings.Web;
using System.Text.Json;
using D365Architect.Services.Conversion.Models;
using D365Architect.Services.Schema;
using Spectre.Console;
using Spectre.Console.Cli;

namespace D365Architect.Commands.Schema;

/// <summary>
/// `d365architect schema export [--for table|view|form|choice|security|role|ribbon] [--output schema/table.schema.json]`
/// Writes the JSON Schema for one of this tool's curated YAML shapes to
/// disk, generated straight from <see cref="YamlSchemaGenerator"/> — no live
/// environment or sign-in needed, purely reflection over this tool's own model.
/// </summary>
public sealed class ExportSchemaCommand : Command<ExportSchemaCommand.Settings>
{
    // The default encoder escapes apostrophes/em-dashes/etc. as \uXXXX for
    // HTML safety, which is irrelevant for a schema file meant to be read
    // by developers — relax it so descriptions stay plain, readable text.
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private sealed record AssetType(Type ModelType, string Title, string Description, string DefaultFileName);

    // Repeated verbatim on every asset type's root schema description (rather
    // than only in each field's own description, or only in
    // docs/yaml-conventions.md) so the contract is visible the moment someone
    // opens one of these files, before they've hovered over any one field.
    private const string RoundTripContract =
        "A field left out of this file was left at Dataverse's own default, " +
        "not \"unknown\" — see each field's own description for what that " +
        "default is. Editing this file back into Dataverse (via the " +
        "matching `import` command) will leave an omitted field at that " +
        "default rather than whatever it happened to be before.";

    private static readonly IReadOnlyDictionary<string, AssetType> AssetTypes = new Dictionary<string, AssetType>(StringComparer.OrdinalIgnoreCase)
    {
        ["table"] = new AssetType(typeof(EntityDefinition), "D365 Architect table definition",
            $"Declarative YAML shape for a Dynamics table, produced by `d365architect table export`. {RoundTripContract}", "table.schema.json"),
        ["view"] = new AssetType(typeof(ViewDefinition), "D365 Architect view definition",
            $"Declarative YAML shape for a Dynamics view, produced by `d365architect view export`. {RoundTripContract}", "view.schema.json"),
        ["form"] = new AssetType(typeof(FormDefinition), "D365 Architect form definition",
            $"Declarative YAML shape for a Dynamics form, produced by `d365architect form export`. {RoundTripContract}", "form.schema.json"),
        ["security"] = new AssetType(typeof(TableSecurityDefinition), "D365 Architect table security definition",
            "Declarative YAML shape for who can do what to one Dynamics table: each role of the solution that holds any privilege on it, by name, with all eight privileges at their access level (None = not held). Produced by `d365architect security export` and `solution export`.", "security.schema.json"),
        ["role"] = new AssetType(typeof(RoleDefinition), "D365 Architect security role definition",
            "Declarative YAML shape for one security role's privileges that no table security file covers: its non-table privileges by platform name, and its privileges on tables outside the solution. Only privileges the role holds are listed; a privilege left out is not held. Produced by `d365architect security export` and `solution export`.", "role.schema.json"),
        ["choice"] = new AssetType(typeof(IReadOnlyList<GlobalChoiceDefinition>), "D365 Architect global choice list",
            $"Declarative YAML shape for a list of Dynamics global choices, produced by `d365architect choice export`. {RoundTripContract}", "choice.schema.json"),
        ["ribbon"] = new AssetType(typeof(RibbonDefinition), "D365 Architect ribbon definition",
            "Declarative YAML shape for one table's own classic ribbon customisations (form, home grid and subgrid ribbons): new buttons and groups, hidden and modified controls, commands and rules, with a raw XML passthrough for anything not modelled. Only what the table's own diff holds is written; import merges this file into the live diff and keeps anything it doesn't mention unless --allow-removals. Produced by `d365architect ribbon export` and `solution export`.", "ribbon.schema.json"),
    };

    public sealed class Settings : CommandSettings
    {
        [CommandOption("-f|--for <ASSET_TYPE>")]
        [Description("Which asset type's YAML shape to generate a schema for: 'table', 'view', 'form', 'choice', 'security', 'role' or 'ribbon'.")]
        public string For { get; init; } = "table";

        [CommandOption("-o|--output <PATH>")]
        [Description("Path to write the JSON Schema to. Defaults to schema/<asset-type>.schema.json.")]
        public string? Output { get; init; }
    }

    protected override int Execute(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        if (!AssetTypes.TryGetValue(settings.For, out var assetType))
        {
            ErrorConsole.Print($"Unknown asset type '{settings.For}'. Expected 'table', 'view', 'form', 'choice', 'security', 'role' or 'ribbon'.");
            return 1;
        }

        var schema = YamlSchemaGenerator.Generate(assetType.ModelType, assetType.Title, assetType.Description);

        var output = settings.Output ?? Path.Combine("schema", assetType.DefaultFileName);
        var directory = Path.GetDirectoryName(output);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(output, schema.ToJsonString(JsonOptions));

        AnsiConsole.MarkupLine($"[green]Wrote[/] {output}");
        return 0;
    }
}
