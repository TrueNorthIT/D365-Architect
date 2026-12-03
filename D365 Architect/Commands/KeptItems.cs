namespace D365Architect.Commands;

/// <summary>What one import kept for want of <c>--allow-removals</c>, for the end-of-run summary.</summary>
/// <param name="Subject">What the items belong to, the heading in <c>solution import</c>'s summary (e.g. <c>form 'Account' on 'account'</c>).</param>
/// <param name="Message">The complete line listing the kept items (see <c>Form.KeptItemsMessage</c>). Plain text, not markup.</param>
public sealed record KeptItems(string Subject, string Message);
