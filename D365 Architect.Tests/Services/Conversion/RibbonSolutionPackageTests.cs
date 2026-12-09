using System.Xml.Linq;
using D365Architect.Services.Conversion;
using D365Architect.Tests.TestSupport;
using Xunit;
using static D365Architect.Tests.TestSupport.RibbonFixtures;

namespace D365Architect.Tests.Services.Conversion;

/// <summary>
/// The pure zip handling of the ribbon write (<see cref="RibbonSolutionPackage"/>, <c>docs/ribbon-design.md</c>, "Table diff (read)" and "Table diff (write)"):
/// REQ-18 read the table's own diff and <c>EntityInfo</c> out of an exported solution, build the package that writes a merged diff back (live: no <c>EntityInfo</c>, the
/// <c>&lt;Name&gt;</c> is the SchemaName, every other section emptied, <c>solution.xml</c> and <c>[Content_Types].xml</c> untouched), and read the import verdict
/// (live: <c>succeeded</c> other than <c>success</c> or any <c>result="failure"</c> is a failure). Zips are built in memory by <see cref="RibbonFixtures.ExportedSolutionZip"/>;
/// the job data are real ones from the spike.
/// </summary>
[Trait("Feature", "ribbons")]
public sealed class RibbonSolutionPackageTests
{
    private static XElement Customizations(byte[] zip) => XDocument.Parse(ReadZipEntry(zip, "customizations.xml").TrimStart('﻿')).Root!;

    // ---- EmptyDiff ----

    // Learn's empty diff: "empty CustomActions, Templates with an empty RibbonTemplates Id="Mscrm.Templates", CommandDefinitions, RuleDefinitions (TabDisplayRules, DisplayRules, EnableRules) and LocLabels".
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public void EmptyDiff_IsTheDocumentedDefaultWithEverySectionPresent()
    {
        var diff = RibbonSolutionPackage.EmptyDiff();

        Expect.Equal("RibbonDiffXml", diff.Name.LocalName, "the root is RibbonDiffXml.");
        Expect.Sequence(["CustomActions", "Templates", "CommandDefinitions", "RuleDefinitions", "LocLabels"], diff.Elements().Select(element => element.Name.LocalName).ToList(), "the sections, in schema order.");
        Expect.Sequence(["TabDisplayRules", "DisplayRules", "EnableRules"], diff.Element("RuleDefinitions")!.Elements().Select(element => element.Name.LocalName).ToList(), "RuleDefinitions holds all three rule lists.");
        Expect.Equal("Mscrm.Templates", (string?)diff.Element("Templates")!.Element("RibbonTemplates")!.Attribute("Id") ?? "<null>", "the empty template group.");
        Expect.True(Equivalent(diff, EmptyDiff()), "it should equal the empty diff Dataverse itself stores.");
    }

    // ---- ReadTables ----

    // docs/ribbon-design.md "Table diff (read)" step 6: Entities/Entity[Name=SchemaName] gives the table's own RibbonDiffXml and EntityInfo.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public void ReadTables_ReturnsEachTableKeyedBySchemaNameWithItsDiffAndEntityInfo()
    {
        var zip = ExportedSolutionZip("tn_ribbon_0000abcd", (SchemaName, LiveDiffBasic()), ("tn_Other", null));

        var tables = RibbonSolutionPackage.ReadTables(zip);

        Expect.Sequence(["tn_Example", "tn_Other"], tables.Keys.OrderBy(key => key, StringComparer.Ordinal).ToList(), "REQ-18: one entry per table, keyed by the exact SchemaName.");
        Expect.Equal(SchemaName, tables[SchemaName].SchemaName, "the record carries the SchemaName.");
        Expect.True(Equivalent(tables[SchemaName].RibbonDiffXml, LiveDiffBasic()), "REQ-18: the table's own diff, as exported.");
        Expect.True(Equivalent(tables[SchemaName].EntityInfo, EntityInfo(SchemaName)), "REQ-18: the EntityInfo exactly as exported.");
    }

    [Fact]
    [Trait("Requirement", "REQ-18")]
    public void ReadTables_AnEntityWithNoRibbonDiffXml_GivesTheEmptyDiff()
    {
        var zip = ExportedSolutionZip("tn_ribbon_0000abcd", (SchemaName, null));
        var customizations = Customizations(zip);
        customizations.Descendants("RibbonDiffXml").Remove();
        zip = Zip(("solution.xml", ReadZipEntry(zip, "solution.xml")), ("customizations.xml", customizations.ToString(SaveOptions.DisableFormatting)), ("[Content_Types].xml", ReadZipEntry(zip, "[Content_Types].xml")));

        var tables = RibbonSolutionPackage.ReadTables(zip);

        Expect.True(Equivalent(tables[SchemaName].RibbonDiffXml, EmptyDiff()), "REQ-18: a table with no diff element has the empty default diff.");
    }

