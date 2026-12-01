using System.Xml.Linq;
using D365Architect.Services.Conversion.Models;

namespace D365Architect.Tests.TestSupport;

/// <summary>
/// A two-column live form modelled on the system Team main form, for the section-move tests (issue #102). Tab
/// "general" has a 34% column holding sections "General" and "Description" and a 66% column holding "TeamMembers";
/// tab "details" is a second tab to move a section into. The section, cell and control ids, the attributes and the
/// subgrid are copied from the Team form as it exports from a real environment (the Description section is
/// {510EDF68-06A4-4C18-8DE1-150251BD0A19}); the "General" section is cut down to one field and "details" is invented,
/// because neither matters to a move. A fresh tree per call.
/// </summary>
internal static class TeamFormFixtures
{
    public const string TeamFormName = "Team";
    public static readonly Guid TeamFormId = new("7ba7fac1-1418-4335-935f-f7f8dfd73fcc");

    public static XElement TeamLive() => XElement.Parse("""
        <form>
          <tabs>
            <tab name="general" id="{8D5A7A3C-4B6E-4F43-9C61-6A3E5B2F7001}" IsUserDefined="0" verticallayout="true" showlabel="true" expanded="true">
              <labels><label description="General" languagecode="1033" /></labels>
              <columns>
                <column width="34%">
                  <sections>
                    <section name="General" showlabel="false" showbar="false" id="{DC61780B-91D3-43C4-90F8-BE6F1EACD317}" IsUserDefined="0" labelwidth="100">
                      <labels><label description="GENERAL" languagecode="1033" /></labels>
                      <rows>
                        <row>
                          <cell id="{4A0F1C52-7E20-4C3B-8A1D-2D5E9B1C0A01}" showlabel="true" locklevel="0">
                            <labels><label description="Team Name" languagecode="1033" /></labels>
                            <control id="name" classid="{4273EDBD-AC1D-40d3-9FB2-095C621B552D}" datafieldname="name" />
                          </cell>
                        </row>
                      </rows>
                    </section>
                    <section name="Description" showlabel="false" showbar="false" locklevel="0" id="{510EDF68-06A4-4C18-8DE1-150251BD0A19}" IsUserDefined="0" layout="varwidth" columns="1" labelwidth="115" celllabelalignment="Left" celllabelposition="Top">
                      <labels><label description="DESCRIPTION" languagecode="1033" /></labels>
                      <rows>
                        <row>
                          <cell id="{BD50EAB1-25F3-464D-ADAB-FEFAE73F6F96}" showlabel="true" locklevel="0">
                            <labels><label description="Description" languagecode="1033" /></labels>
                            <control id="description" classid="{E0DECE4B-6FC8-4a8f-A065-082708572369}" datafieldname="description" />
                          </cell>
                        </row>
                      </rows>
                    </section>
                  </sections>
                </column>
                <column width="66%">
                  <sections>
                    <section name="TeamMembers" showlabel="false" showbar="false" locklevel="0" id="{D5F76F10-BA8B-4309-8FED-5B6B0238533D}" IsUserDefined="0" layout="varwidth" columns="1" labelwidth="115" celllabelalignment="Left" celllabelposition="Top">
                      <labels><label description="TEAM MEMBERS" languagecode="1033" /></labels>
                      <rows>
                        <row>
                          <cell id="{B8D227A6-18AB-486E-8084-81E26E44B821}" showlabel="true" auto="false" rowspan="14" colspan="1">
                            <labels><label description="MEMBERS" languagecode="1033" /></labels>
                            <control id="Members" classid="{E7A81278-8635-4d9e-8D4D-59480B391C5B}">
                              <parameters>
                                <ViewId>{30CE6879-6B7A-E211-8976-00155D89AC0C}</ViewId>
                                <IsUserView>false</IsUserView>
                                <RelationshipName>teammembership_association</RelationshipName>
                                <TargetEntityType>systemuser</TargetEntityType>
                                <AutoExpand>Fixed</AutoExpand>
                                <EnableQuickFind>true</EnableQuickFind>
                                <EnableViewPicker>true</EnableViewPicker>
                                <EnableJumpBar>true</EnableJumpBar>
                                <ChartGridMode>Grid</ChartGridMode>
                                <VisualizationId />
                                <IsUserChart>false</IsUserChart>
                                <EnableChartPicker>false</EnableChartPicker>
                                <RecordsPerPage>10</RecordsPerPage>
                                <RelationshipRoleOrdinal>1</RelationshipRoleOrdinal>
                                <ViewIds />
                              </parameters>
                            </control>
                          </cell>
                        </row>
                      </rows>
                    </section>
                  </sections>
                </column>
              </columns>
            </tab>
            <tab name="details" id="{8D5A7A3C-4B6E-4F43-9C61-6A3E5B2F7002}" IsUserDefined="0" verticallayout="true" showlabel="true">
              <labels><label description="Details" languagecode="1033" /></labels>
              <columns>
                <column width="100%">
                  <sections>
                    <section name="Audit" showlabel="false" showbar="false" locklevel="0" id="{3B7C2E10-5D4A-4E8B-9F21-7C1A6D0E5B03}" IsUserDefined="0" layout="varwidth" columns="1" labelwidth="115" celllabelalignment="Left" celllabelposition="Top">
                      <labels><label description="AUDIT" languagecode="1033" /></labels>
                      <rows>
                        <row>
                          <cell id="{6E1D9A44-2C7B-4B50-8E3F-0A9D5C7B1E04}" showlabel="true" locklevel="0">
                            <labels><label description="Created On" languagecode="1033" /></labels>
                            <control id="createdon" classid="{5B773807-9FB2-42DB-97C3-7A91EFF8ADFF}" datafieldname="createdon" disabled="true" />
                          </cell>
                        </row>
                      </rows>
                    </section>
                  </sections>
                </column>
              </columns>
            </tab>
          </tabs>
        </form>
        """);

