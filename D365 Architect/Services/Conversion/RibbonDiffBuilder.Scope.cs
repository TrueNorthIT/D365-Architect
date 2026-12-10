using System.Xml.Linq;
using D365Architect.Services.Conversion.Models;

namespace D365Architect.Services.Conversion;

internal sealed partial class RibbonDiffBuilder
{
    /// <summary>Where a new or moved element is placed: its container (a group id for a control, a tab id for a group) and its sequence.</summary>
    private sealed record Placement(string ContainerId, int Sequence);

    /// <summary>
    /// What a YAML entry asks for its position. <paramref name="IsMove"/> is true for a <c>modify</c> that moves an existing control.
    /// <paramref name="Current"/> is the live diff's sequence for it, kept while still valid.
    /// </summary>
    private sealed record PlacementRequest(string Id, string Path, bool IsGroup, bool IsMove, string? After, string? Before, string? Container, int? Sequence, int? Current);

    /// <summary>Builds the entries of one ribbon (form, homeGrid or subGrid).</summary>
    private sealed class RibbonScope
    {
        private readonly RibbonDiffBuilder builder;
        private readonly RibbonLocationDefinition location;
        private readonly EffectiveRibbon? effective;
        private readonly string path;
        private readonly bool isSubGrid;
        private readonly Dictionary<string, RibbonGroup> newGroups = new(StringComparer.Ordinal);
        private readonly Dictionary<string, PlacementRequest> requests = new(StringComparer.Ordinal);
        private readonly HashSet<string> ownControlIds = new(StringComparer.Ordinal);
        private readonly HashSet<string> excludedSiblings = new(StringComparer.Ordinal);

        /// <summary>The ids this ribbon's <c>hide:</c> entries hide: once imported, they are as absent from the ribbon as the ones a live hide removes.</summary>
        private readonly HashSet<string> hiddenByThisFile = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Placement?> placed = new(StringComparer.Ordinal);
        private readonly HashSet<string> resolving = new(StringComparer.Ordinal);

        public RibbonScope(RibbonDiffBuilder builder, RibbonLocationDefinition location, EffectiveRibbon? effective)
        {
            this.builder = builder;
            this.location = location;
            this.effective = effective;
            path = $"ribbons[{location.Ribbon}]";
            isSubGrid = location.Ribbon == RibbonLocations.SubGrid;
        }

        private List<RibbonValidationError> Errors => builder.errors;

        private LiveDiffIndex Live => builder.live;

        public void Build()
        {
            foreach (var tab in location.Tabs ?? [])
            {
                Errors.Add(new($"{path}.tabs[{tab.Id}]", "new tabs are not supported: a tab added through the ribbon diff is stored but never renders. Add a group to an existing tab instead."));
            }

            CollectRequests();

            foreach (var group in location.Groups ?? [])
            {
                BuildGroup(group);
            }

            foreach (var button in location.Buttons ?? [])
            {
                BuildButton(button);
            }

            foreach (var hiddenId in location.Hide ?? [])
            {
                BuildHide(hiddenId);
            }

            foreach (var change in location.Modify ?? [])
            {
                BuildModify(change);
            }
        }

        // ---- Requests ----

