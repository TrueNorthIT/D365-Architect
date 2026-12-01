using System.Xml.Linq;
using D365Architect.Services.Conversion;
using D365Architect.Services.Conversion.Models;
using D365Architect.Services.Dataverse;
using D365Architect.Tests.TestSupport;
using Xunit;

namespace D365Architect.Tests.Services.Conversion;

/// <summary>
/// Issue #107: a tab, section or cell that <c>form import</c> adds to a form gets an id of its own, so the
/// labels Dataverse stores against that id (it keeps labels per element id, across forms) never leak from one
/// form to another. Before the fix the ids came from <c>FormXmlWriter.DeterministicGuid</c> seeded by element
/// names only, so two forms using the names <c>tab_location</c> / <c>section_address</c> / <c>tn_addressline1</c>
/// shared three ids and therefore three labels.
///
/// Assumption these tests encode (the requirements do not fix the seed): "the same form" means the same table
/// logical name (<see cref="FormDefinition.Entity"/>), form <see cref="FormDefinition.Name"/> and form
/// <see cref="FormDefinition.Type"/>. That is the identity <c>FormImportService</c> already matches on when a
/// file has no <c>formId</c> (a fresh custom table has three forms all named "Information", told apart by type),
/// and it exists before the form is created, when there is no formid to seed from. A formid cannot be the seed
/// on create, and must not change a form's ids once it is known (REQ-13).
///
/// Code paths: <see cref="FormXmlWriter.Write"/> (create: no live form; update: patched onto a live form) and
/// <see cref="FormImportService.PreviewAsync"/>.
/// </summary>
public sealed class FormXmlElementIdTests
{
    private const string Table = "tn_site";
    private static readonly Uri Environment = new("https://test.crm.dynamics.com");
    private static readonly Guid ExistingFormId = new("0f1e2d3c-4b5a-6978-8796-a5b4c3d2e1f0");

    private const string TabName = "tab_location";
    private const string SectionName = "section_address";
    private const string ControlId = "tn_addressline1";

    // The elements a label can be stored against.
    public static TheoryData<string> LabelledElementKinds => new() { "tab", "section", "cell" };

    // The same three names on every form, with labels that differ per form (REQ-12's example: "Location" / "Location B").
    private static FormDefinition LocationForm(
        string formName = "Site Main",
        string table = Table,
        string? type = null,
        string suffix = "",
        Guid? formId = null) => new()
    {
        Name = formName,
        Entity = table,
        Type = type,
        FormId = formId,
        Tabs =
        [
            new FormTab
            {
                Name = TabName,
                Label = "Location" + suffix,
                Columns =
                [
                    new FormColumn
                    {
                        Width = "100%",
                        Sections =
                        [
                            new FormSection
                            {
                                Name = SectionName,
                                Label = "Address" + suffix,
                                Controls =
                                [
                                    new FormControl { Id = ControlId, Field = ControlId, Label = "Line one" + suffix, Control = "SingleLineText" },
                                ],
                            },
                        ],
                    },
                ],
            },
        ],
    };

    // An unrelated tab already on a live form, so the update tests have something to patch the location tab onto.
    private static FormTab GeneralTab() => new()
    {
        Name = "tab_general",
        Label = "General",
        Columns =
        [
            new FormColumn
            {
                Width = "100%",
                Sections =
                [
                    new FormSection
                    {
                        Name = "section_general",
                        Label = "General",
                        Controls = [new FormControl { Id = "tn_name", Field = "tn_name", Label = "Name", Control = "SingleLineText" }],
                    },
                ],
            },
        ],
    };

    private static FormDefinition GeneralOnly(string formName, string table = Table, string? type = null) =>
        new() { Name = formName, Entity = table, Type = type, Tabs = [GeneralTab()] };

    // The same form with the location tab added after the general tab: what a user's edited YAML looks like on update.
    private static FormDefinition GeneralPlusLocation(string formName, string suffix, Guid? formId = null, string table = Table, string? type = null)
    {
        var location = LocationForm(formName, table, type, suffix, formId);
        return new FormDefinition { Name = formName, Entity = table, Type = type, FormId = formId, Tabs = [GeneralTab(), .. location.Tabs] };
    }

