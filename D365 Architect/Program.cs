using System.Reflection;
using D365Architect.Commands;
using D365Architect.Commands.Auth;
using D365Architect.Commands.Choice;
using D365Architect.Commands.Environments;
using D365Architect.Commands.Form;
using D365Architect.Commands.Ribbon;
using D365Architect.Commands.Schema;
using D365Architect.Commands.Solution;
using D365Architect.Commands.Table;
using D365Architect.Commands.View;
using D365Architect.Infrastructure;
using D365Architect.Services;
using D365Architect.Services.Authentication;
using D365Architect.Services.Caching;
using D365Architect.Services.Conversion;
using D365Architect.Services.Dataverse;
using Microsoft.Extensions.DependencyInjection;
using Spectre.Console.Cli;

// 1. Register every service the app's commands can depend on. This is the
//    single place new dependencies get added — commands never construct
//    their own services or reach for a static/singleton instance.
var services = new ServiceCollection();
services.AddSingleton<IEnvironmentService, EnvironmentService>();
services.AddSingleton(AuthenticationOptions.FromEnvironment());
services.AddSingleton<NonInteractiveAuthenticator>();
services.AddSingleton<IAuthenticationService, MsalAuthenticationService>();
// No HttpClient-wide timeout: DataverseClient times each request out itself,
// so a $batch of table creates can be given longer than an ordinary request
// (see DataverseClient.RequestTimeout/TransactionTimeout).
services.AddHttpClient<IDataverseClient, DataverseClient>(client => client.Timeout = Timeout.InfiniteTimeSpan);

// Entity definition reader strategies: one per source format (XML for
// unpacked solution files, JSON for live Dataverse metadata). Each is
// wired directly into the one call site that needs it below, since that
// call site already knows its source format at compile time.
services.AddSingleton<EntityXmlDefinitionReader>();
services.AddSingleton<EntityJsonDefinitionReader>();

// Boolean/Picklist/MultiSelectPicklist/Status choice values need their own
// per-attribute request on top of the bulk entity read above — shared by
// table export and table import (see AttributeOptionSetFetcher's own doc
// comment).
services.AddSingleton<AttributeOptionSetFetcher>();

// Views and forms only ever need one strategy each — see ViewDefinition's
// doc comment for why the XML-vs-JSON split that entities need doesn't
// apply here.
services.AddSingleton<ViewJsonDefinitionReader>();
services.AddSingleton<FormJsonDefinitionReader>();

// Component-specific XML->YAML converters. Add one registration per
// component type (FormXml, SavedQuery, Ribbon, ...) as support grows;
// XmlToYamlConverterService picks whichever one recognises the file.
services.AddSingleton<IComponentXmlConverter, EntityXmlConverter>();
services.AddSingleton<IXmlToYamlConverterService, XmlToYamlConverterService>();

// Live export: pulls a table's metadata straight from Dataverse (JSON) and
// converts it with the same curated model/YAML output as the XML pipeline.
services.AddSingleton<ITableExportService, TableExportService>();
services.AddSingleton<IViewExportService, ViewExportService>();
services.AddSingleton<IFormExportService, FormExportService>();

// A global choice is its own top-level component, not scoped under a
// table — see IGlobalChoiceImportService's own doc comment for why its
// import can create one from scratch, unlike table/view/form import.
services.AddSingleton<IGlobalChoiceExportService, GlobalChoiceExportService>();
services.AddSingleton<IGlobalChoiceImportService, GlobalChoiceImportService>();

// A solution's security roles: a *.security.yml per table and a *.role.yml
// per role. Roles are found by name and never created - see
// ISecurityExportService/ISecurityImportService.
services.AddSingleton<ISecurityExportService, SecurityExportService>();
services.AddSingleton<ISecurityImportService, SecurityImportService>();

// A table's classic ribbon: a *.ribbon.yml per table. The XML logic (merge,
// read, validate) is pure; every Dataverse call goes through the gateway,
// which reads and writes the diff through a temporary solution - see
// docs/ribbon-design.md. A ribbon import holds the interrupt window open from
// its write to the end of its publish and read-back, so the first Ctrl+C in
// that window lets it clean up instead of ending the process (see step 4).
// The window is the Ctrl+C signal's own, registered by AddInterruptSignal.
using var interrupt = services.AddInterruptSignal(new ConsoleInterruptSignal(new InterruptWindow()));
services.AddSingleton<IRibbonDiffMerger, RibbonDiffMerger>();
services.AddSingleton<IRibbonDiffReader, RibbonDiffReader>();
services.AddSingleton<IRibbonWarningReporter, ConsoleRibbonWarningReporter>();
services.AddSingleton<IRibbonSolutionGateway, RibbonSolutionGateway>();
services.AddSingleton<IRibbonImportService, RibbonImportService>();
services.AddSingleton<IRibbonExportService, RibbonExportService>();

// `solution export` composes the export services above (discovering
// which tables a solution touches is the only piece none of them already
// do) rather than reading from Dataverse itself — see
// ISolutionExportService's own doc comment.
services.AddSingleton<ISolutionExportService, SolutionExportService>();

// What `solution export`/`solution import` last saw of each view and form,
// so an unedited, unchanged one can skip the full preview. Keyed on the
// informational version so a new build never trusts an older build's cache.
var toolVersion = typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
services.AddSingleton<IImportCache>(new ImportCache(ImportCache.DefaultDirectory(), toolVersion));

// `form build-xml` reads the form's current live FormXML (when it already
// exists) so it can patch onto it instead of building one from scratch —
// see FormXmlWriter's own doc comment.
services.AddSingleton<IFormXmlBuildService, FormXmlBuildService>();

// `form import` writes a rebuilt FormXML back into Dataverse. Deliberately
// its own independent service, not layered on IFormXmlBuildService — see
// IFormImportService's own doc comment for why build-xml is never an
// intermediary step on the way to importing something.
services.AddSingleton<IFormImportService, FormImportService>();

// `view import`/`table import` write back into Dataverse the same way —
// see each interface's own doc comment for exactly what's covered.
services.AddSingleton<IViewImportService, ViewImportService>();
services.AddSingleton<ITableImportService, TableImportService>();

// `table create` creates a missing table (primary name column only) — the
// one thing `table import` deliberately never does. See ITableCreateService.
services.AddSingleton<ITableCreateService, TableCreateService>();

// The preview -> diff -> confirm -> apply flow shared by `form import`/
// `table import`/`view import` (see ImportRunner's own doc comment) —
// injected into each command like every other service here, rather than
// shared via a base class they'd have to inherit from.
services.AddSingleton<ImportRunner>();

// 2. Hand that container to Spectre.Console.Cli via the TypeRegistrar/
//    TypeResolver adapter, so every command is itself resolved through DI
//    (constructor injection), rather than newed up directly.
var registrar = new TypeRegistrar(services);
var app = new CommandApp(registrar);

// 3. Wire up the top-level commands/branches. Each one owns its own
//    registration (name, description, sub-commands, examples) via its own
//    Configure(IConfigurator) method — this list is just the index of
//    what's plugged in (now in CommandAppConfiguration, so tests can drive
//    the same tree). Add a new command/branch by adding one line there.
app.Configure(CommandAppConfiguration.Configure);

// 4. Run it with a token that Ctrl+C cancels inside the interrupt window: the
//    first press there lets the command stop and clean up (a ribbon import
//    resets what it half-wrote), a second one ends the process at once.
//    Outside the window Ctrl+C ends the process. See CommandLineHost.
return await CommandLineHost.RunAsync(app, args, interrupt);
