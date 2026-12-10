namespace D365Architect.Infrastructure;

/// <summary>
/// <see cref="IInterruptSignal"/> over <see cref="Console.CancelKeyPress"/> (Ctrl+C or Ctrl+Break). A press the
/// <see cref="InterruptWindow"/> intercepts is cancelled (<see cref="ConsoleCancelEventArgs.Cancel"/> set to true), so the process
/// keeps running, and raises <see cref="Interrupted"/>; any other press is left alone, so it ends the process at once.
/// </summary>
public sealed class ConsoleInterruptSignal : IInterruptSignal, IDisposable
{
    private readonly InterruptWindow _window;

    public ConsoleInterruptSignal(InterruptWindow window)
    {
        _window = window;
        Console.CancelKeyPress += OnCancelKeyPress;
    }

    public event EventHandler? Interrupted;

    public void Dispose() => Console.CancelKeyPress -= OnCancelKeyPress;

    private void OnCancelKeyPress(object? sender, ConsoleCancelEventArgs keyPress)
    {
        if (HandlePress())
        {
            keyPress.Cancel = true;
        }
    }

    /// <summary>
    /// One press of Ctrl+C: true when the window intercepts it, after raising <see cref="Interrupted"/>; false when it is left to end the
    /// process. Separate from the console event's handler so a test can press without a <see cref="ConsoleCancelEventArgs"/>, which it can't create.
    /// </summary>
    internal bool HandlePress()
    {
        if (!_window.TryIntercept())
        {
            return false;
        }

        Interrupted?.Invoke(this, EventArgs.Empty);
        return true;
    }
}
