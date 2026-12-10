namespace D365Architect.Infrastructure;

/// <summary>
/// A stretch of a command in which the first Ctrl+C doesn't end the process but cancels the command's token instead, so the
/// command can stop and clean up: a ribbon import opens it for its write, its rollback and its publish and read-back. Outside
/// every window Ctrl+C ends the process at once, as it does for every other command.
/// </summary>
public interface IInterruptWindow
{
    /// <summary>Opens the window until the returned handle is disposed. Windows may nest: Ctrl+C is intercepted while any is open.</summary>
    IDisposable Open();
}
