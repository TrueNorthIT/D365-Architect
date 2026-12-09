namespace D365Architect.Services.Schema;

/// <summary>
/// A value an editor should offer, with the text it shows beside it. Listed by a
/// <see cref="SchemaPlainStringShorthandAttribute.SuggestionsProviderType"/> member, and
/// emitted by <see cref="YamlSchemaGenerator"/> as <c>{const, description, markdownDescription}</c>.
/// </summary>
public sealed record SchemaSuggestion(string Value, string Description);