        private void CollectRequests()
        {
            foreach (var group in location.Groups ?? [])
            {
                newGroups.TryAdd(group.Id, group);
                excludedSiblings.Add(group.Id);
                requests.TryAdd(group.Id, new PlacementRequest(group.Id, $"{path}.groups[{group.Id}]", true, false, group.After, group.Before, group.Tab, group.Sequence, SequenceAttribute(Live.Added.GetValueOrDefault(group.Id))));
            }

            foreach (var button in location.Buttons ?? [])
            {
                ownControlIds.Add(button.Id);
                excludedSiblings.Add(button.Id);
                foreach (var item in button.Items ?? [])
                {
                    ownControlIds.Add(item.Id);
                }

                requests.TryAdd(button.Id, new PlacementRequest(button.Id, $"{path}.buttons[{button.Id}]", false, false, button.After, button.Before, button.Group, button.Sequence, SequenceAttribute(Live.Added.GetValueOrDefault(button.Id))));
            }

            foreach (var hiddenId in location.Hide ?? [])
            {
                excludedSiblings.Add(hiddenId);
                hiddenByThisFile.Add(hiddenId);
            }

            foreach (var change in location.Modify ?? [])
            {
                if (ownControlIds.Contains(change.Id) || newGroups.ContainsKey(change.Id))
                {
                    continue;
                }

                var liveMoveGroup = LiveMoveGroupOf(change.Id);
                var hasPlacement = change.After is not null || change.Before is not null || change.Group is not null || change.Sequence is not null || liveMoveGroup is not null;
                if (!hasPlacement)
                {
                    continue;
                }

                var group = change.Group;
                if (change.After is null && change.Before is null && group is null)
                {
                    group = liveMoveGroup ?? effective?.FindControl(change.Id)?.Group.Id;
                }

                var current = liveMoveGroup is null ? null : SequenceAttribute(Live.Added.GetValueOrDefault(change.Id));
                excludedSiblings.Add(change.Id);
                requests.TryAdd(change.Id, new PlacementRequest(change.Id, $"{path}.modify[{change.Id}]", false, true, change.After, change.Before, group, change.Sequence ?? (change.After is null && change.Before is null ? current : null), current));
            }
        }

        /// <summary>The group the live diff moved a control to (a hide of it plus a same-id copy at a group's controls), or null.</summary>
        private string? LiveMoveGroupOf(string controlId)
        {
            if (!Live.HiddenIds.Contains(controlId) || !Live.AddedLocations.TryGetValue(controlId, out var copyLocation))
            {
                return null;
            }

            return GroupOfControlsLocation(copyLocation);
        }

        /// <summary>The group a "&lt;group&gt;.Controls._children" location belongs to.</summary>
        private string? GroupOfControlsLocation(string controlsLocation)
        {
            var controlsId = controlsLocation.EndsWith(RibbonDiffFragments.ChildrenSuffix, StringComparison.Ordinal)
                ? controlsLocation[..^RibbonDiffFragments.ChildrenSuffix.Length]
                : controlsLocation;
            var fromEffective = effective?.Tabs.SelectMany(tab => tab.Groups).FirstOrDefault(group => group.ControlsId == controlsId)?.Id;
            if (fromEffective is not null)
            {
                return fromEffective;
            }

            return controlsId.EndsWith(".Controls", StringComparison.Ordinal) ? controlsId[..^".Controls".Length] : null;
        }

        private Placement? Resolve(string id)
        {
            if (placed.TryGetValue(id, out var done))
            {
                return done;
            }

            var request = requests[id];
            if (!resolving.Add(id))
            {
                Errors.Add(new(request.Path, $"the placement of {id} depends on itself (a cycle of after/before)."));
                return null;
            }

            var placement = Place(request);
            resolving.Remove(id);
            placed[id] = placement;
            return placement;
        }

