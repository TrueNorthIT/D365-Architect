using System.Globalization;
using System.Text.RegularExpressions;
using D365Architect.Services.Conversion.Models;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace D365Architect.Services.Conversion;

/// <summary>The YAML text of a <see cref="RibbonDefinition"/>, with the label, parameter and command shorthands (see each model's doc comment).</summary>
internal static class RibbonYamlSerializer
{
    private static readonly ISerializer Serializer = new SerializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitNull)
        .WithTypeConverter(new RibbonLabelYamlTypeConverter())
        .WithTypeConverter(new RibbonParameterYamlTypeConverter())
        .WithTypeConverter(new RibbonCommandYamlTypeConverter())
        .WithTypeConverter(new RibbonStringListYamlTypeConverter())
        .Build();

    public static string ToYaml(RibbonDefinition definition) => Serializer.Serialize(definition);
}

/// <summary>Reads a <c>*.ribbon.yml</c>; the inverse of <see cref="RibbonYamlSerializer"/>.</summary>
internal static class RibbonYamlDeserializer
{
    private static readonly IDeserializer Deserializer = Build(withCommandShorthand: true);

    /// <summary>The same settings without the command converter, which the command converter itself uses to read a command mapping.</summary>
    internal static readonly IDeserializer MappingDeserializer = Build(withCommandShorthand: false);

    /// <exception cref="YamlException">The YAML doesn't match the ribbon shape.</exception>
    public static RibbonDefinition FromYaml(string yaml) => Deserializer.Deserialize<RibbonDefinition>(yaml);

    private static IDeserializer Build(bool withCommandShorthand)
    {
        var builder = new DeserializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .WithTypeConverter(new ReadOnlyListYamlTypeConverter())
            .WithTypeConverter(new RibbonLabelYamlTypeConverter())
            .WithTypeConverter(new RibbonParameterYamlTypeConverter());
        return withCommandShorthand ? builder.WithTypeConverter(new RibbonCommandYamlTypeConverter()).Build() : builder.Build();
    }
}

/// <summary>
/// A <see cref="RibbonLabel"/> as YAML: a plain string (<see cref="RibbonLabel.Text"/>) or a
/// map of language code to text (<see cref="RibbonLabel.Translations"/>, written in ascending
/// language code order). Never the model's own property names.
/// </summary>
internal sealed class RibbonLabelYamlTypeConverter : IYamlTypeConverter
{
    public bool Accepts(Type type) => type == typeof(RibbonLabel);

    public object? ReadYaml(IParser parser, Type type, ObjectDeserializer rootDeserializer)
    {
        if (parser.TryConsume<Scalar>(out var scalar))
        {
            return new RibbonLabel { Text = scalar.Value };
        }

        parser.Consume<MappingStart>();
        var translations = new Dictionary<int, string>();
        while (!parser.TryConsume<MappingEnd>(out _))
        {
            var key = parser.Consume<Scalar>();
            if (!int.TryParse(key.Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var languageCode))
            {
                throw new YamlException(key.Start, key.End, $"A label map's keys are language codes (e.g. 1033), not '{key.Value}'.");
            }

            var value = parser.TryConsume<Scalar>(out var text)
                ? text.Value
                : throw new YamlException(key.Start, key.End, $"The label text for language {languageCode} must be a plain string.");
            if (!translations.TryAdd(languageCode, value))
            {
                throw new YamlException(key.Start, key.End, $"Language {languageCode} is given twice in one label.");
            }
        }

        return new RibbonLabel { Translations = translations };
    }

    public void WriteYaml(IEmitter emitter, object? value, Type type, ObjectSerializer serializer)
    {
        var label = (RibbonLabel)value!;
        if (label.Translations is null)
        {
            emitter.Emit(new Scalar(label.Text ?? ""));
            return;
        }

        emitter.Emit(new MappingStart());
        foreach (var (languageCode, text) in label.Translations.OrderBy(entry => entry.Key))
        {
            emitter.Emit(new Scalar(languageCode.ToString(CultureInfo.InvariantCulture)));
            emitter.Emit(new Scalar(text));
        }

        emitter.Emit(new MappingEnd());
    }
}

