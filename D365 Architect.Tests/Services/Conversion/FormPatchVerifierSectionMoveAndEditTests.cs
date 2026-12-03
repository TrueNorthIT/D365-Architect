using D365Architect.Services.Conversion;
using D365Architect.Services.Conversion.Models;
using D365Architect.Tests.TestSupport;
using Xunit;
using static D365Architect.Tests.TestSupport.FormPatchFixtures;
using static D365Architect.Tests.TestSupport.TeamFormFixtures;

namespace D365Architect.Tests.Services.Conversion;

/// <summary>
/// Issue #102, beyond a plain move: a section moved to another column and edited in the same YAML, and the issue's own
/// repro, where deleting a column moves the next column's section into its place. Both are what the YAML asked for, so
/// <see cref="FormPatchVerifier.Verify"/> must report nothing as Unexpected. The live form is
/// <see cref="TeamFormFixtures.TeamLive"/>; the new form is what the real <see cref="FormXmlWriter"/> produces.
/// </summary>
public sealed class FormPatchVerifierSectionMoveAndEditTests
{
    private static FormPatchReport VerifyEdit(Func<FormDefinition, FormDefinition> edit, bool allowRemovals = false)
    {
        var live = TeamLive();
        var yaml = edit(TeamModelOf(live));
        return FormPatchVerifier.Verify(live, Patch(live, yaml, allowRemovals), TeamModelOf(live), yaml);
    }

    private static string Describe(FormPatchReport report) =>
        $"Expected: {Show(report.Expected)}. Unexpected: {Show(report.Unexpected)}. WouldRemove: <{string.Join(", ", report.WouldRemove)}>.";

    private static FormDefinition MovedWithRelabelledSection(FormDefinition yaml) =>
        yaml.WithSectionMovedTo("Description", "general", columnNumber: 2)
            .EditSection("general", "Description", section => section.With(nameof(FormSection.Label), "ABOUT THIS TEAM"));

    private static FormDefinition MovedWithRelabelledControl(FormDefinition yaml) =>
        yaml.WithSectionMovedTo("Description", "general", columnNumber: 2)
            .EditControl("description", control => control.With(nameof(FormControl.Label), "Summary"));

    // A section moved to another column with its own label changed: the move and the edit are both Expected.
    [Fact]
    public void Verify_SectionMovedToAnotherColumnAndRelabelled_ReportsNothingAsUnexpected()
    {
        var report = VerifyEdit(MovedWithRelabelledSection);

        Expect.Empty(report.Unexpected, $"Moving 'Description' to column 2 and relabelling it are both what the YAML asked for. {Describe(report)}");
        Expect.Empty(report.WouldRemove, $"The section is still on the form. {Describe(report)}");
    }

    // The patched form has the section once, in column 2, with its id and its new label.
    [Fact]
    public void Patch_SectionMovedToAnotherColumnAndRelabelled_WritesItOnceInTheNewColumnWithTheNewLabel()
    {
        var live = TeamLive();
        var written = Patch(live, MovedWithRelabelledSection(TeamModelOf(live)));

        Expect.Sequence(["general/2"], WhereIs(written, "Description"), "'Description' should be written once, in column 2 of tab 'general'.");
        var section = written.Descendants("section").Single(element => (string?)element.Attribute("name") == "Description");
        Expect.Equal("{510EDF68-06A4-4C18-8DE1-150251BD0A19}", (string?)section.Attribute("id"), "A moved section keeps its id.");
        Expect.Equal("ABOUT THIS TEAM", (string?)section.Element("labels")?.Element("label")?.Attribute("description"), "The edit to the moved section's label should be written.");
    }

    // A section moved to another column with one of its controls changed: nothing is Unexpected.
    [Fact]
    public void Verify_SectionMovedToAnotherColumnWithAControlRelabelled_ReportsNothingAsUnexpected()
    {
        var report = VerifyEdit(MovedWithRelabelledControl);

        Expect.Empty(report.Unexpected, $"Moving 'Description' and relabelling its field are both what the YAML asked for. {Describe(report)}");
    }

    // The issue's repro: column 1 of tab "general" (with its sections) is deleted and column 2 widened to 100%, so
    // "TeamMembers" moves from column 2 to column 1. With removals allowed, nothing is Unexpected.
    [Fact]
    public void Verify_FirstColumnDeletedSoTheSecondColumnsSectionMovesIntoColumnOne_ReportsNothingAsUnexpected()
    {
        var report = VerifyEdit(
            yaml => yaml.With(nameof(FormDefinition.Tabs), yaml.Tabs.Select(tab => tab.Name != "general"
                ? tab
                : tab.With(nameof(FormTab.Columns), tab.Columns.Skip(1).Select(column => column.With(nameof(FormColumn.Width), "100%")).ToList())).ToList()),
            allowRemovals: true);

        Expect.Empty(report.Unexpected, $"'TeamMembers' only moved because the YAML deleted the column before it. {Describe(report)}");
    }
}
