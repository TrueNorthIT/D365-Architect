using System.Globalization;
using System.Xml.Linq;
using D365Architect.Services.Conversion.Models;

namespace D365Architect.Services.Conversion;

/// <summary>
/// The export behind <see cref="RibbonDiffReader"/> (<c>docs/ribbon-design.md</c>, "Export"): each live fragment becomes structured
/// YAML only when building that YAML alone gives back exactly the fragments it came from (decision 5); everything else is
/// kept verbatim under <c>raw</c>. Placement is written as group + sequence, never before/after.
/// </summary>
internal sealed class RibbonDiffReading
{
    private const string LocLabelsPrefix = "$LocLabels:";

    private readonly string table;
    private readonly XElement diff;
    private readonly IReadOnlyList<RibbonFragment> fragments;
    private readonly ILookup<string, RibbonFragment> fragmentsByIdentity;

    /// <summary>
    /// The live fragments a structured entry already stands for, by reference as in the merge: a diff can hold two fragments
    /// with one identity, and each must be claimed (or left for <c>raw</c>) on its own.
    /// </summary>
    private readonly HashSet<RibbonFragment> claimed = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, RibbonEntries> ribbons = new(StringComparer.Ordinal);

    public RibbonDiffReading(string table, XElement diff, IReadOnlyDictionary<string, EffectiveRibbon> effectiveRibbons)
    {
        this.table = table;
        this.diff = diff;
        fragments = RibbonDiffFragments.Read(diff);
        fragmentsByIdentity = fragments.ToLookup(fragment => fragment.Identity, StringComparer.Ordinal);

        // A group this diff adds is in the effective ribbons too, but another environment has it only if the file adds it: as a
        // structured group (added to the map once claimed), not one kept in raw, which the import can't place into.
        var idsThisDiffAdds = fragments
            .Where(fragment => fragment.Element.Name.LocalName == "CustomAction" && !RibbonDiffFragments.IsInPlaceOverride(fragment.Element))
            .SelectMany(fragment => RibbonDiffFragments.DefinedIdsOf(fragment.Element))
            .ToHashSet(StringComparer.Ordinal);
        foreach (var group in effectiveRibbons.Values.SelectMany(effective => effective.Tabs).SelectMany(tab => tab.Groups))
        {
            if (group.ControlsId is { } controlsId && !idsThisDiffAdds.Contains(group.Id))
            {
                groupIdsByControlsId.TryAdd(controlsId, group.Id);
            }
        }
    }

    /// <summary>
    /// The groups a control can be exported into with <c>group:</c>, by the id of their <c>Controls</c>: every group of the table's effective
    /// ribbons that this diff doesn't add, and every group this diff adds that is exported as a structured entry.
    /// </summary>
    private readonly Dictionary<string, string> groupIdsByControlsId = new(StringComparer.Ordinal);

    /// <summary>The first live fragment with this identity that no entry has claimed yet, or null.</summary>
    private RibbonFragment? Unclaimed(string identity) => fragmentsByIdentity[identity].FirstOrDefault(fragment => !claimed.Contains(fragment));

    private sealed class RibbonEntries
    {
        public List<RibbonGroup> Groups { get; } = [];

        public List<RibbonButton> Buttons { get; } = [];

        public List<string> Hide { get; } = [];

        public List<RibbonElementChange> Modify { get; } = [];
    }