    [Fact]
    [Trait("Requirement", "REQ-18")]
    public void ReadTables_AZipWithoutCustomizationsXml_ThrowsInvalidData()
    {
        var zip = Zip(("solution.xml", "<ImportExportXml />"));

        Assert.Throws<InvalidDataException>(() => RibbonSolutionPackage.ReadTables(zip));
    }

    // ---- BuildImportPackage ----

    private static (byte[] Exported, byte[] Package) Build(XElement mergedDiff)
    {
        var exported = ExportedSolutionZip("tn_ribbon_0000abcd", (SchemaName, LiveDiffBasic()));
        return (exported, RibbonSolutionPackage.BuildImportPackage(exported, new Dictionary<string, XElement> { [SchemaName] = mergedDiff }));
    }

    // "solution.xml and [Content_Types].xml from the export, unchanged": the import recreates the temporary solution under the name in solution.xml.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public void BuildImportPackage_KeepsSolutionXmlAndContentTypesUnchanged()
    {
        var (exported, package) = Build(LiveDiffFull());

        Expect.Equal(ReadZipEntry(exported, "solution.xml"), ReadZipEntry(package, "solution.xml"), "REQ-18: solution.xml is the export's own.");
        Expect.Equal(ReadZipEntry(exported, "[Content_Types].xml"), ReadZipEntry(package, "[Content_Types].xml"), "REQ-18: [Content_Types].xml is the export's own.");
        Expect.Equal("tn_ribbon_0000abcd", SolutionUniqueNameOf(package), "REQ-18: the package names the temporary solution of the export.");
    }

    // Live finding: the entity carries only <Name> (the SchemaName) and the merged <RibbonDiffXml>. EntityInfo is left out so the import can't touch the table's settings.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public void BuildImportPackage_AnEntityHoldsOnlyItsSchemaNameAndTheMergedDiff()
    {
        var (_, package) = Build(LiveDiffFull());

        var entities = Customizations(package).Element("Entities")!.Elements("Entity").ToList();
        Expect.Equal(1, entities.Count, "REQ-18: the one table.");
        Expect.Sequence(["Name", "RibbonDiffXml"], entities[0].Elements().Select(element => element.Name.LocalName).ToList(), "REQ-18: nothing but Name and RibbonDiffXml. Live, EntityInfo is left out, and forms and views are not part of a ribbon write.");
        Expect.Equal(SchemaName, entities[0].Element("Name")!.Value, "REQ-18: <Name> is the SchemaName with its exact casing.");
        Expect.True(Equivalent(entities[0].Element("RibbonDiffXml")!, LiveDiffFull()), "REQ-18: the merged diff is written as given.");
    }

    // "Every other top-level section of customizations.xml is emptied, so the import touches nothing but these tables' ribbons."
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public void BuildImportPackage_EveryOtherSectionIsEmptied()
    {
        var (_, package) = Build(LiveDiffFull());

        var root = Customizations(package);
        foreach (var section in new[] { "Roles", "Workflows", "FieldSecurityProfiles", "Templates", "EntityMaps", "EntityRelationships", "OrganizationSettings", "optionsets", "CustomControls", "EntityDataProviders" })
        {
            var element = root.Element(section);
            Expect.True(element is null || (!element.HasElements && string.IsNullOrWhiteSpace(element.Value)), $"REQ-18: the {section} section should be empty so the import changes nothing there. It holds: <{element?.ToString(SaveOptions.DisableFormatting)}>.");
        }
    }

    // Several tables in one package (solution export reads them through one temporary solution).
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public void BuildImportPackage_SeveralTables_EachGetItsOwnMergedDiff()
    {
        var exported = ExportedSolutionZip("tn_ribbon_0000abcd", (SchemaName, null), ("tn_Other", null));

        var package = RibbonSolutionPackage.BuildImportPackage(exported, new Dictionary<string, XElement> { [SchemaName] = LiveDiffBasic(), ["tn_Other"] = LiveDiffFull() });

        var entities = Customizations(package).Element("Entities")!.Elements("Entity").ToDictionary(entity => entity.Element("Name")!.Value, entity => entity.Element("RibbonDiffXml")!);
        Expect.True(Equivalent(entities[SchemaName], LiveDiffBasic()) && Equivalent(entities["tn_Other"], LiveDiffFull()), "REQ-18: each table's own merged diff goes under its own name.");
    }

    // A table of the export that is not being written is left out, so its ribbon is not touched.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public void BuildImportPackage_ATableWithNoMergedDiff_IsLeftOutOfThePackage()
    {
        var exported = ExportedSolutionZip("tn_ribbon_0000abcd", (SchemaName, null), ("tn_Other", null));

        var package = RibbonSolutionPackage.BuildImportPackage(exported, new Dictionary<string, XElement> { [SchemaName] = LiveDiffBasic() });

        Expect.Sequence([SchemaName], Customizations(package).Element("Entities")!.Elements("Entity").Select(entity => entity.Element("Name")!.Value).ToList(), "REQ-18: only the tables with a merged diff are written.");
    }

