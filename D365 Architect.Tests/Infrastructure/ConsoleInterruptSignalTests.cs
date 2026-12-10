using D365Architect.Infrastructure;
using D365Architect.Tests.TestSupport;
using Xunit;

namespace D365Architect.Tests.Infrastructure;

/// <summary>
/// <see cref="ConsoleInterruptSignal"/>, what <c>Program.cs</c> listens to for Ctrl+C (<c>docs/ribbon-design.md</c>, "Rollback"). Only the first press made
/// while an <see cref="InterruptWindow"/> is open (a ribbon import's write, rollback, publish and read-back) is intercepted: it keeps the process running and asks
/// the command to stop, so it can clean up. Every other press, a second one or any press outside the window (a prompt, a preview, any other command), is
/// left to end the process at once. A real Ctrl+C can't be sent to a test, so these call the press handler the console event calls; it returns whether the
/// press was intercepted, which is when the event's <c>Cancel</c> is set to true (otherwise it is left alone).
/// </summary>
public sealed class ConsoleInterruptSignalTests
{
    // Outside the window Ctrl+C ends the process, as for any command on develop: the press is not intercepted and the command is not asked to stop.
    // Code path: ConsoleInterruptSignal.HandlePress -> InterruptWindow.TryIntercept (no window open).
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public void HandlePress_OutsideAnInterruptWindow_IsNotInterceptedAndRaisesNothing()
    {
        var window = new InterruptWindow();
        using var signal = new ConsoleInterruptSignal(window);
        var interrupts = 0;
        signal.Interrupted += (_, _) => interrupts++;

        var intercepted = signal.HandlePress();

        Expect.True(!intercepted, "REQ-18: outside the interrupt window Ctrl+C isn't cancelled, so it ends the process.");
        Expect.Equal(0, interrupts, "REQ-18: outside the window the command isn't asked to stop: the process ends.");
    }

    [Fact]
    [Trait("Requirement", "REQ-18")]
    public void HandlePress_TheFirstPressInsideAnInterruptWindow_IsInterceptedAndRaisesTheInterrupt()
    {
        var window = new InterruptWindow();
        using var signal = new ConsoleInterruptSignal(window);
        var interrupts = 0;
        signal.Interrupted += (_, _) => interrupts++;
        using var open = window.Open();

        var intercepted = signal.HandlePress();

        Expect.True(intercepted, "REQ-18: the first Ctrl+C in the window is cancelled, so the command can stop and clean up.");
        Expect.Equal(1, interrupts, "REQ-18: the first Ctrl+C in the window asks the command to stop.");
    }

    [Fact]
    [Trait("Requirement", "REQ-18")]
    public void HandlePress_ASecondPressInsideTheWindow_IsLeftToEndTheProcessAndRaisesNothingMore()
    {
        var window = new InterruptWindow();
        using var signal = new ConsoleInterruptSignal(window);
        var interrupts = 0;
        signal.Interrupted += (_, _) => interrupts++;
        using var open = window.Open();
        signal.HandlePress();

        var intercepted = signal.HandlePress();

        Expect.True(!intercepted, "REQ-18: a second Ctrl+C isn't cancelled, so it ends the process at once, without the clean-up.");
        Expect.Equal(1, interrupts, "REQ-18: the command was already asked to stop; the second press doesn't ask again.");
    }

    // Once the window is left (the write, rollback or publish has finished), Ctrl+C ends the process again.
    // Code path: the handle InterruptWindow.Open returned, disposed -> InterruptWindow.TryIntercept.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public void HandlePress_AfterTheWindowIsLeft_IsNotInterceptedAndRaisesNothing()
    {
        var window = new InterruptWindow();
        using var signal = new ConsoleInterruptSignal(window);
        var interrupts = 0;
        signal.Interrupted += (_, _) => interrupts++;
        window.Open().Dispose();

        var intercepted = signal.HandlePress();

        Expect.True(!intercepted, "REQ-18: once the window is left, Ctrl+C ends the process again.");
        Expect.Equal(0, interrupts, "REQ-18: and the command isn't asked to stop.");
    }
}
