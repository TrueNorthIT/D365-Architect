using System.Text.Json;
using D365Architect.Services.Conversion;
using D365Architect.Services.Conversion.Models;
using D365Architect.Tests.TestSupport;
using Xunit;

namespace D365Architect.Tests.Services.Conversion;

/// <summary>
/// Issue #100 - form presentation, the export side (REQ-3) and the YAML shape of <c>formPresentation</c>.
///
/// The property is a string holding the systemform <c>formpresentation</c> option set's own names, the way
/// <see cref="FormDefinition.Type"/> and <see cref="FormDefinition.FormActivationState"/> hold labels rather than
/// numbers: 0 = "ClassicForm", 1 = "AirForm" (modern, the default), 2 = "ConvertedICForm". Rule 1 of
/// docs/yaml-conventions.md applies with one deliberate departure: the omitted value is AirForm (1), because the maker portal
/// creates main forms as 1 today, even though Microsoft documents the column default as 0.
///
/// The reader tests feed literal <c>systemforms</c> JSON, the shape Dataverse returns, to
/// <see cref="FormJsonDefinitionReader.Read(string)"/>; the serialiser tests go through <see cref="FormYamlSerializer"/>.
/// </summary>
public sealed class FormPresentationExportTests
{
    /// <summary>One <c>systemforms</c> row as Dataverse returns it; <paramref name="formPresentation"/> null leaves the column out of the row.</summary>
    private static string SystemFormsJson(int? formPresentation, string name = "Contact") =>
        JsonSerializer.Serialize(new
        {
            value = new[]
            {
                formPresentation is { } presentation
                    ? (object)new { formid = "11111111-1111-4111-8111-111111111111", name, objecttypecode = "contact", type = 2, formpresentation = presentation }
                    : new { formid = "11111111-1111-4111-8111-111111111111", name, objecttypecode = "contact", type = 2 },
            },
        });

    private static FormDefinition ExportedFrom(int? formPresentation) => Assert.Single(new FormJsonDefinitionReader().Read(SystemFormsJson(formPresentation)));

    // ---- REQ-3: the reader (live JSON -> model) ----

    // REQ-3 "exporting the platform's Contact main form (modern) gives no `formPresentation` line".
    // Given a systemform with formpresentation 1, FormJsonDefinitionReader.Read leaves FormDefinition.FormPresentation null.
    [Fact]
    [Trait("Feature", "form-presentation")]
    [Trait("Requirement", "REQ-3")]
    public void Read_ModernForm_LeavesFormPresentationOutBecauseItIsTheDefault()
    {
        var form = ExportedFrom(formPresentation: 1);

        Expect.Equal(null, form.FormPresentation, "REQ-3: a modern (formpresentation 1) form should export no formPresentation, as AirForm is the default.");
    }

    // REQ-3 "a classic form exports with `formPresentation` set to classic".
    // Given formpresentation 0, FormJsonDefinitionReader.Read sets FormDefinition.FormPresentation to "ClassicForm".
    [Fact]
    [Trait("Feature", "form-presentation")]
    [Trait("Requirement", "REQ-3")]
    public void Read_ClassicForm_SetsFormPresentationToClassicForm()
    {
        var form = ExportedFrom(formPresentation: 0);

        Expect.Equal("ClassicForm", form.FormPresentation, "REQ-3: a classic (formpresentation 0) form should export formPresentation: ClassicForm.");
    }

    // REQ-3: any other value is non-default, so it is stated rather than hidden.
    // Given formpresentation 2, FormJsonDefinitionReader.Read sets FormPresentation to "ConvertedICForm".
    [Fact]
    [Trait("Feature", "form-presentation")]
    [Trait("Requirement", "REQ-3")]
    public void Read_ConvertedInteractiveCentricForm_SetsFormPresentationToConvertedICForm()
    {
        var form = ExportedFrom(formPresentation: 2);

        Expect.Equal("ConvertedICForm", form.FormPresentation, "REQ-3: a converted Interactive-centric form (formpresentation 2) is not the default, so it should export formPresentation: ConvertedICForm.");
    }

    // REQ-3: a value with no name here is kept as its number, as FormDefinition.Type does, never silently dropped.
    [Fact]
    [Trait("Feature", "form-presentation")]
    [Trait("Requirement", "REQ-3")]
    public void Read_FormPresentationWithNoKnownName_KeepsTheNumber()
    {
        var form = ExportedFrom(formPresentation: 7);

        Expect.Equal("7", form.FormPresentation, "REQ-3: an unrecognised formpresentation should be exported as its number rather than hidden as if it were the default.");
    }

    // ---- REQ-3: the YAML a user sees (reader -> serialiser) ----

    // REQ-3 example, end to end: exporting a modern Contact main form gives no `formPresentation` line.
    [Fact]
    [Trait("Feature", "form-presentation")]
    [Trait("Requirement", "REQ-3")]
    public void ExportedYaml_ModernForm_HasNoFormPresentationLine()
    {
        var yaml = FormYamlSerializer.ToYaml(ExportedFrom(formPresentation: 1));

        Expect.True(!yaml.Contains("formPresentation", StringComparison.Ordinal), $"REQ-3: the YAML for a modern form should have no formPresentation line. YAML was: <{yaml}>");
    }

    // REQ-3 example, end to end: a classic form exports with `formPresentation: ClassicForm`.
    [Fact]
    [Trait("Feature", "form-presentation")]
    [Trait("Requirement", "REQ-3")]
    public void ExportedYaml_ClassicForm_HasFormPresentationClassicForm()
    {
        var yaml = FormYamlSerializer.ToYaml(ExportedFrom(formPresentation: 0));

        Expect.Contains("formPresentation: ClassicForm", yaml, "REQ-3: the YAML for a classic form should state formPresentation: ClassicForm.");
    }

    // ---- the YAML shape on its own (no reader involved) ----

    // NB: these two pass against the compile-only FormDefinition.FormPresentation stub, since the property alone gives the YAML key.
    // They stay as guards on the key's spelling (camelCase "formPresentation") and on omission when null.
    [Fact]
    [Trait("Feature", "form-presentation")]
    [Trait("Requirement", "REQ-2")]
    public void FormYaml_FormPresentationClassicForm_RoundTripsThroughTheYamlKeyFormPresentation()
    {
        var original = new FormDefinition { Name = "Legacy", Entity = "contact", FormPresentation = "ClassicForm" };

        var yaml = FormYamlSerializer.ToYaml(original);
        var reread = FormYamlDeserializer.FromYaml(yaml);

        Expect.Contains("formPresentation: ClassicForm", yaml, "REQ-2: the YAML key should be formPresentation.");
        Expect.Equal("ClassicForm", reread.FormPresentation, "REQ-2: formPresentation should survive a YAML write and read.");
    }

    [Fact]
    [Trait("Feature", "form-presentation")]
    [Trait("Requirement", "REQ-1")]
    public void FormYaml_WithNoFormPresentation_ReadsBackAsAbsentSoItMeansModern()
    {
        var yaml = FormYamlSerializer.ToYaml(new FormDefinition { Name = "Modern", Entity = "contact" });

        var reread = FormYamlDeserializer.FromYaml(yaml);

        Expect.True(!yaml.Contains("formPresentation", StringComparison.Ordinal), $"REQ-1: a form with no presentation should write no formPresentation line. YAML was: <{yaml}>");
        Expect.Equal(null, reread.FormPresentation, "REQ-1: an absent formPresentation should read back as null, which import treats as modern (AirForm).");
    }
}
