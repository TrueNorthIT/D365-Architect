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
/// solution lookups around them. The sequences and their sources are in
/// <c>docs/ribbon-design.md</c> ("Dataverse read/write").
/// </summary>
public interface IRibbonSolutionGateway
{
    /// <summary>
    /// Reads each table's own unmanaged diff in one temporary solution: create it under the
    /// Default solution's publisher (the publisher has no effect on the ribbon, live), add each table (component type 1, subcomponents not included: the export still carries
    /// <c>RibbonDiffXml</c>, live),
    /// export it unmanaged, read every <c>&lt;Entity&gt;</c>, delete the solution (always, also on failure).
    /// Keyed by logical name. A table that doesn't exist throws <see cref="InvalidDataException"/> naming it.
    /// </summary>
    Task<IReadOnlyDictionary<string, LiveTableRibbon>> ReadTableRibbonsAsync(Uri environmentUrl, string accessToken, IReadOnlyList<string> tableLogicalNames, CancellationToken cancellationToken);

    /// <summary>One ribbon of a table as rendered (<c>RetrieveEntityRibbon</c> with that location's filter), parsed.</summary>
    Task<EffectiveRibbon> GetEffectiveRibbonAsync(Uri environmentUrl, string accessToken, string tableLogicalName, string location, CancellationToken cancellationToken);

    /// <summary>
    /// Writes <paramref name="mergedDiff"/> as the table's whole unmanaged diff: build the package from
    /// <paramref name="table"/>'s export, import it (OverwriteUnmanagedCustomizations true, under
    /// <paramref name="importJobId"/>, a new id the caller gives so it can check the job afterwards), check the
    /// import job, delete the temporary solution the import created. Never publishes.
    /// A failed import throws <see cref="RibbonImportFailedException"/> with the job's error. A timeout
    /// (<see cref="TimeoutException"/>), a failed read of the job (<see cref="HttpRequestException"/>) or job data that can't
    /// be parsed (<see cref="RibbonImportFailedException"/> with <see cref="RibbonImportFailedException.OutcomeUnknown"/> set)
    /// leaves the outcome unknown: the import may still be running, and so does a cancellation once the import has been handed to
    /// <see cref="IDataverseClient.ImportSolutionAsync"/>. A cancellation seen once the package is built, before that, throws
    /// <see cref="RibbonImportNotSentException"/>: nothing was sent.
    /// </summary>
    Task WriteTableRibbonAsync(Uri environmentUrl, string accessToken, LiveTableRibbon table, XElement mergedDiff, Guid importJobId, CancellationToken cancellationToken);

    /// <summary>
    /// Checks the import job <paramref name="importJobId"/> until it reports finished (<c>completedon</c> set),
    /// for at most <paramref name="maximumWait"/>. True once it has finished; false when it hasn't by then, or
    /// can't be read (no such job yet, or the read itself failed), so the caller can't assume it is done.
    /// </summary>
    Task<bool> WaitForImportJobToFinishAsync(Uri environmentUrl, string accessToken, Guid importJobId, TimeSpan maximumWait, CancellationToken cancellationToken);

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

/// <summary>
/// A solution import that Dataverse rejected or reported as failed, so nothing of it was applied; or, when <see cref="OutcomeUnknown"/>
/// is true, one that was sent but whose import job couldn't be parsed, so whether it applied is unknown.
/// </summary>
public sealed class RibbonImportFailedException(string message, Exception? innerException = null) : Exception(message, innerException)
{
    /// <summary>
    /// True when the import was sent but its job's data came back malformed: the import may still be running, so a reset waits for
    /// its job first, as after a timeout.
    /// </summary>
    public bool OutcomeUnknown { get; init; }
}

/// <summary>
/// A ribbon write cancelled before its import was sent (Ctrl+C while the package was being built): nothing reached Dataverse, so there is
/// no import job to wait for and nothing to reset. A cancellation like any other for the command, which ends with "Cancelled.".
/// </summary>
public sealed class RibbonImportNotSentException(CancellationToken cancellationToken)
    : OperationCanceledException("The ribbon import was cancelled before it was sent; nothing was written.", cancellationToken);
