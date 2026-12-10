namespace D365Architect.Services.Schema;

/// <summary>
/// Marks a curated model class that its YAML may also write as a plain
/// string (its own custom type converter reads both shapes — e.g.
/// <see cref="Conversion.Models.ViewColumn"/>, where <c>- createdon</c> is
/// shorthand for <c>- name: createdon</c>). <see cref="YamlSchemaGenerator"/>
/// then emits <c>anyOf: [string, the object]</c> instead of the object alone,
/// so an editor doesn't flag the shorthand as invalid.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class SchemaPlainStringShorthandAttribute : Attribute
{
    /// <summary>
    /// The shorthand may also be an unquoted whole number or true/false (e.g.
    /// <see cref="Conversion.Models.RibbonParameter"/>), giving
    /// <c>anyOf: [string, integer, boolean, the object]</c>.
    /// </summary>
    public bool AlsoIntegerOrBoolean { get; init; }

    /// <summary>
    /// With <see cref="SuggestionsMemberName"/>, the type whose public static member lists
    /// the <see cref="SchemaSuggestion"/>s the plain string commonly takes (e.g. the page
    /// values of <see cref="Conversion.Models.RibbonParameter"/>). They are emitted as an
    /// extra first alternative, <c>oneOf: [{const, description, markdownDescription}, ...]</c>,
    /// so an editor offers each one with its description; any other string stays valid.
    /// </summary>
    public Type? SuggestionsProviderType { get; init; }

    /// <summary>The member of <see cref="SuggestionsProviderType"/> that lists the suggestions.</summary>
    public string? SuggestionsMemberName { get; init; }
}
