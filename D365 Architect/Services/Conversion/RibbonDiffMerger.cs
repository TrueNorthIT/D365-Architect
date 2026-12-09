using System.Xml.Linq;
using D365Architect.Services.Conversion.Models;

namespace D365Architect.Services.Conversion;

/// <summary>What the merge is given. Pure data: no Dataverse access happens inside the merge.</summary>
/// <param name="Yaml">The file being imported.</param>
/// <param name="LiveDiff">The table's current unmanaged <c>&lt;RibbonDiffXml&gt;</c> (an empty diff when it has none).</param>
/// <param name="EffectiveRibbons">The effective ribbon for each location the YAML names (key: "form", "homeGrid", "subGrid").</param>
/// <param name="AllowRemovals">Remove live fragments no YAML entry claims, instead of keeping them.</param>
public sealed record RibbonMergeInput(RibbonDefinition Yaml, XElement LiveDiff, IReadOnlyDictionary<string, EffectiveRibbon> EffectiveRibbons, bool AllowRemovals);

/// <summary>How one fragment of the diff fares in the merge.</summary>
public enum RibbonPlanAction
{
    /// <summary>New: no live fragment has its key.</summary>
    Add,

    /// <summary>A live fragment with its key is replaced by a different one.</summary>
    Change,

    /// <summary>Live, claimed by no YAML entry, and dropped because of <c>--allow-removals</c>.</summary>
    Remove,

    /// <summary>Live, claimed by no YAML entry, and kept (shown as "would remove").</summary>
    KeptNotInYaml,
}

/// <summary>One line of the import plan, e.g. "+ CustomAction:tn.tn_example.Form.Extend (button tn.tn_example.Form.Extend)".</summary>
/// <param name="Action">What the import does with the fragment.</param>
/// <param name="FragmentKey">
/// The fragment's identity (<see cref="RibbonDiffFragments.IdentityOf"/>, <c>docs/ribbon-design.md</c> "Merge algorithm" step 2), e.g.
/// "CommandDefinition:Mscrm.SavePrimary", or "CustomAction:Mscrm.Form.tn_example.Assign (in place)" for an in-place override, so it can be
/// told from a moved copy of the same control, which has the same merge key.
/// </param>
/// <param name="Owner">The YAML entry the fragment belongs to (e.g. "button tn.tn_example.Form.Extend"), or null for one no entry claims.</param>
public sealed record RibbonPlanItem(RibbonPlanAction Action, string FragmentKey, string? Owner);

/// <summary>A reason the YAML can't be imported (REQ-17). <paramref name="Path"/> locates it in the file, e.g. "ribbons[form].buttons[tn.tn_example.Form.Extend].after".</summary>
public sealed record RibbonValidationError(string Path, string Message);

/// <summary>
/// The merge's result. When <see cref="Errors"/> is non-empty nothing else may be used
/// and nothing is written. <see cref="HasChanges"/> is false when the merged diff is
/// equivalent to the live one (the comparison in <c>docs/ribbon-design.md</c>), which is
/// what makes a second import of the same file report no changes.
/// </summary>
/// <param name="MergedDiff">The complete diff to import: every live fragment kept or replaced, and the new fragments, each section sorted by id as Dataverse stores it.</param>
/// <param name="ComparableLiveDiff">The live diff normalised the same way as <paramref name="MergedDiff"/>, for the printed diff.</param>
/// <param name="HasChanges">False when <paramref name="MergedDiff"/> is equivalent to the live diff.</param>
/// <param name="Plan">One line per fragment added, changed, removed or kept without a YAML entry; equivalent fragments are not listed.</param>
/// <param name="Warnings">Non-blocking notes, e.g. a command override shared with other buttons, listing them.</param>
/// <param name="Errors">The reasons the YAML can't be imported, each with its YAML path.</param>
public sealed record RibbonMergeResult(
    XElement MergedDiff,
    XElement ComparableLiveDiff,
    bool HasChanges,
    IReadOnlyList<RibbonPlanItem> Plan,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<RibbonValidationError> Errors);