    private static XElement ElementOf(string formXml, string kind)
    {
        var root = XElement.Parse(formXml);
        return kind switch
        {
            "tab" => root.Descendants("tab").Single(tab => (string?)tab.Attribute("name") == TabName),
            "section" => root.Descendants("section").Single(section => (string?)section.Attribute("name") == SectionName),
            "cell" => root.Descendants("cell").Single(cell => (string?)cell.Element("control")?.Attribute("id") == ControlId),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };
    }

    private static string IdOf(string formXml, string kind) => (string?)ElementOf(formXml, kind).Attribute("id") ?? "";

    private static string LabelOf(string formXml, string kind) =>
        (string?)ElementOf(formXml, kind).Element("labels")?.Element("label")?.Attribute("description") ?? "";

    private static string CreatedXml(FormDefinition form) => FormXmlWriter.Write(form);

    private static string PatchedXml(FormDefinition liveShape, FormDefinition yaml) => FormXmlWriter.Write(yaml, XElement.Parse(FormXmlWriter.Write(liveShape)));

    private static FakeDataverseClient ClientWithLiveForm(string formXml, FormDefinition yaml, Guid formId)
    {
        var client = new FakeDataverseClient();
        client.LiveSystemForms.Add((new ExistingSystemForm(formId, formXml, yaml.Entity, yaml.Name), 2));
        client.SystemForm = new ExistingSystemForm(formId, formXml, yaml.Entity, yaml.Name);
        return client;
    }

    private static Task<FormImportPreview> Preview(FakeDataverseClient client, FormDefinition form) =>
        new FormImportService(client, new FormJsonDefinitionReader()).PreviewAsync(Environment, "token", form, CancellationToken.None);

    // ---- REQ-12 ----

    // REQ-12: "New tabs, sections and cells on different forms get different ids, so each form keeps its own labels."
    // Example: form "Site Main" and form "Site Main B" on tn_site both add tab_location/section_address/tn_addressline1,
    // labelled "Location" and "Location B": each form shows its own label.
    // Given two new forms on one table that use the same tab, section and control names, when FormXmlWriter.Write builds
    // each from scratch, then the tab / section / cell id on one form is not the id on the other, and each keeps its label.
    [Theory]
    [MemberData(nameof(LabelledElementKinds))]
    public void Write_NewFormsOnTheSameTableWithTheSameElementNames_GiveEachFormItsOwnId(string kind)
    {
        var formA = CreatedXml(LocationForm("Site Main", suffix: ""));
        var formB = CreatedXml(LocationForm("Site Main B", suffix: " B"));

        Expect.True(IdOf(formA, kind) != IdOf(formB, kind),
            $"REQ-12: the {kind} '{(kind == "cell" ? ControlId : kind == "tab" ? TabName : SectionName)}' on form 'Site Main' and on form 'Site Main B' got the same id ({IdOf(formA, kind)}), " +
            "so Dataverse would store one label for both. Include something form-specific (table + form name + form type) in the DeterministicGuid seed in FormXmlWriter.WriteTab/WriteSection/WriteCell.");
        Expect.Equal(kind == "tab" ? "Location" : kind == "section" ? "Address" : "Line one", LabelOf(formA, kind), $"REQ-12: form A's {kind} label.");
        Expect.Equal(kind == "tab" ? "Location B" : kind == "section" ? "Address B" : "Line one B", LabelOf(formB, kind), $"REQ-12: form B's {kind} label.");
    }

    // REQ-12. Given the same form name and element names on two different tables, then ids differ.
    // The table is part of what makes a form "different": two tables can both have a form called "Information".
    [Theory]
    [MemberData(nameof(LabelledElementKinds))]
    public void Write_SameFormNameOnDifferentTables_GivesDifferentIds(string kind)
    {
        var onSite = CreatedXml(LocationForm("Information", table: "tn_site"));
        var onVisit = CreatedXml(LocationForm("Information", table: "tn_visit"));

        Expect.True(IdOf(onSite, kind) != IdOf(onVisit, kind),
            $"REQ-12: form 'Information' on tn_site and on tn_visit got the same {kind} id ({IdOf(onSite, kind)}). The table's logical name must be part of the id seed.");
    }

