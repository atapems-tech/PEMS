using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;

namespace PEMS.Web.Api.V1;

/// <summary>What the API of a model answers when the engine refuses.</summary>
internal static class ModelProblems
{
    public static IActionResult Of(DataResult refused) => refused.Status switch
    {
        DataStatus.Forbidden => ApiProblem.Forbidden(),
        DataStatus.Invalid => ApiProblem.Validation([new ApiFieldError("/filter", "invalid-query", null, refused.Error)]),
        _ => ApiProblem.NotFound(),
    };

    public static IActionResult Of(StepRefusal refused) => refused switch
    {
        StepRefusal.Unknown => ApiProblem.NotFound(),
        StepRefusal.OtherStatus => ApiProblem.Conflict("other-status", "The step does not leave the present status of the record."),
        _ => ApiProblem.Forbidden(),
    };

    /// <summary><paramref name="bodiless"/>: the request had no values to correct, so a refusal is a conflict with the stored record.</summary>
    public static IActionResult Of(Definitions.ActionResult refused, bool bodiless = false) => refused.Status switch
    {
        ActionStatus.StepUpRequired => ApiProblem.ConfirmSignIn(refused.StepUpOptionsJson, Said(refused.Outcome?.Reason)),
        ActionStatus.Forbidden => ApiProblem.Forbidden(Said(refused.Outcome?.Reason)),
        ActionStatus.Refused => Of(refused.Outcome!, bodiless),
        _ => ApiProblem.NotFound(),
    };

    private static IActionResult Of(ActionOutcome refused, bool bodiless)
    {
        bool Is(TranslatableText text) => text.Equals(refused.FormError);
        if (Is(RefusalTexts.NotPermitted)) return ApiProblem.Forbidden();
        if (Is(RefusalTexts.Gone)) return ApiProblem.NotFound();
        if (Is(RefusalTexts.Stale)) return ApiProblem.PreconditionFailed();
        if (Is(RefusalTexts.InUse)) return ApiProblem.Conflict("in-use", Said(refused.Reason));
        if (Is(RefusalTexts.Exists)) return ApiProblem.Conflict("exists", Said(refused.Reason));
        return bodiless ? ApiProblem.Conflict(ErrorShape.RefusedCode, Said(refused.Reason)) : ApiProblem.Validation(ErrorShape.FromOutcome(refused, ModelApi.Culture));
    }

    private static string? Said(TranslatableText? text) => text?.Resolve(CultureInfo.CurrentUICulture);
}
