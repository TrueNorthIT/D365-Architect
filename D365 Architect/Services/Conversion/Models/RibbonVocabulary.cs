using D365Architect.Services.Schema;

namespace D365Architect.Services.Conversion.Models;

/// <summary>
/// The fixed value sets the ribbon YAML accepts, taken from the vendored ribbon
/// schema (<c>Resources/FormXmlSchema/RibbonTypes.xsd</c>, Microsoft's Schemas.zip
/// 9.0.0.2090) rather than typed out again: each list names the XSD simple type it
/// copies. Read by <see cref="Schema.SchemaEnumAttribute"/> for the JSON Schema and
/// by validation, so the two can't disagree.
/// </summary>
public static class RibbonVocabulary
{
    /// <summary><see cref="RibbonButton.Type"/> values. "button" is the default and is omitted on export.</summary>
    public static IReadOnlyList<string> ButtonTypes { get; } = ["button", "flyout", "split"];

    /// <summary>XSD <c>FormStateRuleType/@State</c>.</summary>
    public static IReadOnlyList<string> FormStates { get; } = ["Create", "Existing", "ReadOnly", "Disabled", "BulkEdit"];

    /// <summary>XSD <c>FormTypeRuleType/@Type</c>.</summary>
    public static IReadOnlyList<string> FormTypes { get; } = ["Main", "Preview", "AppointmentBook", "Dashboard", "Quick", "QuickCreate", "Card", "MainInteractionCentric"];

    /// <summary>XSD <c>CrmClientTypeRuleType/@Type</c>.</summary>
    public static IReadOnlyList<string> ClientTypes { get; } = ["Web", "Outlook"];

    /// <summary>XSD <c>CommandClientTypeRuleType/@Type</c>.</summary>
    public static IReadOnlyList<string> CommandClientTypes { get; } = ["Modern", "Refresh", "Legacy"];

    /// <summary>XSD <c>AppliesToType</c>.</summary>
    public static IReadOnlyList<string> AppliesTo { get; } = ["PrimaryEntity", "SelectedEntity"];

    /// <summary>XSD <c>PrivilegeTypeType</c>.</summary>
    public static IReadOnlyList<string> PrivilegeTypes { get; } = ["Create", "Read", "Write", "Delete", "Assign", "Share", "Append", "AppendTo"];

    /// <summary>XSD <c>PrivilegeDepthType</c>.</summary>
    public static IReadOnlyList<string> PrivilegeDepths { get; } = ["None", "Basic", "Local", "Deep", "Global"];

    /// <summary>XSD <c>OrganizationSettingRuleType/@Setting</c>.</summary>
    public static IReadOnlyList<string> OrganizationSettings { get; } = ["IsSharepointEnabled", "IsSOPIntegrationEnabled", "IsFiscalCalendarDefined", "IsReadFormModeDefined", "IsBPFEntityCustomizationFeatureEnabled"];

    /// <summary>
    /// XSD <c>CrmParameterValue</c> (the unnamed form used by JavaScript actions and custom
    /// rules), each with the text an editor shows beside it. Descriptions follow
    /// https://learn.microsoft.com/power-apps/developer/model-driven-apps/pass-data-page-parameter-ribbon-actions ;
    /// a value that page doesn't describe says so rather than guessing.
    /// </summary>
    public static IReadOnlyList<SchemaSuggestion> CrmParameters { get; } =
    [
        new("PrimaryEntityTypeCode", NotDescribedPageValue),
        new("PrimaryEntityTypeName", "Logical name of the current record's table. Form."),
        new("PrimaryItemIds", "Ids of all rows shown in the home grid. Home grid."),
        new("FirstPrimaryItemId", "Id of the current record. Form."),
        new("PrimaryControl", "The form context (formContext). Form."),
        new("PrimaryControlId", NotDescribedPageValue),
        new("SelectedEntityTypeCode", NotDescribedPageValue),
        new("SelectedEntityTypeName", NotDescribedPageValue),
        new("FirstSelectedItemId", NotDescribedPageValue),
        new("SelectedControl", "The grid context of the home grid or subgrid. Grids."),
        new("SelectedControlSelectedItemCount", "Number of selected rows. Grids."),
        new("SelectedControlSelectedItemIds", "Ids of the selected rows. Grids."),
        new("SelectedControlSelectedItemReferences", "Entity references of the selected rows (mainly for URLs). Grids."),
        new("SelectedControlAllItemCount", "Number of rows in the grid. Grids."),
        new("SelectedControlAllItemIds", "Ids of every row in the grid. Grids."),
        new("SelectedControlAllItemReferences", "Entity references of every row (mainly for URLs). Grids."),
        new("SelectedControlUnselectedItemCount", "Number of rows not selected. Grids."),
        new("SelectedControlUnselectedItemIds", "Ids of the rows not selected. Grids."),
        new("SelectedControlUnselectedItemReferences", "Entity references of the rows not selected (mainly for URLs). Grids."),
        new("OrgName", "The organisation's name."),
        new("OrgLcid", "The organisation's language code (LCID)."),
        new("UserLcid", "The user's language code (LCID)."),
        new("CommandProperties", "Details of the event the ribbon control raised. Form and grids."),
    ];

    /// <summary>The names in <see cref="CrmParameters"/>, in the same order.</summary>
    public static IReadOnlyList<string> CrmParameterValues { get; } = [.. CrmParameters.Select(parameter => parameter.Value)];

    private const string NotDescribedPageValue = "Page value; not described on Microsoft's page-parameter documentation.";
}
