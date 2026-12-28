using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Application.Common;

/// <summary>Which acts of a flow need a reason: those with a text <c>workflowReason.{act}</c> among the engine texts.</summary>
public static class WorkflowActionRules
{
    public static bool ActionRequiresReason(string? actionType) => DefaultTexts.Shipped("workflowReason." + actionType) is not null;

    public static string? ValidateAction(string? actionType, string? reason)
        => ActionRequiresReason(actionType) && string.IsNullOrWhiteSpace(reason)
            ? EngineWords.Say(System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa", "workflowReason." + actionType) : null;

    public static string? Normalize(string? reason) => string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
}
