using D365Architect.Services.Conversion;

namespace D365Architect.Commands.Ribbon;

/// <summary><see cref="IRibbonWarningReporter"/> on the console, in yellow, as the ribbon commands' other warnings are.</summary>
internal sealed class ConsoleRibbonWarningReporter : IRibbonWarningReporter
{
    public void Warn(string message) => ErrorConsole.Warn($"Warning: {message}");
}
