using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using D365Architect.Services.Conversion.Models;

namespace D365Architect.Services.Conversion;

/// <summary>What <see cref="RibbonDiffBuilder.Build"/> produces: the fragments the YAML implies, and what is wrong with it.</summary>
/// <param name="Fragments">Every fragment the YAML implies, in the order built.</param>
/// <param name="Templates">The <c>raw.templates</c> element, when given.</param>
/// <param name="Errors">Every validation error found (REQ-17).</param>
/// <param name="Warnings">Non-blocking notes, such as a shared command being overridden.</param>
internal sealed record RibbonBuildResult(IReadOnlyList<RibbonFragment> Fragments, XElement? Templates, IReadOnlyList<RibbonValidationError> Errors, IReadOnlyList<string> Warnings);

/// <summary>
/// Builds the diff fragments a <see cref="RibbonDefinition"/> implies (<c>docs/ribbon-design.md</c>,
/// "Mapping rules" and "Sequence rules"), validating as it goes (REQ-17). Pure and deterministic:
/// every generated id is derived from a YAML id, and a still-valid live sequence is kept.
///
/// The effective ribbons supply anchors, groups and siblings, and the existence checks. A ribbon
/// with no effective ribbon given (as when <see cref="RibbonDiffReader"/> checks a fragment round-trips)
/// skips those checks and uses the platform's container naming (<c>&lt;group&gt;.Controls</c>,
/// <c>&lt;tab&gt;.Groups</c>, <c>&lt;tab&gt;.Scaling</c>); placements must then be explicit.
/// </summary>
internal sealed partial class RibbonDiffBuilder
{
    private const string DefaultTemplateAlias = "o2";
    private const string DefaultGroupTemplate = "Mscrm.Templates.Flexible2";
    private const string DefaultMaxSize = "LargeMedium";
    private const string ScaleSize = "Popup";
    private const string WebResourcePrefix = "$webresource:";

    private readonly RibbonDefinition definition;
    private readonly IReadOnlyDictionary<string, EffectiveRibbon> effectives;
    private readonly LiveDiffIndex live;
    private readonly List<RibbonFragment> fragments = [];
    private readonly Dictionary<string, RibbonFragment> fragmentsByIdentity = new(StringComparer.Ordinal);
    private readonly List<RibbonValidationError> errors = [];
    private readonly List<string> warnings = [];
    private readonly List<PendingReference> pendingReferences = [];
    private XElement? templates;

    public RibbonDiffBuilder(RibbonDefinition definition, XElement liveDiff, IReadOnlyDictionary<string, EffectiveRibbon> effectives)
    {
        this.definition = definition;
        this.effectives = effectives;
        live = new LiveDiffIndex(liveDiff);
    }

    public RibbonBuildResult Build()
    {
        CheckDuplicateIds();

        var seenRibbons = new HashSet<string>(StringComparer.Ordinal);
        foreach (var location in definition.Ribbons ?? [])
        {
            var path = $"ribbons[{location.Ribbon}]";
            if (!RibbonLocations.Names.Contains(location.Ribbon))
            {
                errors.Add(new(path, $"'{location.Ribbon}' is not a ribbon: use one of {string.Join(", ", RibbonLocations.Names)}."));
                continue;
            }

            if (!seenRibbons.Add(location.Ribbon))
            {
                errors.Add(new(path, $"the {location.Ribbon} ribbon is listed more than once; put all its entries under one entry."));
                continue;
            }

            new RibbonScope(this, location, effectives.GetValueOrDefault(location.Ribbon)).Build();
        }

        foreach (var command in definition.Commands ?? [])
        {
            BuildTopLevelCommand(command);
        }

        BuildTopLevelRules(definition.Rules?.Enable, RuleKind.Enable);
        BuildTopLevelRules(definition.Rules?.Display, RuleKind.Display);
        BuildRaw(definition.Raw);
        ResolvePendingReferences();

        return new RibbonBuildResult(fragments, templates, errors, warnings);
    }

    // ---- Shared ----

    private enum RuleKind
    {
        Enable,
        Display,
    }

    /// <summary>A reference to a command or rule by id, checked once every fragment is built.</summary>
    private sealed record PendingReference(bool IsCommand, string Id, string Path, EffectiveRibbon? Effective, bool HasEffectiveScope);

    private void AddFragment(RibbonDiffSection section, XElement element, string owner, string path)
    {
        var fragment = new RibbonFragment(section, RibbonDiffFragments.KeyOf(element), element, owner, path);
        if (fragmentsByIdentity.TryGetValue(fragment.Identity, out var existing))
        {
            errors.Add(new(path, $"duplicate id: {fragment.Identity} is also defined by {existing.Owner} ({existing.Path})."));
            return;
        }

        fragmentsByIdentity.Add(fragment.Identity, fragment);
        fragments.Add(fragment);
    }