    public RibbonDefinition Read()
    {
        var hiddenIds = fragments.Where(fragment => fragment.Element.Name.LocalName == "HideCustomAction")
            .Select(fragment => (string?)fragment.Element.Attribute("Location") ?? "")
            .ToHashSet(StringComparer.Ordinal);

        // Added groups first, so a control added to one knows whether the group is exported as a structured entry. Then the other added
        // elements (new controls and moved copies) before in-place overrides, so what is exported doesn't depend on the order the diff lists
        // them in: a modify read from an override of a control the diff also moves would build the move (a modify edits the move when both
        // are live) and claim it, and the move would then be lost from the export.
        var customActions = fragments.Where(fragment => fragment.Element.Name.LocalName == "CustomAction").ToList();
        var added = customActions.Where(fragment => !RibbonDiffFragments.IsInPlaceOverride(fragment.Element)).ToList();
        foreach (var fragment in added.Where(AddsAGroup)
                     .Concat(added.Where(fragment => !AddsAGroup(fragment)))
                     .Concat(customActions.Where(fragment => RibbonDiffFragments.IsInPlaceOverride(fragment.Element))))
        {
            ReadCustomAction(fragment, hiddenIds);
        }

        foreach (var fragment in fragments.Where(fragment => fragment.Element.Name.LocalName == "HideCustomAction" && !claimed.Contains(fragment)))
        {
            var hiddenId = (string?)fragment.Element.Attribute("Location") ?? "";
            if (RibbonLocations.OfPlatformId(hiddenId) is { } ribbon)
            {
                TryClaim(ribbon, new RibbonLocationDefinition { Ribbon = ribbon, Hide = [hiddenId] }, entries => entries.Hide.Add(hiddenId));
            }
        }

        var commands = new List<RibbonCommand>();
        foreach (var fragment in fragments.Where(fragment => fragment.Section == RibbonDiffSection.CommandDefinitions && !claimed.Contains(fragment)))
        {
            var commandId = (string?)fragment.Element.Attribute("Id");
            if (commandId is not null && ReadCommand(fragment.Element, commandId) is { } command && Verify(new RibbonDefinition { Table = table, Commands = [command] }))
            {
                commands.Add(command);
            }
        }

        var enableRules = ReadTopLevelRules(RibbonDiffSection.EnableRules, isEnable: true);
        var displayRules = ReadTopLevelRules(RibbonDiffSection.DisplayRules, isEnable: false);

        return new RibbonDefinition
        {
            Table = table,
            Ribbons = NullIfEmpty(RibbonLocations.Names.Where(ribbons.ContainsKey).Select(name => new RibbonLocationDefinition
            {
                Ribbon = name,
                Groups = NullIfEmpty(ribbons[name].Groups),
                Buttons = NullIfEmpty(ribbons[name].Buttons),
                Hide = NullIfEmpty(ribbons[name].Hide),
                Modify = NullIfEmpty(ribbons[name].Modify),
            }).ToList()),
            Commands = NullIfEmpty(commands),
            Rules = enableRules is null && displayRules is null ? null : new RibbonRuleDefinitions { Enable = enableRules, Display = displayRules },
            Raw = ReadRaw(),
        };
    }

    private static List<TItem>? NullIfEmpty<TItem>(List<TItem> items) => items.Count == 0 ? null : items;

    private static bool AddsAGroup(RibbonFragment fragment) => RibbonDiffFragments.PayloadOf(fragment.Element)?.Name.LocalName == "Group";

    // ---- Verification ----

    /// <summary>
    /// Whether <paramref name="candidate"/> builds back to live fragments exactly: no errors, and every fragment it builds is
    /// XML-equivalent to a different unclaimed live fragment with the same identity. On success those live fragments are claimed.
    /// </summary>
    private bool Verify(RibbonDefinition candidate)
    {
        var build = new RibbonDiffBuilder(candidate, diff, new Dictionary<string, EffectiveRibbon>()).Build();
        if (build.Errors.Count > 0 || build.Templates is not null || build.Fragments.Count == 0)
        {
            return false;
        }

        var matched = new HashSet<RibbonFragment>(ReferenceEqualityComparer.Instance);
        foreach (var fragment in build.Fragments)
        {
            var live = fragmentsByIdentity[fragment.Identity].FirstOrDefault(candidateFragment =>
                !claimed.Contains(candidateFragment) && !matched.Contains(candidateFragment) && RibbonDiffFragments.AreEquivalent(fragment.Element, candidateFragment.Element));
            if (live is null)
            {
                return false;
            }

            matched.Add(live);
        }

        claimed.UnionWith(matched);
        return true;
    }

    private void TryClaim(string ribbon, RibbonLocationDefinition candidate, Action<RibbonEntries> add)
    {
        if (Verify(new RibbonDefinition { Table = table, Ribbons = [candidate] }))
        {
            if (!ribbons.TryGetValue(ribbon, out var entries))
            {
                entries = ribbons[ribbon] = new RibbonEntries();
            }

            add(entries);
        }
    }

    // ---- CustomActions ----

