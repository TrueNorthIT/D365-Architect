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

    private void OnCancelKeyPress(object? sender, ConsoleCancelEventArgs keyPress)
    {
        if (Interlocked.Increment(ref _pressCount) > 1)
        {
            return;
        }

        keyPress.Cancel = true;
        Interrupted?.Invoke(this, EventArgs.Empty);
    }
}
