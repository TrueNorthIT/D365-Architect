using System.Xml.Linq;
using D365Architect.Services.Conversion;
using D365Architect.Services.Conversion.Models;
using D365Architect.Tests.TestSupport;
using Xunit;
using static D365Architect.Tests.TestSupport.FormPatchFixtures;
using static D365Architect.Tests.TestSupport.TeamFormFixtures;

namespace D365Architect.Tests.Services.Conversion;

/// <summary>
/// Issue #102: moving a section to another column of the same tab, or to another tab, is something the YAML asked for.
/// <see cref="FormPatchVerifier.Verify"/> must file it under <c>Expected</c>, not <c>Unexpected</c> (which stops
/// <c>form import</c> unless <c>--allow-unexpected</c> is passed), and must not list it under <c>WouldRemove</c>.
/// Confirmed live on 1.2.0: moving the Team form's "Description" section (id {510EDF68-06A4-4C18-8DE1-150251BD0A19},
/// name and id unchanged) from column 1 to column 2 was reported as an <c>ElementRemoved</c> at
/// <c>.../column[1]/sections[1]/section[name=Description]</c> plus an <c>ElementAdded</c> at <c>.../column[2]/...</c>,
/// both unexpected. The live form is <see cref="TeamFormFixtures.TeamLive"/>; the "new form" is what the real
/// <see cref="FormXmlWriter"/> produces for the edited YAML, so the verifier is judged on the differences a user would see.
/// A section is identified by its name (the YAML carries no section ids), so a section with a different name is a
/// different section: the guard tests at the end keep genuine adds and removes classified as they are today.
/// </summary>
public sealed class FormPatchVerifierSectionMoveTests
{
    private static FormPatchReport VerifyEdit(Func<FormDefinition, FormDefinition> edit, bool allowRemovals = false)
    {
        var live = TeamLive();
        var yaml = edit(TeamModelOf(live));
        return FormPatchVerifier.Verify(live, Patch(live, yaml, allowRemovals), TeamModelOf(live), yaml);
    }

    private static string Describe(FormPatchReport report) =>
        $"Expected: {Show(report.Expected)}. Unexpected: {Show(report.Unexpected)}. WouldRemove: <{string.Join(", ", report.WouldRemove)}>.";

    // ---- REQ-5: a section moved to another column of the same tab ----

    // REQ-5 "Moving a section to another column of the same tab imports without --allow-unexpected."
    // Given the Team form with section "Description" moved from column 1 to column 2 of tab "general" in the YAML,
    // FormPatchVerifier.Verify (Services/Conversion/FormPatchVerifier.cs) reports nothing as Unexpected.
    [Fact]
    public void Verify_SectionMovedToAnotherColumnOfTheSameTab_ReportsNothingAsUnexpected()
    {
        var report = VerifyEdit(yaml => yaml.WithSectionMovedTo("Description", "general", columnNumber: 2));

        Expect.Empty(report.Unexpected, $"REQ-5: moving section 'Description' from column 1 to column 2 of tab 'general' is what the YAML asked for, so no difference should be Unexpected (it would make 'form import' refuse without --allow-unexpected). {Describe(report)}");
    }

    // REQ-5 "the diff shows the move".
    // Given the same edit, the removal from column 1 and the addition to column 2 of section "Description" are both
    // reported as Expected, so the move is visible in the report rather than silently dropped.
    [Fact]
    public void Verify_SectionMovedToAnotherColumnOfTheSameTab_ReportsTheMoveOfTheSectionAsExpected()
    {
        var report = VerifyEdit(yaml => yaml.WithSectionMovedTo("Description", "general", columnNumber: 2));

        Expect.True(report.Expected.Any(d => d.Path.Contains("section[name=Description]", StringComparison.Ordinal)),
            $"REQ-5: the move of section 'Description' should appear among the Expected differences. {Describe(report)}");
    }

    // REQ-5: a move is not a removal. Given the same edit, WouldRemove is empty (the section is still on the form).
    [Fact]
    public void Verify_SectionMovedToAnotherColumnOfTheSameTab_IsNotListedAsWouldRemove()
    {
        var report = VerifyEdit(yaml => yaml.WithSectionMovedTo("Description", "general", columnNumber: 2));

        Expect.Empty(report.WouldRemove, $"REQ-5: a section moved to another column is still on the form, so it is not a removal. {Describe(report)}");
    }