    private void ReadCustomAction(RibbonFragment fragment, IReadOnlySet<string> hiddenIds)
    {
        var action = fragment.Element;
        if (claimed.Contains(fragment) || RibbonDiffFragments.PayloadOf(action) is not { } payload)
        {
            return;
        }

        var customActionId = (string?)action.Attribute("Id");
        var location = (string?)action.Attribute("Location") ?? "";
        var payloadId = (string?)payload.Attribute("Id") ?? "";
        if (RibbonDiffFragments.IsInPlaceOverride(action))
        {
            // A modify changes a control. An in-place override of anything else (a group or a tab) has no structured form: it stays in raw whole.
            if (ControlElementNames.Contains(payload.Name.LocalName) && RibbonLocations.OfPlatformId(location) is { } overrideRibbon)
            {
                var change = ReadElementChange(payload, location, null, null, customActionId == $"{location}.Override.CustomAction" ? null : customActionId);
                TryClaim(overrideRibbon, new RibbonLocationDefinition { Ribbon = overrideRibbon, Modify = [change] }, entries => entries.Modify.Add(change));
            }

            return;
        }

        var container = location[..^RibbonDiffFragments.ChildrenSuffix.Length];
        if (RibbonOfLocation(location, 0) is not { } ribbon)
        {
            return;
        }

        var sequence = ParseInt((string?)action.Attribute("Sequence"));
        switch (payload.Name.LocalName)
        {
            case "Group" when container.EndsWith(".Groups", StringComparison.Ordinal) && payload.Elements().All(child => child.Name.LocalName == "Controls" && !child.HasElements):
                var maxSize = fragmentsByIdentity[$"MaxSize:{payloadId}"].FirstOrDefault()?.Element;
                var size = maxSize is null ? null : (string?)RibbonDiffFragments.PayloadOf(maxSize)?.Attribute("Size");
                var group = new RibbonGroup
                {
                    Id = payloadId,
                    Tab = container[..^".Groups".Length],
                    Title = ReadLabel(payload, "Title", payloadId),
                    Description = ReadLabel(payload, "Description", payloadId),
                    Sequence = sequence,
                    Template = (string?)payload.Attribute("Template") is { } template && template != "Mscrm.Templates.Flexible2" ? template : null,
                    Size = size == "LargeMedium" ? null : size,
                    CustomActionId = customActionId == $"{payloadId}.CustomAction" ? null : customActionId,
                };
                TryClaim(ribbon, new RibbonLocationDefinition { Ribbon = ribbon, Groups = [group] }, entries =>
                {
                    entries.Groups.Add(group);

                    // Verified, so its Controls is "<id>.Controls", as the import builds it.
                    groupIdsByControlsId[$"{group.Id}.Controls"] = group.Id;
                });
                break;

            // Only into a group (see groupIdsByControlsId): a container that isn't one, such as the menu of a flyout or split button, can't
            // be named by group:, so the control stays in raw.
            case "Button" or "FlyoutAnchor" or "SplitButton" when groupIdsByControlsId.ContainsKey(container):
                var groupId = groupIdsByControlsId[container];
                if (hiddenIds.Contains(payloadId))
                {
                    var move = ReadElementChange(payload, payloadId, groupId, sequence, customActionId == $"{payloadId}.Moved.CustomAction" ? null : customActionId);
                    TryClaim(ribbon, new RibbonLocationDefinition { Ribbon = ribbon, Modify = [move] }, entries => entries.Modify.Add(move));
                    break;
                }

                var button = ReadButton(payload, groupId, sequence, customActionId);
                TryClaim(ribbon, new RibbonLocationDefinition { Ribbon = ribbon, Buttons = [button] }, entries => entries.Buttons.Add(button));
                break;
        }
    }

    /// <summary>The control elements a group's or menu's <c>Controls</c> can hold (<c>ControlsType</c> in the vendored RibbonWSS.xsd): what a <c>modify</c> can change.</summary>
    private static readonly HashSet<string> ControlElementNames = new(StringComparer.Ordinal)
    {
        "Button", "CheckBox", "ComboBox", "DropDown", "FlyoutAnchor", "GalleryButton", "Label", "MRUSplitButton", "Spinner", "SplitButton", "TextBox", "ToggleButton",
    };

