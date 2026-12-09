# D365 Architect CLI

A command-line tool for managing Dynamics 365 environments.

> **Status: early preview.** The commands below are the ones available right
> now. They're a starting point — expect more D365-specific functionality to
> land over time.

## Requirements

- [.NET 10 runtime](https://dotnet.microsoft.com/download) (or later) installed on your machine.

## Getting the tool

Each `vX.Y.Z` release tag on `main`, and every push to `develop`, publishes a
standalone `d365architect.exe` build to [GitHub Releases](https://github.com/TrueNorthIT/D365-Architect/releases) —
tagged builds are full releases, `develop` builds are marked "Pre-release".
Grab the `d365architect-<version>-win-x64.zip` asset from there if you just
want to run the tool.

To build it from source instead, there are two ways, depending on whether
the machine you're running it on has the .NET runtime installed:

**Framework-dependent** (needs the [.NET 10 runtime](#requirements) already
installed wherever you run it, but is the faster everyday build):

```
dotnet build "D365 Architect/D365 Architect.csproj" -c Release
```

The tool is produced as `d365architect.exe` under
`D365 Architect/bin/Release/net10.0/`, alongside its dependency DLLs — copy
the whole folder if you're moving it elsewhere, not just the `.exe`.

If you have the .NET SDK installed but just want to try it without building
a copy of anything, you can also run it directly from that folder with:

```
dotnet run --project "D365 Architect" -- <command> [options]
```

**Standalone** (a single `d365architect.exe`, with the .NET runtime and
every dependency bundled in — nothing else needs to be installed on the
machine you run it on):

```
dotnet publish "D365 Architect/D365 Architect.csproj" -c Release -p:PublishProfile=win-x64
```

Produces `d365architect.exe` under
`D365 Architect/bin/Release/net10.0/publish/win-x64/` — that one file is
everything the tool itself needs to run; copy just it wherever you like.
This README is copied alongside it too, so anyone who receives just that
folder still has the command reference; it's not needed for the exe to
work. It's larger (~75 MB, since the whole runtime travels with it) and
doesn't need the `.xml`/`.pdb` sitting next to it for normal use — those
two are only for `schema export`'s descriptions and crash symbols
respectively, both dev-time concerns (see `schema`, below). The `win-x64`
profile lives at
`D365 Architect/Properties/PublishProfiles/win-x64.pubxml`; add another
`.pubxml` alongside it (with a different `RuntimeIdentifier` and
`PublishDir`) for another platform, e.g. `linux-x64` or `osx-arm64`.

## Usage

```
d365architect <command> [options]
```

Run `d365architect --help` at any time to see the commands available in your
installed version. Add `--help` after any command to see that command's
own options.

## Commands

| Command       | Description                                                  |
|---------------|---------------------------------------------------------------|
| `auth`        | Sign in to a D365 environment.                                |
| `whoami`      | Shows who you're currently signed in as, and to which environment. |
| `environment` | Manage D365 environments.                                     |
| `table`       | Work with D365 table definitions.                              |
| `view`        | Work with D365 view (saved query) definitions.                 |
| `form`        | Work with D365 form definitions.                               |
| `ribbon`      | Work with a table's classic ribbon customisations (form, home grid and subgrid command bars). |
| `choice`      | Work with D365 global choice (option set) definitions.         |
| `security`    | Work with the security roles of a solution — who can do what to each table, and each role's other privileges. |
| `solution`    | Work with a whole D365 solution — every table, view, form, ribbon, global choice and security role it customizes. |
| `schema`      | Work with this tool's YAML schema.                             |

### `auth`

Sign in to a D365 environment.

#### `auth login`

Signs you in interactively: this opens your default browser to the
Microsoft sign-in page, and remembers the sign-in afterwards so you don't
need to repeat it for every command.

```
d365architect auth login --url https://yourorg.crm.dynamics.com
```

| Option        | Description                                                        | Required |
|----------------|--------------------------------------------------------------------|----------|
| `-u, --url`   | The URL of the D365 environment to sign in to                      | Yes      |

The first time you sign in to a new tenant, Microsoft may also ask you (or
your admin, if your organisation restricts this) to approve this tool's
access. Your sign-in is stored on your own machine only, under
`%LOCALAPPDATA%\d365architect`. There's no `auth logout` yet — to sign out,
delete that folder.

#### Non-interactive sign-in (pipelines)

For a pipeline or any other unattended run, skip `auth login` and set
environment variables instead: every command then signs in from them
directly, with no browser and nothing saved to disk. Set
`d365architect_AUTH_MODE` to choose how, and `d365architect_URL` to the
environment's URL. While `d365architect_AUTH_MODE` is set, any saved
`auth login` sign-in is ignored entirely; unset it (or leave it blank) to go
back to the interactive sign-in.

| `d365architect_AUTH_MODE` | Signs in as | Also needs | Optional |
|---------------------------|-------------|------------|----------|
| `clientsecret`     | A service principal, with a client secret | `d365architect_TENANT_ID`, `d365architect_CLIENT_ID`, `d365architect_CLIENT_SECRET` | |
| `certificate`      | A service principal, with a certificate | `d365architect_TENANT_ID`, `d365architect_CLIENT_ID`, and exactly one of `d365architect_CERTIFICATE_PATH` (a `.pfx` or `.pem` file) or `d365architect_CERTIFICATE_THUMBPRINT` (looked up in the Windows certificate store, `CurrentUser\My` then `LocalMachine\My`) | `d365architect_CERTIFICATE_PASSWORD` (for a password-protected `.pfx`) |
| `azurecli`         | Whoever the Azure CLI is already signed in as (respecting `AZURE_CONFIG_DIR`) | | `d365architect_TENANT_ID` |
| `managedidentity`  | The machine's managed identity | | `d365architect_CLIENT_ID` (a user-assigned identity's client ID; without it, the system-assigned identity) |
| `workloadidentity` | A service principal, via workload identity federation | `d365architect_TENANT_ID`, `d365architect_CLIENT_ID`, `d365architect_FEDERATED_TOKEN_FILE` (or `AZURE_FEDERATED_TOKEN_FILE`) | |

`d365architect_URL` is required in every mode and must be an `https://` URL,
e.g. `https://yourorg.crm.dynamics.com`. The mode value is case-insensitive;
variable names are not. Values left empty count as not set.

Whichever identity you use must exist in the environment as a user —
for a service principal or managed identity, an
[application user](https://learn.microsoft.com/power-platform/admin/manage-application-users)
— with a security role that allows whatever the command does.

A missing or invalid variable stops the command straight away with an
error naming it; it never falls back to opening a browser, and the client
secret and certificate password are never printed. `whoami` shows which
mode signed in, e.g. `Non-interactive sign-in: signed in via clientsecret
as Pipeline Deployer (application 2222...) to https://yourorg.crm.dynamics.com/`.

Note that `d365architect_CLIENT_ID` means something different depending on
whether `d365architect_AUTH_MODE` is set: without it, it overrides the app
registration used for the interactive `auth login` (see above); with it, it's
the service principal or managed identity to sign in as.

##### Azure DevOps examples

Pair this with `--yes`, so imports don't wait for a confirmation prompt
nobody is there to answer. Both examples assume `d365architect.exe` is
already on the agent (e.g. checked in under `tools/`, or downloaded by an
earlier step).

Reusing an Azure Resource Manager service connection through the
`AzureCLI@2` task — the task signs the Azure CLI in as the service
connection's service principal, and `azurecli` mode picks that up:

```yaml
steps:
  - task: AzureCLI@2
    displayName: Import account table
    inputs:
      azureSubscription: my-dataverse-service-connection
      scriptType: pscore
      scriptLocation: inlineScript
      inlineScript: |
        ./tools/d365architect.exe whoami
        ./tools/d365architect.exe table import --input qad/account/account.table.yml --yes
    env:
      d365architect_AUTH_MODE: azurecli
      d365architect_URL: https://yourorg.crm.dynamics.com
```

With a client secret held in a secret pipeline variable (here
`DataverseClientSecret`). Secret variables aren't passed to scripts
automatically, so map it in through `env`:

```yaml
variables:
  - group: dataverse-deploy # holds DataverseClientSecret, marked secret

steps:
  - pwsh: |
      ./tools/d365architect.exe whoami
      ./tools/d365architect.exe table import --input qad/account/account.table.yml --yes
    displayName: Import account table
    env:
      d365architect_AUTH_MODE: clientsecret
      d365architect_URL: https://yourorg.crm.dynamics.com
      d365architect_TENANT_ID: 00000000-0000-0000-0000-000000000000
      d365architect_CLIENT_ID: 11111111-1111-1111-1111-111111111111
      d365architect_CLIENT_SECRET: $(DataverseClientSecret)
```

### `whoami`

Shows who you're currently signed in as, and to which environment. Run
`auth login` first if you see a "not signed in" message. For a
[non-interactive sign-in](#non-interactive-sign-in-pipelines), it also
shows which `d365architect_AUTH_MODE` was used.

```
d365architect whoami
```

### `environment`

Manage D365 environments.

#### `environment list`

Lists the environments the tool currently knows about.

```
d365architect environment list
```

#### `environment sync`

Synchronises a named environment.

```
d365architect environment sync --environment dev
```

| Option              | Description                              | Required |
|---------------------|-------------------------------------------|----------|
| `-e, --environment` | Name of the environment to synchronise    | Yes      |

### `table`

Work with D365 table definitions.

#### `table export`

Fetches a table's live definition from the currently signed-in environment
and saves it as this tool's declarative YAML. Requires `auth login` first.
The table-level keys include `primaryNameAttribute` (the table's primary name
column), which `table create` needs when creating the table.

```
d365architect table export --table account
```

By default this exports the table's full, merged definition — every column
regardless of which solution (if any) added it. Pass `--solution` to scope
the export down to just the columns that solution actually customizes:

```
d365architect table export --table account --solution examplesolution
```

| Option            | Description                                                                | Required |
|-------------------|------------------------------------------------------------------------------|----------|
| `-t, --table`     | Logical name of the table to export, e.g. `account`                          | Yes      |
| `-s, --solution`  | Unique name of a solution to scope the export to (only that solution's columns) | No   |
| `-o, --output`    | Path to write the YAML to. Defaults to `<table>.table.yml` in the current directory | No |

Exported files follow a `<name>.<asset type>.yml` naming convention (e.g.
`account.table.yml`) so a folder of exports stays sortable and unambiguous
across tables, views, forms, and any asset type that joins them later.

#### `table import`

Writes a `*.table.yml` file's table-level properties (`displayName`/
`pluralDisplayName`/`description`) and columns back into Dataverse. Needs
sign-in.

```
d365architect table import --input account.table.yml
```

| Option              | Description                                              | Required |
|---------------------|--------------------------------------------------------------|----------|
| `-i, --input`       | Path to the `*.table.yml` file to import                       | Yes      |
| `-y, --yes`         | Skip the confirmation prompt and import immediately            | No       |
| `--whatif`          | Only show the diff/plan — never prompt and never write anything | No      |
| `--no-transaction`  | Send every column create/update one request at a time instead of as a single atomic Dataverse changeset | No |
| `-s, --solution`    | Unique name of a solution to add any brand-new column (or lookup relationship) to as it's created | No |
| `--no-publish`      | Don't publish the table after importing                        | No       |

Pass `--solution` when a column in the file doesn't exist live yet, so the
new column joins that solution as part of the same write — without it, a
new column lands wherever Dataverse's own default solution context puts it
(in practice, the Default Solution), not necessarily the solution you're
actually working in. Never affects updating a column that already exists.

Before writing anything, this prints the full diff between the local file
and re-exporting the table right now, plus a separate **column plan**
listing exactly what will happen to each column: `create`, `update`, or —
just as important — why nothing will happen for one that's different in
the diff but not actually touched. Only these column types can be created
or updated: `String`, `Memo`, `Integer`, `BigInt`, `Decimal`, `Money`,
`DateTime` — anything else (`Picklist`, `Boolean`, `Lookup`, and several
more) shows up in the plan as not applied, with the reason, rather than
being guessed at. **Columns are never deleted automatically**, no matter
what the local YAML says or doesn't say — a column missing from the file
just shows up in the plan as "not applied", nothing more. The table itself
is never created here, either: `table create` does that, and only for the
primary name column (see [`table create`](#table-create) below). Unless `--yes` is passed,
you get a confirmation prompt (defaulting to "no") before anything actually
changes in Dataverse, and if there's genuinely nothing to apply, nothing is
written at all. Pass `--whatif` to see the diff/plan and stop there — no
prompt, no write, regardless of `--yes`.

A new `Lookup` column takes a `targets` list in the YAML, with no table
listed twice. With exactly one target it's a plain lookup and also needs a
`relationshipSchemaName`. With more than one it's a multi-table
(polymorphic) lookup, created through the `CreatePolymorphicLookupAttribute`
action with one relationship per target; every relationship is named
`{schemaName}_{target}`, as for `Customer`, so `relationshipSchemaName`
isn't needed; with `--solution`, the column and all its relationships go
into that solution. You can *add* targets to an existing multi-table lookup: each
added target is its own `RelationshipDefinitions` POST naming the existing
column, all of them apply in one import, and each new relationship goes
into the solution when the import is scoped to one. Removing a target (even
alongside an addition), or converting a lookup between single-target and
multi-table, is blocked as destructive/immutable. `Customer` columns always
take exactly `account` and `contact`. See
[`docs/yaml-conventions.md`](docs/yaml-conventions.md#importing-tables-table-import)
for the full shape.

Live-only system columns (`createdby`, `ownerid`, `statecode` and similar,
which Dataverse reports as non-custom) are hidden from the diff, since this
import never creates or deletes them. Table-level properties the file sets
that this import can't apply are listed in the plan as `not applied: <reason>`
and never written: `hasNotes`/`hasActivities` (use the Maker portal), and
`isActivity`/`ownershipType` (Dataverse can't change these after creation).
Those alone never count as a change.

Every create/update is also checked for common invalid changes *before*
anything is sent — changing a column's type or SchemaName after creation,
creating a column whose SchemaName has no customization prefix or contains
an invalid character (e.g. `BankName` or `new_Bank Name` instead of
`new_BankName`), a `Name` that won't match the logical name Dataverse
actually derives from SchemaName, two new columns claiming the same
SchemaName, an invalid `RequiredLevel`, a MaxLength outside 1–4000
(String/Memo), an Integer MinValue/MaxValue outside -2147483648 to
2147483647, a Memo format other than `TextArea` or `RichText` (or a switch
between plain and rich text on an existing Memo), an `autoNumberFormat` on a
non-String column, a Decimal/Money Precision outside 1–10, or MinValue greater
than MaxValue — all show up in the plan as `invalid` with the specific
reason, rather than being attempted and failing with a raw Dataverse API
error. See `docs/yaml-conventions.md` for which of these are confirmed
against Microsoft's own documented bounds versus a reasonable, same-shape
extension. A few things Dataverse allows but warns against (lowering
`MaxLength`/`Precision` below what existing data might exceed) still plan
as a normal update, just with a warning printed alongside.

A String column can also be an auto-number column with `autoNumberFormat`
(e.g. `DATA{SEQNUM:6}`), and `autoNumberSeed` sets its first number. The seed
is only applied in the run that creates the column, in this environment only
(it isn't part of the solution); on an existing column the plan warns that it
was ignored, so re-importing never resets the counter. The format string
itself isn't validated by the tool. See `docs/yaml-conventions.md` for the
rich text and auto-number details.

By default, every write in the column plan (plus the table-level update, if
any) is sent as a single atomic Dataverse changeset — either all of it
takes, or none of it does, rather than leaving the table with only some of
the plan applied. Pass `--no-transaction` to send them one request at a
time instead, same as this tool always did before batching existed — useful
if an environment turns out to reject batched metadata writes, or if
partial progress on failure is actually what you want.

**Publishes what it changed.** Dataverse's own docs confirm a table/column
change needs publishing before it takes effect in model-driven apps, so once
the changes are applied the table is published (its forms and views come
with it) and the run ends with "Published.". Confirming the import is the only
question asked. Nothing is published when nothing was applied: no changes,
a declined prompt, or `--whatif`. Pass `--no-publish` to write the changes
without publishing them. See
[`docs/yaml-conventions.md`](docs/yaml-conventions.md#importing-tables-table-import)
for the full detail, including exactly why each excluded column type is
excluded.

#### `table create`

Creates a table that doesn't exist yet, from a `*.table.yml` file. Only the
table and its primary name column are created; every other column is added
afterwards with `table import`. Needs sign-in.

```
d365architect table create --input tn_project.table.yml --solution TNCore
```

| Option            | Description                                                                 | Required |
|-------------------|------------------------------------------------------------------------------|----------|
| `-i, --input`     | Path to the `*.table.yml` file describing the table                          | Yes      |
| `-s, --solution`  | Unique name of a solution to add the new table to as it's created            | No       |
| `-y, --yes`       | Skip the confirmation prompt and create the table immediately                | No       |
| `--whatif`        | Only show what would be created — never prompt and never write anything      | No       |
| `--no-publish`    | Don't publish the table after creating it                                    | No       |

The file must give `schemaName` (with its publisher prefix), `ownershipType`
(`UserOwned` or `OrganizationOwned` only), `primaryNameAttribute` (the logical
name of a String column listed under `attributes`), and both display names.
Nothing is guessed: anything missing or invalid is listed in one run and
nothing is sent. Activity, elastic and virtual tables aren't supported.
Dataverse sets the primary name column's MaxLength to 850 whatever the file
says (confirmed live with 100 sent).

If the table already exists, the command says so ("already exists, nothing to
create") and exits 0 without validating the file, so it's safe to run against
every table in a solution. Like `table import`, it publishes the table it just
created (ending with "Published."), unless `--no-publish` is passed; a table that
already exists isn't published. It never rewrites the input file. See
[`docs/yaml-conventions.md`](docs/yaml-conventions.md#creating-tables-table-create)
for the create body, the live confirmations, and the recommended workflow for a
new table (create, then `solution export`, then edit the views and forms).

### `view`

Work with D365 view (saved query) definitions.

#### `view export`

Fetches every view defined on a table from the currently signed-in
environment and saves each one as its own YAML file. Requires `auth login`
first.

```
d365architect view export --table account
```

By default this exports every view on the table — public views, Quick Find,
lookup views, associated views, and so on. Pass `--solution` to scope the
export down to just the views that solution actually customizes:

```
d365architect view export --table account --solution examplesolution
```

| Option            | Description                                                                | Required |
|-------------------|------------------------------------------------------------------------------|----------|
| `-t, --table`     | Logical name of the table whose views to export, e.g. `account`              | Yes      |
| `-s, --solution`  | Unique name of a solution to scope the export to (only that solution's views)  | No   |
| `-o, --output`    | Directory to write the exported YAML files into. Defaults to the current directory | No |

Each view is written as `<view-name>.view.yml`, following the same
`<name>.<asset type>.yml` convention as `table export` — e.g. "Active
Accounts" becomes `active-accounts.view.yml`. A view's FetchXML and
LayoutXML are kept verbatim rather than decomposed into a friendlier shape,
since (unlike a table's columns) there's no bulk metadata endpoint to
double-check that decomposition against.

#### `view import`

Writes a `*.view.yml` file's name/description/FetchXML/LayoutXML directly back
into Dataverse, or creates the view if it doesn't exist yet. Needs sign-in.

```
d365architect view import --input active-accounts.view.yml
```

| Option            | Description                                              | Required |
|-------------------|--------------------------------------------------------------|----------|
| `-i, --input`     | Path to the `*.view.yml` file to import                        | Yes      |
| `-s, --solution`  | Unique name of a solution to add the view to as it is created or changed | No |
| `-y, --yes`       | Skip the confirmation prompt and import immediately             | No       |
| `--whatif`        | Only show the diff — never prompt and never write anything      | No       |
| `--no-publish`    | Don't publish the view's table after importing                  | No       |

Each exported file carries the view's `savedQueryId`. Import uses it to pick
the target view, so two live views sharing a name no longer clash; an id that
is not found live is an error (never a fallback to the name), and an id that
belongs to a view on a different table is refused. When the view's live name
differs from the file's `view:`, import renames it to that name, and the plan
shows it as `name: 'old' -> 'new'`. The rename is confirmed like any other
change and is written with the rest of the view. If another view on the same
table already has the new name, a warning is printed and the rename still goes
ahead, since Dataverse allows duplicate view names. Without `savedQueryId`,
import matches on table and name and refuses an ambiguous match, listing the
candidate ids to copy into the file. Matching by name can't rename a view, so a
changed name in such a file creates a new view instead.

A view that matches nothing is created. A file with no `savedQueryId` whose
table + name matches no live view is shown in the plan as `+ view '<name>'
(create)`, and is confirmed like any other change. A stale `savedQueryId` is
still an error and never creates a view. A new view must be public: leave
`queryType` out (or set it to `MainApplicationView`), since Dataverse only
accepts that type on create. A new view needs `columns` or a raw `layoutXml`;
with a raw `layoutXml` it also needs `fetchXml`. Created views are published
like changed ones (see below).

A hand-written file can list `columns` instead of a raw `layoutXml`. Each
entry is a column name, or a `name`/`width` mapping (width in pixels,
default 150). The tool generates the grid, adds any listed column missing
from the FetchXML, and fills in the grid's `object` type code from the live
table, so the layout works without knowing that code. Giving both `columns`
and `layoutXml` is refused. A new view with `columns` and no `fetchXml` gets a
minimal FetchXML for its table:

```yaml
view: Active Accounts (Example)
entity: account
columns:
  - name
  - accountnumber
  - name: telephone1
    width: 200
```

Simpler than `form import`: since FetchXML/LayoutXML are kept verbatim
(never decomposed and rebuilt), the diff compares the live values against
the local YAML directly, with no canonicalization step needed first. Dataverse
adds a `savedqueryid` attribute to the stored FetchXML on save; a file that
leaves it out isn't shown as a change. Only `name` (when it differs, as above),
`description`, `fetchXml` and `layoutXml` are ever written on an update — a
view's type, default status, and Quick Find flag are never changed by this
command. Unless `--yes` is passed, you get a confirmation prompt (defaulting
to "no") before anything actually changes in Dataverse. Pass `--whatif` to
see the diff and stop there — no prompt, no write, regardless of `--yes`.

`--solution` (sent as the `MSCRM.SolutionUniqueName` header) adds whatever is
created or changed to that solution. A view created on a table that isn't in
the solution yet still joins it.

**Publishes what it changed.** A view's changes aren't visible until its table
is published (Dataverse publishes a view with its table), so once a view is
created or updated its table is published, with no second prompt. Nothing is
published when nothing was applied (no changes, declined, `--whatif`). Pass
`--no-publish` to skip it.

### `form`

Work with D365 form definitions.

#### `form export`

Fetches one form from a table in the currently signed-in environment and
saves it as YAML. Requires `auth login` first.

```
d365architect form export --table account
```

Without `--form-id`, this looks up every form on the table (id, name, type
only — not each one's full FormXml) and prompts you to choose one
interactively, arrow keys + Enter:

```
? Select a form to export from account:
> Account Main Form
  Account Quick Create
  Account Card Form
  Account Quick View Form
(Move up/down to reveal more forms)
```

Pass `--form-id` to skip the prompt and export a specific form directly —
useful for scripting, or once you already know which form you want:

```
d365architect form export --table account --form-id 00000000-0000-0000-0000-000000000000
```

Pass `--solution` to scope the interactive list (or validate `--form-id`
against) just the forms that solution actually customizes:

```
d365architect form export --table account --solution examplesolution
```

| Option            | Description                                                                | Required |
|-------------------|------------------------------------------------------------------------------|----------|
| `-t, --table`     | Logical name of the table whose forms to choose from, e.g. `account`         | Yes      |
| `-f, --form-id`   | Id of the form to export. Omit to choose interactively from a list           | No       |
| `-s, --solution`  | Unique name of a solution to scope the list (or the form id check) to        | No       |
| `-o, --output`    | Directory to write the exported YAML file into. Defaults to the current directory | No |
| `--from-xml`      | Export from this local FormXML file instead of a live environment. No sign-in | No |
| `--type`          | With `--from-xml`: the form type (`Main`, `Quick View Form`, `Card`, ...). Defaults to `Main` | No |

`--from-xml` reads a form from a local file instead of Dataverse, with no
sign-in: either a solution export's `Entities/<table>/FormXml/<type>/{id}.xml`
(its `formid` and form name come from the file) or a bare `<form>` (the
file name stands in for the form name). The YAML is exactly what a live
export would write for the same FormXML. With `form build-xml --base`
(below) this makes the whole round trip a file operation — see issue #59.

```
d365architect form export --from-xml "Entities/Account/FormXml/main/{id}.xml" --table account
```

The form is written as `<form-name>.form.yml`, following the same
`<name>.<asset type>.yml` convention as `table export`/`view export` — e.g.
"Account Main Form" becomes `account-main-form.form.yml`. Unlike a view,
two forms on the same table can easily share a display name — confirmed
live, a real table with three forms all named "Information", one each of
three different types — so the form's own type becomes its own extra
dot-separated segment whenever it isn't an ordinary Main form (the common
case, left exactly as before): "Information" (Quick View Form) becomes
`information.quick-view-form.form.yml`, keeping the friendly name itself
as just the first, plain segment rather than fusing name and type into one
hyphenated blob — and not a same-named file silently overwriting the Main
form's own export from an earlier run. The YAML
carries the form's own `formId` too — `form import` (below) matches
against that directly, so a local rename or two forms sharing a name never
risks sending an update to the wrong record.

Unlike a view's FetchXML/LayoutXML, a form's FormXML isn't kept verbatim —
it's decomposed into `tabs` → `columns` → `sections` → `controls` (plus
`headerControls`/`footerControls` for anything pinned outside a tab). Both
levels of column layout are kept, not flattened away: a tab's own
side-by-side `columns` (each with its width), and a section's own internal
column count when it lays its fields out into more than one — a real
distinction, since two sections in different tab-columns render next to
each other rather than stacked, and a section's own multi-column layout
changes how its fields group visually even though the field list itself is
still just one flat, row-major list either way. Each control lists its id,
the attribute it's bound to (when it's bound to one), its label, and which
control renders it — as a friendly name (`control: SingleLineText`,
`Lookup`, `Subgrid`, ...) for one of Dataverse's own confirmed standard
controls, or the raw class id (`customControlId`) for a custom/PCF control
or one not yet in that list — see `docs/yaml-conventions.md`'s Rule 4 and
`StandardFormControls` for the full set and how each entry was confirmed
rather than guessed. A raw XML blob of a form's layout markup isn't
something you can usefully review, diff, or drive a bulk change from; this
structure is. Every control is captured this way, not just simple fields —
a subgrid's target table/relationship/view, a web resource's name, a quick
view control's source form, and so on all show up structurally under that
control's `parameters`, converted from XML to nested YAML using the XML's
own element names rather than modeled property-by-property per control
type (FormXML has well over a dozen of them, each with its own shape). A
control can also carry `additionalControls` — alternates attached via the
form designer's "add a component" feature (a Calendar control added to a
subgrid, or per-client Web/Phone/Tablet replacements) — captured from
FormXML's separate `controlDescriptions` section rather than missed
entirely just because it lives outside the usual cell/control tree. A
control can also carry its own `events` (field-level "on change" logic),
and `visible: false` on a control marks a field that's deliberately hidden
rather than simply absent from the form.

Beyond a control's own content, the form itself carries `ancestor` (the
form it's derived from), `hiddenFields` (fields tracked but never rendered
on any tab), `displayCondition` (when this form is offered as a choice, and
to which security roles), `libraries` (JavaScript files it loads), and
`events` (its form-wide OnLoad/OnSave-style business logic) — none of
these are layout, but they're real, common, and previously invisible
otherwise. See [`docs/yaml-conventions.md`](docs/yaml-conventions.md) for
the full audit of what's captured against Microsoft's own FormXML schema,
including what's deliberately still out of scope and why. The one real
content gap is dashboards: their tiles are chart/visualization elements
rather than `<control>` elements at all, so a dashboard form's
tabs/columns/sections come back with no controls in them.

#### `form build-xml`

Rebuilds FormXML from a `*.form.yml` file — the reverse of `form export`'s
decomposition. Needs sign-in: it looks up the form's current, live
FormXML first — by the YAML's own `formId` when it has one (the same
preference `form import` uses, and needed for the same reason: several
forms can share a display name, and only an id tells them apart), falling
back to table + name for an older file — and patches only the elements
this tool manages onto that document, rather than building a new `<form>`
from scratch — so anything this tool has never decomposed (`Navigation`,
`clientresources`, `RibbonDiffXml`, root chrome attributes, ...) survives
untouched because it's never modified, not because this tool reconstructed
it. When nothing matches (a brand-new form this YAML describes but hasn't
been created in Dataverse, or a `formId` that no longer resolves to
anything), it falls back to building fresh from just the YAML instead.
This is purely a local inspection/validation tool — `form import` (below) doesn't call this
command or depend on it in any way; it does its own independent
retrieve-and-patch.

```
d365architect form build-xml --input account-main-form.form.yml
```

| Option          | Description                                            | Required |
|-----------------|----------------------------------------------------------|----------|
| `-i, --input`   | Path to the `*.form.yml` file to rebuild FormXML from     | Yes      |
| `-o, --output`  | Path to write the rebuilt FormXML to. Defaults to `<input>.xml` | No |
| `--base`        | Patch this local FormXML file instead of the live form. No sign-in | No |

`--base` patches a local FormXML file (a solution export or a bare
`<form>`) instead of the live form, with no sign-in. A solution-export base
keeps its wrapper (`formid`, names) around the rebuilt `<form>`, so the
output can be compared directly with the file it came from:

```
d365architect form build-xml --input account.form.yml --base "Entities/Account/FormXml/main/{id}.xml" -o rebuilt.xml
```

This refuses to run on a dashboard-type form rather than silently produce
one with none of its visualizations: their tiles live inside `<tabs>` and
this tool never decomposes them. For a genuinely new form with no live counterpart yet,
it's safe to treat the output as complete for a form built entirely from
this tool's own YAML, but the same gap list as before still applies in that
case: anything this tool documents as a deliberate gap simply won't be in
the output, since there's no prior document to have carried it. See
[`docs/yaml-conventions.md`](docs/yaml-conventions.md#rebuilding-formxml-form-build-xml)
for the full detail, including how ids this tool never captured (a
tab/section/cell's own GUID, a control's `uniqueid`, ...) are derived
deterministically so re-running this on unchanged YAML produces
byte-identical output rather than a spurious diff every time.

Before writing, the rebuilt FormXML is checked against Microsoft's own
official FormXML XSD schema (vendored in this repo — see
`D365 Architect/Resources/FormXmlSchema/NOTICE.md`); any violation is
printed, and — since this command only ever writes a local file, with
nothing live at stake — it never blocks the write regardless of what's
found. Real, live Dataverse FormXML is confirmed to violate this same
schema in at least one way (`headerdensity`/`showinformselector`),
unrelated to anything `form build-xml` does. That confirmed-safe exception
is narrow, though, and doesn't extend to other violations that merely look
similar — see `form import` below for where that distinction actually
matters.

#### `form import`

Writes a `*.form.yml` file's rebuilt FormXML directly back into
Dataverse — straight from the YAML, not through `form build-xml` first (see
that command's own description above for why it's never a required step on
the way here). Needs sign-in.

```
d365architect form import --input account-main-form.form.yml
```

| Option                       | Description                                              | Required |
|------------------------------|--------------------------------------------------------------|----------|
| `-i, --input`                | Path to the `*.form.yml` file to import                       | Yes      |
| `-s, --solution`             | Unique name of a solution to add the form to as it is created or changed | No |
| `-y, --yes`                  | Skip the confirmation prompt and import immediately            | No       |
| `--whatif`                   | Only show the diff — never prompt and never write anything     | No       |
| `--allow-schema-violations`  | Proceed even with a schema violation that isn't a confirmed-safe pattern | No |
| `--allow-removals`           | Remove what's live but missing from the YAML (and not just moved). Otherwise it's kept and listed as `~ would remove` | No |
| `--allow-unexpected`         | Proceed even if the rebuilt FormXML changes something outside what the YAML changed | No |
| `--no-publish`               | Don't publish the form's table after importing                 | No       |

On an existing form, the import **patches** the live FormXML rather than
rebuilding it (issue #58): only what the YAML changed is written, and
everything else on the form — spacers, section label settings, header
layout, ids, attributes this tool doesn't model — stays exactly as it was.
The diff is against the live form exactly as Dataverse returned it. Anything
live but missing from the YAML is kept unless `--allow-removals` is passed,
and the plan lists it as `~ would remove ...`. If the rebuild would change
anything outside what the YAML changed, those changes are printed and the
import stops unless `--allow-unexpected` is passed — that would be a bug in
this tool, not your edit.

Before writing anything, this looks up the form — by the YAML's own
`formId` when it has one (the ordinary case for anything exported since
that field was added; immune to a rename or a name shared with another
form), falling back to table + name for an older file. Then it rebuilds
the FormXML (the same patch-onto-the-live-document mechanism as
`build-xml`), validates it against Microsoft's own FormXML schema, and
prints a line-level diff between what's live now and what's about to
replace it — the concrete answer to "must have a way to check differences
between client and server". If the rebuild is identical to what's already
live, nothing is written and validation is skipped. Otherwise, unless `--yes` is passed, you
get a confirmation prompt (defaulting to "no") before anything actually
changes in Dataverse. Pass `--whatif` to see the diff and stop there — no
prompt, no write, regardless of `--yes`.

**Unlike `build-xml`, a schema violation here can genuinely block the
import.** Only confirmed-safe patterns are treated as informational (`headerdensity`/
`showinformselector`, the Timeline control's activities/notes configuration,
text inside a control's `<parameters>`, and a Quick View control's
`HideQuickFormBorder`); every other violation
refuses the import outright (before the confirmation prompt is even shown)
unless `--allow-schema-violations` is passed. This isn't hypothetical
caution — a different violation was once treated the same non-blocking way
on the same reasoning, and a real import attempt with that exact shape
failed live with a raw Dataverse 400. `--yes` does not imply
`--allow-schema-violations`; they're deliberately separate opt-ins.

This also catches a control with no resolvable `control`/`customControlId`
before writing it — a second real, live-confirmed failure mode (`"The
class id cannot be null for control element..."`) that Microsoft's own
FormXML schema doesn't check at all (`classid` isn't declared required
there), so no amount of schema validation alone would ever catch it. A
control whose live counterpart already has no classid either is exempted,
so re-importing a form unchanged never trips this — see
`docs/yaml-conventions.md` for why. Also catches a `control` value that's
not one of `StandardFormControls`' recognized names (a likely typo) and
`control`/`customControlId` both set at once (mutually exclusive) — see
below.

A `formId` is authoritative: a stale one is an error and never creates a form.
Without one, the form is matched by table + name + type, where an absent
`type` means Main. A hand-written file that matches nothing that way is
created, shown in the plan as `+ form '<name>' (main, create)` and confirmed
like any other change. More than one match is refused, and the error lists
the candidate ids to copy into the file as `formId`. A dashboard is refused
outright, same as `build-xml`. `--solution` adds whatever is created or
changed to that solution.

**Publishes the change automatically** — the form's owning table is
published right after the write (a created form included), so there's no
separate manual publish step (e.g. in the maker portal) before end users see
it, as with every other import. Pass `--no-publish` to skip it.

**What this doesn't do yet**: detect that the live form was changed by
someone else since this YAML was last exported (it only compares the live
document against what's about to be written, not against what it looked
like at export time). See
[`docs/yaml-conventions.md`](docs/yaml-conventions.md#importing-formxml-form-import)
for the full detail.

### `ribbon`

Work with a table's classic ribbon customisations: its own `RibbonDiffXml`
for the form, home grid and subgrid command bars, as `<table>.ribbon.yml`.
Modern commanding (the command designer) and application ribbons are out of
scope. The file shape, mapping rules and validation errors are in
[`docs/ribbon-design.md`](docs/ribbon-design.md), with a complete example in
[`docs/examples/tn_example.ribbon.yml`](docs/examples/tn_example.ribbon.yml).
Every `ribbon` command needs `auth login` first.

The `ribbon` commands are for building ribbons in development environments.
They aren't a deployment tool: to move a ribbon to test or production, ship
the table in a solution (`--solution` makes the ribbon part of one).

There is no Web API read or write for a table's ribbon diff, so `export` and
`import` go through a temporary unmanaged solution named `tn_ribbon_<8 hex>`,
which is deleted afterwards. If the delete fails, a warning names the
solution so it can be deleted by hand; deleting it doesn't change the table.
It is created under the Default solution's publisher; the publisher makes no
difference to the ribbon that is read or written.

Both commands work from the **published** ribbon only. An import replaces
the table's whole unmanaged ribbon layer, so unpublished ribbon edits (from
the ribbon workbench, another tool, or `--no-publish`) are overwritten:
publish the table first. Published changes made by other tools are kept,
unless the preview lists them as `~ would remove` and you remove them with
`--allow-removals`.

Two imports of the same table at once: Dataverse refuses the second, which
fails and resets as any failed import does. Imports one after another that
were each previewed against an older published ribbon: the last one wins.

New tabs aren't supported: a `tabs:` entry is refused. In testing, a tab
added to a table's ribbon was stored but never appeared in the ribbon the
platform renders, while a new group added in the same import did. Add new
groups to an existing tab instead.

#### `ribbon list`

Shows a table's ribbons as the platform renders them, every layer applied:
each tab, its groups, and each group's controls (flyout and split items
indented under them), with id, label as given (`$Resources:` and
`$LocLabels:` tokens are shown raw), sequence and command id. Use it to find
the ids to anchor, hide or modify.

```
d365architect ribbon list --table account
d365architect ribbon list --table account --ribbon form
```

| Option          | Description                                                          | Required |
|-----------------|------------------------------------------------------------------------|----------|
| `-t, --table`   | Logical name of the table                                              | Yes      |
| `-r, --ribbon`  | Only this ribbon: `form`, `homeGrid` or `subGrid`. All three by default | No       |

#### `ribbon export`

Writes `<output>/<table>.ribbon.yml` holding only what the table's own
unmanaged diff contains: a table with one custom button exports one button
and nothing out-of-the-box. A fragment this tool can't model exactly is kept
verbatim under `raw`, so exporting and importing again changes nothing. A
table with no ribbon customisations writes no file and says so.

When the diff adds controls to a group, the table's three published ribbons
are read too, to tell which containers are groups. If one of those reads fails
or returns XML that can't be parsed, the command says it couldn't export the
table's ribbon and why, writes no file, and exits with 1.

```
d365architect ribbon export --table account
```

| Option            | Description                                                                | Required |
|-------------------|------------------------------------------------------------------------------|----------|
| `-t, --table`     | Logical name of the table                                                    | Yes      |
| `-o, --output`    | Directory to write into. Defaults to the current directory                  | No       |

#### `ribbon import`

Merges a `*.ribbon.yml` into the table's live diff and writes the merged diff
back by importing a solution package. The imported diff replaces the table's
whole diff, so the file is never written on its own: a live customisation the
file doesn't mention is kept and listed as `~ would remove`, and removed only
with `--allow-removals`.

```
d365architect ribbon import --input account.ribbon.yml --solution examplesolution
d365architect ribbon import --input account.ribbon.yml --whatif
```

Before anything is written it prints the plan (`+` add, `*` change,
`- remove`, `~ would remove`), one line per fragment, naming the fragment and
the file entry it comes from, such as
`+ CustomAction:tn.tn_example.Form.Extend (button tn.tn_example.Form.Extend)`.
An override of an existing control in its place has `(in place)` after its
id, before the entry: `* CustomAction:X (in place) (modify X)`. Then any
warnings, and a line diff
of the live and merged diff. Adding or changing a command or rule that other controls share
is a warning listing those controls, not a block. A file with validation
errors is refused with every reason and its YAML path, and nothing is
written. Then you're asked to confirm (`--yes` skips the question, `--whatif`
stops after the diff). A second import of the same file reports "No changes".

The CLI checks what the file itself defines: its commands, rule references,
anchors and targets. References inside `raw` entries (`Location` targets,
`$LocLabels:`) are left to Dataverse, which rejects a broken one on import.

After a successful import the table is published and its diff read back:
Dataverse accepts a diff it can't use (for example one that fails the ribbon
schema) with a success and applies nothing, and the read-back is what catches
that. A failed import is reported with Dataverse's reason and is never
published. The table's unpublished layer is then reset to the published diff
read at preview. If the import timed out or was cancelled and its job can't be
confirmed as finished within 5 minutes, there is no reset: a warning says the
unpublished layer may have changed, and to run `ribbon import` again before
publishing anything. It also names the import's temporary solution
(`tn_ribbon_<hex>`), which the import may leave behind: delete it if it is
still there once the import has finished.

Ctrl+C during `ribbon import`'s write cancels it the same way: the layer is
reset, the temporary solution is deleted, nothing is published, and the command
ends with "Cancelled." and exit code 1. This can take a few minutes; a second
Ctrl+C ends the tool at once, without the reset. Ctrl+C before the import is
sent, including at `ribbon import`'s confirmation prompt (whatever the answer),
writes nothing, so there is nothing to reset: the command ends with
"Cancelled." and exit code 1. Ctrl+C while publishing, after the "Imported."
line, isn't rolled back: a warning says the ribbon was written but may not be
published (publish the table, or run `ribbon import` again), then the command
ends the same way. In `solution import` the same holds for a ribbon file's
write and publish once the run's "Import N changes?" question has been
answered yes; Ctrl+C at that question is not covered by these rules.

Run one ribbon import of a table at a time. Dataverse refuses a solution
import while another one is running, so the second import fails and resets
the table's unpublished layer to the diff it read at preview. That reset can
overwrite the first import's change before it is published, and the first
import's read-back then reports that the published diff differs.

With `--solution`, if adding the table to the solution fails after the
ribbon was written, a warning says the ribbon was written but not published,
the error is reported and the exit code is 1. Run `ribbon import` again, or
publish the table. Ctrl+C during that step gives the same warning, saying the
step was cancelled rather than failed, and the command ends with "Cancelled."
and exit code 1.

| Option             | Description                                                                | Required |
|--------------------|------------------------------------------------------------------------------|----------|
| `-i, --input`      | Path to the `*.ribbon.yml` file                                              | Yes      |
| `-s, --solution`   | Solution the ribbon becomes part of: the table is added to it without its subcomponents when it isn't in it yet. A table in it as a shell is refused | No |
| `-y, --yes`        | Skip the confirmation prompt                                                 | No       |
| `--whatif`         | Only show the plan and diff; never prompt or change the table's ribbon. The preview still creates and deletes a temporary solution, so it needs those privileges | No |
| `--no-publish`     | Write but don't publish                                                      | No       |
| `--allow-removals` | Remove live customisations the file doesn't mention instead of keeping them | No       |

With `--no-publish` the command warns that later reads and imports see only
the published diff: importing the table's ribbon again before publishing
merges against the older published diff and overwrites the pending change.

After a publish, the form's command bar can take up to 15 minutes to show
ribbon changes. If it hasn't by then, run `ribbon regenerate-metadata`, then
clear the browser's site data for the environment and reload the form.
`ribbon export` shows what is published straight away. `ribbon import` and
`solution import` print a one-line reminder of this after they publish.

#### `ribbon regenerate-metadata`

Starts ribbon metadata regeneration for the whole environment, the same as
Command Checker's "Regenerate ribbon metadata" button. Use it when a form's
command bar still shows an old ribbon after a publish. It affects every table
and runs in the background for several minutes, so the command says so and
asks for confirmation first. Once it has started, wait a few minutes, then
clear the browser's site data for the environment and reload the form. The
command doesn't wait for the regeneration to finish.

```
d365architect ribbon regenerate-metadata
d365architect ribbon regenerate-metadata --yes
```

| Option      | Description                  | Required |
|-------------|------------------------------|----------|
| `-y, --yes` | Skip the confirmation prompt | No       |

### `solution`

Work with a whole D365 solution — every table, view, form, and global
choice it customizes — rather than one asset at a time.

#### `solution export`

Fetches every asset type this tool supports for one solution from the
currently signed-in environment, and writes it all as YAML under one
folder. Requires `auth login` first.

```
d365architect solution export --solution examplesolution
```

Which tables to export is discovered from the solution itself — unlike
`table export`/`view export`/`form export`, `--table` is optional
here, since a solution's own Entity components already say which tables it
touches. To export only some tables, pass `--table` (repeatable). Everything is written under `<output>/<solution>/`:

```
examplesolution/
  choices.yml                       (only written if the solution customizes any)
  account/
    account.table.yml
    active-accounts.view.yml
    account-main-form.form.yml
    account.security.yml            (only written if a role of the solution holds a privilege on the table)
    account.ribbon.yml              (only written if the table has ribbon customisations)
  contact/
    contact.table.yml
    ...
  roles/
    his-user.role.yml               (one per role of the solution)
    his-super-user.role.yml
```

Each table's `<table>.security.yml` and each role's `roles/<role-name>.role.yml`
are the files `security export` writes — see [`security`](#security) for what
goes in each. With `--table`, only those tables' security files are written
and `roles/` is skipped.

Each table gets its own sub-folder, named after its logical name, holding
that table's `*.table.yml` plus every `*.view.yml`/`*.form.yml` the solution
customizes on it — the same file-naming convention `table export`/`view
export`/`form export` already use, just organized per table instead of
dumped flat. Global choices aren't scoped to any one table, so they're
written once, at the solution's own root, as `choices.yml` — the same shape
`choice export` produces — and only when the solution customizes at least
one; a solution with none gets no `choices.yml` file at all rather than an
empty one.

| Option            | Description                                                                | Required |
|-------------------|------------------------------------------------------------------------------|----------|
| `-s, --solution`  | Unique name of the solution to export                                        | Yes      |
| `-o, --output`    | Directory to create the solution's own folder under. Defaults to the current directory | No |
| `-t, --table`     | Limit the export to this table (logical name, case-insensitive; repeatable). Skips `choices.yml` and `roles/`. Errors on a name not in the solution | No |

#### `solution import`

Walks a folder previously written by `solution export` and imports every
file found, in stages. First, every `*.table.yml` is checked, the tables that
don't exist live yet are listed, and after one "Create these N tables?" they
are all created in one Dataverse transaction. Then `choices.yml`, then, for
each table sub-folder, its `*.table.yml` (columns), then its `*.view.yml`
file(s), then its `*.form.yml` file(s), then its `*.ribbon.yml`, then its `*.security.yml`. Last come
the role files in `roles/` (which is not a table folder), after every table
folder. Each preview reads live state afresh, so a table created in the first
stage is visible to the rest.

```
d365architect solution import --input ./examplesolution --solution examplesolution
```

| Option                       | Description                                                             | Required |
|------------------------------|--------------------------------------------------------------------------|----------|
| `-i, --input`                | Path to a solution folder previously written by `solution export`        | Yes      |
| `-s, --solution`             | Unique name of the solution these files came from                        | Yes      |
| `-y, --yes`                  | Skip both confirmation prompts (create tables, import changes) and go ahead immediately | No |
| `-t, --table`                | Limit the import to this table's table/view/form/ribbon/security files (folder name, case-insensitive; repeatable). Skips `choices.yml` and the role files. Errors on a name with no folder | No |
| `--verbose`                  | Also print "No changes" for every unchanged asset (silent by default)    | No       |
| `--whatif`                   | Only show each changed asset's diff/plan — never prompt and never change anything. A ribbon file's preview still creates and deletes a temporary solution | No       |
| `--no-transaction`           | For every table import: send column create/update one request at a time instead of as a single atomic Dataverse changeset | No |
| `--allow-schema-violations`  | For every form import: proceed even if the rebuilt FormXML has a schema violation Dataverse might reject outright | No |
| `--allow-removals`           | For every form import: remove what's live but missing from the YAML instead of keeping it. For every ribbon file: remove live ribbon customisations of the table the file doesn't mention. For every security and role file: remove a privilege the role holds live but the file leaves out or sets to `None` | No |
| `--allow-unexpected`         | For every form import: proceed even if the rebuilt FormXML changes something outside what the YAML changed | No |
| `--no-publish`               | For every table, choice, view, form and ribbon import: don't publish after importing | No |
| `--no-skip`                  | Fully preview every view and form file, even one the import cache says can't have changed | No |

After the create stage, every file is previewed, through the same logic as
`table import`/`view import`/`form import`/`choice import` — its own diff, its
own column/choice plan, its own schema-violation gate. Only the diffs of the
files that changed are printed (unchanged ones are silent unless `--verbose`),
then you're asked once — "Import N changes?" — and yes applies them all, in
the order above. Once every change is applied, each table that had one (a
table created in this run included) is published once, and the global
choices in one call, rather than once per changed file. A table's ribbon is
published on its own, followed by its read-back, so a table with a ribbon
change and another change is published twice. A table whose publish
fails is reported, the rest still publish, and the exit code is non-zero.
`--no-publish` turns publishing off for all of them. `--yes` skips both
prompts; `--whatif` prints the diffs and never prompts or changes anything (a ribbon file's preview still creates and deletes a temporary solution). The run ends
with a summary, e.g. `5 changed, 55 unchanged, 0 failed`. `--solution` is
forwarded to every table create, table import, choice import, view import and
form import as their own `--solution`, so any brand-new column/lookup
relationship/global choice this run creates, and any view or form it creates
or changes, actually joins the solution it came from, rather than landing
wherever Dataverse's own default solution context puts it and silently not
showing up in a later `solution export` of the same solution.
`--no-transaction`/`--allow-schema-violations` are forwarded to the table/form
imports.

A view or form file that hasn't been edited since the last `solution export` or `solution import`, and hasn't changed in Dataverse since (its `versionnumber` is the same), is counted as unchanged without the full preview, which makes a re-import of a large, mostly unedited solution much faster. `--verbose` prints its "No changes" line marked as skipped. Anything else is previewed in full as before: an edited file, a view or form changed in Dataverse, a file with no `savedQueryId`/`formId`, or a different environment. What each run saw is kept per environment in `%LOCALAPPDATA%\d365architect\import-cache\<environment host>.json` (the file's hash and the live version), and ignored after a tool upgrade. Deleting the folder or passing `--no-skip` gives the full preview for every file. Tables, choices and security files are always previewed in full.

A file that fails to preview (a validation error, a live rejection, a missing
counterpart, a refused schema violation) is reported and never applied, but
doesn't stop the others being previewed; the prompt notes how many failed and
will be skipped, the rest are still applied, and the exit code is non-zero.
There's no cross-file rollback: each asset's own write is atomic on its own
terms (`table import`'s changeset, in particular), but nothing ties multiple
files' writes together. Recovery is to fix the file and rerun: existing tables
are skipped, and each import applies only what still differs.

Two view files with the same `savedQueryId` both fail, changed or not, before
you're asked anything (`--whatif` reports the same), and the error names every
file sharing the id. It's usually an export after a rename: `solution export`
names view files after the view and doesn't remove the old one, so importing
both would rename the view back. Delete the file that's out of date.

Creating the tables is different. They are created together, in one
transaction, before anything else is previewed (their columns, views and forms
can't be previewed against a table that isn't there yet), so a run that
creates tables asks twice. If Dataverse rejects any of them, none is created,
the error names the table that failed with Dataverse's own reason, and the run
stops before any choice, column, view or form, since those (and other tables'
lookups) can't succeed against a table that isn't there. A table file that
can't be used (e.g. no `ownershipType`) stops the run the same way before
anything is sent. Answering no to "Create these N tables?" creates nothing and
stops the run. `--solution` reaches every create in the transaction. The
new tables are published once at the end of the run, with the others.

Under `--whatif` the tables that don't exist yet are listed as ones that would
be created, nothing is asked or written, and each such table's own
`*.table.yml` import, views, forms and security file are skipped with a note
(there's nothing live to preview them against) and counted as skipped rather
than failed. Role files aren't tied to a table folder, so they are still
previewed.

Security and role files go through the same preview as `security import`:
roles are found by name and never created, and `--solution` names the
solution whose tables a role file leaves alone. The check that no two files
disagree about one privilege (see [shared privileges](#security-import)) runs
across every security and role file of the run before you are asked.

Ribbon files go through the same preview as `ribbon import`, with the
solution's name as its `--solution`: a table not yet in the solution is added
to it without its subcomponents. `solution export` writes a table's
`<table>.ribbon.yml` only when the table has ribbon customisations, reading
every table's ribbon through one temporary solution. Every table's ribbon is
read before any file is written, so if one table's ribbon can't be read (its
diff, or a published ribbon export needs to place its controls: the read
failed, timed out, or returned XML that can't be parsed) the whole export
fails with that error and exit code 1 ("Couldn't export the ribbon of
'<table>': ..." for a timeout or unparseable XML), and writes nothing, for any
table.

### `security`

Work with the security roles of a solution as YAML: who can do what to each
table, and each role's other privileges. Roles are identified by name, never
by id, so the same files work in dev, test and prod. Both commands need
`auth login` first.

Two kinds of file, and every table privilege lives in exactly one of them:

- **`<table>/<table>.security.yml`** — one per table of the solution that at
  least one of the solution's roles holds a privilege on. It lists each such
  role with all eight privileges (`create`, `read`, `write`, `delete`,
  `append`, `appendTo`, `assign`, `share`), each at an access level: `None`,
  `User`, `BusinessUnit`, `ParentChildBusinessUnit` or `Organisation`. A table
  no role of the solution can reach gets no file at all.
- **`roles/<role-name>.role.yml`** — one per role of the solution. It lists
  the role's non-table privileges by platform name (e.g. `prvExportToExcel`)
  and, under `tables:`, its privileges on tables that are *not* in the
  solution. Only privileges the role holds are listed: a privilege left out
  is not held.

Roles that aren't in the solution are never exported, however much access
they have.

```yaml
# tn_complaint/tn_complaint.security.yml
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

```yaml
# roles/his-user.role.yml
name: HIS User
privileges:
  prvExportToExcel: Organisation
  prvGoMobile: Organisation
tables:
  account:
    read: Organisation
```

See `docs/yaml-conventions.md` for the full conventions.

#### `security export`

Writes the solution's table security files and role files, in the same layout
`solution export` uses.

```
d365architect security export --solution examplesolution
d365architect security export --solution examplesolution --table tn_complaint
d365architect security export --solution examplesolution --role "HIS User"
```

| Option           | Description                                                                 | Required |
|------------------|------------------------------------------------------------------------------|----------|
| `-s, --solution` | Unique name of the solution whose roles and tables are exported               | Yes      |
| `-o, --output`   | Directory to create the solution's own folder under. Defaults to the current directory | No |
| `-t, --table`    | Limit the export to this table's security file (logical name, case-insensitive; repeatable). Without `--role`, no role files are written. Errors on a name not in the solution | No |
| `-r, --role`     | Limit the export to this role's file (role name, case-insensitive; repeatable). Without `--table`, no table security files are written. Errors on a name that isn't a role of the solution | No |

With neither `--table` nor `--role` every table security file and every role
file is written; with both, both kinds are written, each limited.

#### `security import`

Writes table security files and role files back into Dataverse by changing
what each named role holds. `--input` is a solution folder (every
`<table>/*.security.yml`, then every `roles/*.role.yml`) or a single file.

```
d365architect security import --input ./examplesolution --solution examplesolution
d365architect security import --input ./examplesolution/tn_complaint/tn_complaint.security.yml
```

| Option             | Description                                                                 | Required |
|--------------------|------------------------------------------------------------------------------|----------|
| `-i, --input`      | A solution folder, or a single `*.security.yml` or `*.role.yml` file          | Yes      |
| `-s, --solution`   | Unique name of the solution the files belong to. Required for role files and for `--role` | For role files |
| `-t, --table`      | Limit a folder import to this table's security file (folder name, case-insensitive; repeatable). Without `--role`, role files are skipped. Errors on a name with no folder | No |
| `-r, --role`       | Limit a folder import to this role's file (role name, case-insensitive; repeatable). Without `--table`, table security files are skipped. Errors on a name that isn't a role of the solution | No |
| `--allow-removals` | Remove a privilege the role holds live but the file leaves out or sets to `None`. Without it, such a privilege is kept and reported | No |
| `-y, --yes`        | Skip the confirmation prompt and import immediately                           | No       |
| `--whatif`         | Only show each file's plan — never prompt and never write anything            | No       |
| `--verbose`        | When importing a folder, also print "No changes" for every unchanged file     | No       |

Every file is previewed first and its plan printed, then you're asked once —
"Import N changes?" — as `solution import` does:

```
Changes for 'tn_complaint' (table security):
  HIS User
    ~ Delete: None → User
    ~ would remove Share: User (kept)
Changes for role 'HIS User':
    + prvBulkDelete: User
```

- Raising or lowering a level adds the privilege at its new depth. The role's
  other privileges are untouched: nothing is ever replaced wholesale.
- A privilege the role holds live but the file leaves out (or sets to `None`)
  is only removed with `--allow-removals`; otherwise it is kept and reported
  as `would remove ... (kept)`.
- A table security file only compares the eight privileges on its own table,
  for the roles it names. A role file is the full picture of the role's
  privileges outside the solution: its non-table privileges, and its
  privileges on every table that isn't one of the solution's (a table held
  live but missing from `tables:` is a removal candidate). It never touches a
  table of the solution, even with `--allow-removals`: those privileges belong
  to that table's security file. This is why a role file needs `--solution`.
- A role a file names that doesn't exist in the environment fails that file
  (`Role 'HIS Auditor' not found in this environment.`); roles are never
  created. The other files are still imported, and the exit code is non-zero.
- `--table` and `--role` limit a folder import only; with a single file,
  leave them out.
- In a folder, a table's security file must be in that table's folder: a
  `tn_task/tn_task.security.yml` that says `table: tn_complaint` fails.
- Every privilege a file names is looked up before anything is written. One
  that doesn't exist (e.g. `assign: User` on an organisation-owned table,
  which has no Assign) fails the whole file; `None` for it is fine.
- A role file's `privileges:` holds non-table privileges only: a table
  privilege there (e.g. `prvWritetn_complaint`) is refused.

**Shared privileges.** Some tables share one privilege: the activity tables
(email, appointment, phonecall, …) all use `prvCreateActivity` for Create,
and so on. Changing it on one changes it on all of them, so it is treated as
one unit:

- The plan names every other table a change reaches:
  `~ Create: Organisation → User (also changes: appointment, email, phonecall)`.
- Within one run (one file, a folder, or every security and role file of a
  `solution import`), every entry covering the same role and privilege must
  ask for the same level. If they disagree (different levels, or one sets it
  and another leaves it out or sets `None`) that is a conflict: it is
  reported naming the role, the privilege and each file and table, every
  file involved fails as a whole (so nothing is half-applied) and nothing is
  written for it. Entries that agree are written once.
- A shared privilege that also covers a table of the solution belongs to that
  table's security file: `security export` leaves it out of the role file, a
  role file that would change it is refused, and leaving it out of a role
  file never makes it a removal candidate.

### `schema`

Work with this tool's YAML schema.

#### `schema export`

Writes a [JSON Schema](https://json-schema.org/) describing one of this
tool's curated YAML shapes to disk — generated directly from this tool's own
model (property names, required fields, and descriptions all come straight
from the source), so it can't drift out of sync the way a hand-written copy
could. No sign-in needed.

```
d365architect schema export --for table
d365architect schema export --for view
d365architect schema export --for form
d365architect schema export --for choice
d365architect schema export --for security
d365architect schema export --for role
d365architect schema export --for ribbon
```

| Option         | Description                                  | Required |
|----------------|------------------------------------------------|----------|
| `-f, --for`    | Which asset type to generate a schema for: `table`, `view`, `form`, `choice`, `security`, `role` or `ribbon`. Defaults to `table` | No |
| `-o, --output` | Path to write the schema to. Defaults to `schema/<asset-type>.schema.json` | No |

A dev-time-only detail: descriptions come from this assembly's own
`d365architect.xml` doc-comments file, which sits next to `d365architect.dll`/`.exe`
in an ordinary build but isn't part of the [standalone single-file
build](#getting-the-tool) above. Run this command from a regular
`dotnet build`/`dotnet run` output (which is what maintaining this repo
already does), not the standalone `.exe`, or the generated schema's
per-field descriptions will be blank — every other command is unaffected.

This repository commits its generated schemas at
[`schema/table.schema.json`](schema/table.schema.json),
[`schema/view.schema.json`](schema/view.schema.json),
[`schema/form.schema.json`](schema/form.schema.json),
[`schema/choice.schema.json`](schema/choice.schema.json),
[`schema/security.schema.json`](schema/security.schema.json),
[`schema/role.schema.json`](schema/role.schema.json) and
[`schema/ribbon.schema.json`](schema/ribbon.schema.json) — a `dotnet build`
regenerates all of them automatically (see `docs/DEVELOPING.md`), so they stay
in sync with a model's shape without anyone needing to remember to run this
command by hand. D365 developers can point their editor at them for inline
validation and autocomplete while hand-editing or reviewing
`*.table.yml`/`*.view.yml`/`*.form.yml`/`*.choice.yml`/`*.security.yml`/`*.role.yml`/`*.ribbon.yml` files:

- **If you have this repo cloned**, it's already wired up — `.vscode/settings.json`
  maps `*.table.yml`, `*.view.yml`, `*.form.yml`, `*.choice.yml`,
  `*.security.yml`, `*.role.yml` and `*.ribbon.yml` files to their local
  schemas, so VS Code's
  [YAML extension](https://marketplace.visualstudio.com/items?itemName=redhat.vscode-yaml)
  validates them automatically.
- **Anywhere else** (a project folder that's never had this repo cloned into
  it — the common case if you only have `d365architect.exe` on your system
  PATH), run `schema configure-vscode` (below) to wire up VS Code for that
  folder in one step — see [Setting this up without the CLI](#setting-this-up-without-the-cli)
  instead for doing it by hand, or for an editor other than VS Code.

#### `schema configure-vscode`

Writes (or merges into) `.vscode/settings.json` in a folder so VS Code's YAML
extension validates `*.table.yml`/`*.view.yml`/`*.form.yml`/`*.choice.yml`/`*.security.yml`/`*.role.yml`/`*.ribbon.yml` files there
automatically — no sign-in needed, and no local clone of this repo required
either: it points at this repository's raw schema files on GitHub, the same
URLs documented under [Setting this up without the CLI](#setting-this-up-without-the-cli)
below, rather than a local path, since a `d365architect.exe` installed on the
system PATH could be run from any folder with no schema files anywhere near it.

```
d365architect schema configure-vscode
d365architect schema configure-vscode --pre-release
```

| Option           | Description                                                        | Required |
|------------------|------------------------------------------------------------------------|----------|
| `--release`      | Point at the latest stable release (the `main` branch's schemas). The default | No |
| `--pre-release`  | Point at the latest pre-release (the `develop` branch's schemas) instead | No |
| `-p, --path`     | Folder to write `.vscode/settings.json` into. Defaults to the current directory | No |

Only ever touches the `yaml.schemas` entries for `*.table.yml`/
`*.view.yml`/`*.form.yml`/`*.choice.yml`/`*.security.yml`/`*.role.yml`/`*.ribbon.yml` — any other setting already in the file, and any
other `yaml.schemas` entry (your own schemas for other file types), is left
alone. Re-running it (e.g. switching from `--release` to `--pre-release`)
replaces just those entries rather than adding duplicates. One
trade-off worth knowing: if `.vscode/settings.json` already exists, this
rewrites it as plain JSON — any comments in the existing file won't survive
(you'll see a note printed when that happens).

#### Setting this up without the CLI

For an editor other than VS Code, or to see exactly what `configure-vscode`
above writes: add a workspace setting pointing at the raw files on GitHub:

```json
{
  "yaml.schemas": {
    "https://raw.githubusercontent.com/TrueNorthIT/D365-Architect/main/schema/table.schema.json": "*.table.yml",
    "https://raw.githubusercontent.com/TrueNorthIT/D365-Architect/main/schema/view.schema.json": "*.view.yml",
    "https://raw.githubusercontent.com/TrueNorthIT/D365-Architect/main/schema/form.schema.json": "*.form.yml",
    "https://raw.githubusercontent.com/TrueNorthIT/D365-Architect/main/schema/choice.schema.json": "*.choice.yml",
    "https://raw.githubusercontent.com/TrueNorthIT/D365-Architect/main/schema/security.schema.json": "*.security.yml",
    "https://raw.githubusercontent.com/TrueNorthIT/D365-Architect/main/schema/role.schema.json": "*.role.yml",
    "https://raw.githubusercontent.com/TrueNorthIT/D365-Architect/main/schema/ribbon.schema.json": "*.ribbon.yml"
  }
}
```

or reference it per-file with a leading comment:

```yaml
# yaml-language-server: $schema=https://raw.githubusercontent.com/TrueNorthIT/D365-Architect/main/schema/table.schema.json
entity: account
```

This works in any editor that speaks the `yaml-language-server` protocol
(not just VS Code), fetched over plain HTTPS with no clone, no CLI, and no
auth needed — the repository is public.

Which branch to point at depends on how current you want to be:

| Branch    | Use for                                                        |
|-----------|------------------------------------------------------------------|
| `main`    | The latest stable release.                                     |
| `develop` | Pre-release — schema changes that have landed ahead of the next release. |

Swap `main` for `develop` in either URL above to track pre-release schema
changes as they land. Either way, pointing at a branch means the schema
can change under you whenever that branch does; pin the URL to a tag or
commit SHA instead if you want it to stay fixed.

## Getting help

- Add `--help` to any command to see its full list of options.
- Found a problem, or have a suggestion? Open an issue in this repository.

## Contributing

See [`docs/DEVELOPING.md`](docs/DEVELOPING.md) for the architecture, service
breakdown, and conventions this codebase follows, and
[`docs/yaml-conventions.md`](docs/yaml-conventions.md) for the design rules
the exported YAML follows — what an absent field means, and how a converted
structure (e.g. a form control's parameters) maps back to its source shape.
Both are written for whoever's working on the tool itself, not end users of
the CLI.