        private Placement? Place(PlacementRequest request)
        {
            var kind = request.IsGroup ? "group" : "control";
            var given = (request.After is null ? 0 : 1) + (request.Before is null ? 0 : 1) + (!request.IsGroup && request.Container is not null ? 1 : 0);
            if (given > 1 || (!request.IsGroup && given == 0))
            {
                Errors.Add(new(request.Path, $"a {kind} needs exactly one of after, before or group to say where it goes."));
                return null;
            }

            if (request.Sequence is <= 0)
            {
                Errors.Add(new($"{request.Path}.sequence", $"sequence must be positive (got {request.Sequence})."));
                return null;
            }

            if ((request.After ?? request.Before) is { } anchorId)
            {
                var anchorKey = request.After is not null ? "after" : "before";
                if (hiddenByThisFile.Contains(anchorId))
                {
                    Errors.Add(new($"{request.Path}.{anchorKey}", $"{kind} {anchorId} is hidden by this file (its hide entry), and a hidden control isn't on the {location.Ribbon} ribbon to place against. " +
                        "Place it relative to a visible button, or remove the hide."));
                    return null;
                }

                var anchor = FindAnchor(anchorId, request.IsGroup);
                if (anchor is null && IsEntryOfThisFile(anchorId, request.IsGroup))
                {
                    // The anchor is there, but its own placement failed (and was reported): "not found" would be wrong.
                    Errors.Add(new($"{request.Path}.{anchorKey}", $"{kind} {anchorId} couldn't be placed (see its own error), so nothing can be placed {anchorKey} it until that is fixed."));
                    return null;
                }

                if (anchor is null)
                {
                    Errors.Add(new($"{request.Path}.{anchorKey}", AnchorNotFoundMessage(request, kind, anchorId)));
                    return null;
                }

                // Placed against a control in a group this file hides, the control would land in that hidden group, as with group: below.
                if (!request.IsGroup && hiddenByThisFile.Contains(anchor.ContainerId))
                {
                    Errors.Add(new($"{request.Path}.{anchorKey}", $"{kind} {anchorId} is in group {anchor.ContainerId}, which is hidden by this file (its hide entry), and a hidden group isn't on the {location.Ribbon} ribbon to place into. " +
                        "Place it relative to a button in a visible group, or remove the hide."));
                    return null;
                }

                if (request.Sequence is { } explicitSequence)
                {
                    return anchor with { Sequence = explicitSequence };
                }

                var siblings = SiblingsOf(anchor.ContainerId, request.IsGroup, request.Id);
                var anchorSibling = new RibbonSibling(anchorId, anchor.Sequence);
                var result = request.After is not null
                    ? RibbonSequenceCalculator.PlaceAfter(anchorSibling, siblings, request.Current, anchor.ContainerId)
                    : RibbonSequenceCalculator.PlaceBefore(anchorSibling, siblings, request.Current, anchor.ContainerId);
                return Finish(request, anchor.ContainerId, result);
            }

            var containerId = request.Container;
            if (containerId is null)
            {
                Errors.Add(new($"{request.Path}.tab", "a group needs the tab it goes on."));
                return null;
            }

            if (!request.IsGroup && hiddenByThisFile.Contains(containerId))
            {
                Errors.Add(new($"{request.Path}.group", $"group {containerId} is hidden by this file (its hide entry), and a hidden group isn't on the {location.Ribbon} ribbon to place into. " +
                    "Place it in a visible group, or remove the hide."));
                return null;
            }

            var exists = request.IsGroup
                ? effective is null || effective.FindTab(containerId) is not null
                : effective is null || newGroups.ContainsKey(containerId) || effective.FindGroup(containerId) is not null;
            if (!exists)
            {
                var containerKind = request.IsGroup ? "tab" : "group";
                Errors.Add(new($"{request.Path}.{containerKind}", ContainerNotFoundMessage(request, containerKind, containerId)));
                return null;
            }

            if (request.Sequence is { } sequence)
            {
                return new Placement(containerId, sequence);
            }

            return Finish(request, containerId, RibbonSequenceCalculator.PlaceLast(SiblingsOf(containerId, request.IsGroup, request.Id), request.Current));
        }

        /// <summary>
        /// Why a <c>group</c> or <c>tab</c> isn't on this ribbon: a group of this ribbon hidden by the table's own diff (error 5), on another ribbon for a move (error 24),
        /// or not there at all (error 5).
        /// </summary>
        private string ContainerNotFoundMessage(PlacementRequest request, string containerKind, string containerId)
        {
            if (!request.IsGroup && IsHiddenOnThisRibbonByTheLiveDiff(containerId))
            {
                return $"group {containerId} is hidden by this table's ribbon (a hide in its live diff), and a hidden group isn't on the {location.Ribbon} ribbon to place into. " +
                    "Place it in a visible group, or remove the hide first.";
            }

            if (request.IsMove && OtherRibbonOf(containerId) is { } otherRibbon)
            {
                return MoveToAnotherRibbonMessage(request.Id, containerKind, containerId, otherRibbon);
            }

            return $"{containerKind} {containerId} not found on the {location.Ribbon} ribbon.";
        }

