using Microsoft.Extensions.DependencyInjection;

namespace D365Architect.Infrastructure;

/// <summary>
/// Wires an <see cref="IInterruptSignal"/> into the app's services: its <see cref="IInterruptSignal.Window"/> becomes the app's
/// <see cref="IInterruptWindow"/>, so the window a ribbon import opens is the one the signal consults when Ctrl+C is pressed.
/// <c>Program.cs</c> and the tests' hosts both wire their signal through it, so the two can't be given different windows.
/// </summary>
public static class InterruptWiring
{
    /// <summary>Registers <paramref name="signal"/>'s window as the app's <see cref="IInterruptWindow"/> and returns <paramref name="signal"/>, for <see cref="CommandLineHost.RunAsync"/>.</summary>
    public static TSignal AddInterruptSignal<TSignal>(this IServiceCollection services, TSignal signal)
        where TSignal : IInterruptSignal
    {
        services.AddSingleton<IInterruptWindow>(signal.Window);
        return signal;
    }
}
