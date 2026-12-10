using D365Architect.Tests.TestSupport;
using Xunit;

namespace D365Architect.Tests.Commands.Ribbon;

/// <summary>
/// <c>ribbon regenerate-metadata</c> through the real command tree (<see cref="RibbonCliHost"/>) with Dataverse faked (<see cref="FakeDataverseClient"/>):
/// it says the regeneration affects the whole environment, asks for confirmation unless <c>--yes</c>, makes one call, and reports that the regeneration
/// has started. In the "Console" collection because it swaps <c>AnsiConsole.Console</c>.
/// </summary>
[Collection(ConsoleCollection.Name)]
[Trait("Feature", "ribbons")]
public sealed class RegenerateRibbonMetadataCommandTests
{
    private const string WholeEnvironmentLine = "This regenerates the ribbon metadata of every table in https://test.crm.dynamics.com/ and runs in the background for several minutes.";
    private const string StartedLine = "Regeneration has started. It runs in the background for several minutes; then clear the browser's site data for the environment and reload the form.";

    // Code path: RegenerateRibbonMetadataCommand -> IDataverseClient.RegenerateRibbonMetadataAsync, no prompt with --yes.
    [Fact]
    public async Task RegenerateMetadata_WithYes_CallsDataverseOnceAndSaysTheRegenerationHasStarted()
    {
        using var console = new ConsoleHarness();
        var host = new RibbonCliHost();

        var exitCode = await host.RunAsync(console, "ribbon", "regenerate-metadata", "--yes");

        Expect.Equal(0, exitCode, $"the command should succeed. Output: <{console.Output}>");
        Expect.Equal(1, host.Client.RegenerateRibbonMetadataCalls, "the regeneration is started once.");
        Expect.Contains(WholeEnvironmentLine, console.Output, "the command says it affects the whole environment and runs for several minutes.");
        Expect.Contains(StartedLine, console.Output, "the command says the regeneration has started and what to do next.");
    }

    [Fact]
    public async Task RegenerateMetadata_ConfirmedAtThePrompt_CallsDataverseOnce()
    {
        using var console = new ConsoleHarness("y");
        var host = new RibbonCliHost();

        var exitCode = await host.RunAsync(console, "ribbon", "regenerate-metadata");

        Expect.Equal(0, exitCode, $"the command should succeed. Output: <{console.Output}>");
        Expect.Equal(1, host.Client.RegenerateRibbonMetadataCalls, "a 'y' at the prompt starts the regeneration.");
        Expect.Contains("Regenerate the ribbon metadata now?", console.Output, "without --yes the command asks first.");
        Expect.Contains(StartedLine, console.Output, "the command says the regeneration has started.");
    }

    [Fact]
    public async Task RegenerateMetadata_DeclinedAtThePrompt_CallsNothing()
    {
        using var console = new ConsoleHarness("n");
        var host = new RibbonCliHost();

        var exitCode = await host.RunAsync(console, "ribbon", "regenerate-metadata");

        Expect.Equal(0, exitCode, $"declining is not a failure. Output: <{console.Output}>");
        Expect.Equal(0, host.Client.RegenerateRibbonMetadataCalls, "declining the prompt starts nothing.");
        Expect.Contains("Aborted.", console.Output, "the command says nothing was done.");
        Expect.True(!console.Output.Contains(StartedLine, StringComparison.Ordinal), $"nothing started, so no started line. Output: <{console.Output}>");
    }

    [Fact]
    public async Task RegenerateMetadata_ADataverseError_ExitsNonZeroAndShowsTheError()
    {
        using var console = new ConsoleHarness();
        var host = new RibbonCliHost();
        host.Client.RegenerateRibbonMetadataFailure = new HttpRequestException("Dataverse request failed (403 Forbidden): missing prvPublishCustomization privilege.");

        var exitCode = await host.RunAsync(console, "ribbon", "regenerate-metadata", "--yes");

        Expect.True(exitCode != 0, $"a Dataverse error is a failure. Output: <{console.Output}>");
        Expect.Contains("Couldn't start ribbon metadata regeneration", console.Output, "the command says what failed.");
        Expect.Contains("missing prvPublishCustomization privilege", console.Output, "Dataverse's message reaches the user.");
        Expect.True(!console.Output.Contains(StartedLine, StringComparison.Ordinal), $"nothing started, so no started line. Output: <{console.Output}>");
    }
}