        /// <summary>
        /// Why an <c>after</c>/<c>before</c> anchor isn't on this ribbon: an anchor of this ribbon hidden by the table's own diff, or added by that diff to a group of this
        /// ribbon it hides (error 3), on another ribbon for a move (error 24), or not there at all (error 3). The group of a platform control in a group the live diff
        /// hides is unknown (the effective ribbon has neither), so that one is "not found".
        /// </summary>
        private string AnchorNotFoundMessage(PlacementRequest request, string kind, string anchorId)
        {
            if (Live.HidesWithoutMoving(anchorId) && IsOnThisRibbon(anchorId))
            {
                return $"{kind} {anchorId} is hidden by this table's ribbon (a hide in its live diff), and a hidden control isn't on the {location.Ribbon} ribbon to place against. " +
                    "Place it relative to a visible button, or remove the hide first.";
            }

            if (!request.IsGroup && Live.AddedLocations.TryGetValue(anchorId, out var anchorLocation) && GroupOfControlsLocation(anchorLocation) is { } anchorGroup
                && IsHiddenOnThisRibbonByTheLiveDiff(anchorGroup))
            {
                return $"{kind} {anchorId} is in group {anchorGroup}, which is hidden by this table's ribbon (a hide in its live diff), and a hidden group isn't on the {location.Ribbon} ribbon to place into. " +
                    "Place it relative to a button in a visible group, or remove the hide first.";
            }

            if (request.IsMove && OtherRibbonOf(anchorId) is { } otherRibbon)
            {
                return MoveToAnotherRibbonMessage(request.Id, kind, anchorId, otherRibbon);
            }

            return $"{kind} {anchorId} not found on the {location.Ribbon} ribbon.";
        }

        /// <summary>Error 24: a <c>modify</c> moves a control within its own ribbon only.</summary>
        private string MoveToAnotherRibbonMessage(string controlId, string targetKind, string targetId, string otherRibbon) =>
            $"a modify can't move {controlId} to another ribbon: {targetKind} {targetId} is on the {otherRibbon} ribbon, and {controlId} is on the {location.Ribbon} ribbon. " +
            $"Add a new button under the {otherRibbon} ribbon's buttons instead.";

        /// <summary>
        /// Whether an id is on this ribbon as far as can be told: on no other ribbon (<see cref="OtherRibbonOf"/>). The live diff's hides cover the whole table, so a
        /// hide only makes an id "hidden" here when the id belongs to this ribbon.
        /// </summary>
        private bool IsOnThisRibbon(string id) => OtherRibbonOf(id) is null;

        private bool IsHiddenOnThisRibbonByTheLiveDiff(string id) => Live.HiddenIds.Contains(id) && IsOnThisRibbon(id);

        /// <summary>The other ribbon an id belongs to: one whose effective ribbon has it, else the ribbon its platform prefix names. Null when it is on no other ribbon.</summary>
        private string? OtherRibbonOf(string id)
        {
            var fromEffective = builder.effectives.FirstOrDefault(entry => entry.Key != location.Ribbon && entry.Value.HasElement(id)).Key;
            if (fromEffective is not null)
            {
                return fromEffective;
            }

            return RibbonLocations.OfPlatformId(id) is { } prefixRibbon && prefixRibbon != location.Ribbon ? prefixRibbon : null;
        }

        private Placement? Finish(PlacementRequest request, string containerId, RibbonSequenceResult result)
        {
            if (result.Sequence is { } sequence)
            {
                return new Placement(containerId, sequence);
            }

            Errors.Add(new(request.Path, result.Error ?? "no sequence could be worked out; set sequence explicitly."));
            return null;
        }

        /// <summary>Whether an anchor is another entry of this file placed by this scope, of the same kind (a group, or a control), as <see cref="FindAnchor"/> resolves it.</summary>
        private bool IsEntryOfThisFile(string anchorId, bool isGroup) => requests.TryGetValue(anchorId, out var anchorRequest) && anchorRequest.IsGroup == isGroup;

