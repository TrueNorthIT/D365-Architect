namespace D365Architect.Infrastructure;

/// <summary>
/// <see cref="IInterruptWindow"/>, shared by the code that opens it (<c>RibbonImportService</c>) and the Ctrl+C signal that asks it whether
/// to intercept a press (<see cref="ConsoleInterruptSignal"/>). Only the first press made while a window is open is intercepted; every
/// other press, a later one or one made while no window is open, is left to end the process.
/// </summary>
public sealed class InterruptWindow : IInterruptWindow
{
    private int _openWindows;
    private int _pressIntercepted;

    /// <summary>Whether a window is open now.</summary>
    public bool IsOpen => Volatile.Read(ref _openWindows) > 0;

    public IDisposable Open()
    {
        Interlocked.Increment(ref _openWindows);
        return new OpenWindow(this);
    }

    /// <summary>Whether this press of Ctrl+C is intercepted (turned into a cancellation, the process kept running): true only for the first press made while a window is open.</summary>
    internal bool TryIntercept() => IsOpen && Interlocked.Exchange(ref _pressIntercepted, 1) == 0;

    /// <summary>The handle <see cref="Open"/> returns: disposing it closes its window, once.</summary>
    private sealed class OpenWindow(InterruptWindow window) : IDisposable
    {
        private int _closed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _closed, 1) == 0)
            {
                Interlocked.Decrement(ref window._openWindows);
            }
        }
    }
}
