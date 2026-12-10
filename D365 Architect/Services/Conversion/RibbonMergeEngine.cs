using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;

namespace D365Architect.Services.Conversion;

/// <summary>
/// The merge behind <see cref="RibbonDiffMerger"/> (<c>docs/ribbon-design.md</c>, "Merge algorithm"): build the YAML's fragments,
/// schema-check them, match them to the live diff's fragments by key, keep (or, with removals allowed, drop) what the YAML
/// doesn't claim, and assemble the result in the order Dataverse stores it.
/// </summary>
internal static class RibbonMergeEngine
{
    private const string TemplatesKey = "Templates";

    public static RibbonMergeResult Merge(RibbonMergeInput input)
    {
        var build = new RibbonDiffBuilder(input.Yaml, input.LiveDiff, input.EffectiveRibbons).Build();
        var errors = build.Errors.ToList();
        foreach (var fragment in build.Fragments)
        {
            foreach (var message in ValidateSchema(RibbonDiffFragments.Assemble([(fragment.Section, fragment.Element)], null)))
            {
                errors.Add(new(fragment.Path, $"the {fragment.Element.Name.LocalName} for {fragment.Owner} fails the ribbon schema: {message.Message}"));
            }
        }

        if (build.Templates is { } yamlTemplates)
        {
            foreach (var message in ValidateSchema(RibbonDiffFragments.Assemble([], yamlTemplates)))
            {
                errors.Add(new("raw.templates", $"the Templates fail the ribbon schema: {message.Message}"));
            }
        }

        var liveFragments = RibbonDiffFragments.Read(input.LiveDiff);
        var liveByIdentity = liveFragments.ToLookup(fragment => fragment.Identity, StringComparer.Ordinal);

        var plan = new List<RibbonPlanItem>();
        var merged = new List<RibbonFragment>();

        // Matched by identity (an in-place override of E and a moved copy of E share the key CustomAction:E but are different
        // fragments), and claimed by reference: a live diff the tool didn't write can still hold two fragments with one identity.
        // The YAML fragment replaces one of them; any other is unclaimed, so it is kept or, with --allow-removals, removed, and
        // planned either way like any other unclaimed fragment (REQ-14).
        var claimed = new HashSet<RibbonFragment>(ReferenceEqualityComparer.Instance);
        foreach (var fragment in build.Fragments)
        {
            if (MatchingLiveFragment(fragment, liveByIdentity[fragment.Identity], claimed) is { } liveFragment)
            {
                claimed.Add(liveFragment);
                if (RibbonDiffFragments.AreEquivalent(fragment.Element, liveFragment.Element))
                {
                    merged.Add(liveFragment with { Owner = fragment.Owner, Path = fragment.Path });
                    continue;
                }

                plan.Add(new RibbonPlanItem(RibbonPlanAction.Change, fragment.Identity, fragment.Owner));
            }
            else
            {
                plan.Add(new RibbonPlanItem(RibbonPlanAction.Add, fragment.Identity, fragment.Owner));
            }

            merged.Add(fragment);
        }

        var removed = new List<RibbonFragment>();
        foreach (var fragment in liveFragments.Where(fragment => !claimed.Contains(fragment)))
        {
            if (input.AllowRemovals)
            {
                plan.Add(new RibbonPlanItem(RibbonPlanAction.Remove, fragment.Identity, null));
                removed.Add(fragment);
            }
            else
            {
                plan.Add(new RibbonPlanItem(RibbonPlanAction.KeptNotInYaml, fragment.Identity, null));
                merged.Add(fragment);
            }
        }

        var liveTemplates = input.LiveDiff.Element("Templates");
        var mergedTemplates = MergeTemplates(build.Templates, liveTemplates, input.AllowRemovals, plan);

        errors.AddRange(StillReferenced(merged, removed));

        var mergedDiff = RibbonDiffFragments.Assemble(merged.Select(fragment => (fragment.Section, fragment.Element)), mergedTemplates);
        var comparableLiveDiff = RibbonDiffFragments.Assemble(liveFragments.Select(fragment => (fragment.Section, fragment.Element)), liveTemplates);
        var hasChanges = !XNode.DeepEquals(RibbonDiffFragments.Canonical(mergedDiff), RibbonDiffFragments.Canonical(comparableLiveDiff));
        return new RibbonMergeResult(mergedDiff, comparableLiveDiff, hasChanges, plan, build.Warnings, errors);
    }

