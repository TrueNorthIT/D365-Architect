using D365Architect.Commands;
using Spectre.Console.Cli;

namespace D365Architect.Infrastructure;

/// <summary>
/// Runs the configured <see cref="CommandApp"/> with a cancellation token that an <see cref="IInterruptSignal"/>
/// (Ctrl+C, in <c>Program.cs</c>) cancels, so a command stops through its own cancellation handling rather than the
/// process being killed mid-write. The signal is raised only for a press the <see cref="InterruptWindow"/> intercepts
/// (the first one while a ribbon import writes, publishes and reads back); any other Ctrl+C ends the process. A run that such a
/// press cancelled and that didn't succeed ends with a red "Cancelled." line and exit code 1, the code every failed command
/// returns, in place of Spectre.Console.Cli's own answer to a cancelled token (a silent 130, or with <c>PropagateExceptions</c>,
/// the tests' hosts, the <see cref="OperationCanceledException"/> itself). Every other run ends exactly as
/// <see cref="CommandApp.RunAsync(IEnumerable{string}, CancellationToken)"/> alone ends it: the app's configuration isn't
/// changed, so an <see cref="OperationCanceledException"/> that escapes a command without an intercepted press still exits with 130.
/// </summary>
public static class CommandLineHost
{
    /// <summary>The exit code of a run an intercepted interrupt ended: 1, as for any other command that didn't finish.</summary>
    public const int CancelledExitCode = 1;

    public static async Task<int> RunAsync(CommandApp app, string[] args, IInterruptSignal interrupt)
    {
        using var cancellation = new CancellationTokenSource();

        void OnInterrupted(object? sender, EventArgs eventArgs)
        {
            if (cancellation.IsCancellationRequested)
            {
                return;
            }

            ErrorConsole.Warn($"Cancelling: the step in progress stops and cleans up first. Press Ctrl+C again to end at once without that clean-up.");
            cancellation.Cancel();
        }

        interrupt.Interrupted += OnInterrupted;
        try
        {
            int exitCode;
            try
            {
                exitCode = await app.RunAsync(args, cancellation.Token);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                exitCode = CancelledExitCode;
            }

            if (!cancellation.IsCancellationRequested || exitCode == 0)
            {
                return exitCode;
            }

            ErrorConsole.Print($"Cancelled.");
            return CancelledExitCode;
        }
        finally
        {
            interrupt.Interrupted -= OnInterrupted;
        }
    }
}