        /// <summary>The anchor's container and sequence: another entry of this file (placed first), else the effective ribbon's element.</summary>
        private Placement? FindAnchor(string anchorId, bool isGroup)
        {
            if (IsEntryOfThisFile(anchorId, isGroup))
            {
                return Resolve(anchorId);
            }

            if (isGroup)
            {
                return effective?.FindGroup(anchorId) is { } found && found.Group.Sequence is { } groupSequence ? new Placement(found.Tab.Id, groupSequence) : null;
            }

            return effective?.FindControl(anchorId) is { } control && control.Control.Sequence is { } controlSequence && control.Group.Controls.Any(sibling => sibling.Id == anchorId)
                ? new Placement(control.Group.Id, controlSequence)
                : null;
        }

        private List<RibbonSibling> SiblingsOf(string containerId, bool isGroup, string selfId)
        {
            var siblings = new List<RibbonSibling>();
            if (isGroup)
            {
                foreach (var group in effective?.FindTab(containerId)?.Groups ?? [])
                {
                    if (group.Sequence is { } sequence && !excludedSiblings.Contains(group.Id))
                    {
                        siblings.Add(new RibbonSibling(group.Id, sequence));
                    }
                }
            }
            else
            {
                foreach (var control in effective?.FindGroup(containerId)?.Group.Controls ?? [])
                {
                    if (control.Sequence is { } sequence && !excludedSiblings.Contains(control.Id))
                    {
                        siblings.Add(new RibbonSibling(control.Id, sequence));
                    }
                }
            }

            foreach (var (id, placement) in placed)
            {
                if (placement is not null && id != selfId && placement.ContainerId == containerId && requests[id].IsGroup == isGroup)
                {
                    siblings.Add(new RibbonSibling(id, placement.Sequence));
                }
            }

            return siblings;
        }

        private string ControlsLocationOf(string groupId)
        {
            var controlsId = newGroups.ContainsKey(groupId) ? null : effective?.FindGroup(groupId)?.Group.ControlsId;
            return (controlsId ?? $"{groupId}.Controls") + RibbonDiffFragments.ChildrenSuffix;
        }

        // ---- Entries ----

        private void CheckNewId(string id, string entryPath)
        {
            if (effective is not null && effective.HasElement(id) && !Live.DefinedIds.Contains(id))
            {
                Errors.Add(new(entryPath, $"{id} is already an element of the {location.Ribbon} ribbon; a new entry with its id would override it. Use modify to change it, or pick another id."));
            }
        }

        private static XElement CustomAction(string id, string location, int sequence, XElement payload) =>
            new("CustomAction", new XAttribute("Id", id), new XAttribute("Location", location), new XAttribute("Sequence", Text(sequence)), new XElement("CommandUIDefinition", payload));