    /// <summary>
    /// The live fragment a YAML fragment replaces, among the live fragments with its identity that no other YAML fragment
    /// has taken: an equivalent one first, then one of the same element in the same <c>Location</c> (a copy in the same
    /// group), else the first. Null when none is left.
    /// </summary>
    private static RibbonFragment? MatchingLiveFragment(RibbonFragment yamlFragment, IEnumerable<RibbonFragment> sameIdentity, IReadOnlySet<RibbonFragment> claimed)
    {
        var candidates = sameIdentity.Where(candidate => !claimed.Contains(candidate)).ToList();
        return candidates.FirstOrDefault(candidate => RibbonDiffFragments.AreEquivalent(yamlFragment.Element, candidate.Element))
            ?? candidates.FirstOrDefault(candidate => candidate.Element.Name == yamlFragment.Element.Name
                && (string?)candidate.Element.Attribute("Location") == (string?)yamlFragment.Element.Attribute("Location"))
            ?? candidates.FirstOrDefault();
    }

    /// <summary>The Templates section: the YAML's <c>raw.templates</c> when given, else the live one (kept unless removals are allowed).</summary>
    private static XElement? MergeTemplates(XElement? yamlTemplates, XElement? liveTemplates, bool allowRemovals, List<RibbonPlanItem> plan)
    {
        var liveIsDefault = RibbonDiffFragments.IsDefaultTemplates(liveTemplates);
        if (yamlTemplates is not null)
        {
            if (liveTemplates is not null && RibbonDiffFragments.AreEquivalent(yamlTemplates, liveTemplates))
            {
                return liveTemplates;
            }

            plan.Add(new RibbonPlanItem(liveIsDefault ? RibbonPlanAction.Add : RibbonPlanAction.Change, TemplatesKey, "raw.templates"));
            return yamlTemplates;
        }

        if (liveIsDefault)
        {
            return liveTemplates;
        }

        if (allowRemovals)
        {
            plan.Add(new RibbonPlanItem(RibbonPlanAction.Remove, TemplatesKey, null));
            return null;
        }

        plan.Add(new RibbonPlanItem(RibbonPlanAction.KeptNotInYaml, TemplatesKey, null));
        return liveTemplates;
    }

    /// <summary>Validation error 22: a fragment that stays still references an id only a removed fragment defined.</summary>
    private static IEnumerable<RibbonValidationError> StillReferenced(IReadOnlyList<RibbonFragment> remaining, IReadOnlyList<RibbonFragment> removed)
    {
        if (removed.Count == 0)
        {
            yield break;
        }

        var stillDefined = remaining.SelectMany(fragment => RibbonDiffFragments.DefinedIdsOf(fragment.Element)).ToHashSet(StringComparer.Ordinal);
        var definedByRemoved = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var fragment in removed)
        {
            foreach (var id in RibbonDiffFragments.DefinedIdsOf(fragment.Element).Where(id => !stillDefined.Contains(id)))
            {
                definedByRemoved.TryAdd(id, fragment.Key);
            }
        }

        foreach (var fragment in remaining)
        {
            foreach (var reference in RibbonDiffFragments.ReferencesOf(fragment.Element).Order(StringComparer.Ordinal))
            {
                if (definedByRemoved.TryGetValue(reference, out var removedKey))
                {
                    yield return new RibbonValidationError(
                        fragment.Path,
                        $"{fragment.Owner ?? fragment.Key} still uses {reference}, which --allow-removals would remove ({removedKey} is in no YAML entry). Keep it in the YAML or stop using it.");
                }
            }
        }
    }

    /// <summary>Checks a <c>RibbonDiffXml</c> against <c>RibbonEntityDiffXmlType</c> of the vendored RibbonCore.xsd (REQ-17 error 27).</summary>
    public static IReadOnlyList<FormXmlValidationMessage> ValidateSchema(XElement ribbonDiffXml)
    {
        var schemaSet = FormXmlValidator.CompiledSchemaSet;
        var diffType = schemaSet.GlobalTypes[new XmlQualifiedName("RibbonEntityDiffXmlType")]
            ?? throw new InvalidOperationException("RibbonEntityDiffXmlType is missing from the compiled ribbon schema.");
        var messages = new List<FormXmlValidationMessage>();
        var copy = new XElement(ribbonDiffXml);
        copy.Validate(diffType, schemaSet, (sender, eventArguments) =>
        {
            var snippet = sender is XElement element ? new XElement(element.Name, element.Attributes()).ToString(SaveOptions.DisableFormatting) : string.Empty;
            messages.Add(new FormXmlValidationMessage(eventArguments.Severity, 0, 0, eventArguments.Message, snippet, 0));
        }, addSchemaInfo: false);
        return messages;
    }
}
