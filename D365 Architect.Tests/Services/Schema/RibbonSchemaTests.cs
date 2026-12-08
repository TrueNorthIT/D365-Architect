using System.Text.Json.Nodes;
using System.Xml.Linq;
using D365Architect.Services.Conversion.Models;
using D365Architect.Services.Schema;
using D365Architect.Tests.TestSupport;
using Xunit;

namespace D365Architect.Tests.Services.Schema;

/// <summary>
/// REQ-20 "<c>schema export --for ribbon</c> produces a JSON schema" (<c>docs/ribbon-design.md</c>, "JSON schema"): <see cref="YamlSchemaGenerator"/> over
/// <see cref="RibbonDefinition"/>. The schema must flag <c>ribbon: forms</c> (an enum), allow a label as a string or a language-code map (<see cref="RibbonLabel"/>), allow a
/// parameter as a string, integer, boolean or a one-key object (<see cref="RibbonParameter"/>), and reject unknown keys (<c>additionalProperties: false</c>). Also the build wiring: the
/// <c>RegenerateSchemas</c> target in <c>D365 Architect.csproj</c> regenerates <c>schema/ribbon.schema.json</c>, committed.
/// </summary>
[Trait("Feature", "ribbons")]
public sealed class RibbonSchemaTests
{
    private static JsonNode Schema() => YamlSchemaGenerator.Generate(typeof(RibbonDefinition), "Ribbon", "A table's ribbon customisations");

    /// <summary>The first schema node, searching the whole tree, that declares <paramref name="property"/> among its properties.</summary>
    private static JsonNode FindPropertyOwner(JsonNode? node, string property)
    {
        var found = Search(node, property);
        Assert.True(found is not null, $"expected the schema to declare a '{property}' property somewhere.");
        return found!;

        static JsonNode? Search(JsonNode? current, string name)
        {
            switch (current)
            {
                case JsonObject obj:
                    if (obj["properties"] is JsonObject properties && properties[name] is not null)
                    {
                        return obj;
                    }

                    return obj.Select(entry => Search(entry.Value, name)).FirstOrDefault(result => result is not null);
                case JsonArray array:
                    return array.Select(item => Search(item, name)).FirstOrDefault(result => result is not null);
                default:
                    return null;
            }
        }
    }

    private static List<string> TypesOf(JsonNode alternatives) => alternatives.AsArray().Select(alternative => (string?)alternative?["type"] ?? "<none>").OrderBy(type => type, StringComparer.Ordinal).ToList();

    // REQ-20: a ribbon file's top level: table is required, nothing else is.
    [Fact]
    [Trait("Requirement", "REQ-20")]
    public void Generate_Ribbon_RequiresTheTableAndNamesTheTopLevelSections()
    {
        var schema = Schema();

        Expect.Equal("object", (string)schema["type"]!, "REQ-20: a YAML mapping.");
        Expect.Sequence(["table"], schema["required"]!.AsArray().Select(value => (string)value!).ToList(), "REQ-20: only table is required in a ribbon file.");
        foreach (var section in new[] { "ribbons", "commands", "rules", "raw" })
        {
            Expect.True(schema["properties"]![section] is not null, $"REQ-20: the schema should describe '{section}'.");
        }
    }

    [Fact]
    [Trait("Requirement", "REQ-20")]
    public void Generate_Ribbon_FlagsAnUnknownRibbonNameWithAnEnum()
    {
        var ribbon = Schema()["properties"]!["ribbons"]!["items"]!["properties"]!["ribbon"]!;

        Expect.Sequence(["form", "homeGrid", "subGrid"], ribbon["enum"]!.AsArray().Select(value => (string)value!).OrderBy(name => name, StringComparer.Ordinal).ToList(), "REQ-20: ribbon: forms should be flagged by the editor.");
    }

    // The generator's default: unknown keys are rejected throughout.
    [Fact]
    [Trait("Requirement", "REQ-20")]
    public void Generate_Ribbon_RejectsUnknownKeysAtTheRootAndInARibbon()
    {
        var schema = Schema();

        Expect.Equal(false, (bool?)schema["additionalProperties"], "REQ-20: unknown top-level keys are flagged.");
        Expect.Equal(false, (bool?)schema["properties"]!["ribbons"]!["items"]!["additionalProperties"], "REQ-20: unknown keys inside a ribbon entry are flagged.");
    }