/// <summary>
/// YAML + live diff + effective ribbons in, merged diff out (the algorithm in
/// <c>docs/ribbon-design.md</c>, "Merge"). Pure and deterministic: the same input always
/// gives byte-identical output, with every generated id derived from YAML ids.
/// </summary>
public interface IRibbonDiffMerger
{
    RibbonMergeResult Merge(RibbonMergeInput input);
}

/// <inheritdoc cref="IRibbonDiffMerger"/>
public sealed class RibbonDiffMerger : IRibbonDiffMerger
{
    public RibbonMergeResult Merge(RibbonMergeInput input) => RibbonMergeEngine.Merge(input);
}

/// <summary>
/// The live diff → YAML direction used by export (REQ-2): every fragment either becomes a
/// structured YAML entry, when building that entry back gives an equivalent fragment, or
/// is kept verbatim in <see cref="RibbonDefinition.Raw"/>, and each live fragment is claimed
/// on its own, even where two share a key (an override and a moved copy of one control). So
/// for any live diff D in which no two fragments have the same identity
/// (<c>RibbonDiffFragments.IdentityOf</c>), merging Read(D) into D gives back D with no
/// changes and lists nothing as "would remove". Two fragments with one identity both end
/// up in the file, and the merge refuses them as a duplicate id. Pure.
/// </summary>
public interface IRibbonDiffReader
{
    /// <summary>
    /// Reads <paramref name="ribbonDiffXml"/> (the table's <c>&lt;RibbonDiffXml&gt;</c> element) into a file for <paramref name="tableLogicalName"/>.
    /// <paramref name="effectiveRibbons"/> (key: "form", "homeGrid", "subGrid"; the table's ribbons with this diff published) say which containers
    /// are groups: a control added to one is written with <c>group:</c>. A diff that adds no control to a "*.Controls" container
    /// (<see cref="RibbonDiffReader.AddsControlsToAContainer"/>) needs none.
    /// </summary>
    RibbonDefinition Read(string tableLogicalName, XElement ribbonDiffXml, IReadOnlyDictionary<string, EffectiveRibbon> effectiveRibbons);
}

/// <inheritdoc cref="IRibbonDiffReader"/>
public sealed class RibbonDiffReader : IRibbonDiffReader
{
    public RibbonDefinition Read(string tableLogicalName, XElement ribbonDiffXml, IReadOnlyDictionary<string, EffectiveRibbon> effectiveRibbons) =>
        new RibbonDiffReading(tableLogicalName, ribbonDiffXml, effectiveRibbons).Read();

    /// <summary>
    /// Whether the diff adds an element at a "*.Controls._children" location: the only case in which <see cref="Read"/> looks at the effective
    /// ribbons, so export can skip reading them (<c>RetrieveEntityRibbon</c> is slow) for any other diff.
    /// </summary>
    public static bool AddsControlsToAContainer(XElement ribbonDiffXml) =>
        RibbonDiffFragments.Read(ribbonDiffXml).Any(fragment =>
            fragment.Element.Name.LocalName == "CustomAction"
            && ((string?)fragment.Element.Attribute("Location") ?? "").EndsWith(".Controls" + RibbonDiffFragments.ChildrenSuffix, StringComparison.Ordinal));
}

/// <summary>
/// Checks the merge's fragments against the vendored ribbon schema, as the complex type
/// <c>RibbonEntityDiffXmlType</c> (what FormXml.xsd uses for a table's diff), using the same
/// embedded schema set as <see cref="FormXmlValidator"/>. Every fragment the YAML gives is
/// checked, raw ones included, because Dataverse imports a schema-invalid diff as a success and
/// applies nothing; kept live fragments are not, since Dataverse accepted them already.
/// </summary>
public static class RibbonDiffValidator
{
    public static IReadOnlyList<FormXmlValidationMessage> Validate(XElement ribbonDiffXml) => RibbonMergeEngine.ValidateSchema(ribbonDiffXml);
}
