namespace D365Architect.Services.Conversion;

/// <summary>
/// The systemform <c>formpresentation</c> option set (0 ClassicForm, 1 AirForm, 2 ConvertedICForm, per
/// https://learn.microsoft.com/power-apps/developer/data-platform/reference/entities/systemform) and the rule for
/// what <see cref="Models.FormDefinition.FormPresentation"/> means when it is left out of the YAML.
///
/// The default depends on the form's type. Main, quick view, quick create and card forms default to AirForm (1),
/// because that is what the maker portal creates them as: a main form created in the portal came back with
/// <c>formpresentation</c> 1, and the unmanaged forms of those types in a sandbox environment are mostly 1. Every
/// other type (dashboards, dialogs, task flow forms and so on) defaults to ClassicForm (0), which is what every one
/// of those forms in the same environment had. For those four types this deliberately departs from the column's
/// documented default value of 0, so that a form this tool creates matches a form a maker creates by hand.
/// </summary>
internal static class FormPresentations
{
    /// <summary>The <c>formpresentation</c> value for a classic form.</summary>
    public const int ClassicForm = 0;

    /// <summary>The <c>formpresentation</c> value for a modern (Unified Interface) form.</summary>
    public const int AirForm = 1;

    /// <summary>The <c>formpresentation</c> value for a converted Interactive-centric form.</summary>
    public const int ConvertedICForm = 2;

    private static readonly IReadOnlyDictionary<int, string> NamesByValue = new Dictionary<int, string>
    {
        [ClassicForm] = nameof(ClassicForm),
        [AirForm] = nameof(AirForm),
        [ConvertedICForm] = nameof(ConvertedICForm),
    };

    /// <summary>The systemform <c>type</c> values whose omitted presentation is AirForm: 2 Main, 6 Quick View Form, 7 Quick Create, 11 Card.</summary>
    private static readonly IReadOnlySet<int> AirFormByDefaultTypes = new HashSet<int> { 2, 6, 7, 11 };

    /// <summary>The presentation an omitted <c>formPresentation</c> means for a form of <paramref name="formType"/>.</summary>
    public static int DefaultFor(int formType) => AirFormByDefaultTypes.Contains(formType) ? AirForm : ClassicForm;

    /// <summary>The option-set name for <paramref name="formPresentation"/>, or the number itself when it has none.</summary>
    public static string Label(int formPresentation) => NamesByValue.GetValueOrDefault(formPresentation, formPresentation.ToString());

    /// <summary>
    /// What export writes for a live <paramref name="formPresentation"/>: null when the column was not returned or
    /// equals the default for <paramref name="formType"/>, otherwise its <see cref="Label"/>.
    /// </summary>
    public static string? LabelOrNull(int? formPresentation, int formType) =>
        formPresentation is not { } value || value == DefaultFor(formType) ? null : Label(value);

    /// <summary>
    /// The <c>formpresentation</c> value <paramref name="formPresentation"/> stands for on a form of
    /// <paramref name="formType"/>: the type's default when null, an option-set name matched case-insensitively, or
    /// the bare number export writes for a value with no name. Anything else is refused, naming the value.
    /// </summary>
    /// <exception cref="InvalidDataException">The value is neither a known name nor a number.</exception>
    public static int Resolve(string? formPresentation, int formType, string formName)
    {
        if (formPresentation is null)
        {
            return DefaultFor(formType);
        }

        foreach (var (value, name) in NamesByValue)
        {
            if (string.Equals(name, formPresentation, StringComparison.OrdinalIgnoreCase))
            {
                return value;
            }
        }

        if (int.TryParse(formPresentation, out var number))
        {
            return number;
        }

        throw new InvalidDataException($"Form '{formName}' has formPresentation '{formPresentation}', which isn't a Dataverse form presentation. Use one of {string.Join(", ", NamesByValue.Values.Select(name => $"'{name}'"))}, or leave 'formPresentation' out for the default for the form's type.");
    }
}
