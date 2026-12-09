using D365Architect.Infrastructure;

namespace D365Architect.Tests.TestSupport;

/// <summary>An <see cref="IInterruptSignal"/> a test raises itself, standing for the user pressing Ctrl+C (which can't be sent to a test).</summary>
internal sealed class ManualInterruptSignal : IInterruptSignal
{
    public event EventHandler? Interrupted;

    /// <summary>Raises <see cref="Interrupted"/> on the calling thread, as the first Ctrl+C would.</summary>
    public void Raise() => Interrupted?.Invoke(this, EventArgs.Empty);

    /// <summary>Whether anything still listens for <see cref="Interrupted"/>: false once every listener has unsubscribed.</summary>
    public bool HasListeners => Interrupted is not null;
}
