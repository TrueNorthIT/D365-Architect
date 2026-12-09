namespace D365Architect.Infrastructure;

/// <summary>
/// <see cref="IInterruptSignal"/> over <see cref="Console.CancelKeyPress"/> (Ctrl+C or Ctrl+Break).
/// The first press is cancelled (<see cref="ConsoleCancelEventArgs.Cancel"/> set to true), so the process keeps running
/// and the command can clean up: a ribbon import resets the table's unpublished layer and deletes its temporary solution.
/// Any later press is left alone, so it ends the process at once, for a user who won't wait for that clean-up.
/// </summary>
public sealed class ConsoleInterruptSignal : IInterruptSignal, IDisposable
{
    private int _pressCount;

    public ConsoleInterruptSignal() => Console.CancelKeyPress += OnCancelKeyPress;

    public event EventHandler? Interrupted;

    public void Dispose() => Console.CancelKeyPress -= OnCancelKeyPress;

    private void OnCancelKeyPress(object? sender, ConsoleCancelEventArgs keyPress) => HandlePress(keepRunning => keyPress.Cancel = keepRunning);

    /// <summary>
    /// One press of Ctrl+C. The first is kept from ending the process (<paramref name="keepProcessRunning"/> is given true) before
    /// <see cref="Interrupted"/> is raised; any later press is given false, so it ends the process. Separate from the console event's
    /// handler so a test can press without a <see cref="ConsoleCancelEventArgs"/>, which it can't create.
    /// </summary>
    internal void HandlePress(Action<bool> keepProcessRunning)
    {
        if (Interlocked.Increment(ref _pressCount) > 1)
        {
            keepProcessRunning(false);
            return;
        }

        keepProcessRunning(true);
        Interrupted?.Invoke(this, EventArgs.Empty);
    }
}
