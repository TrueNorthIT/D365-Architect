using System.Xml.Linq;
using D365Architect.Services.Conversion;
using D365Architect.Services.Conversion.Models;
using D365Architect.Services.Dataverse;
using D365Architect.Tests.TestSupport;
using Xunit;
using static D365Architect.Tests.TestSupport.FormPatchFixtures;
using static D365Architect.Tests.TestSupport.ViewFormCreateFixtures;

namespace D365Architect.Tests.Services.Conversion;

/// <summary>
/// Issue #100 - form presentation on <c>form import</c>, at <see cref="FormImportService"/> (REQ-1, REQ-2, REQ-4).
///
/// <c>formPresentation</c> in the YAML is the systemform <c>formpresentation</c> option set's name: "ClassicForm" (0),
/// "AirForm" (1, modern) or "ConvertedICForm" (2), matched case-insensitively. Omitted means AirForm (1), a deliberate
/// departure from Microsoft's documented column default of 0, because the maker portal creates main forms as 1 today.
///
/// Create: the body posted by <see cref="IDataverseClient.CreateSystemFormAsync"/> carries <c>formpresentation</c>.
/// Update: <see cref="FormImportPreview.FormPresentation"/> (what will be written) and
/// <see cref="FormImportPreview.ExistingFormPresentation"/> (what is live) drive <see cref="FormImportPreview.HasChanges"/>, and
/// <see cref="IFormImportService.ApplyAsync(Uri, string, FormImportPreview, string?, CancellationToken)"/> writes the change through
/// <see cref="IDataverseClient.UpdateSystemFormPresentationAsync"/> (recorded by <see cref="FakeDataverseClient.UpdateSystemFormPresentationCalls"/>).
/// Only a form whose live presentation is known and differs is written to; an <see cref="ExistingSystemForm"/> built without a
/// presentation (null) means "not read" and must not cause a write.
/// </summary>
public sealed class FormImportServicePresentationTests
{
    private static FormImportService CreateService(FakeDataverseClient client) => new(client, new FormJsonDefinitionReader());

    private static FakeDataverseClient ClientWithFreshTableForms()
    {
        var client = ClientWithTable();
        AddFreshTableForms(client);
        return client;
    }

    /// <summary>A client whose one live form is <see cref="SmallLive"/>, with the given live <c>formpresentation</c>.</summary>
    private static FakeDataverseClient ClientWithSmallLiveForm(int livePresentation) => new()
    {
        SystemForm = new ExistingSystemForm(SmallFormId, SmallLive().ToString(SaveOptions.DisableFormatting), "tn_test", SmallFormName, FormPresentation: livePresentation),
    };

    /// <summary>The YAML for <see cref="SmallLive"/> exactly as it stands, so presentation is the only thing an import could change.</summary>
    private static FormDefinition UnchangedYaml(string? formPresentation) => ModelOf(SmallLive()).With(nameof(FormDefinition.FormPresentation), formPresentation);

    private static async Task<(FakeDataverseClient Client, FormImportPreview Preview)> Apply(FakeDataverseClient client, FormDefinition form, string? solution = null)
    {
        var service = CreateService(client);
        var preview = await service.PreviewAsync(EnvironmentUrl, "token", form, CancellationToken.None);
        await service.ApplyAsync(EnvironmentUrl, "token", preview, solution, CancellationToken.None);
        return (client, preview);
    }

    private static FormDefinition WithPresentation(string? formPresentation) => FormOf("Invoice Centre").With(nameof(FormDefinition.FormPresentation), formPresentation);

    // ---- REQ-1: a new form with no presentation setting is created as a modern form ----

    // REQ-1 "import a new main form whose YAML has no `formPresentation`: it's created with `formpresentation` = 1".
    // Code path: FormImportService.ApplyAsync (create branch) adds "formpresentation" to the body given to IDataverseClient.CreateSystemFormAsync.
    [Fact]
    [Trait("Feature", "form-presentation")]
    [Trait("Requirement", "REQ-1")]
    public async Task ApplyAsync_CreateWithNoFormPresentation_PostsFormPresentationAir()
    {
        var (client, _) = await Apply(ClientWithFreshTableForms(), WithPresentation(null));

        var body = Assert.Single(client.CreateSystemFormCalls).Body;
        Expect.Equal(1, (int?)body["formpresentation"], "REQ-1: a new main form with no formPresentation in the YAML should be created with formpresentation = 1 (AirForm, modern), not left to the platform default of 0.");
    }

