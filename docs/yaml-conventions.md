# YAML conventions

This document describes design rules this tool's exported YAML (`*.table.yml`,
`*.view.yml`, `*.form.yml`) follows, and why. Two audiences:

- **Whoever builds the other direction** (`d365architect form build-xml`
  exists today and rebuilds FormXML from a `*.form.yml` file — see
  "Rebuilding FormXML" below; a live `form import` that pushes it back into
  Dataverse doesn't exist yet) needs to know exactly what an absent field
  means and how a converted structure maps back to its source shape —
  that's most of what's below.
- **Anyone editing the YAML by hand** needs the same thing, just surfaced
  where they'll actually see it: every rule here is also written into the
  field descriptions in `schema export`'s generated JSON Schema
  (`schema/*.schema.json`), so it shows up as a hover tooltip while editing
  a `*.table.yml`/`*.view.yml`/`*.form.yml` file in an editor with YAML
  language server support (this repo's `.vscode/settings.json` wires that up
  already) — not just here.

Nothing here is user-facing CLI documentation — see the root
[`README.md`](../README.md) for that.

## Rule 1: an absent field means "left at Dataverse's own default", never "unknown"

Every reader in this tool (`EntityJsonDefinitionReader`, `EntityXmlDefinitionReader`,
`ViewJsonDefinitionReader`, `FormJsonDefinitionReader`) follows the same
contract: if a value equals whatever Dataverse itself would use when nothing
was ever set, it's left out of the YAML rather than restated on every single
export. This keeps the common case readable, and it means a reader of the
YAML — human or, eventually, an import command — can trust that "not
present" always means one specific thing, never "we didn't check."

The shared helpers live in `DefaultValueConventions.cs`:

| Helper | Meaning |
|---|---|
| `RequiredLevelOrNull` | Omits `"None"` — Dataverse's default `RequiredLevel` for every column. |
| `TrueOrNull` | Keeps a flag only when `true`, for flags whose platform/common default is `false`. |
| `FalseOrNull` | The inverse — keeps a flag only when `false`, for flags whose common default is `true`. |

**For import**: an absent field in the YAML should translate to *not setting
that property* in the create/update request (or setting it to the specific
default value named below) — never treated as "the user didn't decide,
leave whatever's already there" for a field the export explicitly chose to
omit.

### Every field this applies to today

| Model | Field | Omitted when | Confirmed via |
|---|---|---|---|
| `AttributeDefinition` | `RequiredLevel` | `"None"` | Dataverse's documented column default |
| `AttributeDefinition` | `IsCustomField` | `false` | Platform default for a column |
| `EntityDefinition` | `IsActivity`, `HasActivities`, `HasNotes` | `false` | Documented defaults for a newly-created table |
| `ViewDefinition` | `QueryType` | `0` / "MainApplicationView" | `Microsoft.Crm.Sdk.SavedQueryQueryType`'s own naming — an ordinary system view is overwhelmingly the common case |
| `ViewDefinition` | `IsDefault`, `IsQuickFindQuery`, `IsUserDefined` | `false` | Common case for any single view |
| `ViewDefinition`, `FormDefinition` | `IsCustomizable` | `true` (**inverted** — see `FalseOrNull`) | Confirmed against every view/form exported this session: `true` with zero exceptions except a handful of genuinely locked-down internal system views/forms, which correctly still show `false` |
| `FormDefinition` | `Type` | `2` / "Main" | The systemform `type` option set's own documented labels — Main is the ordinary case |
| `FormDefinition` | `IsDefault` | `false` | Common case for any single form |
| `FormDefinition` | `FormPresentation` | Per form type (`FormPresentations.DefaultFor`): `1` / "AirForm" for a main, quick view, quick create or card form; `0` / "ClassicForm" for every other type (dashboards, dialogs, task flow forms and so on) | **Deliberately departs from Microsoft's documented column default of `0`** for the four AirForm types, to match the maker portal: a main form created in the portal gets `1`, and the unmanaged forms of those types in a sandbox environment are mostly `1`, while its dashboards, dialogs and task flow forms are all `0`. Import therefore writes the type's default when the key is left out, rather than leaving the column to the platform, so an existing classic main form whose YAML omits `formPresentation` is switched to modern (shown in the plan; write `formPresentation: ClassicForm` to keep it classic). Names match case-insensitively; an unknown one is refused, naming it |
| `FormDefinition` | `FormActivationState` | `1` / "Active" | Common case for any form actually in use (Inactive = an unpublished draft) |
| `FormControl` | `Disabled` | `false` | Common case — most controls are enabled |
| `FormControl` | `Visible` | `true` (**inverted** — see `FalseOrNull`) | Common case — most controls are visible; `false` confirmed live on 11 real fields across 5 forms |
| `FormTab`, `FormSection` | `Visible` | `true` (**inverted** — see `FalseOrNull`) | Same structural argument as `FormControl.Visible`: FormXML's `<tab>`/`<section>` `visible` attribute is `xs:boolean`, optional, no XSD default — a tab/section is shown unless deliberately hidden, so omission means visible. Previously not modelled at all (not just unstripped-but-present — genuinely absent from `FormTab`/`FormSection`), so a hidden tab/section silently came back visible on every export/import round-trip until fixed. |
| `FormControl`, `FormSection` | `ShowLabel` | `true` (**inverted** — see `FalseOrNull`) | Same story as `Visible` above, one attribute over: FormXML's cell-level and section-level `showlabel` is `xs:boolean`, optional, no XSD default — a label is shown unless deliberately hidden (common on a subgrid, which already has its own title bar). Also previously absent from both models entirely, so a hidden subgrid/section label silently came back shown on every round-trip until fixed. |
| `FormDisplayCondition` | `FallbackForm` | `false` | At most one form per table can be the fallback, so `false` is definitionally the common case across a table's forms as a whole, not just an observed majority |
| `FormControl` | `ColumnSpan`, `RowSpan` | `1` | FormXML's own `colspan`/`rowspan` attributes have no declared default, but `1` (no spanning) is overwhelmingly the common case; confirmed live on a single real form's 69 cells (64/69 `rowspan` and 63/69 `colspan` values were exactly `1`), with real, non-default spans (up to `rowspan="15"`, for a subgrid/timeline control deliberately laid out to occupy several otherwise-empty rows) shown whenever they occur |
| `FormControl` | `Parameters` (every boolean value inside it) | `false` | See Rule 3 below — a different, stronger argument than the others in this table |

**Not covered by this convention, deliberately**: `FormEvent.Active`, `FormEventHandler.Enabled`/`PassExecutionContext`. Every sample seen states these explicitly (always `true`), but with no observed unset or `false` case, there's no evidence for what omitting them would actually mean — so they're shown exactly as FormXML states them rather than guessed at.

## Rule 2: the YAML doesn't have to mirror the source format's own conventions — only be reconstructable from

When converting something structurally (right now, only a `FormControl`'s
FormXML `<parameters>` block — see `FormJsonDefinitionReader.ConvertToObject`),
this tool is free to reshape it however reads best, as long as import can
still derive the original from it. Concretely:

- An XML attribute converts to a plain key under an `attributes` map, e.g.
  `<QuickFormId entityname="account">` → `attributes: { entityname: account }`.
- An element's own text, when it also has attributes, converts to a `value`
  key alongside them.
- A repeated child element name converts to a YAML list.
- Element/attribute **names** are kept exactly as Dataverse names them (e.g.
  `RelationshipName`, `TargetEntityType`, `entityname`) — never re-cased or
  reworded, since guessing at word boundaries risks getting it wrong the same
  way guessing at a custom control's class id's meaning would (see Rule 4).
- A parameter value that is itself a double-encoded XML fragment (e.g. a
  quick view control's `QuickForms`) is parsed and converted the same way,
  recursively — but wrapped under a reserved `xml` key naming the
  fragment's own root element (e.g.
  `QuickForms: { xml: { QuickFormIds: { QuickFormId: ... } } }`), rather
  than merged in as if it were real structural children. Those two cases
  parse identically once the fragment's escaped text is unescaped and
  re-parsed as XML — the only way to tell them apart on the way back out is
  this marker. That distinction is worth keeping, not just cosmetic:
  Dataverse's own runtime expects `QuickForms`' value as escaped *text*, not
  literal XML structure, so writing the latter isn't just a schema
  nitpick — it was a real, confirmed `FormXmlWriter` bug (caught by a real
  `form build-xml` schema violation) before this marker existed.

This was a deliberate choice over the terser but cryptic `@name`/`#text`
XML-to-JSON convention (used by tools like Newtonsoft's `XmlNodeConverter`):
every key in this tool's YAML should read as a real word, not a sigil.

**For import**: reconstructing a `<parameters>` block from this YAML means
walking it back the other way — an `attributes`/`value` pair becomes an
element with that attribute and text; an `xml` key rebuilds its one nested
entry as a real element tree, then sets *that whole tree's own rendered
text*, re-escaped, as the current element's value rather than adding it as
a child; everything else becomes a child element named after its own key;
and a list becomes repeated elements with that name.

## Rule 3: a stripped `false` inside `parameters` is a special case, not the general rule

`FormControl.Parameters` (`ConvertToObject`) also drops any leaf value that
is literally `"false"` (case-insensitive) — including inside its
`attributes` map — while always keeping `"true"`. This looks like Rule 1,
but it rests on a different, narrower argument, and it's important import
understands why it doesn't extend further:

Every one of these parameters (subgrid, lookup, quick-view-collection
controls, ...) is declared in Microsoft's own FormXML XSD schema as
`type="xs:boolean" minOccurs="0"`, with **no XSD `default="..."`**. A boolean
has only two possible states — so when the element is entirely absent, it
has to mean one of `true`/`false`, and since there's no declared default, the
only value that makes the schema self-consistent is `false`. That means
*omitting* the element and writing it explicitly as `false` are the same
thing to Dataverse either way — so dropping a literal `false` here loses
nothing reconstructable. This was double-checked empirically too: aggregated
every boolean parameter value across every form exported in this session
(179 files) before applying it, and `false` was either unanimous or the
overwhelming majority for every one of them, with the rare `true` always
still shown.

**This reasoning is boolean-specific.** It's exactly why non-boolean
parameter values (`RecordsPerPage`, `TargetEntityType`, view/relationship
GUIDs, ...) are still shown unconditionally — there's no equivalent
"only two possible states" argument for a string, GUID, or number, and no
single documented default across the well-over-a-dozen control types these
parameters span. Guessing one there risks silently hiding real
configuration. **For import**: when a boolean parameter is absent from the
YAML, simply don't emit that XML element at all (don't write it as `false`
explicitly) — either is correct, but omitting matches what export itself
does.

**Exception: anything inside a `data-set` node.** The "omitted ≡ false, so
Dataverse can't tell the difference" argument above only holds for controls
the static FormXml.xsd actually governs. A `data-set`-wrapped block belongs
to a PCF custom control instead (e.g. `ActivityCalendarControl`'s
`data-set name="Calendar"`), whose dataset binding Dataverse validates at
import time against the control's own manifest, not this XSD — there,
a boolean node's structural *presence* can itself be meaningful, not just
its value. Confirmed live: a `data-set` missing `IsUserView` (present as
`false` on export, stripped by this rule, never restored) was rejected on
import with `The dataset 'Calendar' should contain ViewId, IsUserView, or
both nodes` — the node's presence is what tells Dataverse whether `ViewId`
refers to a system or a personal view, so dropping it isn't the no-op it is
for the XSD-governed controls this rule was validated against.
`ConvertToObject` tracks an `insideDataSet` flag through the recursion and
never strips `false` once inside a `data-set` node, for exactly this reason.

**Also exempt: an additional (PCF) control's `parameters`.** The same
manifest-validation argument applies to everything under a
`controlDescription`'s `customControl`, and there empty elements matter too,
not just `false`: they are kept verbatim (`ConvertToObject`'s
`preserveDefaults`; `false` stays, empty elements become `""`). Dropping them
was issue #36: Enum parameters (`type="Enum" static="true"`) with no value
were rejected on import (`0x80160028`), and a `value` block missing its empty
and `false` children imported successfully but made `GetClientMetadata`
return 502 for that form.

**`ModelFormControl` is the one control with confirmed defaults**
(`Models/ControlDefaults/`, see the `modify-exports-imports` skill), so it follows Rule 1 instead: its defaults are
omitted from the YAML and restored, in Dataverse's own order, on
`build-xml`/import. Microsoft documents none of this for `ModelFormControl`
(the nine-element `value` block is the classic Lookup control's parameter
set in the CRM 2016-era FormXml reference; the six Enum parameters are
undocumented), so the defaults are empirical: all 93 instances across 23
forms from three environments had the identical `value` block
(`FilterRelationshipName`, `DependentAttributeName`, `DependentAttributeType`,
`AvailableViewIds` empty; `AllowFilterOff`, `DisableQuickFind`,
`DisableViewPicker` `false`), `SaveMode` 0, and — on the 69 modern ones — the
six Enum parameters `false`. The other 24 (Microsoft's managed `msdyn_budget`
quick-create lookups) predate the six Enum parameters, so importing such a
form adds them, as the current form designer would. Any non-default value is
kept in the YAML. Re-run the survey before adding another control to that
list.

## Rule 4: capture verbatim, unstripped, when a default isn't confirmed yet

`TrueOrNull`/`FalseOrNull` (Rule 1) both require the stripped direction to
already be confirmed — against Microsoft's docs, or by aggregating real
samples, or (Rule 3) by a structural argument. Several boolean attributes
added to `FormTab`/`FormSection`/`FormControl` from a systematic XSD audit
(`availableforphone` at all three levels, a tab's own `collapsible`) don't
have that yet: no live sample has been seen with either value, so which
direction is "the common case worth omitting" genuinely isn't known. Rather
than guess (and risk repeating the exact mistake that made `IsUserView`,
tab/section `visible`, and cell/section `showlabel` real bugs — assuming the
wrong thing about what "omitted" means), these are modelled as plain
nullable booleans shown exactly as FormXML states them, present only when
the source XML actually sets the attribute at all, in either direction. Once
a live sample confirms one direction is overwhelmingly common, these are
candidates to move to `TrueOrNull`/`FalseOrNull` like their siblings.

## FormXML coverage audit

FormXML is large enough that "does the reader handle everything in it" isn't
answerable by inspection alone. This table is the result of walking
Microsoft's own published schema (https://learn.microsoft.com/power-apps/developer/model-driven-apps/form-xml-schema)
element-by-element against `FormJsonDefinitionReader`, then checking real
occurrence counts across every form exported from two different tables — a
standard one (`account`) and a custom one — in a live tenant, not just
spot-checked. Every row is one of: captured, or a documented, deliberate
decision not to — "accounted for" either way, never silently missing.

| FormXML element/attribute | Status | Real occurrences | Notes |
|---|---|---|---|
| `tabs`/`columns`/`sections`/`rows`/`cells`/`control` | ✅ Captured | every form | `FormTab`/`FormColumn`/`FormSection`/`FormControl` |
| `header`/`footer` (form-level) | ✅ Captured | common | `FormDefinition.HeaderControls`/`FooterControls` |
| `control`'s own `<parameters>` | ✅ Captured | every non-trivial control | Structural conversion, see Rule 2/3 |
| `controlDescriptions`/`customControl` ("add a component") | ✅ Captured | several forms | `FormControl.AdditionalControls`, see `FormAdditionalControl` |
| Cell `visible="false"` | ✅ Captured | 11 (5 forms) | `FormControl.Visible` |
| Tab/section `visible="false"` | ✅ Captured | confirmed live (a hidden tab) | `FormTab.Visible`/`FormSection.Visible` — genuinely missing (not just unstripped) until this was found live: a hidden tab silently came back visible on every export/import round-trip, since neither model had a place to hold it at all |
| Cell/section `showlabel="false"` | ✅ Captured | confirmed live (a hidden subgrid/section label) | `FormControl.ShowLabel`/`FormSection.ShowLabel` — same "genuinely missing" story as tab/section `visible` above, found the same way; a tab's own `showlabel` stays excluded (see the chrome-attributes row below) since hiding a tab's label isn't the same kind of content change |
| A section's own `columns` attribute (sub-column count) | ✅ Captured | 4+ sections | `FormSection.Columns` |
| Cell `colspan`/`rowspan` | ✅ Captured | 5 non-default spans on one real form (up to `rowspan="15"`) | `FormControl.ColumnSpan`/`RowSpan` — genuinely structural (how much visual space a control's cell occupies), not cosmetic; found via a live round-trip check, not the initial schema audit. The rows a `rowspan` covers come back as the designer writes them (an empty `<row />` per covered row in a single-column section, a shorter row in a multi-column one) and are never read as controls; a control written into a covered position is silently not rendered |
| `ancestor` | ✅ Captured | 6 forms | `FormDefinition.Ancestor` |
| `hiddencontrols` | ✅ Captured | 7 forms | `FormDefinition.HiddenFields`, including its own `relationship` attribute (`FormHiddenField.Relationship`) — previously only 2 of its 3 attributes were captured, `relationship` silently wasn't |
| Non-primary-language `<label>` entries (`languagecode`/`description`) | ✅ Captured | not yet seen on a live multi-language tenant, added defensively | `FormTab.Translations`/`FormSection.Translations`/`FormControl.Translations` — previously every translation but the primary (English/1033, or first) was silently discarded on export; genuine maker-authored text, not a stripped default, permanently lost on a multi-language tenant's every round-trip until this was found |
| The primary `<label>`'s own `languagecode`, when it isn't 1033 | ✅ Captured | not yet seen on a live non-English-base tenant, added defensively | `FormTab.LabelLanguageCode`/`FormSection.LabelLanguageCode`/`FormControl.LabelLanguageCode` — previously `form build-xml`/`form import` always wrote the primary label back tagged `languagecode="1033"` regardless of which language it actually came from, silently mislabeling it on a non-English-base tenant's every rebuild even though the text itself was preserved correctly |
| `availableforphone` (tab/section/cell) | ✅ Captured | not yet seen on a live sample, added defensively | `FormTab.AvailableOnPhone`/`FormSection.AvailableOnPhone`/`FormControl.AvailableOnPhone` — shown exactly as FormXML states it rather than defaulted/stripped like this file's other booleans: which direction is the common case at each of these three levels hasn't been confirmed live, so nothing is assumed |
| `control`'s own `isunbound`/`isrequired` | ✅ Captured | not yet seen on a live sample, added defensively | `FormControl.IsUnbound`/`IsRequired`, `TrueOrNull` (same direction as `Disabled`) — an unbound lookup or a form-level "Business Required" override are both the deliberate, uncommon case |
| A tab's own `collapsible` | ✅ Captured | not yet seen on a live sample, added defensively | `FormTab.Collapsible` — shown exactly as stated, not defaulted/stripped; unlike `showlabel`/`showbar`/etc. in the tab/section chrome row below, this is a real end-user interaction toggle (can this tab be collapsed at all), not a rendering hint |
| `DisplayConditions` (incl. `Role`/`Everyone`) | ✅ Captured | 21 forms | `FormDefinition.DisplayCondition` |
| `formLibraries` | ✅ Captured | 9 forms | `FormDefinition.Libraries` |
| `events` (form-level) | ✅ Captured | 11 forms | `FormDefinition.Events` |
| `events` nested inside a `<cell>` (field-level) | ✅ Captured | confirmed live | `FormControl.Events` — **not mentioned as valid there on Microsoft's own FormXML schema *documentation page***; found only by checking real data, not that page. The actual downloadable XSD already declares it correctly — see the callout below. |
| Dashboard tiles (`Visualization`/`SavedQuery`, not `<control>`) | 📝 Documented gap | every dashboard form | Not decomposed — see `FormDefinition`'s own doc comment |
| `Navigation` (related-record nav menu) | 📝 Documented gap | 11 forms | Real and non-trivial, but menu chrome rather than form content |
| `clientresources` (JS/CSS resource declarations) | 📝 Documented gap | 8 forms | Largely redundant with `events`'/`formLibraries`' own library references |
| Rare cell flags: `ischartcell`, `isstreamcell`, `istilecell` | 📝 Documented gap | 1 each | Legacy Interactive Service Hub artifacts |
| `RibbonDiffXml` (per-form command bar) | 📝 Documented gap | 0 | Its own large XML dialect; confirmed absent from every form checked, not just skipped |
| `formparameters`, `externaldependencies` | 📝 Documented gap | 0 | Confirmed absent from every form checked |
| A tab's own `tabheader`/`tabfooter` | 📝 Documented gap | 0 | Distinct from the form-level `header`/`footer` this tool already captures |
| Form root's own display attributes (`showImage`, `shownavigationbar`, `maxWidth`, `hasmargin`, `headerdensity`, `showinformselector`) | 📝 Documented gap | present on every form | Chrome/rendering settings for the form shell, not its content — same reasoning as the already-excluded `formpresentation` |
| Tab/section-level designer/rendering attributes (`locklevel`, `IsUserDefined`, `showbar`, `layout`, `celllabelalignment`, `celllabelposition`, `labelwidth`, `labelid`, `verticallayout`, `expanded`) | 📝 Documented gap | present on every tab/section | Same "chrome, not content" reasoning as the form root's own display attributes above, just at the tab/section level instead — extending that exclusion explicitly rather than leaving it implicit |
| A tab's own `showlabel` | 📝 Documented gap | present on every tab | Unlike a section's or a cell's own `showlabel` (now captured — see below), a tab's label is its own tab-strip entry; hiding it produces an unlabeled tab rather than a meaningful content change, so this stays grouped with the tab/section chrome attributes above |
| `control`'s own `indicationOfSubgrid="true"` | 📝 Documented gap | 3 (all subgrid controls) | Confirmed redundant with the control's own `classid`, which already identifies it as a subgrid — a designer-UI hint, not independent information |
| Cell `auto` (e.g. `auto="false"`) | 📝 Documented gap | 3, always alongside a spanning subgrid cell | Meaning unconfirmed — possibly whether the cell's span was auto-computed vs. manually set; no counter-example seen to guess from |
| `Handler`'s own `parameters` attribute (distinct from a control's `<parameters>` element) | 📝 Documented gap | every handler, always `""` | Same reasoning as `FormEvent.Active`/`FormEventHandler.Enabled` below: no observed non-empty value to show what omitting it would mean |

### Where the published schema itself turned out to be wrong

Microsoft actually publishes *two* different things that both get called
"the FormXML schema", and they don't agree with each other:

1. The prose [documentation page](https://learn.microsoft.com/power-apps/developer/model-driven-apps/form-xml-schema) — readable, but hand-maintained and, it turns out, incomplete.
2. The actual downloadable XSD (`FormXml.xsd` + its own `RibbonCore.xsd`/`RibbonTypes.xsd`/`RibbonWSS.xsd` includes), from the ["Schemas.zip"](https://learn.microsoft.com/power-apps/developer/model-driven-apps/edit-customizations-xml-file-schema-validation) download — the one this tool actually vendors and validates against (see `FormXmlValidator`, `Resources/FormXmlSchema/NOTICE.md`).

Three things this session originally found by checking real tenant data
against the *docs page*, since re-checked against the real XSD once it was
vendored for validation — two turned out to be the docs page's own gap, not
the XSD's:

- `controlDescriptions`/`customControl`'s `id` attribute is documented
  `use="required"` on the docs page; real forms have `customControl`
  entries with no `id` at all (only `name`/`formFactor`). **The real XSD
  already has this right** — `id` is declared `use="optional"`.
- A `<cell>` is documented as only ever containing `<labels>`/`<control>`;
  real forms nest a field-level `<events>` block directly inside one too
  (see the audit table above). **The real XSD already has this right
  too** — `FormXmlEventsType` is declared as a valid, optional child of a
  cell.
- A `<form>`'s root attributes documented on the page don't include
  `headerdensity` or `showinformselector`, both of which appear on real
  forms anyway. **This one genuinely is a gap in the real XSD as well**,
  confirmed by actually running a real form's FormXML through
  `FormXmlValidator`: `FormType`'s attribute list has no
  `xs:anyAttribute` wildcard to fall back on, so real, live
  Dataverse-produced FormXML fails strict validation against Microsoft's
  own official schema for these two attributes — through no fault of this
  tool's own output.

None of this is a reason to distrust either artifact generally — the real
XSD is still the authoritative source this tool validates against, and
still agrees with everything else this tool relies on (e.g. the
boolean-with-no-default argument in Rule 3) — just a reminder that "the
docs page doesn't mention it" and "the schema doesn't allow it" are two
different claims, and a `form build-xml` validation warning about
`headerdensity`/`showinformselector` reflects a real, pre-existing quirk of
Dataverse itself, not a bug introduced by rebuilding it through this tool.

**This specific pair of attributes — plus one other, narrower, confirmed
pattern — are the only violations safe to treat this way; it does not
generalize.** A different violation (an invalid child element inside a
control's `<parameters>`) was once assumed harmless on the same "schema vs.
real Dataverse output disagree sometimes" reasoning and turned out to make
Dataverse's own write-time validation reject the request outright with a
400 — see `FormXmlValidationMessage.IsKnownHarmless` and the "Every rebuild
is validated" section below for how that changed `form import`'s behavior.
The other confirmed-safe pattern (the Timeline control's
`UClientActivitiesConfigurationJSON`/`UClientNotesConfigurationJSON`, also
missing from the vendored XSD) is *also* an invalid-child-element-in-
`<parameters>` violation — the exact class of thing the previous sentence
just warned isn't automatically safe — so it's confirmed by the user's own
direct D365 admin knowledge of this specific pattern rather than (yet) an
actual live `form import`; see `IsKnownHarmless`'s own doc comment for that
distinction.

## Rule 4: raw platform identifiers are never guessed at

`AttributeDefinition`/`FormControl` keep some Dataverse identifiers as raw,
uninterpreted strings when there's no reliable way to do otherwise —
`FormControl.CustomControlId` (a custom/PCF control's own class id, a GUID)
is the clearest example: unlike `componenttype`/`queryType`/the systemform
`type` option set (each backed by a documented, authoritative Microsoft
reference — the SDK's own enum, or a table on a "Choices/Options"
reference page), there is no equally authoritative source enumerating
every control ever registered on a real tenant, and a wrong guess would
misrepresent real data rather than just under-describe it.

**Dataverse's own *standard* controls are the one exception, not a
contradiction of this rule** — a small, knowable set, now mapped to a
friendly name via `FormControl.Control`/`StandardFormControls` (e.g.
`SingleLineText`, `Lookup`, `Subgrid` instead of a raw GUID). What makes
this different from guessing: every entry was cross-checked against real,
live, Microsoft-published FormXML (not a docs page alone, and not a single
third-party tool's own internal table) before being trusted for a round
trip that writes back to a real form — see `StandardFormControls`'s own
doc comment for exactly which entries are confirmed that way versus
corroborated-but-not-personally-live-confirmed, and what was deliberately
left out rather than guessed (`BigInt` — no control exists, Dataverse
doesn't support it on forms at all; `UniqueIdentifier` — no control found
anywhere; Business Process Flow — its class id lives in a `workflow`
record's own Xaml, not `systemform` FormXML, so out of scope here by
construction).

A control is either one of Dataverse's own standard ones (`Control`) or
something else (`CustomControlId`) — never both, and this tool refuses to
guess which when it's ambiguous (see `FormControlValidator` below) rather
than picking one silently. **Legacy**: a `*.form.yml` hand-authored before
this split existed may still carry the older `classId` key directly —
still read, for compatibility, but never written; a fresh `form export`
always produces `control`/`customControlId` instead.

## Rebuilding FormXML (`form build-xml`)

`FormXmlWriter` (`d365architect form build-xml --input x.form.yml`) applies
every rule above in reverse to rebuild a `<form>` element from a
`FormDefinition`. Needs sign-in: before building anything, it looks the
form up live via `IFormXmlBuildService` — by the YAML's own `FormId` when
it has one (`IDataverseClient.TryGetSystemFormByIdAsync`), the same
preference `form import` already had, and for the same reason: several
forms can share a display name (confirmed live — a real table with three
forms all named "Information"), and only an id tells them apart. Table +
name (`TryGetSystemFormXmlAsync`) is the fallback, for a `*.form.yml`
exported before `FormId` existed. This was a real, reported gap, not a
hypothetical one: `build-xml` used to ignore `FormId` unconditionally even
when present, so it was the one command left unusable in exactly the
situation — duplicate names — where `FormId` matters most, forcing
reliance on `form import`'s own dry-run (which already preferred `FormId`)
as a workaround. A `FormId` that no longer resolves to anything (the form
was deleted) falls back to building fresh from just the YAML, same as a
table + name match finding nothing — never an error, consistent with this
command's own "never refuses for a missing form" design. Like `form
import`, a resolved id whose live table/name have drifted from the YAML's
own prints a warning (`ExistingSystemForm.BuildIdentityMismatchWarning`,
shared by both commands) rather than blocking — the id is still
authoritative.

**Two different modes, depending on what that lookup finds:**

- **The form already exists** (the common case — editing YAML for a form
  `form export` already produced): its current, live FormXML is the base
  document, and `FormXmlWriter.Write(form, existingRoot)` **patches** it
  (issue #58) rather than rebuilding anything. Each tab and section is
  matched by name (within its own tab first — real forms repeat section
  names across tabs), each cell by its control's id and occurrence (real
  forms repeat control ids too), each handler by function name and each
  library by name. A matched element is changed by a three-way merge:
  render it from the live form's own model and from the YAML, and apply
  only the difference between those two renders. Whatever the model
  doesn't capture — spacer cells, empty rows, a section's `labelwidth` or
  `celllabelposition`, a cell's `locklevel`, every id, attributes that only
  restate Dataverse's default — renders the same on both sides, so it never
  appears in that difference and stays byte-for-byte. A new tab or section
  is written out in full; a new field goes in a row of its own (appended
  when it's the last field, otherwise after the field before it), so no
  existing cell moves; a moved field carries its live cell with it, leaving
  a spacer behind when a cell to its right would otherwise shift. Anything
  live but missing from the YAML is **kept** unless `--allow-removals` is
  passed. An unedited export → build reproduces the live form exactly — the
  round-trip tests in `FormXmlRoundTripTests` prove it on a real,
  anonymised, heavily customised form. Everything else on that document — `Navigation`,
  `clientresources`, `RibbonDiffXml`, `formparameters`,
  `externaldependencies`, a tab's own `tabheader`/`tabfooter`, and the form
  root's own chrome attributes (`showImage`, `headerdensity`, ...) — is
  never looked at, so it survives untouched. This is the mechanism, not
  just an aspiration: every one of those was a real, documented gap in the
  from-scratch approach this tool used before; patching a live document
  closes all of them at once, for the simple reason that closing them no
  longer means modeling them — it means not touching them.
- **The form doesn't exist yet** (`TryGetSystemFormXmlAsync` returns
  null — a brand-new form this YAML describes but that hasn't been created
  in Dataverse): falls back to building a `<form>` from scratch, exactly as
  before. The "documented gap" list above still applies in full here, for
  the unavoidable reason that there's no live document to preserve those
  features from.

**From local files, with no sign-in** (`form export --from-xml`, `form
build-xml --base`, issue #59): the base document can be a local FormXML file
instead of the live form — a solution export (`forms/systemform/form`) or a
bare `<form>` (`FormXmlFile`). The export wraps the file's `<form>` in the
same shape the Web API returns and runs it through the same
`FormJsonDefinitionReader`, so it yields the same YAML as a live export. The
build patches onto the file exactly as it would onto the live form, and a
solution-export base keeps its wrapper byte-for-byte (`FormXmlFile.ReplaceForm`
splices the text rather than re-serializing). `FormXmlComparer` then reports
every difference between the base and the output — nothing is ignored except
whitespace, attribute order, namespace declarations and the XML declaration —
which is how the round trip is tested against real, anonymised forms in
`D365 Architect.Tests/Fixtures/FormXml`.

**Dashboards are still refused outright either way** — not just in the
from-scratch case. A dashboard's tiles (`<Visualization>`/`<SavedQuery>`)
live *inside* `<tabs>` and this tool never decomposes them, so it doesn't
vouch for a rebuild of one either way.

**What this still doesn't do**: write anything back into Dataverse. `form
build-xml` only ever reads (the lookup) and writes a local file — the
actual create/update call is `form import`'s job (see below), and
`build-xml` is never a required step on the way there: import does its own
independent retrieve-and-patch rather than calling into or depending on
this command in any way. `build-xml` exists for a human to inspect and
validate what would get built, on demand, not as plumbing.

**Every rebuild is validated against Microsoft's own FormXML schema**
(`FormXmlValidator`, see `Resources/FormXmlSchema/NOTICE.md` for exactly
which files and where they came from) before being written. `form
build-xml` itself only ever writes a local file, so every violation is
printed and the file gets written regardless of what it finds — there's
nothing live at stake for this command to gate on. **`form import` is
different: it refuses to import at all when a non-confirmed-safe violation
is found**, unless `--allow-schema-violations` is explicitly passed (see
below) — the two commands share the exact same `FormXmlValidator` call and
the exact same `FormXmlValidationConsole` rendering, but only one of them
actually writes to a live environment, and only that one enforces anything
off the back of what it finds.

That split exists because of a real, live-confirmed incident, not
speculatively: a violation ("the element 'parameters' has invalid child
element 'X'") was once treated the same non-blocking way as the
`headerdensity`/`showinformselector` case above, on the same "the schema
and real Dataverse output disagree sometimes" reasoning — except this one
wasn't actually safe, and a real `form import` attempt failed with a raw
Dataverse 400 (`0x80048425`, "does not conform to the required schema").
So `FormXmlValidationMessage.IsKnownHarmless` is deliberately narrow: true
only for the specific, confirmed-safe `headerdensity`/`showinformselector`
pattern and the Timeline control's
`UClientActivitiesConfigurationJSON`/`UClientNotesConfigurationJSON`
pattern, text directly inside a control's `<parameters>` (PhoneNumberControl,
ValidatedFieldControl, BusinessCardReader), and a Quick View control's
`HideQuickFormBorder` child, never inferred for anything that merely looks
similar. The Timeline pattern *is* the same "invalid child element inside `<parameters>`"
shape that failed live in the incident two paragraphs up, which is
precisely why it's confirmed by the user's own explicit, direct D365 admin
confirmation rather than assumed by analogy to the first pattern. `form
import` treats every other violation as blocking by default, and
`FormXmlValidationConsole` prints a confirmed-safe one in yellow, everything
else in red, so the distinction is visible at a glance before you ever
reach `--allow-schema-violations`.

**A second, different incident showed the same gap exists the other
direction too — a missing attribute, not an extra element, and one the XSD
never checks at all.** A control with no `classid` failed live with a
different, non-schema Dataverse error (`0x80040203`, "The class id cannot
be null for control element..."): `classid` isn't declared required by the
FormXML XSD (so `FormXmlValidator` alone would never flag its absence),
but Dataverse's write-time validation requires it anyway on every real
control checked. `FormControlValidator` catches this specifically —
walking every control on the form and flagging any with no `ClassId`,
*unless* the existing live control with that same id also has none (the
same "don't block on a value nobody's actually trying to change" carve-out
as the Precision/MaxLength case above, so an untouched classid-less
control isn't flagged every time something *else* on the form changes). `FormControlValidator` also catches two purely local mistakes
that don't need Dataverse at all to know are wrong: `control` and
`customControlId` both set on the same control (mutually exclusive — see
Rule 4), and a `control` value that isn't one of `StandardFormControls`'
recognized names (almost certainly a typo, since a real one only ever
comes from a fresh `form export` in the first place). All three findings
are `FormXmlValidationMessage`s, merged straight into the same list
`FormXmlValidator` produces — so they get the identical
`IsKnownHarmless`-gated blocking treatment, no separate mechanism needed.

Each violation (`FormXmlValidationMessage`) also carries .NET's own
`XmlSeverityType` (`Error`/`Warning`) alongside the message — checked
empirically across every violation shape seen so far (an undeclared
attribute, an invalid child element, incomplete content, an invalid choice
member): all of them come back `Error`. `Warning` is reserved for a small
set of lax-wildcard cases this schema's own structure doesn't seem to hit
anywhere this tool's output reaches, so it may never actually appear in
practice — exposed anyway since .NET is the authority on it, not a guess.
Deliberately **not** what `IsKnownHarmless` is based on, though: both the
confirmed-safe case and the confirmed-*unsafe* one that prompted this whole
split come back as the identical `Error` severity, so severity alone was
never a safe signal for whether Dataverse will actually reject the write —
only the specific, named pattern is. It also carries a `Snippet` of the
offending FormXML plus a `SnippetCaretOffset` into it, so both commands can
point at the exact spot rather than just printing a line/column pair —
deliberately an offset for the *caller* to highlight (inline, inverse
video) rather than a second line of spaces-and-a-caret baked into the
snippet itself: FormXML is always one very long line, a console can wrap
that onto several display lines, and a separate caret line's alignment
would silently break the moment that happens, while an inline highlight
travels with the character regardless.

**Record-level fields aren't FormXML's job.** `Name`, `Description`,
`Type`, `IsDefault`, `FormActivationState`, and `IsCustomizable` live on
the `systemform` record itself (`GetFormDefinitionsJsonAsync`'s own
columns), not inside the `formxml` blob — `FormXmlWriter` correctly
doesn't touch them, and a future import step would set them as separate
properties on the same create/update request that carries the rebuilt
`formxml`, not encode them into the XML somehow.

**Ids this tool never captured are synthesised deterministically.** A
tab/section/cell's own GUID, a control's `uniqueid`, a library's
`libraryUniqueId`, and a handler's `handlerUniqueId` were never round-tripped
in the first place (see the "Deliberately excluded" notes on the relevant
models) — there's no original value to restore. Rather than
`Guid.NewGuid()` on every call, `FormXmlWriter.DeterministicGuid` derives
each one from stable, human-authored data (a tab's name/label, a control's
own id, ...), the same idea as a name-based UUID (RFC 4122 §4.3). This
means re-running `build-xml` on unchanged YAML produces byte-identical
FormXML — useful for diffing, and for not making every apply look like a
change even when nothing did.

**A tab or section can genuinely have no `name` attribute at all** (a real
"Card" form's tabs, confirmed live) — only a `label`. `FormXmlWriter` never
invents one to fill the gap; the fallback used for id-seeding (falling back
to the label, then a fixed placeholder) is never written out as the actual
`name` attribute unless the source data had one. An earlier version of this
code got this wrong (synthesized `name: tab_1` into a tab that never had a
`name` at all) — caught by round-tripping every form exported this session
back through the reader afterward and diffing the result against the
original, not by inspection.

**Verified, not assumed**: every non-dashboard form exported from two
tables in a real tenant this session round-trips byte-identical
(`FormDefinition` → YAML → `FormXmlWriter.Write` → wrapped as a fake
`systemforms` response → `FormJsonDefinitionReader` again → YAML again),
except for one confirmed, harmless, and documented wrinkle — see
`FormXmlWriter`'s own doc comment on `PopulateParameterElement` for exactly
what it is and why it doesn't lose anything.

## Importing FormXML (`form import`)

`IFormImportService`/`FormImportService` (`d365architect form import
--input x.form.yml [--yes]`) writes a `*.form.yml` file's rebuilt FormXML
back into Dataverse — directly from the YAML. It does **not** call `form
build-xml` or `IFormXmlBuildService` first, and never shares a call path
with either: it does its own independent lookup and its own
`FormXmlWriter.Write(form, existingRoot)` call. This was a deliberate
design choice, not an oversight: `build-xml` is a standalone tool for a
human to inspect and validate what would get built, on demand — never
plumbing something else is required to route through.

**Looks the form up by `FormId` when the YAML has one** (`IDataverseClient.
TryGetSystemFormByIdAsync`) — the ordinary case for anything that's been
through `form export` since `FormId` was added. An id can't go stale or
ambiguous the way table + name can (a rename, or two forms sharing a name —
see `AmbiguousSystemFormException`), so once present it's what's actually
imported onto; `Entity`/`Name` become purely informational at that point.
Without a `formId` (a `*.form.yml` exported before `FormId` existed, or
hand-written), the lookup is table + name + `type` (`IDataverseClient.
FindSystemFormsAsync`; `type` absent = Main). If the id resolves to
a form whose live table/name no longer match the YAML's own `Entity`/
`Name` — copied into the wrong file, or renamed live since export — a
warning is printed before the diff; it doesn't block, since the id is
still authoritative, but it's worth a second look. A `FormId` that no
longer resolves to anything (the form was deleted) throws
`FormNotFoundException` with that id in the message, distinct from the
table + name variant of the same exception.

**Creates a form that matches nothing.** Without a `formId`, the match is
table + name + `type` (`type` absent = Main), not name alone: a new custom
table's main, card and quick view forms are all named "Information"
(confirmed live), so a name can't tell them apart. No match creates the
form (`IDataverseClient.CreateSystemFormAsync`): `POST systemforms` with
`name`, `objecttypecode`, `type` (the option-set integer), `formxml`,
`formpresentation` (the file's `formPresentation`, or the default for the
form's type — see the Rule 1 table), and `description` when the file gives one. `--solution` adds the
`MSCRM.SolutionUniqueName` header. Learn gives no worked example for a form
create, so the minimal body is confirmed only by live use: a `solution import`
created three new main forms this way. The preview shows it as `+ form '<name>'
(main, create)`, and the post-write message says "created" rather than
"updated". Several matches are refused (`AmbiguousSystemFormException`, listing
the candidate ids to use as `formId`). A `formId` that matches nothing is
`FormNotFoundException` and never creates a form. A `type` that isn't one of
Dataverse's is refused. A dashboard is refused outright, same as `build-xml`,
for the same reason (`FormXmlWriter` itself refuses).

**Sets the form's presentation.** On a create, `formpresentation` goes in the
body above (confirmed live: a form created with `1` reads back as `1` at once).
On an update, the live `formpresentation` is compared with what the file asks
for (`formPresentation`, or the default for the form's type), and a difference
is a change in its own right: the plan shows `~ formPresentation: ClassicForm
-> AirForm` even when the FormXML is identical, `--whatif` included, and the
apply writes it with a separate `PATCH systemforms(id)` of `formpresentation`
alone (`IDataverseClient.UpdateSystemFormPresentationAsync`), never inside the
FormXML write. Confirmed live that the PATCH lands as an unpublished change,
like a FormXML write: `RetrieveUnpublished` reads the new value while a plain
read still returns the old one. `form import` publishes the table after the
write unless `--no-publish`, and confirmed live that the publish makes the new
value the published one: after the import, a plain read returns the new value.

**Matching by name + type can reach an auto-made form.** Because the match is
name + type, a file for a new table that names "Information" with the type of
one of the three auto-made forms updates that form rather than creating a new
one. Setting `formId` is the way to say which one is meant.

**"Must have a way to check differences between client and server"** (this
feature's own originating requirement) is `TextDiff`, applied to the live
FormXML exactly as Dataverse returned it (`FormImportPreview.ExistingComparableFormXml`,
only its formatting normalised) against what's about to be written.

This used to diff a *rebuild* of the live form instead, because the writer
regenerated every id and the raw diff was a wall of noise. Rebuilding both
sides cancelled the noise out — and also cancelled out everything the
writer lost (spacers, section label settings, header layout), so a form
could be damaged behind a clean-looking diff. That is how issue #58 went
unnoticed. Now that the writer patches rather than rebuilds, unchanged
content is byte-identical and the diff is against the real thing.

Before anything is written, `FormPatchVerifier` splits every difference
into what the YAML asked for and what it didn't. It works out on the model
which controls, sections, tabs, header/footer and form-level blocks the
YAML changed (or added, moved or dropped), then attributes each difference
to the nearest of those that contains it. A difference outside them — a
dropped spacer in an untouched section, a regenerated id, a header the YAML
left alone — is **unexpected**, printed, and blocks the import unless
`--allow-unexpected` is passed: it's a bug in this tool, not the user's
edit. What is live but missing from the YAML (and not simply moved) is
listed as `~ would remove ...` and kept, or removed with `--allow-removals`. Both sides
are pretty-printed (one element per line) purely for this display; the
actual payload sent to Dataverse is untouched by that. Only the changed
lines plus a couple of lines of context are shown, not the whole document.
If the two sides are identical (`FormImportPreview.HasChanges` is false),
nothing is written, nothing is asked and validation is skipped — confirmed live to actually be
true in practice for an unedited file on a real, complex form, not just in
a minimal test case.

**Be precise about what this diff does and doesn't catch**: it compares the
live document against what's about to be written, not against what the live document looked like when this YAML was
last exported. It will not by itself notice "someone else changed this
form after I exported it, before I imported my own change" — only that the
live document currently differs from the rebuild, which could be *because*
of that concurrent change just as easily as because of your own edits,
with no way from this diff alone to tell which. Catching that specifically
would need tracking a version marker (e.g. `modifiedon`, or an ETag via
`If-Match`) at export time, which this tool doesn't do yet. What the diff
*does* reliably catch: every meaningful change about to happen — which is
still the concrete, useful half of "checking differences", just not the
whole of it.

**Labels a file leaves out aren't a change.** Dataverse fills in a cell's
`<labels>` from its column's display name on save when the cell was written
without one, so a file that leaves `label` out would diff on every run. The
live side drops only those auto-labels, and only for cells the file leaves
unlabelled (`FormImportService.WithoutLabelsTheFileLeftOut`). A label the file
does give is still compared. The consequence: deleting a `label:` from an
exported form reads as "no change", so the import writes nothing and the live
label stays as it is. (Whether a label removed from a file should ever be
removed live is not decided; it is not done.)

**Confirmation is the default, not an afterthought.** Unless `--yes` is
passed, `form import` shows the diff and every `FormXmlValidator` finding
(same rendering as `build-xml`, factored into `FormXmlValidationConsole` so
both commands render it identically) and asks before writing anything,
defaulting to "no" if you just press Enter — deliberately the safer
default for a command that overwrites live configuration in a real
Dataverse environment.

**Before that prompt is even reached, though: a non-confirmed-safe
violation refuses the import outright** (exit code 1, no prompt at all)
unless `--allow-schema-violations` is passed — see "Every rebuild is
validated" above for exactly which violations are exempt from this and
why. `--yes` alone does not bypass it; skipping the confirmation prompt and
accepting a real risk of a raw Dataverse 400 are deliberately two separate
opt-ins; this actually happened via `form build-xml`/`form import`'s shared
validator being trusted as informational-only under the same reasoning as
the `headerdensity` case, which turned out only to hold for that one case.

**Publishes after writing.** `UpdateSystemFormXmlAsync` only patches the
`systemform` record's `formxml` column — Dataverse customizations still
need publishing separately before end users see the change. `form import`
does that itself, for a created form as well as an updated one: `FormImportService.ApplyAsync` follows the write with a
call to `IDataverseClient.PublishEntityAsync`, the `PublishXml` action
against the form's owning table. There's no finer-grained way to publish a
single `systemform` on its own — confirmed against Microsoft's own docs for
`PublishXmlRequest.ParameterXml`: the `<entities><entity>` node only ever
takes a whole table's logical name (the one per-record exception,
`<dashboards>`, is a different, dashboard-only node that doesn't apply
here) — so "publish the form" necessarily means publishing everything on
its table (forms, views, ribbons, attributes alike), not just the one form
that changed. `preview.Entity` carries the table this publishes: the live
one when the form was resolved by id (`ExistingSystemForm.EntityLogicalName`),
falling back to the YAML's own `Entity` otherwise — see
`FormImportPreview.Entity`'s own doc comment.

## Importing views (`view import`)

`IViewImportService`/`ViewImportService` (`d365architect view import
--input x.view.yml [--yes]`) is the `form import` counterpart for views —
same shape (preview → diff → validate/plan → confirm → apply), but
genuinely simpler, for one structural reason: a view's FetchXml/LayoutXml
are kept **verbatim** (see `ViewDefinition`'s own doc comment), never
decomposed and rebuilt through a writer. There's no id-resynthesis to
cancel out, so the diff compares `ExistingFetchXml`/`ExistingLayoutXml`
against the local YAML's own values directly — pretty-printed purely for
the display, same as form import's XML, but with no canonicalization step
needed first.

**`savedQueryId` picks the target view.** `view export` writes the view's
`savedqueryid` as the top-level `savedQueryId` key (omitted when absent).
Import resolves by that id when present (`TryGetSavedQueryByIdAsync`); an id
that no longer exists throws `ViewNotFoundException`, as form import does,
and never falls back to the name. An id from a view on another table throws
`ViewIdentityMismatchException` (`ViewImportService`'s by-id check). Without it,
an ambiguous table + name still throws `AmbiguousSavedQueryException`, whose
message tells the user to add `savedQueryId` and lists the candidate ids.

**A changed `view` name renames the view.** When the by-id lookup finds a view
whose live name differs from the YAML's `view`, `ViewImportPreview.IsRename` is
true and the plan prints `name: 'old' -> 'new'`. The name counts toward
`ChangeCount`, so it's confirmed like any other change and goes in the same
`UpdateSavedQueryAsync` PATCH as the other fields, with `name` set. Compared
ordinally, so a change of case is a rename too. Before the write,
`BuildDuplicateNameWarningAsync` (`IDataverseClient.FindSavedQueryIdsByNameAsync`)
warns when another view on the table already has the new name; the rename still
goes ahead, since Dataverse allows duplicate view names. Confirmed live:
Dataverse accepts `name` on a `savedquery` PATCH and keeps the id
(`ViewRenameLiveTests`). Without a `savedQueryId` there's nothing to rename: a
table + name lookup that finds nothing is a create, not a rename.

**`solution import` refuses a `savedQueryId` in more than one file.**
`solution export` names a view's file after the view and never removes the
old one, so exporting again after a rename leaves both: the new file previews
as unchanged and the old one as a rename back. Before anything is confirmed,
`SavedQueryIdConflictCheck` reads the id from every view file of the run and
fails every file that shares one, matching names included (one must be a stray
copy), with `DuplicateSavedQueryIdException` naming them all. `view import`
takes one file, so it can't hit this.

**Only four fields are ever written on an update**: `Name` (only when renamed,
above), `Description`, `FetchXml`, `LayoutXml`. `QueryType`/`IsDefault`/
`IsQuickFindQuery`/`IsUserDefined`/`IsCustomizable` are all documented on
`ViewDefinition` itself as fields applying a YAML file back doesn't change
(setting the default view, for one, needs a dedicated qualifying action, not
a plain field write) — import respects that boundary rather than attempting a
guess at any of them.

**Creates a view that matches nothing.** Without a `savedQueryId`, a table +
name match that finds nothing is a create (`ViewImportService.ApplyAsync`,
`IDataverseClient.CreateSavedQueryAsync`): `POST savedqueries` with `name`,
`returnedtypecode` (the table), `fetchxml`, `layoutxml`, `querytype` 0 and
`description` when given, per Microsoft's "Customize Views in Model-driven
Apps" (Create views). `--solution` adds the `MSCRM.SolutionUniqueName`
header. Only a public view can be created, so a `queryType` other than
`MainApplicationView` is refused. A create needs `columns` or a raw
`layoutXml`, and a raw `layoutXml` needs a `fetchXml`. A `savedQueryId` that
matches nothing is `ViewNotFoundException` and never creates. Confirmed live:
a `solution import` created nine views this way (All, Active and Inactive on
each of three tables), and a view created on `account` with `--solution` was
added to that solution as component type 26. Created views are published like
changed ones; see "Publishing" below.

**`columns:` builds the layout.** Instead of a raw `layoutXml`, a hand-written
file may list `columns`: plain names, or `{name, width}` entries (width defaults
to 150, `ViewImportService`'s `DefaultColumnWidth`). `ViewColumn` and
`ViewColumnYamlTypeConverter` read both shapes, and the schema marks the
plain-string form with `SchemaPlainStringShorthandAttribute`. The generated
`layoutXml` is a `resultset` grid whose `jump` is the table's primary name
column and whose row `id` is its primary id column (`EntityIdentity`, from
`IDataverseClient.TryGetEntityIdentityAsync`). The grid's `object` is the
table's live type code, which is also corrected on a raw `layoutXml` that
carries a different one (an export from another environment). A listed column
the FetchXML doesn't query is added as an `<attribute>`, since a shown but
unqueried column renders blank. With no `fetchXml` on create, a minimal
`<fetch>` for the table is used. The file's own mistakes are refused before
any call: `columns` with `layoutXml`, an empty list, and a name listed twice.
If the table isn't live, the import stops and says to run `table create` first.

**Comparison rules (re-import is quiet).** Dataverse changes two things on
save, so the diff ignores them when the file leaves them out.
`ComparableExistingFetchXml` drops the `savedqueryid` attribute from the live
`<fetch>` root when the file's own `<fetch>` lacks it (an exported file keeps
it and compares as written). Cell labels are the same case on a form (see
the form section). Consequently a hand-written view re-imports as unchanged.

A local field that's null means "don't touch this", never "clear it" — confirmed in
`IDataverseClient.UpdateSavedQueryAsync`'s own contract, and mirrored in
`ViewImportPreview.HasChanges`, which only compares a field when the local
YAML actually has a value there.

**Publishing.** Dataverse publishes a view with its table, so once a view is
created or updated `view import` runs `PublishEntityAsync` on `preview.Entity`
(`ImportRunner`, straight after the apply, with no second prompt). Nothing is
published when nothing was applied (no changes, declined, `--whatif`), and
`--no-publish` skips it. A confirmed live publish succeeded; a change written
with `--no-publish` isn't visible to `view export` until the table is
published.

## Importing tables (`table import`)

`ITableImportService`/`TableImportService` (`d365architect table import
--input x.table.yml [--yes]`) is the largest and riskiest of the three
import commands, for a structural reason none of the others have: a
table isn't one XML blob or one record's few fields — it's the table
itself (a handful of properties) plus an open-ended list of columns, each
of which needs its own Dataverse-defined, type-specific create/update
shape to write at all. Confirmed against Microsoft's own documented
Web API examples before writing a line of code, not guessed — getting an
attribute metadata shape wrong risks actually damaging a live table's
schema, a categorically worse failure mode than a malformed form or view.

**Update is a full-object PUT, not a partial PATCH** — confirmed directly
from Microsoft's own docs: *"You can't use the PATCH method to update data
model entities... you must use the PUT method... and be careful to include
all the existing properties that you don't intend to change."* This
applies to both a table's own metadata and each column's. `table import`
handles this the same way `FormXmlWriter` handles FormXML: fetch the
attribute/entity's full, live representation first (`GetAttributeMetadataJsonAsync`/
`GetEntityMetadataJsonAsync`), mutate only the fields this tool tracks *in
place* (`AttributeMetadataJsonBuilder.ApplyUpdateFields`), and PUT the
whole thing straight back — never a freshly-built partial object that
could silently drop something Dataverse already had on file. `MSCRM.MergeLabels:
true` is sent on every entity/attribute PUT so an edited display name
doesn't wipe out other languages' labels this tool never touched (a
documented Dataverse gotcha: that header's absence defaults to overwriting
them).

**"PUT the whole thing straight back" needs one more thing Dataverse doesn't
give you for free: an explicit `@odata.type` on the body itself.** The
type-cast GET URL (`.../Microsoft.Dynamics.CRM.{Type}AttributeMetadata`)
tells Dataverse how to *read* the response, but that context never comes
back as part of the response body — the same gap
`GlobalOptionSetDefinitions`' update hit first (see "Global choices"
below). Left unset, Dataverse falls back to resolving the concrete subtype
some other way and then rejects whichever of that type's own properties
don't belong on whatever it fell back to — confirmed live on both Boolean
(rejected `DefaultValue`) and Picklist (rejected a handful of
formula-column properties, one at a time, since Dataverse stops validating
at the first bad property it finds). `AttributeMetadataJsonBuilder.ApplyUpdateFields`
sets `existing["@odata.type"] = $"Microsoft.Dynamics.CRM.{attribute.Type}AttributeMetadata";`
as its very first line, matching the same expression `BuildCreateBody`
already uses on create, and that alone resolved both cases live with no
per-property stripping needed. Not independently re-verified for every
other updatable type, but there's no reason to expect this more explicit
body would regress any of them.

**Fifteen column types can be updated; ten of those can also be created** —
see `AttributeMetadataJsonBuilder.SupportedTypes`/`CreatableTypes`.
Updatable: `String`, `Memo`, `Integer`, `BigInt`, `Decimal`, `Money`,
`DateTime`, `Boolean`, `Picklist`, `MultiSelectPicklist`, `Owner`, `Lookup`,
`Customer`, `State`, `Status`. Creatable via a plain attribute POST: all of
those except `Owner`/`Lookup`/`Customer`/`State`/`Status` — see the next two
sections for why each of those five is created a different way, or never at
all. Still deliberately excluded entirely:
- **`Double`** has no officially documented create-*or*-update-body example
  anywhere Microsoft's own Web API docs could confirm one — every other
  type here is backed by a real, verbatim example; guessing at the one that
  isn't, for an operation that edits a live table's schema, isn't a risk
  worth taking.
- Anything else (`Uniqueidentifier`, `PartyList`, `File`, `Image`,
  `EntityName`, `ManagedProperty`) simply hasn't been investigated.

**`BigInt` is listed as updatable above, but updating an existing one is
refused (`AttributeChangeValidator`) — confirmed live that Dataverse's
attribute PUT never actually applies the change.** Creating a BigInt column
works fine (its own documented create example has no `MinValue`/`MaxValue`,
confirmed rather than an oversight — see `AttributeMetadataJsonBuilder.BuildCreateBody`'s
own `BigInt` case), but updating one afterwards — `DisplayName`,
`Description`, and `RequiredLevel` were each tested individually — returns
`204` (success) and doesn't even bump the column's own `ModifiedOn`, yet the
GET straight after shows the original value, unchanged, every time. Verified
with a hand-built minimal PUT cloned directly from the same GET response
this tool itself reads, bypassing this tool's own request construction
entirely, to rule out anything on this side of the write — and re-checked
after a full table publish, which made no difference either (so this isn't
the same "needs publish to be visible" gap `systemforms`/`savedqueries`
have — see "Importing FormXML" and "Importing views" above; the write
itself never takes effect at all here, publish or not). No Microsoft Learn
page documents this restriction explicitly — `BigIntAttributeMetadata`'s own
reference page lists `PUT` as a supported operation with no caveat — so
treat it as a confirmed-live platform quirk specific to this one type, not
a citation. This tool refuses the update up front (an `Invalid` plan,
same mechanism as an immutable `Type`/`SchemaName`/`Targets` change) rather
than ever claim "Imported." for a write that silently never took effect.

### Rich text and auto-number columns

**Rich text Memo.** `format: RichText` on a Memo creates a rich text column:
the create body sends `FormatName: { Value: "RichText" }` (see
`MemoFormats`). The legacy `Format` property can't express it, so a rich
text column reads back as `Format: Text` and only `FormatName` says
`RichText`. `format: TextArea` (or no format) creates a plain Memo as before.
Any other Memo format is refused, not created as a plain Memo.

- Export reads rich text from `FormatName`, so `table export` writes
  `format: RichText`. Exports made before this support existed wrote a rich
  text column as `format: Text`; importing one of those against the live rich
  text column is refused, and the message says to re-export.
- Switching an existing Memo between plain and rich text is planned as
  `invalid` and never attempted. Create a new column instead.
- An update never writes a Memo's format, so an unchanged rich text column
  stays rich text.

**Confirmed live** (personal test environment, 2026-10-26): a rich text
column created through the Web API read back as `Format: Text`,
`FormatName: RichText`; `table export` then wrote `format: RichText`, and
`table import --whatif` on that export reported no changes. A `table import`
in default transaction mode created a rich text Memo with `MaxLength: 100000`.

**Auto-number String.** `autoNumberFormat` (e.g. `DATA{SEQNUM:6}`) on a String
column makes it an auto-number column. It's sent as `AutoNumberFormat` on the
create (with `FormatName` left as Text), on an update of an existing Text
column, compared against the live value, and written by export. It's refused
on any non-String column and alongside any non-Text format. The tool doesn't
validate the format string itself; Dataverse doesn't either at create time, so
a bad format only fails when the first record is saved.

**Auto-number seed.** `autoNumberSeed` (an integer; needs `autoNumberFormat`)
sets the first number the column will use, via the unbound
`SetAutoNumberSeed` action (`IDataverseClient.SetAutoNumberSeedAsync`). It is
only sent in the run that creates the column: in the same changeset, straight
after the create, by default, or as its own request after the create with
`--no-transaction`. On an existing column it is never sent. The plan says
`seed ignored — column already exists` as a warning, even when the column is
otherwise Unchanged. The reason it's create-only: the seed is per environment
(a solution doesn't carry it), and calling it again resets the counter, which
risks duplicate numbers. Without a seed, sequences start at 1000. Export never
writes `autoNumberSeed`. The create line in the plan reads
`+ col (create, auto-number seed N — this environment only)`.

**Confirmed live** (same environment, 2026-10-26): a default-transaction
`table import` created a rich text Memo and a String with
`autoNumberFormat: DATA{SEQNUM:6}` and `autoNumberSeed: 1` in one changeset,
so Dataverse accepts `SetAutoNumberSeed` in the same changeset as the create.
The first record got `DATA000001`. An existing column's format changed from
`MSUM{SEQNUM:6}` to `MSUM{SEQNUM:8}` in the same changeset, and without a seed
its next value was `MSUM00001000`. Re-importing the same file (still with
`autoNumberSeed: 1`) showed the seed-ignored warning and did not reset the
counter: the next record got `DATA000002`.

### Boolean and Choice (Picklist/MultiSelectPicklist)

Both need an `OptionSet` — the actual choice values — which Dataverse only
returns via a separate, per-attribute, type-cast request
(`IDataverseClient.GetAttributeOptionSetJsonAsync`, `?$expand=OptionSet,
GlobalOptionSet` on top of the same type-cast URL `GetAttributeMetadataJsonAsync`
already used for updates), never on the bulk `Attributes` query every other
column reads from. `AttributeOptionSetFetcher` runs that request once per
option-bearing attribute (`EntityJsonDefinitionReader.OptionSetTypes` —
`Boolean`/`Picklist`/`MultiSelectPicklist`/`Status`/`State`) ahead of
`EntityJsonDefinitionReader.Read`, for both `table export` and `table
import`'s own re-read of the live entity.

**Reading a live MultiSelectPicklist column back has its own confirmed
quirk, the mirror image of the create-side one below**: its `AttributeType`
comes back as the literal string `"Virtual"`, not `"MultiSelectPicklist"` —
only `AttributeTypeName.Value` (`"MultiSelectPicklistType"`) actually says
what it is. `EntityJsonDefinitionReader.NormalizeAttributeType` undoes this
before anything else (option-set detection, YAML `type`, or
`AttributeMetadataJsonBuilder.SupportedTypes`/`CreatableTypes`) ever keys off
the raw value — left unnormalized, every MultiSelectPicklist column would
round-trip as `Type: Virtual` and `table import` would report it as
unsupported instead of creating/updating it.

YAML shape:
- **Boolean**: `defaultValue` (omitted when `false`, Dataverse's own
  default), `trueOptionLabel`/`falseOptionLabel` (omitted when exactly
  `"True"`/`"False"`). Values are always `1`/`0` — Dataverse's own fixed
  convention for a Boolean column, never something this tool lets a maker
  choose.
- **Picklist/MultiSelectPicklist**: either `options` (a local choice — a
  list of `{value, label}`, confirmed against Microsoft's own documented
  create shape) or `globalOptionSetName` (an existing global choice,
  referenced via the `GlobalOptionSet@odata.bind` navigation property) —
  never both. **Confirmed live: on create, that bind only accepts a raw
  MetadataId GUID, not the `Name=` alternate-key form** — Dataverse 500s
  with "Guid should contain 32 digits with 4 dashes" otherwise, even though
  the alternate-key form works for other bind targets in this tool. So
  `TableImportService` resolves `globalOptionSetName` to its live
  MetadataId first (via `IDataverseClient.TryGetGlobalOptionSetJsonAsync`)
  before ever building the create body — see
  `AttributeMetadataJsonBuilder.BuildCreateBody`'s own doc comment on
  `globalOptionSetMetadataId`. **A `value` is always explicit in the local YAML,
  never invented**: Dataverse doesn't assign one for a whole new `OptionSet`
  on create (unlike a single later `InsertOptionValue` call), and guessing a
  base value risks colliding with the organization's own publisher-assigned
  prefix — the same "never guess" policy already applied to `schemaName`.

**`table import` itself never creates, edits, or deletes a
`GlobalOptionSetDefinitions` record — only referencing an existing one by
name is supported.** Managing the global choice itself (creating one, or
editing its own `displayName`/`description`/`options`) is `choice
export`/`choice import`'s job instead — its own, separate command, since a
global choice is shared across every table that uses it and isn't scoped
under any one table's import the way a column is. See "Global choices"
below.

Updating an existing choice column's own options never happens via the
ordinary attribute PUT — Dataverse doesn't allow it there. Instead
`AttributeMetadataJsonBuilder.BuildOptionChangePlans` diffs `options`/
`trueOptionLabel`/`falseOptionLabel` against what's live and produces one
`OptionChangePlan` per action needed: `InsertOptionValue` for an unmatched
local value, `UpdateOptionValue` for a matched value with a different label
(Boolean's fixed True/False options included), and — **only** when the
value-set is otherwise identical and just the order differs — one
`OrderOption` reorder. **An existing option missing from the local YAML is
never deleted automatically**, mirroring `AttributeImportAction.WouldRemove`'s
same policy for a whole column; `IDataverseClient.DeleteOptionValueAsync`
exists for completeness but `table import`'s diff never calls it.

### Lookup, Customer, and Owner

`Owner` (`ownerid`) exists automatically on every table and is never
creatable via this tool — only its shared fields (`displayName`, etc.) can
be updated. A plain `Lookup` is different from every other creatable type:
Microsoft's own docs are explicit that it only comes into existence as part
of creating a whole *relationship* (`POST RelationshipDefinitions`,
`@odata.type: OneToManyRelationshipMetadata`), never a plain attribute POST
— see `AttributeMetadataJsonBuilder.BuildRelationshipCreateBody`. `Customer`
needs the even more specific `CreateCustomerRelationships` action instead
(a Customer column is really a *pair* of one-to-many relationships, to
`account` and `contact`, sharing one attribute) — see
`BuildCustomerRelationshipCreateBody`.

YAML shape for creating a brand-new plain `Lookup`: `relationshipSchemaName`
(the relationship's own schema name — distinct from, and validated the same
way as, the column's own `schemaName`; never inferred) plus exactly one
`targets` entry.

**A `targets` list with more than one entry is a "multi-table lookup"** — a
materially more complex relationship shape Microsoft's own docs split into a
separate article — and is created via the dedicated
`CreatePolymorphicLookupAttribute` action instead of a plain
`RelationshipDefinitions` POST (one `OneToManyRelationship` per target,
sharing a single `ComplexLookupAttributeMetadata` `Lookup`, as in
Microsoft's documented example). Its YAML shape is the column's
`schemaName` plus the full `targets` list. Every target's relationship
schema name is derived as `{schemaName}_{target}` — one rule for every
target, the same convention Customer columns use for their fixed pair — so,
as for Customer, `relationshipSchemaName` isn't needed and is ignored if
present. `relationshipBehavior`, when given, applies to *every* generated
relationship (there's no per-target override). A `targets` list naming the
same table twice (compared case-insensitively) is rejected as `Invalid`,
for a single-target or multi-table Lookup alike.
`CreatePolymorphicLookupAttribute` ignores the `MSCRM.SolutionUniqueName`
header (confirmed live: the column and its relationships were created
outside the named solution, batched or not), so `--solution` is sent as the
action's own `SolutionUniqueName` body parameter instead, as in Microsoft's
example. That puts the column and every relationship into the solution
(also confirmed live).
`Customer`
needs no `relationshipSchemaName` of its own: both of its relationship
schema names are derived from the column's `schemaName` plus the fixed
`account`/`contact` targets, and its `targets` must be exactly
`["account", "contact"]` — Dataverse's own fixed shape for the type, not
something a maker chooses. The target's primary key
(`ReferencedAttribute`) is always derived as `"{target}id"`, Dataverse's own
universal naming convention, rather than asked for.

A new Lookup relationship's `CascadeConfiguration` is driven by an optional
`relationshipBehavior` on the column: `"Referential"` (the default when
omitted — also the Maker UI's own default for a brand-new lookup),
`"ReferentialRestrictDelete"`, or `"Parental"` — see
`RelationshipBehaviors.CascadeConfigurationOrNull` for the exact
`Assign`/`Delete`/`Merge`/`Reparent`/`Share`/`Unshare` values each expands
to, and `AssociatedMenuConfiguration`'s own fixed, non-configurable values.
Dataverse only allows an entity to be the child in *one* Parental
relationship at a time — creating a second lookup to a different parent
once one Parental relationship already existed fails outright with
`0x80047007`, "is parented to Entity ... Cannot create another parental
relation". Two versions of this tool got caught by that before the current
values were confirmed against Microsoft's own documented rule for what
actually counts as "parental" for this restriction
(`entity-relationship-behavior#BKMK_ParentalEntityRelationships`, not the
request-shape example most of this tool's other citations come from): a
relationship is Parental if `Delete` is `Cascade`, **or** any of
`Assign`/`Share`/`Unshare`/`Reparent` is `Cascade`/`UserOwned`/`Active` —
`Merge` isn't a determinant at all. The first version defaulted every new
lookup to all-`Cascade` (obviously Parental by that rule). The second
version's "Referential" default fixed `Delete`/`Assign`/`Share`/`Unshare`
but still set `Reparent: Cascade` — which on its own is just as much
"parental" by Microsoft's rule, so it hit the identical error despite being
named Referential. `RelationshipBehaviors.CascadeConfigurationOrNull` now
keeps every one of those four fields at `NoCascade` for both Referential
presets. `relationshipBehavior` exists so a maker who deliberately wants
Parental for a *specific* lookup can still ask for it — it isn't itself
validated against what other relationships the table already has, so
choosing Parental for a second lookup will still surface as this same
Dataverse error rather than being caught locally first.

**`targets` is immutable after creation** for all three types, checked
before `AttributesMatch` alongside the existing `Type`/`SchemaName` checks —
an attempted change comes back `Invalid` rather than being silently ignored
or left for Dataverse's own API error to explain. The one supported
exception is *adding* target tables to an existing **multi-table** Lookup,
which Dataverse allows after creation. Each added target is an ordinary
one-to-many relationship create (`POST RelationshipDefinitions`) whose
`Lookup.SchemaName` matches the existing column, so Dataverse attaches the
new relationship to that column (Microsoft's "Add a relationship to an
existing multi-table lookup column"). Its relationship schema name is
`{schemaName}_{target}`, the same rule as the targets the column was
created with. Every added target is its own write, so all of them apply in
one import; the import diff lists each one under the column with its
relationship name. Like every other create, each new relationship is added
to the solution when the import is scoped to one. **Removing** a target
from an existing multi-table Lookup is `Invalid` — it's destructive
(existing values pointing at the dropped table lose their lookup), the same
policy as every other destructive change this tool refuses — and is
reported even when other targets are being added in the same change (the
whole change is then `Invalid`, and nothing is added). And a lookup can
never be converted between single-target and multi-table (Dataverse can't
do that conversion) — `Invalid`, with that reason.

### State and Status

Neither is ever independently created — every table already has one
`statecode` (`State`) and one `statuscode` (`Status`) — so both are
update-only:
- **State**: `UpdateStateValue` renames an existing state's label. Nothing
  is ever inserted — a table's state model is fixed at table-creation time,
  and there's no documented `InsertStateValue` action to do it with anyway.
- **Status**: existing status-reason labels rename via the same local
  `UpdateOptionValue` action Picklist uses (Status's own `OptionSet` is
  ordinary in that respect). **A brand-new status reason can be inserted**
  via the dedicated `InsertStatusValue` action, given a `state` on the local
  option (`AttributeOptionDefinition.State`) — Dataverse needs to know which
  State the new status belongs to, and this tool never guesses it; a
  missing `state` on an otherwise-unmatched local option surfaces as a
  warning instead of being silently skipped or assumed `0` (Active).

**Matched by `value`, then by `label` — not `value` alone**, unlike every
other option-bearing type: confirmed against Microsoft's own docs that
`InsertStatusValue`'s request body has no `Value` parameter at all —
Dataverse always assigns a new status reason's value itself, so the local
YAML's `value` for a not-yet-inserted status is never sent and is never
something a live re-export will echo back unchanged. Matching purely by
`value` (as Picklist does) would therefore either never recognize a
previously-inserted status as already present, or — worse — insert the same
label a second time on a later run before the YAML had been re-exported to
pick up the real assigned value. `AttributeMetadataJsonBuilder.BuildStatusOptionChangePlans`
falls back to a `label` match specifically to make that re-run safe: a local
option matching an existing one by `label` alone (no `value` match) is
treated as already present, never inserted again.

**Confirmed live, not assumed — both are normally backed by a *global*
option set.** Every `statecode`/`statuscode` checked on a real tenant
(`account`, `contact`, standard *and* custom columns alike) came back with
`globalOptionSetName` set, not a local `options` list. Since this tool never
edits a global option set's own options (see "Boolean and Choice" above),
`BuildOptionChangePlans` only ever attempts a State rename or Status
rename/insert when the live column turns out to be backed by a *local*
option set instead (`existing.GlobalOptionSetName is null`) — in practice
this makes State/Status changes inert on most real tables checked this
session, by design rather than by omission. The same guard suppresses the
"no live match" warning above for a global-backed column. **Not confirmed
live**: the actual `InsertStatusValue` write path itself — every table
checked this session (`account`, `contact`) turned out global-backed, so
there was no local-`statuscode` table available to insert against. The
shape is built directly from Microsoft's own documented request/response
(confirmed for read via `StatusOptionMetadata`'s own `State` property, and
for write via `InsertStatusValue`'s own parameter table), the same
confidence bar as every `AttributeChangeValidator` bound that isn't a direct
citation — but flagged here rather than claimed as tested, since inserting
a wrong shape into a live table's schema is exactly the risk this tool
exists to avoid.

A column of any of these excluded types still shows up in the diff and the
per-column plan (`AttributeImportAction.SkippedUnsupportedType`) — visible,
never silently dropped — it's just never written.

**Every create/update is validated before a request is ever built** —
`AttributeChangeValidator`, checked live against real invalid changes on a
real table, not just reasoned about:
- **Changing a column's `Type` after creation** — confirmed immutable by
  Microsoft's own docs ("Once a column is saved, you can't change the data
  type"). Checked *before* comparing anything else about the two sides
  (`TableImportService`'s own Type-mismatch check runs ahead of
  `AttributesMatch`), since Type isn't one of the fields this tool ever
  writes back for an existing column — without that check first, a type
  change alongside no other difference would otherwise be silently
  reported as "Unchanged" instead of the invalid, would-fail change it
  actually is.
- **Changing a column's `SchemaName` after creation** — also confirmed
  immutable, checked the same way and for the same reason.
- **Creating a column whose `SchemaName` has no customization prefix, or
  has one but contains a character Dataverse wouldn't accept anywhere else
  in the name** (e.g. `BankName`, or `new_Bank Name` with a space) —
  Dataverse requires a prefix for a custom column, and only letters,
  digits, and underscores in a schema name; this tool never invents or
  corrects one, so both are caught here rather than left for Dataverse's
  own create call to reject.
- **Creating a column whose `Name` (logical name) doesn't match what
  Dataverse will actually derive** — Dataverse creates a new attribute's
  logical name by lowercasing `SchemaName`, not from anything you send for
  `Name` directly; if the local YAML's `Name` doesn't already equal
  `SchemaName` lowercased, the column that gets created would silently have
  a different logical name than the YAML claims, and every later import
  would treat it as a brand-new column instead of recognizing it. This is
  standard, long-established Dataverse behaviour rather than something
  re-confirmed against a fresh doc citation this session.
- **Two new columns in the same local YAML claiming the same
  `SchemaName`** — a purely local, cross-attribute check (Dataverse itself
  would only reject the second create), so it lives in
  `TableImportService` rather than the per-attribute validator.
- **An invalid `RequiredLevel`** — anything other than `None`,
  `Recommended`, `ApplicationRequired`, or `SystemRequired` (Dataverse's
  own documented values) on either create or update.
- **A Memo format other than `TextArea` or `RichText`**, a plain-to-rich-text
  switch (or the reverse) on an existing Memo, and an `autoNumberFormat` on a
  non-String column or alongside a non-Text format (`AttributeChangeValidator`).
  An `autoNumberSeed` without an `autoNumberFormat` is also refused. An
  `autoNumberSeed` on an existing column is a warning, not a refusal (see
  "Rich text and auto-number columns").
- **A non-positive, or excessive, `MaxLength`** on a String/Memo column —
  must be greater than 0, and (String only) no more than 4000. Corroborated
  across multiple sources rather than a single canonical Microsoft Learn
  page stating it as an explicit ceiling the way the checks below do — kept
  as a hard check anyway since every source agrees and Dataverse would
  reject anything higher regardless, but flagged here as the one bound in
  this list that isn't a direct citation.
- **An Integer `MinValue`/`MaxValue` outside -2147483648 to 2147483647** —
  confirmed directly against Microsoft Learn
  (`IntegerAttributeMetadata.MinValue`/`MaxValue`: "Possible values are
  -2147483648 to 2147483647"). Also what keeps the `(int)` casts in
  `AttributeMetadataJsonBuilder` safe — anything outside that range is
  rejected here, before either ever reaches that cast.
- **A Decimal or Money `Precision` outside 1 to 10** — confirmed directly
  against Microsoft Learn for Decimal (`DecimalAttributeMetadata.Precision`:
  "Possible values are 1-10"); applied to Money's `Precision` too since it's
  the identical property shape on the same platform, though Money's own
  page only re-confirms the default (2), not this exact range — a
  reasonable extension, not an independently-cited one.
- **`MinValue` greater than `MaxValue`** on an Integer, Decimal, or Money
  column — a plain sanity check, not something that needed a docs lookup.
- **Creating a Picklist/MultiSelectPicklist with no `options` and no
  `globalOptionSetName`, both at once, or duplicate option `value`s** — see
  "Boolean and Choice" above.
- **Creating a `Lookup` with no `targets` entry, the same target listed
  twice (case-insensitive), a `relationshipBehavior` that isn't
  `Referential`/`ReferentialRestrictDelete`/`Parental`, or — for a
  single-target Lookup — no `relationshipSchemaName` or an invalid one** —
  see "Lookup, Customer, and Owner" above. (More than one `targets` entry
  is *valid* — it's a multi-table lookup, which needs no
  `relationshipSchemaName`.)
- **Creating a `Customer` whose `targets` aren't exactly `["account",
  "contact"]`** — fixed by Dataverse for the type, not a maker choice.
- **Attempting to create an `Owner`/`State`/`Status` column** — all three
  already exist automatically on every table.
- **Changing `targets` on an existing `Lookup`/`Customer`/`Owner` column** —
  immutable after creation, checked the same way as `Type`/`SchemaName`;
  the one exception is *adding* targets to an existing multi-table Lookup
  without removing any (see "Lookup, Customer, and Owner" above).

The MaxLength-ceiling and Precision-range checks above only fire when that
specific value is actually being *changed* to something new — never when
it's merely being resent unchanged as part of updating some other field on
the same column. This was found to matter, not just designed defensively:
`account`'s own live `exchangerate` column already carries `Precision: 12`,
outside Decimal's documented 1-10 range, presumably grandfathered in before
the constraint existed (or set outside the ordinary create-time check as a
system column). Blocking every future edit to `exchangerate` over a
Precision nobody's trying to change would be exactly the false positive
this validation is supposed to prevent — confirmed live, not assumed.

Any of these show up in the column plan as `AttributeImportAction.Invalid`
with the specific reason — visible, never attempted, and never left for a
cryptic Dataverse API error to explain instead.

**Some changes Dataverse allows but warns against are shown, not
blocked** — lowering `MaxLength` or `Precision` below what existing data
might already exceed. These still plan as a normal `Update`, just with a
`Warnings` entry printed alongside it, since Microsoft's own docs only
caution against this ("you shouldn't lower it if you have data... that
exceeds the lower value") rather than documenting it as a hard,
API-enforced rejection — unconfirmed either way, so this tool warns rather
than either blocking a possibly-fine change or silently allowing a
possibly-risky one.

**Never deletes a column, ever.** A column present live but absent from
the local YAML shows as `AttributeImportAction.WouldRemove` in the plan,
with an explicit reason — and that's the end of it. There's no override
flag, and no code path in `TableImportService`/`DataverseClient` that
issues a delete request at all. Deleting a column is exactly the kind of
destructive, hard-to-reverse operation this tool refuses to guess its way
into; if a column genuinely needs removing, that's a deliberate action to
take elsewhere, not a side effect of a YAML file simply not mentioning it.

**Never creates the table itself**, either. A column can only be added to a
table that already exists; bringing the table into existence is `table
create`'s job, a separate command with a narrower contract (see "Creating
tables" below), so `table import` on its own never does it.

**The diff is the table's decomposed YAML**, not a rebuilt artifact —
unlike FormXML, there's no single canonical "table document" this tool
ever reconstructs, so there's nothing to canonicalize before comparing.
Since a column's identity (its logical name) is never resynthesized the
way a form's tab/section/cell ids are, comparing the local YAML directly
against a fresh re-export produces a clean, meaningful diff without any of
the noise a raw-artifact comparison caused for forms — confirmed live
against a real, non-trivial table (`account`), not assumed. Separately from
that informational diff, an explicit **column plan** lists exactly what
will happen to each column (create/update/skipped/would-remove) — a column
can appear "different" in the diff without anything being done about it
(unsupported type, or a removal), and the plan is where that distinction
actually shows up. Live-only system columns (non-custom, such as `createdby`
or `statecode`) are left out of the YAML diff, since this import never
creates or deletes them (issue #34). Table properties the file sets that
can't be applied (`hasNotes`, `hasActivities`, `isActivity`, `ownershipType`)
are listed as `not applied: <reason>` in the plan and never written; they
don't count as a change on their own.

**Publishing.** Microsoft's own docs are explicit that publishing is needed:
*"When you update a table or column definition, use the PublishXml Action
before the changes you make are applied to the model-driven applications."*
The change is real and stored the moment `apply` succeeds, but isn't visible in
model-driven apps until published, so `table import` publishes the table
(`PublishEntityAsync`, so its forms and views come with it) straight after
applying, with no second prompt. Nothing is published when nothing was applied
(no changes, declined, `--whatif`), and `--no-publish` skips it. Confirmed
live: publishing three tables succeeded.

### Applying the plan: one changeset, or one request at a time

By default, `apply` sends the entire column plan — the table-level update
(if any), every column create/update, every Lookup/Customer relationship
create, and every option-value action — as a single Web API `$batch`
changeset (see `IDataverseClient.ExecuteTransactionAsync`/
`DataverseClient.BuildTransactionRequestBody`) rather than one request per
write. A changeset is atomic: Dataverse either keeps every write in it or
rolls all of them back on the first failure, so a table import either fully
applies or leaves nothing behind, instead of stopping partway through with
some columns created and others not.

Microsoft's own documented `$batch`/changeset examples are all
ordinary-record CRUD (`tasks`, `accounts`, `contacts`) — nothing in the
docs says one way or the other whether metadata endpoints
(`EntityDefinitions(...)/Attributes`, `RelationshipDefinitions`,
`CreateCustomerRelationships`, the option-value actions) are supported
inside a changeset the same way. **Confirmed live** against a real tenant
(`truenorth-dev`, table `tn_jctesttable`), not just assumed: every one of
this tool's own write kinds — a table-level update, a plain column create,
a Lookup relationship create, a Customer relationship create, and each
option-value action (insert/rename/reorder an option, insert a Status
reason, rename a State label) — works inside a changeset, mixed together
in the same one where tested. Rollback was verified too: a changeset
containing two otherwise-valid new columns plus one Dataverse rejected
(a 300+ character `SchemaName`) left neither of the two valid columns
created — confirmed via a follow-up export, not just inferred from
Dataverse's error response. If an environment nonetheless turns out to
reject a batched metadata write, `table import` will surface Dataverse's
own error naming the rejection; pass `--no-transaction` to fall back to
the same one-request-at-a-time behavior this tool always used before
batching existed.

## Creating tables (`table create`)

`ITableCreateService`/`TableCreateService` (`d365architect table create --input
x.table.yml [--solution NAME] [--yes] [--whatif]`) is the only path in this
tool that brings a table into existence. It's deliberately narrow, for the
same reason `table import` is: a whole new table is a larger, harder-to-undo
write than a column, so each part of it has to be confirmed rather than
assumed.

- **One request.** The create is a single `POST EntityDefinitions`, built by
  `EntityMetadataJsonBuilder.BuildCreateBody` from Microsoft's "Create table
  definitions" example (`SchemaName`, `DisplayName`, `DisplayCollectionName`,
  `Description`, `OwnershipType`, `IsActivity`/`HasActivities`/`HasNotes`
  set to `false`). One request is atomic on its own, so it isn't wrapped in
  a changeset.
- **Only the primary name column is created**, from the file's
  `primaryNameAttribute`, as a String column in Text format with its own
  `IsPrimaryName: true`. Every other column is left for `table import`, which
  already plans, diffs and creates the types it supports. Creating a table
  and then importing its columns is two steps by design.
- **The primary name column's MaxLength is 850, whatever is sent.** The
  create body sends the column's `maxLength` (100 when omitted), but
  Dataverse sets the primary name's MaxLength to 850 regardless. Confirmed
  live with a 100 sent; the column read back at 850.
- **Refuses rather than guesses.** `TableCreateValidator` requires
  `schemaName` (with a publisher prefix), `ownershipType` (`UserOwned` or
  `OrganizationOwned` only; `TeamOwned`, `BusinessOwned`, `BusinessParented`
  and `None` are refused rather than mapped), `primaryNameAttribute` (a String
  column listed under `attributes`), and both display names. Activity, elastic
  and virtual tables are refused. Every problem is returned in one run.
- **An existing table is a no-op.** If the logical name already exists live,
  the command reports "already exists, nothing to create" and exits 0 without
  validating the file, so it's safe to run against every table folder.
  (`solution import` doesn't run it per file: it previews every table the same
  way, asks once, and creates the missing ones in one transaction - see below.)
- **`--solution`** passes `MSCRM.SolutionUniqueName` on the create, so the
  new table joins that solution as it's created (the same gap `table import
  --solution` closes for columns).
- **Publishes the table it created**, same as `table import` (ending with
  "Published."), unless `--no-publish`; a table that already exists isn't
  published. It never rewrites the input file.
- **The primary name column's `RequiredLevel` is ignored at create.** Dataverse
  returned the column as not required even when the file asked for it
  (confirmed live). The staged `solution import` corrects it in its column
  stage, because `table import` then sees the difference. A standalone
  `table create` leaves it as Dataverse created it until `table import` runs on
  the same file.

**Confirmed live** against a personal test environment (not a shared tenant):

- A table `bogdan_tablecreatetest` was created with the body as built, and
  Dataverse accepted it.
- A second run against the same table reported "already exists" and changed
  nothing.
- The existence check for a table that doesn't exist returned 404, which is
  how the tool tells "missing" from "present".
- `solution export` of the solution the table was created into included the
  new table, so `--solution` on create puts the table where it should be, and
  the exported `*.table.yml` contained `primaryNameAttribute`.
- A staged `solution import` (see the README's `solution import` section)
  of a new table `bogdan_stagedtest`, plus an added column, a view and a main
  form, created the table first, then imported the column, view and form in
  one run. The input files were byte-identical afterwards. (That run created
  tables one at a time; see below for the one-transaction create.)

### Creating several tables at once (`solution import`)

`solution import`'s first stage previews every `*.table.yml` exactly as
`table create` would, lists the tables that don't exist yet, asks once
("Create these N tables?", skipped by `--yes`) and sends all the creates as
one Web API `$batch` changeset of `POST EntityDefinitions` requests, each with
`MSCRM.SolutionUniqueName` when `--solution` is given. A changeset is
all-or-nothing: if Dataverse rejects any create, none is kept. Its error part
carries the `Content-ID` of the failing request; requests are numbered from 1
over the creates actually sent (tables that already exist aren't sent), so the
tool maps that number back to the table and names it with Dataverse's reason.
With only one table sent it is named even without a `Content-ID`. The run then
stops before choices, columns, views and forms. A table file that fails
validation stops the stage the same way before anything is sent, and declining
the prompt creates nothing and stops the run. Under `--whatif` the missing
tables are listed, nothing is asked or written, and their folders are skipped.
The changeset gets a longer timeout than an ordinary request (10 minutes, as
each table create takes 14-40 s). The create stage itself doesn't publish: a
new table is published by whichever later step changes it.

Not confirmed live yet: a metadata `$batch` of `EntityDefinitions` creates with
the solution header on each part, and the exact `Content-ID` format Dataverse
returns on the failed part.

### Creating a new table and its views and forms

Dataverse auto-creates seven views and three forms for a new table, and all
three forms are named "Information" (main, card and quick view). That has two
consequences for hand-written files:

- A `*.form.yml` for one of the three "Information" forms is told apart by its
  `type` (absent = Main), and `formId` names it exactly. Without `formId`, a
  name + type that still matches more than one form is refused, listing the ids.
- A raw `layoutXml` needs the `object` attribute (the table's type code), which
  only exists once the table has been created. `columns:` on a view fills it
  in from the live table, so a view can be written before anything is exported.

So the practical workflow is: `table create` → `solution export` → edit the
exported views and forms (or hand-write new ones, with `columns:` for a view)
→ `table import`/`view import`/`form import` (or a `solution import` of the
folder), which creates any view or main form that doesn't exist yet. Recovery from a partly-failed run is to fix
the file and rerun, since each stage is idempotent: an existing table is
skipped, and an import applies only what still differs. Apart from the
table creates, there's no transaction across the whole `solution import`;
each asset is its own write.

### `primaryNameAttribute`

A table-level key in `*.table.yml`: the logical name of the table's primary
name column (e.g. `tn_name`). It has to be listed under `attributes`, and it's
what `table create` builds the table's one column from. `table export` writes
it, taken from the live table's `PrimaryNameAttribute`. If the key is absent,
`table create` refuses rather than defaulting to a column name. `table import` reads the same model but never writes the
key — it only takes part in the informational diff. Confirmed live: a file
carrying `primaryNameAttribute` re-imported against its own freshly-created
table reports "already matches", so a matching key causes no spurious change.

## Global choices (`choice export`/`choice import`)

A global choice (`GlobalOptionSetDefinitions`) is its own top-level
component, not scoped under any one table — `table import` only ever
*references* one by name (see "Boolean and Choice" above); creating or
editing the choice itself is `choice export`/`choice import`'s job, via
`GlobalChoiceExportService`/`GlobalChoiceImportService`.

**A `*.choice.yml` file is a YAML list, not a single choice** — deliberately
a different shape from `table export`'s "one file per table": a global
choice is a small record (a name, a couple of labels, a handful of
options), and a real environment easily has hundreds of them (confirmed
live against a real tenant — the overwhelming majority Microsoft's own
system choices) — one file per choice would be far too granular to be
useful, where a table's own columns already *are* the natural "list" inside
its one file. `choice export` (no arguments) fetches every global choice at
once; `--solution <name>` scopes it down to just the ones a solution
actually customizes, the same `--solution` convention `table export`
already has, via a new `IDataverseClient.TryGetSolutionOptionSetMetadataIdsAsync`
(componenttype `9`, confirmed live against a real tenant's own
`componenttype` global choice — its Options list names value `9` "Option
Set" — rather than trusted from a blog post). The exported list is sorted
by `name` for a stable, diffable file — the bulk query's own ordering isn't
documented.

`choice import` reads that same list shape and produces one plan per
choice named in the file (`GlobalChoiceImportPlan`), printed as a "Choice
plan" alongside one aggregate YAML diff — the same "one big diff, plus a
separate per-item plan" structure `table import` already uses for its
columns, not a per-choice diff each. **It only ever acts on the choices the
file actually names** — unlike a table's `AttributeImportAction.WouldRemove`,
there's no "present live but missing from the file" flag here: most
`*.choice.yml` files are already a deliberately curated subset (solution-scoped,
or hand-picked), and flagging every one of an environment's other few
hundred choices the file doesn't happen to mention would be noise, not a
useful signal.

**`choice import` can create a brand-new global choice**, unlike `table
import` (which only adds columns to a table that already exists; `table
create` makes the table, see "Creating tables" below) — a global choice doesn't
belong to an already-live table the way a column does, so there's nothing
else it needs to already exist under. When nothing live matches a listed
choice's `name` yet, that whole entry becomes its create body; otherwise
it's an ordinary update, following the exact same split as a column's own
options (see "Boolean and Choice" above): `displayName`/`description`
update via a full-object PUT (`GlobalChoiceMetadataJsonBuilder.ApplyUpdateFields`),
`options` via the separate `InsertOptionValue`/`UpdateOptionValue`/
`OrderOption` actions instead — confirmed against Microsoft's own docs that
`UpdateOptionSet`'s PUT "doesn't include the options." That PUT needs two
things `TryGetGlobalOptionSetJsonAsync`'s cloned response doesn't already
have: its own `Options` stripped back out (present on the clone purely so
`OptionSetDiffer` can read it, but rejected outright on the non-type-cast
update URL), and an explicit `@odata.type` set (the type-cast *GET* URL
doesn't carry over into the response body, so without it Dataverse can't
tell which concrete type to PUT and 500s trying to instantiate the abstract
base) — both confirmed live, and both handled by
`GlobalChoiceMetadataJsonBuilder.ApplyUpdateFields` before anything else
runs. The plain attribute PUT (`AttributeMetadataJsonBuilder.ApplyUpdateFields`,
"Importing tables" above) hit the same missing-`@odata.type` gap
independently and is fixed the identical way. The local/global
option-level diff (`OptionSetDiffer`) is shared code, not reimplemented
here — same match-by-`value` insert/rename/reorder algorithm, same "never
delete an existing option automatically" policy, just addressed by
`OptionSetName` instead of `AttributeLogicalName`/`EntityLogicalName` in
the request bodies.

Every global choice this tool creates is `OptionSetType: "Picklist"` —
confirmed against Microsoft's own documented `CreateOptionSet` example —
so that property isn't part of the YAML at all; the same Picklist-typed
choice already works for both single- and multi-select columns (see
`GlobalChoiceMetadataJsonBuilder`'s own doc comment). Each entry's `name`
needs the same customization-prefix shape as a column's `schemaName`
(`DataverseSchemaNaming.SchemaNamePattern`, shared between the two
validators rather than duplicated), and is its own stable identity — there's
no separate internal id anywhere in this YAML, since Dataverse's `Name`
never changes after creation.

**Getting the read query right took three live attempts, not one** —
worth recording since it contradicts what the create/update docs alone
would suggest: `GlobalOptionSetDefinitions` is typed as the abstract
`OptionSetMetadataBase` by default, so a plain `?$select=Options` 400s
("no property named 'Options'" on the base type) — it needs the same
`/Microsoft.Dynamics.CRM.OptionSetMetadata` type-cast URL segment an
attribute's own type-cast GET uses (and, confirmed live, applies to the
*bulk* collection query the same way — `GlobalOptionSetDefinitions/Microsoft.Dynamics.CRM.OptionSetMetadata?$select=...`
works, returning every choice's `Options` inline in one request rather than
one per choice). *Even after* the type-cast, `?$expand=Options` still 400s
too ("not a navigation property or complex property") — unlike an
attribute's `OptionSet`/`GlobalOptionSet` (both genuine navigation
properties), a global choice's own `Options` has to be named directly in
`$select` instead. See `IDataverseClient.TryGetGlobalOptionSetJsonAsync`/`GetGlobalOptionSetsJsonAsync`'s
own doc comments for the exact confirmed URLs.

**Publishing.** Once the changes are applied, `choice import` publishes every
choice listed in the file, in file order, in one `PublishGlobalOptionSetsAsync`
call, with no second prompt. Nothing is published when nothing was applied (no
changes, declined, `--whatif`), and `--no-publish` skips it. Not confirmed live
yet (the `<optionsets>` publish body is unverified against a real environment).

**What this doesn't do yet**: deleting an option (`IDataverseClient.DeleteOptionValueAsync`
exists but is never called automatically, same policy as a table column's
options), reordering/renaming an option on a *managed* global choice this
tool doesn't own the publisher of (Dataverse's own restriction, not this
tool's). Publishing is covered above.

**`--solution` confirmed live** against a real solution on a real tenant:
correctly narrowed the unscoped export down to just that solution's own
choices, correctly excluded choices outside it (spot-checked against known
Microsoft system choices), and the scoped file round-tripped through
`choice import --whatif` with zero false diffs.

## Security roles (`security export`/`security import`)

A solution's security roles are written as two kinds of file, and every
table privilege a role holds lives in exactly one of them: a privilege on a
table of the solution goes in that table's `*.security.yml`; a privilege on
any other table, and every non-table privilege, goes in the role's
`*.role.yml`. Only the solution's own roles (solution components of type
`20`, Role) are ever read; a role outside the solution is never written,
however much access it has.

**A role is identified by its name, never its id.** A role's id differs in
every environment, so neither file holds one: on import each role is found by
name among the root business unit's roles, and a role that doesn't exist
fails that file (`Role 'X' not found in this environment.`). Roles are never
created.

**Access levels** are one of five values, mapping onto Dataverse's privilege
depth: `None` (not held), `User` (Basic), `BusinessUnit` (Local),
`ParentChildBusinessUnit` (Deep) and `Organisation` (Global). Anything else
is rejected by the deserialiser and flagged by the generated schemas.

### Table security files (`<table>/<table>.security.yml`)

```yaml
table: tn_complaint
roles:
  - name: HIS User
    create: User
    read: Organisation
    write: BusinessUnit
    delete: None
    append: User
    appendTo: Organisation
    assign: None
    share: None
```

- Every role of the solution that holds **any** of the eight privileges on
  the table is listed, and **all eight keys are always written** for it,
  `None` included, so the file shows the whole picture for that table at a
  glance. A key left out of a hand-written file reads as `None`.
- A table no role of the solution can reach gets **no file**, never an empty
  one.
- On import the file only compares the eight privileges on its own table,
  for the roles it names. A role the file doesn't name is never touched.

### Role files (`roles/<role-name>.role.yml`)

```yaml
name: HIS User
privileges:
  prvExportToExcel: Organisation
  prvGoMobile: Organisation
tables:
  account:
    read: Organisation
```

- One file per role of the solution, named after the role, lower-cased and
  slugged (`HIS User` gives `his-user.role.yml`; two names that slug the same
  get `-2`, `-3`, … rather than overwriting each other). A role that holds
  nothing outside its table files is just its `name:`.
- `privileges:` lists non-table privileges by their platform name, spelt as
  Dataverse spells it (`prvExportToExcel`, not re-cased).
- `tables:` lists privileges on tables that are **not** in the solution, by
  table logical name, with the same eight camelCase keys as a table file.
- **Absent means not held.** Unlike a table file, only privileges the role
  holds are written; there are no `None` lines.

### Removals and the full-picture rule

Import writes with add-privilege semantics: raising or lowering a level adds
the privilege at its new depth (`AddPrivilegesRole`), so the role's other
privileges are untouched. Nothing is ever replaced wholesale.

A privilege the role holds live but the file leaves out (or sets to `None`)
is a removal candidate. **It is only removed with `--allow-removals`**;
without it, it is kept and reported as `~ would remove … (kept)`, and a file
whose only differences are kept privileges counts as unchanged.

What counts as "left out" differs by file:

- A **table file** only covers its own table's eight privileges for the roles
  it names.
- A **role file** is the full picture of the role's privileges outside the
  solution: every non-table privilege the role holds that the file doesn't
  list, every privilege on a table outside the solution that the file doesn't
  list (including a whole table missing from `tables:`), is a removal
  candidate. The solution's own tables are resolved from Dataverse by
  `--solution`, which is why importing a role file needs it; a privilege on
  one of them is never reported or removed by a role file, even with
  `--allow-removals`, and a solution table listed under `tables:` is ignored.

### Shared privileges and conflicts

A privilege is identified by its id, and some tables share one: the activity
tables (email, appointment, phonecall, …) all use `prvCreateActivity` for
Create. Changing `create:` for one of them changes it for all of them, so a
shared privilege is one unit:

- The import plan names every other table a change reaches, e.g.
  `~ Create: Organisation → User (also changes: appointment, email, phonecall)`.
- Every entry a run states for the same role and privilege id must ask for
  the same level. A run is one `security import` (a file or a folder) or one
  `solution import` (every security and role file in it); the check runs
  across all of its files after every preview and before the prompt. Entries
  that agree are written once. Entries that disagree (different levels, or
  one sets it while another leaves it out or sets `None`) are a conflict:
  the error names the role, the privilege and each file and entry, every file
  involved fails as a whole so nothing is half-applied, and nothing is written
  for that privilege. One file disagreeing with itself (the same role listed
  twice, or two outside tables sharing a privilege at different levels in a
  role file) fails the same way.
- A shared privilege that also covers a table of the solution is owned by
  that table's security file, like any other privilege on it: `security
  export` doesn't repeat it in the role file, a role-file entry that would
  change it is refused, and a role file leaving it out never makes it a
  removal candidate.

Every privilege is looked up during the preview, so nothing is written for a
file that names one that doesn't exist (e.g. `assign: User` on an
organisation-owned table, which has no Assign; `None` there is fine). A role
file's `privileges:` is for non-table privileges only: a table privilege
there (e.g. `prvWritetn_complaint`) is refused. In a folder import a table's
security file must sit in that table's folder (`table:` matches the folder
name), and a role name that matches more than one role in the root business
unit is an error rather than a guess.
