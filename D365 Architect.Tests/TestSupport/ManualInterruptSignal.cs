using D365Architect.Infrastructure;

namespace D365Architect.Tests.TestSupport;

/// <summary>
/// An <see cref="IInterruptSignal"/> a test raises itself, standing for the user pressing Ctrl+C (which can't be sent to a test). A press is
/// decided as <see cref="ConsoleInterruptSignal"/> decides it, by <see cref="Window"/>: one the window intercepts raises <see cref="Interrupted"/>;
/// any other is counted in <see cref="PressesThatEndTheProcess"/>, because in the real app it ends the process.
/// </summary>
internal sealed class ManualInterruptSignal : IInterruptSignal
{
    public event EventHandler? Interrupted;

    /// <summary>The interrupt window of the app under test: wire the signal in with <see cref="InterruptWiring.AddInterruptSignal{TSignal}"/> to make it the app's <see cref="IInterruptWindow"/>.</summary>
    public InterruptWindow Window { get; } = new();

    IInterruptWindow IInterruptSignal.Window => Window;

    /// <summary>The presses the window intercepted.</summary>
    public int InterceptedPresses { get; private set; }

    /// <summary>The presses the window left alone, each of which would have ended the real process.</summary>
    public int PressesThatEndTheProcess { get; private set; }

    /// <summary>Presses Ctrl+C on the calling thread.</summary>
    public void Raise()
    {
        if (!Window.TryIntercept())
        {
            PressesThatEndTheProcess++;
            return;
        }

        InterceptedPresses++;
        Interrupted?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Whether anything still listens for <see cref="Interrupted"/>: false once every listener has unsubscribed.</summary>
    public bool HasListeners => Interrupted is not null;
}