    private void CheckDuplicateIds()
    {
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        void Check(string? id, string path)
        {
            if (string.IsNullOrEmpty(id))
            {
                return;
            }

            if (!seen.TryAdd(id, path))
            {
                errors.Add(new(path, $"duplicate id {id}: it is already used at {seen[id]}."));
            }
        }

        foreach (var location in definition.Ribbons ?? [])
        {
            var path = $"ribbons[{location.Ribbon}]";
            foreach (var group in location.Groups ?? [])
            {
                Check(group.Id, $"{path}.groups[{group.Id}]");
            }

            foreach (var button in location.Buttons ?? [])
            {
                Check(button.Id, $"{path}.buttons[{button.Id}]");
                foreach (var item in button.Items ?? [])
                {
                    Check(item.Id, $"{path}.buttons[{button.Id}].items[{item.Id}]");
                }
            }

            var ownIds = (location.Buttons ?? []).SelectMany(button => (button.Items ?? []).Select(item => item.Id).Prepend(button.Id)).Concat((location.Groups ?? []).Select(group => group.Id)).ToHashSet(StringComparer.Ordinal);
            foreach (var change in (location.Modify ?? []).Where(change => !ownIds.Contains(change.Id)))
            {
                Check(change.Id, $"{path}.modify[{change.Id}]");
            }
        }

        var commandIds = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var command in definition.Commands ?? [])
        {
            if (command.Id is { } id && !commandIds.TryAdd(id, $"commands[{id}]"))
            {
                errors.Add(new($"commands[{id}]", $"duplicate id {id}: the command is listed more than once."));
            }
        }
    }

    // ---- Labels, icons, parameters ----

    private void ApplyLabel(XElement target, string attribute, RibbonLabel? label, string elementId, string path, string owner)
    {
        if (label is null)
        {
            return;
        }

        var labelPath = $"{path}.{LabelKeyOf(attribute)}";
        if (label.Translations is null)
        {
            if (string.IsNullOrEmpty(label.Text))
            {
                errors.Add(new(labelPath, "the label is empty."));
                return;
            }

            target.SetAttributeValue(attribute, label.Text);
            return;
        }

        if (label.Translations.Count == 0)
        {
            errors.Add(new(labelPath, "the label is empty: give at least one language."));
            return;
        }

        var valid = true;
        foreach (var (languageCode, text) in label.Translations)
        {
            if (languageCode <= 0)
            {
                errors.Add(new(labelPath, $"label language code {languageCode} is not a positive integer (use an LCID such as 1033)."));
                valid = false;
            }
            else if (string.IsNullOrEmpty(text))
            {
                errors.Add(new(labelPath, $"the label for language {languageCode} is empty."));
                valid = false;
            }
        }

        if (!valid)
        {
            return;
        }

        var locLabelId = $"{elementId}.{attribute}";
        target.SetAttributeValue(attribute, $"$LocLabels:{locLabelId}");
        AddFragment(
            RibbonDiffSection.LocLabels,
            new XElement(
                "LocLabel",
                new XAttribute("Id", locLabelId),
                new XElement("Titles", label.Translations.OrderBy(entry => entry.Key).Select(entry =>
                    new XElement("Title", new XAttribute("description", entry.Value), new XAttribute("languagecode", entry.Key.ToString(CultureInfo.InvariantCulture)))))),
            owner,
            labelPath);
    }

    private static string LabelKeyOf(string attribute) => attribute switch
    {
        "LabelText" => "label",
        "ToolTipTitle" => "toolTipTitle",
        "ToolTipDescription" => "toolTip",
        "Alt" => "alt",
        "Title" => "title",
        "Description" => "description",
        _ => attribute,
    };

    /// <summary>Adds <c>$webresource:</c> to a web resource name; a prefixed value or a platform path (starting "/") is kept.</summary>
    internal static string WithWebResourcePrefix(string value) =>
        value.StartsWith(WebResourcePrefix, StringComparison.Ordinal) || value.StartsWith('/') ? value : WebResourcePrefix + value;

    /// <summary>The reverse of <see cref="WithWebResourcePrefix"/>, for export.</summary>
    internal static string WithoutWebResourcePrefix(string value) =>
        value.StartsWith(WebResourcePrefix, StringComparison.Ordinal) ? value[WebResourcePrefix.Length..] : value;

    private static void SetIfGiven(XElement target, string attribute, string? value)
    {
        if (value is not null)
        {
            target.SetAttributeValue(attribute, value);
        }
    }

    private IEnumerable<XElement> BuildParameters(IReadOnlyList<RibbonParameter>? parameters, string path)
    {
        var elements = new List<XElement>();
        for (var index = 0; index < (parameters?.Count ?? 0); index++)
        {
            var parameter = parameters![index];
            var parameterPath = $"{path}.parameters[{index}]";
            var kinds = new object?[] { parameter.Crm, parameter.String, parameter.Int, parameter.Bool, parameter.Decimal }.Count(value => value is not null);
            if (kinds != 1)
            {
                errors.Add(new(parameterPath, "a parameter sets exactly one of crm, string, int, bool or decimal."));
                continue;
            }

            if (parameter.Crm is { } crm && !RibbonVocabulary.CrmParameterValues.Contains(crm))
            {
                errors.Add(new(parameterPath, $"'{crm}' is not a CrmParameter value. Use one of {string.Join(", ", RibbonVocabulary.CrmParameterValues)}, or quote it to pass a string."));
                continue;
            }

            elements.Add(parameter switch
            {
                { Crm: { } value } => new XElement("CrmParameter", new XAttribute("Value", value)),
                { String: { } value } => new XElement("StringParameter", new XAttribute("Value", value)),
                { Int: { } value } => new XElement("IntParameter", new XAttribute("Value", value.ToString(CultureInfo.InvariantCulture))),
                { Bool: { } value } => new XElement("BoolParameter", new XAttribute("Value", value ? "true" : "false")),
                _ => new XElement("DecimalParameter", new XAttribute("Value", parameter.Decimal!)),
            });
        }

        return elements;
    }

    // ---- Commands and rules ----

    [GeneratedRegex(@"^[a-zA-Z_$][a-zA-Z_$0-9]*(\.[a-zA-Z_$][a-zA-Z_$0-9]*)*$")]
    private static partial Regex FunctionPattern();

    /// <summary>
    /// Builds (or, for a reference, checks) a command; returns its id, or null when it can't be used. A defined command that the import adds
    /// or changes and that other controls use gets the shared command warning (decision 3), wherever it is defined: top-level, or inline under
    /// <paramref name="ownControlId"/> (a new button, a menu item or a modify), which is left out of the controls the warning lists.
    /// </summary>
    private string? BuildCommand(RibbonCommand command, string? defaultId, string path, string owner, EffectiveRibbon? effective, bool hasEffectiveScope, bool isSubGrid, string? ownControlId)
    {
        if (command.IsReference)
        {
            if (string.IsNullOrEmpty(command.Id))
            {
                errors.Add(new(path, "the command reference is empty."));
                return null;
            }

            pendingReferences.Add(new PendingReference(true, command.Id, path, effective, hasEffectiveScope));
            return command.Id;
        }

        var commandId = command.Id ?? defaultId;
        if (string.IsNullOrEmpty(commandId))
        {
            errors.Add(new(path, "a command in the top-level commands list needs an id."));
            return null;
        }

        var firstFragment = fragments.Count;
        var actions = new XElement("Actions");
        if (command.Function is not null)
        {
            if (!FunctionPattern().IsMatch(command.Function))
            {
                errors.Add(new($"{path}.function", $"function '{command.Function}' is not a JavaScript identifier path (e.g. TnExample.extend)."));
            }

            if (string.IsNullOrEmpty(command.Library))
            {
                errors.Add(new($"{path}.library", $"function '{command.Function}' needs a library (the web resource holding it)."));
            }

            actions.Add(new XElement(
                "JavaScriptFunction",
                new XAttribute("FunctionName", command.Function),
                new XAttribute("Library", WithWebResourcePrefix(command.Library ?? "")),
                BuildParameters(command.Parameters, path)));
        }
        else if (command.Library is not null || command.Parameters is { Count: > 0 })
        {
            errors.Add(new($"{path}.function", "library and parameters need a function to call."));
        }

        var enableRules = BuildRuleList(command.EnableRules, RuleKind.Enable, commandId, $"{path}.enableRules", owner, effective, hasEffectiveScope, isSubGrid);
        var displayRules = BuildRuleList(command.DisplayRules, RuleKind.Display, commandId, $"{path}.displayRules", owner, effective, hasEffectiveScope, isSubGrid);

        AddFragment(
            RibbonDiffSection.CommandDefinitions,
            new XElement(
                "CommandDefinition",
                new XAttribute("Id", commandId),
                new XElement("EnableRules", enableRules.Select(ruleId => new XElement("EnableRule", new XAttribute("Id", ruleId)))),
                new XElement("DisplayRules", displayRules.Select(ruleId => new XElement("DisplayRule", new XAttribute("Id", ruleId)))),
                actions),
            owner,
            path);
        WarnIfASharedCommandChanges(path, commandId, firstFragment, ownControlId);
        return commandId;
    }

    private void AddNoOpCommand(string commandId, string path, string owner) =>
        AddFragment(
            RibbonDiffSection.CommandDefinitions,
            new XElement("CommandDefinition", new XAttribute("Id", commandId), new XElement("EnableRules"), new XElement("DisplayRules"), new XElement("Actions")),
            owner,
            path);

    private List<string> BuildRuleList(IReadOnlyList<RibbonRule>? rules, RuleKind kind, string commandId, string path, string owner, EffectiveRibbon? effective, bool hasEffectiveScope, bool isSubGrid)
    {
        var ruleIds = new List<string>();
        var defined = 0;
        for (var index = 0; index < (rules?.Count ?? 0); index++)
        {
            var rule = rules![index];
            var rulePath = $"{path}[{index}]";
            if (rule.Ref is not null && CountKinds(rule) == 1 && rule.Id is null)
            {
                pendingReferences.Add(new PendingReference(false, rule.Ref, rulePath, effective, hasEffectiveScope));
                ruleIds.Add(rule.Ref);
                continue;
            }

            defined++;
            var ruleId = BuildRule(rule, kind, rule.Id ?? $"{commandId}.{kind}Rule.{defined}", rulePath, owner, isSubGrid, commandId);
            if (ruleId is not null)
            {
                ruleIds.Add(ruleId);
            }
        }

        return ruleIds;
    }

    private static int CountKinds(RibbonRule rule) =>
        (rule.Ref is null ? 0 : 1) + (rule.Or is null ? 0 : 1) + (rule.Xml is null ? 0 : 1) + (ConditionCount(rule) > 0 ? 1 : 0);

    private static int ConditionCount(RibbonRuleCondition condition) =>
        new object?[]
        {
            condition.FormState, condition.FormType, condition.ClientType, condition.CommandClientType, condition.Entity, condition.EntityPrivilege,
            condition.RecordPrivilege, condition.MiscellaneousPrivilege, condition.SelectionCount, condition.Value, condition.Custom, condition.OrganizationSetting,
        }.Count(value => value is not null);

    /// <summary>
    /// Builds one defined rule (not a ref) under <paramref name="ruleId"/>; returns the id it is defined under, or null. A rule that the import
    /// adds or changes and that commands in the effective ribbons use gets the shared rule warning (decision 3), wherever it is defined: top-level,
    /// or inline in <paramref name="ownCommandId"/>, which is left out of the commands the warning lists.
    /// </summary>
    private string? BuildRule(RibbonRule rule, RuleKind kind, string ruleId, string path, string owner, bool isSubGrid, string? ownCommandId)
    {
        var firstFragment = fragments.Count;
        var builtId = BuildRuleFragment(rule, kind, ruleId, path, owner, isSubGrid);
        if (builtId is not null)
        {
            WarnIfASharedRuleChanges(path, builtId, kind, firstFragment, ownCommandId);
        }

        return builtId;
    }

    private string? BuildRuleFragment(RibbonRule rule, RuleKind kind, string ruleId, string path, string owner, bool isSubGrid)
    {
        var elementName = kind == RuleKind.Enable ? "EnableRule" : "DisplayRule";
        if (CountKinds(rule) != 1 || ConditionCount(rule) > 1 || rule.Ref is not null)
        {
            errors.Add(new(path, "a rule sets exactly one of ref, one condition, or, or xml."));
            return null;
        }

        if (rule.Xml is not null)
        {
            if (ParseXml(rule.Xml, path, elementName) is not { } raw)
            {
                return null;
            }

            var rawId = (string?)raw.Attribute("Id");
            if (string.IsNullOrEmpty(rawId))
            {
                errors.Add(new(path, $"the <{elementName}> in xml needs an Id."));
                return null;
            }

            if (rule.Id is not null && rule.Id != rawId)
            {
                errors.Add(new(path, $"id {rule.Id} differs from the xml's own Id {rawId}."));
                return null;
            }

            AddFragment(kind == RuleKind.Enable ? RibbonDiffSection.EnableRules : RibbonDiffSection.DisplayRules, raw, owner, path);
            return rawId;
        }

        XElement? body;
        if (rule.Or is not null)
        {
            if (rule.Or.Count < 2)
            {
                errors.Add(new($"{path}.or", "or needs at least two conditions (a single condition doesn't need or)."));
                return null;
            }

            var alternatives = new List<XElement>();
            for (var index = 0; index < rule.Or.Count; index++)
            {
                var alternative = rule.Or[index];
                if (alternative is RibbonRule { Or: not null })
                {
                    errors.Add(new($"{path}.or[{index}]", "or can't be nested inside or."));
                    return null;
                }

                if (BuildCondition(alternative, kind, $"{path}.or[{index}]", isSubGrid) is { } condition)
                {
                    alternatives.Add(new XElement("Or", condition));
                }
            }

            if (alternatives.Count != rule.Or.Count)
            {
                return null;
            }

            body = new XElement("OrRule", alternatives);
        }
        else
        {
            body = BuildCondition(rule, kind, path, isSubGrid);
        }

        if (body is null)
        {
            return null;
        }

        AddFragment(kind == RuleKind.Enable ? RibbonDiffSection.EnableRules : RibbonDiffSection.DisplayRules, new XElement(elementName, new XAttribute("Id", ruleId), body), owner, path);
        return ruleId;
    }

    private XElement? BuildCondition(RibbonRuleCondition condition, RuleKind kind, string path, bool isSubGrid)
    {
        if (ConditionCount(condition) != 1)
        {
            errors.Add(new(path, "a condition sets exactly one rule kind (formState, selectionCount, value, ...)."));
            return null;
        }

        var listName = kind == RuleKind.Enable ? "an enable" : "a display";
        bool Allowed(string key, bool enable, bool display)
        {
            if ((kind == RuleKind.Enable && enable) || (kind == RuleKind.Display && display))
            {
                return true;
            }

            errors.Add(new(path, $"{key} is not allowed in {listName} rule; it belongs in {(enable ? "enableRules" : "displayRules")}."));
            return false;
        }

        XElement? element = condition switch
        {
            { FormState: { } state } => new XElement("FormStateRule", new XAttribute("State", state)),
            { FormType: { } type } => Allowed("formType", false, true) ? new XElement("FormTypeRule", new XAttribute("Type", type)) : null,
            { ClientType: { } type } => new XElement("CrmClientTypeRule", new XAttribute("Type", type)),
            { CommandClientType: { } type } => new XElement("CommandClientTypeRule", new XAttribute("Type", type)),
            { Entity: { } entity } => new XElement("EntityRule", OptionalAttribute("EntityName", entity.Name), OptionalAttribute("AppliesTo", entity.AppliesTo), OptionalAttribute("Context", entity.Context)),
            { EntityPrivilege: { } privilege } => Allowed("entityPrivilege", false, true)
                ? new XElement("EntityPrivilegeRule", new XAttribute("PrivilegeType", privilege.Privilege), new XAttribute("PrivilegeDepth", privilege.Depth), OptionalAttribute("EntityName", privilege.Entity), OptionalAttribute("AppliesTo", privilege.AppliesTo))
                : null,
            { RecordPrivilege: { } privilege } => Allowed("recordPrivilege", true, false)
                ? new XElement("RecordPrivilegeRule", new XAttribute("PrivilegeType", privilege.Privilege), OptionalAttribute("AppliesTo", privilege.AppliesTo))
                : null,
            { MiscellaneousPrivilege: { } privilege } => Allowed("miscellaneousPrivilege", false, true)
                ? new XElement("MiscellaneousPrivilegeRule", new XAttribute("PrivilegeName", privilege.Name), OptionalAttribute("PrivilegeDepth", privilege.Depth))
                : null,
            { SelectionCount: { } count } => Allowed("selectionCount", true, false)
                ? new XElement("SelectionCountRule", OptionalAttribute("Minimum", count.Min?.ToString(CultureInfo.InvariantCulture)), OptionalAttribute("Maximum", count.Max?.ToString(CultureInfo.InvariantCulture)), OptionalAttribute("AppliesTo", count.AppliesTo))
                : null,
            { Value: { } value } => new XElement("ValueRule", new XAttribute("Field", value.Field), new XAttribute("Value", value.Value)),
            { Custom: { } custom } => Allowed("custom", true, false) ? BuildCustomRule(custom, path) : null,
            { OrganizationSetting: { } setting } => Allowed("organizationSetting", false, true) ? new XElement("OrganizationSettingRule", new XAttribute("Setting", setting)) : null,
            _ => null,
        };

        if (element is null)
        {
            return null;
        }

        if (condition.Value is not null && kind == RuleKind.Display && isSubGrid)
        {
            warnings.Add($"{path}: a value rule in a subGrid display rule doesn't work for updated subgrids (Microsoft Learn, define-ribbon-display-rules).");
        }

        SetIfGiven(element, "Default", condition.Default is { } fallback ? (fallback ? "true" : "false") : null);
        SetIfGiven(element, "InvertResult", condition.Invert is { } invert ? (invert ? "true" : "false") : null);
        return element;
    }

    private XElement BuildCustomRule(RibbonCustomCondition custom, string path)
    {
        if (!FunctionPattern().IsMatch(custom.Function))
        {
            errors.Add(new($"{path}.custom.function", $"function '{custom.Function}' is not a JavaScript identifier path."));
        }

        return new XElement(
            "CustomRule",
            new XAttribute("FunctionName", custom.Function),
            new XAttribute("Library", WithWebResourcePrefix(custom.Library)),
            BuildParameters(custom.Parameters, $"{path}.custom"));
    }

    private static XAttribute? OptionalAttribute(string name, string? value) => value is null ? null : new XAttribute(name, value);

    private void BuildTopLevelCommand(RibbonCommand command)
    {
        var path = $"commands[{command.Id}]";
        if (command.IsReference)
        {
            errors.Add(new(path, "a top-level command must be a mapping with an id, not a plain string."));
            return;
        }

        var hasEffectiveScope = effectives.Count > 0;
        BuildCommand(command, null, path, $"command {command.Id}", null, hasEffectiveScope, isSubGrid: false, ownControlId: null);
    }

    /// <summary>Whether any fragment built since <paramref name="firstFragment"/> is new or differs from the live diff's fragment with its identity.</summary>
    private bool ChangesTheLiveDiff(int firstFragment) =>
        fragments.Skip(firstFragment).Any(fragment => !live.HasEquivalentOf(fragment));

    /// <summary>
    /// Decision 3: warns when the fragments built since <paramref name="firstFragment"/> (a command and its inline rules) add or change
    /// <paramref name="commandId"/> and other controls in the effective ribbons use it. Re-importing it unchanged is no change, so no warning.
    /// </summary>
    private void WarnIfASharedCommandChanges(string path, string commandId, int firstFragment, string? ownControlId)
    {
        if (!ChangesTheLiveDiff(firstFragment))
        {
            return;
        }

        var users = ControlsUsing([commandId], ownControlId);
        if (users.Count > 0)
        {
            warnings.Add($"{path} overrides the existing command {commandId}, which these controls also use: {string.Join(", ", users)}.");
        }
    }

    /// <summary>Decision 3, as for a command: warns when the import adds or changes a rule that commands in the effective ribbons use, naming the controls that use those commands.</summary>
    private void WarnIfASharedRuleChanges(string path, string ruleId, RuleKind kind, int firstFragment, string? ownCommandId)
    {
        if (!ChangesTheLiveDiff(firstFragment))
        {
            return;
        }

        var referenceName = kind == RuleKind.Enable ? "EnableRule" : "DisplayRule";
        var commands = effectives.Values
            .Where(effective => (kind == RuleKind.Enable ? effective.EnableRuleIds : effective.DisplayRuleIds).Contains(ruleId))
            .SelectMany(effective => effective.Source.Descendants("CommandDefinition")
                .Where(command => command.Descendants(referenceName).Any(reference => (string?)reference.Attribute("Id") == ruleId))
                .Select(command => (string?)command.Attribute("Id")))
            .OfType<string>()
            .Where(commandId => commandId != ownCommandId)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (commands.Count == 0)
        {
            return;
        }

        var controls = ControlsUsing(commands, ownControlId: null);
        warnings.Add(controls.Count > 0
            ? $"{path} overrides the existing rule {ruleId}, which these controls also use (through commands {string.Join(", ", commands)}): {string.Join(", ", controls)}."
            : $"{path} overrides the existing rule {ruleId}, which these commands also use (no control in the effective ribbons uses them): {string.Join(", ", commands)}.");
    }

    /// <summary>
    /// Every control in the effective ribbons whose command is one of <paramref name="commandIds"/>, as "id (ribbon)", ribbons in their usual
    /// order, apart from <paramref name="ownControlId"/> (the control an inline command belongs to).
    /// </summary>
    private List<string> ControlsUsing(IReadOnlyCollection<string> commandIds, string? ownControlId) =>
        effectives
            .OrderBy(entry => RibbonLocations.Names.ToList().IndexOf(entry.Key))
            .SelectMany(entry => commandIds
                .Where(entry.Value.CommandIds.Contains)
                .SelectMany(commandId => entry.Value.ControlsUsingCommand(commandId))
                .Where(control => control.Id != ownControlId)
                .Select(control => $"{control.Id} ({entry.Key})"))
            .Distinct(StringComparer.Ordinal)
            .ToList();

    private void BuildTopLevelRules(IReadOnlyList<RibbonRule>? rules, RuleKind kind)
    {
        var listName = kind == RuleKind.Enable ? "enable" : "display";
        foreach (var rule in rules ?? [])
        {
            var path = $"rules.{listName}[{rule.Id}]";
            if (rule.Ref is not null)
            {
                errors.Add(new(path, "a top-level rule defines a rule; ref belongs under a command."));
                continue;
            }

            if (rule.Id is null && rule.Xml is null)
            {
                errors.Add(new(path, "a top-level rule needs an id."));
                continue;
            }

            BuildRule(rule, kind, rule.Id ?? "", path, $"rule {rule.Id}", isSubGrid: false, ownCommandId: null);
        }
    }

    private void ResolvePendingReferences()
    {
        foreach (var reference in pendingReferences)
        {
            var definedHere = reference.IsCommand
                ? fragmentsByIdentity.ContainsKey($"CommandDefinition:{reference.Id}") || live.CommandIds.Contains(reference.Id)
                : fragmentsByIdentity.ContainsKey($"EnableRule:{reference.Id}") || fragmentsByIdentity.ContainsKey($"DisplayRule:{reference.Id}") || live.RuleIds.Contains(reference.Id);
            if (definedHere)
            {
                continue;
            }

            var inEffective = reference.IsCommand
                ? InEffective(reference, effective => effective.CommandIds.Contains(reference.Id))
                : InEffective(reference, effective => effective.EnableRuleIds.Contains(reference.Id) || effective.DisplayRuleIds.Contains(reference.Id));
            if (inEffective is false)
            {
                errors.Add(new(reference.Path, $"{(reference.IsCommand ? "command" : "rule")} {reference.Id} not found: it is not defined in this file, the table's diff or the effective ribbon."));
            }
        }
    }

    /// <summary>
    /// Whether the effective ribbon(s) in scope have the id; null (no verdict) when there is no
    /// effective ribbon to check against, as for <see cref="RibbonDiffReader"/>'s round-trip check.
    /// </summary>
    private bool? InEffective(PendingReference reference, Func<EffectiveRibbon, bool> test)
    {
        if (reference.Effective is { } effective)
        {
            return test(effective);
        }

        if (!reference.HasEffectiveScope)
        {
            return null;
        }

        return effectives.Values.Any(test);
    }

    // ---- Raw ----

    private void BuildRaw(RibbonRawCustomizations? raw)
    {
        if (raw is null)
        {
            return;
        }

        void Add(IReadOnlyList<string>? entries, string key, params string[] rootNames)
        {
            for (var index = 0; index < (entries?.Count ?? 0); index++)
            {
                var path = $"raw.{key}[{index}]";
                if (ParseXml(entries![index], path, rootNames) is { } element)
                {
                    AddFragment(RibbonDiffFragments.SectionFor(element.Name.LocalName)!.Value, element, path, path);
                }
            }
        }

        Add(raw.CustomActions, "customActions", "CustomAction", "HideCustomAction");
        Add(raw.Commands, "commands", "CommandDefinition");
        Add(raw.TabDisplayRules, "tabDisplayRules", "TabDisplayRule");
        Add(raw.DisplayRules, "displayRules", "DisplayRule");
        Add(raw.EnableRules, "enableRules", "EnableRule");
        Add(raw.LocLabels, "locLabels", "LocLabel");
        if (raw.Templates is not null)
        {
            templates = ParseXml(raw.Templates, "raw.templates", "Templates");
        }
    }

    private XElement? ParseXml(string xml, string path, params string[] rootNames)
    {
        XElement element;
        try
        {
            element = XElement.Parse(xml);
        }
        catch (XmlException exception)
        {
            errors.Add(new(path, $"the XML is not well-formed: {exception.Message}"));
            return null;
        }

        if (!rootNames.Contains(element.Name.LocalName))
        {
            errors.Add(new(path, $"expected a <{string.Join("> or <", rootNames)}> element, found <{element.Name.LocalName}>."));
            return null;
        }

        return element;
    }

    /// <summary>A deep copy without the effective ribbon's <c>SolutionUniqueName</c> attributes, which the diff schema doesn't have.</summary>
    private static XElement StripForDiff(XElement element)
    {
        var copy = new XElement(element);
        foreach (var descendant in copy.DescendantsAndSelf())
        {
            descendant.Attribute("SolutionUniqueName")?.Remove();
        }

        return copy;
    }

    private static int? SequenceAttribute(XElement? element) =>
        int.TryParse((string?)element?.Attribute("Sequence"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var sequence) ? sequence : null;

    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);

    // ---- The live diff, indexed ----

    private sealed class LiveDiffIndex
    {
        public LiveDiffIndex(XElement diff)
        {
            var customActions = diff.Element("CustomActions")?.Elements().ToList() ?? [];
            foreach (var hide in customActions.Where(action => action.Name.LocalName == "HideCustomAction"))
            {
                HiddenIds.Add((string?)hide.Attribute("Location") ?? "");
            }

            foreach (var action in customActions.Where(action => action.Name.LocalName == "CustomAction"))
            {
                var payload = RibbonDiffFragments.PayloadOf(action);
                if (payload is null)
                {
                    continue;
                }

                foreach (var id in payload.DescendantsAndSelf().Select(element => (string?)element.Attribute("Id")).OfType<string>())
                {
                    DefinedIds.Add(id);
                }

                var location = (string?)action.Attribute("Location") ?? "";
                if (!location.EndsWith(RibbonDiffFragments.ChildrenSuffix, StringComparison.Ordinal))
                {
                    Overrides[location] = payload;
                    continue;
                }

                if (payload.Name.LocalName is "MaxSize" or "Scale")
                {
                    var groupId = (string?)payload.Attribute("GroupId") ?? "";
                    (payload.Name.LocalName == "MaxSize" ? MaxSizeSequences : ScaleSequences)[groupId] = SequenceAttribute(payload);
                    continue;
                }

                if ((string?)payload.Attribute("Id") is { } payloadId)
                {
                    Added[payloadId] = payload;
                    AddedLocations[payloadId] = location;
                }
            }

            CommandIds = (diff.Element("CommandDefinitions")?.Elements() ?? []).Select(command => (string?)command.Attribute("Id")).OfType<string>().ToHashSet(StringComparer.Ordinal);
            RuleIds = (diff.Element("RuleDefinitions")?.Elements().SelectMany(section => section.Elements()) ?? []).Select(rule => (string?)rule.Attribute("Id")).OfType<string>().ToHashSet(StringComparer.Ordinal);
            fragmentsByIdentity = RibbonDiffFragments.Read(diff).ToLookup(fragment => fragment.Identity, StringComparer.Ordinal);
        }

        private readonly ILookup<string, RibbonFragment> fragmentsByIdentity;

        /// <summary>Whether the live diff holds a fragment with <paramref name="fragment"/>'s identity that is equivalent to it.</summary>
        public bool HasEquivalentOf(RibbonFragment fragment) =>
            fragmentsByIdentity[fragment.Identity].Any(liveFragment => RibbonDiffFragments.AreEquivalent(liveFragment.Element, fragment.Element));

        /// <summary>
        /// Whether the live diff hides this id without moving it (a hide and no same-id copy in a group). Such a control is
        /// absent from <c>RetrieveEntityRibbon</c> (live), so it can't be an anchor or a <c>modify</c> target.
        /// </summary>
        public bool HidesWithoutMoving(string id) => HiddenIds.Contains(id) && !AddedLocations.ContainsKey(id);

        public HashSet<string> HiddenIds { get; } = new(StringComparer.Ordinal);

        /// <summary>Every id inside a live CustomAction's payload: what this table's own diff already defines.</summary>
        public HashSet<string> DefinedIds { get; } = new(StringComparer.Ordinal);

        /// <summary>In-place overrides by the id they replace.</summary>
        public Dictionary<string, XElement> Overrides { get; } = new(StringComparer.Ordinal);

        /// <summary>Elements added at a "._children" location (new controls and groups, moved copies) by their id.</summary>
        public Dictionary<string, XElement> Added { get; } = new(StringComparer.Ordinal);

        /// <summary>The Location of each element in <see cref="Added"/>.</summary>
        public Dictionary<string, string> AddedLocations { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, int?> MaxSizeSequences { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, int?> ScaleSequences { get; } = new(StringComparer.Ordinal);

        public IReadOnlySet<string> CommandIds { get; }

        public IReadOnlySet<string> RuleIds { get; }

        /// <summary>
        /// The live diff's own copy of an element, the base a <c>modify</c> changes: for a move, the copy the live diff added
        /// (a move) first, else its in-place override; for an override, the other way round. A diff can hold both (an override of
        /// E and a moved copy of E), and each is changed from its own previous version.
        /// </summary>
        public XElement? CopyOf(string id, bool isMove) =>
            isMove
                ? Added.GetValueOrDefault(id) ?? Overrides.GetValueOrDefault(id)
                : Overrides.GetValueOrDefault(id) ?? Added.GetValueOrDefault(id);
    }
}
