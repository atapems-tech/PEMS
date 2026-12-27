using PEMS.Application.Definitions;

namespace PEMS.Application.Common;

/// <summary>تنها محل تعریف «کدام اقدام/وضعیت دلیل الزامی دارد».</summary>
public static class WorkflowActionRules
{
    private static readonly HashSet<string> ReasonActions = new(StringComparer.Ordinal) { "Reject", "Cancel", "Hold", "Return" };

    /// <summary>اقدام گردش‌کار (Reject/Cancel/Hold/Return) دلیل الزامی دارد.</summary>
    public static bool ActionRequiresReason(string? actionType) => actionType != null && ReasonActions.Contains(actionType);

    public static string? ValidateAction(string? actionType, string? reason)
        => ActionRequiresReason(actionType) && string.IsNullOrWhiteSpace(reason)
            ? EngineWords.Say(System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa", "workflowReason." + actionType) : null;

    public static string? Normalize(string? reason) => string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
}