    // REQ-12. Given a table's main and card forms with the same name ("Information", as on every fresh custom table)
    // and the same element names, then ids differ: they are different forms.
    // Assumes the form type is part of a form's identity, as it is for FormImportService's name + type match.
    [Theory]
    [MemberData(nameof(LabelledElementKinds))]
    public void Write_SameFormNameAndTableButDifferentFormType_GivesDifferentIds(string kind)
    {
        var main = CreatedXml(LocationForm("Information", type: "Main"));
        var card = CreatedXml(LocationForm("Information", type: "Card"));

        Expect.True(IdOf(main, kind) != IdOf(card, kind),
            $"REQ-12: the main and the card form both called 'Information' on tn_site got the same {kind} id ({IdOf(main, kind)}). The form type must be part of the id seed.");
    }

    // REQ-12, create through the service. Given no live form for either file (so no formid exists yet), when
    // FormImportService.PreviewAsync previews each as a create, then the new FormXML for form A and form B carry different ids.
    [Theory]
    [MemberData(nameof(LabelledElementKinds))]
    public async Task PreviewAsync_CreatingTwoFormsWithTheSameElementNames_NewFormXmlHasDifferentIds(string kind)
    {
        var previewA = await Preview(new FakeDataverseClient(), LocationForm("Site Main"));
        var previewB = await Preview(new FakeDataverseClient(), LocationForm("Site Main B", suffix: " B"));

        Expect.True(previewA.IsCreate && previewB.IsCreate, "Precondition: both files match no live form, so both previews are creates.");
        Expect.True(IdOf(previewA.NewFormXml, kind) != IdOf(previewB.NewFormXml, kind),
            $"REQ-12: previewing a create of 'Site Main' and of 'Site Main B' gave the same {kind} id ({IdOf(previewA.NewFormXml, kind)}). The seed must not need a formid, because a create has none.");
    }

    // REQ-12, update path (the issue's step 4). Given two live forms on one table that each get the same new tab,
    // section and control added by YAML, when FormXmlWriter.Write patches each, then the new element's id differs between them.
    [Theory]
    [MemberData(nameof(LabelledElementKinds))]
    public void Write_PatchingTheSameNewElementsOntoTwoLiveForms_GivesEachFormItsOwnId(string kind)
    {
        var patchedA = PatchedXml(GeneralOnly("Site Main"), GeneralPlusLocation("Site Main", ""));
        var patchedB = PatchedXml(GeneralOnly("Site Main B"), GeneralPlusLocation("Site Main B", " B"));

        Expect.True(IdOf(patchedA, kind) != IdOf(patchedB, kind),
            $"REQ-12: adding the same {kind} to 'Site Main' and to 'Site Main B' by patching gave both the id {IdOf(patchedA, kind)}, so the second import would overwrite the first form's label.");
        Expect.Equal(kind == "tab" ? "Location B" : kind == "section" ? "Address B" : "Line one B", LabelOf(patchedB, kind), "REQ-12: form B's own label is written on its new element.");
    }

    // REQ-12, update path, cell only. Given the same new control added to the existing section_general of two live
    // forms, then the new cell's id differs between the forms.
    [Fact]
    public void Write_PatchingANewControlIntoAnExistingSectionOfTwoForms_GivesEachFormItsOwnCellId()
    {
        static FormDefinition WithExtraControl(string formName)
        {
            var tab = GeneralTab();
            var section = tab.Columns[0].Sections[0];
            var extended = new FormSection
            {
                Name = section.Name,
                Label = section.Label,
                Controls = [.. section.Controls, new FormControl { Id = "tn_extra", Field = "tn_extra", Label = "Extra", Control = "SingleLineText" }],
            };
            return new FormDefinition
            {
                Name = formName,
                Entity = Table,
                Tabs = [new FormTab { Name = tab.Name, Label = tab.Label, Columns = [new FormColumn { Width = "100%", Sections = [extended] }] }],
            };
        }

        static string ExtraCellId(string formXml) =>
            (string?)XElement.Parse(formXml).Descendants("cell").Single(cell => (string?)cell.Element("control")?.Attribute("id") == "tn_extra").Attribute("id") ?? "";

        var patchedA = PatchedXml(GeneralOnly("Site Main"), WithExtraControl("Site Main"));
        var patchedB = PatchedXml(GeneralOnly("Site Main B"), WithExtraControl("Site Main B"));

        Expect.True(ExtraCellId(patchedA) != ExtraCellId(patchedB),
            $"REQ-12: the new cell for 'tn_extra' in existing section 'section_general' got the same id ({ExtraCellId(patchedA)}) on both forms (FormXmlWriter.MergeControls -> RenderCell seeds from section scope only).");
    }