    /// <summary>
    /// A <c>modify</c> for an override or moved copy of <paramref name="controlId"/>, carrying every modelled attribute the copy sets.
    /// The reader doesn't compare the copy with the effective ribbon's element (it uses the effective ribbons only to recognise
    /// groups), so unchanged attributes are written too; that is
    /// what lets the entry rebuild the copy from the effective ribbon's element in another environment, where the live diff has
    /// no copy to start from. <paramref name="group"/> and <paramref name="sequence"/> are the placement of a moved copy, null for an override.
    /// </summary>
    private RibbonElementChange ReadElementChange(XElement copy, string controlId, string? group, int? sequence, string? customActionId) => new()
    {
        Id = controlId,
        Group = group,
        Sequence = sequence,
        CustomActionId = customActionId,
        Label = ReadLabel(copy, "LabelText", controlId),
        ToolTipTitle = ReadLabel(copy, "ToolTipTitle", controlId),
        ToolTip = ReadLabel(copy, "ToolTipDescription", controlId),
        Alt = ReadLabel(copy, "Alt", controlId),
        Icon = ReadIcon(copy, "Image16by16"),
        LargeIcon = ReadIcon(copy, "Image32by32"),
        ModernImage = (string?)copy.Attribute("ModernImage"),
        Command = ReadControlCommand(copy, controlId, allowNoOp: false),
    };

    private RibbonButton ReadButton(XElement payload, string groupId, int? sequence, string? customActionId)
    {
        var id = (string?)payload.Attribute("Id") ?? "";
        var type = payload.Name.LocalName switch
        {
            "FlyoutAnchor" => "flyout",
            "SplitButton" => "split",
            _ => null,
        };
        var items = payload.Element("Menu")?.Element("MenuSection")?.Element("Controls")?.Elements().ToList();
        return new RibbonButton
        {
            Id = id,
            Type = type,
            Label = ReadLabel(payload, "LabelText", id),
            ToolTipTitle = ReadLabel(payload, "ToolTipTitle", id),
            ToolTip = ReadLabel(payload, "ToolTipDescription", id),
            Alt = ReadLabel(payload, "Alt", id),
            Icon = ReadIcon(payload, "Image16by16"),
            LargeIcon = ReadIcon(payload, "Image32by32"),
            ModernImage = (string?)payload.Attribute("ModernImage"),
            Group = groupId,
            Sequence = sequence,
            TemplateAlias = (string?)payload.Attribute("TemplateAlias") is { } alias && alias != "o2" ? alias : null,
            Command = ReadControlCommand(payload, id, allowNoOp: type is not null),
            Items = items is null ? null : items.Select((item, index) => ReadMenuItem(item, index)).ToList(),
            CustomActionId = customActionId == $"{id}.CustomAction" ? null : customActionId,
        };
    }

    private RibbonMenuItem ReadMenuItem(XElement item, int index)
    {
        var id = (string?)item.Attribute("Id") ?? "";
        var sequence = ParseInt((string?)item.Attribute("Sequence"));
        return new RibbonMenuItem
        {
            Id = id,
            Label = ReadLabel(item, "LabelText", id),
            ToolTipTitle = ReadLabel(item, "ToolTipTitle", id),
            ToolTip = ReadLabel(item, "ToolTipDescription", id),
            Alt = ReadLabel(item, "Alt", id),
            Icon = ReadIcon(item, "Image16by16"),
            LargeIcon = ReadIcon(item, "Image32by32"),
            ModernImage = (string?)item.Attribute("ModernImage"),
            Sequence = sequence == (index + 1) * 10 ? null : sequence,
            Command = ReadControlCommand(item, id, allowNoOp: false),
        };
    }

    /// <summary>
    /// A control's command: its own "&lt;id&gt;.Command" inline (omitted for a flyout or split whose own command is the generated
    /// no-op), any other command by reference.
    /// </summary>
    private RibbonCommand? ReadControlCommand(XElement control, string controlId, bool allowNoOp)
    {
        var commandId = (string?)control.Attribute("Command");
        if (commandId is null)
        {
            return null;
        }

        if (commandId == $"{controlId}.Command" && Unclaimed($"CommandDefinition:{commandId}") is { } own)
        {
            if (allowNoOp && IsNoOp(own.Element))
            {
                return null;
            }

            if (ReadCommand(own.Element, null) is { } inline)
            {
                return inline;
            }
        }

        return new RibbonCommand { Id = commandId, IsReference = true };
    }

