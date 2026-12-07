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

    /// <summary>XSD <c>CrmParameterValue</c> (the unnamed form used by JavaScript actions and custom rules).</summary>
    public static IReadOnlyList<string> CrmParameterValues { get; } =
    [
        "PrimaryEntityTypeCode", "PrimaryEntityTypeName", "PrimaryItemIds", "FirstPrimaryItemId", "PrimaryControl", "PrimaryControlId",
        "SelectedEntityTypeCode", "SelectedEntityTypeName", "FirstSelectedItemId", "SelectedControl",
        "SelectedControlSelectedItemCount", "SelectedControlSelectedItemIds", "SelectedControlSelectedItemReferences",
        "SelectedControlAllItemCount", "SelectedControlAllItemIds", "SelectedControlAllItemReferences",
        "SelectedControlUnselectedItemCount", "SelectedControlUnselectedItemIds", "SelectedControlUnselectedItemReferences",
        "OrgName", "OrgLcid", "UserLcid", "CommandProperties",
    ];
}
