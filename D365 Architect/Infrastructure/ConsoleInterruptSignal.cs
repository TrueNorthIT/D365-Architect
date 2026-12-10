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

    /// <summary>The window that decides which presses are intercepted: register it as the app's <see cref="IInterruptWindow"/> (<see cref="InterruptWiring"/>).</summary>
    public IInterruptWindow Window => _window;

    public void Dispose() => Console.CancelKeyPress -= OnCancelKeyPress;

    /// <summary>The <see cref="Console.CancelKeyPress"/> handler: cancels the press (the process keeps running) when <see cref="HandlePress"/> intercepts it.</summary>
    internal void OnCancelKeyPress(object? sender, ConsoleCancelEventArgs keyPress)
    {
        if (HandlePress())
        {
            keyPress.Cancel = true;
        }
    }

    /// <summary>One press of Ctrl+C: true when the window intercepts it, after raising <see cref="Interrupted"/>; false when it is left to end the process.</summary>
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
