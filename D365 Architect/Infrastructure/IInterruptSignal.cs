namespace D365Architect.Infrastructure;

/// <summary>
/// A request from the user to stop the running command, such as Ctrl+C. <see cref="CommandLineHost"/> turns it into the
/// cancellation of the token every command is given. It is an interface so tests can raise it
/// (a real Ctrl+C can't be sent to a test); <see cref="ConsoleInterruptSignal"/> is the console's.
/// </summary>
public interface IInterruptSignal
{
    /// <summary>Raised when the user asks the command to stop.</summary>
    event EventHandler? Interrupted;
}
