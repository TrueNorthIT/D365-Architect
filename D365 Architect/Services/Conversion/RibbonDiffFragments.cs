using System.Xml.Linq;

namespace D365Architect.Services.Conversion;

/// <summary>The section of a <c>&lt;RibbonDiffXml&gt;</c> a fragment belongs to, in schema order.</summary>
internal enum RibbonDiffSection
{
    CustomActions,
    Templates,
    CommandDefinitions,
    TabDisplayRules,
    DisplayRules,
    EnableRules,
    LocLabels,
}

/// <summary>
/// One top-level element of a diff section (a CustomAction, a CommandDefinition, a rule...),
/// with its merge key (<c>docs/ribbon-design.md</c>, "Merge algorithm" step 2).
/// </summary>
/// <param name="Section">The diff section it belongs in.</param>
/// <param name="Key">Its merge key (<see cref="RibbonDiffFragments.KeyOf"/>).</param>
/// <param name="Element">The fragment itself.</param>
/// <param name="Owner">The YAML entry it was built from, e.g. "button tn.tn_example.Form.Extend (form)"; null for a live fragment.</param>
/// <param name="Path">Where it comes from, for error messages: a YAML path, or "live diff" for a live fragment.</param>
internal sealed record RibbonFragment(RibbonDiffSection Section, string Key, XElement Element, string? Owner, string Path)
{
    /// <summary>What makes two fragments the same fragment (<see cref="RibbonDiffFragments.IdentityOf"/>).</summary>
    public string Identity { get; } = RibbonDiffFragments.IdentityOf(Element);
}

/// <summary>Keys, equivalence, references and the sorted layout of ribbon diff fragments. Pure.</summary>
internal static class RibbonDiffFragments
{
    public const string ChildrenSuffix = "._children";

    /// <summary>The section an element of this name belongs in, or null for an element no section takes.</summary>
    public static RibbonDiffSection? SectionFor(string elementName) => elementName switch
    {
        "CustomAction" or "HideCustomAction" => RibbonDiffSection.CustomActions,
        "CommandDefinition" => RibbonDiffSection.CommandDefinitions,
        "TabDisplayRule" => RibbonDiffSection.TabDisplayRules,
        "DisplayRule" => RibbonDiffSection.DisplayRules,
        "EnableRule" => RibbonDiffSection.EnableRules,
        "LocLabel" => RibbonDiffSection.LocLabels,
        _ => null,
    };

    /// <summary>
    /// The merge key: a CustomAction by its inner control, group or tab id (by its
    /// <c>Location</c> for an in-place override, by <c>GroupId</c> for a MaxSize or Scale),
    /// a hide by its <c>Location</c>, a TabDisplayRule by <c>TabCommand</c>, anything else by <c>Id</c>.
    /// </summary>
    public static string KeyOf(XElement fragment)
    {
        switch (fragment.Name.LocalName)
        {
            case "HideCustomAction":
                return $"HideCustomAction:{(string?)fragment.Attribute("Location")}";
            case "CustomAction":
                var location = (string?)fragment.Attribute("Location") ?? "";
                if (!location.EndsWith(ChildrenSuffix, StringComparison.Ordinal))
                {
                    return $"CustomAction:{location}";
                }

                var payload = PayloadOf(fragment);
                if (payload is { Name.LocalName: "MaxSize" or "Scale" })
                {
                    return $"{payload.Name.LocalName}:{(string?)payload.Attribute("GroupId")}";
                }

                return $"CustomAction:{(string?)payload?.Attribute("Id") ?? (string?)fragment.Attribute("Id")}";
            case "TabDisplayRule":
                return $"TabDisplayRule:{(string?)fragment.Attribute("TabCommand")}";
            default:
                return $"{fragment.Name.LocalName}:{(string?)fragment.Attribute("Id")}";
        }
    }

    /// <summary>Whether a fragment is a CustomAction that replaces the element at its <c>Location</c> in place, rather than adding to a "._children" container.</summary>
    public static bool IsInPlaceOverride(XElement fragment) =>
        fragment.Name.LocalName == "CustomAction" && !((string?)fragment.Attribute("Location") ?? "").EndsWith(ChildrenSuffix, StringComparison.Ordinal);

    /// <summary>
    /// What makes two fragments the same fragment: the key, plus whether a CustomAction overrides in place. An in-place
    /// override of E and a copy of E added to a group (a move) share the key <c>CustomAction:E</c>, because both are about E,
    /// but they are different fragments and a diff can hold both. Two fragments with one identity are duplicates. The builder,
    /// the reader and the merge all compare fragments by identity.
    /// </summary>
    public static string IdentityOf(XElement fragment) => IsInPlaceOverride(fragment) ? $"{KeyOf(fragment)} (in place)" : KeyOf(fragment);

    /// <summary>The one element a CustomAction's <c>CommandUIDefinition</c> holds.</summary>
    public static XElement? PayloadOf(XElement customAction) => customAction.Element("CommandUIDefinition")?.Elements().FirstOrDefault();

    /// <summary>Every fragment of a diff, in document order.</summary>
    public static IReadOnlyList<RibbonFragment> Read(XElement diff)
    {
        var fragments = new List<RibbonFragment>();
        void Add(RibbonDiffSection section, IEnumerable<XElement>? elements)
        {
            foreach (var element in elements ?? [])
            {
                fragments.Add(new RibbonFragment(section, KeyOf(element), element, null, "live diff"));
            }
        }

        var rules = diff.Element("RuleDefinitions");
        Add(RibbonDiffSection.CustomActions, diff.Element("CustomActions")?.Elements());
        Add(RibbonDiffSection.CommandDefinitions, diff.Element("CommandDefinitions")?.Elements());
        Add(RibbonDiffSection.TabDisplayRules, rules?.Element("TabDisplayRules")?.Elements());
        Add(RibbonDiffSection.DisplayRules, rules?.Element("DisplayRules")?.Elements());
        Add(RibbonDiffSection.EnableRules, rules?.Element("EnableRules")?.Elements());
        Add(RibbonDiffSection.LocLabels, diff.Element("LocLabels")?.Elements());
        return fragments;
    }

