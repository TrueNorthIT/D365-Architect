using System.Xml.Linq;
using D365Architect.Services.Dataverse;

namespace D365Architect.Services.Conversion;

/// <summary>A table's live ribbon diff as read through a temporary solution, plus what writing it back needs.</summary>
/// <param name="Table">The table's logical name, SchemaName and MetadataId.</param>
/// <param name="RibbonDiffXml">The table's own unmanaged diff as published (the empty diff when it has none).</param>
/// <param name="Exported">The table's entry in the temporary solution's export.</param>
/// <param name="ExportedSolutionZip">The temporary solution's export, the base <see cref="RibbonSolutionPackage.BuildImportPackage"/> builds the write from.</param>
public sealed record LiveTableRibbon(EntitySolutionIdentity Table, XElement RibbonDiffXml, ExportedTableRibbon Exported, byte[] ExportedSolutionZip);

/// <summary>
/// The Dataverse side of the ribbon flow, over <see cref="IDataverseClient"/>: reading a
/// table's own diff (there is no Web API read for it; only a solution export carries it),
/// reading the effective ribbon, writing a merged diff by solution import, and the
/// solution and publisher lookups around them. The sequences and their sources are in
/// <c>docs/ribbon-design.md</c> ("Dataverse read/write").
/// </summary>
public interface IRibbonSolutionGateway
{
    /// <summary>
    /// The publisher for the temporary solution: <paramref name="solutionUniqueName"/>'s own
    /// publisher when given, else the publisher named <paramref name="publisherUniqueName"/>.
    /// For a read only (<paramref name="forWrite"/> false), with neither given, the publisher
    /// of the Default solution. For a write with neither, throws <see cref="InvalidOperationException"/>
    /// ("--publisher is required when --solution isn't given"). An unknown solution or publisher throws
    /// <see cref="SolutionNotFoundException"/>/<see cref="InvalidDataException"/>.
    /// </summary>
    Task<PublisherIdentity> ResolvePublisherAsync(Uri environmentUrl, string accessToken, string? solutionUniqueName, string? publisherUniqueName, bool forWrite, CancellationToken cancellationToken);

    /// <summary>
    /// Reads each table's own unmanaged diff in one temporary solution: create it under
    /// <paramref name="publisher"/>, add each table (component type 1, subcomponents not included: the export still carries
    /// <c>RibbonDiffXml</c>, live),
    /// export it unmanaged, read every <c>&lt;Entity&gt;</c>, delete the solution (always, also on failure).
    /// Keyed by logical name. A table that doesn't exist throws <see cref="InvalidDataException"/> naming it.
    /// </summary>
    Task<IReadOnlyDictionary<string, LiveTableRibbon>> ReadTableRibbonsAsync(Uri environmentUrl, string accessToken, IReadOnlyList<string> tableLogicalNames, PublisherIdentity publisher, CancellationToken cancellationToken);

    /// <summary>One ribbon of a table as rendered (<c>RetrieveEntityRibbon</c> with that location's filter), parsed.</summary>
    Task<EffectiveRibbon> GetEffectiveRibbonAsync(Uri environmentUrl, string accessToken, string tableLogicalName, string location, CancellationToken cancellationToken);

    /// <summary>
    /// Writes <paramref name="mergedDiff"/> as the table's whole unmanaged diff: build the package from
    /// <paramref name="table"/>'s export, import it (OverwriteUnmanagedCustomizations true, a new
    /// ImportJobId), check the import job, delete the temporary solution the import created. Never publishes.
    /// A failed import throws <see cref="RibbonImportFailedException"/> with the job's error.
    /// </summary>
    Task WriteTableRibbonAsync(Uri environmentUrl, string accessToken, LiveTableRibbon table, XElement mergedDiff, CancellationToken cancellationToken);

    /// <summary>
    /// The table's membership of <paramref name="solutionUniqueName"/>, checked during preview so a
    /// refusal happens before anything is written. Behaviour 0, 1 or null means the ribbon already
    /// travels with the solution and nothing more is done (live, docs/ribbon-design.md open question 1);
    /// behaviour 2 (shell) is untested and refused (validation error 28).
    /// </summary>
    Task<SolutionEntityMembership> GetSolutionMembershipAsync(Uri environmentUrl, string accessToken, EntitySolutionIdentity table, string solutionUniqueName, CancellationToken cancellationToken);

    /// <summary>
    /// After a successful write with <c>--solution</c>, when <see cref="GetSolutionMembershipAsync"/> found the
    /// table absent: make the table's ribbon part of that solution by adding the table as component type 1
    /// with <c>DoNotIncludeSubcomponents</c> true and <c>AddRequiredComponents</c> false, so no forms, views or
    /// columns come with it (live, docs/ribbon-design.md open question 1: the ribbon is not a separate component).
    /// </summary>
    Task EnsureTableRibbonInSolutionAsync(Uri environmentUrl, string accessToken, EntitySolutionIdentity table, string solutionUniqueName, CancellationToken cancellationToken);
}

/// <summary>A solution import that Dataverse rejected or reported as failed; nothing of it was applied.</summary>
public sealed class RibbonImportFailedException(string message) : Exception(message);