    private static bool IsNoOp(XElement command) =>
        command.Elements().All(child => !child.HasElements && !child.HasAttributes)
        && command.Elements().Select(child => child.Name.LocalName).Order(StringComparer.Ordinal).SequenceEqual(["Actions", "DisplayRules", "EnableRules"]);

    // ---- Commands and rules ----

    /// <summary>A CommandDefinition as YAML, or null when it holds something the model can't say (verification decides the rest).</summary>
    private RibbonCommand? ReadCommand(XElement command, string? id)
    {
        var commandId = (string?)command.Attribute("Id") ?? "";
        if (command.Elements().Any(child => child.Name.LocalName is not ("EnableRules" or "DisplayRules" or "Actions")))
        {
            return null;
        }

        var actions = command.Element("Actions")?.Elements().ToList() ?? [];
        if (actions.Count > 1 || actions.Any(action => action.Name.LocalName != "JavaScriptFunction"))
        {
            return null;
        }

        var function = actions.SingleOrDefault();
        var parameters = function is null ? [] : ReadParameters(function);
        if (parameters is null)
        {
            return null;
        }

        return new RibbonCommand
        {
            Id = id,
            Function = (string?)function?.Attribute("FunctionName"),
            Library = (string?)function?.Attribute("Library") is { } library ? RibbonDiffBuilder.WithoutWebResourcePrefix(library) : null,
            Parameters = parameters.Count == 0 ? null : parameters,
            EnableRules = ReadRuleList(command.Element("EnableRules")?.Elements("EnableRule"), commandId, isEnable: true),
            DisplayRules = ReadRuleList(command.Element("DisplayRules")?.Elements("DisplayRule"), commandId, isEnable: false),
        };
    }

    /// <summary>A command's rule list: its own inline rules ("&lt;command&gt;.EnableRule.&lt;n&gt;") as conditions, any other rule by ref.</summary>
    private List<RibbonRule>? ReadRuleList(IEnumerable<XElement>? references, string commandId, bool isEnable)
    {
        var rules = new List<RibbonRule>();
        var defined = 0;
        var kind = isEnable ? "EnableRule" : "DisplayRule";
        foreach (var reference in references ?? [])
        {
            var ruleId = (string?)reference.Attribute("Id") ?? "";
            var expectedId = $"{commandId}.{kind}.{defined + 1}";
            if (ruleId == expectedId && Unclaimed($"{kind}:{ruleId}") is { } own && ReadRuleBody(own.Element, null) is { } inline)
            {
                rules.Add(inline);
                defined++;
                continue;
            }

            rules.Add(new RibbonRule { Ref = ruleId });
        }

        return rules.Count == 0 ? null : rules;
    }

    private List<RibbonRule>? ReadTopLevelRules(RibbonDiffSection section, bool isEnable)
    {
        var rules = new List<RibbonRule>();
        foreach (var fragment in fragments.Where(fragment => fragment.Section == section && !claimed.Contains(fragment)))
        {
            var ruleId = (string?)fragment.Element.Attribute("Id");
            if (ruleId is null || ReadRuleBody(fragment.Element, ruleId) is not { } rule)
            {
                continue;
            }

            var candidate = new RibbonDefinition
            {
                Table = table,
                Rules = isEnable ? new RibbonRuleDefinitions { Enable = [rule] } : new RibbonRuleDefinitions { Display = [rule] },
            };
            if (Verify(candidate))
            {
                rules.Add(rule);
            }
        }

        return rules.Count == 0 ? null : rules;
    }

    /// <summary>A rule element's one condition (or OrRule) as YAML under <paramref name="id"/>, or null.</summary>
    private static RibbonRule? ReadRuleBody(XElement rule, string? id)
    {
        var body = rule.Elements().ToList();
        if (body.Count != 1)
        {
            return null;
        }

        if (body[0].Name.LocalName != "OrRule")
        {
            return ReadCondition(body[0], id);
        }

        var alternatives = new List<RibbonRuleCondition>();
        foreach (var alternative in body[0].Elements())
        {
            if (alternative.Name.LocalName != "Or" || alternative.Elements().Count() != 1 || ReadCondition(alternative.Elements().Single(), null) is not { } condition)
            {
                return null;
            }

            alternatives.Add(condition);
        }

        return alternatives.Count < 2 ? null : new RibbonRule { Id = id, Or = alternatives };
    }