        private void BuildGroup(RibbonGroup group)
        {
            var groupPath = $"{path}.groups[{group.Id}]";
            var owner = $"group {group.Id}";
            CheckNewId(group.Id, groupPath);
            if (Resolve(group.Id) is not { } placement)
            {
                return;
            }

            var element = new XElement("Group", new XAttribute("Id", group.Id), new XAttribute("Sequence", Text(placement.Sequence)));
            builder.ApplyLabel(element, "Title", group.Title, group.Id, groupPath, owner);
            builder.ApplyLabel(element, "Description", group.Description, group.Id, groupPath, owner);
            element.SetAttributeValue("Template", group.Template ?? DefaultGroupTemplate);
            element.Add(new XElement("Controls", new XAttribute("Id", $"{group.Id}.Controls")));

            var tab = effective?.FindTab(group.Tab);
            var groupsLocation = (tab?.GroupsId ?? $"{group.Tab}.Groups") + RibbonDiffFragments.ChildrenSuffix;
            builder.AddFragment(RibbonDiffSection.CustomActions, CustomAction(group.CustomActionId ?? $"{group.Id}.CustomAction", groupsLocation, placement.Sequence, element), owner, groupPath);

            var scalingLocation = (tab?.ScalingId ?? $"{group.Tab}.Scaling") + RibbonDiffFragments.ChildrenSuffix;
            var maxSizeSequence = ScalingSequence(tab?.MaxSizeSequences, Live.MaxSizeSequences.GetValueOrDefault(group.Id), group.Tab, "MaxSize");
            builder.AddFragment(
                RibbonDiffSection.CustomActions,
                CustomAction($"{group.Id}.MaxSize.CustomAction", scalingLocation, maxSizeSequence, new XElement(
                    "MaxSize",
                    new XAttribute("Id", $"{group.Id}.MaxSize"),
                    new XAttribute("GroupId", group.Id),
                    new XAttribute("Sequence", Text(maxSizeSequence)),
                    new XAttribute("Size", group.Size ?? DefaultMaxSize))),
                owner,
                groupPath);
            var scaleSequence = ScalingSequence(tab?.ScaleSequences, Live.ScaleSequences.GetValueOrDefault(group.Id), group.Tab, "Scale");
            builder.AddFragment(
                RibbonDiffSection.CustomActions,
                CustomAction($"{group.Id}.Scale.CustomAction", scalingLocation, scaleSequence, new XElement(
                    "Scale",
                    new XAttribute("Id", $"{group.Id}.Scale"),
                    new XAttribute("GroupId", group.Id),
                    new XAttribute("Sequence", Text(scaleSequence)),
                    new XAttribute("Size", ScaleSize))),
                owner,
                groupPath);
        }

        private readonly Dictionary<string, List<int>> scalingTaken = new(StringComparer.Ordinal);

        /// <summary>
        /// A MaxSize or Scale sequence: the live one while it is positive and collides with no other entry of the tab (the effective
        /// ribbon includes the live entry itself, so one occurrence of it is discounted), else last in the tab's Scaling.
        /// </summary>
        private int ScalingSequence(IReadOnlyList<int>? tabSequences, int? current, string tabId, string kind)
        {
            var taken = scalingTaken.TryGetValue($"{kind}:{tabId}", out var list) ? list : scalingTaken[$"{kind}:{tabId}"] = [];
            var others = (tabSequences ?? []).ToList();
            if (current is { } live)
            {
                others.Remove(live);
            }

            others.AddRange(taken);
            var sequence = current is > 0 && !others.Contains(current.Value)
                ? current.Value
                : RibbonSequenceCalculator.PlaceLast(others.Select((value, index) => new RibbonSibling(Text(index), value)).ToList(), null).Sequence ?? 100;
            taken.Add(sequence);
            return sequence;
        }

        private void BuildButton(RibbonButton button)
        {
            var buttonPath = $"{path}.buttons[{button.Id}]";
            var owner = $"button {button.Id}";
            CheckNewId(button.Id, buttonPath);
            foreach (var item in button.Items ?? [])
            {
                CheckNewId(item.Id, $"{buttonPath}.items[{item.Id}]");
            }

            var type = button.Type ?? "button";
            var elementName = type switch
            {
                "button" => "Button",
                "flyout" => "FlyoutAnchor",
                "split" => "SplitButton",
                _ => null,
            };
            if (elementName is null)
            {
                Errors.Add(new($"{buttonPath}.type", $"type '{type}' is not one of {string.Join(", ", RibbonVocabulary.ButtonTypes)}."));
                return;
            }

            var hasItems = button.Items is { Count: > 0 };
            if (type == "button" && button.Items is not null)
            {
                Errors.Add(new($"{buttonPath}.items", "a plain button has no items; use type flyout or split for a menu."));
            }
            else if (type != "button" && !hasItems)
            {
                Errors.Add(new($"{buttonPath}.items", $"a {type} needs at least one entry in items."));
            }

            string? commandId;
            if (button.Command is null)
            {
                commandId = null;
                if (type == "button")
                {
                    Errors.Add(new($"{buttonPath}.command", "a button needs a command."));
                }
                else
                {
                    commandId = $"{button.Id}.Command";
                    builder.AddNoOpCommand(commandId, $"{buttonPath}.command", owner);
                }
            }
            else
            {
                commandId = builder.BuildCommand(button.Command, $"{button.Id}.Command", $"{buttonPath}.command", owner, effective, effective is not null, isSubGrid, button.Id);
            }

            var placement = Resolve(button.Id);
            var element = new XElement(elementName, new XAttribute("Id", button.Id));
            SetIfGiven(element, "Command", commandId);
            element.SetAttributeValue("Sequence", Text(placement?.Sequence ?? 0));
            ApplyCommonAttributes(element, button.Id, button.Label, button.ToolTipTitle, button.ToolTip, button.Alt, button.Icon, button.LargeIcon, button.ModernImage, buttonPath, owner);
            element.SetAttributeValue("TemplateAlias", button.TemplateAlias ?? DefaultTemplateAlias);
            if (elementName == "FlyoutAnchor")
            {
                element.SetAttributeValue("PopulateDynamically", "false");
            }

            if (type != "button")
            {
                element.Add(BuildMenu(button, buttonPath, owner));
            }

            if (placement is null)
            {
                return;
            }

            builder.AddFragment(RibbonDiffSection.CustomActions, CustomAction(button.CustomActionId ?? $"{button.Id}.CustomAction", ControlsLocationOf(placement.ContainerId), placement.Sequence, element), owner, buttonPath);
        }

