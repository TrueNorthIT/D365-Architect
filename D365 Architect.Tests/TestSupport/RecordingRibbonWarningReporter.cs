using D365Architect.Services.Conversion;

namespace D365Architect.Tests.TestSupport;

/// <summary>An <see cref="IRibbonWarningReporter"/> that keeps every warning, in order, for the test to check.</summary>
internal sealed class RecordingRibbonWarningReporter : IRibbonWarningReporter
{
    public List<string> Warnings { get; } = [];

    public void Warn(string message) => Warnings.Add(message);
}