/// <summary>
/// A <see cref="RibbonParameter"/> as YAML, by YAML's own scalar rules: an unquoted
/// CrmParameter name is a page value, an unquoted whole number an integer, unquoted
/// true/false a boolean, anything else (or anything quoted) a string; or a mapping with
/// exactly one of crm, string, int, bool, decimal. Writing picks the shortest form that
/// reads back as the same kind, quoting a string that would otherwise read as another kind.
/// </summary>
internal sealed partial class RibbonParameterYamlTypeConverter : IYamlTypeConverter
{
    private static readonly string[] Kinds = ["crm", "string", "int", "bool", "decimal"];

    public bool Accepts(Type type) => type == typeof(RibbonParameter);

    public object? ReadYaml(IParser parser, Type type, ObjectDeserializer rootDeserializer)
    {
        if (parser.TryConsume<Scalar>(out var scalar))
        {
            return FromScalar(scalar);
        }

        var start = parser.Consume<MappingStart>();
        RibbonParameter? parameter = null;
        while (!parser.TryConsume<MappingEnd>(out _))
        {
            var key = parser.Consume<Scalar>();
            var value = parser.TryConsume<Scalar>(out var valueScalar)
                ? valueScalar
                : throw new YamlException(key.Start, key.End, $"A parameter's '{key.Value}' must be a single value.");
            if (parameter is not null)
            {
                throw new YamlException(key.Start, key.End, $"A parameter mapping has exactly one key ({string.Join(", ", Kinds)}).");
            }

            parameter = key.Value switch
            {
                "crm" => new RibbonParameter { Crm = value.Value },
                "string" => new RibbonParameter { String = value.Value },
                "int" => int.TryParse(value.Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
                    ? new RibbonParameter { Int = number }
                    : throw new YamlException(value.Start, value.End, $"An int parameter must be a whole number, not '{value.Value}'."),
                "bool" => bool.TryParse(value.Value, out var flag)
                    ? new RibbonParameter { Bool = flag }
                    : throw new YamlException(value.Start, value.End, $"A bool parameter must be true or false, not '{value.Value}'."),
                "decimal" => new RibbonParameter { Decimal = value.Value },
                _ => throw new YamlException(key.Start, key.End, $"Unknown parameter kind '{key.Value}': use one of {string.Join(", ", Kinds)}."),
            };
        }

        return parameter ?? throw new YamlException(start.Start, start.End, $"A parameter mapping needs one of {string.Join(", ", Kinds)}.");
    }

    public void WriteYaml(IEmitter emitter, object? value, Type type, ObjectSerializer serializer)
    {
        var parameter = (RibbonParameter)value!;
        switch (parameter)
        {
            case { Crm: { } crm } when RibbonVocabulary.CrmParameterValues.Contains(crm):
                emitter.Emit(new Scalar(crm));
                break;
            case { Crm: { } crm }:
                EmitSingleKey(emitter, "crm", crm);
                break;
            case { String: { } text }:
                emitter.Emit(ReadsAsAnotherKind(text)
                    ? new Scalar(null, null, text, ScalarStyle.DoubleQuoted, false, true)
                    : new Scalar(text));
                break;
            case { Int: { } number }:
                emitter.Emit(new Scalar(number.ToString(CultureInfo.InvariantCulture)));
                break;
            case { Bool: { } flag }:
                emitter.Emit(new Scalar(flag ? "true" : "false"));
                break;
            case { Decimal: { } decimalText }:
                EmitSingleKey(emitter, "decimal", decimalText, ScalarStyle.DoubleQuoted);
                break;
            default:
                throw new InvalidOperationException("A ribbon parameter sets none of crm, string, int, bool or decimal.");
        }
    }

    /// <summary>The kind an unquoted scalar reads as.</summary>
    internal static RibbonParameter FromScalar(Scalar scalar)
    {
        if (scalar.Style != ScalarStyle.Plain)
        {
            return new RibbonParameter { String = scalar.Value };
        }

        var text = scalar.Value;
        if (RibbonVocabulary.CrmParameterValues.Contains(text))
        {
            return new RibbonParameter { Crm = text };
        }

        if (IntegerPattern().IsMatch(text) && int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number))
        {
            return new RibbonParameter { Int = number };
        }

        return BooleanPattern().IsMatch(text)
            ? new RibbonParameter { Bool = text.Equals("true", StringComparison.OrdinalIgnoreCase) }
            : new RibbonParameter { String = text };
    }

