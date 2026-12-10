using D365Architect.Infrastructure;
using D365Architect.Tests.TestSupport;
using Microsoft.Extensions.DependencyInjection;
using Spectre.Console.Cli;
using Xunit;

namespace D365Architect.Tests.Infrastructure;

/// <summary>
/// <see cref="CommandLineHost"/>, the way <c>Program.cs</c> runs the app: an interrupt (Ctrl+C) cancels the token every command is given, and a command that ends
/// because of it ends with the red "Cancelled" line and exit code 1 (<c>docs/ribbon-design.md</c>, "Rollback"). The ribbon import tests drive it through
/// <see cref="RibbonCliHost"/>, which propagates exceptions as tests need; these run it without <c>PropagateExceptions</c>, as the real app does.
/// In the "Console" collection because it swaps <c>AnsiConsole.Console</c>.
/// </summary>
[Collection(ConsoleCollection.Name)]
public sealed class CommandLineHostTests
{
    /// <summary>A command that opens the interrupt window, raises the interrupt it is given and then waits until its token is cancelled.</summary>
    internal sealed class InterruptedCommand(ManualInterruptSignal interrupt) : AsyncCommand
    {
        protected override async Task<int> ExecuteAsync(CommandContext context, CancellationToken cancellationToken)
        {
            using var window = interrupt.Window.Open();
            interrupt.Raise();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }
    }

    /// <summary>A command that raises the interrupt without opening the interrupt window, then exits with 0 when its token is still not cancelled (2 when it is).</summary>
    internal sealed class InterruptedOutsideTheWindowCommand(ManualInterruptSignal interrupt) : AsyncCommand
    {
        public const int TokenCancelledExitCode = 2;

        protected override Task<int> ExecuteAsync(CommandContext context, CancellationToken cancellationToken)
        {
            interrupt.Raise();
            return Task.FromResult(cancellationToken.IsCancellationRequested ? TokenCancelledExitCode : 0);
        }
    }

    /// <summary>A command that throws <see cref="OperationCanceledException"/> with no interrupt, as any command can (a timeout's cancellation, say).</summary>
    internal sealed class ThrowsCancellationCommand : AsyncCommand
    {
        protected override Task<int> ExecuteAsync(CommandContext context, CancellationToken cancellationToken) => throw new OperationCanceledException();
    }

    /// <summary>A command that does nothing and succeeds.</summary>
    internal sealed class QuietCommand : AsyncCommand
    {
        protected override Task<int> ExecuteAsync(CommandContext context, CancellationToken cancellationToken) => Task.FromResult(0);
    }

    /// <summary>An app configured as <c>Program.cs</c> configures it (no <c>PropagateExceptions</c>), with the two commands above and the console harness's console.</summary>
    private static CommandApp ProductionLikeApp(ConsoleHarness console, ManualInterruptSignal interrupt)
    {
        var services = new ServiceCollection();
        services.AddSingleton(interrupt);
        var app = new CommandApp(new TypeRegistrar(services));
        app.Configure(config =>
        {
            config.ConfigureConsole(console.Console);
            config.AddCommand<InterruptedCommand>("interrupted");
            config.AddCommand<InterruptedOutsideTheWindowCommand>("interrupted-outside-the-window");
            config.AddCommand<ThrowsCancellationCommand>("throws-cancellation");
            config.AddCommand<QuietCommand>("quiet");
        });
        return app;
    }

    // REQ-18: without PropagateExceptions, Spectre.Console.Cli answers a cancelled token with its own exit code (130) and says nothing. When an intercepted Ctrl+C
    // cancelled the run, CommandLineHost returns 1, the code of any command that didn't finish, in its place and prints the "Cancelled." line.
    // Code path: CommandLineHost.RunAsync (its own token cancelled and a non-zero exit code -> CancelledExitCode).
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task RunAsync_ACommandEndedByAnInterrupt_EndsCancelledWithExitCode1WithoutPropagateExceptions()
    {
        using var console = new ConsoleHarness();
        var interrupt = new ManualInterruptSignal();

        var exitCode = await CommandLineHost.RunAsync(ProductionLikeApp(console, interrupt), ["interrupted"], interrupt);

        Expect.Equal(CommandLineHost.CancelledExitCode, exitCode, $"REQ-18: a command ended by Ctrl+C exits with code 1. Output: <{console.Output}>");
        Expect.Contains("Cancelled", console.Output, $"REQ-18: and says it was cancelled. Output: <{console.Output}>");
    }