    // ---- REQ-13 ----

    // REQ-13: "Re-importing the same YAML to the same form produces no changes."
    // Example: import, then --whatif again: "No changes".
    // Given a new form created from YAML (create preview applied, so it is live), when the same YAML is previewed again
    // (with no formId, and again with the formId the file would carry once exported), then FormImportService.PreviewAsync
    // reports no changes. Guards the id seed against anything that differs between create and update (such as a formid).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PreviewAsync_ReimportingTheYamlOfAFormJustCreated_ShowsNoChanges(bool yamlNowCarriesTheFormId)
    {
        var created = await Preview(new FakeDataverseClient(), LocationForm("Site Main"));
        var client = ClientWithLiveForm(created.NewFormXml, LocationForm("Site Main"), ExistingFormId);
        var yaml = LocationForm("Site Main", formId: yamlNowCarriesTheFormId ? ExistingFormId : null);

        var again = await Preview(client, yaml);

        Expect.True(!again.IsCreate, "Precondition: the form just created is found as a live form, so this is an update.");
        Expect.True(!again.HasChanges,
            $"REQ-13: re-importing unchanged YAML (formId in file: {yamlNowCarriesTheFormId}) should show 'No changes', but the ids written differ from the ones created. Live: {again.ExistingComparableFormXml} New: {again.NewFormXml}");
    }

    // REQ-13. Given the same YAML patched onto the same live form twice, then both results are identical (no run-to-run randomness in new ids).
    [Fact]
    public void Write_PatchingTheSameYamlOntoTheSameLiveFormTwice_ProducesIdenticalFormXml()
    {
        var live = XElement.Parse(FormXmlWriter.Write(GeneralOnly("Site Main")));
        var yaml = GeneralPlusLocation("Site Main", "");

        var first = FormXmlWriter.Write(yaml, live);
        var second = FormXmlWriter.Write(yaml, live);

        Expect.Equal(first, second, "REQ-13: patching the same YAML onto the same live form twice should give byte-identical FormXML.");
    }

    // ---- REQ-14 (assumed, not yet confirmed by the user) ----

    // What d365architect 1.2.0 wrote for LocationForm("Site Main") - ids seeded from names only. Produced by
    // FormXmlWriter.Write at 1.2.0 (develop 1317c3a); it must stay a literal so it keeps standing for the old ids
    // whatever the seed becomes.
    private const string FormCreatedBy120 = """<form><tabs><tab id="{0AA19B7E-B203-1953-BB7B-FC508AE81CA0}" name="tab_location"><labels><label description="Location" languagecode="1033" /></labels><columns><column width="100%"><sections><section id="{99BF7F58-DDF6-E540-7AFE-AB96E89703D8}" name="section_address"><labels><label description="Address" languagecode="1033" /></labels><rows><row><cell id="{667AC231-1C08-ADDC-4129-9C9EC103B16F}"><labels><label description="Line one" languagecode="1033" /></labels><control id="tn_addressline1" datafieldname="tn_addressline1" classid="{4273EDBD-AC1D-40D3-9FB2-095C621B552D}" /></cell></row></rows></section></sections></column></columns></tab></tabs></form>""";

    private const string TabIdFrom120 = "{0AA19B7E-B203-1953-BB7B-FC508AE81CA0}";
    private const string SectionIdFrom120 = "{99BF7F58-DDF6-E540-7AFE-AB96E89703D8}";
    private const string CellIdFrom120 = "{667AC231-1C08-ADDC-4129-9C9EC103B16F}";

    // REQ-14: "Forms created by earlier versions re-import without any unexpected changes."
    // Example: form created by 1.2.0, then re-imported with the fixed build: "No changes", with no add or remove of elements.
    // Given a live form whose tab, section and cell ids were seeded by name only (1.2.0), when its unchanged YAML is
    // previewed, then FormImportService.PreviewAsync reports no changes. (Today the patch matches live tabs and sections
    // by name and cells by control id, never by GUID, and keeps live ids; this fails if a new seed makes the live-model
    // render and the YAML render disagree about ids.)
    [Fact]
    public async Task PreviewAsync_FormCreatedBy120AndReimportedUnchanged_ShowsNoChanges()
    {
        var yaml = LocationForm("Site Main");
        var preview = await Preview(ClientWithLiveForm(FormCreatedBy120, yaml, ExistingFormId), yaml);

        Expect.True(!preview.HasChanges, $"REQ-14: a form created by 1.2.0 should re-import as 'No changes'. Live: {preview.ExistingComparableFormXml} New: {preview.NewFormXml}");
    }

