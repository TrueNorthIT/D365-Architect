using System.Text.Json.Nodes;
using D365Architect.Services.Dataverse;

namespace D365Architect.Tests.TestSupport;

/// <summary>
/// A hand-written test double for <see cref="IDataverseClient"/> — no mocking
/// library, matching this codebase's own preference for explicit code over
/// framework magic. Every method not specifically wired up by a test throws
/// <see cref="NotImplementedException"/> rather than silently returning a
/// default, so a test that exercises an unexpected call path fails loudly
/// instead of passing on a bogus null/empty result.
///
/// Read responses are supplied via the <c>*Response</c>/<c>*Json</c> fields;
/// write calls are recorded into the matching <c>*Calls</c> list so a test
/// can assert on exactly what this tool would have sent to Dataverse,
/// without a real HTTP call ever happening.
/// </summary>
public sealed class FakeDataverseClient : IDataverseClient
{
    // ---- Reads (configure the response a test needs) ----
    public string? EntityDefinitionJson { get; set; }
    public string? EntityMetadataJson { get; set; }
    public Func<string, string, string>? AttributeMetadataJson { get; set; } // (attributeLogicalName, attributeType) -> json
    public Func<string, string, string>? AttributeOptionSetJson { get; set; } // (attributeLogicalName, attributeType) -> json
    public Func<string, string?>? GlobalOptionSetJsonByName { get; set; } // name -> json, null = not found
    public string? GlobalOptionSetsJson { get; set; }
    public Func<string, IReadOnlySet<Guid>?>? SolutionAttributeMetadataIds { get; set; }
    public Func<string, IReadOnlySet<Guid>?>? SolutionOptionSetMetadataIds { get; set; }
    public Func<string, IReadOnlyList<string>?>? SolutionEntityLogicalNames { get; set; }
    public Func<string, string, bool>? SolutionEntityIncludesSubcomponents { get; set; } // (solutionUniqueName, entityLogicalName) -> bool

    /// <summary>Answers <see cref="EntityExistsAsync"/>: logical name -> exists live. Unset throws, like every other unconfigured read.</summary>
    public Func<string, bool>? EntityExists { get; set; }

    /// <summary>Every logical name <see cref="EntityExistsAsync"/> was asked about, in order.</summary>
    public List<string> EntityExistsCalls { get; } = [];

    /// <summary>When set, <see cref="CreateEntityAsync"/> (and a <see cref="DataverseWrite.CreateEntity"/> in a transaction) throws this instead of recording the call - simulates Dataverse rejecting the create.</summary>
    public Exception? CreateEntityFailure { get; set; }

    // ---- Writes (inspect after the call) ----
    public List<(JsonObject Body, string? SolutionUniqueName)> CreateEntityCalls { get; } = [];
    public List<(string EntityLogicalName, JsonObject Body, string? SolutionUniqueName)> CreateAttributeCalls { get; } = [];
    public List<(string EntityLogicalName, string AttributeLogicalName, JsonObject Body)> UpdateAttributeCalls { get; } = [];
    public List<(JsonObject Metadata, string? SolutionUniqueName)> CreateOneToManyRelationshipCalls { get; } = [];
    public List<(JsonObject Body, string? SolutionUniqueName)> CreateCustomerRelationshipsCalls { get; } = [];
    public List<(JsonObject Body, string? SolutionUniqueName)> CreatePolymorphicLookupAttributeCalls { get; } = [];
    public List<(string EntityLogicalName, JsonObject Body)> UpdateEntityCalls { get; } = [];
    public List<JsonObject> InsertOptionValueCalls { get; } = [];
    public List<JsonObject> UpdateOptionValueCalls { get; } = [];
    public List<JsonObject> OrderOptionsCalls { get; } = [];
    public List<JsonObject> InsertStatusValueCalls { get; } = [];
    public List<JsonObject> UpdateStateValueCalls { get; } = [];
    public List<(JsonObject Body, string? SolutionUniqueName)> CreateGlobalOptionSetCalls { get; } = [];
    public List<(Guid MetadataId, JsonObject Body)> UpdateGlobalOptionSetCalls { get; } = [];
    public List<(Guid FormId, string FormXml, string? SolutionUniqueName)> UpdateSystemFormXmlCalls { get; } = [];
    public List<string> PublishEntityCalls { get; } = [];
    public List<(string EntityLogicalName, string AttributeLogicalName, int Value)> SetAutoNumberSeedCalls { get; } = [];

    /// <summary>
    /// Column creates and seed writes in the order they were issued (e.g.
    /// <c>create:tn_Ref</c>, <c>seed:tn_ref=1</c>), across both the
    /// individual-call and transaction paths - what an ordering test reads.
    /// </summary>
    public List<string> ColumnWriteOrder { get; } = [];

    public Task<WhoAmIResult> WhoAmIAsync(Uri environmentUrl, string accessToken, CancellationToken cancellationToken) => throw new NotImplementedException();
    public Task<string?> TryGetUserFullNameAsync(Uri environmentUrl, string accessToken, Guid userId, CancellationToken cancellationToken) => throw new NotImplementedException();

    public Task<string> GetEntityDefinitionJsonAsync(Uri environmentUrl, string accessToken, string entityLogicalName, CancellationToken cancellationToken) =>
        Task.FromResult(EntityDefinitionJson ?? throw new InvalidOperationException($"{nameof(EntityDefinitionJson)} wasn't configured."));

    public Task<bool> EntityExistsAsync(Uri environmentUrl, string accessToken, string entityLogicalName, CancellationToken cancellationToken)
    {
        EntityExistsCalls.Add(entityLogicalName);
        return Task.FromResult(EntityExists is not null ? EntityExists(entityLogicalName) : throw new NotImplementedException());
    }

    public Task CreateEntityAsync(Uri environmentUrl, string accessToken, JsonObject entityMetadata, string? solutionUniqueName, CancellationToken cancellationToken)
    {
        if (CreateEntityFailure is not null)
        {
            throw CreateEntityFailure;
        }

        CreateEntityCalls.Add((entityMetadata, solutionUniqueName));
        WriteOrder.Add($"create-table:{(string?)entityMetadata["SchemaName"]}");
        return Task.CompletedTask;
    }