    // REQ-1: the plan carries the same value, so what the user confirms is what is posted.
    [Fact]
    [Trait("Feature", "form-presentation")]
    [Trait("Requirement", "REQ-1")]
    public async Task PreviewAsync_CreateWithNoFormPresentation_PlansAirForm()
    {
        var preview = await CreateService(ClientWithFreshTableForms()).PreviewAsync(EnvironmentUrl, "token", WithPresentation(null), CancellationToken.None);

        Expect.True(preview.IsCreate, "precondition: nothing named 'Invoice Centre' exists, so this is a create.");
        Expect.Equal(1, preview.FormPresentation, "REQ-1: FormImportPreview.FormPresentation for a create with no formPresentation should be 1 (AirForm).");
    }

    // ---- REQ-2: a new form uses the presentation set in the YAML ----

    // REQ-2 "`formPresentation` set to classic: the form is created with `formpresentation` = 0". Also the other names, any case.
    // Code path: FormImportService.PreviewAsync resolves the name to the option-set value; ApplyAsync posts it.
    [Theory]
    [InlineData("ClassicForm", 0)]
    [InlineData("classicform", 0)]
    [InlineData("AirForm", 1)]
    [InlineData("airform", 1)]
    [InlineData("ConvertedICForm", 2)]
    [Trait("Feature", "form-presentation")]
    [Trait("Requirement", "REQ-2")]
    public async Task ApplyAsync_CreateWithFormPresentation_PostsThatOptionSetValue(string formPresentation, int expectedValue)
    {
        var (client, preview) = await Apply(ClientWithFreshTableForms(), WithPresentation(formPresentation));

        var body = Assert.Single(client.CreateSystemFormCalls).Body;
        Expect.Equal(expectedValue, (int?)body["formpresentation"], $"REQ-2: formPresentation '{formPresentation}' should be created as formpresentation = {expectedValue}.");
        Expect.Equal(expectedValue, preview.FormPresentation, $"REQ-2: the plan should show formpresentation = {expectedValue} for '{formPresentation}'.");
    }

    // REQ-2 (validation): a name that is not one of Dataverse's is refused naming it, never guessed and never created.
    [Fact]
    [Trait("Feature", "form-presentation")]
    [Trait("Requirement", "REQ-2")]
    public async Task PreviewAsync_UnknownFormPresentationOnACreate_IsRefusedNamingIt()
    {
        var client = ClientWithFreshTableForms();

        var ex = await Assert.ThrowsAsync<InvalidDataException>(() => CreateService(client).PreviewAsync(EnvironmentUrl, "token", WithPresentation("Fancy"), CancellationToken.None));

        Expect.Contains("Fancy", ex.Message, "REQ-2: an unrecognised formPresentation should be refused, with the message naming the bad value.");
        Expect.Empty(client.CreateSystemFormCalls, "an unrecognised formPresentation must not create a form.");
    }

    // ---- REQ-4: changing the presentation on an existing form shows in the diff and is written ----

    // REQ-4 "existing classic form, YAML without `formPresentation`: `--whatif` shows the change to modern".
    // Code path: FormImportService.PreviewAsync sets FormImportPreview.ExistingFormPresentation from ExistingSystemForm.FormPresentation,
    // FormPresentation from the YAML, and FormImportPreview.HasChanges is true when they differ even though the FormXML is identical.
    [Fact]
    [Trait("Feature", "form-presentation")]
    [Trait("Requirement", "REQ-4")]
    public async Task PreviewAsync_ExistingClassicFormAndYamlWithoutFormPresentation_PlansTheChangeToAir()
    {
        var preview = await CreateService(ClientWithSmallLiveForm(livePresentation: 0)).PreviewAsync(EnvironmentUrl, "token", UnchangedYaml(null), CancellationToken.None);

        Expect.Equal(preview.ExistingComparableFormXml, preview.NewFormXml, "precondition: the YAML is the live form unchanged, so presentation is the only difference.");
        Expect.True(!preview.IsCreate, "precondition: the form exists, so this is an update.");
        Expect.Equal(0, preview.ExistingFormPresentation, "REQ-4: the plan should carry the live presentation (0, classic) to diff from.");
        Expect.Equal(1, preview.FormPresentation, "REQ-4: leaving formPresentation out means modern, so the plan should write 1.");
        Expect.True(preview.HasChanges, "REQ-4: a presentation change on its own is a change to show and confirm, even with identical FormXML.");
    }

    // REQ-4 "the import writes 1".
    // Code path: FormImportService.ApplyAsync calls IDataverseClient.UpdateSystemFormPresentationAsync for the form's id.
    [Fact]
    [Trait("Feature", "form-presentation")]
    [Trait("Requirement", "REQ-4")]
    public async Task ApplyAsync_ExistingClassicFormAndYamlWithoutFormPresentation_WritesFormPresentation1()
    {
        var (client, _) = await Apply(ClientWithSmallLiveForm(livePresentation: 0), UnchangedYaml(null));

        var write = Assert.Single(client.UpdateSystemFormPresentationCalls);
        Expect.Equal(SmallFormId, write.FormId, "REQ-4: the presentation should be written to the existing form, by its id.");
        Expect.Equal(1, write.FormPresentation, "REQ-4: an existing classic form whose YAML has no formPresentation should be written with formpresentation = 1.");
    }