    private static bool ReadsAsAnotherKind(string text) =>
        text.Length == 0
        || RibbonVocabulary.CrmParameterValues.Contains(text)
        || IntegerPattern().IsMatch(text)
        || BooleanPattern().IsMatch(text)
        || NullPattern().IsMatch(text);

    private static void EmitSingleKey(IEmitter emitter, string key, string value, ScalarStyle style = ScalarStyle.Any)
    {
        emitter.Emit(new MappingStart(null, null, true, MappingStyle.Flow));
        emitter.Emit(new Scalar(key));
        emitter.Emit(style == ScalarStyle.Any ? new Scalar(value) : new Scalar(null, null, value, style, false, true));
        emitter.Emit(new MappingEnd());
    }

    [GeneratedRegex(@"^[-+]?[0-9]+$")]
    private static partial Regex IntegerPattern();

    [GeneratedRegex("^(true|True|TRUE|false|False|FALSE)$")]
    private static partial Regex BooleanPattern();

    [GeneratedRegex("^(~|null|Null|NULL)$")]
    private static partial Regex NullPattern();
}

/// <summary>
/// A <see cref="RibbonCommand"/> as YAML: a plain string is the id of an existing command
/// (<see cref="RibbonCommand.IsReference"/>); a mapping defines the command. A reference is
/// written back as the plain string.
/// </summary>
internal sealed class RibbonCommandYamlTypeConverter : IYamlTypeConverter
{
    public bool Accepts(Type type) => type == typeof(RibbonCommand);

    public object? ReadYaml(IParser parser, Type type, ObjectDeserializer rootDeserializer) =>
        parser.TryConsume<Scalar>(out var scalar)
            ? new RibbonCommand { Id = scalar.Value, IsReference = true }
            : RibbonYamlDeserializer.MappingDeserializer.Deserialize(parser, typeof(RibbonCommand));

    public void WriteYaml(IEmitter emitter, object? value, Type type, ObjectSerializer serializer)
    {
        var command = (RibbonCommand)value!;
        if (command.IsReference)
        {
            emitter.Emit(new Scalar(command.Id ?? ""));
            return;
        }

        // Written key by key, in the model's order, so each value still goes through the
        // serializer (and its label/parameter converters) without re-entering this converter.
        emitter.Emit(new MappingStart());
        EmitEntry(emitter, serializer, "id", command.Id);
        EmitEntry(emitter, serializer, "function", command.Function);
        EmitEntry(emitter, serializer, "library", command.Library);
        EmitEntry(emitter, serializer, "parameters", command.Parameters);
        EmitEntry(emitter, serializer, "enableRules", command.EnableRules);
        EmitEntry(emitter, serializer, "displayRules", command.DisplayRules);
        emitter.Emit(new MappingEnd());
    }

    private static void EmitEntry<TValue>(IEmitter emitter, ObjectSerializer serializer, string key, TValue? value)
    {
        if (value is null)
        {
            return;
        }

        emitter.Emit(new Scalar(key));
        serializer(value, typeof(TValue));
    }
}

/// <summary>
/// Writes a list of strings with each multi-line entry (raw XML) as a literal block, so it
/// stays readable and round-trips exactly. Serialization only; reading uses
/// <see cref="ReadOnlyListYamlTypeConverter"/>.
/// </summary>
internal sealed class RibbonStringListYamlTypeConverter : IYamlTypeConverter
{
    public bool Accepts(Type type) => typeof(IReadOnlyList<string>).IsAssignableFrom(type) && type != typeof(string);

    public object? ReadYaml(IParser parser, Type type, ObjectDeserializer rootDeserializer) =>
        throw new NotSupportedException($"{nameof(RibbonStringListYamlTypeConverter)} is serialization-only.");

    public void WriteYaml(IEmitter emitter, object? value, Type type, ObjectSerializer serializer)
    {
        emitter.Emit(new SequenceStart(null, null, true, SequenceStyle.Block));
        foreach (var item in (IReadOnlyList<string>)value!)
        {
            emitter.Emit(item.Contains('\n', StringComparison.Ordinal)
                ? new Scalar(null, null, item, ScalarStyle.Literal, true, false)
                : new Scalar(item));
        }

        emitter.Emit(new SequenceEnd());
    }
}