    public Task<IReadOnlySet<Guid>?> TryGetSolutionAttributeMetadataIdsAsync(Uri environmentUrl, string accessToken, string solutionUniqueName, CancellationToken cancellationToken) =>
        Task.FromResult(SolutionAttributeMetadataIds is not null ? SolutionAttributeMetadataIds(solutionUniqueName) : throw new NotImplementedException());

    public Task<IReadOnlyList<string>?> TryGetSolutionEntityLogicalNamesAsync(Uri environmentUrl, string accessToken, string solutionUniqueName, CancellationToken cancellationToken) =>
        Task.FromResult(SolutionEntityLogicalNames is not null ? SolutionEntityLogicalNames(solutionUniqueName) : throw new NotImplementedException());

    public Task<bool> IsSolutionEntityIncludingSubcomponentsAsync(Uri environmentUrl, string accessToken, string solutionUniqueName, string entityLogicalName, CancellationToken cancellationToken) =>
        Task.FromResult(SolutionEntityIncludesSubcomponents is not null ? SolutionEntityIncludesSubcomponents(solutionUniqueName, entityLogicalName) : throw new NotImplementedException());

    public string? ViewDefinitionsJson { get; set; }

    public Task<string> GetViewDefinitionsJsonAsync(Uri environmentUrl, string accessToken, string entityLogicalName, CancellationToken cancellationToken) =>
        Task.FromResult(ViewDefinitionsJson ?? throw new InvalidOperationException($"{nameof(ViewDefinitionsJson)} wasn't configured."));

    public Task<IReadOnlySet<Guid>?> TryGetSolutionSavedQueryIdsAsync(Uri environmentUrl, string accessToken, string solutionUniqueName, CancellationToken cancellationToken) => throw new NotImplementedException();

    public ExistingSavedQuery? SavedQuery { get; set; }
    public List<(Guid SavedQueryId, string? Description, string? FetchXml, string? LayoutXml, string? SolutionUniqueName, string? Name)> UpdateSavedQueryCalls { get; } = [];

    /// <summary>Every live view's id, table and name, for <see cref="FindSavedQueryIdsByNameAsync"/>. Empty means no view has any name.</summary>
    public List<(Guid SavedQueryId, string EntityLogicalName, string Name)> NamedSavedQueries { get; } = [];

    /// <summary>
    /// Live views keyed by <c>savedqueryid</c> - what
    /// <see cref="TryGetSavedQueryByIdAsync"/> resolves against. A missing key
    /// is "not found" (null), the same as a real lookup of an id that
    /// doesn't exist.
    /// </summary>
    public Dictionary<Guid, ExistingSavedQuery> SavedQueriesById { get; } = [];

    /// <summary>
    /// When true, the by-name lookup (<see cref="TryGetSavedQueryAsync"/>)
    /// behaves as if two live views shared that table + name - it throws
    /// <see cref="AmbiguousSavedQueryException"/>, exactly as the real client
    /// does - regardless of <see cref="SavedQuery"/>.
    /// </summary>
    public bool SavedQueryNameIsAmbiguous { get; set; }

    /// <summary>How many times a view was loaded in full (by name or by id): the work the import cache exists to avoid.</summary>
    public int SavedQueryFullLoads { get; private set; }

    /// <summary>Live views' <c>versionnumber</c> and table, for <see cref="GetSavedQueryVersionsAsync"/>. <see cref="UpdateSavedQueryAsync"/> bumps it, as Dataverse does on a write.</summary>
    public Dictionary<Guid, (string EntityLogicalName, long Version)> SavedQueryVersions { get; } = [];

    /// <summary>The table of every <see cref="GetSavedQueryVersionsAsync"/> request, in order.</summary>
    public List<string> SavedQueryVersionQueries { get; } = [];

    /// <summary>When set, a view or form write throws it, as a rejected request would.</summary>
    public Exception? WriteFailure { get; set; }

    public Task<IReadOnlyDictionary<Guid, long>> GetSavedQueryVersionsAsync(Uri environmentUrl, string accessToken, string entityLogicalName, CancellationToken cancellationToken)
    {
        SavedQueryVersionQueries.Add(entityLogicalName);
        return Task.FromResult(VersionsOn(SavedQueryVersions, entityLogicalName));
    }

    private static IReadOnlyDictionary<Guid, long> VersionsOn(Dictionary<Guid, (string EntityLogicalName, long Version)> versions, string entityLogicalName) =>
        versions
            .Where(v => string.Equals(v.Value.EntityLogicalName, entityLogicalName, StringComparison.OrdinalIgnoreCase))
            .ToDictionary(v => v.Key, v => v.Value.Version);

    private static void Bump(Dictionary<Guid, (string EntityLogicalName, long Version)> versions, Guid id)
    {
        if (versions.TryGetValue(id, out var live))
        {
            versions[id] = (live.EntityLogicalName, live.Version + 1);
        }
    }

    public Task<ExistingSavedQuery?> TryGetSavedQueryAsync(Uri environmentUrl, string accessToken, string entityLogicalName, string viewName, CancellationToken cancellationToken)
    {
        SavedQueryFullLoads++;
        return SavedQueryNameIsAmbiguous
            ? throw new AmbiguousSavedQueryException(entityLogicalName, viewName, [Guid.NewGuid(), Guid.NewGuid()])
            : Task.FromResult(SavedQuery);
    }

    public Task<ExistingSavedQuery?> TryGetSavedQueryByIdAsync(Uri environmentUrl, string accessToken, Guid savedQueryId, CancellationToken cancellationToken)
    {
        SavedQueryFullLoads++;
        return Task.FromResult(SavedQueriesById.GetValueOrDefault(savedQueryId));
    }

