using D365Architect.Commands;
using D365Architect.Infrastructure;
using D365Architect.Services.Authentication;
using D365Architect.Services.Conversion;
using D365Architect.Services.Dataverse;
using Microsoft.Extensions.DependencyInjection;
using Spectre.Console.Cli;

namespace D365Architect.Tests.TestSupport;

/// <summary>
/// Runs the real command tree (<see cref="CommandAppConfiguration"/>) for <c>ribbon list|export|import|regenerate-metadata</c>, <c>solution export|import</c>
/// and <c>schema export</c> the way <c>Program.cs</c> wires them, with only Dataverse (<see cref="Client"/>), sign-in and, optionally, the
/// ribbon gateway faked. Without <see cref="Gateway"/> the real <see cref="RibbonSolutionGateway"/> runs over <see cref="Client"/>.
/// Arguments are the command line as typed. The app runs through <see cref="CommandLineHost"/>, as in <c>Program.cs</c>, given a
/// <see cref="ManualInterruptSignal"/> for Ctrl+C. Exceptions propagate, so a command that throws fails the test with that exception,
/// except a cancellation after an interrupt, which <see cref="CommandLineHost"/> ends with exit code 1, as for the real app.
/// The ribbon services are registered by interface and class name only, so the host doesn't fix their constructors: if a command gains a
/// dependency, register it here as <c>Program.cs</c> does.
/// </summary>
internal sealed class RibbonCliHost
{
    public FakeDataverseClient Client { get; init; } = new();

    /// <summary>When set, registered as <see cref="IRibbonSolutionGateway"/> in place of the real one.</summary>
    public IRibbonSolutionGateway? Gateway { get; init; }

    /// <summary>When set, registered as <see cref="ISolutionExportService"/> (what <c>solution export</c> asks).</summary>
    public ISolutionExportService? SolutionExport { get; init; }

    public ServiceProvider BuildServices() => Register(new ServiceCollection()).BuildServiceProvider();

    private ServiceCollection Register(ServiceCollection services)
    {
        var client = Client;
        services.AddSingleton<IAuthenticationService>(new FakeAuthenticationService());
        services.AddSingleton<IDataverseClient>(client);
        services.AddSingleton<ImportRunner>();
        services.AddSingleton<ISecurityExportService, SecurityExportService>();
        services.AddSingleton<ISecurityImportService, SecurityImportService>();

        // What `solution import` needs to be built (as Program.cs registers them).
        services.AddSingleton<ITableCreateService>(new TableCreateService(client));
        services.AddSingleton<ITableImportService>(new TableImportService(client, new EntityJsonDefinitionReader(), new AttributeOptionSetFetcher(client)));
        services.AddSingleton<IViewImportService>(new ViewImportService(client));
        services.AddSingleton<IFormImportService>(new FormImportService(client, new FormJsonDefinitionReader()));
        services.AddSingleton<IGlobalChoiceImportService>(new GlobalChoiceImportService(client));

        // The ribbon pieces.
        services.AddSingleton<IRibbonDiffMerger, RibbonDiffMerger>();
        services.AddSingleton<IRibbonDiffReader, RibbonDiffReader>();
        services.AddSingleton<IRibbonWarningReporter, D365Architect.Commands.Ribbon.ConsoleRibbonWarningReporter>();
        if (Gateway is not null)
        {
            services.AddSingleton(Gateway);
        }
        else
        {
            services.AddSingleton<IRibbonSolutionGateway, RibbonSolutionGateway>();
        }

        services.AddSingleton<IRibbonImportService, RibbonImportService>();
        services.AddSingleton<IRibbonExportService, RibbonExportService>();

        if (SolutionExport is not null)
        {
            services.AddSingleton(SolutionExport);
        }

        return (ServiceCollection)services;
    }

    public Task<int> RunAsync(ConsoleHarness console, params string[] args) => RunAsync(console, new ManualInterruptSignal(), args);

    /// <summary>
    /// As <see cref="RunAsync(ConsoleHarness, string[])"/>, with <paramref name="cancellationToken"/> standing for Ctrl+C: cancelling it raises the interrupt
    /// <see cref="CommandLineHost"/> listens for, which cancels the token the command tree is given.
    /// </summary>
    public async Task<int> RunAsync(ConsoleHarness console, CancellationToken cancellationToken, params string[] args)
    {
        var interrupt = new ManualInterruptSignal();
        using var registration = cancellationToken.Register(interrupt.Raise);
        return await RunAsync(console, interrupt, args);
    }

    /// <summary>As <see cref="RunAsync(ConsoleHarness, string[])"/>, with <paramref name="interrupt"/> as the Ctrl+C the app listens for: a test raises it to model the user pressing Ctrl+C.</summary>
    public Task<int> RunAsync(ConsoleHarness console, IInterruptSignal interrupt, params string[] args)
    {
        var app = new CommandApp(new TypeRegistrar(Register(new ServiceCollection())));
        app.Configure(config =>
        {
            config.ConfigureConsole(console.Console);
            config.PropagateExceptions();
            CommandAppConfiguration.Configure(config);
        });

        return CommandLineHost.RunAsync(app, args, interrupt);
    }
}