        private XElement BuildMenu(RibbonButton button, string buttonPath, string owner)
        {
            var controls = new XElement("Controls", new XAttribute("Id", $"{button.Id}.MenuSection.Controls"));
            var items = button.Items ?? [];
            for (var index = 0; index < items.Count; index++)
            {
                var item = items[index];
                var itemPath = $"{buttonPath}.items[{item.Id}]";
                if (item.Sequence is <= 0)
                {
                    Errors.Add(new($"{itemPath}.sequence", $"sequence must be positive (got {item.Sequence})."));
                }

                string? commandId = null;
                if (item.Command is null)
                {
                    Errors.Add(new($"{itemPath}.command", "a menu item needs a command."));
                }
                else
                {
                    commandId = builder.BuildCommand(item.Command, $"{item.Id}.Command", $"{itemPath}.command", owner, effective, effective is not null, isSubGrid, item.Id);
                }

                var element = new XElement("Button", new XAttribute("Id", item.Id));
                SetIfGiven(element, "Command", commandId);
                element.SetAttributeValue("Sequence", Text(item.Sequence ?? (index + 1) * 10));
                ApplyCommonAttributes(element, item.Id, item.Label, item.ToolTipTitle, item.ToolTip, item.Alt, item.Icon, item.LargeIcon, item.ModernImage, itemPath, owner);
                controls.Add(element);
            }

            return new XElement(
                "Menu",
                new XAttribute("Id", $"{button.Id}.Menu"),
                new XElement("MenuSection", new XAttribute("Id", $"{button.Id}.MenuSection"), new XAttribute("Sequence", "10"), new XAttribute("DisplayMode", "Menu16"), controls));
        }

        private void ApplyCommonAttributes(XElement element, string id, RibbonLabel? label, RibbonLabel? toolTipTitle, RibbonLabel? toolTip, RibbonLabel? alt, string? icon, string? largeIcon, string? modernImage, string entryPath, string owner)
        {
            builder.ApplyLabel(element, "LabelText", label, id, entryPath, owner);
            builder.ApplyLabel(element, "ToolTipTitle", toolTipTitle, id, entryPath, owner);
            builder.ApplyLabel(element, "ToolTipDescription", toolTip, id, entryPath, owner);
            builder.ApplyLabel(element, "Alt", alt, id, entryPath, owner);
            SetIfGiven(element, "Image16by16", icon is null ? null : WithWebResourcePrefix(icon));
            SetIfGiven(element, "Image32by32", largeIcon is null ? null : WithWebResourcePrefix(largeIcon));
            SetIfGiven(element, "ModernImage", modernImage);
        }

