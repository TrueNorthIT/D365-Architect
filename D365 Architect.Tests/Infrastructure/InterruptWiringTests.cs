using D365Architect.Infrastructure;
using D365Architect.Tests.TestSupport;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace D365Architect.Tests.Infrastructure;

/// <summary>
/// <see cref="InterruptWiring"/>, through which <c>Program.cs</c> wires its Ctrl+C signal into the app (<c>docs/ribbon-design.md</c>, "Rollback"): the window the app
/// registers as <see cref="IInterruptWindow"/>, the one a ribbon import opens, must be the one the signal consults, or no press would ever be intercepted.
/// </summary>
public sealed class InterruptWiringTests
{
    // Code path: InterruptWiring.AddInterruptSignal -> services.AddSingleton<IInterruptWindow>(signal.Window); ConsoleInterruptSignal.HandlePress -> InterruptWindow.TryIntercept.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public void AddInterruptSignal_RegistersTheWindowTheConsoleSignalConsults()
    {
        var services = new ServiceCollection();
        using var signal = services.AddInterruptSignal(new ConsoleInterruptSignal(new InterruptWindow()));
        using var provider = services.BuildServiceProvider();

        using var open = provider.GetRequiredService<IInterruptWindow>().Open();

        Expect.True(signal.HandlePress(), "REQ-18: a press while the app's registered window is open is intercepted, so the window the import opens is the one the signal consults.");
    }
}
