namespace D365Architect.Commands.Form;

/// <summary>
/// The one sentence that names what is live on a form but missing from the YAML, and was kept because
/// <c>--allow-removals</c> wasn't passed (<see cref="Services.Conversion.FormPatchReport.WouldRemove"/>). Shared by
/// <c>form import</c>'s no-change line and the end-of-run summary, so both describe kept items the same way.
/// </summary>
public static class KeptItemsMessage
{
    /// <summary>
    /// "N item(s) live but missing from the YAML will be kept: a, b — pass --allow-removals to remove them." (or "were kept"
    /// for a real import). Plain text: escape it before printing it as markup.
    /// </summary>
    /// <param name="keptItems">The kept items, as <see cref="Services.Conversion.FormPatchReport.WouldRemove"/> describes them.</param>
    /// <param name="whatIf">True for <c>--whatif</c> ("will be kept"); false for a real import ("were kept").</param>
    public static string Describe(IReadOnlyList<string> keptItems, bool whatIf) =>
        $"{keptItems.Count} item(s) live but missing from the YAML {(whatIf ? "will be kept" : "were kept")}: {string.Join(", ", keptItems)} — pass --allow-removals to remove them.";
}