        private void BuildHide(string hiddenId)
        {
            var hidePath = $"{path}.hide[{hiddenId}]";
            if (effective is not null && !effective.HasElement(hiddenId) && !Live.HiddenIds.Contains(hiddenId))
            {
                Errors.Add(new(hidePath, $"control {hiddenId} not found on the {location.Ribbon} ribbon."));
                return;
            }

            builder.AddFragment(
                RibbonDiffSection.CustomActions,
                new XElement("HideCustomAction", new XAttribute("HideActionId", $"{hiddenId}.Hide"), new XAttribute("Location", hiddenId)),
                $"hide {hiddenId}",
                hidePath);
        }

        private void BuildModify(RibbonElementChange change)
        {
            var modifyPath = $"{path}.modify[{change.Id}]";
            var owner = $"modify {change.Id}";
            if (ownControlIds.Contains(change.Id) || newGroups.ContainsKey(change.Id))
            {
                Errors.Add(new(modifyPath, $"{change.Id} is defined by this file (under buttons or groups); change it in its own entry there, not with modify."));
                return;
            }

            if (Live.HidesWithoutMoving(change.Id) && IsOnThisRibbon(change.Id))
            {
                Errors.Add(new(modifyPath, $"control {change.Id} is hidden by this table's ribbon (a hide in its live diff), and a hidden control isn't on the {location.Ribbon} ribbon to modify. Remove the hide first."));
                return;
            }

            if (hiddenByThisFile.Contains(change.Id))
            {
                Errors.Add(new(modifyPath, $"control {change.Id} is hidden by this file (its hide entry), and a hidden control isn't on the {location.Ribbon} ribbon to modify. Remove the hide, or the modify."));
                return;
            }

            var isMove = requests.ContainsKey(change.Id);
            var baseElement = Live.CopyOf(change.Id, isMove) ?? effective?.FindControl(change.Id)?.Control.Element;
            if (baseElement is null)
            {
                Errors.Add(new(modifyPath, $"control {change.Id} not found on the {location.Ribbon} ribbon."));
                return;
            }

            // A label on a modify replaces the attribute; a per-language label there uses a LocLabel named after the control.
            var copy = StripForDiff(baseElement);
            builder.ApplyLabel(copy, "LabelText", change.Label, change.Id, modifyPath, owner);
            builder.ApplyLabel(copy, "ToolTipTitle", change.ToolTipTitle, change.Id, modifyPath, owner);
            builder.ApplyLabel(copy, "ToolTipDescription", change.ToolTip, change.Id, modifyPath, owner);
            builder.ApplyLabel(copy, "Alt", change.Alt, change.Id, modifyPath, owner);
            SetIfGiven(copy, "Image16by16", change.Icon is null ? null : WithWebResourcePrefix(change.Icon));
            SetIfGiven(copy, "Image32by32", change.LargeIcon is null ? null : WithWebResourcePrefix(change.LargeIcon));
            SetIfGiven(copy, "ModernImage", change.ModernImage);
            if (change.Command is not null)
            {
                SetIfGiven(copy, "Command", builder.BuildCommand(change.Command, $"{change.Id}.Command", $"{modifyPath}.command", owner, effective, effective is not null, isSubGrid, change.Id));
            }

            if (!isMove)
            {
                var sequence = SequenceAttribute(copy) ?? 0;
                builder.AddFragment(RibbonDiffSection.CustomActions, CustomAction(change.CustomActionId ?? $"{change.Id}.Override.CustomAction", change.Id, sequence, copy), owner, modifyPath);
                return;
            }

            if (Resolve(change.Id) is not { } placement)
            {
                return;
            }

            copy.SetAttributeValue("Sequence", Text(placement.Sequence));
            builder.AddFragment(
                RibbonDiffSection.CustomActions,
                new XElement("HideCustomAction", new XAttribute("HideActionId", $"{change.Id}.Hide"), new XAttribute("Location", change.Id)),
                owner,
                modifyPath);
            builder.AddFragment(RibbonDiffSection.CustomActions, CustomAction(change.CustomActionId ?? $"{change.Id}.Moved.CustomAction", ControlsLocationOf(placement.ContainerId), placement.Sequence, copy), owner, modifyPath);
        }
    }
}