    private static RibbonRule? ReadCondition(XElement condition, string? id)
    {
        string? Attribute(string name) => (string?)condition.Attribute(name);
        bool? Flag(string name) => Attribute(name) switch
        {
            "true" => true,
            "false" => false,
            _ => null,
        };

        var name = condition.Name.LocalName;
        List<RibbonParameter>? customParameters = null;
        if (name == "CustomRule")
        {
            customParameters = ReadParameters(condition);
            if (customParameters is null || Attribute("FunctionName") is null || Attribute("Library") is null)
            {
                return null;
            }
        }
        else if (condition.HasElements)
        {
            return null;
        }

        var known = name is "FormStateRule" or "FormTypeRule" or "CrmClientTypeRule" or "CommandClientTypeRule" or "EntityRule" or "EntityPrivilegeRule"
            or "RecordPrivilegeRule" or "MiscellaneousPrivilegeRule" or "SelectionCountRule" or "ValueRule" or "CustomRule" or "OrganizationSettingRule";
        if (!known)
        {
            return null;
        }

        return new RibbonRule
        {
            Id = id,
            FormState = name == "FormStateRule" ? Attribute("State") : null,
            FormType = name == "FormTypeRule" ? Attribute("Type") : null,
            ClientType = name == "CrmClientTypeRule" ? Attribute("Type") : null,
            CommandClientType = name == "CommandClientTypeRule" ? Attribute("Type") : null,
            Entity = name == "EntityRule" ? new RibbonEntityCondition { Name = Attribute("EntityName"), AppliesTo = Attribute("AppliesTo"), Context = Attribute("Context") } : null,
            EntityPrivilege = name == "EntityPrivilegeRule"
                ? new RibbonEntityPrivilegeCondition { Privilege = Attribute("PrivilegeType") ?? "", Depth = Attribute("PrivilegeDepth") ?? "", Entity = Attribute("EntityName"), AppliesTo = Attribute("AppliesTo") }
                : null,
            RecordPrivilege = name == "RecordPrivilegeRule" ? new RibbonRecordPrivilegeCondition { Privilege = Attribute("PrivilegeType") ?? "", AppliesTo = Attribute("AppliesTo") } : null,
            MiscellaneousPrivilege = name == "MiscellaneousPrivilegeRule" ? new RibbonMiscellaneousPrivilegeCondition { Name = Attribute("PrivilegeName") ?? "", Depth = Attribute("PrivilegeDepth") } : null,
            SelectionCount = name == "SelectionCountRule"
                ? new RibbonSelectionCountCondition { Min = ParseInt(Attribute("Minimum")), Max = ParseInt(Attribute("Maximum")), AppliesTo = Attribute("AppliesTo") }
                : null,
            Value = name == "ValueRule" ? new RibbonValueCondition { Field = Attribute("Field") ?? "", Value = Attribute("Value") ?? "" } : null,
            Custom = name == "CustomRule"
                ? new RibbonCustomCondition { Function = Attribute("FunctionName")!, Library = RibbonDiffBuilder.WithoutWebResourcePrefix(Attribute("Library")!), Parameters = customParameters is { Count: > 0 } ? customParameters : null }
                : null,
            OrganizationSetting = name == "OrganizationSettingRule" ? Attribute("Setting") : null,
            Invert = Flag("InvertResult"),
            Default = Flag("Default"),
        };
    }

    /// <summary>The parameters of a JavaScriptFunction or CustomRule in order, or null when one has no YAML form.</summary>
    private static List<RibbonParameter>? ReadParameters(XElement owner)
    {
        var parameters = new List<RibbonParameter>();
        foreach (var parameter in owner.Elements())
        {
            var value = (string?)parameter.Attribute("Value");
            if (value is null)
            {
                return null;
            }

            RibbonParameter? read = parameter.Name.LocalName switch
            {
                "CrmParameter" when RibbonVocabulary.CrmParameterValues.Contains(value) => new RibbonParameter { Crm = value },
                "StringParameter" => new RibbonParameter { String = value },
                "IntParameter" when ParseInt(value) is { } number => new RibbonParameter { Int = number },
                "BoolParameter" when value is "true" or "false" => new RibbonParameter { Bool = value == "true" },
                "DecimalParameter" => new RibbonParameter { Decimal = value },
                _ => null,
            };
            if (read is null)
            {
                return null;
            }

            parameters.Add(read);
        }

        return parameters;
    }