    public Task UpdateSavedQueryAsync(Uri environmentUrl, string accessToken, Guid savedQueryId, string? name, string? description, string? fetchXml, string? layoutXml, string? solutionUniqueName, CancellationToken cancellationToken)
    {
        if (WriteFailure is not null)
        {
            throw WriteFailure;
        }

        UpdateSavedQueryCalls.Add((savedQueryId, description, fetchXml, layoutXml, solutionUniqueName, name));
        WriteOrder.Add($"update-view:{savedQueryId}");
        Bump(SavedQueryVersions, savedQueryId);

        // A view looked up by id keeps what was written, so a second import sees the first one's result.
        if (SavedQueriesById.TryGetValue(savedQueryId, out var live))
        {
            SavedQueriesById[savedQueryId] = live with
            {
                Name = name ?? live.Name,
                Description = description ?? live.Description,
                FetchXml = fetchXml ?? live.FetchXml,
                LayoutXml = layoutXml ?? live.LayoutXml,
            };
        }

        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<Guid>> FindSavedQueryIdsByNameAsync(Uri environmentUrl, string accessToken, string entityLogicalName, string viewName, CancellationToken cancellationToken)
    {
        IReadOnlyList<Guid> ids = NamedSavedQueries
            .Where(v => string.Equals(v.EntityLogicalName, entityLogicalName, StringComparison.OrdinalIgnoreCase) && v.Name == viewName)
            .Select(v => v.SavedQueryId)
            .ToList();
        return Task.FromResult(ids);
    }

    // ---- Simpler hand-written forms and views ----

    /// <summary>Every create/update of a table, view or form, in the order issued, e.g. <c>create-table:tn_Project</c>, <c>create-view:All projects</c>, <c>create-form:Project</c> - what the one-run ordering test reads.</summary>
    public List<string> WriteOrder { get; } = [];

    /// <summary>Live table identities by logical name - what <see cref="TryGetEntityIdentityAsync"/> answers. A missing key is "no such table" (null), as a real 404 is.</summary>
    public Dictionary<string, EntityIdentity> EntityIdentities { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Every logical name <see cref="TryGetEntityIdentityAsync"/> was asked about.</summary>
    public List<string> EntityIdentityCalls { get; } = [];

    public Task<EntityIdentity?> TryGetEntityIdentityAsync(Uri environmentUrl, string accessToken, string entityLogicalName, CancellationToken cancellationToken)
    {
        EntityIdentityCalls.Add(entityLogicalName);
        return Task.FromResult(EntityIdentities.GetValueOrDefault(entityLogicalName));
    }

    public List<(JsonObject Body, string? SolutionUniqueName)> CreateSavedQueryCalls { get; } = [];

    public Task CreateSavedQueryAsync(Uri environmentUrl, string accessToken, JsonObject body, string? solutionUniqueName, CancellationToken cancellationToken)
    {
        CreateSavedQueryCalls.Add((body, solutionUniqueName));
        WriteOrder.Add($"create-view:{(string?)body["name"]}");
        return Task.CompletedTask;
    }

    public List<(JsonObject Body, string? SolutionUniqueName)> CreateSystemFormCalls { get; } = [];

    public Task CreateSystemFormAsync(Uri environmentUrl, string accessToken, JsonObject body, string? solutionUniqueName, CancellationToken cancellationToken)
    {
        CreateSystemFormCalls.Add((body, solutionUniqueName));
        WriteOrder.Add($"create-form:{(string?)body["name"]}");
        return Task.CompletedTask;
    }

    /// <summary>
    /// Live forms with their systemform <c>type</c> - what <see cref="FindSystemFormsAsync"/> filters, on
    /// table (<see cref="ExistingSystemForm.EntityLogicalName"/>), name (<see cref="ExistingSystemForm.Name"/>) and type,
    /// as the real query does. Left empty, it falls back to <see cref="SystemForm"/> (any type) so older tests keep working.
    /// </summary>
    public List<(ExistingSystemForm Form, int Type)> LiveSystemForms { get; } = [];

    /// <summary>Every (table, name, type) <see cref="FindSystemFormsAsync"/> was asked for.</summary>
    public List<(string EntityLogicalName, string FormName, int FormType)> FindSystemFormsCalls { get; } = [];

    public Task<IReadOnlyList<ExistingSystemForm>> FindSystemFormsAsync(Uri environmentUrl, string accessToken, string entityLogicalName, string formName, int formType, CancellationToken cancellationToken)
    {
        FindSystemFormsCalls.Add((entityLogicalName, formName, formType));
        SystemFormFullLoads++;

        IReadOnlyList<ExistingSystemForm> found = LiveSystemForms.Count > 0 || SystemForm is null
            ? LiveSystemForms
                .Where(f => string.Equals(f.Form.EntityLogicalName, entityLogicalName, StringComparison.OrdinalIgnoreCase) && f.Form.Name == formName && f.Type == formType)
                .Select(f => f.Form)
                .ToList()
            : [SystemForm];
        return Task.FromResult(found);
    }

    public Task<string> GetFormDefinitionsJsonAsync(Uri environmentUrl, string accessToken, string entityLogicalName, CancellationToken cancellationToken) => throw new NotImplementedException();
    public Task<string> GetFormSummariesJsonAsync(Uri environmentUrl, string accessToken, string entityLogicalName, CancellationToken cancellationToken) => throw new NotImplementedException();
    public Task<IReadOnlySet<Guid>?> TryGetSolutionSystemFormIdsAsync(Uri environmentUrl, string accessToken, string solutionUniqueName, CancellationToken cancellationToken) => throw new NotImplementedException();
    public Task<string?> TryGetSystemFormXmlAsync(Uri environmentUrl, string accessToken, string entityLogicalName, string formName, CancellationToken cancellationToken) => throw new NotImplementedException();

    /// <summary>The live form both <see cref="TryGetSystemFormAsync"/> and <see cref="TryGetSystemFormByIdAsync"/> return (null = not found).</summary>
    public ExistingSystemForm? SystemForm { get; set; }

    /// <summary>How many times a form was loaded in full (by name, by id or by a name search): the work the import cache exists to avoid.</summary>
    public int SystemFormFullLoads { get; private set; }

    /// <summary>Live forms' <c>versionnumber</c> and table, for <see cref="GetSystemFormVersionsAsync"/>. <see cref="UpdateSystemFormXmlAsync(Uri, string, Guid, string, string?, CancellationToken)"/> bumps it, as Dataverse does on a write.</summary>
    public Dictionary<Guid, (string EntityLogicalName, long Version)> SystemFormVersions { get; } = [];

    /// <summary>The table of every <see cref="GetSystemFormVersionsAsync"/> request, in order.</summary>
    public List<string> SystemFormVersionQueries { get; } = [];

    public Task<IReadOnlyDictionary<Guid, long>> GetSystemFormVersionsAsync(Uri environmentUrl, string accessToken, string entityLogicalName, CancellationToken cancellationToken)
    {
        SystemFormVersionQueries.Add(entityLogicalName);
        return Task.FromResult(VersionsOn(SystemFormVersions, entityLogicalName));
    }

    public Task<ExistingSystemForm?> TryGetSystemFormAsync(Uri environmentUrl, string accessToken, string entityLogicalName, string formName, CancellationToken cancellationToken)
    {
        SystemFormFullLoads++;
        return Task.FromResult(SystemForm);
    }

    public Task<ExistingSystemForm?> TryGetSystemFormByIdAsync(Uri environmentUrl, string accessToken, Guid formId, CancellationToken cancellationToken)
    {
        SystemFormFullLoads++;
        return Task.FromResult(SystemForm);
    }

    public Task UpdateSystemFormXmlAsync(Uri environmentUrl, string accessToken, Guid formId, string formXml, CancellationToken cancellationToken) =>
        UpdateSystemFormXmlAsync(environmentUrl, accessToken, formId, formXml, solutionUniqueName: null, cancellationToken);

    public Task UpdateSystemFormXmlAsync(Uri environmentUrl, string accessToken, Guid formId, string formXml, string? solutionUniqueName, CancellationToken cancellationToken)
    {
        if (WriteFailure is not null)
        {
            throw WriteFailure;
        }

        UpdateSystemFormXmlCalls.Add((formId, formXml, solutionUniqueName));
        WriteOrder.Add($"update-form:{formId}");
        Bump(SystemFormVersions, formId);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Runs when <see cref="PublishEntityAsync"/> is called, given the table, before the call returns: a test raises Ctrl+C here to model it arriving while the
    /// publish is running. The call then throws <see cref="OperationCanceledException"/> if its token was cancelled.
    /// </summary>
    public Action<string>? OnPublishEntity { get; set; }

    /// <summary>How many table, view and form writes (<see cref="WriteOrder"/>) had been made when each <see cref="PublishEntityAsync"/> call came in, in call order - what a "publish after every change is in" test reads.</summary>
    public List<int> WritesBeforeEachEntityPublish { get; } = [];

    /// <summary>When set, <see cref="PublishEntityAsync"/> records the attempt, then throws what this returns for that table (null = the publish works) - simulates Dataverse rejecting one table's PublishXml.</summary>
    public Func<string, Exception?>? PublishEntityFailure { get; set; }

    public Task PublishEntityAsync(Uri environmentUrl, string accessToken, string entityLogicalName, CancellationToken cancellationToken)
    {
        PublishEntityCalls.Add(entityLogicalName);
        WritesBeforeEachEntityPublish.Add(WriteOrder.Count);
        OnPublishEntity?.Invoke(entityLogicalName);
        cancellationToken.ThrowIfCancellationRequested();
        return PublishEntityFailure?.Invoke(entityLogicalName) is { } failure ? Task.FromException(failure) : Task.CompletedTask;
    }

    /// <summary>The option-set names of every <see cref="PublishGlobalOptionSetsAsync"/> call, in order (one list per call).</summary>
    public List<IReadOnlyList<string>> PublishGlobalOptionSetsCalls { get; } = [];

    /// <summary>As <see cref="WritesBeforeEachEntityPublish"/>, for each <see cref="PublishGlobalOptionSetsAsync"/> call.</summary>
    public List<int> WritesBeforeEachGlobalOptionSetsPublish { get; } = [];

    public Task PublishGlobalOptionSetsAsync(Uri environmentUrl, string accessToken, IReadOnlyList<string> optionSetNames, CancellationToken cancellationToken)
    {
        PublishGlobalOptionSetsCalls.Add(optionSetNames);
        WritesBeforeEachGlobalOptionSetsPublish.Add(WriteOrder.Count);
        return Task.CompletedTask;
    }

    public Task<string> GetEntityMetadataJsonAsync(Uri environmentUrl, string accessToken, string entityLogicalName, CancellationToken cancellationToken) =>
        Task.FromResult(EntityMetadataJson ?? throw new InvalidOperationException($"{nameof(EntityMetadataJson)} wasn't configured."));

    public Task UpdateEntityAsync(Uri environmentUrl, string accessToken, string entityLogicalName, JsonObject entityMetadata, CancellationToken cancellationToken)
    {
        UpdateEntityCalls.Add((entityLogicalName, entityMetadata));
        return Task.CompletedTask;
    }

    public Task<string> GetAttributeMetadataJsonAsync(Uri environmentUrl, string accessToken, string entityLogicalName, string attributeLogicalName, string attributeType, CancellationToken cancellationToken) =>
        Task.FromResult(AttributeMetadataJson is not null ? AttributeMetadataJson(attributeLogicalName, attributeType) : throw new NotImplementedException());

    public Task UpdateAttributeAsync(Uri environmentUrl, string accessToken, string entityLogicalName, string attributeLogicalName, JsonObject attributeMetadata, CancellationToken cancellationToken)
    {
        UpdateAttributeCalls.Add((entityLogicalName, attributeLogicalName, attributeMetadata));
        return Task.CompletedTask;
    }

    public Task CreateAttributeAsync(Uri environmentUrl, string accessToken, string entityLogicalName, JsonObject attributeMetadata, string? solutionUniqueName, CancellationToken cancellationToken)
    {
        CreateAttributeCalls.Add((entityLogicalName, attributeMetadata, solutionUniqueName));
        ColumnWriteOrder.Add($"create:{(string?)attributeMetadata["SchemaName"]}");
        return Task.CompletedTask;
    }

    public Task SetAutoNumberSeedAsync(Uri environmentUrl, string accessToken, string entityLogicalName, string attributeLogicalName, int value, CancellationToken cancellationToken)
    {
        SetAutoNumberSeedCalls.Add((entityLogicalName, attributeLogicalName, value));
        ColumnWriteOrder.Add($"seed:{attributeLogicalName}={value}");
        return Task.CompletedTask;
    }

    public Task<string> GetAttributeOptionSetJsonAsync(Uri environmentUrl, string accessToken, string entityLogicalName, string attributeLogicalName, string attributeType, CancellationToken cancellationToken) =>
        Task.FromResult(AttributeOptionSetJson is not null ? AttributeOptionSetJson(attributeLogicalName, attributeType) : throw new NotImplementedException());

    public Task CreateOneToManyRelationshipAsync(Uri environmentUrl, string accessToken, JsonObject relationshipMetadata, string? solutionUniqueName, CancellationToken cancellationToken)
    {
        CreateOneToManyRelationshipCalls.Add((relationshipMetadata, solutionUniqueName));
        return Task.CompletedTask;
    }

    public Task CreateCustomerRelationshipsAsync(Uri environmentUrl, string accessToken, JsonObject body, string? solutionUniqueName, CancellationToken cancellationToken)
    {
        CreateCustomerRelationshipsCalls.Add((body, solutionUniqueName));
        return Task.CompletedTask;
    }

    public Task CreatePolymorphicLookupAttributeAsync(Uri environmentUrl, string accessToken, JsonObject body, string? solutionUniqueName, CancellationToken cancellationToken)
    {
        CreatePolymorphicLookupAttributeCalls.Add((body, solutionUniqueName));
        return Task.CompletedTask;
    }

    public Task InsertOptionValueAsync(Uri environmentUrl, string accessToken, JsonObject body, CancellationToken cancellationToken)
    {
        InsertOptionValueCalls.Add(body);
        return Task.CompletedTask;
    }

    public Task UpdateOptionValueAsync(Uri environmentUrl, string accessToken, JsonObject body, CancellationToken cancellationToken)
    {
        UpdateOptionValueCalls.Add(body);
        return Task.CompletedTask;
    }

    public Task DeleteOptionValueAsync(Uri environmentUrl, string accessToken, JsonObject body, CancellationToken cancellationToken) => throw new NotImplementedException();

    public Task OrderOptionsAsync(Uri environmentUrl, string accessToken, JsonObject body, CancellationToken cancellationToken)
    {
        OrderOptionsCalls.Add(body);
        return Task.CompletedTask;
    }

    public Task InsertStatusValueAsync(Uri environmentUrl, string accessToken, JsonObject body, CancellationToken cancellationToken)
    {
        InsertStatusValueCalls.Add(body);
        return Task.CompletedTask;
    }

    public Task UpdateStateValueAsync(Uri environmentUrl, string accessToken, JsonObject body, CancellationToken cancellationToken)
    {
        UpdateStateValueCalls.Add(body);
        return Task.CompletedTask;
    }

    public Task<string?> TryGetGlobalOptionSetJsonAsync(Uri environmentUrl, string accessToken, string name, CancellationToken cancellationToken) =>
        Task.FromResult(GlobalOptionSetJsonByName is not null ? GlobalOptionSetJsonByName(name) : throw new NotImplementedException());

    public Task<string> GetGlobalOptionSetsJsonAsync(Uri environmentUrl, string accessToken, CancellationToken cancellationToken) =>
        Task.FromResult(GlobalOptionSetsJson ?? throw new InvalidOperationException($"{nameof(GlobalOptionSetsJson)} wasn't configured."));

    public Task<IReadOnlySet<Guid>?> TryGetSolutionOptionSetMetadataIdsAsync(Uri environmentUrl, string accessToken, string solutionUniqueName, CancellationToken cancellationToken) =>
        Task.FromResult(SolutionOptionSetMetadataIds is not null ? SolutionOptionSetMetadataIds(solutionUniqueName) : throw new NotImplementedException());

    public Task CreateGlobalOptionSetAsync(Uri environmentUrl, string accessToken, JsonObject body, string? solutionUniqueName, CancellationToken cancellationToken)
    {
        CreateGlobalOptionSetCalls.Add((body, solutionUniqueName));
        return Task.CompletedTask;
    }

    public Task UpdateGlobalOptionSetAsync(Uri environmentUrl, string accessToken, Guid metadataId, JsonObject body, CancellationToken cancellationToken)
    {
        UpdateGlobalOptionSetCalls.Add((metadataId, body));
        return Task.CompletedTask;
    }

    // ---- ExecuteTransactionAsync: dispatches into the exact same *Calls
    // lists as the individual write methods above, so a test written
    // against the sequential (useTransaction: false) path keeps working
    // unchanged when it instead exercises the batched/transactional one —
    // see TableImportServiceTests' "ApplyAsync wiring" section, which calls
    // the plain four-argument ApplyAsync (transaction-by-default) but only
    // ever asserts against these lists. No real batching/rollback semantics
    // here; this fake only needs to record what was asked for. ----
    public List<IReadOnlyList<DataverseWrite>> ExecuteTransactionCalls { get; } = [];

    /// <summary>When set, <see cref="ExecuteTransactionAsync"/> records the call, applies nothing and throws a <see cref="DataverseTransactionFailedException"/> naming this request (1-based Content-ID; null = unknown) - Dataverse rolling a changeset back.</summary>
    public (int? ContentId, string Message)? TransactionFailure { get; set; }

    public Task ExecuteTransactionAsync(Uri environmentUrl, string accessToken, IReadOnlyList<DataverseWrite> writes, CancellationToken cancellationToken)
    {
        ExecuteTransactionCalls.Add(writes);

        if (TransactionFailure is { } failure)
        {
            // A rolled-back changeset keeps nothing: nothing below is recorded, as on the real service.
            throw new DataverseTransactionFailedException(failure.Message, failure.ContentId);
        }

        foreach (var write in writes)
        {
            switch (write)
            {
                case DataverseWrite.CreateEntity w:
                    if (CreateEntityFailure is not null)
                    {
                        throw CreateEntityFailure;
                    }

                    CreateEntityCalls.Add((w.Metadata, w.SolutionUniqueName));
                    WriteOrder.Add($"create-table:{(string?)w.Metadata["SchemaName"]}");
                    break;

                case DataverseWrite.UpdateEntity w:
                    UpdateEntityCalls.Add((w.EntityLogicalName, w.Metadata));
                    break;

                case DataverseWrite.CreateAttribute w:
                    CreateAttributeCalls.Add((w.EntityLogicalName, w.Metadata, w.SolutionUniqueName));
                    ColumnWriteOrder.Add($"create:{(string?)w.Metadata["SchemaName"]}");
                    break;

                case DataverseWrite.SetAutoNumberSeed w:
                    SetAutoNumberSeedCalls.Add((w.EntityLogicalName, w.AttributeLogicalName, w.Value));
                    ColumnWriteOrder.Add($"seed:{w.AttributeLogicalName}={w.Value}");
                    break;

                case DataverseWrite.UpdateAttribute w:
                    UpdateAttributeCalls.Add((w.EntityLogicalName, w.AttributeLogicalName, w.Metadata));
                    break;

                case DataverseWrite.CreateOneToManyRelationship w:
                    CreateOneToManyRelationshipCalls.Add((w.Metadata, w.SolutionUniqueName));
                    break;

                case DataverseWrite.CreateCustomerRelationships w:
                    CreateCustomerRelationshipsCalls.Add((w.Body, w.SolutionUniqueName));
                    break;

                case DataverseWrite.CreatePolymorphicLookupAttribute w:
                    CreatePolymorphicLookupAttributeCalls.Add((w.Body, w.SolutionUniqueName));
                    break;

                case DataverseWrite.InsertOptionValue w:
                    InsertOptionValueCalls.Add(w.Body);
                    break;

                case DataverseWrite.UpdateOptionValue w:
                    UpdateOptionValueCalls.Add(w.Body);
                    break;

                case DataverseWrite.OrderOptions w:
                    OrderOptionsCalls.Add(w.Body);
                    break;

                case DataverseWrite.InsertStatusValue w:
                    InsertStatusValueCalls.Add(w.Body);
                    break;

                case DataverseWrite.UpdateStateValue w:
                    UpdateStateValueCalls.Add(w.Body);
                    break;
            }
        }

        return Task.CompletedTask;
    }

    // ---- Security roles ----

    /// <summary>Answers <see cref="TryGetSolutionRolesAsync"/>: solution unique name -> the solution's roles, null = no such solution. Unset throws, like every other unconfigured read.</summary>
    public Func<string, IReadOnlyList<SecurityRole>?>? SolutionRoles { get; set; }

    /// <summary>Every role that exists in this environment, found by name by <see cref="TryGetRoleByNameAsync"/> (case-insensitive). A name not listed is "no such role" (null).</summary>
    public List<SecurityRole> LiveRoles { get; } = [];

    /// <summary>What each role holds live, by role id. <see cref="GetRolePrivilegesAsync"/> for an id not listed here throws, so a test fails if the code reads a role it should not.</summary>
    public Dictionary<Guid, IReadOnlyList<RolePrivilege>> RolePrivileges { get; } = [];

    /// <summary>Every role id <see cref="GetRolePrivilegesAsync"/> was asked about, in order.</summary>
    public List<Guid> RolePrivilegeReads { get; } = [];

    /// <summary>Every name <see cref="TryGetRoleByNameAsync"/> was asked for, in order.</summary>
    public List<string> RoleNameLookups { get; } = [];

    /// <summary>Every <see cref="AddRolePrivilegesAsync"/> call, in order.</summary>
    public List<(Guid RoleId, IReadOnlyList<RolePrivilege> Privileges)> AddRolePrivilegesCalls { get; } = [];

    /// <summary>Every <see cref="RemoveRolePrivilegesAsync"/> call, in order.</summary>
    public List<(Guid RoleId, IReadOnlyList<PrivilegeIdentity> Privileges)> RemoveRolePrivilegesCalls { get; } = [];

    public Task<IReadOnlyList<SecurityRole>?> TryGetSolutionRolesAsync(Uri environmentUrl, string accessToken, string solutionUniqueName, CancellationToken cancellationToken) =>
        Task.FromResult(SolutionRoles is not null ? SolutionRoles(solutionUniqueName) : throw new NotImplementedException());

    public Task<SecurityRole?> TryGetRoleByNameAsync(Uri environmentUrl, string accessToken, string roleName, CancellationToken cancellationToken)
    {
        RoleNameLookups.Add(roleName);
        return Task.FromResult(LiveRoles.FirstOrDefault(r => string.Equals(r.Name, roleName, StringComparison.OrdinalIgnoreCase)));
    }

    public Task<IReadOnlyList<RolePrivilege>> GetRolePrivilegesAsync(Uri environmentUrl, string accessToken, Guid roleId, CancellationToken cancellationToken)
    {
        RolePrivilegeReads.Add(roleId);
        return Task.FromResult(RolePrivileges.TryGetValue(roleId, out var privileges)
            ? privileges
            : throw new InvalidOperationException($"The test did not expect the privileges of role {roleId} to be read."));
    }

    public Task AddRolePrivilegesAsync(Uri environmentUrl, string accessToken, Guid roleId, IReadOnlyList<RolePrivilege> privileges, CancellationToken cancellationToken)
    {
        AddRolePrivilegesCalls.Add((roleId, privileges));
        return Task.CompletedTask;
    }

    public Task RemoveRolePrivilegesAsync(Uri environmentUrl, string accessToken, Guid roleId, IReadOnlyList<PrivilegeIdentity> privileges, CancellationToken cancellationToken)
    {
        RemoveRolePrivilegesCalls.Add((roleId, privileges));
        return Task.CompletedTask;
    }

    // ---- Privilege resolution ----

    /// <summary>
    /// Privileges several tables share, as the activity tables share <c>prvCreateActivity</c>: each (table, right) listed resolves to the same id.
    /// Every other table privilege has its own id, derived from (table, right).
    /// </summary>
    public List<(Guid PrivilegeId, string Name, TablePrivilegeRef[] Tables)> SharedPrivileges { get; } = [];

    /// <summary>Table privileges that don't exist in this environment (e.g. Assign or Share on an organisation-owned table): they resolve to null.</summary>
    public HashSet<(string Table, TablePrivilege Right)> MissingTablePrivileges { get; } = [];

    /// <summary>Non-table privilege names that don't exist in this environment: they resolve to null.</summary>
    public HashSet<string> UnknownPrivilegeNames { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Answers <see cref="ResolvePrivilegesAsync"/>. A table privilege resolves to its shared group (see <see cref="SharedPrivileges"/>) or to an
    /// id of its own. A name resolves to a shared group with that name, to the table privilege any live role privilege carries that name for
    /// (as <see cref="SecurityFixtures.OnTable"/> names them, e.g. <c>prvWritetn_complaint</c>), or else to a non-table privilege.
    /// </summary>
    public Task<IReadOnlyList<ResolvedPrivilege?>> ResolvePrivilegesAsync(Uri environmentUrl, string accessToken, IReadOnlyList<PrivilegeIdentity> privileges, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ResolvedPrivilege?>>(privileges.Select(Resolve).ToList());

    // ---- Ribbons (docs/ribbon-design.md, "Dataverse read and write") ----

    /// <summary>Answers <see cref="RetrieveEntityRibbonAsync"/>: (table, location filter) -> the still-compressed <c>CompressedEntityXml</c> bytes.</summary>
    public Func<string, string, byte[]>? RetrieveEntityRibbon { get; set; }

    /// <summary>Every (table, <c>RibbonLocationFilters</c> member) <see cref="RetrieveEntityRibbonAsync"/> was asked for, in order.</summary>
    public List<(string Table, string Filter)> RetrieveEntityRibbonCalls { get; } = [];

    /// <summary>Tables <see cref="TryGetEntitySolutionIdentityAsync"/> knows, by logical name. One that isn't listed doesn't exist.</summary>
    public Dictionary<string, EntitySolutionIdentity> RibbonTableIdentities { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Each solution's publisher (<see cref="TryGetSolutionPublisherAsync"/>), by solution unique name. A solution that isn't listed doesn't exist.</summary>
    public Dictionary<string, PublisherIdentity> SolutionPublishers { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The solutions that currently exist because a test or the code under test created them, by unique name.</summary>
    public Dictionary<string, Guid> CreatedSolutions { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<(string UniqueName, string FriendlyName, Guid PublisherId, Guid SolutionId)> CreateSolutionCalls { get; } = [];
    public List<Guid> DeleteSolutionCalls { get; } = [];

    /// <summary>When set, <see cref="DeleteSolutionAsync"/> throws this (after recording the call) and deletes nothing.</summary>
    public Exception? DeleteSolutionFailure { get; set; }

    /// <summary>When set, <see cref="TryGetSolutionIdAsync"/> throws this instead of answering.</summary>
    public Exception? SolutionIdLookupFailure { get; set; }

    /// <summary>Every <see cref="TryGetSolutionIdAsync"/> call (the lookup before a temporary solution is deleted), by unique name.</summary>
    public List<string> SolutionIdLookups { get; } = [];

    public List<(Guid ComponentId, int ComponentType, string SolutionUniqueName, bool AddRequiredComponents, bool DoNotIncludeSubcomponents)> AddSolutionComponentCalls { get; } = [];

    /// <summary>Answers <see cref="ExportSolutionAsync"/>: (solution unique name, managed) -> the solution zip.</summary>
    public Func<string, bool, byte[]>? ExportSolution { get; set; }

    public List<(string SolutionUniqueName, bool Managed)> ExportSolutionCalls { get; } = [];

    /// <summary>When set, <see cref="ImportSolutionAsync"/> throws this (Dataverse rejecting the package) instead of importing it.</summary>
    public Exception? ImportSolutionFailure { get; set; }

    public List<(byte[] Zip, Guid ImportJobId, bool OverwriteUnmanagedCustomizations)> ImportSolutionCalls { get; } = [];

    /// <summary>
    /// Runs once <see cref="ImportSolutionAsync"/> has the package (the import's solution exists), given the call's number (1 for the first), before the call
    /// returns: a test raises Ctrl+C here to model it arriving while the import is running. The call then throws <see cref="OperationCanceledException"/> if its token was cancelled.
    /// </summary>
    public Action<int>? OnImportSolutionSent { get; set; }

    /// <summary>Answers <see cref="TryGetImportJobDataAsync"/>: import job id -> the job's <c>data</c> XML (null = no such job).</summary>
    public Func<Guid, string?>? ImportJobData { get; set; }

    /// <summary>Answers <see cref="TryGetImportJobStatusAsync"/>: import job id -> the job's status (null = no such job). Can throw, as a failed read does.</summary>
    public Func<Guid, ImportJobStatus?>? ImportJobStatusOf { get; set; }

    public List<Guid> ImportJobStatusCalls { get; } = [];

    /// <summary>Answers <see cref="GetSolutionEntityMembershipAsync"/>: (solution, table) -> membership.</summary>
    public Func<string, string, SolutionEntityMembership>? EntityMembership { get; set; }

    /// <summary>
    /// The solution calls in the order they were made (<c>create:&lt;name&gt;</c>, <c>add:&lt;name&gt;</c>, <c>export:&lt;name&gt;</c>,
    /// <c>import:&lt;name&gt;</c>, <c>delete:&lt;name&gt;</c>), for the tests that check a temporary solution is always deleted.
    /// </summary>
    public List<string> SolutionCallLog { get; } = [];

    public Task<byte[]> RetrieveEntityRibbonAsync(Uri environmentUrl, string accessToken, string entityLogicalName, string locationFilter, CancellationToken cancellationToken)
    {
        RetrieveEntityRibbonCalls.Add((entityLogicalName, locationFilter));
        return Task.FromResult((RetrieveEntityRibbon ?? throw new NotImplementedException($"{nameof(RetrieveEntityRibbon)} wasn't configured."))(entityLogicalName, locationFilter));
    }

    /// <summary>How many times <see cref="RegenerateRibbonMetadataAsync"/> was called.</summary>
    public int RegenerateRibbonMetadataCalls { get; private set; }

    /// <summary>When set, <see cref="RegenerateRibbonMetadataAsync"/> throws this (after recording the call), as a Dataverse error does.</summary>
    public Exception? RegenerateRibbonMetadataFailure { get; set; }

    public Task RegenerateRibbonMetadataAsync(Uri environmentUrl, string accessToken, CancellationToken cancellationToken)
    {
        RegenerateRibbonMetadataCalls++;
        return RegenerateRibbonMetadataFailure is not null ? Task.FromException(RegenerateRibbonMetadataFailure) : Task.CompletedTask;
    }

    public Task<EntitySolutionIdentity?> TryGetEntitySolutionIdentityAsync(Uri environmentUrl, string accessToken, string entityLogicalName, CancellationToken cancellationToken) =>
        Task.FromResult(RibbonTableIdentities.GetValueOrDefault(entityLogicalName));

    public Task<PublisherIdentity?> TryGetSolutionPublisherAsync(Uri environmentUrl, string accessToken, string solutionUniqueName, CancellationToken cancellationToken) =>
        Task.FromResult(SolutionPublishers.GetValueOrDefault(solutionUniqueName));

    public Task<Guid> CreateSolutionAsync(Uri environmentUrl, string accessToken, string uniqueName, string friendlyName, Guid publisherId, CancellationToken cancellationToken)
    {
        var id = Guid.NewGuid();
        CreateSolutionCalls.Add((uniqueName, friendlyName, publisherId, id));
        CreatedSolutions[uniqueName] = id;
        SolutionCallLog.Add($"create:{uniqueName}");
        return Task.FromResult(id);
    }

    public Task DeleteSolutionAsync(Uri environmentUrl, string accessToken, Guid solutionId, CancellationToken cancellationToken)
    {
        DeleteSolutionCalls.Add(solutionId);
        if (DeleteSolutionFailure is not null)
        {
            throw DeleteSolutionFailure;
        }

        var name = CreatedSolutions.FirstOrDefault(created => created.Value == solutionId).Key;
        if (name is not null)
        {
            CreatedSolutions.Remove(name);
        }

        SolutionCallLog.Add($"delete:{name ?? solutionId.ToString()}");
        return Task.CompletedTask;
    }

    public Task<Guid?> TryGetSolutionIdAsync(Uri environmentUrl, string accessToken, string solutionUniqueName, CancellationToken cancellationToken)
    {
        SolutionIdLookups.Add(solutionUniqueName);
        return SolutionIdLookupFailure is not null
            ? Task.FromException<Guid?>(SolutionIdLookupFailure)
            : Task.FromResult(CreatedSolutions.TryGetValue(solutionUniqueName, out var id) ? (Guid?)id : null);
    }

    public Task AddSolutionComponentAsync(Uri environmentUrl, string accessToken, Guid componentId, int componentType, string solutionUniqueName, bool addRequiredComponents, bool doNotIncludeSubcomponents, CancellationToken cancellationToken)
    {
        AddSolutionComponentCalls.Add((componentId, componentType, solutionUniqueName, addRequiredComponents, doNotIncludeSubcomponents));
        SolutionCallLog.Add($"add:{solutionUniqueName}");
        return Task.CompletedTask;
    }

    public Task<byte[]> ExportSolutionAsync(Uri environmentUrl, string accessToken, string solutionUniqueName, bool managed, CancellationToken cancellationToken)
    {
        ExportSolutionCalls.Add((solutionUniqueName, managed));
        SolutionCallLog.Add($"export:{solutionUniqueName}");
        return Task.FromResult((ExportSolution ?? throw new NotImplementedException($"{nameof(ExportSolution)} wasn't configured."))(solutionUniqueName, managed));
    }

    /// <summary>Like Dataverse, an import re-creates the solution named in the package's <c>solution.xml</c> (docs/ribbon-design.md, open question 16).</summary>
    public Task ImportSolutionAsync(Uri environmentUrl, string accessToken, byte[] solutionZip, Guid importJobId, bool overwriteUnmanagedCustomizations, CancellationToken cancellationToken)
    {
        ImportSolutionCalls.Add((solutionZip, importJobId, overwriteUnmanagedCustomizations));
        var uniqueName = RibbonFixtures.SolutionUniqueNameOf(solutionZip);
        SolutionCallLog.Add($"import:{uniqueName}");
        if (ImportSolutionFailure is not null)
        {
            throw ImportSolutionFailure;
        }

        CreatedSolutions[uniqueName] = Guid.NewGuid();
        OnImportSolutionSent?.Invoke(ImportSolutionCalls.Count);

        // The server has the package by now; a token cancelled while the call was in flight only stops the client waiting, as an HTTP call does.
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    public Task<string?> TryGetImportJobDataAsync(Uri environmentUrl, string accessToken, Guid importJobId, CancellationToken cancellationToken) =>
        Task.FromResult((ImportJobData ?? throw new NotImplementedException($"{nameof(ImportJobData)} wasn't configured."))(importJobId));

    public Task<ImportJobStatus?> TryGetImportJobStatusAsync(Uri environmentUrl, string accessToken, Guid importJobId, CancellationToken cancellationToken)
    {
        ImportJobStatusCalls.Add(importJobId);
        return Task.FromResult((ImportJobStatusOf ?? throw new NotImplementedException($"{nameof(ImportJobStatusOf)} wasn't configured."))(importJobId));
    }

    public Task<SolutionEntityMembership> GetSolutionEntityMembershipAsync(Uri environmentUrl, string accessToken, string solutionUniqueName, string entityLogicalName, CancellationToken cancellationToken) =>
        Task.FromResult((EntityMembership ?? throw new NotImplementedException($"{nameof(EntityMembership)} wasn't configured."))(solutionUniqueName, entityLogicalName));

    private ResolvedPrivilege? Resolve(PrivilegeIdentity privilege)
    {
        if (privilege is { TableLogicalName: { } table, TableRight: { } right })
        {
            return ResolveTable(table, right);
        }

        var name = privilege.PrivilegeName!;
        var shared = SharedPrivileges.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
        if (shared.Tables is not null)
        {
            return new ResolvedPrivilege(shared.PrivilegeId, shared.Name, shared.Tables);
        }

        var held = RolePrivileges.Values.SelectMany(p => p)
            .FirstOrDefault(p => p.Privilege.IsTablePrivilege && string.Equals(p.Privilege.PrivilegeName, name, StringComparison.OrdinalIgnoreCase));
        if (held is not null)
        {
            return ResolveTable(held.Privilege.TableLogicalName!, held.Privilege.TableRight!.Value);
        }

        return UnknownPrivilegeNames.Contains(name) ? null : new ResolvedPrivilege(StableId($"name|{name.ToLowerInvariant()}"), name, []);
    }

    private ResolvedPrivilege? ResolveTable(string table, TablePrivilege right)
    {
        var shared = SharedPrivileges.FirstOrDefault(s => s.Tables.Any(t => t.Right == right && string.Equals(t.Table, table, StringComparison.OrdinalIgnoreCase)));
        if (shared.Tables is not null)
        {
            return new ResolvedPrivilege(shared.PrivilegeId, shared.Name, shared.Tables);
        }

        if (MissingTablePrivileges.Any(m => m.Right == right && string.Equals(m.Table, table, StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        return new ResolvedPrivilege(StableId($"table|{table.ToLowerInvariant()}|{right}"), $"prv{right}{table}", [new TablePrivilegeRef(table, right)]);
    }

    private static Guid StableId(string key) => new(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(key)));
}
