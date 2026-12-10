using System.Text.Json.Nodes;

namespace D365Architect.Services.Dataverse;

/// <summary>
/// Thin wrapper over the Dataverse Web API. Takes an already-issued access
/// token per call rather than owning authentication itself — that's
/// <see cref="Authentication.IAuthenticationService"/>'s job.
/// </summary>
public interface IDataverseClient
{
    Task<WhoAmIResult> WhoAmIAsync(Uri environmentUrl, string accessToken, CancellationToken cancellationToken);

    /// <summary>Best-effort lookup; returns null rather than throwing if it fails.</summary>
    Task<string?> TryGetUserFullNameAsync(Uri environmentUrl, string accessToken, Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Fetches a table's metadata (including its columns) from the Web API's
    /// EntityDefinitions endpoint, as raw JSON — the shape
    /// <see cref="Conversion.EntityJsonDefinitionReader"/> reads.
    /// </summary>
    Task<string> GetEntityDefinitionJsonAsync(Uri environmentUrl, string accessToken, string entityLogicalName, CancellationToken cancellationToken);

    /// <summary>
    /// True when a table with this logical name exists live, false when
    /// Dataverse answers 404 for it; any other failure throws. What
    /// <c>table create</c> checks before writing anything, so a table that is
    /// already there is reported and left alone rather than POSTed again.
    /// </summary>
    Task<bool> EntityExistsAsync(Uri environmentUrl, string accessToken, string entityLogicalName, CancellationToken cancellationToken);

    /// <summary>
    /// Creates a brand-new table: <c>POST EntityDefinitions</c> with
    /// <paramref name="entityMetadata"/> (see <see cref="EntityMetadataJsonBuilder.BuildCreateBody"/>).
    /// <paramref name="solutionUniqueName"/>, when given, is sent as the
    /// <c>MSCRM.SolutionUniqueName</c> header so the table joins that
    /// solution as it is created - see <see cref="CreateAttributeAsync"/>.
    /// </summary>
    Task CreateEntityAsync(Uri environmentUrl, string accessToken, JsonObject entityMetadata, string? solutionUniqueName, CancellationToken cancellationToken);

    /// <summary>
    /// Resolves a solution's unique name to the MetadataIds of the Attribute
    /// components it contains — i.e. which columns that solution actually
    /// customizes, as opposed to a table's full merged metadata. Returns
    /// null if no solution with that unique name exists.
    /// </summary>
    Task<IReadOnlySet<Guid>?> TryGetSolutionAttributeMetadataIdsAsync(Uri environmentUrl, string accessToken, string solutionUniqueName, CancellationToken cancellationToken);

    /// <summary>
    /// Resolves a solution's unique name to the logical names of the tables
    /// (Entity) it contains — what <c>solution export</c> uses to discover
    /// which tables to export, since (unlike Attribute/View/SystemForm/
    /// Option Set, each already scoped to one already-known table or the
    /// whole environment) there's no other way to ask "which tables does
    /// this solution touch" first. Returns null if no solution with that
    /// unique name exists; an empty list if the solution exists but claims
    /// no table components at all (e.g. a solution that only carries global
    /// choices).
    /// </summary>
    Task<IReadOnlyList<string>?> TryGetSolutionEntityLogicalNamesAsync(Uri environmentUrl, string accessToken, string solutionUniqueName, CancellationToken cancellationToken);

    /// <summary>
    /// True when <paramref name="entityLogicalName"/> is itself an Entity
    /// solution component of <paramref name="solutionUniqueName"/> with
    /// <c>rootcomponentbehavior</c> 0 ("Include Subcomponents", including a
    /// null value — every component predating that field, which behaved the
    /// same way before it existed) — Dataverse's own default for a table
    /// created inside that solution, or one explicitly set to "include all
    /// objects" in the solution explorer. Confirmed live: in that mode,
    /// Dataverse never creates separate Attribute/View/SystemForm
    /// solutioncomponent rows for that table's own columns/views/forms at
    /// all, even though they genuinely exist and belong to the solution —
    /// so <see cref="TryGetSolutionAttributeMetadataIdsAsync"/>/
    /// <see cref="TryGetSolutionSavedQueryIdsAsync"/>/
    /// <see cref="TryGetSolutionSystemFormIdsAsync"/> come back as an empty
    /// set for that table, not a partial one. Callers must treat true here
    /// as "don't filter by that empty set — export everything on the
    /// table", the same as no <c>--solution</c> at all; false (the table
    /// isn't itself a solution component, or explicitly excludes
    /// subcomponents) means the explicit per-type set is the real, accurate
    /// answer and should still be used to filter.
    /// </summary>
    Task<bool> IsSolutionEntityIncludingSubcomponentsAsync(Uri environmentUrl, string accessToken, string solutionUniqueName, string entityLogicalName, CancellationToken cancellationToken);

    /// <summary>
    /// Fetches every view (<c>savedquery</c>) defined against a table from
    /// the Web API, as raw JSON — the shape
    /// <see cref="Conversion.ViewJsonDefinitionReader"/> reads. Reflects the
    /// *published* state, same as <see cref="TryGetSavedQueryAsync"/> — see
    /// <see cref="UpdateSavedQueryAsync(Uri, string, Guid, string?, string?, string?, string?, string?, CancellationToken)"/>'s own doc comment for what that
    /// means for a just-written, not-yet-published change.
    /// </summary>
    Task<string> GetViewDefinitionsJsonAsync(Uri environmentUrl, string accessToken, string entityLogicalName, CancellationToken cancellationToken);

    /// <summary>
    /// Resolves a solution's unique name to the savedqueryids of the View
    /// components it contains — i.e. which views that solution actually
    /// customizes, as opposed to every view on a table. Returns null if no
    /// solution with that unique name exists.
    /// </summary>
    Task<IReadOnlySet<Guid>?> TryGetSolutionSavedQueryIdsAsync(Uri environmentUrl, string accessToken, string solutionUniqueName, CancellationToken cancellationToken);

    /// <summary>
    /// Fetches every form (<c>systemform</c>) defined against a table from
    /// the Web API, as raw JSON — the shape
    /// <see cref="Conversion.FormJsonDefinitionReader"/> reads.
    /// </summary>
    Task<string> GetFormDefinitionsJsonAsync(Uri environmentUrl, string accessToken, string entityLogicalName, CancellationToken cancellationToken);

    /// <summary>
    /// Fetches just enough about every form on a table to list them — id,
    /// name, type — without pulling each one's full <c>formxml</c>. Used to
    /// populate <c>form export</c>'s interactive picker before committing to
    /// decomposing (and, for a large form, transferring) the one actually
    /// chosen. See <see cref="Conversion.FormJsonDefinitionReader.ReadSummaries(string, IReadOnlySet{Guid}?)"/>.
    /// </summary>
    Task<string> GetFormSummariesJsonAsync(Uri environmentUrl, string accessToken, string entityLogicalName, CancellationToken cancellationToken);

    /// <summary>
    /// Resolves a solution's unique name to the formids of the System Form
    /// components it contains — i.e. which forms that solution actually
    /// customizes, as opposed to every form on a table. Returns null if no
    /// solution with that unique name exists.
    /// </summary>
    Task<IReadOnlySet<Guid>?> TryGetSolutionSystemFormIdsAsync(Uri environmentUrl, string accessToken, string solutionUniqueName, CancellationToken cancellationToken);

    /// <summary>
    /// Looks up a single form's current, live <c>formxml</c> by table +
    /// display name — the fallback identity for a <c>*.form.yml</c>
    /// exported before <see cref="Conversion.Models.FormDefinition.FormId"/>
    /// existed; <c>form build-xml</c> uses it unconditionally, since it only
    /// ever patches onto the live document to write a local file and has
    /// never needed a form's id at all. Returns null when no form by that
    /// name exists yet on that table — the expected case for a form this
    /// tool's YAML describes but that hasn't been created in Dataverse yet.
    /// </summary>
    /// <exception cref="AmbiguousSystemFormException">More than one form on <paramref name="entityLogicalName"/> is named <paramref name="formName"/> — this tool won't guess which one to patch.</exception>
    Task<string?> TryGetSystemFormXmlAsync(Uri environmentUrl, string accessToken, string entityLogicalName, string formName, CancellationToken cancellationToken);

    /// <summary>
    /// As <see cref="TryGetSystemFormXmlAsync"/>, but also returns the
    /// form's own id — what <c>form import</c> needs (to know which record
    /// to update) that <c>form build-xml</c> never did (it only ever writes
    /// a local file). See <see cref="ExistingSystemForm"/>. Used by
    /// <c>form import</c> only as a fallback, for a <c>*.form.yml</c> with
    /// no <c>FormId</c> of its own yet — see
    /// <see cref="TryGetSystemFormByIdAsync"/> for the ordinary, preferred
    /// path.
    /// </summary>
    /// <exception cref="AmbiguousSystemFormException">More than one form on <paramref name="entityLogicalName"/> is named <paramref name="formName"/> — this tool won't guess which one to import onto.</exception>
    Task<ExistingSystemForm?> TryGetSystemFormAsync(Uri environmentUrl, string accessToken, string entityLogicalName, string formName, CancellationToken cancellationToken);

    /// <summary>
    /// Looks up a single form directly by its <c>formid</c> — what
    /// <c>form import</c> prefers whenever the local YAML has one (see
    /// <see cref="Conversion.Models.FormDefinition.FormId"/>), since an id
    /// can't go ambiguous or stale the way a table + display name lookup
    /// can (a rename, or two forms sharing a name). Also returns the live
    /// record's own table/name (see <see cref="ExistingSystemForm.EntityLogicalName"/>/
    /// <see cref="ExistingSystemForm.Name"/>) so a caller can flag it if
    /// they've drifted from the YAML's own <c>Entity</c>/<c>Name</c> — a
    /// sign the id was copied into the wrong file, since nothing else here
    /// would otherwise catch that. Returns null when no form has that id —
    /// most likely it was deleted since this YAML was last exported.
    /// </summary>
    Task<ExistingSystemForm?> TryGetSystemFormByIdAsync(Uri environmentUrl, string accessToken, Guid formId, CancellationToken cancellationToken);

    /// <summary>
    /// Updates an existing <c>systemform</c>'s <c>formxml</c> via a PATCH
    /// request — the actual write <c>form import</c> performs. Doesn't
    /// publish the change itself — <c>form import</c> follows this with its
    /// own call to <see cref="PublishEntityAsync"/> before returning, so the
    /// write is visible to end users without a separate manual publish step.
    /// Doesn't check for a concurrent modification either (no ETag/If-Match)
    /// — see `docs/yaml-conventions.md` for what "checking differences" does
    /// and doesn't cover today.
    ///
    /// Confirmed live: an ordinary <c>systemforms</c> GET (what
    /// <see cref="TryGetSystemFormByIdAsync"/> reads) reflects the *published*
    /// <c>formxml</c>, not necessarily a write this method just made — a
    /// successful PATCH followed immediately by a GET, with no publish in
    /// between, doesn't show the change yet. This is genuine Dataverse
    /// platform behavior, not a bug here, and it's harmless in ordinary use
    /// since <see cref="PublishEntityAsync"/> always runs immediately after
    /// this — but it's exactly the kind of thing that looks like "my write
    /// didn't take" if ever investigated between the two calls.
    /// </summary>
    Task UpdateSystemFormXmlAsync(Uri environmentUrl, string accessToken, Guid formId, string formXml, CancellationToken cancellationToken);

    /// <summary>
    /// Publishes every customization on one table — forms, views, ribbons,
    /// and attributes alike — via the <c>PublishXml</c> action. Dataverse's
    /// own documented <c>ParameterXml</c> schema has no finer-grained way to
    /// publish a single <c>systemform</c> on its own: the <c>&lt;entities&gt;</c>
    /// node only ever takes a whole table's logical name (confirmed against
    /// Microsoft's own docs for <c>PublishXmlRequest.ParameterXml</c> — the
    /// one per-record exception is <c>&lt;dashboards&gt;</c>, a different,
    /// dashboard-only node that doesn't apply to an ordinary form), so
    /// publishing "just the form" <c>form import</c> just wrote actually
    /// means publishing its whole owning table.
    /// </summary>
    Task PublishEntityAsync(Uri environmentUrl, string accessToken, string entityLogicalName, CancellationToken cancellationToken);

    /// <summary>
    /// Publishes the named global choices (option sets) via the
    /// <c>PublishXml</c> action, one <c>&lt;optionset&gt;</c> per unique name
    /// under <c>&lt;optionsets&gt;</c>, in the order given: what
    /// <c>choice import</c> calls after applying. Shape confirmed on
    /// Microsoft Learn, "PublishXmlRequest.ParameterXml": "Publishes an
    /// optionset using the optionset unique name"
    /// (https://learn.microsoft.com/dotnet/api/microsoft.crm.sdk.messages.publishxmlrequest.parameterxml).
    /// </summary>
    Task PublishGlobalOptionSetsAsync(Uri environmentUrl, string accessToken, IReadOnlyList<string> optionSetNames, CancellationToken cancellationToken);

    /// <summary>
    /// Looks up a single view's id, description, fetchxml, and layoutxml
    /// together by table + display name — the same identity <c>view
    /// export</c> uses (see <see cref="Conversion.Models.ViewDefinition"/>'s
    /// own doc comment on why <c>savedqueryid</c> isn't part of this tool's
    /// YAML). Returns null when no view by that name exists yet on that
    /// table.
    /// </summary>
    /// <exception cref="AmbiguousSavedQueryException">More than one view on <paramref name="entityLogicalName"/> is named <paramref name="viewName"/> — this tool won't guess which one to update.</exception>
    Task<ExistingSavedQuery?> TryGetSavedQueryAsync(Uri environmentUrl, string accessToken, string entityLogicalName, string viewName, CancellationToken cancellationToken);

    /// <summary>
    /// Looks a view up by its <c>savedqueryid</c> directly - the by-id
    /// counterpart of <see cref="TryGetSavedQueryAsync"/>, as
    /// <see cref="TryGetSystemFormByIdAsync"/> is for forms. Unlike the
    /// by-name lookup it can't be ambiguous. Returns null when no view has
    /// that id (a 404).
    /// </summary>
    Task<ExistingSavedQuery?> TryGetSavedQueryByIdAsync(Uri environmentUrl, string accessToken, Guid savedQueryId, CancellationToken cancellationToken);

    /// <summary>
    /// Every view on one table with its <c>versionnumber</c>, in one request
    /// (<c>savedqueries?$select=savedqueryid,versionnumber&amp;$filter=returnedtypecode eq '&lt;table&gt;'</c>), keyed by <c>savedqueryid</c>.
    /// Lets <c>solution import</c> tell cheaply whether a view changed, instead of loading each one.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, long>> GetSavedQueryVersionsAsync(Uri environmentUrl, string accessToken, string entityLogicalName, CancellationToken cancellationToken);

    /// <summary>
    /// As <see cref="GetSavedQueryVersionsAsync"/> for forms
    /// (<c>systemforms?$select=formid,versionnumber&amp;$filter=objecttypecode eq '&lt;table&gt;'</c>), keyed by <c>formid</c>.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, long>> GetSystemFormVersionsAsync(Uri environmentUrl, string accessToken, string entityLogicalName, CancellationToken cancellationToken);

    /// <summary>
    /// Updates an existing <c>savedquery</c>'s <c>name</c>/<c>description</c>/
    /// <c>fetchxml</c>/<c>layoutxml</c> in one PATCH request — the actual
    /// write <c>view import</c> performs, so a rename and a FetchXML/LayoutXML
    /// change go out together. Only the non-null arguments are included in
    /// the request, matching this tool's own "an absent field means don't
    /// touch it" convention (see `docs/yaml-conventions.md` Rule 1) — pass
    /// null for anything the local YAML didn't have (and for
    /// <paramref name="name"/> unless it's a rename), not an empty string, or
    /// it would be cleared rather than left alone. A call with nothing to
    /// write sends nothing. Dataverse accepting <c>name</c> on a
    /// <c>savedquery</c> update is confirmed live (<c>ViewRenameLiveTests</c>).
    ///
    /// <paramref name="solutionUniqueName"/> is sent as <c>MSCRM.SolutionUniqueName</c> on the PATCH
    /// so the changed view joins that solution. Learn lists Update (PATCH) among the operations that
    /// accept the header, and the AddSolutionComponent page itself calls the header "a better option"
    /// for a component being created or updated
    /// (https://learn.microsoft.com/power-apps/developer/data-platform/webapi/reference/addsolutioncomponent ),
    /// so no separate AddSolutionComponent call (component type 26, Saved Query) is made. Null sends no header.
    ///
    /// Doesn't publish the change itself; <c>view import</c> follows it with
    /// <see cref="PublishEntityAsync"/> unless <c>--no-publish</c>.
    ///
    /// Confirmed live, the same platform behavior <see cref="UpdateSystemFormXmlAsync(Uri, string, Guid, string, CancellationToken)"/>'s
    /// own doc comment already notes for forms: a plain <c>savedqueries</c>
    /// GET (what <see cref="TryGetSavedQueryAsync"/> reads, and what a
    /// follow-up <c>view export</c> would use to verify this write) reflects
    /// the *published* <c>fetchxml</c>/<c>layoutxml</c>, not necessarily a
    /// write this method just made — the change genuinely took, but won't be
    /// visible via a GET (this tool's own, or the Maker UI's) until
    /// something publishes the table. The natural "import, then export to
    /// confirm" workflow will look like the import silently reverted/didn't
    /// take until that happens — worth knowing up front rather than
    /// rediscovering it.
    /// </summary>
    Task UpdateSavedQueryAsync(Uri environmentUrl, string accessToken, Guid savedQueryId, string? name, string? description, string? fetchXml, string? layoutXml, string? solutionUniqueName, CancellationToken cancellationToken);

    /// <summary>
    /// Fetches a table's own metadata — no <c>$expand=Attributes</c>, unlike
    /// <see cref="GetEntityDefinitionJsonAsync"/> — so the result is a clean
    /// round-trippable <c>EntityMetadata</c> object <c>table import</c> can
    /// mutate a couple of fields on and PUT straight back, rather than one
    /// carrying a navigation property (the expanded attribute collection)
    /// that Dataverse's own update API was never asked to accept back.
    /// </summary>
    Task<string> GetEntityMetadataJsonAsync(Uri environmentUrl, string accessToken, string entityLogicalName, CancellationToken cancellationToken);

    /// <summary>
    /// Replaces a table's own metadata via a full-object PUT — Dataverse's
    /// documented update mechanism for entity/attribute definitions alike;
    /// there's no partial-update PATCH for these. <paramref name="entityMetadata"/>
    /// should be <see cref="GetEntityMetadataJsonAsync"/>'s own result,
    /// parsed and mutated in place — see <see cref="AttributeMetadataJsonBuilder"/>'s
    /// own doc comment for why a full-object round trip, not a freshly
    /// built partial body, is how this has to work. Sends
    /// <c>MSCRM.MergeLabels: true</c> so an edited display name doesn't wipe
    /// out other languages' labels this tool never touched. Doesn't publish
    /// the change — Dataverse customizations still need publishing
    /// separately (confirmed required, unlike form/view import's still-open
    /// question — see `docs/yaml-conventions.md`).
    /// </summary>
    Task UpdateEntityAsync(Uri environmentUrl, string accessToken, string entityLogicalName, JsonObject entityMetadata, CancellationToken cancellationToken);

    /// <summary>
    /// Fetches one attribute's full, type-specific metadata (via the
    /// type-cast URL, e.g. <c>.../Attributes(LogicalName='x')/Microsoft.Dynamics.CRM.StringAttributeMetadata</c>) —
    /// the object <c>table import</c> mutates in place and PUTs back for an
    /// update, same reasoning as <see cref="GetEntityMetadataJsonAsync"/>.
    /// </summary>
    Task<string> GetAttributeMetadataJsonAsync(Uri environmentUrl, string accessToken, string entityLogicalName, string attributeLogicalName, string attributeType, CancellationToken cancellationToken);

    /// <summary>
    /// Replaces an existing attribute's full metadata via PUT — see
    /// <see cref="UpdateEntityAsync"/> for why this has to be a full-object
    /// round trip via <see cref="GetAttributeMetadataJsonAsync"/> first, not
    /// a freshly built body. Unlike the GET, the PUT URL itself carries no
    /// type-cast segment — confirmed against Microsoft's own documented
    /// example: the type is declared by <paramref name="attributeMetadata"/>'s
    /// own <c>@odata.type</c>, not the URL.
    /// </summary>
    Task UpdateAttributeAsync(Uri environmentUrl, string accessToken, string entityLogicalName, string attributeLogicalName, JsonObject attributeMetadata, CancellationToken cancellationToken);

    /// <summary>
    /// Creates a brand-new attribute — see <see cref="AttributeMetadataJsonBuilder.BuildCreateBody"/>
    /// for how <paramref name="attributeMetadata"/> gets built. Only ever
    /// called for a type in <see cref="AttributeMetadataJsonBuilder.SupportedTypes"/>.
    /// <paramref name="solutionUniqueName"/>, when given, is sent as the
    /// <c>MSCRM.SolutionUniqueName</c> request header, so the new column is
    /// added as a component of that solution as part of the same create —
    /// confirmed live as a real gap before this parameter existed: without
    /// it, a brand-new column lands wherever Dataverse's own default
    /// solution context puts it (in practice, the Default Solution), never
    /// the solution whose YAML actually asked for it, so a subsequent
    /// solution-scoped export silently wouldn't show it. Null preserves
    /// that old (gap) behavior — only <c>table import</c>/<c>solution
    /// import</c> callers that know which solution they're targeting pass
    /// this.
    /// </summary>
    Task CreateAttributeAsync(Uri environmentUrl, string accessToken, string entityLogicalName, JsonObject attributeMetadata, string? solutionUniqueName, CancellationToken cancellationToken);

    /// <summary>
    /// Fetches one Boolean/Picklist/MultiSelectPicklist/Status attribute's
    /// choice values — the same type-cast URL shape as
    /// <see cref="GetAttributeMetadataJsonAsync"/>, plus
    /// <c>?$expand=OptionSet,GlobalOptionSet</c>, since neither of those
    /// collection-valued navigation properties comes back otherwise (nor
    /// from the bulk <see cref="GetEntityDefinitionJsonAsync"/> query at
    /// all — confirmed against Microsoft's own docs: you can't
    /// <c>$select</c>/<c>$expand</c> them inside that polymorphic
    /// <c>Attributes</c> collection). <b>Not</b> as simple as "a local option
    /// set comes back with <c>OptionSet</c> populated and <c>GlobalOptionSet</c>
    /// null; a global one, the reverse" — confirmed live that a genuinely
    /// local (non-shared) option set can populate <em>both</em>, as literally
    /// the same object, with <c>IsGlobal:false</c> on each; only
    /// <c>GlobalOptionSet.IsGlobal</c> reliably says which one it is — see
    /// <see cref="Conversion.EntityJsonDefinitionReader.ParseOptionSetJson"/>'s
    /// own doc comment for exactly how that's handled.
    /// </summary>
    Task<string> GetAttributeOptionSetJsonAsync(Uri environmentUrl, string accessToken, string entityLogicalName, string attributeLogicalName, string attributeType, CancellationToken cancellationToken);

    /// <summary>
    /// Creates a brand-new Lookup column by creating the one-to-many
    /// <em>relationship</em> that owns it — confirmed against Microsoft's
    /// own docs: a plain Lookup attribute only ever comes into existence
    /// this way, never via <see cref="CreateAttributeAsync"/>. See
    /// <see cref="AttributeMetadataJsonBuilder.BuildRelationshipCreateBody"/>
    /// for how <paramref name="relationshipMetadata"/> gets built.
    /// <paramref name="solutionUniqueName"/>: see <see cref="CreateAttributeAsync"/>'s own doc comment — same gap, same fix.
    /// </summary>
    Task CreateOneToManyRelationshipAsync(Uri environmentUrl, string accessToken, JsonObject relationshipMetadata, string? solutionUniqueName, CancellationToken cancellationToken);

    /// <summary>
    /// Creates a brand-new Customer column via the dedicated
    /// <c>CreateCustomerRelationships</c> action — Microsoft's own docs are
    /// explicit that a Customer lookup needs this rather than a plain
    /// attribute POST or a single <see cref="CreateOneToManyRelationshipAsync"/>
    /// call, since it's really a pair of one-to-many relationships (to
    /// <c>account</c> and <c>contact</c>) sharing one attribute. See
    /// <see cref="AttributeMetadataJsonBuilder.BuildCustomerRelationshipCreateBody"/>.
    /// <paramref name="solutionUniqueName"/>: see <see cref="CreateAttributeAsync"/>'s own doc comment — same gap, same fix.
    /// </summary>
    Task CreateCustomerRelationshipsAsync(Uri environmentUrl, string accessToken, JsonObject body, string? solutionUniqueName, CancellationToken cancellationToken);

    /// <summary>
    /// Creates a brand-new multi-table (polymorphic) Lookup — one with more
    /// than one target table — via the dedicated
    /// <c>CreatePolymorphicLookupAttribute</c> action (one
    /// <c>OneToManyRelationships</c> entry per target, sharing a single
    /// <c>Lookup</c>). This is what <c>CreateOneToManyRelationshipAsync</c>
    /// (a single, standalone relationship) and
    /// <c>CreateCustomerRelationshipsAsync</c> (Customer's own fixed
    /// account/contact pair) each deliberately don't cover. Adding a target
    /// to a multi-table Lookup that already exists is an ordinary
    /// <see cref="CreateOneToManyRelationshipAsync"/> instead (see
    /// <see cref="AttributeMetadataJsonBuilder.BuildLookupTargetAddBody"/>).
    /// See <see cref="AttributeMetadataJsonBuilder.BuildPolymorphicLookupCreateBody"/>
    /// for the <paramref name="body"/> shape.
    /// <paramref name="solutionUniqueName"/>: the same gap as
    /// <see cref="CreateAttributeAsync"/>'s, but this action ignores the
    /// <c>MSCRM.SolutionUniqueName</c> header, so the name is sent as the
    /// action's own <c>SolutionUniqueName</c> body parameter instead (on a
    /// copy of <paramref name="body"/>; the caller's object isn't changed).
    /// </summary>
    Task CreatePolymorphicLookupAttributeAsync(Uri environmentUrl, string accessToken, JsonObject body, string? solutionUniqueName, CancellationToken cancellationToken);

    /// <summary>
    /// Adds one option to an existing local (never global — see
    /// `docs/yaml-conventions.md`) choice column, or Status column's
    /// status-reason set, via the <c>InsertOptionValue</c> action. Never
    /// called for a Status column — that's <see cref="InsertStatusValueAsync"/>
    /// instead, Dataverse's own dedicated action for it.
    /// </summary>
    Task InsertOptionValueAsync(Uri environmentUrl, string accessToken, JsonObject body, CancellationToken cancellationToken);

    /// <summary>Renames one existing option's label via the <c>UpdateOptionValue</c> action.</summary>
    Task UpdateOptionValueAsync(Uri environmentUrl, string accessToken, JsonObject body, CancellationToken cancellationToken);

    /// <summary>
    /// Removes one option via the <c>DeleteOptionValue</c> action. Built for
    /// completeness against Microsoft's documented shape; <c>table import</c>
    /// never calls this itself today — same "never delete automatically"
    /// policy already applied to whole columns (see `docs/yaml-conventions.md`).
    /// </summary>
    Task DeleteOptionValueAsync(Uri environmentUrl, string accessToken, JsonObject body, CancellationToken cancellationToken);

    /// <summary>Reorders every option on a column at once via the <c>OrderOption</c> action.</summary>
    Task OrderOptionsAsync(Uri environmentUrl, string accessToken, JsonObject body, CancellationToken cancellationToken);

    /// <summary>
    /// Adds a new status-reason option to a Status (<c>statuscode</c>)
    /// column via the <c>InsertStatusValue</c> action — a Status column is
    /// never independently created (every table already has one), so this
    /// is the only way this tool ever adds to its options.
    /// </summary>
    Task InsertStatusValueAsync(Uri environmentUrl, string accessToken, JsonObject body, CancellationToken cancellationToken);

    /// <summary>
    /// Renames an existing State (<c>statecode</c>) option's label via the
    /// <c>UpdateStateValue</c> action — the only change this tool ever makes
    /// to a State column; new state values are never added (every table's
    /// state model is fixed at creation).
    /// </summary>
    Task UpdateStateValueAsync(Uri environmentUrl, string accessToken, JsonObject body, CancellationToken cancellationToken);

    /// <summary>
    /// Sets the next number an auto-number column's sequential segment will
    /// use, via the unbound <c>SetAutoNumberSeed</c> action (<c>EntityName</c>,
    /// <c>AttributeName</c>, <c>Value</c>) - Microsoft Learn, "Create
    /// autonumber columns", "Set a seed value":
    /// https://learn.microsoft.com/power-apps/developer/data-platform/create-auto-number-attributes
    /// Per-environment and not carried by a solution; calling it again resets
    /// the counter, which is why <c>table import</c> only sends it in the run
    /// that creates the column.
    /// </summary>
    Task SetAutoNumberSeedAsync(Uri environmentUrl, string accessToken, string entityLogicalName, string attributeLogicalName, int value, CancellationToken cancellationToken);

    /// <summary>
    /// Looks up a global choice (<c>GlobalOptionSetDefinitions</c>) by its
    /// unique <c>Name</c>, including its own options. Confirmed live, not
    /// guessed, after two failed attempts: <c>GlobalOptionSetDefinitions</c>
    /// is typed as the abstract <c>OptionSetMetadataBase</c> by default, so
    /// (1) plain <c>?$select=Options</c> without a type-cast 400s ("no
    /// property named 'Options'" on the base type) — needs the same
    /// <c>/Microsoft.Dynamics.CRM.OptionSetMetadata</c> type-cast URL
    /// segment <see cref="GetAttributeOptionSetJsonAsync"/> uses; and (2)
    /// even after the type-cast, <c>Options</c> turns out <em>not</em> to be
    /// expandable the way an attribute's own <c>OptionSet</c>/
    /// <c>GlobalOptionSet</c> nav properties are — <c>?$expand=Options</c>
    /// 400s too ("not a navigation property or complex property") — it must
    /// be named in <c>$select</c> instead, alongside every other field this
    /// tool reads (<c>MetadataId</c>, <c>Name</c>, <c>DisplayName</c>,
    /// <c>Description</c>). Unlike a filtered list query, this is a direct
    /// key lookup and so 404s rather than coming back empty when nothing
    /// matches — returns null in that case rather than throwing, the same
    /// as <see cref="TryGetSystemFormByIdAsync"/>.
    /// </summary>
    Task<string?> TryGetGlobalOptionSetJsonAsync(Uri environmentUrl, string accessToken, string name, CancellationToken cancellationToken);

    /// <summary>
    /// Fetches every global choice in the environment, options included —
    /// the shape <see cref="Conversion.GlobalChoiceJsonReader.ReadMany"/>
    /// reads. What <c>choice export</c> uses when no <c>--solution</c> is
    /// given.
    /// </summary>
    Task<string> GetGlobalOptionSetsJsonAsync(Uri environmentUrl, string accessToken, CancellationToken cancellationToken);

    /// <summary>
    /// Resolves a solution's unique name to the MetadataIds of the Option
    /// Set (global choice) components it contains — i.e. which global
    /// choices that solution actually customizes, as opposed to every
    /// global choice in the environment. Returns null if no solution with
    /// that unique name exists. The
    /// <see cref="TryGetSolutionAttributeMetadataIdsAsync"/> counterpart for
    /// global choices, same <c>solutioncomponents</c> mechanism, just
    /// <c>componenttype</c> 9 (Option Set) instead of 2 (Attribute) —
    /// confirmed live against this environment's own <c>componenttype</c>
    /// global choice (its Options list names value 9 "Option Set"), the
    /// same empirical standard already applied to Attribute/View/SystemForm.
    /// </summary>
    Task<IReadOnlySet<Guid>?> TryGetSolutionOptionSetMetadataIdsAsync(Uri environmentUrl, string accessToken, string solutionUniqueName, CancellationToken cancellationToken);

    /// <summary>
    /// Creates a brand-new global choice — see
    /// <c>GlobalChoiceMetadataJsonBuilder.BuildCreateBody</c> for how
    /// <paramref name="body"/> gets built. Confirmed against Microsoft's own
    /// documented <c>CreateOptionSet</c> example.
    /// <paramref name="solutionUniqueName"/>: see <see cref="CreateAttributeAsync"/>'s
    /// own doc comment — same gap (confirmed live: a choice created without
    /// this is never a member of the solution whose YAML asked for it),
    /// same fix.
    /// </summary>
    Task CreateGlobalOptionSetAsync(Uri environmentUrl, string accessToken, JsonObject body, string? solutionUniqueName, CancellationToken cancellationToken);

    /// <summary>
    /// Replaces an existing global choice's own metadata (<c>DisplayName</c>/
    /// <c>Description</c> — never its <c>Options</c>, same "options are a
    /// separate action" split as <see cref="UpdateAttributeAsync"/>) via a
    /// full-object PUT, identified by <paramref name="metadataId"/> — unlike
    /// <see cref="TryGetGlobalOptionSetJsonAsync"/>'s own by-Name lookup,
    /// Microsoft's own documented <c>UpdateOptionSet</c> operation is only
    /// confirmed by metadata id, not the Name alternate key, so this tool
    /// always fetches first (via <see cref="TryGetGlobalOptionSetJsonAsync"/>,
    /// which returns the id) rather than guessing the alternate key also
    /// works here.
    /// </summary>
    Task UpdateGlobalOptionSetAsync(Uri environmentUrl, string accessToken, Guid metadataId, JsonObject body, CancellationToken cancellationToken);

    /// <summary>
    /// Executes every write in <paramref name="writes"/>, in order, as one
    /// atomic Web API <c>$batch</c> changeset — either all of them take, or
    /// (Dataverse's own documented changeset rollback) none of them do.
    /// Used by <c>table import</c> as its default way to apply a column
    /// plan, instead of the same writes one at a time via this interface's
    /// own individual methods (<see cref="CreateAttributeAsync"/>,
    /// <see cref="UpdateAttributeAsync"/>, and so on) — see
    /// <c>--no-transaction</c> on <c>table import</c> for when a caller
    /// wants that sequential, non-atomic behaviour instead. Metadata writes
    /// inside a changeset aren't something Microsoft's own docs confirm one
    /// way or the other (their own <c>$batch</c>/changeset examples are all
    /// ordinary-record CRUD) — but every <see cref="DataverseWrite"/> case
    /// has since been confirmed live, mixed together in the same changeset,
    /// against a real tenant (see `docs/yaml-conventions.md`'s "Applying the
    /// plan" section), rollback included. Throws if any write fails, naming
    /// which one and Dataverse's own error for it — nothing in
    /// <paramref name="writes"/> is left applied when that happens.
    /// </summary>
    Task ExecuteTransactionAsync(Uri environmentUrl, string accessToken, IReadOnlyList<DataverseWrite> writes, CancellationToken cancellationToken);

    // ---- Simpler hand-written forms and views. ----

    /// <summary>
    /// Reads the three things <c>view import</c> needs from a table to build or
    /// repair a view's layout: <c>ObjectTypeCode</c> (the <c>object</c> attribute of
    /// <c>&lt;grid&gt;</c>, which Dataverse insists on and which a brand-new table only
    /// has once created), <c>PrimaryIdAttribute</c> (the layout's <c>row id</c>) and
    /// <c>PrimaryNameAttribute</c> (its <c>jump</c>).
    /// <c>GET EntityDefinitions(LogicalName='...')?$select=ObjectTypeCode,PrimaryIdAttribute,PrimaryNameAttribute</c>;
    /// all three are properties of EntityMetadata per Microsoft Learn,
    /// https://learn.microsoft.com/power-apps/developer/data-platform/webapi/reference/entitymetadata .
    /// Returns null when Dataverse answers 404 (no such table); any other failure throws.
    /// </summary>
    Task<EntityIdentity?> TryGetEntityIdentityAsync(Uri environmentUrl, string accessToken, string entityLogicalName, CancellationToken cancellationToken);

    /// <summary>
    /// Creates a view: <c>POST savedqueries</c> with <paramref name="body"/> unchanged
    /// (<c>name</c>, <c>returnedtypecode</c>, <c>fetchxml</c>, <c>layoutxml</c>, <c>querytype</c> 0, optionally <c>description</c>),
    /// per Microsoft Learn, "Customize Views in Model-driven Apps" (Create views),
    /// https://learn.microsoft.com/power-apps/developer/model-driven-apps/customize-entity-views .
    /// <paramref name="solutionUniqueName"/>, when given, is sent as the
    /// <c>MSCRM.SolutionUniqueName</c> header so the view joins that solution as it is
    /// created, per Learn, "Use optional parameters",
    /// https://learn.microsoft.com/power-apps/developer/data-platform/optional-parameters#associate-a-solution-component-with-a-solution .
    /// </summary>
    Task CreateSavedQueryAsync(Uri environmentUrl, string accessToken, JsonObject body, string? solutionUniqueName, CancellationToken cancellationToken);

    /// <summary>
    /// The ids (and nothing else) of every view on <paramref name="entityLogicalName"/> named <paramref name="viewName"/>:
    /// how a rename finds out the new name is already taken. Empty when none is. Unlike
    /// <see cref="TryGetSavedQueryAsync"/> this never throws for two matches, since Dataverse allows duplicate view names.
    /// </summary>
    Task<IReadOnlyList<Guid>> FindSavedQueryIdsByNameAsync(Uri environmentUrl, string accessToken, string entityLogicalName, string viewName, CancellationToken cancellationToken);

    /// <summary>
    /// Every form on <paramref name="entityLogicalName"/> whose name is <paramref name="formName"/> and whose
    /// systemform <c>type</c> is <paramref name="formType"/> (the option-set value: 2 Main, 6 Quick View Form,
    /// 7 Quick Create, 11 Card, ... per Learn's SystemForm reference,
    /// https://learn.microsoft.com/power-apps/developer/data-platform/reference/entities/systemform ).
    /// Empty when none; more than one is returned as-is (the caller decides whether that is ambiguous) -
    /// unlike <see cref="TryGetSystemFormAsync"/> this never throws for a shared name.
    /// <c>GET systemforms?$filter=objecttypecode eq '...' and name eq '...' and type eq N</c>.
    /// </summary>
    Task<IReadOnlyList<ExistingSystemForm>> FindSystemFormsAsync(Uri environmentUrl, string accessToken, string entityLogicalName, string formName, int formType, CancellationToken cancellationToken);

    /// <summary>
    /// Creates a form: <c>POST systemforms</c> with <paramref name="body"/> unchanged
    /// (<c>name</c>, <c>objecttypecode</c>, <c>type</c> as the option-set integer, <c>formxml</c>, optionally <c>description</c>);
    /// those are writable SystemForm columns per Learn's SystemForm reference
    /// (https://learn.microsoft.com/power-apps/developer/data-platform/reference/entities/systemform ),
    /// which lists <c>POST /systemforms</c> as the Create message. Learn gives no worked Web API example for
    /// creating a form, so the minimum accepted set is UNCONFIRMED until run live.
    /// <paramref name="solutionUniqueName"/> is sent as <c>MSCRM.SolutionUniqueName</c>, as for <see cref="CreateSavedQueryAsync"/>.
    /// </summary>
    Task CreateSystemFormAsync(Uri environmentUrl, string accessToken, JsonObject body, string? solutionUniqueName, CancellationToken cancellationToken);

    /// <summary>
    /// As <see cref="UpdateSystemFormXmlAsync(Uri, string, Guid, string, CancellationToken)"/>, plus
    /// <paramref name="solutionUniqueName"/> sent as <c>MSCRM.SolutionUniqueName</c> on the PATCH (component type 60, System Form,
    /// so is never added by a separate AddSolutionComponent call - see <see cref="UpdateSavedQueryAsync(Uri, string, Guid, string?, string?, string?, string?, string?, CancellationToken)"/>).
    /// </summary>
    Task UpdateSystemFormXmlAsync(Uri environmentUrl, string accessToken, Guid formId, string formXml, string? solutionUniqueName, CancellationToken cancellationToken);

    /// <summary>
    /// The security roles that are components of <paramref name="solutionUniqueName"/> (solution component type 20, Role), each by name and
    /// this environment's id. Null when no solution has that unique name. Roles outside the solution are never returned, however much access they have.
    /// </summary>
    Task<IReadOnlyList<SecurityRole>?> TryGetSolutionRolesAsync(Uri environmentUrl, string accessToken, string solutionUniqueName, CancellationToken cancellationToken);

    /// <summary>The root business unit's role with this name (matched case-insensitively), or null when there is none. How a role in a file is found: by name, never by id.
    /// Throws <see cref="DuplicateRoleNameException"/> when more than one root business unit role has the name, rather than picking one.</summary>
    Task<SecurityRole?> TryGetRoleByNameAsync(Uri environmentUrl, string accessToken, string roleName, CancellationToken cancellationToken);

    /// <summary>
    /// Every privilege the role holds, with its depth. A table privilege carries its table and right in <see cref="PrivilegeIdentity"/>
    /// (resolved from each table's own privilege metadata, so a privilege several tables share is returned once per table); a non-table
    /// privilege carries only its platform name. A privilege held at a record-filter depth (which has no access level here) is not returned.
    /// A privilege the role doesn't hold is not returned.
    /// </summary>
    Task<IReadOnlyList<RolePrivilege>> GetRolePrivilegesAsync(Uri environmentUrl, string accessToken, Guid roleId, CancellationToken cancellationToken);

    /// <summary>
    /// Adds <paramref name="privileges"/> to the role at the given depths (the platform's AddPrivilegesRole). Adding a privilege the role already holds sets its depth.
    /// Entries that resolve to one privilege (a shared one, listed from several tables) must ask for the same depth, or nothing is sent and it throws;
    /// a privilege that doesn't exist fails the whole call before anything is sent.
    /// Never replaces the role's privileges as a whole: any privilege not listed is untouched.
    /// </summary>
    Task AddRolePrivilegesAsync(Uri environmentUrl, string accessToken, Guid roleId, IReadOnlyList<RolePrivilege> privileges, CancellationToken cancellationToken);

    /// <summary>Removes <paramref name="privileges"/> from the role (the platform's RemovePrivilegeRole, once each). Anything not listed is untouched.</summary>
    Task RemoveRolePrivilegesAsync(Uri environmentUrl, string accessToken, Guid roleId, IReadOnlyList<PrivilegeIdentity> privileges, CancellationToken cancellationToken);

    /// <summary>
    /// Resolves each privilege to this environment's id, its platform name and every table and right it stands for: a table privilege by
    /// (table, right), any other by name (a name that is in fact a table privilege resolves to its tables). The result is in the same order as
    /// <paramref name="privileges"/>, with null for one that doesn't exist here (e.g. Assign or Share on an organisation-owned table).
    /// A privilege several tables share (the activity tables' <c>prvCreateActivity</c>) resolves to the same id from each of them.
    /// </summary>
    Task<IReadOnlyList<ResolvedPrivilege?>> ResolvePrivilegesAsync(Uri environmentUrl, string accessToken, IReadOnlyList<PrivilegeIdentity> privileges, CancellationToken cancellationToken);

    // ---- Ribbons (see docs/ribbon-design.md, "Dataverse read/write") ----

    /// <summary>
    /// <c>RetrieveEntityRibbon</c> for one table and one <c>RibbonLocationFilters</c> member
    /// (<paramref name="locationFilter"/>: "Form", "HomepageGrid", "SubGrid" or "All"), returning
    /// <c>CompressedEntityXml</c> base64-decoded but still compressed (see
    /// <see cref="Conversion.EffectiveRibbonParser.Decompress"/>). Parameters per
    /// https://learn.microsoft.com/power-apps/developer/data-platform/webapi/reference/retrieveentityribbon
    /// and https://learn.microsoft.com/power-apps/developer/data-platform/webapi/reference/ribbonlocationfilters .
    /// The enum is passed inline as the OData literal <c>Microsoft.Dynamics.CRM.RibbonLocationFilters'Form'</c>, the
    /// form that worked live (a bare number is a 400; docs/ribbon-design.md open question 3).
    /// </summary>
    Task<byte[]> RetrieveEntityRibbonAsync(Uri environmentUrl, string accessToken, string entityLogicalName, string locationFilter, CancellationToken cancellationToken);

    /// <summary>
    /// Starts ribbon metadata regeneration for the whole environment: the unbound action
    /// <c>RegenerateRibbonMetadataForAllEntities</c>, posted with an empty JSON body. It is the call Command Checker's
    /// "Regenerate ribbon metadata" button makes (captured from its request; not in Microsoft's public docs). It takes no
    /// parameters and returns no operation id; the regeneration runs on in the background for several minutes.
    /// Throws on an HTTP failure.
    /// </summary>
    Task RegenerateRibbonMetadataAsync(Uri environmentUrl, string accessToken, CancellationToken cancellationToken);

    /// <summary>The table's SchemaName and MetadataId (<c>EntityDefinitions(LogicalName='...')?$select=LogicalName,SchemaName,MetadataId</c>), or null on 404.</summary>
    Task<EntitySolutionIdentity?> TryGetEntitySolutionIdentityAsync(Uri environmentUrl, string accessToken, string entityLogicalName, CancellationToken cancellationToken);

    /// <summary>The publisher of the solution with this unique name (<c>solutions?$filter=uniquename eq '...'&amp;$expand=publisherid(...)</c>), or null when there is no such solution.</summary>
    Task<PublisherIdentity?> TryGetSolutionPublisherAsync(Uri environmentUrl, string accessToken, string solutionUniqueName, CancellationToken cancellationToken);

    /// <summary>Creates an unmanaged solution (<c>POST solutions</c> with uniquename, friendlyname, version, publisherid@odata.bind); returns its id from OData-EntityId.</summary>
    Task<Guid> CreateSolutionAsync(Uri environmentUrl, string accessToken, string uniqueName, string friendlyName, Guid publisherId, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes an unmanaged solution (<c>DELETE solutions(id)</c>); 404 is fine. Deleting an unmanaged solution removes only the
    /// container: "All the unmanaged customizations remain in effect and belong to the default solution"
    /// (https://learn.microsoft.com/power-platform/alm/solution-concepts-alm ).
    /// </summary>
    Task DeleteSolutionAsync(Uri environmentUrl, string accessToken, Guid solutionId, CancellationToken cancellationToken);

    /// <summary>The id of the solution with this unique name, or null.</summary>
    Task<Guid?> TryGetSolutionIdAsync(Uri environmentUrl, string accessToken, string solutionUniqueName, CancellationToken cancellationToken);

    /// <summary>
    /// <c>AddSolutionComponent</c> (https://learn.microsoft.com/power-apps/developer/data-platform/webapi/reference/addsolutioncomponent ).
    /// For a table, <paramref name="componentId"/> is its MetadataId and <paramref name="componentType"/> 1.
    /// </summary>
    Task AddSolutionComponentAsync(Uri environmentUrl, string accessToken, Guid componentId, int componentType, string solutionUniqueName, bool addRequiredComponents, bool doNotIncludeSubcomponents, CancellationToken cancellationToken);

    /// <summary>
    /// <c>ExportSolution</c> (https://learn.microsoft.com/power-apps/developer/data-platform/webapi/reference/exportsolution ),
    /// returning <c>ExportSolutionFile</c> base64-decoded: the solution zip.
    /// </summary>
    Task<byte[]> ExportSolutionAsync(Uri environmentUrl, string accessToken, string solutionUniqueName, bool managed, CancellationToken cancellationToken);

    /// <summary>
    /// <c>ImportSolution</c> (https://learn.microsoft.com/power-apps/developer/data-platform/webapi/reference/importsolution )
    /// with CustomizationFile, ImportJobId, OverwriteUnmanagedCustomizations and PublishWorkflows false. Uses the long
    /// transaction timeout, not the ordinary request timeout. Throws on an HTTP failure.
    /// </summary>
    Task ImportSolutionAsync(Uri environmentUrl, string accessToken, byte[] solutionZip, Guid importJobId, bool overwriteUnmanagedCustomizations, CancellationToken cancellationToken);

    /// <summary>The <c>data</c> column of <c>importjobs(id)</c>, or null when there is no such job.</summary>
    Task<string?> TryGetImportJobDataAsync(Uri environmentUrl, string accessToken, Guid importJobId, CancellationToken cancellationToken);

    /// <summary>The <c>completedon</c> column of <c>importjobs(id)</c>, or null when there is no such job.</summary>
    Task<ImportJobStatus?> TryGetImportJobStatusAsync(Uri environmentUrl, string accessToken, Guid importJobId, CancellationToken cancellationToken);

    /// <summary>
    /// Whether the table is a component (type 1) of the solution, and its rootcomponentbehavior: the same
    /// <c>solutioncomponents</c> query as <see cref="IsSolutionEntityIncludingSubcomponentsAsync"/>, keeping the raw value.
    /// </summary>
    Task<SolutionEntityMembership> GetSolutionEntityMembershipAsync(Uri environmentUrl, string accessToken, string solutionUniqueName, string entityLogicalName, CancellationToken cancellationToken);
}
