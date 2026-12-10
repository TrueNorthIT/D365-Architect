namespace D365Architect.Services.Schema;

/// <summary>
/// Marks a curated model class whose YAML is either a plain string or a mapping of
/// arbitrary keys to strings, never the class's own properties (e.g.
/// <see cref="Conversion.Models.RibbonLabel"/>: <c>label: Extend</c> or
/// <c>label: {1033: Extend, 1036: Prolonger}</c>). <see cref="YamlSchemaGenerator"/> then
/// emits <c>anyOf: [string, {type: object, additionalProperties: {type: string}}]</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class SchemaStringOrStringMapAttribute : Attribute;
