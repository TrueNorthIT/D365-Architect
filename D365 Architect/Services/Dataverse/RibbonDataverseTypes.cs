namespace D365Architect.Services.Dataverse;

/// <summary>
/// What the ribbon flow needs to name a table in a solution package and as a
/// solution component: its <c>MetadataId</c> (the <c>ComponentId</c> AddSolutionComponent
/// takes for a table, per
/// https://learn.microsoft.com/power-apps/developer/data-platform/webapi/reference/addsolutioncomponent )
/// and its <c>SchemaName</c> (what <c>customizations.xml</c> keys an <c>&lt;Entity&gt;</c> by,
/// with that exact casing).
/// </summary>
public sealed record EntitySolutionIdentity(string LogicalName, string SchemaName, Guid MetadataId);

/// <summary>A solution publisher, as a temporary solution needs it.</summary>
public sealed record PublisherIdentity(Guid PublisherId, string UniqueName, string CustomizationPrefix);

/// <summary>
/// Whether a table is a component of a solution and, if so, its <c>rootcomponentbehavior</c>
/// (0 Include Subcomponents, 1 Do not include subcomponents, 2 Include As Shell Only, null on
/// components that predate the field; values per
/// https://learn.microsoft.com/power-apps/developer/data-platform/reference/entities/solutioncomponent ).
/// </summary>
public sealed record SolutionEntityMembership(bool IsInSolution, int? RootComponentBehavior);

/// <summary>
/// How far an import job has got: its <c>completedon</c> ("Date and time when the import job was completed"),
/// null while it is still running (https://learn.microsoft.com/power-apps/developer/data-platform/reference/entities/importjob ).
/// </summary>
public sealed record ImportJobStatus(DateTimeOffset? CompletedOn)
{
    public bool IsFinished => CompletedOn is not null;
}

/// <summary>
/// <c>solutioncomponent.componenttype</c> values the ribbon flow uses, per the option set at
/// https://learn.microsoft.com/power-apps/developer/data-platform/reference/entities/solutioncomponent .
/// </summary>
public static class SolutionComponentTypes
{
    /// <summary>Entity (a table).</summary>
    public const int Entity = 1;
}