    /// <summary>The model <c>form export</c> would write for <paramref name="form"/>, with the Team form's name, entity and id.</summary>
    public static FormDefinition TeamModelOf(XElement form) =>
        FormPatchFixtures.ModelOf(form, TeamFormName, "team", TeamFormId);

    // ---- editing the YAML the way a person does: cutting a section from one place and pasting it in another ----

    /// <summary>
    /// The YAML after cutting <paramref name="sectionName"/> out of where it is and pasting it at the end of column
    /// <paramref name="columnNumber"/> (1-based) of tab <paramref name="tabName"/>. Name, label and controls are unchanged.
    /// </summary>
    public static FormDefinition WithSectionMovedTo(this FormDefinition form, string sectionName, string tabName, int columnNumber)
    {
        var section = form.Tabs.SelectMany(tab => tab.Columns).SelectMany(column => column.Sections).Single(s => s.Name == sectionName);

        return form.With(nameof(FormDefinition.Tabs), form.Tabs.Select(tab =>
            tab.With(nameof(FormTab.Columns), tab.Columns.Select((column, index) =>
            {
                var sections = column.Sections.Where(s => s.Name != sectionName).ToList();
                if (tab.Name == tabName && index == columnNumber - 1)
                {
                    sections.Add(section);
                }

                return column.With(nameof(FormColumn.Sections), sections);
            }).ToList())).ToList());
    }

    /// <summary>The YAML after deleting <paramref name="sectionName"/> altogether.</summary>
    public static FormDefinition WithoutSection(this FormDefinition form, string sectionName) =>
        form.With(nameof(FormDefinition.Tabs), form.Tabs.Select(tab =>
            tab.With(nameof(FormTab.Columns), tab.Columns.Select(column =>
                column.With(nameof(FormColumn.Sections), column.Sections.Where(s => s.Name != sectionName).ToList())).ToList())).ToList());

    /// <summary>The YAML after adding <paramref name="section"/> at the end of column <paramref name="columnNumber"/> (1-based) of tab <paramref name="tabName"/>.</summary>
    public static FormDefinition WithSectionAppended(this FormDefinition form, FormSection section, string tabName, int columnNumber) =>
        form.With(nameof(FormDefinition.Tabs), form.Tabs.Select(tab => tab.Name != tabName
            ? tab
            : tab.With(nameof(FormTab.Columns), tab.Columns.Select((column, index) => index != columnNumber - 1
                ? column
                : column.With(nameof(FormColumn.Sections), column.Sections.Append(section).ToList())).ToList())).ToList());

    /// <summary>A new section with one field, named differently from every section on the Team form.</summary>
    public static FormSection NotesSection() => new()
    {
        Name = "Notes",
        Label = "NOTES",
        Controls = [new FormControl { Id = "notes", Field = "notes", Label = "Notes", Control = "MultilineText" }],
    };

    // ---- looking at the written FormXML ----

    /// <summary>The tab name and 1-based column number holding every section called <paramref name="sectionName"/>, as "tab/column" (one entry per occurrence).</summary>
    public static IReadOnlyList<string> WhereIs(XElement form, string sectionName) =>
        form.Descendants("section").Where(s => (string?)s.Attribute("name") == sectionName)
            .Select(section =>
            {
                var column = section.Ancestors("column").First();
                var tab = section.Ancestors("tab").First();
                return $"{(string?)tab.Attribute("name")}/{column.Parent!.Elements("column").ToList().IndexOf(column) + 1}";
            }).ToList();
}