    // ---- REQ-6: a section moved to a different tab ----

    // REQ-6 "Moving a section to a different tab is treated the same way."
    // Given section "Description" moved from tab "general" to tab "details", Verify reports nothing as Unexpected.
    [Fact]
    public void Verify_SectionMovedToADifferentTab_ReportsNothingAsUnexpected()
    {
        var report = VerifyEdit(yaml => yaml.WithSectionMovedTo("Description", "details", columnNumber: 1));

        Expect.Empty(report.Unexpected, $"REQ-6: moving section 'Description' from tab 'general' to tab 'details' is what the YAML asked for, so no difference should be Unexpected. {Describe(report)}");
    }

    // REQ-6 "the diff shows the move". Given the same edit, the removal from tab "general" and the addition to tab
    // "details" of section "Description" are both Expected.
    [Fact]
    public void Verify_SectionMovedToADifferentTab_ReportsTheMoveOfTheSectionAsExpected()
    {
        var report = VerifyEdit(yaml => yaml.WithSectionMovedTo("Description", "details", columnNumber: 1));

        Expect.True(report.Expected.Any(d => d.Path.Contains("tab[name=general]", StringComparison.Ordinal) && d.Path.Contains("section[name=Description]", StringComparison.Ordinal)),
            $"REQ-6: the removal of 'Description' from tab 'general' should be Expected. {Describe(report)}");
        Expect.True(report.Expected.Any(d => d.Path.Contains("tab[name=details]", StringComparison.Ordinal) && d.Path.Contains("section[name=Description]", StringComparison.Ordinal)),
            $"REQ-6: the addition of 'Description' to tab 'details' should be Expected. {Describe(report)}");
    }

    // REQ-6: a move is not a removal. Given the same edit, WouldRemove is empty.
    [Fact]
    public void Verify_SectionMovedToADifferentTab_IsNotListedAsWouldRemove()
    {
        var report = VerifyEdit(yaml => yaml.WithSectionMovedTo("Description", "details", columnNumber: 1));

        Expect.Empty(report.WouldRemove, $"REQ-6: a section moved to another tab is still on the form, so it is not a removal. {Describe(report)}");
    }

    // REQ-6 (variant): the sole section of a column (the subgrid section "TeamMembers", column 2) moves to tab "details".
    [Fact]
    public void Verify_SoleSectionOfAColumnMovedToADifferentTab_ReportsNothingAsUnexpected()
    {
        var report = VerifyEdit(yaml => yaml.WithSectionMovedTo("TeamMembers", "details", columnNumber: 1));

        Expect.Empty(report.Unexpected, $"REQ-6: moving the only section of column 2 of tab 'general' to tab 'details' is what the YAML asked for, so no difference should be Unexpected. {Describe(report)}");
    }

    // REQ-6 (variant): the only section of tab "details" ("Audit") moves back to column 2 of tab "general".
    [Fact]
    public void Verify_OnlySectionOfATabMovedToAnotherTab_ReportsNothingAsUnexpected()
    {
        var report = VerifyEdit(yaml => yaml.WithSectionMovedTo("Audit", "general", columnNumber: 2));

        Expect.Empty(report.Unexpected, $"REQ-6: moving the only section of tab 'details' to column 2 of tab 'general' is what the YAML asked for, so no difference should be Unexpected. {Describe(report)}");
    }

    // ---- a move does not excuse changes the YAML did not ask for ----

    // REQ-5 (boundary): the move must not make the verifier blind to a leak elsewhere. Given Description moved to column 2
    // while the new FormXML also loses the labelwidth of the untouched "General" section, only that leak is Unexpected.
    [Fact]
    public void Verify_SectionMovedAndAnUntouchedSectionAlsoChanged_ReportsOnlyTheUntouchedSectionAsUnexpected()
    {
        var live = TeamLive();
        var yaml = TeamModelOf(live).WithSectionMovedTo("Description", "general", columnNumber: 2);
        var newForm = Patch(live, yaml);
        newForm.Descendants("section").Single(s => (string?)s.Attribute("name") == "General").SetAttributeValue("labelwidth", null);

        var report = FormPatchVerifier.Verify(live, newForm, TeamModelOf(live), yaml);

        var leak = Assert.Single(report.Unexpected);
        Expect.Contains("section[name=General]", leak.Path, $"REQ-5: the dropped labelwidth on 'General' is not part of the move and must stay Unexpected, and be the only Unexpected difference. {Describe(report)}");
    }

