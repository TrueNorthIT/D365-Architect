using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using D365Architect.Services.Conversion;
using D365Architect.Services.Conversion.Models;
using D365Architect.Services.Dataverse;
using Xunit;

namespace D365Architect.Tests.TestSupport;

/// <summary>
/// Shared inputs and helpers for the ribbon tests (<c>docs/ribbon-design.md</c>). The XML fixtures under
/// <c>Fixtures/Ribbon</c> are trimmed, renamed copies (the fictional table <c>tn_example</c>, publisher prefix <c>tn</c>) of what a
/// live Dataverse returned during the 2026-12-07 spike: the effective ribbons from <c>RetrieveEntityRibbon</c>, the table's own
/// <c>RibbonDiffXml</c> as exported, and the import job data for a success, a failure entry and a silently ignored schema-invalid diff.
/// </summary>
internal static class RibbonFixtures
{
    public const string Table = "tn_example";
    public const string SchemaName = "tn_Example";
    public const string MainTab = "Mscrm.Form.tn_example.MainTab";
    public const string SaveGroup = "Mscrm.Form.tn_example.MainTab.Save";
    public const string SaveControlsLocation = "Mscrm.Form.tn_example.MainTab.Save.Controls._children";
    public const string Save = "Mscrm.Form.tn_example.Save";
    public const string SaveAndClose = "Mscrm.Form.tn_example.SaveAndClose";
    public const string Assign = "Mscrm.Form.tn_example.Assign";
    public const string Deactivate = "Mscrm.Form.tn_example.Deactivate";
    public const string Delete = "Mscrm.Form.tn_example.Delete";
    public static readonly Uri EnvironmentUrl = new("https://test.crm.dynamics.com");

    // ---- Fixture files ----