    // REQ-14. Same setup: the patch report lists nothing as added, removed, unexpected or would-remove.
    [Fact]
    public async Task PreviewAsync_FormCreatedBy120AndReimportedUnchanged_ReportsNoUnexpectedAddedOrRemovedElements()
    {
        var yaml = LocationForm("Site Main");
        var preview = await Preview(ClientWithLiveForm(FormCreatedBy120, yaml, ExistingFormId), yaml);

        var report = preview.PatchReport!;
        Expect.Empty(report.Unexpected.Select(d => d.Path).ToList(), "REQ-14: no unexpected change when re-importing a 1.2.0 form.");
        Expect.Empty(report.Expected.Select(d => d.Path).ToList(), "REQ-14: no element of a 1.2.0 form should be added or removed when its YAML is unchanged.");
        Expect.Empty(report.WouldRemove, "REQ-14: no live element of a 1.2.0 form should be offered for removal when its YAML is unchanged.");
    }

    // REQ-14. Given a 1.2.0 form, when its YAML is re-imported, then the tab, section and cell keep the ids they already have
    // (they are matched by name / control id, so a different seed must not re-identify them; their labels live under those ids).
    [Theory]
    [InlineData("tab", TabIdFrom120)]
    [InlineData("section", SectionIdFrom120)]
    [InlineData("cell", CellIdFrom120)]
    public async Task PreviewAsync_FormCreatedBy120AndReimportedUnchanged_KeepsTheLiveElementIds(string kind, string liveId)
    {
        var yaml = LocationForm("Site Main");
        var preview = await Preview(ClientWithLiveForm(FormCreatedBy120, yaml, ExistingFormId), yaml);

        Expect.Equal(liveId, IdOf(preview.NewFormXml, kind), $"REQ-14: the live {kind} id should be kept on re-import.");
    }

    // REQ-14. Given a 1.2.0 form and YAML that also adds a new section, then only that addition is reported: the existing
    // tab, section and cell keep their ids and nothing existing is reported as unexpected or would-remove.
    [Fact]
    public async Task PreviewAsync_FormCreatedBy120WithASectionAddedInYaml_ReportsNothingUnexpectedAndKeepsExistingIds()
    {
        var baseYaml = LocationForm("Site Main");
        var column = baseYaml.Tabs[0].Columns[0];
        var yaml = new FormDefinition
        {
            Name = baseYaml.Name,
            Entity = baseYaml.Entity,
            Tabs =
            [
                new FormTab
                {
                    Name = TabName,
                    Label = "Location",
                    Columns =
                    [
                        new FormColumn
                        {
                            Width = column.Width,
                            Sections =
                            [
                                .. column.Sections,
                                new FormSection
                                {
                                    Name = "section_extra",
                                    Label = "Extra",
                                    Controls = [new FormControl { Id = "tn_extra", Field = "tn_extra", Label = "Extra", Control = "SingleLineText" }],
                                },
                            ],
                        },
                    ],
                },
            ],
        };

        var preview = await Preview(ClientWithLiveForm(FormCreatedBy120, yaml, ExistingFormId), yaml);

        Expect.Empty(preview.PatchReport!.Unexpected.Select(d => d.Path).ToList(), "REQ-14: adding a section to a 1.2.0 form should change nothing else.");
        Expect.Empty(preview.PatchReport.WouldRemove, "REQ-14: nothing existing on a 1.2.0 form should be offered for removal when a section is added.");
        Expect.Equal(TabIdFrom120, IdOf(preview.NewFormXml, "tab"), "REQ-14: the existing tab keeps its 1.2.0 id.");
        Expect.Equal(SectionIdFrom120, IdOf(preview.NewFormXml, "section"), "REQ-14: the existing section keeps its 1.2.0 id.");
        Expect.Equal(CellIdFrom120, IdOf(preview.NewFormXml, "cell"), "REQ-14: the existing cell keeps its 1.2.0 id.");
    }
}