    // Generator addition 1: a label is `anyOf [string, {type: object, additionalProperties: string}]`, not the class's own text/translations keys.
    [Fact]
    [Trait("Requirement", "REQ-20")]
    public void Generate_Ribbon_ALabelIsAStringOrAMapOfLanguageCodesToStrings()
    {
        var button = FindPropertyOwner(Schema(), "label");
        var label = button["properties"]!["label"]!;

        var alternatives = label["anyOf"];
        Expect.True(alternatives is not null, $"REQ-20: a label should be anyOf [string, map]. Actual: <{label.ToJsonString()}>.");
        Expect.Sequence(["object", "string"], TypesOf(alternatives!), "REQ-20: a label is a plain string or a map object.");
        var map = alternatives!.AsArray().Single(alternative => (string?)alternative?["type"] == "object")!;
        Expect.Equal("string", (string?)(map["additionalProperties"] as JsonObject)?["type"] ?? "<none>", "REQ-20: the map's values are strings (1033: Extend).");
        Expect.True(map["properties"] is not JsonObject mapProperties || mapProperties.Count == 0, "REQ-20: and the map must not offer the class's own text/translations keys.");
    }

    // Generator addition 2: a parameter is a string, an integer, a boolean or a one-key object.
    [Fact]
    [Trait("Requirement", "REQ-20")]
    public void Generate_Ribbon_AParameterIsAStringAnIntegerABooleanOrAKindObject()
    {
        var command = FindPropertyOwner(Schema(), "parameters");
        var parameter = command["properties"]!["parameters"]!["items"]!;

        var alternatives = parameter["anyOf"];
        Expect.True(alternatives is not null, $"REQ-20: a parameter should be anyOf [string, integer, boolean, object]. Actual: <{parameter.ToJsonString()}>.");
        Expect.Sequence(["boolean", "integer", "object", "string"], TypesOf(alternatives!), "REQ-20: the four forms a parameter takes.");
        var kinds = alternatives!.AsArray().Single(alternative => (string?)alternative?["type"] == "object")!["properties"]!.AsObject().Select(entry => entry.Key).OrderBy(key => key, StringComparer.Ordinal).ToList();
        Expect.Sequence(["bool", "crm", "decimal", "int", "string"], kinds, "REQ-20: the object form names one of crm, string, int, bool, decimal.");
    }

    // ---- Build wiring ----

    // REQ-20: "Every ordinary build regenerates schema/ribbon.schema.json": the RegenerateSchemas target runs `schema export --for ribbon`.
    [Fact]
    [Trait("Requirement", "REQ-20")]
    public void RegenerateSchemas_RunsSchemaExportForRibbon()
    {
        var project = XDocument.Load(Path.Combine(RepositoryRoot.Path, "D365 Architect", "D365 Architect.csproj"));
        var target = project.Descendants("Target").SingleOrDefault(candidate => (string?)candidate.Attribute("Name") == "RegenerateSchemas");
        Assert.True(target is not null, "the project file should have a RegenerateSchemas target.");

        var commands = target!.Elements("Exec").Select(exec => (string?)exec.Attribute("Command") ?? "").ToList();

        Expect.True(commands.Any(command => command.Contains("schema export --for ribbon", StringComparison.Ordinal)), $"REQ-20: the RegenerateSchemas target should run 'schema export --for ribbon'. Commands: <{string.Join(" | ", commands)}>.");
    }

    [Fact]
    [Trait("Requirement", "REQ-20")]
    public void CommittedSchemaFile_ForRibbon_Exists()
    {
        var path = Path.Combine(RepositoryRoot.Path, "schema", "ribbon.schema.json");

        Expect.True(File.Exists(path), $"REQ-20: '{path}' should be committed (generated by a build).");
        Expect.Equal("object", (string)JsonNode.Parse(File.ReadAllText(path))!["type"]!, "REQ-20: it is a JSON Schema whose YAML root is a mapping.");
    }
}
