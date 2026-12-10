namespace D365Architect.Infrastructure;

/// <summary>
/// <see cref="IInterruptWindow"/>, shared by the code that opens it and the Ctrl+C signal that asks it whether to intercept a press.
/// </summary>
public sealed class InterruptWindow : IInterruptWindow
{
    private int _pressCount;

    /// <summary>Whether a window is open now.</summary>
    public bool IsOpen => false;

    public IDisposable Open() => new NoHandle();

    /// <summary>Whether this press of Ctrl+C is intercepted (turned into a cancellation, the process kept running).</summary>
    internal bool TryIntercept() => Interlocked.Increment(ref _pressCount) == 1;

    private sealed class NoHandle : IDisposable
    {
        public void Dispose()
        {
        }
    }
}
