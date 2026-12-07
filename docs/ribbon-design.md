# Ribbon asset: design contract

Status: **frozen contract, not implemented.** The model classes, interfaces and stubs named
here compile. Every behaviour below is what the implementation must do. Anything Microsoft
Learn does not confirm is marked *unverified* and listed under [Open questions](#open-questions),
and must be settled with a live test before the code that depends on it is written.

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

| Piece | File | Kind |
|---|---|---|
| YAML model | `D365 Architect/Services/Conversion/Models/RibbonDefinition.cs`, `RibbonButton.cs`, `RibbonGroup.cs`, `RibbonElementChange.cs`, `RibbonCommand.cs`, `RibbonLabel.cs`, `RibbonRule.cs`, `RibbonRawCustomizations.cs`, `RibbonVocabulary.cs` | Final |
| YAML text | `RibbonYamlSerializer` / `RibbonYamlDeserializer` in `Services/Conversion/IRibbonImportService.cs` | Stub |
| Effective ribbon parser (pure) | `Services/Conversion/EffectiveRibbon.cs` (`EffectiveRibbonParser`, `EffectiveRibbon*` records) | Stub |
| Sequence calculator (pure) | `Services/Conversion/RibbonSequenceCalculator.cs` | Stub |
| Builder/merger, reader, validator (pure) | `Services/Conversion/RibbonDiffMerger.cs` (`IRibbonDiffMerger`, `IRibbonDiffReader`, `RibbonDiffValidator`) | Stub |
| Solution package handling (pure) | `Services/Conversion/RibbonSolutionPackage.cs` | Stub |
| Dataverse orchestration | `Services/Conversion/IRibbonSolutionGateway.cs` | Interface |
| Import/export services | `Services/Conversion/IRibbonImportService.cs` (`IRibbonImportService`, `IRibbonExportService`) | Interface |
| HTTP calls | `IDataverseClient` "Ribbons" section; `Services/Dataverse/DataverseClient.Ribbon.cs`; `FakeDataverseClient` | Stubs |

The pure pieces take and return `XElement`/records and never call Dataverse. Everything
that talks to Dataverse goes through `IRibbonSolutionGateway` over `IDataverseClient`, and
every request goes through `DataverseClient`'s private `SendAsync(request, timeout, ct)`.
`TryGetSolutionIdAsync` already existed as a private helper and is now public, because the
interface needs it.

## YAML shape

A complete example covering every requirement is in
[`examples/tn_example.ribbon.yml`](examples/tn_example.ribbon.yml). The top level:

```yaml
table: tn_example            # required, logical name
ribbons:                     # one entry per ribbon touched, each ribbon at most once
  - ribbon: form             # form | homeGrid | subGrid (enum, REQ-20)
    tabs: [...]              # new tabs (REQ-12)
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
  command's id replaces that command. Import prints a warning listing every other control in
  the effective ribbons that uses it (decision 3). The same applies to `rules:` entries with
  an existing rule id.

### REQ-10 and REQ-11: relabel, re-icon, move

```yaml
modify:
  - id: Mscrm.Form.tn_example.Assign
    label: Allocate
    icon: tn_/icons/allocate16.png
    after: Mscrm.Form.tn_example.Save
```

`after`/`before` move the control within the anchor's group. `group` (with optional
`sequence`) moves it to another group on the same ribbon.

### REQ-12: groups, tabs, flyout and split

`groups:` entries need `id`, `tab`, and a placement (`after`/`before` a group on that tab, or
`sequence`; neither means last). `tabs:` entries need `id` and an optional placement among
tabs. `buttons:` entries with `type: flyout` or `type: split` carry `items:` (child buttons
with label, icons, sequence and command). Items cannot nest further; a deeper menu goes in
`raw`.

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
| tab `T` | `<CustomAction Id="T.CustomAction" Location="<TabsContainerId>._children">` with `<Tab Id="T">`, `<Scaling Id="T.Scaling">`, `<Groups Id="T.Groups">`. `TabsContainerId` is read from the effective ribbon, never hard-coded (open question 12). |
| flyout/split items | `<Menu Id="X.Menu">`, then `<MenuSection Id="X.MenuSection" Sequence="10" DisplayMode="Menu16">`, then `<Controls Id="X.MenuSection.Controls">`; item sequences default to 10, 20, 30... |
| `modify` of `E` | `<CustomAction Id="E.Override.CustomAction" Location="E">` with a copy of `E` (same element `Id`) with the changed attributes. |
| `modify` of `E` with `group` | `<HideCustomAction HideActionId="E.Hide" Location="E">` plus `<CustomAction Id="E.Moved.CustomAction" Location="<group>.Controls._children">` with a copy of `E` with `Id="E.Moved"` (open question 8). |
| `hide` of `E` | `<HideCustomAction HideActionId="E.Hide" Location="E">`. A live HideCustomAction with the same `Location` is kept as it is. |
| button's inline command | `<CommandDefinition Id="X.Command">` unless `command.id` is given. |
| inline rules | `<command id>.EnableRule.<n>` / `.DisplayRule.<n>`, where n counts that list's defined (non-ref) rules from 1, unless `id` is given. |
| per-language label | `<LocLabel Id="<element id>.<Attribute>">` with one `<Title languagecode description>` per language, referenced as `$LocLabels:<id>` ([use-localized-labels-ribbons](https://learn.microsoft.com/power-apps/developer/model-driven-apps/use-localized-labels-ribbons)). Attribute is LabelText, ToolTipTitle, ToolTipDescription, Alt, Title or Description. |

Defaults for new controls are `TemplateAlias="o2"` and `Sequence` as computed below. `o2` is
observed in existing customisations, not documented (open question 5). Learn reserves the
`isv` alias for ISVs.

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
   YAML owns, hides or moves, minus the element being placed. YAML entries are placed in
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
Whether a `modify` override with a new sequence actually reorders the element is unverified
(open question 7).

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

   `raw` entries are keyed the same way.
3. **Match** against the live diff by key. Live order is preserved: a matched fragment stays
   in place and is replaced only if the rebuilt one is not XML-equivalent (whitespace-normalised
   `XNode.DeepEquals`). New fragments are appended to the end of their section.
4. **Unclaimed** live fragments are kept and reported as `KeptNotInYaml` ("~ would remove"),
   or removed with `--allow-removals` (see [Removal semantics](#removal-semantics)).
5. **Validate**:
   - references after the merge (every `Command`, rule ref, `$LocLabels:` and Location target resolves in the merged diff or the effective ribbon);
   - generated fragments against `RibbonEntityDiffXmlType` using `FormXmlValidator`'s schema set (`RibbonDiffValidator`).

   Live and raw fragments are not schema-checked, because Dataverse accepted them already.
6. **Result**: `MergedDiff`, `ComparableLiveDiff` (the live diff normalised the same way, for
   the printed diff), `HasChanges`, `Plan` (Add/Change/Remove/KeptNotInYaml per key),
   `Warnings`, and `Errors`. Any error blocks the import.

Section order follows the XSD: CustomActions, Templates, CommandDefinitions, RuleDefinitions
(TabDisplayRules, DisplayRules, EnableRules, all three always present), LocLabels.

**Idempotence (REQ-16).** Ids are derived, sequences are stable, and replacement happens
only on non-equivalence. So importing the same YAML twice gives `HasChanges == false`.
Whether Dataverse rewrites the stored diff (attribute order, defaults) is unverified (open
question 9). If it does, equivalence must normalise those rewrites.

## Export and round-trip

`IRibbonDiffReader.Read(table, diff)` needs only the diff. It never needs the effective ribbon.

- A fragment becomes structured YAML only if `Build(Read(fragment))` is XML-equivalent to
  the fragment. Otherwise it goes verbatim to `raw` (raw passthrough). This guarantees
  export, then import, changes nothing.
- Placement is exported as `group` + `sequence`, never `before`/`after`. The diff stores
  only sequences.
- A `modify` entry exports every modelled attribute the override copy sets. The reader has no
  effective ribbon to compare against, so unchanged attributes appear too. On import, the base
  element for a `modify` is the live diff's copy if there is one, else the
  effective ribbon's element.
- A label exports in the form the diff has: a literal string, or a LocLabel map (a
  one-language map stays a map).
- Templates pass through unchanged. `raw.templates` is written only when it is not the
  default empty `<RibbonTemplates Id="Mscrm.Templates"/>`.

## Removal semantics

- A live fragment no YAML entry or `raw` entry claims is **kept** and printed as
  `~ would remove <kind> <key>`. With `--allow-removals` it is removed (REQ-14).
  `solution import` follows the same rule.
- A fragment that is removed but still referenced (a command still used by a kept button,
  for example) is an error.
- **HideCustomAction caveat.** Learn says a `HideCustomAction` cannot be removed by a patch.
  It recommends hiding with the display rules `Mscrm.HideOnModern` +
  `Mscrm.ShowOnlyOnModern` instead. REQ-8 asks for hide, so this design keeps
  `HideCustomAction`. The caveat applies to managed patches, not unmanaged edits, and is
  recorded as open question 14.

## Validation errors

These are REQ-17 errors. All are collected, and the import is refused with every reason
listed and its YAML path.

1. `ribbon` is not form, homeGrid or subGrid.
2. A ribbon is listed twice.
3. `after`/`before` target not found, for example: "button Mscrm.Nonexistent not found on the form ribbon".
4. A new control does not have exactly one of `before`/`after`/`group`.
5. `group`/`tab` not found on that ribbon.
6. No sequence gap between the neighbours: give `sequence` explicitly.
7. `sequence` not positive.
8. Duplicate id within the file.
9. A new id collides with an element in the effective ribbon.
10. `hide`/`modify` target not found.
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
23. A new tab on the subGrid ribbon.
24. A `modify` moving a control to another ribbon.
25. `ribbon import` with neither `--solution` nor `--publisher`.
26. Table not found.
27. A generated fragment fails `RibbonEntityDiffXmlType` (the schema message is shown).
28. `--solution` given and the ribbon can't yet be added to it (open question 1).

Warnings, which do not block the import:

- overriding a command or rule other controls share (each one is listed, decision 3);
- `ValueRule` in a subGrid display rule;
- `hide` on a managed table (open question 14).

## Dataverse read and write

### Effective ribbon (REQ-1, and the anchors for placement)

[`RetrieveEntityRibbon`](https://learn.microsoft.com/power-apps/developer/data-platform/webapi/reference/retrieveentityribbon)
takes `EntityName` and `RibbonLocationFilter`
([RibbonLocationFilters](https://learn.microsoft.com/power-apps/developer/data-platform/webapi/reference/ribbonlocationfilters):
Form=1, HomepageGrid=2, SubGrid=4, All=7). It returns a compressed ZIP whose part
`/RibbonXml.xml` holds the ribbon
([export-ribbon-definitions](https://learn.microsoft.com/power-apps/developer/model-driven-apps/export-ribbon-definitions)).
`EffectiveRibbonParser.Decompress` + `Parse` read it.

These points are unverified:

- the URL literal for the enum parameter (`RibbonLocationFilter=Microsoft.Dynamics.CRM.RibbonLocationFilters'Form'`), open question 3;
- whether the output includes CommandDefinitions/RuleDefinitions, open question 13.

### Table diff (read)

There is no Web API read for a table's `RibbonDiffXml`. Only a solution export carries it
([export-prepare-edit-import-ribbon](https://learn.microsoft.com/power-apps/developer/model-driven-apps/export-prepare-edit-import-ribbon)).
`IRibbonSolutionGateway.ReadTableRibbonsAsync`:

1. Resolve the table's SchemaName and MetadataId (`EntityDefinitions`).
2. Resolve the publisher (decision 2). For a read with neither option, use the Default
   solution's publisher (open question 15).
3. `CreateSolutionAsync`: a temporary unmanaged solution, `tn_ribbon_<random>`, under that
   publisher.
4. [`AddSolutionComponent`](https://learn.microsoft.com/power-apps/developer/data-platform/webapi/reference/addsolutioncomponent):
   `ComponentType` 1 (Entity,
   [solutioncomponent](https://learn.microsoft.com/power-apps/developer/data-platform/reference/entities/solutioncomponent)),
   `ComponentId` = MetadataId, `DoNotIncludeSubcomponents` false, `AddRequiredComponents`
   false. Learn says required components are not needed. Prior art suggests that `true`
   leaves out the ribbon, but that is unverified (open question 1).
5. [`ExportSolution`](https://learn.microsoft.com/power-apps/developer/data-platform/webapi/reference/exportsolution),
   unmanaged.
6. Read `customizations.xml` `Entities/Entity[Name=SchemaName]`: its `RibbonDiffXml` and
   `EntityInfo` (`RibbonSolutionPackage.ReadTables`).
7. Delete the temporary solution in a `finally`. Deleting an unmanaged solution removes only
   the container
   ([solution-concepts-alm](https://learn.microsoft.com/power-platform/alm/solution-concepts-alm)).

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
   - `customizations.xml` keeping only `Entity Name` + `EntityInfo` + the merged `RibbonDiffXml`, with other sections emptied.

   Learn's manual steps clear "Include entity metadata" and "Add all assets"
   ([remove-an-unmanaged-layer-for-ribbon](https://learn.microsoft.com/troubleshoot/power-platform/power-apps/create-and-use-apps/remove-an-unmanaged-layer-for-ribbon)).
   Whether `EntityInfo` can lose its `attributes` is unverified (open question 2), so v1
   keeps it verbatim.
2. [`ImportSolution`](https://learn.microsoft.com/power-apps/developer/data-platform/webapi/reference/importsolution)
   with `OverwriteUnmanagedCustomizations` true and a new `ImportJobId`, on the long timeout.
3. Check the result. The
   [importjob](https://learn.microsoft.com/power-apps/developer/data-platform/reference/entities/importjob)
   table is "For internal use only" and its `data` is "Unstructured data". Reading the root's
   `succeeded` attribute is prior art, not documented (open question 4).
   `RibbonImportFailedException` carries the job's error.
4. Delete the temporary solution that the import created.
5. Publish (REQ-18): `PublishEntityAsync` (already exists) unless `--no-publish`.

The temporary solution's publisher should be the Active layer's publisher, per Learn
([ribbon-issues-button-hidden](https://learn.microsoft.com/troubleshoot/power-platform/power-apps/create-and-use-apps/ribbon-issues-button-hidden)).
That is why `--solution` supplies it and otherwise `--publisher` is required (decision 2).

### `--solution` membership (decision 1)

The write uses a throwaway temporary solution, and the ribbon must then become part of the
named solution. Learn lists component types 50 (Ribbon Customization) and 55 (Ribbon Diff),
and `rootcomponentbehavior` (0 include subcomponents, 1 do not include, 2 shell only). But
the `ribboncustomization`/`ribbondiff` table pages do not exist, so how the ribbon of a
table joins a solution is **not settled by Learn**.

The contract is:

1. Preview calls `GetSolutionMembershipAsync`.
2. If the table is in the solution with behaviour 0 or null, the ribbon is assumed to travel
   with it, and nothing more is done. This is to be confirmed live.
3. If the table is absent, or present with behaviour 1/2, `EnsureTableRibbonInSolutionAsync`
   is the place for the add. Until open question 1 is settled it throws
   `NotSupportedException`, and preview turns that into validation error 28, so nothing is
   written.

## CLI surface

The commands mirror `view`/`form`. Import uses `ImportRunner` with an `ImportFlowSpec`
(preview, then diff, then confirm, then apply, then publish).

```
ribbon list   --table <name> [--ribbon form|homeGrid|subGrid]
ribbon export --table <name> [--output <dir>] [--solution <name>] [--publisher <uniquename>]
ribbon import --input <file>.ribbon.yml [--solution <name>] [--publisher <uniquename>]
              [--whatif] [--yes] [--no-publish] [--allow-removals]
```

- **`list`** (REQ-1) shows all three ribbons by default. It prints the tree tabs, then groups,
  then controls (flyout items indented), with id, label (raw token, such as
  `$Resources:...` or `$LocLabels:...`, as given), sequence and command id.
- **`export`** writes `<dir>/<table>.ribbon.yml`, defaulting to the current directory. An
  empty diff prints "tn_example has no ribbon customisations" and writes nothing.
  `--solution`/`--publisher` only choose the temporary solution's publisher.
- **`import`**:
  - settings extend `PublishableImportSettings` (`--input`, `--yes`, `--whatif`, `--no-publish`) and add `--solution`, `--publisher`, `--allow-removals`;
  - the `ImportFlowSpec` prints the plan (`+ add`, `* change`, `- remove`, `~ would remove`), then the warnings, then a unified diff of `ComparableLiveDiff` vs `MergedDiff`;
  - errors block the import;
  - `--whatif` stops after the diff and `--yes` skips the prompt (REQ-13);
  - `RunAsync`/`PreviewAsync` are exposed for `solution import`.

## Solution export and import

The REQ-19 integration (not yet wired):

- **`solution export`** calls `IRibbonExportService.ExportManyAsync` for the solution's
  tables through one temporary solution, using the exported solution's own publisher. It
  writes `<table>/<table>.ribbon.yml` when the diff is non-empty.
- **`solution import`**:
  - add a `SolutionImportStage.ImportRibbon` member after `ImportForm` and before `ImportSecurity`, for each table folder's `*.ribbon.yml`;
  - the order is table, then view, then form, then **ribbon**, then security, then `roles/`;
  - a ribbon can reference forms and web resources, but nothing later depends on it;
  - the stage passes the solution's name as `--solution`, so open question 1 gates it too.

The enum member is **not** added in this commit. It is documented here so the orchestrator
change is a single, reviewed step.

## JSON schema

REQ-20 is planned as `schema export --for ribbon`, giving `schema/ribbon.schema.json` from
`RibbonDefinition`:

- `ribbon:` is an enum via `[SchemaEnum(typeof(RibbonLocations), nameof(RibbonLocations.Names))]`, so `ribbon: forms` is flagged;
- `additionalProperties: false` throughout (the generator's default).

The generator needs two additions before this works:

1. **`RibbonLabel`** has to be `anyOf [string, {type: object, additionalProperties: string}]`.
   `SchemaPlainStringShorthand` today gives `anyOf [string, <the class's properties>]`, which
   would wrongly offer `text`/`translations` keys.
2. **`RibbonParameter`** has to be `anyOf [string, integer, boolean, {one of crm/string/int/bool/decimal}]`.

The models avoid recursion (menu items have no `items`, and `RibbonRule.or` holds
`RibbonRuleCondition`, not `RibbonRule`), so the generator's recursion guard is not hit.

`ribbon` is **not** added to the csproj `RegenerateSchemas` target in this commit. There is
no `schema export --for ribbon` yet, and adding it would fail every build. It is added when
the command and the two generator additions are in.

## Decisions

1. **`--solution`** writes via a throwaway temporary solution, then makes the ribbon part of
   the named solution. How to do that is open question 1, and the add is blocked until it
   is settled.
2. **Temporary solution publisher**: the `--solution`'s publisher. Without `--solution`,
   `--publisher <uniquename>` is required for import. Export falls back to the Default
   solution's publisher.
3. **Overriding a shared command** (or rule) prints a warning listing the other controls
   that use it. It is not a block.
4. **Merge, don't replace.** Unclaimed live fragments are kept unless `--allow-removals`.
5. **Structured or raw, never lossy.** A fragment is structured only if it round-trips
   exactly.
6. **Hide via `HideCustomAction`** despite Learn's managed-patch caveat (REQ-8).
7. **Pure/I/O split.** All XML logic is pure and unit-testable. Dataverse access is in
   `IRibbonSolutionGateway`.

## Open questions

Each needs a live test in a non-production environment with fictional data before the
dependent code is written.

1. **How a table's ribbon joins a named solution.** The candidates are:
   - `AddSolutionComponent` type 1 with `DoNotIncludeSubcomponents` false;
   - type 1 with true, and whether the ribbon still travels;
   - type 50 (or 55) with which ComponentId;
   - importing under the named solution's own `solution.xml` instead of a temporary one.

   The same test should confirm the step 4 prior art: does `DoNotIncludeSubcomponents=true`
   omit `RibbonDiffXml` from the export?
2. Can `EntityInfo` be stripped of `<attributes>` in the import package without altering
   columns?
3. What is the exact Web API URL syntax for the `RibbonLocationFilter` enum parameter of
   `RetrieveEntityRibbon`?
4. Is `importjob.data`'s root `@succeeded` reliable for detecting failure, or should the
   synchronous `ImportSolution` error alone be trusted?
5. Should the default `TemplateAlias` be `o2` (observed), `o1`, or something else, for UCI
   rendering?
6. What are the right MaxSize `Size` default (`LargeMedium`) and `MenuSection`
   `DisplayMode` (`Menu16`) for UCI?
7. Does an in-place override (`Location` = element id) with a new `Sequence` move the element
   within its group?
8. Can a cross-group move keep the element's own id, or must the copy be renamed
   (`E.Moved`)?
9. Does Dataverse normalise the stored diff (attribute order, added defaults, whitespace) in
   a way that breaks the REQ-16 equivalence check?
10. Does a flyout with no `Command` render in UCI, or does it need a command with no action?
11. Do new tabs render in UCI's command bar at all (tabs are a legacy concept)?
12. What is the `TabsContainerId` (`Mscrm.Tabs`?), and is it the same for all three ribbons?
13. Does `RetrieveEntityRibbon` output include `CommandDefinitions` and `RuleDefinitions`
    (needed for ref validation and the shared-command warning)?
14. `HideCustomAction` cannot be removed by a patch. Does this affect unmanaged-only use, or
    should hide switch to the `Mscrm.HideOnModern` display-rule pattern?
15. Is reading the Default solution's publisher allowed for export, or should export also
    require `--publisher`?
16. Should the temporary solution's unique name carry a recognisable prefix so orphans
    (after a crash) can be found and cleaned up?
