namespace D365Architect.Services.Conversion;

/// <summary>
/// Where the ribbon gateway and import service report a problem that doesn't change the outcome of the
/// command: a temporary solution that couldn't be deleted, or what happened to the table's unpublished
/// ribbon layer after a failed import. The command's own success or failure is still reported as usual.
/// </summary>
public interface IRibbonWarningReporter
{
    void Warn(string message);
}
