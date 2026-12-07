using D365Architect.Services.Schema;
using YamlDotNet.Serialization;

namespace D365Architect.Services.Conversion.Models;

/// <summary>
/// Text shown on the ribbon (a label, tooltip, title or alt text). In YAML either a
/// plain string, written literally into the attribute (Learn: ribbon elements "allow
/// for direct entry of text"), or a map of language code to text, written as a
/// <c>&lt;LocLabel&gt;</c> with one <c>&lt;Title languagecode description/&gt;</c> per
/// language and referenced as <c>$LocLabels:&lt;id&gt;</c>
/// (https://learn.microsoft.com/power-apps/developer/model-driven-apps/use-localized-labels-ribbons ).
/// A map with one language stays a map: export writes back whichever of the two the
/// diff has, so the choice round-trips.
///
/// Exactly one of <see cref="Text"/> or <see cref="Translations"/> is set; the YAML
/// converter reads and writes the two shapes, never these property names.
/// </summary>
[SchemaPlainStringShorthand]
public sealed class RibbonLabel
{
    /// <summary>Literal text, from a plain string.</summary>
    [YamlMember(Order = 0)]
    public string? Text { get; init; }

    /// <summary>Text by language code (LCID, e.g. 1033), from a map; written in ascending language code order.</summary>
    [YamlMember(Order = 1)]
    public IReadOnlyDictionary<int, string>? Translations { get; init; }
}
