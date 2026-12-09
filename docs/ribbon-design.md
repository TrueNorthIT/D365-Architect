# Ribbon asset: design contract

Status: **implemented.** This document describes what the implementation does. Where it relies
on Dataverse behaviour Microsoft Learn does not confirm, a live spike on 2026-12-07 settled it
(see each entry under [Open questions](#open-questions)): `tabs:` rejected, moves as hide + same-id copy, a
generated no-op command for a flyout/split without one, no `EntityInfo` in the import package,
the import result rule and the read-back, and `--solution` membership.

Scope: the classic ribbon only, meaning a table's own `<RibbonDiffXml>` for its form, home grid
and subgrid ribbons. Modern commanding (command designer, `appaction` records) is out of scope.
Application ribbons (`<RibbonDiffXml>` at the solution root) are out of scope.

Requirement ids (REQ-1 to REQ-20) are the agreed requirements. Each is cited where it is met.

## Contents

1. [Files and types](#files-and-types)
2. [YAML shape](#yaml-shape), one subsection per requirement
3. [Mapping rules](#mapping-rules)
4. [Sequence rules](#sequence-rules)
5. [Merge algorithm](#merge-algorithm)
6. [Export and round-trip](#export-and-round-trip)
7. [Removal semantics](#removal-semantics)
8. [Validation errors](#validation-errors)
9. [Dataverse read and write](#dataverse-read-and-write)
10. [CLI surface](#cli-surface)
11. [Solution export and import](#solution-export-and-import)
12. [JSON schema](#json-schema)
13. [Decisions](#decisions)
14. [Open questions](#open-questions)

## Files and types

| Piece | File |
|---|---|
| YAML model | `D365 Architect/Services/Conversion/Models/RibbonDefinition.cs` (also `RibbonLocations`), `RibbonButton.cs`, `RibbonGroup.cs`, `RibbonElementChange.cs`, `RibbonCommand.cs`, `RibbonLabel.cs`, `RibbonRule.cs`, `RibbonRawCustomizations.cs`, `RibbonVocabulary.cs` |
| YAML text | `Services/Conversion/RibbonYaml.cs` (`RibbonYamlSerializer`, `RibbonYamlDeserializer`) |
| Effective ribbon parser (pure) | `Services/Conversion/EffectiveRibbon.cs` (`EffectiveRibbonParser`, `EffectiveRibbon*` records) |
| Sequence calculator (pure) | `Services/Conversion/RibbonSequenceCalculator.cs` |
| Merger, reader and validator entry points (pure) | `Services/Conversion/RibbonDiffMerger.cs` (`IRibbonDiffMerger`, `IRibbonDiffReader`, `RibbonDiffValidator`, the merge records) |
| YAML → fragments, with validation (pure) | `Services/Conversion/RibbonDiffBuilder.cs` (commands, rules, labels, the live diff index), `RibbonDiffBuilder.Scope.cs` (one ribbon's groups, buttons, hides and modifies) |
| Fragments, keys and identities (pure) | `Services/Conversion/RibbonDiffFragments.cs` |
| Merge into the live diff (pure) | `Services/Conversion/RibbonMergeEngine.cs` |
| Live diff → YAML (pure) | `Services/Conversion/RibbonDiffReading.cs` |
| Solution package handling (pure) | `Services/Conversion/RibbonSolutionPackage.cs` |
| Dataverse orchestration | `Services/Conversion/IRibbonSolutionGateway.cs`, `RibbonSolutionGateway.cs` |
| Import/export services | `Services/Conversion/IRibbonImportService.cs`, `RibbonImportService.cs`, `RibbonExportService.cs` |
| Warnings | `Services/Conversion/IRibbonWarningReporter.cs`; `Commands/Ribbon/ConsoleRibbonWarningReporter.cs` |
| HTTP calls | `IDataverseClient` "Ribbons" section; `Services/Dataverse/DataverseClient.Ribbon.cs`, `RibbonDataverseTypes.cs`; `FakeDataverseClient` in the tests |
| Commands | `Commands/Ribbon/ListRibbonCommand.cs`, `ExportRibbonCommand.cs`, `ImportRibbonCommand.cs`, `RegenerateRibbonMetadataCommand.cs`, `RibbonCommands.cs` |

The pure pieces take and return `XElement`/records and never call Dataverse. Everything
that talks to Dataverse goes through `IRibbonSolutionGateway` over `IDataverseClient`, and
every request goes through `DataverseClient`'s private `SendAsync(request, timeout, cancellationToken)`.

## YAML shape

A complete example covering every requirement is in
[`examples/tn_example.ribbon.yml`](examples/tn_example.ribbon.yml). The top level:

```yaml
table: tn_example            # required, logical name
ribbons:                     # one entry per ribbon touched, each ribbon at most once
  - ribbon: form             # form | homeGrid | subGrid (enum, REQ-20)
    tabs: [...]              # rejected (error 23): new tabs aren't supported, see REQ-12
    groups: [...]            # new groups (REQ-12)
    buttons: [...]           # new controls: button | flyout | split (REQ-3/4/5/12)
    hide: [...]              # ids of existing elements to hide (REQ-8)
    modify: [...]            # changes to existing elements (REQ-9/10/11)
commands: [...]              # shared commands and overrides of existing commands (REQ-9)
rules: {enable: [...], display: [...]}   # shared rules and overrides of existing rules
raw: {customActions, commands, tabDisplayRules, displayRules, enableRules, locLabels, templates}
```

An absent key means "nothing of this kind", following `docs/yaml-conventions.md` Rule 1.

### REQ-1: list

`ribbon list` reads the effective ribbon, not the YAML (see [CLI surface](#cli-surface)).

### REQ-2: export

`ribbon export` writes only what the table's own unmanaged diff contains. A table with one
custom button exports one `buttons:` entry and nothing out-of-the-box. An empty diff writes
no file.

### REQ-3: placement with `before`/`after`

```yaml
- id: tn.tn_example.Form.Extend
  label: Extend
  after: Mscrm.Form.tn_example.SaveAndClose
```

The anchor is a control in the same group. The group is the anchor's group.

### REQ-4: placement with `group` + `sequence`

```yaml
- id: tn.tn_example.Form.SaveCopy
  group: Mscrm.Form.tn_example.MainTab.Save
  sequence: 45
```

`group` without `sequence` places the control last in the group. Each new control needs
exactly one of `after`, `before` or `group`.

### REQ-5: JavaScript command with ordered parameters

```yaml
command:
  function: TnExample.extend
  library: tn_/scripts/tn_example.js
  parameters: [PrimaryControl, "x"]
```

Parameters are written in list order. Learn says they "must be included in the order
expected by the function"
([define-ribbon-actions](https://learn.microsoft.com/power-apps/developer/model-driven-apps/define-ribbon-actions)).
`PrimaryControl` is the form context and `SelectedControl` the grid context
([pass-data-page-parameter-ribbon-actions](https://learn.microsoft.com/power-apps/developer/model-driven-apps/pass-data-page-parameter-ribbon-actions)).
`command:` may instead be a plain string, which references an existing command by id.

### REQ-6: rules as YAML, ref, or raw XML

Each entry in `enableRules`/`displayRules` is exactly one of:

- `ref: <id>`, an existing rule used unchanged;
- one condition (`formState: Existing`, `selectionCount: {min: 1}`, ...), optionally with `id`, `invert`, `default`;
- `or: [cond, cond, ...]`, at least two, giving an `<OrRule>` with one `<Or>` per condition;
- `xml: |` with one whole `<EnableRule>`/`<DisplayRule>` element.

Rules in a list are ANDed. `OrRule` overrides that within one rule
([define-ribbon-enable-rules](https://learn.microsoft.com/power-apps/developer/model-driven-apps/define-ribbon-enable-rules),
[define-ribbon-display-rules](https://learn.microsoft.com/power-apps/developer/model-driven-apps/define-ribbon-display-rules)).

### REQ-7: labels

`label: Extend` is a literal. `label: {1033: Extend, 1036: Prolonger}` is a `<LocLabel>`.
The same applies to `toolTipTitle`, `toolTip`, `alt`, and to groups' and tabs' `title` and
`description`.

### REQ-8: hide

```yaml
hide:
  - Mscrm.Form.tn_example.Deactivate
```

### REQ-9: override a command or its rules

There are two forms:

- **One button.** `modify: [{id: <button>, command: <id or definition>}]` points that control at
  another command.
- **Every button sharing the command.** A top-level `commands:` entry with the existing
  command's id replaces that command. When the import adds or changes such a command, it
  prints a warning listing every control in the effective ribbons that uses it (decision 3);
  re-importing it unchanged gives no warning. A `rules:` entry with an existing rule id works
  the same way: the warning names the commands that use the rule and the controls that use
  those commands. A command or rule defined inline (under a new button, a menu item or a
  `modify`) with an existing id replaces it just the same and gets the same warning; the
  control (or, for a rule, the command) it is defined under is left out of the list. A file
  with top-level `commands:` or `rules:`, or with an inline command or rule that has an `id`
  of its own, reads all three effective ribbons for this, whichever ribbons it names.

### REQ-10 and REQ-11: relabel, re-icon, move

```yaml
modify:
  - id: Mscrm.Form.tn_example.Assign
    label: Allocate
    icon: tn_/icons/allocate16.png
    after: Mscrm.Form.tn_example.Save
```

`after`/`before` move the control within the anchor's group. `group` (with optional
`sequence`) moves it to another group on the same ribbon. Both kinds of move are written as
hide + copy (see the mapping table), because an in-place override with a new `Sequence` does
not reorder the control (open question 7). A move to a group or anchor on another ribbon is
refused (error 24).

A control can have both an in-place override and a moved copy in one live diff (for example
from a raw fragment or another tool). The two share a merge key but are separate fragments
(see "Merge algorithm"), and a `modify` starts from its own previous copy: a move from the
live moved copy, an override from the live override, and either from the effective ribbon's
element when the live diff has neither. When the live diff has both, a `modify` of the
control edits the move, even without `group`, `after` or `before`: the override can't be
targeted separately, and is left as it is (kept, or removed with `--allow-removals` if no
`raw` entry claims it).

### REQ-12: groups, tabs, flyout and split

`groups:` entries need `id`, `tab`, and a placement (`after`/`before` a group on that tab, or
`sequence`; neither means last). `buttons:` entries with `type: flyout` or `type: split` carry
`items:` (child buttons with label, icons, sequence and command). Items cannot nest further; a
deeper menu goes in `raw`. A flyout or split with no `command` gets a generated no-op command
(open question 10).

**Limitation: no new tabs.** A new tab is stored but never reaches the effective ribbon, while
a new group on an existing tab, and flyout and split buttons in it, do (open question 11). So
`tabs:` is rejected with validation error 23 rather than imported, and the example file
doesn't use it. Add new groups to an existing tab instead.

### REQ-13 to REQ-20

These are behaviours rather than YAML, and are covered in the sections below:

| REQ | Section |
|---|---|
| 13 | [CLI surface](#cli-surface) |
| 14, 15 | [Merge algorithm](#merge-algorithm), [Removal semantics](#removal-semantics) |
| 16 | [Merge algorithm](#merge-algorithm) (idempotence) |
| 17 | [Validation errors](#validation-errors) |
| 18 | [Dataverse read and write](#dataverse-read-and-write) |
| 19 | [Solution export and import](#solution-export-and-import) |
| 20 | [JSON schema](#json-schema) |

## Mapping rules

### How Dataverse expresses each change

Each change maps to a Dataverse mechanism, all from
[define-custom-actions-modify-ribbon](https://learn.microsoft.com/power-apps/developer/model-driven-apps/define-custom-actions-modify-ribbon):

- **Add.** `<CustomAction Location="<container id>._children">` adds an element to a container.
- **Replace.** Quote: "If you want to replace an existing ribbon element with a custom ribbon
  element, you can overwrite that element by specifying a CustomAction.Location value
  identical to the existing element." This is how `modify` works.
- **Hide.** `<HideCustomAction HideActionId Location>` hides the element whose id is `Location`.

### Id schemes

Ids are derived, so the same YAML always produces the same ids (needed for REQ-16).

| YAML | Generated XML |
|---|---|
| button/flyout/split `X` | `<CustomAction Id="X.CustomAction" Location="<group>.Controls._children">` holding `<Button Id="X">`, `<FlyoutAnchor>` or `<SplitButton>`. `customActionId` overrides the CustomAction id (kept for foreign ids on export). |
| group `G` on tab `T` | `<CustomAction Id="G.CustomAction" Location="<T groups id>._children">` with `<Group Id="G" Template="Mscrm.Templates.Flexible2">` holding `<Controls Id="G.Controls"/>`; plus `<CustomAction Id="G.MaxSize.CustomAction" Location="<T scaling id>._children">` with `<MaxSize Id="G.MaxSize" GroupId="G" Size="LargeMedium" Sequence=...>`. Each tab needs a MaxSize per group ([define-scaling-ribbon-elements](https://learn.microsoft.com/power-apps/developer/model-driven-apps/define-scaling-ribbon-elements)). |
| tab `T` | Not supported: rejected by validation error 23 (open question 11, live). The mapping that was tried, and stored but never rendered, was `<CustomAction Id="T.CustomAction" Location="Mscrm.Tabs._children">` with `<Tab Id="T">`, `<Scaling Id="T.Scaling">`, `<Groups Id="T.Groups">`. |
| flyout/split items | `<Menu Id="X.Menu">`, then `<MenuSection Id="X.MenuSection" Sequence="10" DisplayMode="Menu16">`, then `<Controls Id="X.MenuSection.Controls">`; item sequences default to 10, 20, 30... A flyout/split with no `command` gets `Command="X.Command"` and a generated `<CommandDefinition Id="X.Command">` with empty rules and an empty `<Actions/>`: a `FlyoutAnchor` with no `Command` does not render in UCI (open question 10, live). |
| `modify` of `E` without a placement | `<CustomAction Id="E.Override.CustomAction" Location="E">` with a copy of `E` (same element `Id`, same `Sequence`) with the changed attributes. The control keeps its position (live). The copy's base is taken without the effective ribbon's `SolutionUniqueName` attribute. |
| `modify` of `E` with `after`/`before`/`group` | `<HideCustomAction HideActionId="E.Hide" Location="E">` plus `<CustomAction Id="E.Moved.CustomAction" Location="<group>.Controls._children">` with a copy of `E` that **keeps `Id="E"`** and has the new `Sequence`. This applies to a move within the same group too, because an in-place override does not reorder (open questions 7 and 8, live). |
| `hide` of `E` | `<HideCustomAction HideActionId="E.Hide" Location="E">`. A live HideCustomAction with the same `Location` is kept as it is. |
| button's inline command | `<CommandDefinition Id="X.Command">` unless `command.id` is given. |
| inline rules | `<command id>.EnableRule.<n>` / `.DisplayRule.<n>`, where n counts that list's defined (non-ref) rules from 1, unless `id` is given. |
| per-language label | `<LocLabel Id="<element id>.<Attribute>">` with one `<Title languagecode description>` per language, referenced as `$LocLabels:<id>` ([use-localized-labels-ribbons](https://learn.microsoft.com/power-apps/developer/model-driven-apps/use-localized-labels-ribbons)). Attribute is LabelText, ToolTipTitle, ToolTipDescription, Alt, Title or Description. |

Defaults for new controls are `TemplateAlias="o2"` and `Sequence` as computed below. `o2` is
observed in existing customisations, not documented. Live, `o1` and `o2` both render in UCI
(open question 5). Learn reserves the `isv` alias for ISVs.

### Rule mapping, with raw fallback

| YAML key | XML | Enable | Display |
|---|---|---|---|
| `formState` | `<FormStateRule State>` | yes | yes |
| `formType` | `<FormTypeRule Type>` | no | yes |
| `clientType` | `<CrmClientTypeRule Type>` | yes | yes |
| `commandClientType` | `<CommandClientTypeRule Type>` | yes | yes |
| `entity` | `<EntityRule EntityName AppliesTo Context>` | yes | yes |
| `entityPrivilege` | `<EntityPrivilegeRule PrivilegeType PrivilegeDepth EntityName AppliesTo>` | no | yes |
| `recordPrivilege` | `<RecordPrivilegeRule PrivilegeType AppliesTo>` | yes | no |
| `miscellaneousPrivilege` | `<MiscellaneousPrivilegeRule PrivilegeName PrivilegeDepth>` | no | yes |
| `selectionCount` | `<SelectionCountRule Minimum Maximum AppliesTo>` | yes | no |
| `value` | `<ValueRule Field Value>` | yes | yes |
| `custom` | `<CustomRule FunctionName Library>` with parameters | yes | no |
| `organizationSetting` | `<OrganizationSettingRule Setting>` | no | yes |
| `invert`, `default` | the `InvertResult`/`Default` attributes on the condition | | |

The enable/display columns follow the XSD (`RibbonTypes.xsd`). `CustomRule` is enable-only per
Learn. `ValueRule` in a display rule does not work for updated subgrids (Learn), which gives a
warning rather than an error.

An exported rule that is not exactly one modelled condition (several conditions in one rule,
or an element this table doesn't model) is written as `xml:`. A rule with `<OrRule>` is
written as `or:` only if each `<Or>` holds exactly one modelled condition.


### Commands

| YAML | XML |
|---|---|
| plain string | the control's `Command` attribute only |
| mapping | `<CommandDefinition Id>` with `<EnableRules>`, `<DisplayRules>` (always present, possibly empty, as the XSD requires both) and `<Actions>` holding at most one `<JavaScriptFunction FunctionName Library>` |

A command with several actions, a `<Url>` action, or anything else goes to
`raw.commands`. `FunctionName` must match `[a-zA-Z_$][a-zA-Z_$0-9.]*` (XSD).

### Parameters

| YAML (unquoted unless shown) | XML |
|---|---|
| a CrmParameter name (`PrimaryControl`, `SelectedControl`, `FirstPrimaryItemId`, ...: the XSD list in `RibbonVocabulary.CrmParameterValues`) | `<CrmParameter Value>` |
| any other string, or a quoted CrmParameter name | `<StringParameter Value>` |
| integer | `<IntParameter Value>` |
| `true` / `false` | `<BoolParameter Value>` |
| `{crm|string|int|bool|decimal: v}` | the named kind (`decimal` is text, to avoid float rounding) |

Export writes the shortest form that reads back the same.

### Web resources

`library`, `icon` and `largeIcon` are written without the prefix. Import adds
`$webresource:` when it is missing and accepts a value that already has it. Export strips it.
`modernImage` is written as given, because it holds a platform icon name or a web resource
and is not prefixed by the platform. A value starting `/` (a platform path) is never
prefixed. The prefix format is from
[pass-data-page-parameter-ribbon-actions](https://learn.microsoft.com/power-apps/developer/model-driven-apps/pass-data-page-parameter-ribbon-actions).

## Sequence rules

`RibbonSequenceCalculator` is pure, so it can be tested without Dataverse.

1. **Siblings** are the container's children in the effective ribbon, minus controls this
   YAML owns, hides or moves, minus the element being placed, **ordered by `Sequence`**. The
   effective ribbon's document order is not sequence order (an override stays where the
   original was, and out-of-the-box groups list e.g. `@25` after `@110`), and out-of-the-box
   siblings can share a sequence (two `@45` in the form Save group): ties keep document
   order. YAML entries are placed in
   dependency order, so an entry anchored on another new entry sees that entry's sequence.
2. **`after: A`** gives `floor((A + next) / 2)`, or `A + 10` if A is last.
3. **`before: B`** gives `floor((prev + B) / 2)`, or `B - 10` if B is first. If that is below 1,
   it gives `floor(B / 2)`.
4. **No integer gap** (the neighbours are adjacent) is an error suggesting an explicit
   `sequence`. Siblings are never renumbered.
5. **Empty container** gives 100. **Group alone** gives last + 10.
6. **Stability**: if the live diff already has a sequence for this element that still lies
   strictly between the same neighbours, it is kept. This makes a second import a no-op
   (REQ-16).

The rule that a sequence must lie between the neighbours is Learn's
([define-custom-actions-modify-ribbon](https://learn.microsoft.com/power-apps/developer/model-driven-apps/define-custom-actions-modify-ribbon)).
An in-place override with a new `Sequence` does **not** reorder the element (live, open
question 7), so every placement change is written as hide + copy.

**Siblings hidden or moved by the live diff.** `RetrieveEntityRibbon` applies the live diff:
an element hidden by a live `HideCustomAction` is absent from its output, and a moved element
appears only at its new place (live). So a moved element is found at its new place, and the
base copy for it is the live diff's copy. A control the live diff hides without moving it is
not on the ribbon, so it can't be an `after`/`before` anchor (error 3) or a `modify` target
(error 10): both are refused with a message saying it is hidden, and to place relative to a
visible control or remove the hide first. `hide` of an id the live diff already hides is
accepted, and keeps the live hide.

## Merge algorithm

The imported diff replaces the table's whole unmanaged diff. Learn's procedure for removing
a ribbon customisation is to import the diff with the fragment taken out
([remove-an-unmanaged-layer-for-ribbon](https://learn.microsoft.com/troubleshoot/power-platform/power-apps/create-and-use-apps/remove-an-unmanaged-layer-for-ribbon)).
So import must merge the YAML into the live diff, and never write the YAML alone (REQ-15).

`IRibbonDiffMerger.Merge(RibbonMergeInput)`:

1. **Build** the fragments the YAML implies, using the mapping rules and sequence rules
   against the effective ribbons.
2. **Key** every fragment:

   | Fragment | Key |
   |---|---|
   | `CustomAction` | inner control/group/tab `Id`; for an override, its `Location` |
   | `HideCustomAction` | `Location` |
   | `CommandDefinition`, `EnableRule`, `DisplayRule`, `LocLabel` | `Id` |
   | `TabDisplayRule` | `TabCommand` |
   | `MaxSize`/`Scale` CustomAction | `GroupId` |

   `raw` entries are keyed the same way. An in-place override of a control and a moved copy
   of it both key to the control's id, so a fragment also has an **identity**: its key, plus
   whether it is a `CustomAction` overriding in place (`Location` not ending `._children`).
   The override and the moved copy have different identities. Two YAML fragments with one
   identity are a duplicate id (error 8).
3. **Match** against the live diff by identity. Each live fragment is claimed at most once
   (by reference, so two live fragments with one identity are claimed separately): a YAML
   fragment claims an equivalent live fragment with its identity, else one of the same element
   and `Location`, else the first. A claimed fragment is replaced only if the rebuilt one is
   not XML-equivalent (whitespace-normalised `XNode.DeepEquals`). Dataverse stores each
   section sorted by id (live: `CustomActions` by `Id`/`HideActionId` interleaved, and
   `CommandDefinitions` and `LocLabels` by `Id`), so the merged diff is written in that order
   too, and order never counts as a change.
4. **Unclaimed** live fragments are kept and reported as `KeptNotInYaml` ("~ would remove"),
   or removed with `--allow-removals` (see [Removal semantics](#removal-semantics)).
5. **Validate**. The CLI checks the references the YAML defines: the commands and rule refs of
   structured entries (errors 12 and 13), the anchors, groups and targets of placements,
   hides and modifies against the effective ribbon (errors 3, 5, 10 and 24), and, with
   `--allow-removals`, references to a fragment being removed (error 22). It checks every
   fragment the YAML gives, raw ones included, against `RibbonEntityDiffXmlType` using
   `FormXmlValidator`'s schema set (`RibbonDiffValidator`, error 27).

   Everything else is left to Dataverse: `Location` targets and `$LocLabels:` references in
   raw fragments, and what raw contents refer to. Dataverse rejects a broken reference on
   import (open question 4), and the automatic reset then restores the unpublished layer (see
   [Table diff (write)](#table-diff-write)).

   Live fragments are not schema-checked, because Dataverse accepted them already. **Raw
   fragments are schema-checked**: live, a diff that fails the XSD (an unknown element)
   imports with `succeeded="success"` and changes nothing, so Dataverse gives no error to rely
   on (open question 4).
6. **Result**: `MergedDiff`, `ComparableLiveDiff` (the live diff normalised the same way, for
   the printed diff), `HasChanges`, `Plan` (Add/Change/Remove/KeptNotInYaml per fragment,
   named by its identity, so an in-place override reads `CustomAction:<id> (in place)` and
   can be told from a moved copy of the same control), `Warnings`, and `Errors`. Any error
   blocks the import.

Section order follows the XSD: CustomActions, Templates, CommandDefinitions, RuleDefinitions
(TabDisplayRules, DisplayRules, EnableRules, all three always present), LocLabels.

**Idempotence (REQ-16).** Ids are derived, sequences are stable, and replacement happens
only on non-equivalence. So importing the same YAML twice gives `HasChanges == false`.
Live, Dataverse keeps attributes, their order and values exactly, adds no defaults, keeps
`LocLabel` titles for languages that are not provisioned, strips whitespace, sorts each
section by id, and writes the empty template as `<RibbonTemplates Id="Mscrm.Templates"></RibbonTemplates>`.
Re-importing an exported diff unchanged gives a byte-identical export (open question 9).
Whitespace-normalised, order-insensitive equivalence is therefore enough.

## Export and round-trip

`IRibbonDiffReader.Read(table, diff, effectiveRibbons)` reads the diff. It uses the table's
effective ribbons (as published with that diff) only to tell which containers are groups;
a diff that adds nothing at a `*.Controls._children` location needs none.

- A fragment becomes structured YAML only if `Build(Read(fragment))` is XML-equivalent to
  the fragment. Otherwise it goes verbatim to `raw` (raw passthrough). Each live fragment is
  claimed once, by reference, so two fragments that share a key (an override and a moved copy
  of one control) are both exported. So export, then import, changes nothing, provided no two
  live fragments have the same identity (see "Merge algorithm" step 2); if two do, both are
  written and the import refuses the file as a duplicate id.
- Placement is exported as `group` + `sequence`, never `before`/`after`. The diff stores
  only sequences. A control added to (or moved into) a container is exported with `group:`
  only when the container is the `Controls` of a real group, whatever its id looks like: a
  group of the table's effective ribbons that the diff doesn't add itself (live, platform
  groups such as `Mscrm.SubGrid.account.FolderTracking` don't have the usual
  tab-then-group shape), or a group the diff adds that is exported as a structured `groups:`
  entry. Anything else goes to `raw`: the menu of a flyout or split button
  (`Mscrm.Form.tn_example.AddConnection.Controls._children`), and a group the diff adds that
  is itself kept in `raw` (its controls inline, for example), which an import can't place
  into. So `ribbon export` and `solution export` read the table's three effective ribbons
  (`RetrieveEntityRibbon`, one call per ribbon, as import does) when the diff adds anything
  at a `*.Controls._children` location; `IRibbonDiffReader.Read` takes them, and a diff
  with nothing there makes no `RetrieveEntityRibbon` call. A read that fails, or returns
  XML that can't be parsed, fails the export without writing a file: `ribbon export`
  reports it ("Couldn't export the ribbon of 'X': ...", exit code 1), and `solution export`
  reads every table's ribbon before it writes anything, so one table's failed read (a
  failed request, a timeout of the temporary solution's export, or unparseable XML) stops
  the whole export with exit code 1 ("Couldn't export the ribbon of 'X': ..." for a timeout
  or unparseable XML, which `RibbonExportService` throws as `RibbonExportFailedException`
  naming the table) and nothing is written for any table.
- An in-place override is exported as `modify` only when it overrides a control (an element
  a group's `Controls` can hold). An in-place override of a group or a tab goes to `raw`.
- Added groups are read first (so a control added to one knows whether the group is
  structured), then the other added elements (new controls and moved copies), then in-place
  overrides. So which entry each fragment becomes, and what goes to `raw`, doesn't depend on
  the order the diff lists them in. The order of the entries within each list does: it
  follows the diff, which Dataverse returns with each section sorted by id. When a
  control has both a moved copy and an override, the move becomes the `modify` and the
  override goes to `raw` (a `modify` edits the move; see REQ-10 and REQ-11).
- A `modify` entry for an in-place override or a moved copy exports every modelled attribute
  the copy has: `label`, `toolTipTitle`, `toolTip`, `alt`, `icon`, `largeIcon`, `modernImage`
  and `command`. The reader doesn't compare the copy with the effective ribbon's element (it
  uses the effective ribbons only to recognise groups), so unchanged attributes appear too. On import, the base element for a `modify` is the live diff's copy if
  there is one, else the effective ribbon's element. So in an environment whose diff has no
  copy yet, the entry rebuilds the copy from that environment's element plus the exported
  attributes: an attribute the model doesn't cover, or a modelled attribute the copy removed,
  doesn't travel.
- A label exports in the form the diff has: a literal string, or a LocLabel map (a
  one-language map stays a map).
- Templates pass through unchanged. `raw.templates` is written only when it is not the
  default empty `<RibbonTemplates Id="Mscrm.Templates"/>`.

## Removal semantics

- A live fragment no YAML entry or `raw` entry claims is **kept** and printed as
  `~ would remove <kind>:<key>` (its identity, as in the plan). With `--allow-removals` it is
  removed (REQ-14).
  `solution import` follows the same rule.
- A fragment that is removed but still referenced (a command still used by a kept button,
  for example) is an error.
- **HideCustomAction caveat.** Learn says a managed solution patch can't remove a
  `HideCustomAction`, and recommends hiding with the display rules `Mscrm.HideOnModern` +
  `Mscrm.ShowOnlyOnModern` instead. That applies only to hides shipped in managed
  solutions. This tool works on the table's unmanaged layer, where removing the hide (leaving
  it out of the file and importing with `--allow-removals`) restores the button, live (open
  question 14). Hiding a button that a managed solution adds works too. REQ-8 asks for hide,
  so this design keeps `HideCustomAction`.
- **Removal is real.** Live, the imported diff replaces the whole stored diff once published:
  fragments left out of the import were gone after publish.

## Validation errors

These are REQ-17 errors. All are collected, and the import is refused with every reason
listed and its YAML path.

1. `ribbon` is not form, homeGrid or subGrid.
2. A ribbon is listed twice.
3. `after`/`before` target not found, for example: "control Mscrm.Nonexistent not found on the form ribbon".
   A target the table's live diff hides (without moving it) is refused with its own message:
   "control X is hidden by this table's ribbon (a hide in its live diff), and a hidden control
   isn't on the form ribbon to place against. Place it relative to a visible button, or remove
   the hide first." So is a target the same file hides: "control X is hidden by this file (its
   hide entry), ...". A target that is visible but sits in a group the same file hides would
   put the control into that group, so it is refused naming the group: "control X is in group
   G, which is hidden by this file (its hide entry), and a hidden group isn't on the form
   ribbon to place into." So is a control the live diff added to a group it hides ("... which
   is hidden by this table's ribbon (a hide in its live diff) ..."). A platform control in a
   group the live diff hides is absent from the effective ribbon along with its group, so
   nothing says which group it was in, and it is "not found".
4. A new control does not have exactly one of `before`/`after`/`group`.
5. `group`/`tab` not found on that ribbon. A group the same file hides, or the table's live
   diff hides, is refused with its own message when a new button's `group` or a `modify`'s
   move names it: "group X is hidden by this file (its hide entry), and a hidden group isn't
   on the form ribbon to place into. Place it in a visible group, or remove the hide." (for
   the live diff: "hidden by this table's ribbon (a hide in its live diff)").

   The live diff's hides cover the whole table, so its "hidden" messages (errors 3, 5 and 10)
   are given only for an id of the ribbon being built: a home grid entry naming a form group
   or control the live diff hides gets the home grid's "not found" message.
6. No sequence gap between the neighbours: give `sequence` explicitly.
7. `sequence` not positive, on a button, a group or a flyout/split menu item.
8. Duplicate id within the file: two entries giving fragments with one identity, or a
   top-level command listed twice.
9. A new id collides with an element in the effective ribbon.
10. `hide`/`modify` target not found. A `modify` of a control the live diff hides (without
    moving it), or that the same file hides, is refused saying it is hidden and to remove the
    hide. `hide` of an already hidden id is accepted.
11. `modify` targets one of this table's own custom controls. Edit its `buttons:` entry instead.
12. Command reference not found.
13. Rule `ref` not found.
14. A rule entry sets more than one of ref, condition, `or` or `xml`, or none.
15. A rule kind not allowed in that list (for example `custom` in a display rule).
16. `or` with fewer than two entries, or a nested `or`.
17. A label language code is not a positive integer, or a label is empty.
18. Malformed `raw`/`xml` XML, or the wrong root element for its list.
19. `crm` parameter not in the CrmParameter list.
20. `function` is not a valid JS identifier path, or `function` is given without `library`.
21. A flyout/split without `items`, or `items` on a plain button.
22. A reference to a fragment being removed.
23. A `tabs:` entry on any ribbon: new tabs aren't supported (REQ-12, open question 11).
24. A `modify` moving a control to a group or `after`/`before` anchor on another ribbon. The
    message names the other ribbon and the group or anchor id, for example: "a modify can't
    move Mscrm.Form.tn_example.Assign to another ribbon: group G is on the homeGrid ribbon, and
    Mscrm.Form.tn_example.Assign is on the form ribbon. Add a new button under the homeGrid
    ribbon's buttons instead."
25. Removed (no longer an error; the number is kept so the others don't change).
26. Table not found. A file with no `table:` is refused before anything is read: "table: the
    file has no table; add 'table: <logical name>' at the top. Nothing was written." (exit
    code 1).
27. A fragment the YAML gives (raw ones included) fails `RibbonEntityDiffXmlType` (the schema
    message is shown), and so does a `raw.templates` that fails the schema.
28. `--solution` given and the table is in it as a shell (behaviour 2), which is untested (open question 1).

These are errors too, without a number:

- `after`/`before` placements that depend on each other in a cycle;
- a group with no `tab`;
- a button `type` that isn't `button`, `flyout` or `split`;
- a plain button with no `command`, or a menu item with no `command`;
- an empty command reference;
- a top-level command with no `id`, or given as a plain string;
- `library` or `parameters` without `function`;
- a parameter that sets more or fewer than one of `crm`, `string`, `int`, `bool` or `decimal`;
- a top-level rule given as a `ref`, or with no `id`;
- a rule's `xml` whose element has no `Id`, or whose `Id` differs from the entry's `id`;
- a condition that sets more or fewer than one rule kind.

A YAML key the model doesn't have, or a value of the wrong shape, stops the read: the file
can't be parsed, so only that one error is reported and nothing is merged.

Warnings, which do not block the import:

- adding or changing a command or rule that other controls share (each control is listed,
  decision 3); re-importing it unchanged gives no warning;
- `ValueRule` in a subGrid display rule.

## Dataverse read and write

### Effective ribbon (REQ-1, and the anchors for placement)

[`RetrieveEntityRibbon`](https://learn.microsoft.com/power-apps/developer/data-platform/webapi/reference/retrieveentityribbon)
takes `EntityName` and `RibbonLocationFilter`
([RibbonLocationFilters](https://learn.microsoft.com/power-apps/developer/data-platform/webapi/reference/ribbonlocationfilters):
Form=1, HomepageGrid=2, SubGrid=4, All=7). It returns a compressed ZIP whose part
`/RibbonXml.xml` holds the ribbon
([export-ribbon-definitions](https://learn.microsoft.com/power-apps/developer/model-driven-apps/export-ribbon-definitions)).
`EffectiveRibbonParser.Decompress` + `Parse` read it.

Verified live (open questions 3, 12, 13):

- URL: `RetrieveEntityRibbon(EntityName='<table>',RibbonLocationFilter=Microsoft.Dynamics.CRM.RibbonLocationFilters'Form')`. `'HomepageGrid'`, `'SubGrid'`, `'All'`, the flags form `'Form,HomepageGrid'` and the numeric string `'7'` also work; a bare `7` is rejected (400).
- Response property `CompressedEntityXml`: base64 of a ZIP (starts `PK`) with entries `RibbonXml.xml` (no leading slash) and `[Content_Types].xml`. Root `<RibbonDefinitions><RibbonDefinition>`, then `UI/Ribbon`, `Templates`, `CommandDefinitions`, `RuleDefinitions` (`DisplayRules`, `EnableRules`).
- Commands and rules are included (form: 73 commands, about 400 rules). **`LocLabels` are not**: custom labels stay as `$LocLabels:<id>` tokens.
- Out-of-the-box elements carry an extra `SolutionUniqueName="System"` attribute, which is not part of the diff schema and must be dropped when an element is copied for `modify`.
- The live diff is already applied: hidden elements are absent and overrides show their new attributes.
- Containers: form and homeGrid tabs sit in `<Tabs Id="Mscrm.Tabs">`. The subGrid ribbon has no `Mscrm.Tabs` entry: its tab `Mscrm.SubGrid.<table>.MainTab` sits in `<ContextualTabs Id="Mscrm.ContextualTabs">` / `<ContextualGroup Id="Mscrm.SubGrid.<table>.ContextualTabs">`. Group containers are `<tab id>.Groups`, scaling `<tab id>.Scaling`, controls `<group id>.Controls`.

### Direct reads of stored diff rows (live finding)

The `ribbondiffs` entity set is readable:
`ribbondiffs?$filter=entity eq '<table>'&$select=diffid,difftype,tabid,sequence,rdx`. It holds
one row per `CustomAction`/`HideCustomAction` (difftype 0), tab (1) and `LocLabel` (3), with
the fragment XML in `rdx`. It does **not** hold `CommandDefinitions` or rules, so it cannot
replace the solution export. One duplicate row (same `diffid`, a non-templated `tabid`) was
seen after failed imports; the export still showed the fragment once. `ribboncustomizations`
has one row per table (`entity` = logical name). Like the export, both show the **published**
state only.

### Table diff (read)

There is no Web API read for a table's `RibbonDiffXml`. Only a solution export carries it
([export-prepare-edit-import-ribbon](https://learn.microsoft.com/power-apps/developer/model-driven-apps/export-prepare-edit-import-ribbon)).
`IRibbonSolutionGateway.ReadTableRibbonsAsync`:

1. Resolve the table's SchemaName and MetadataId (`EntityDefinitions`).
2. Look up the Default solution's publisher (decision 2, open question 15).
3. `CreateSolutionAsync`: a temporary unmanaged solution, `tn_ribbon_<random>`, under that
   publisher.
4. [`AddSolutionComponent`](https://learn.microsoft.com/power-apps/developer/data-platform/webapi/reference/addsolutioncomponent):
   `ComponentType` 1 (Entity,
   [solutioncomponent](https://learn.microsoft.com/power-apps/developer/data-platform/reference/entities/solutioncomponent)),
   `ComponentId` = MetadataId, **`DoNotIncludeSubcomponents` true**, `AddRequiredComponents`
   false. Live, `true` still exports `RibbonDiffXml` (the prior art was wrong), and the entity
   then holds only `Name`, `EntityInfo` and `RibbonDiffXml`, without forms and views, so the
   export is smaller (open question 1).
5. [`ExportSolution`](https://learn.microsoft.com/power-apps/developer/data-platform/webapi/reference/exportsolution),
   unmanaged.
6. Read `customizations.xml` `Entities/Entity[Name=SchemaName]`: its `RibbonDiffXml` and
   `EntityInfo` (`RibbonSolutionPackage.ReadTables`).
7. Delete the temporary solution in a `finally`. Deleting an unmanaged solution removes only
   the container
   ([solution-concepts-alm](https://learn.microsoft.com/power-platform/alm/solution-concepts-alm)).
   A failed delete never replaces the outcome: it is a warning naming the solution, so it can
   be deleted by hand, and the read's own error (or its result) stands.

**The read sees the published diff only** (live). An import writes the unpublished layer;
the export, `ribbondiffs` and `RetrieveEntityRibbon` show nothing of it until a publish. So
after `ribbon import --no-publish`, a second import would merge against the older published
diff and overwrite the pending change. `--no-publish` must print a warning saying this.

`solution export` adds all its tables to one temporary solution.

### Table diff (write)

The supported route is editing `RibbonDiffXml` in an exported customisations file and
importing it, then publishing
([export-prepare-edit-import-ribbon](https://learn.microsoft.com/power-apps/developer/model-driven-apps/export-prepare-edit-import-ribbon);
[when-edit-customization-file](https://learn.microsoft.com/power-apps/developer/model-driven-apps/when-edit-customization-file)
says ribbon edits are supported and table edits are not). So the write reuses the read's
export rather than writing table XML from scratch.

`IRibbonSolutionGateway.WriteTableRibbonAsync`:

1. Build the package with `RibbonSolutionPackage.BuildImportPackage`:
   - `solution.xml` and `[Content_Types].xml` from the export, unchanged;
   - `customizations.xml` keeping only `Entity Name` + the merged `RibbonDiffXml`. Every other top-level section is emptied except `Languages`, which is kept as exported. **`EntityInfo` is left out.**

   Learn's manual steps clear "Include entity metadata" and "Add all assets"
   ([remove-an-unmanaged-layer-for-ribbon](https://learn.microsoft.com/troubleshoot/power-platform/power-apps/create-and-use-apps/remove-an-unmanaged-layer-for-ribbon)).
   Live, an import with `EntityInfo` stripped of `<attributes>`, and one with no `EntityInfo`
   at all, both applied the ribbon and left the table's columns, display name and
   description unchanged (open question 2). Leaving it out means the import cannot touch
   table settings.
2. [`ImportSolution`](https://learn.microsoft.com/power-apps/developer/data-platform/webapi/reference/importsolution)
   with `OverwriteUnmanagedCustomizations` true, `PublishWorkflows` false (the package holds no
   processes, and the import must not activate any) and a new `ImportJobId`, on the long timeout.
   The call is synchronous (20 to 40 seconds in the sandbox) and returns 204; the job row is
   complete when it returns.
3. Check the result (open questions 4 and 7, live). The
   [importjob](https://learn.microsoft.com/power-apps/developer/data-platform/reference/entities/importjob)
   table is "For internal use only" and its `data` is "Unstructured data". Its root
   `succeeded` attribute is a word, not a boolean: `success`, `warning` or `failure`.
   - A broken reference (missing command, missing `LocLabel`, missing `Location` container) gives a 204, `succeeded="warning"`, and `<result result="failure" errorcode="0x8004F105|0x8004F107" errortext="The ribbon item '…' is dependent on …">` elements. The ribbon is **not** applied.
   - An XSD-invalid diff gives `succeeded="success"` and no failure elements, and the ribbon is **not** applied. Only local XSD validation (merge step 5) catches it.
   - A package problem (for example a root component missing from `solution.xml`) gives a synchronous 400 and `succeeded="failure"`.

   So: fail on a non-2xx response, on `succeeded` other than `success`, or on any
   `result="failure"` element, and carry each `errortext` in `RibbonImportFailedException`.
   After a failed import, do **not** publish: the unpublished layer may hold a partial
   change. Live, a later good import + publish after two failed, unpublished imports lost one
   `CustomAction` once (not reproduced).

   **Rollback.** `RibbonImportService.ApplyAsync` resets the unpublished layer by importing
   the diff read at preview (`Live.RibbonDiffXml`, the published diff) again, as a new import job, after any of:
   - a failed import (`RibbonImportFailedException`: a non-2xx response, or a job that
     reports failure);
   - a timeout (`TimeoutException`) of the import or of the job read;
   - a failed job read (`HttpRequestException` other than a 404, which is a failed import);
   - job data that can't be parsed (a `JsonException`, `FormatException` or
     `InvalidDataException` reading it, reported as `RibbonImportFailedException` with
     `OutcomeUnknown` set: the import was sent, but whether it applied is unknown);
   - a cancellation (`OperationCanceledException`, for example Ctrl+C).

   After a timeout, a failed or unparseable job read or a cancellation the import may still be running on
   the server, so the reset first checks that import's job (the `ImportJobId` the tool gave
   it) until its `completedon` is set, every 5 seconds for at most 5 minutes. A status that
   can't be read or parsed counts as unknown and is read again. If the job can't
   be confirmed finished, nothing is re-imported, since a reset could race the running
   import; instead a warning says the unpublished layer may have changed and to run
   `ribbon import` again before publishing anything (`ribbon export` shows the published
   ribbon to compare with). It also names the import's temporary solution (`tn_ribbon_<hex>`,
   from the export's `solution.xml`): the write deletes it, but an import still running can
   create it again, so the user is told to delete it if it remains. A failed import has
   finished already, so its reset doesn't wait.

   The reset runs on its own cancellation token, limited to 15 minutes (the wait plus the
   import's 10-minute timeout), so it completes after a Ctrl+C too. Nothing is published in
   any of these cases. The original error (or the cancellation) is what the command reports;
   the reset's outcome, including any failure of the reset, is an additional warning.
   The first Ctrl+C cancels the command's token (`CommandLineHost`) without ending the
   process, so the reset and the temporary solution's delete run; the command then ends with
   "Cancelled." and exit code 1. A second Ctrl+C ends the process at once, without them.
   A cancellation before the import is sent writes nothing, so there is no reset and no job
   to wait for: `ApplyAsync` checks the token before the write, and the gateway checks it
   again once the package is built, just before `ImportSolution`, throwing
   `RibbonImportNotSentException`, which `ApplyAsync` lets through without a reset. Once
   `ImportSolution` has been called, a cancellation can't tell whether the request reached
   Dataverse, so it is handled as above: wait for the job, then reset.

   These Ctrl+C rules are those of `ribbon import`. Its confirmation prompt doesn't watch the
   token, so `ImportRunner` checks it once the prompt is answered: a Ctrl+C pressed at the
   prompt ends the command with "Cancelled." and exit code 1, whatever the answer, and
   nothing is sent. In `solution import` they apply to the ribbon stage's write, its
   `--solution` step and its publish, once the run's own "Import N changes?" question has
   been answered yes; that question and what happens to a Ctrl+C pressed at it belong to
   `solution import` itself, not to the ribbon stage.

   **Concurrent imports.** Dataverse refuses a solution import while another one is running,
   so an import started alongside another fails, and the CLI resets the unpublished layer as
   for any failed import. That reset writes the published diff read at preview, so it can
   overwrite the other import's write before that is published; the other import's read-back
   after its publish then reports the mismatch. Run one ribbon import of a table at a time.

   With `--solution`, the membership check and adding the table to the solution run after a
   successful write. If either fails, the ribbon has been written but not published, and it
   is not rolled back: a warning says so (run `ribbon import` again, or publish the table to
   apply the ribbon without the solution step), the step's own error is what the command
   reports, and the exit code is 1. A cancellation (Ctrl+C) during either is not a failure
   of the step: the warning says the step was cancelled, so the table may not be part of
   the solution yet, and the command ends with "Cancelled." and exit code 1.
4. Delete the temporary solution. The import re-creates it under the name in `solution.xml`
   even though the read deleted it (live). As for the read, a failed lookup or delete is a
   warning naming the solution: after a failed import the import's error is reported, and
   after a successful one the command still succeeds.
5. Publish (REQ-18): `PublishEntityAsync` (already exists) unless `--no-publish`.
6. Verify: after the publish, read the diff again and compare it with the merged
   diff by equivalence. This is the only check that catches a silently ignored import.

   A cancellation (Ctrl+C) during the publish or the read-back is not rolled back: the
   write worked, and whether the publish went through is unknown. A warning says the ribbon
   was written but may not be published (publish the table, or run `ribbon import` again),
   and the command ends with "Cancelled." and exit code 1.

The published ribbon (`RetrieveEntityRibbon`, `ribbon export`) is correct straight after the
publish, but the form's command bar can lag in two layers (live). On the server, the
command bar went on showing the old buttons for 30 minutes and more, while labels updated
first; regenerating the ribbon metadata (`ribbon regenerate-metadata`, the same call as
Command Checker's "Regenerate ribbon metadata") cleared that within about 5 minutes. In the
browser, the stored copy of the app (its site data) can hold a stale command bar for many
hours until the site data is cleared (developer tools > Application > Clear site data). Both
imports print a reminder after publishing that uses 15 minutes as the point to regenerate
and clear the site data.

The temporary solution's publisher has no effect on the ribbon. Learn's
[remove-an-unmanaged-layer-for-ribbon](https://learn.microsoft.com/troubleshoot/power-platform/power-apps/create-and-use-apps/remove-an-unmanaged-layer-for-ribbon)
says to use your preferred publisher or the default one. Live, reads and imports under
different publishers gave identical exports and identical results, and Dataverse records no
publisher for the ribbon layer (open question 15). The tool always uses the Default
solution's publisher (decision 2).

### `--solution` membership (decision 1)

The write uses a throwaway temporary solution, and the ribbon must then become part of the
named solution. Learn lists component types 50 (Ribbon Customization) and 55 (Ribbon Diff),
and `rootcomponentbehavior` (0 include subcomponents, 1 do not include, 2 shell only). But
the `ribboncustomization`/`ribbondiff` table pages do not exist, so how the ribbon of a
table joins a solution is **not settled by Learn**.

Live (open question 1): the ribbon is not a separate solution component. Type 50
`AddSolutionComponent` with the `ribboncustomizationid` fails ("cannot be added to the
solution because the root component RibbonCustomization is missing"). Type 55 fails ("does
not exist"). The ribbon travels with the table component: an export of a solution that holds
the table with behaviour 0 **or** 1 includes `RibbonDiffXml`.

The contract is:

1. Preview calls `GetSolutionMembershipAsync`.
2. If the table is in the solution with behaviour 0, 1 or null, nothing more is done (live).
3. If the table is absent, `EnsureTableRibbonInSolutionAsync` calls `AddSolutionComponent`
   with type 1, the MetadataId, `DoNotIncludeSubcomponents` true and `AddRequiredComponents`
   false. That adds the table with behaviour 1, so no forms, views or columns, and the
   solution's export then holds `Name`, `EntityInfo` and `RibbonDiffXml` (live). This is the
   cleanest candidate.
4. Behaviour 2 (shell) was not tested, so it stays validation error 28.

Importing the package directly under the named solution's own `solution.xml` also works,
but only if `solution.xml` declares the table as a `RootComponent`. Without one, the import
fails with a 400: "component … of type 1 is not declared in the solution file as a root
component". It is rejected because it rewrites the named solution's manifest (version,
names, publisher) from whatever was in the package.

## CLI surface

The commands mirror `view`/`form`. Import uses `ImportRunner` with an `ImportFlowSpec`
(preview, then diff, then confirm, then apply, then publish).

```
ribbon list   --table <name> [--ribbon form|homeGrid|subGrid]
ribbon export --table <name> [--output <dir>]
ribbon import --input <file>.ribbon.yml [--solution <name>]
              [--whatif] [--yes] [--no-publish] [--allow-removals]
ribbon regenerate-metadata [--yes]
```

- **`list`** (REQ-1) shows all three ribbons by default. It prints the tree tabs, then groups,
  then controls (flyout items indented), with id, label (raw token, such as
  `$Resources:...` or `$LocLabels:...`, as given), sequence and command id.
- **`export`** writes `<dir>/<table>.ribbon.yml`, defaulting to the current directory. An
  empty diff prints "tn_example has no ribbon customisations" and writes nothing.
- **`import`**:
  - settings extend `PublishableImportSettings` (`--input`, `--yes`, `--whatif`, `--no-publish`) and add `--solution`, `--allow-removals`;
  - `--solution` only names the solution the table is added to (decision 1); it does not choose the temporary solution's publisher;
  - the `ImportFlowSpec` prints the plan (`+ add`, `* change`, `- remove`, `~ would remove`), then the warnings, then a unified diff of `ComparableLiveDiff` vs `MergedDiff`;
  - errors block the import;
  - `--whatif` stops after the diff and `--yes` skips the prompt (REQ-13);
  - `--no-publish` prints a warning that later reads and imports see the published diff only (live finding);
  - `RunAsync`/`PreviewAsync` are exposed for `solution import`.
- **`regenerate-metadata`** starts ribbon metadata regeneration for the whole environment, the
  same as Command Checker's "Regenerate ribbon metadata": a POST of the unbound action
  `RegenerateRibbonMetadataForAllEntities` with an empty JSON body. The action isn't in
  Microsoft's public docs; it was confirmed by capturing Command Checker's request. It takes no
  parameters and returns no operation id, so the command doesn't track progress. Because it
  affects every table and runs for several minutes, the command says so and asks for
  confirmation unless `--yes`, then reports that regeneration has started.

## Solution export and import

The REQ-19 integration:

- **`solution export`** calls `IRibbonExportService.ExportManyAsync` for the solution's
  tables through one temporary solution, under the Default solution's publisher. It
  writes `<table>/<table>.ribbon.yml` when the diff is non-empty.
- **`solution import`**:
  - the `SolutionImportStage.ImportRibbon` stage runs after `ImportForm` and before `ImportSecurity`, for each table folder's `*.ribbon.yml`;
  - the order is table, then view, then form, then **ribbon**, then security, then `roles/`;
  - a ribbon can reference forms and web resources, but nothing later depends on it;
  - the stage passes the solution's name as `--solution` (membership is settled, open question 1).
- Each temporary solution (the preview's read and the read-back after publish) looks up the
  Default solution's publisher when it is created.

## JSON schema

REQ-20 is `schema export --for ribbon`, giving `schema/ribbon.schema.json` from
`RibbonDefinition`:

- `ribbon:` is an enum via `[SchemaEnum(typeof(RibbonLocations), nameof(RibbonLocations.Names))]`, so `ribbon: forms` is flagged;
- `additionalProperties: false` throughout (the generator's default);
- **`RibbonLabel`** is `anyOf [string, {type: object, additionalProperties: string}]`: plain
  text or a map of LCID to text, with no `text`/`translations` keys;
- **`RibbonParameter`** is `anyOf [string, integer, boolean, {one of crm/string/int/bool/decimal}]`.

The models avoid recursion (menu items have no `items`, and `RibbonRule.or` holds
`RibbonRuleCondition`, not `RibbonRule`), so the generator's recursion guard is not hit.

The csproj `RegenerateSchemas` target runs `schema export --for ribbon` on every build, and
`schema configure-vscode` maps `*.ribbon.yml` to the schema.

## Decisions

1. **`--solution`** writes via a throwaway temporary solution, then makes the ribbon part of
   the named solution by adding the table with `DoNotIncludeSubcomponents` true when it is
   absent (open question 1, settled live).
2. **Temporary solution publisher**: always the Default solution's publisher, for reads and
   writes. The publisher has no effect on the ribbon (open question 15), so there is no
   `--publisher` option.
3. **Overriding a shared command** (or rule) prints a warning listing the controls that use
   it, when the import adds or changes it. It is not a block.
4. **Merge, don't replace.** Unclaimed live fragments are kept unless `--allow-removals`.
5. **Structured or raw, never lossy.** A fragment is structured only if it round-trips
   exactly.
6. **Hide via `HideCustomAction`** (REQ-8). Learn's caveat is about managed solution
   patches; on the unmanaged layer this tool writes, a hide can be removed (open question 14).
7. **Pure/I/O split.** All XML logic is pure and unit-testable. Dataverse access is in
   `IRibbonSolutionGateway`.

## Open questions

Each was tested live on 2026-12-07 in the user's personal sandbox
(`orgb25c7f41.crm11.dynamics.com`), with a throwaway table `rbs_ribbontest`, fictional
data, and the Web API called directly. "Browser" means checked in the model-driven app's
command bar in Chrome; otherwise the evidence is from the API (stored diff, effective ribbon,
import job).

1. **How a table's ribbon joins a named solution.** The candidates are:
   - `AddSolutionComponent` type 1 with `DoNotIncludeSubcomponents` false;
   - type 1 with true, and whether the ribbon still travels;
   - type 50 (or 55) with which ComponentId;
   - importing under the named solution's own `solution.xml` instead of a temporary one.

   The same test should confirm the step 4 prior art: does `DoNotIncludeSubcomponents=true`
   omit `RibbonDiffXml` from the export?

   **Answered (live, 2026-12-07):** type 1 + `DoNotIncludeSubcomponents` true gives
   `rootcomponentbehavior` 1, and the solution export holds `Name`, `EntityInfo` and
   `RibbonDiffXml` (all 14 fragments). The prior art is wrong. Type 1 + false gives behaviour
   0 and also exports `RibbonDiffXml`, plus forms and views. Type 50 with the
   `ribboncustomizationid` fails: "cannot be added to the solution because the root component
   RibbonCustomization is missing". Type 55 fails: "does not exist". A direct import under
   the named solution's `solution.xml` works only with the table declared as a
   `RootComponent` (it then lands as type 1, behaviour 1), and fails with a 400 without one.
   Recommended: type 1 + `DoNotIncludeSubcomponents` true when the table is absent. Behaviour
   2 (shell) is untested.
2. Can `EntityInfo` be stripped of `<attributes>` in the import package without altering
   columns?

   **Answered (live, 2026-12-07):** yes, and `EntityInfo` can be left out completely. Both
   variants imported, applied the ribbon (a changed diff applied with no `EntityInfo`), and
   left the column count (33), display name and description unchanged. The contract now
   leaves `EntityInfo` out.
3. What is the exact Web API URL syntax for the `RibbonLocationFilter` enum parameter of
   `RetrieveEntityRibbon`?

   **Answered (live, 2026-12-07):**
   `RetrieveEntityRibbon(EntityName='rbs_ribbontest',RibbonLocationFilter=Microsoft.Dynamics.CRM.RibbonLocationFilters'Form')`.
   Parameter aliases (`?@f=Microsoft.Dynamics.CRM.RibbonLocationFilters'All'`), flags
   (`'Form,HomepageGrid'`) and `'7'` also work; a bare `7` gives a 400 ("Expression of type
   'Edm.Int32' cannot be converted"). The payload is `CompressedEntityXml`, base64 of a ZIP
   (`PK`) with `RibbonXml.xml` (no leading slash) and `[Content_Types].xml`.
4. Is `importjob.data`'s root `@succeeded` reliable for detecting failure, or should the
   synchronous `ImportSolution` error alone be trusted?

   **Answered (live, 2026-12-07):** neither alone. `@succeeded` takes the values
   `success`/`warning`/`failure`. Broken references return a 204 with `warning` and
   `result="failure"` children (0x8004F105 dependency on a command or `LocLabel`,
   0x8004F107 dependency on a control container), and the ribbon is not applied. An
   XSD-invalid diff (an unknown element) returns 204 with `success` and is silently not
   applied. A package error is a synchronous 400. See
   [Table diff (write)](#table-diff-write) step 3 for the resulting rule: local XSD
   validation of the whole merged diff, and a read-back after publish.
5. Should the default `TemplateAlias` be `o2` (observed), `o1`, or something else, for UCI
   rendering?

   **Answered (live, 2026-12-07; browser):** both render in UCI: a form button with `o2` and
   flyout/split buttons with `o1` all showed. Keep `o2`.
6. What are the right MaxSize `Size` default (`LargeMedium`) and `MenuSection`
   `DisplayMode` (`Menu16`) for UCI?

   **Answered (live, 2026-12-07; browser):** a new group with a `LargeMedium` `MaxSize` and a
   `Popup` `Scale`, holding a flyout and a split button whose menus use `Menu16`, imported
   and rendered. The flyout menu and the split drop-down both listed their items. Keep both
   defaults.
7. Does an in-place override (`Location` = element id) with a new `Sequence` move the element
   within its group?

   **Answered (live, 2026-12-07; browser):** no. Overriding `Delete` with `Sequence="25"`
   stored the new sequence, but the effective ribbon kept it at its original place and the
   command bar still showed it after `New`. Hide + a same-id copy at sequence 25 moved it
   between the custom button (15) and `Save & Close` (30). The mapping now writes every
   placement change as hide + copy.
8. Can a cross-group move keep the element's own id, or must the copy be renamed
   (`E.Moved`)?

   **Answered (live, 2026-12-07; browser):** it keeps its id. `HideCustomAction
   Location="E"` plus a copy with `Id="E"` in another group leaves exactly one `E`, in the
   new group: `RefreshModernButton` moved from the ModernClient group to the Save group and
   showed between `Save` and the custom button. The mapping no longer renames.
9. Does Dataverse normalise the stored diff (attribute order, added defaults, whitespace) in
   a way that breaks the REQ-16 equivalence check?

   **Answered (live, 2026-12-07):** it keeps every element's attributes, attribute order and
   values (19 of 19 fragments equal after whitespace normalisation), and adds no defaults.
   It strips whitespace, sorts `CustomActions` (by `Id`/`HideActionId`, the two kinds
   interleaved), `CommandDefinitions` and `LocLabels` by id, and writes the empty template
   unselfclosed. Re-importing the exported diff gave a byte-identical export. Equivalence
   must ignore section order; the merger writes sorted output.
10. Does a flyout with no `Command` render in UCI, or does it need a command with no action?

    **Answered (live, 2026-12-07; browser):** a `FlyoutAnchor` without `Command` is stored and
    is in the effective ribbon, but it does not render. One pointing at a command with empty
    `<Actions/>` renders, and its menu items run their own commands. The mapping now
    generates a no-op command.
11. Do new tabs render in UCI's command bar at all (tabs are a legacy concept)?

    **Answered (live, 2026-12-07):** no, and they are not even in the effective ribbon. A
    `Tab` added at `Mscrm.Tabs._children` (ids `rbs.….SpikeTab` and
    `Mscrm.Form.rbs_ribbontest.SpikeTab2`, the latter also with a `TabDisplayRule`) is stored
    (a `ribbondiffs` row with difftype 1), but `RetrieveEntityRibbon` (Form and All) lists
    only the three out-of-the-box form tabs.

    **Retested (live, 2026-12-09):** one import added a tab via `Mscrm.Tabs._children` for
    the form, another for the home grid, and a new group on the existing form main tab as a
    control. After `ribbon regenerate-metadata`, the group was in `RetrieveEntityRibbon` (Form)
    within a minute and stayed; both tabs were stored (`ribbondiffs` rows with difftype 1) but
    absent from Form, HomepageGrid, SubGrid and All in every sample over 11 minutes. The browser
    was not checked. The tab XML was schema-valid but not taken from a Microsoft sample, so a
    tab built differently is not ruled out. Recorded as a limitation: `tabs:` is rejected
    (error 23).
12. What is the `TabsContainerId` (`Mscrm.Tabs`?), and is it the same for all three ribbons?

    **Answered (live, 2026-12-07):** `Mscrm.Tabs` for form and homeGrid. The subGrid tab is
    in `Mscrm.ContextualTabs` → `ContextualGroup Mscrm.SubGrid.<table>.ContextualTabs`. With
    tabs rejected (question 11), only the group and controls containers are needed:
    `<tab>.Groups`, `<tab>.Scaling` and `<group>.Controls`.
13. Does `RetrieveEntityRibbon` output include `CommandDefinitions` and `RuleDefinitions`
    (needed for ref validation and the shared-command warning)?

    **Answered (live, 2026-12-07):** yes: 73 commands and about 400 rules for the form,
    including custom commands from the live diff. It has **no** `LocLabels`; labels stay as
    `$LocLabels:` tokens. It already applies the live diff (hidden elements are absent), and
    out-of-the-box elements carry `SolutionUniqueName="System"`.
14. `HideCustomAction` cannot be removed by a patch. Does this affect unmanaged-only use, or
    should hide switch to the `Mscrm.HideOnModern` display-rule pattern?

    **Answered (live, 2026-12-07; browser):** unmanaged use is not affected. The hide
    removed `Deactivate` from the command bar, and importing a diff without the
    `CopySelected.Hide` fragment, then publishing, removed it from the stored diff. Removing
    a hide with `--allow-removals` restores the button, and hiding a button that a managed
    solution adds works. The caveat applies only to hides shipped in managed solutions.
    Decision: keep `HideCustomAction` (decision 6).
15. Is reading the Default solution's publisher allowed for export, or should export also
    require `--publisher`?

    **Answered (live):** the publisher makes no difference. Reading it works
    (`solutions?$filter=uniquename eq 'Default'&$expand=publisherid(...)` returned
    `DefaultPublisher<org>`, prefix `new`). Ribbon reads and imports through temporary
    solutions under different publishers gave identical exports and identical results, and
    Dataverse records no publisher for the ribbon layer. Learn's
    [remove-an-unmanaged-layer-for-ribbon](https://learn.microsoft.com/troubleshoot/power-platform/power-apps/create-and-use-apps/remove-an-unmanaged-layer-for-ribbon)
    says to use your preferred publisher or the default one. The tool uses the Default
    solution's publisher for reads and writes, and has no `--publisher` option (decision 2).
16. Should the temporary solution's unique name carry a recognisable prefix so orphans
    (after a crash) can be found and cleaned up?

    **Answered (live, 2026-12-07):** yes. The spike used `tn_ribbon_<8 hex>`. Note that
    `ImportSolution` re-creates the temporary solution named in `solution.xml` even after the
    read deleted it, so there are two deletes per import. A
    `startswith(uniquename,'tn_ribbon_')` query found any orphans; none were left.
