using System.Text.Json;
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
                case JsonObject jsonObject:
                    if (jsonObject["properties"] is JsonObject properties && properties[name] is not null)
                    {
                        return jsonObject;
                    }

                    return jsonObject.Select(entry => Search(entry.Value, name)).FirstOrDefault(result => result is not null);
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
        Expect.True(alternatives is not null, $"REQ-20: a parameter should be anyOf [page-value suggestions, string, integer, boolean, object]. Actual: <{parameter.ToJsonString()}>.");
        var typedAlternatives = new JsonArray(alternatives!.AsArray().Where(alternative => alternative?["type"] is not null).Select(alternative => alternative!.DeepClone()).ToArray());
        Expect.Sequence(["boolean", "integer", "object", "string"], TypesOf(typedAlternatives), "REQ-20: the four forms a parameter takes (besides the page-value suggestions).");
        var kinds = alternatives!.AsArray().Single(alternative => (string?)alternative?["type"] == "object")!["properties"]!.AsObject().Select(entry => entry.Key).OrderBy(key => key, StringComparer.Ordinal).ToList();
        Expect.Sequence(["bool", "crm", "decimal", "int", "string"], kinds, "REQ-20: the object form names one of crm, string, int, bool, decimal.");
    }

    /// <summary>Every <c>parameters</c> item schema in the tree (commands, inline commands, flyout and split items, modify).</summary>
    private static List<JsonNode> AllParameterItems(JsonNode? node)
    {
        var found = new List<JsonNode>();
        Collect(node);
        return found;

        void Collect(JsonNode? current)
        {
            switch (current)
            {
                case JsonObject jsonObject:
                    if (jsonObject["properties"] is JsonObject properties && properties["parameters"]?["items"] is { } items)
                    {
                        found.Add(items);
                    }

                    foreach (var entry in jsonObject)
                    {
                        Collect(entry.Value);
                    }

                    break;
                case JsonArray array:
                    foreach (var item in array)
                    {
                        Collect(item);
                    }

                    break;
            }
        }
    }

    /// <summary>
    /// Whether <paramref name="value"/> satisfies <paramref name="schema"/>, for the keywords a parameter item uses (anyOf, oneOf, const, enum, type,
    /// properties, additionalProperties: false). Any other keyword fails the test, so a check can't pass by ignoring one.
    /// </summary>
    private static bool Accepts(JsonNode schema, JsonNode value)
    {
        var understood = new HashSet<string> { "anyOf", "oneOf", "const", "enum", "type", "properties", "additionalProperties", "description", "markdownDescription" };
        var notUnderstood = schema.AsObject().Select(entry => entry.Key).Where(key => !understood.Contains(key)).ToList();
        Assert.True(notUnderstood.Count == 0, $"the test's schema check doesn't understand: {string.Join(", ", notUnderstood)}.");

        if (schema["anyOf"] is JsonArray anyOf && !anyOf.Any(alternative => Accepts(alternative!, value)))
        {
            return false;
        }

        if (schema["oneOf"] is JsonArray oneOf && oneOf.Count(alternative => Accepts(alternative!, value)) != 1)
        {
            return false;
        }

        if (schema["const"] is { } constant && !JsonNode.DeepEquals(constant, value))
        {
            return false;
        }

        if (schema["enum"] is JsonArray allowed && !allowed.Any(option => JsonNode.DeepEquals(option, value)))
        {
            return false;
        }

        if ((string?)schema["type"] is { } type)
        {
            var kind = value.GetValueKind();
            var matchesType = type switch
            {
                "string" => kind == JsonValueKind.String,
                "integer" => kind == JsonValueKind.Number && decimal.Parse(value.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture) % 1 == 0,
                "boolean" => kind is JsonValueKind.True or JsonValueKind.False,
                "object" => kind == JsonValueKind.Object,
                _ => throw new InvalidOperationException($"the test's schema check doesn't understand type '{type}'."),
            };
            if (!matchesType)
            {
                return false;
            }
        }

        if (value is JsonObject valueObject && schema["properties"] is JsonObject properties)
        {
            foreach (var (key, propertyValue) in valueObject)
            {
                if (properties[key] is { } propertySchema)
                {
                    if (!Accepts(propertySchema, propertyValue!))
                    {
                        return false;
                    }
                }
                else if ((bool?)schema["additionalProperties"] == false)
                {
                    return false;
                }
            }
        }

        return true;
    }

    // The short form `parameters: [PrimaryControl, ...]` is what people write, so the editor must offer the page values there, each with its description.
    [Fact]
    [Trait("Requirement", "REQ-20")]
    public void Generate_Ribbon_AParameterOffersEachPageValueWithADescription()
    {
        var items = AllParameterItems(Schema());
        Expect.True(items.Count > 1, $"expected parameters in several places (commands, inline commands, flyout items, ...). Found {items.Count}.");

        foreach (var item in items)
        {
            var suggestionBranches = item["anyOf"]!.AsArray().Select(alternative => alternative!["oneOf"]).OfType<JsonArray>().ToList();
            Expect.Equal(1, suggestionBranches.Count, $"REQ-20: a parameter item should have one page-value suggestions branch. Actual: <{item.ToJsonString()}>.");

            var offered = suggestionBranches[0].Select(suggestion => (string)suggestion!["const"]!).ToList();
            Expect.Equal(23, offered.Count, "REQ-20: there are 23 page values.");
            Expect.Sequence(RibbonVocabulary.CrmParameterValues, offered, "REQ-20: exactly the page values, in the vocabulary's order.");
            foreach (var suggestion in suggestionBranches[0])
            {
                var value = (string)suggestion!["const"]!;
                Expect.True(!string.IsNullOrWhiteSpace((string?)suggestion["description"]), $"REQ-20: page value '{value}' should have a description.");
                Expect.Equal((string?)suggestion["description"], (string?)suggestion["markdownDescription"], $"REQ-20: page value '{value}' should show the same text in VS Code (markdownDescription).");
            }
        }
    }

    // The suggestions only add to the plain string: other strings, numbers, true/false and the long form stay valid, and a wrong shape is still flagged.
    [Fact]
    [Trait("Requirement", "REQ-20")]
    public void Generate_Ribbon_AParameterStillAcceptsAnyStringAnIntegerABooleanAndTheLongForm()
    {
        foreach (var item in AllParameterItems(Schema()))
        {
            Expect.True(Accepts(item, JsonValue.Create("PrimaryControl")), "REQ-20: a page value is valid.");
            Expect.True(Accepts(item, JsonValue.Create("new_/scripts/account.js")), "REQ-20: any other string is valid.");
            Expect.True(Accepts(item, JsonValue.Create(3)), "REQ-20: an integer is valid.");
            Expect.True(Accepts(item, JsonValue.Create(true)), "REQ-20: a boolean is valid.");
            Expect.True(Accepts(item, new JsonObject { ["crm"] = "SelectedControl" }), "REQ-20: the long form {crm: ...} is valid.");
            Expect.True(Accepts(item, new JsonObject { ["decimal"] = "1.50" }), "REQ-20: the long form {decimal: ...} is valid.");
            Expect.True(!Accepts(item, new JsonObject { ["crm"] = "NotAPageValue" }), "REQ-20: the long form's crm still only takes a page value.");
            Expect.True(!Accepts(item, new JsonObject { ["unknown"] = "x" }), "REQ-20: an unknown long-form key is still flagged.");
            Expect.True(!Accepts(item, JsonValue.Create(1.5m)), "REQ-20: a bare decimal is still flagged (it needs {decimal: ...}).");
        }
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