    /// <summary>
    /// Whether two fragments mean the same: whitespace-normalised and with attributes compared
    /// as a set (Dataverse keeps attribute order, but order never changes meaning). Two hides of
    /// the same element are always equivalent: a live <c>HideCustomAction</c> is kept as it is.
    /// </summary>
    public static bool AreEquivalent(XElement left, XElement right)
    {
        if (left.Name.LocalName == "HideCustomAction" && right.Name.LocalName == "HideCustomAction")
        {
            return KeyOf(left) == KeyOf(right);
        }

        return XNode.DeepEquals(Canonical(left), Canonical(right));
    }

    /// <summary>Whitespace stripped, attributes sorted by name, empty elements written as &lt;x/&gt;.</summary>
    public static XElement Canonical(XElement element) => new(
        element.Name,
        element.Attributes().Where(attribute => !attribute.IsNamespaceDeclaration).OrderBy(attribute => attribute.Name.ToString(), StringComparer.Ordinal).Select(attribute => new XAttribute(attribute)),
        element.HasElements
            ? element.Elements().Select(Canonical)
            : element.Value.Trim().Length > 0 ? element.Value.Trim() : null);

    /// <summary>The id a section is sorted by: <c>Id</c>, a hide's <c>HideActionId</c>, a TabDisplayRule's <c>TabCommand</c>.</summary>
    public static string SortIdOf(XElement fragment) =>
        (string?)fragment.Attribute("Id") ?? (string?)fragment.Attribute("HideActionId") ?? (string?)fragment.Attribute("TabCommand") ?? "";

    /// <summary>
    /// A whole diff from fragments, every section present in schema order and each sorted by
    /// id (ordinal), the way Dataverse stores it.
    /// </summary>
    public static XElement Assemble(IEnumerable<(RibbonDiffSection Section, XElement Element)> fragments, XElement? templates)
    {
        var bySection = fragments.ToLookup(fragment => fragment.Section, fragment => fragment.Element);
        IEnumerable<XElement> Sorted(RibbonDiffSection section) =>
            bySection[section].OrderBy(SortIdOf, StringComparer.Ordinal).Select(element => new XElement(element));

        return new XElement(
            "RibbonDiffXml",
            new XElement("CustomActions", Sorted(RibbonDiffSection.CustomActions)),
            templates is null ? new XElement("Templates", RibbonSolutionPackage.EmptyRibbonTemplates()) : new XElement(templates),
            new XElement("CommandDefinitions", Sorted(RibbonDiffSection.CommandDefinitions)),
            new XElement(
                "RuleDefinitions",
                new XElement("TabDisplayRules", Sorted(RibbonDiffSection.TabDisplayRules)),
                new XElement("DisplayRules", Sorted(RibbonDiffSection.DisplayRules)),
                new XElement("EnableRules", Sorted(RibbonDiffSection.EnableRules))),
            new XElement("LocLabels", Sorted(RibbonDiffSection.LocLabels)));
    }

    /// <summary>Whether a <c>&lt;Templates&gt;</c> element is the default empty one.</summary>
    public static bool IsDefaultTemplates(XElement? templates) =>
        templates is null || AreEquivalent(templates, new XElement("Templates", RibbonSolutionPackage.EmptyRibbonTemplates()));

    /// <summary>
    /// The ids a fragment depends on: every <c>Command</c>, the rules a CommandDefinition lists,
    /// every <c>$LocLabels:</c> token, and a CustomAction's <c>Location</c> target (the container
    /// for "._children", else the element it overrides).
    /// </summary>
    public static IReadOnlySet<string> ReferencesOf(XElement fragment)
    {
        var references = new HashSet<string>(StringComparer.Ordinal);
        foreach (var element in fragment.DescendantsAndSelf())
        {
            foreach (var attribute in element.Attributes())
            {
                if (attribute.Name.LocalName == "Command")
                {
                    references.Add(attribute.Value);
                }
                else if (attribute.Value.StartsWith("$LocLabels:", StringComparison.Ordinal))
                {
                    references.Add(attribute.Value["$LocLabels:".Length..]);
                }
            }
        }

        if (fragment.Name.LocalName == "CommandDefinition")
        {
            foreach (var rule in (fragment.Element("EnableRules")?.Elements("EnableRule") ?? []).Concat(fragment.Element("DisplayRules")?.Elements("DisplayRule") ?? []))
            {
                if ((string?)rule.Attribute("Id") is { } ruleId)
                {
                    references.Add(ruleId);
                }
            }
        }

        if (fragment.Name.LocalName == "CustomAction" && (string?)fragment.Attribute("Location") is { } location)
        {
            references.Add(location.EndsWith(ChildrenSuffix, StringComparison.Ordinal) ? location[..^ChildrenSuffix.Length] : location);
        }

        return references;
    }

    /// <summary>The ids a fragment defines: its own <c>Id</c> and every <c>Id</c> inside a CustomAction's payload.</summary>
    public static IEnumerable<string> DefinedIdsOf(XElement fragment) =>
        fragment.Name.LocalName == "CustomAction"
            ? (PayloadOf(fragment)?.DescendantsAndSelf() ?? []).Select(element => (string?)element.Attribute("Id")).OfType<string>()
            : (string?)fragment.Attribute("Id") is { } id ? [id] : [];
}