    // REQ-18: outside the interrupt window Ctrl+C is not intercepted (in the real app it ends the process, as on develop), so the host doesn't cancel the command's
    // token or print the "Cancelling" line: the command carries on as if nothing happened until the process ends.
    // Code path: ManualInterruptSignal.Raise -> InterruptWindow.TryIntercept (no window open), so CommandLineHost's handler is never called.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task RunAsync_AnInterruptOutsideTheInterruptWindow_IsNotInterceptedAndLeavesTheCommandsTokenUncancelled()
    {
        using var console = new ConsoleHarness();
        var interrupt = new ManualInterruptSignal();

        var exitCode = await CommandLineHost.RunAsync(ProductionLikeApp(console, interrupt), ["interrupted-outside-the-window"], interrupt);

        Expect.Equal(1, interrupt.PressesThatEndTheProcess, "REQ-18: Ctrl+C outside the window is left to end the process.");
        Expect.Equal(0, interrupt.InterceptedPresses, "REQ-18: it is not intercepted.");
        Expect.Equal(0, exitCode, $"REQ-18: the command's token is not cancelled. Output: <{console.Output}>");
        Expect.True(!console.Output.Contains("Cancel", StringComparison.Ordinal), $"REQ-18: nothing says the command is being cancelled. Output: <{console.Output}>");
    }

    // Every command keeps develop's exit codes unless an intercepted Ctrl+C ended it: an OperationCanceledException that escapes a command with no interrupt ends
    // the run with Spectre.Console.Cli's own exit code for it (130), exactly what app.RunAsync alone returns, and nothing says "Cancelled".
    // Code path: CommandLineHost.RunAsync (no change to the app's configuration; exit code 1 only when its own token was cancelled).
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public async Task RunAsync_ACancellationWithoutAnInterrupt_EndsWithTheExitCodeTheAppItselfReturns()
    {
        using var console = new ConsoleHarness();
        var interrupt = new ManualInterruptSignal();

        var plainExitCode = await ProductionLikeApp(console, interrupt).RunAsync(["throws-cancellation"]);
        var hostedExitCode = await CommandLineHost.RunAsync(ProductionLikeApp(console, interrupt), ["throws-cancellation"], interrupt);

        Expect.Equal(130, plainExitCode, $"Spectre.Console.Cli's own exit code for a cancellation. Output: <{console.Output}>");
        Expect.Equal(plainExitCode, hostedExitCode, $"REQ-18: without an intercepted Ctrl+C the host returns what the app itself returns. Output: <{console.Output}>");
        Expect.True(!console.Output.Contains("Cancelled", StringComparison.Ordinal), $"REQ-18: and doesn't say the command was cancelled. Output: <{console.Output}>");
    }

    // The host stops listening for the interrupt once the app has run, so a later Ctrl+C (or a second run in the same process) isn't handled by a finished run.
    // Code path: CommandLineHost.RunAsync (finally: interrupt.Interrupted -= ...).
    [Fact]
    public async Task RunAsync_StopsListeningForTheInterruptOnceTheAppHasRun()
    {
        using var console = new ConsoleHarness();
        var interrupt = new ManualInterruptSignal();

        var exitCode = await CommandLineHost.RunAsync(ProductionLikeApp(console, interrupt), ["quiet"], interrupt);

        Expect.Equal(0, exitCode, $"The command succeeds. Output: <{console.Output}>");
        Expect.True(!interrupt.HasListeners, "The host unsubscribes from the interrupt when the run ends.");
    }
}
