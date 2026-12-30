using Microsoft.AspNetCore.Mvc;
using PEMS.Application.Definitions;
using PEMS.Persistence.Services;

namespace PEMS.Web.Api.V1;

/// <summary>What the definition API answers when the store or the publish guard refuses.</summary>
internal static class DefinitionProblems
{
    public static IActionResult Of<T>(DefinitionOutcome<T> refused) => refused.Failure switch
    {
        DefinitionFailure.NotFound => ApiProblem.Build(404, refused.Code ?? "not-found", "The resource was not found."),
        DefinitionFailure.Concurrency => ApiProblem.PreconditionFailed(),
        DefinitionFailure.Conflict => ApiProblem.Conflict(refused.Code ?? "conflict"),
        DefinitionFailure.Invalid => ApiProblem.Validation((refused.Errors ?? []).Select(e => new ApiFieldError(e.Pointer, e.Code, e.MessageKey, e.Message))
            .ToList()),
        _ => ApiProblem.Server(),
    };

    /// <summary>What stops a publish or a rollback, each with its pointer.</summary>
    public static IActionResult Of(ImpactReport blocked) => ApiProblem.Validation(blocked.Items.Where(i => i.Severity == "blocked")
        .Select(i => new ApiFieldError(i.Path, "impact-blocked", "Def_Err_Impact", i.Message)).ToList());

    /// <summary>Null when the draft was published.</summary>
    public static IActionResult? Of(GuardedPublish result) => result.Stage switch
    {
        PublishStages.Blocked => Of(result.Report),
        PublishStages.NeedsSecondApprover => ApiProblem.Build(409, "second-approver-required", "A second approver is required.", detail: result.Reason),
        PublishStages.NeedsAcknowledgement => ApiProblem.Build(409, "breaking-changes-not-acknowledged", "The change has warnings.",
            detail: result.Reason + " Publish again with acknowledge=true to go on."),
        PublishStages.Failed => Of(result.Outcome!),
        PublishStages.RolledBack => ApiProblem.Build(409, "auto-rolled-back",
            "The published version failed the smoke check and the previous version was published again.", detail: result.Reason),
        PublishStages.RollbackStopped => ApiProblem.Build(409, "smoke-check-failed",
            "The published version failed the smoke check and could not be rolled back automatically.", detail: result.Reason),
        _ => null,
    };
}