    // The package is a readable solution zip with the same three parts.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public void BuildImportPackage_IsAZipWithTheThreeSolutionParts()
    {
        var (_, package) = Build(LiveDiffFull());

        Expect.Sequence(["[Content_Types].xml", "customizations.xml", "solution.xml"], ZipEntryNames(package).OrderBy(name => name, StringComparer.Ordinal).ToList(), "REQ-18: solution.xml, customizations.xml and [Content_Types].xml.");
    }

    // The package must read back: what BuildImportPackage writes ReadTables reads (the same diff).
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public void BuildImportPackage_ThenReadTables_GivesTheMergedDiffBack()
    {
        var (_, package) = Build(LiveDiffFull());

        var tables = RibbonSolutionPackage.ReadTables(package);

        Expect.True(Equivalent(tables[SchemaName].RibbonDiffXml, LiveDiffFull()), "REQ-18: the merged diff survives the round trip through the package.");
    }

    // ---- ReadImportJobResult ----

    // Live: succeeded="success" and no failure entry is a success.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public void ReadImportJobResult_ASuccessfulJob_Succeeded()
    {
        var (succeeded, error) = RibbonSolutionPackage.ReadImportJobResult(Text("jobdata_success.xml"));

        Expect.True(succeeded, $"REQ-18: succeeded=\"success\" with no failure entry is a success. Error: <{error}>.");
        Expect.True(error is null, "REQ-18: and has no error text.");
    }

    // Live finding: a schema-invalid diff is also succeeded="success" with no failure element. The verdict can't see it (the read-back after publish does), so it is not a failure here.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public void ReadImportJobResult_ASilentlyIgnoredSchemaInvalidDiff_LooksLikeASuccess()
    {
        var (succeeded, _) = RibbonSolutionPackage.ReadImportJobResult(Text("jobdata_silent_schema_failure.xml"));

        Expect.True(succeeded, "REQ-18: the job data has no failure for a schema-invalid diff; only local validation and the read-back catch it.");
    }

    // Live finding: a broken reference gives succeeded="warning" and a <result result="failure" errorcode="0x8004F105"> with the reason.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public void ReadImportJobResult_AFailureEntry_FailsWithItsErrorText()
    {
        var (succeeded, error) = RibbonSolutionPackage.ReadImportJobResult(Text("jobdata_failure_entry.xml"));

        Expect.True(!succeeded, "REQ-18: a result=\"failure\" entry is a failed import even though the HTTP call returned 204.");
        Expect.Contains("tn.nonexistent.Command", error, "REQ-18: the error should carry the errortext naming the missing command.");
    }

    // The verdict rule is "succeeded other than success, or any result="failure" element": a failure entry under succeeded="success" is still a failure.
    // The live fixture's root is succeeded="warning"; here it is changed to "success" so only the failure entry decides.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public void ReadImportJobResult_SucceededSuccessWithAFailureEntry_Fails()
    {
        var jobData = XElement.Parse(Text("jobdata_failure_entry.xml"));
        jobData.SetAttributeValue("succeeded", "success");

        var (succeeded, error) = RibbonSolutionPackage.ReadImportJobResult(jobData.ToString(SaveOptions.DisableFormatting));

        Expect.True(!succeeded, "REQ-18: any result=\"failure\" entry fails the import, whatever the root's succeeded says.");
        Expect.Contains("tn.nonexistent.Command", error, "REQ-18: the error carries the failure entry's errortext.");
    }

    // "carry each errortext in RibbonImportFailedException".
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public void ReadImportJobResult_SeveralFailureEntries_CarriesEachErrorText()
    {
        var (succeeded, error) = RibbonSolutionPackage.ReadImportJobResult(Text("jobdata_two_failure_entries.xml"));

        Expect.True(!succeeded, "REQ-18: two failure entries fail the import.");
        Expect.Contains("Mscrm.Nonexistent.Controls", error, "REQ-18: the first errortext (0x8004F107).");
        Expect.Contains("tn.missing.label", error, "REQ-18: the second errortext (0x8004F105).");
    }

    // Live: `succeeded` is a word. "warning" with no failure entry is still not "success".
    [Theory]
    [Trait("Requirement", "REQ-18")]
    [InlineData("warning")]
    [InlineData("failure")]
    public void ReadImportJobResult_SucceededOtherThanSuccess_Fails(string value)
    {
        var data = $"""<importexportxml start="1" stop="2" progress="100" processed="true" errorcode="0" succeeded="{value}" status=""><solutionManifests /></importexportxml>""";

        var (succeeded, _) = RibbonSolutionPackage.ReadImportJobResult(data);

        Expect.True(!succeeded, $"REQ-18: succeeded=\"{value}\" is not a success.");
    }
}