    // ---- Labels and icons ----

    /// <summary>A label attribute: its own LocLabel ("&lt;id&gt;.&lt;attribute&gt;") as a language map, anything else as a literal.</summary>
    private RibbonLabel? ReadLabel(XElement element, string attribute, string elementId)
    {
        var value = (string?)element.Attribute(attribute);
        if (value is null)
        {
            return null;
        }

        var ownLocLabel = $"{elementId}.{attribute}";
        if (value == LocLabelsPrefix + ownLocLabel && fragmentsByIdentity[$"LocLabel:{ownLocLabel}"].FirstOrDefault() is { } locLabel)
        {
            var translations = new SortedDictionary<int, string>();
            foreach (var title in locLabel.Element.Element("Titles")?.Elements("Title") ?? [])
            {
                if (ParseInt((string?)title.Attribute("languagecode")) is { } languageCode)
                {
                    translations[languageCode] = (string?)title.Attribute("description") ?? "";
                }
            }

            return new RibbonLabel { Translations = translations };
        }

        return new RibbonLabel { Text = value };
    }

    private static string? ReadIcon(XElement element, string attribute) =>
        (string?)element.Attribute(attribute) is { } value ? RibbonDiffBuilder.WithoutWebResourcePrefix(value) : null;

    // ---- Ribbon of an id ----

    /// <summary>The ribbon a location is on: from the platform id prefix, else through the diff element that defines its container.</summary>
    private string? RibbonOfLocation(string location, int depth)
    {
        if (RibbonLocations.OfPlatformId(location) is { } ribbon)
        {
            return ribbon;
        }

        if (depth > 8)
        {
            return null;
        }

        var container = location.EndsWith(RibbonDiffFragments.ChildrenSuffix, StringComparison.Ordinal) ? location[..^RibbonDiffFragments.ChildrenSuffix.Length] : location;
        var definer = fragments.FirstOrDefault(fragment =>
            fragment.Element.Name.LocalName == "CustomAction"
            && RibbonDiffFragments.DefinedIdsOf(fragment.Element).Contains(container, StringComparer.Ordinal));
        return definer is null ? null : RibbonOfLocation((string?)definer.Element.Attribute("Location") ?? "", depth + 1);
    }

    // ---- Raw ----

    private RibbonRawCustomizations? ReadRaw()
    {
        List<string>? Unclaimed(RibbonDiffSection section)
        {
            var items = fragments.Where(fragment => fragment.Section == section && !claimed.Contains(fragment))
                .Select(fragment => fragment.Element.ToString(SaveOptions.DisableFormatting))
                .ToList();
            return items.Count == 0 ? null : items;
        }

        var templates = diff.Element("Templates");
        var raw = new RibbonRawCustomizations
        {
            CustomActions = Unclaimed(RibbonDiffSection.CustomActions),
            Commands = Unclaimed(RibbonDiffSection.CommandDefinitions),
            TabDisplayRules = Unclaimed(RibbonDiffSection.TabDisplayRules),
            DisplayRules = Unclaimed(RibbonDiffSection.DisplayRules),
            EnableRules = Unclaimed(RibbonDiffSection.EnableRules),
            LocLabels = Unclaimed(RibbonDiffSection.LocLabels),
            Templates = RibbonDiffFragments.IsDefaultTemplates(templates) ? null : templates!.ToString(SaveOptions.DisableFormatting),
        };
        var isEmpty = raw is { CustomActions: null, Commands: null, TabDisplayRules: null, DisplayRules: null, EnableRules: null, LocLabels: null, Templates: null };
        return isEmpty ? null : raw;
    }

    private static int? ParseInt(string? value) =>
        int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) && number.ToString(CultureInfo.InvariantCulture) == value ? number : null;
}