    // REQ-4: the same applies in the other direction when the YAML states it.
    [Fact]
    [Trait("Feature", "form-presentation")]
    [Trait("Requirement", "REQ-4")]
    public async Task ApplyAsync_ExistingAirFormAndYamlSaysClassicForm_WritesFormPresentation0()
    {
        var client = ClientWithSmallLiveForm(livePresentation: 1);

        var (_, preview) = await Apply(client, UnchangedYaml("ClassicForm"));

        Expect.True(preview.HasChanges, "REQ-4: changing a modern form to classic in the YAML should show as a change.");
        var write = Assert.Single(client.UpdateSystemFormPresentationCalls);
        Expect.Equal(0, write.FormPresentation, "REQ-4: formPresentation: ClassicForm on a modern form should be written as formpresentation = 0.");
    }

    // REQ-4: nothing is written when the live value already is what the YAML means.
    // Absent = modern, so an already-modern form with no formPresentation is no change.
    [Fact]
    [Trait("Feature", "form-presentation")]
    [Trait("Requirement", "REQ-4")]
    public async Task PreviewAndApply_ExistingAirFormAndYamlWithoutFormPresentation_ChangesNothing()
    {
        var client = ClientWithSmallLiveForm(livePresentation: 1);

        var (_, preview) = await Apply(client, UnchangedYaml(null));

        Expect.Equal(1, preview.ExistingFormPresentation, "REQ-4: the plan should carry the live presentation (1).");
        Expect.Equal(1, preview.FormPresentation, "REQ-4: an absent formPresentation means modern (1).");
        Expect.True(!preview.HasChanges, "REQ-4: omitting formPresentation on an already-modern form should show no change.");
        Expect.Empty(client.UpdateSystemFormPresentationCalls, "REQ-4: an already-modern form must not be written to when the YAML says nothing.");
    }

    // REQ-4: an explicit value that matches the live one is no change either.
    [Fact]
    [Trait("Feature", "form-presentation")]
    [Trait("Requirement", "REQ-4")]
    public async Task PreviewAndApply_ExistingClassicFormAndYamlSaysClassicForm_ChangesNothing()
    {
        var client = ClientWithSmallLiveForm(livePresentation: 0);

        var (_, preview) = await Apply(client, UnchangedYaml("ClassicForm"));

        Expect.Equal(0, preview.ExistingFormPresentation, "REQ-4: the plan should carry the live presentation (0).");
        Expect.Equal(0, preview.FormPresentation, "REQ-4: formPresentation: ClassicForm means 0.");
        Expect.True(!preview.HasChanges, "REQ-4: a YAML that matches the live classic form should show no change.");
        Expect.Empty(client.UpdateSystemFormPresentationCalls, "REQ-4: a matching presentation must not be written.");
    }

    // REQ-4: like the FormXML write, the presentation write joins the solution the import was given.
    [Fact]
    [Trait("Feature", "form-presentation")]
    [Trait("Requirement", "REQ-4")]
    public async Task ApplyAsync_PresentationChangeWithASolution_WritesItIntoThatSolution()
    {
        var (client, _) = await Apply(ClientWithSmallLiveForm(livePresentation: 0), UnchangedYaml(null), solution: "TableCreateTest");

        Expect.Equal("TableCreateTest", Assert.Single(client.UpdateSystemFormPresentationCalls).SolutionUniqueName, "REQ-4: the presentation write should carry the --solution name, as the FormXML write does.");
    }

    // REQ-4 (validation): an unrecognised name on an existing form is refused naming it, and nothing is written.
    [Fact]
    [Trait("Feature", "form-presentation")]
    [Trait("Requirement", "REQ-4")]
    public async Task PreviewAsync_UnknownFormPresentationOnAnExistingForm_IsRefusedNamingIt()
    {
        var client = ClientWithSmallLiveForm(livePresentation: 0);

        var ex = await Assert.ThrowsAsync<InvalidDataException>(() => CreateService(client).PreviewAsync(EnvironmentUrl, "token", UnchangedYaml("Fancy"), CancellationToken.None));

        Expect.Contains("Fancy", ex.Message, "REQ-4: an unrecognised formPresentation should be refused, with the message naming the bad value.");
        Expect.Empty(client.UpdateSystemFormPresentationCalls, "an unrecognised formPresentation must not be written.");
    }
}