    // ---- guards: a genuine add or remove is still classified as it is today ----

    // Guard: the YAML adds a section whose name exists nowhere on the form. Today it is Expected (an ElementAdded at the
    // new section), nothing is Unexpected and nothing is a removal. A fix for REQ-5/REQ-6 must not change that.
    [Fact]
    public void Verify_NewSectionWithANewNameAddedByTheYaml_IsReportedAsAnExpectedAddition()
    {
        var report = VerifyEdit(yaml => yaml.WithSectionAppended(NotesSection(), "general", columnNumber: 2));

        Expect.True(report.Expected.Any(d => d.Kind == FormXmlDifferenceKind.ElementAdded && d.Path.EndsWith("section[name=Notes]", StringComparison.Ordinal)),
            $"Guard: a genuinely new section 'Notes' should be an Expected ElementAdded. {Describe(report)}");
        Expect.Empty(report.Unexpected, $"Guard: adding a new section is what the YAML asked for. {Describe(report)}");
        Expect.Empty(report.WouldRemove, $"Guard: adding a section removes nothing. {Describe(report)}");
    }

    // Guard: the YAML deletes section "Description" and adds nothing. It stays on the form unless removals are allowed,
    // and WouldRemove names it, exactly as today.
    [Fact]
    public void Verify_SectionDeletedFromTheYaml_IsListedAsWouldRemoveAndNothingIsUnexpected()
    {
        var report = VerifyEdit(yaml => yaml.WithoutSection("Description"));

        Expect.True(report.WouldRemove.Any(entry => entry.Contains("section 'Description'", StringComparison.Ordinal)),
            $"Guard: a section deleted from the YAML must still be listed under WouldRemove. {Describe(report)}");
        Expect.Empty(report.Unexpected, $"Guard: keeping the section is not an unexpected change. {Describe(report)}");
    }

    // Guard: with removals allowed, the deleted section is really removed from the new FormXML; that removal is Expected,
    // not mistaken for a move, and WouldRemove still names it.
    [Fact]
    public void Verify_SectionDeletedFromTheYamlWithRemovalsAllowed_ReportsItsRemovalAsExpected()
    {
        var report = VerifyEdit(yaml => yaml.WithoutSection("Description"), allowRemovals: true);

        Expect.True(report.Expected.Any(d => d.Kind == FormXmlDifferenceKind.ElementRemoved && d.Path.EndsWith("section[name=Description]", StringComparison.Ordinal)),
            $"Guard: the deleted section's removal should be an Expected ElementRemoved. {Describe(report)}");
        Expect.Empty(report.Unexpected, $"Guard: the removal is what the YAML asked for. {Describe(report)}");
    }

    // Guard (the one that stops a name-blind fix): "Description" is deleted from column 1 and a *different* section,
    // "Notes", is added to column 2. That is a removal plus an addition, not a move, so WouldRemove must still name
    // "Description" and the new section must still be an Expected addition.
    [Fact]
    public void Verify_OneSectionDeletedAndADifferentlyNamedSectionAddedInAnotherColumn_IsNotTreatedAsAMove()
    {
        var report = VerifyEdit(yaml => yaml.WithoutSection("Description").WithSectionAppended(NotesSection(), "general", columnNumber: 2));

        Expect.True(report.WouldRemove.Any(entry => entry.Contains("section 'Description'", StringComparison.Ordinal)),
            $"Guard: 'Description' is gone from the YAML and 'Notes' is a different section, so it must still be listed under WouldRemove. {Describe(report)}");
        Expect.True(report.Expected.Any(d => d.Kind == FormXmlDifferenceKind.ElementAdded && d.Path.EndsWith("section[name=Notes]", StringComparison.Ordinal)),
            $"Guard: 'Notes' is a genuinely new section. {Describe(report)}");
    }
}
