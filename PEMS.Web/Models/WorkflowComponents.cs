using PEMS.UI.Abstractions;

namespace PEMS.Web.Models;

/// <summary>SCRUM-58: how a page shows an act of a flow (<see cref="Definitions.FlowTransition.Action"/>): its button and its line in the history.
/// Pure.</summary>
public static class WorkflowComponents
{
    private static readonly Dictionary<string, (string En, string Fa, string Tone)> Described = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Approve"] = ("Approved", "تأیید شد", "success"),
        ["Reject"] = ("Rejected", "رد شد", "danger"),
        ["Return"] = ("Returned", "برگشت داده شد", "warning"),
        ["Skip"] = ("Skipped", "رد شد (رفع نیاز)", "neutral"),
        ["Submit"] = ("Submitted", "ارسال شد", "info"),
        ["Cancel"] = ("Cancelled", "لغو شد", "danger"),
        ["Reopen"] = ("Reopened", "بازگشایی شد", "warning"),
        ["Start"] = ("Started", "شروع شد", "info"),
        ["Migrate"] = ("Goes on in the record", "در خود رکورد ادامه دارد", "info"),
    };

    /// <summary>The line of an act that was taken; an act without a text of its own shows its name.</summary>
    public static (string Title, string Tone) Taken(string action, bool fa)
        => Described.TryGetValue(action, out var a) ? (fa ? a.Fa : a.En, a.Tone) : (action, "neutral");

    /// <summary>The tone of the button of an act.</summary>
    public static string Tone(string action)
        => action.ToLowerInvariant() switch { "approve" or "submit" or "start" => "success", "reject" or "cancel" => "danger",
            "return" or "reopen" => "warning", _ => "primary" };

    /// <summary>What the button of an act asks before it is taken; null for one that asks nothing.</summary>
    public static TranslatableText? Question(string? action)
        => action is "Reject" or "Cancel"
            ? TranslatableText.Of(("en", "This cannot be undone. Continue?"), ("fa", "این کار برگشت‌پذیر نیست. ادامه می‌دهید؟")) : null;
}
