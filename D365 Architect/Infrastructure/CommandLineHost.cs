using D365Architect.Commands;
using Spectre.Console.Cli;

namespace D365Architect.Infrastructure;

/// <summary>
/// Runs the configured <see cref="CommandApp"/> with a cancellation token that an <see cref="IInterruptSignal"/>
/// (Ctrl+C, in <c>Program.cs</c>) cancels, so a command stops through its own cancellation handling rather than the
/// process being killed mid-write. The signal is raised only for a press the <see cref="InterruptWindow"/> intercepts
/// (the first one during a ribbon import's write, rollback, publish or read-back); any other Ctrl+C ends the process. A command cancelled this way ends with a red "Cancelled" line and exit code 1, the
/// code every failed command returns: Spectre.Console.Cli's own answer to a cancelled token is a silent 130, and with
/// <c>PropagateExceptions</c> (the tests' hosts) the <see cref="OperationCanceledException"/> itself, so both are
/// turned into that ending here.
/// </summary>
public static class CommandLineHost
{
    /// <summary>The exit code of a command ended by an interrupt: 1, as for any other command that didn't finish.</summary>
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

        app.Configure(config => config.CancellationExitCode(CancelledExitCode));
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

            if (cancellation.IsCancellationRequested && exitCode != 0)
            {
                ErrorConsole.Print($"Cancelled.");
            }

            return exitCode;
        }
        finally
        {
            interrupt.Interrupted -= OnInterrupted;
        }
    }
}