    public static string FixturePath(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", "Ribbon", name);

    public static string Text(string name) => File.ReadAllText(FixturePath(name));

    public static XElement Xml(string name) => XElement.Parse(Text(name));

    /// <summary>The effective ribbon <c>RetrieveEntityRibbon</c> returns, as the fixture for that location (form: with or without the live diff of <c>live_diff_full.xml</c> applied).</summary>
    public static string EffectiveFileName(string location, bool liveDiffApplied = false) => location switch
    {
        RibbonLocations.Form => liveDiffApplied ? "effective_form_with_live_diff.xml" : "effective_form.xml",
        RibbonLocations.HomeGrid => "effective_homegrid.xml",
        RibbonLocations.SubGrid => "effective_subgrid.xml",
        _ => throw new ArgumentOutOfRangeException(nameof(location), location, "Expected form, homeGrid or subGrid."),
    };

    public static EffectiveRibbon Effective(string location = RibbonLocations.Form, bool liveDiffApplied = false) =>
        EffectiveRibbonParser.Parse(Text(EffectiveFileName(location, liveDiffApplied)), location);

    /// <summary>The effective ribbons for every ribbon the YAML names (what <see cref="RibbonMergeInput.EffectiveRibbons"/> carries).</summary>
    public static IReadOnlyDictionary<string, EffectiveRibbon> EffectivesFor(RibbonDefinition yaml, bool liveDiffApplied = false) =>
        (yaml.Ribbons ?? []).Select(ribbon => ribbon.Ribbon).Where(RibbonLocations.Names.Contains).Distinct().ToDictionary(location => location, location => Effective(location, liveDiffApplied));

    /// <summary>The compressed <c>CompressedEntityXml</c> a <c>RetrieveEntityRibbon</c> call returns for the fixture: a ZIP with the part <c>RibbonXml.xml</c>.</summary>
    public static byte[] CompressedRibbon(string location, bool liveDiffApplied = false, string partName = "RibbonXml.xml") =>
        Zip((partName, Text(EffectiveFileName(location, liveDiffApplied))), ("[Content_Types].xml", """<?xml version="1.0" encoding="utf-8"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="xml" ContentType="application/octet-stream" /></Types>"""));

    /// <summary>The <see cref="IDataverseClient.RetrieveEntityRibbonAsync"/> answer for the fixtures: the filter picks the ribbon ("All" is not used).</summary>
    public static Func<string, string, byte[]> RetrieveFromFixtures(bool liveDiffApplied = false) => (_, filter) => CompressedRibbon(filter switch
    {
        "Form" => RibbonLocations.Form,
        "HomepageGrid" => RibbonLocations.HomeGrid,
        "SubGrid" => RibbonLocations.SubGrid,
        _ => throw new NotSupportedException($"The fixtures have no ribbon for filter '{filter}'."),
    }, liveDiffApplied);

    // ---- Diffs ----

    /// <summary>The empty diff, written out here rather than taken from <see cref="RibbonSolutionPackage.EmptyDiff"/>, so tests of other pieces don't depend on it.</summary>
    public static XElement EmptyDiff() => XElement.Parse("""<RibbonDiffXml><CustomActions /><Templates><RibbonTemplates Id="Mscrm.Templates"></RibbonTemplates></Templates><CommandDefinitions /><RuleDefinitions><TabDisplayRules /><DisplayRules /><EnableRules /></RuleDefinitions><LocLabels /></RibbonDiffXml>""");

    /// <summary>The live diff of the fixture table that already carries the spike's changes: a custom button, group, flyout, split button and tab, hides, moves, an override and labels.</summary>
    public static XElement LiveDiffFull() => Xml("live_diff_full.xml");

    /// <summary>A small live diff: one custom button on the form and one on the home grid, a hide and a relabelled Assign.</summary>
    public static XElement LiveDiffBasic() => Xml("live_diff_basic.xml");

    /// <summary>A diff in the shape Ribbon Workbench leaves: a button, its command and a rule, none of which this tool wrote.</summary>
    public static XElement WorkbenchDiff() => XElement.Parse("""
        <RibbonDiffXml>
          <CustomActions>
            <CustomAction Id="rw.tn_example.Legacy.CustomAction" Location="Mscrm.Form.tn_example.MainTab.Save.Controls._children" Sequence="55">
              <CommandUIDefinition>
                <Button Id="rw.tn_example.Legacy" Command="rw.tn_example.Legacy.Command" Sequence="55" LabelText="Legacy" ToolTipTitle="Legacy" ToolTipDescription="Legacy" TemplateAlias="o2" />
              </CommandUIDefinition>
            </CustomAction>
          </CustomActions>
          <Templates><RibbonTemplates Id="Mscrm.Templates"></RibbonTemplates></Templates>
          <CommandDefinitions>
            <CommandDefinition Id="rw.tn_example.Legacy.Command">
              <EnableRules><EnableRule Id="rw.tn_example.Legacy.EnableRule" /></EnableRules>
              <DisplayRules />
              <Actions><JavaScriptFunction FunctionName="Legacy.run" Library="$webresource:rw_/legacy.js"><CrmParameter Value="PrimaryControl" /></JavaScriptFunction></Actions>
            </CommandDefinition>
          </CommandDefinitions>
          <RuleDefinitions>
            <TabDisplayRules />
            <DisplayRules />
            <EnableRules><EnableRule Id="rw.tn_example.Legacy.EnableRule"><FormStateRule State="Existing" /></EnableRule></EnableRules>
          </RuleDefinitions>
          <LocLabels />
        </RibbonDiffXml>
        """);

    /// <summary>Applies the diff to an effective ribbon the way the platform would on the next <c>RetrieveEntityRibbon</c>: hides remove the element, <c>_children</c> locations add, other locations replace; commands and rules are added. Tabs are skipped (they never render, docs/ribbon-design.md open question 11).</summary>
    public static string ApplyDiff(string effectiveXml, XElement diff)
    {
        var root = XElement.Parse(effectiveXml);
        XElement? Find(string id) => root.Descendants().FirstOrDefault(element => (string?)element.Attribute("Id") == id);

        foreach (var hide in diff.Descendants("HideCustomAction"))
        {
            Find((string)hide.Attribute("Location")!)?.Remove();
        }

        foreach (var customAction in diff.Descendants("CustomAction"))
        {
            var location = (string)customAction.Attribute("Location")!;
            var payload = customAction.Element("CommandUIDefinition")!.Elements().ToList();
            if (payload.Any(element => element.Name == "Tab"))
            {
                continue;
            }

            if (location.EndsWith("._children", StringComparison.Ordinal))
            {
                Find(location[..^"._children".Length])?.Add(payload.Select(element => new XElement(element)));
            }
            else if (Find(location) is { } target)
            {
                target.ReplaceWith(new XElement(payload[0]));
            }
        }

        var definition = root.Element("RibbonDefinition")!;
        foreach (var command in diff.Descendants("CommandDefinition"))
        {
            definition.Element("CommandDefinitions")!.Elements().FirstOrDefault(element => (string?)element.Attribute("Id") == (string?)command.Attribute("Id"))?.Remove();
            definition.Element("CommandDefinitions")!.Add(new XElement(command));
        }

        foreach (var (section, ruleName) in new[] { ("EnableRules", "EnableRule"), ("DisplayRules", "DisplayRule") })
        {
            var target = definition.Element("RuleDefinitions")!.Element(section)!;
            foreach (var rule in diff.Element("RuleDefinitions")?.Element(section)?.Elements(ruleName) ?? [])
            {
                target.Elements().FirstOrDefault(element => (string?)element.Attribute("Id") == (string?)rule.Attribute("Id"))?.Remove();
                target.Add(new XElement(rule));
            }
        }

        return root.ToString(SaveOptions.None);
    }

    /// <summary>The effective ribbons after <paramref name="diff"/> has been imported and published: what the next import of the same file sees.</summary>
    public static IReadOnlyDictionary<string, EffectiveRibbon> EffectivesAfter(RibbonDefinition yaml, XElement diff, bool liveDiffApplied = false) =>
        (yaml.Ribbons ?? []).Select(ribbon => ribbon.Ribbon).Distinct().ToDictionary(location => location, location => EffectiveRibbonParser.Parse(ApplyDiff(Text(EffectiveFileName(location, liveDiffApplied)), diff), location));

    /// <summary>The effective ribbons of all three locations, as the real import supplies them when the file has top-level <c>commands:</c> or <c>rules:</c> (<c>RibbonImportService</c> then reads every ribbon, for the shared command and rule warnings).</summary>
    public static IReadOnlyDictionary<string, EffectiveRibbon> AllEffectives(bool liveDiffApplied = false) =>
        RibbonLocations.Names.ToDictionary(location => location, location => Effective(location, liveDiffApplied));

    /// <summary>All three effective ribbons after <paramref name="diff"/> has been imported and published: what the next import of a file with top-level commands sees.</summary>
    public static IReadOnlyDictionary<string, EffectiveRibbon> AllEffectivesAfter(XElement diff, bool liveDiffApplied = false) =>
        RibbonLocations.Names.ToDictionary(location => location, location => EffectiveRibbonParser.Parse(ApplyDiff(Text(EffectiveFileName(location, liveDiffApplied)), diff), location));

    // ---- Merge ----

    public static RibbonMergeResult Merge(RibbonDefinition yaml, XElement? live = null, bool allowRemovals = false, bool liveDiffApplied = false, IReadOnlyDictionary<string, EffectiveRibbon>? effectives = null) =>
        new RibbonDiffMerger().Merge(new RibbonMergeInput(yaml, live ?? EmptyDiff(), effectives ?? EffectivesFor(yaml, liveDiffApplied), allowRemovals));

    /// <summary>A merge that must have no errors; returns the merged diff.</summary>
    public static XElement MergeOk(RibbonDefinition yaml, XElement? live = null, bool liveDiffApplied = false)
    {
        var result = Merge(yaml, live, liveDiffApplied: liveDiffApplied);
        Assert.True(result.Errors.Count == 0, $"expected the YAML to merge without errors. Errors: <{Describe(result.Errors)}>.");
        return result.MergedDiff;
    }

    public static string Describe(IEnumerable<RibbonValidationError> errors) => string.Join(" | ", errors.Select(error => $"{error.Path}: {error.Message}"));

    // ---- YAML model builders ----

    public static RibbonDefinition Definition(params RibbonLocationDefinition[] ribbons) => new() { Table = Table, Ribbons = ribbons };

    public static RibbonLocationDefinition Form(
        IReadOnlyList<RibbonButton>? buttons = null,
        IReadOnlyList<RibbonGroup>? groups = null,
        IReadOnlyList<string>? hide = null,
        IReadOnlyList<RibbonElementChange>? modify = null,
        IReadOnlyList<RibbonTab>? tabs = null) =>
        new() { Ribbon = RibbonLocations.Form, Buttons = buttons, Groups = groups, Hide = hide, Modify = modify, Tabs = tabs };

    public static RibbonLabel Label(string text) => new() { Text = text };

    public static RibbonLabel Labels(params (int LanguageCode, string Text)[] translations) => new() { Translations = translations.ToDictionary(translation => translation.LanguageCode, translation => translation.Text) };

    public static RibbonParameter Crm(string name) => new() { Crm = name };

    public static RibbonParameter StringParameter(string value) => new() { String = value };

    public static RibbonCommand JavaScriptCommand(string function, string library, params RibbonParameter[] parameters) => new() { Function = function, Library = library, Parameters = parameters };

    public static RibbonCommand Reference(string commandId) => new() { Id = commandId, IsReference = true };

    // ---- Reading a diff ----

    public static IReadOnlyList<XElement> CustomActions(XElement diff) => diff.Element("CustomActions")?.Elements("CustomAction").ToList() ?? [];

    public static string? AttributeOf(XElement element, string name) => (string?)element.Attribute(name);

    public static string DescribeCustomActions(XElement diff) =>
        string.Join(", ", diff.Element("CustomActions")?.Elements().Select(element => element.Name.LocalName + ":" + (AttributeOf(element, "Id") ?? AttributeOf(element, "HideActionId"))) ?? []);

    /// <summary>The <c>CustomAction</c> with this id, failing the test with the ids that are there when it is missing.</summary>
    public static XElement CustomAction(XElement diff, string id) =>
        CustomActions(diff).SingleOrDefault(action => AttributeOf(action, "Id") == id) ?? throw Failure($"expected a CustomAction '{id}' in the diff. It has: <{DescribeCustomActions(diff)}>.");

    /// <summary>The one control (<c>Button</c>, <c>FlyoutAnchor</c>, <c>Group</c>, <c>MaxSize</c>...) a CustomAction adds.</summary>
    public static XElement Payload(XElement customAction) => customAction.Element("CommandUIDefinition")!.Elements().Single();

    public static IReadOnlyList<XElement> Hides(XElement diff) => diff.Element("CustomActions")?.Elements("HideCustomAction").ToList() ?? [];

    public static XElement? HideOf(XElement diff, string location) => Hides(diff).SingleOrDefault(hide => AttributeOf(hide, "Location") == location);

    public static XElement Command(XElement diff, string id) =>
        diff.Element("CommandDefinitions")?.Elements("CommandDefinition").SingleOrDefault(command => AttributeOf(command, "Id") == id)
        ?? throw Failure($"expected a CommandDefinition '{id}' in the diff. It has: <{string.Join(", ", diff.Element("CommandDefinitions")?.Elements().Select(command => AttributeOf(command, "Id")) ?? [])}>.");

    public static XElement? Rule(XElement diff, string section, string id) =>
        diff.Element("RuleDefinitions")?.Element(section)?.Elements().SingleOrDefault(rule => AttributeOf(rule, "Id") == id);

    public static XElement LocLabel(XElement diff, string id) =>
        diff.Element("LocLabels")?.Elements("LocLabel").SingleOrDefault(label => AttributeOf(label, "Id") == id)
        ?? throw Failure($"expected a LocLabel '{id}' in the diff. It has: <{string.Join(", ", diff.Element("LocLabels")?.Elements().Select(label => AttributeOf(label, "Id")) ?? [])}>.");

    /// <summary>A fragment's identity as the merge keys it (<c>docs/ribbon-design.md</c>, "Merge algorithm"): its inner control id for a CustomAction, its Location for a hide, else its Id.</summary>
    public static IReadOnlyList<string> FragmentKeys(XElement diff)
    {
        var keys = new List<string>();
        foreach (var action in diff.Element("CustomActions")?.Elements() ?? [])
        {
            keys.Add(action.Name == "HideCustomAction" ? $"hide:{AttributeOf(action, "Location")}" : $"action:{AttributeOf(action, "Id")}");
        }

        keys.AddRange((diff.Element("CommandDefinitions")?.Elements() ?? []).Select(command => $"command:{AttributeOf(command, "Id")}"));
        keys.AddRange((diff.Element("LocLabels")?.Elements() ?? []).Select(label => $"label:{AttributeOf(label, "Id")}"));
        return keys;
    }

    // ---- Comparing XML ----

    /// <summary>Whitespace stripped and empty elements written as <c>&lt;x/&gt;</c>, so two diffs that differ only in layout compare equal.</summary>
    public static XElement Canonical(XElement element) =>
        new(element.Name, element.Attributes(), element.HasElements ? element.Elements().Select(Canonical) : (element.Value.Trim().Length > 0 ? element.Value.Trim() : null));

    public static bool Equivalent(XElement left, XElement right) => XNode.DeepEquals(Canonical(left), Canonical(right));

    public static Exception Failure(string message)
    {
        Assert.Fail(message);
        return new InvalidOperationException(message);
    }

    // ---- Solution packages ----

    public static byte[] Zip(params (string Name, string Content)[] entries)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in entries)
            {
                using var writer = new StreamWriter(archive.CreateEntry(name).Open(), new UTF8Encoding(false));
                writer.Write(content);
            }
        }

        return stream.ToArray();
    }

    public static string ReadZipEntry(byte[] zip, string name)
    {
        using var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
        var entry = archive.GetEntry(name) ?? throw Failure($"the package should hold '{name}'. It holds: <{string.Join(", ", archive.Entries.Select(entry => entry.FullName))}>.");
        using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
        return reader.ReadToEnd();
    }

    public static IReadOnlyList<string> ZipEntryNames(byte[] zip)
    {
        using var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
        return archive.Entries.Select(entry => entry.FullName).ToList();
    }

    public static string SolutionUniqueNameOf(byte[] zip) =>
        (string)XDocument.Parse(ReadZipEntry(zip, "solution.xml").TrimStart('﻿')).Root!.Element("SolutionManifest")!.Element("UniqueName")!;

    /// <summary>The <c>EntityInfo</c> an export carries: far more than the ribbon import may touch, including the column list.</summary>
    public static XElement EntityInfo(string schemaName) => XElement.Parse($"""
        <EntityInfo>
          <entity Name="{schemaName}">
            <LocalizedNames><LocalizedName description="Example" languagecode="1033" /></LocalizedNames>
            <attributes>
              <attribute PhysicalName="tn_Name"><Type>nvarchar</Type><Name>tn_name</Name><LogicalName>tn_name</LogicalName></attribute>
              <attribute PhysicalName="tn_Reference"><Type>nvarchar</Type><Name>tn_reference</Name><LogicalName>tn_reference</LogicalName></attribute>
            </attributes>
            <EntitySetName>tn_examples</EntitySetName>
            <OwnershipTypeMask>UserOwned</OwnershipTypeMask>
          </entity>
        </EntityInfo>
        """);

    /// <summary>An unmanaged solution export (<c>solution.xml</c>, <c>customizations.xml</c>, <c>[Content_Types].xml</c>) holding each table with its <c>EntityInfo</c>, a form, a view and its ribbon diff (the empty diff when null).</summary>
    public static byte[] ExportedSolutionZip(string solutionUniqueName, params (string SchemaName, XElement? Diff)[] tables)
    {
        var roots = string.Concat(tables.Select(table => $"""<RootComponent type="1" schemaName="{table.SchemaName.ToLowerInvariant()}" behavior="1" />"""));
        var solution = $"""
            <ImportExportXml version="9.2.26112.154" SolutionPackageVersion="9.2" languagecode="1033" generatedBy="CrmLive" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" OrganizationVersion="9.2.26112.154" OrganizationSchemaType="Standard" CRMServerServiceabilityVersion="9.2.26112.00154">
              <SolutionManifest>
                <UniqueName>{solutionUniqueName}</UniqueName>
                <LocalizedNames><LocalizedName description="{solutionUniqueName}" languagecode="1033" /></LocalizedNames>
                <Descriptions />
                <Version>1.0.0.0</Version>
                <Managed>0</Managed>
                <Publisher>
                  <UniqueName>tnexample</UniqueName>
                  <LocalizedNames><LocalizedName description="TN Example" languagecode="1033" /></LocalizedNames>
                  <Descriptions />
                  <CustomizationPrefix>tn</CustomizationPrefix>
                  <CustomizationOptionValuePrefix>71234</CustomizationOptionValuePrefix>
                </Publisher>
                <RootComponents>{roots}</RootComponents>
                <MissingDependencies />
              </SolutionManifest>
            </ImportExportXml>
            """;

        var entities = string.Concat(tables.Select(table => $"""
            <Entity>
              <Name LocalizedName="Example" OriginalName="Example">{table.SchemaName}</Name>
              {EntityInfo(table.SchemaName).ToString(SaveOptions.DisableFormatting)}
              <FormXml><forms type="main" /></FormXml>
              <SavedQueries />
              {(table.Diff ?? EmptyDiff()).ToString(SaveOptions.DisableFormatting)}
            </Entity>
            """));
        var customizations = $"""
            <ImportExportXml xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" OrganizationVersion="9.2.26112.154" OrganizationSchemaType="Standard" CRMServerServiceabilityVersion="9.2.26112.00154">
              <Entities>{entities}</Entities>
              <Roles />
              <Workflows />
              <FieldSecurityProfiles />
              <Templates />
              <EntityMaps />
              <EntityRelationships><EntityRelationship Name="tn_example_owner" /></EntityRelationships>
              <OrganizationSettings />
              <optionsets />
              <CustomControls />
              <EntityDataProviders />
              <Languages><Language>1033</Language></Languages>
            </ImportExportXml>
            """;

        return Zip(
            ("solution.xml", solution),
            ("customizations.xml", customizations),
            ("[Content_Types].xml", """<?xml version="1.0" encoding="utf-8"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="xml" ContentType="application/octet-stream" /></Types>"""));
    }

    public static EntitySolutionIdentity Identity(string logicalName = Table, string schemaName = SchemaName) =>
        new(logicalName, schemaName, new Guid("11111111-1111-1111-1111-111111111111"));

    /// <summary>
    /// A <see cref="FakeDataverseClient"/> that serves the fixture table to the real <see cref="RibbonSolutionGateway"/>: the table's identity, the Default publisher, an export holding
    /// <paramref name="liveDiff"/> (<see cref="LiveDiffBasic"/> when null), a successful import job and the effective ribbons that go with that diff. Tests change what they need on it.
    /// </summary>
    public static FakeDataverseClient ClientServingTheFixtureTable(XElement? liveDiff = null)
    {
        var diff = liveDiff ?? LiveDiffBasic();
        var client = new FakeDataverseClient();
        client.RibbonTableIdentities[Table] = Identity();
        client.SolutionPublishers["Default"] = new PublisherIdentity(new Guid("66666666-6666-6666-6666-666666666666"), "DefaultPublisherorg", "org");
        client.ExportSolution = (solution, _) => ExportedSolutionZip(solution, (SchemaName, diff));
        client.ImportJobData = _ => Text("jobdata_success.xml");
        client.RetrieveEntityRibbon = RetrieveFromFixtures(liveDiffApplied: true);
        return client;
    }

    /// <summary>A table's live diff as <see cref="IRibbonSolutionGateway.ReadTableRibbonsAsync"/> returns it.</summary>
    public static LiveTableRibbon LiveTable(XElement? diff = null, string logicalName = Table, string schemaName = SchemaName, string temporarySolution = "tn_ribbon_0000abcd")
    {
        var effectiveDiff = diff ?? EmptyDiff();
        return new LiveTableRibbon(Identity(logicalName, schemaName), effectiveDiff, new ExportedTableRibbon(schemaName, effectiveDiff, EntityInfo(schemaName)), ExportedSolutionZip(temporarySolution, (schemaName, effectiveDiff)));
    }
}
