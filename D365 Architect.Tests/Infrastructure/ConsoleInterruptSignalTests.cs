using D365Architect.Infrastructure;
using D365Architect.Tests.TestSupport;
using Xunit;

namespace D365Architect.Tests.Infrastructure;

/// <summary>
/// <see cref="ConsoleInterruptSignal"/>, what <c>Program.cs</c> listens to for Ctrl+C (<c>docs/ribbon-design.md</c>, "Rollback"): the first press keeps the
/// process running and asks the command to stop, so it can clean up; a second press is left to end the process at once. A real Ctrl+C can't be sent to a
/// test, so these call the press handler the console event calls.
/// </summary>
public sealed class ConsoleInterruptSignalTests
{
    /// <summary>Presses Ctrl+C once: whether the press keeps the process running (what the console event's <c>Cancel</c> is set to).</summary>
    private static bool PressOnce(ConsoleInterruptSignal signal)
    {
        bool? keepRunning = null;
        signal.HandlePress(answer => keepRunning = answer);
        return keepRunning ?? throw new InvalidOperationException("The press didn't say whether the process keeps running.");
    }

    [Fact]
    [Trait("Requirement", "REQ-18")]
    public void HandlePress_TheFirstPress_KeepsTheProcessRunningAndRaisesTheInterrupt()
    {
        using var signal = new ConsoleInterruptSignal();
        var interrupts = 0;
        signal.Interrupted += (_, _) => interrupts++;

        var keepRunning = PressOnce(signal);

        Expect.True(keepRunning, "REQ-18: the first Ctrl+C is cancelled, so the command can stop and clean up.");
        Expect.Equal(1, interrupts, "REQ-18: the first Ctrl+C asks the command to stop.");
    }

    [Fact]
    [Trait("Requirement", "REQ-18")]
    public void HandlePress_ASecondPress_IsLeftToEndTheProcessAndRaisesNothingMore()
    {
        using var signal = new ConsoleInterruptSignal();
        var interrupts = 0;
        signal.Interrupted += (_, _) => interrupts++;
        PressOnce(signal);

        var keepRunning = PressOnce(signal);

        Expect.True(!keepRunning, "REQ-18: a second Ctrl+C isn't cancelled, so it ends the process at once, without the clean-up.");
        Expect.Equal(1, interrupts, "REQ-18: the command was already asked to stop; the second press doesn't ask again.");
    }
}
