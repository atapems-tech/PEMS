namespace PEMS.WorkflowPlatform.Services;

/// <summary>One participant's state at a stage: Pending, Approve, Reject, Comment (or another action of the old engine), and when it was taken.</summary>
public sealed record ApprovalVote(string Status, DateTime? ActionDate);

/// <summary>
/// SCRUM-1304 (E1-B11 of SCRUM-1250): the outcome of a stage from its participants' votes, extracted unchanged from WorkflowRuntimeService.DetermineStageOutcome so that the old engine and the
/// model flows' parallel votes decide the same way. A Comment counts as an approval, any Reject blocks; FirstResponse, MinimumCount and AllApprovalsRequired as before; MandatoryRolesOnly is All.
/// </summary>
public static class ApprovalOutcome
{
    public const string FirstResponse = "FirstResponse", MinimumCount = "MinimumCount", AllApprovalsRequired = "AllApprovalsRequired", MandatoryRolesOnly = "MandatoryRolesOnly";

    /// <summary>The strategies the engine knows. The version validator and the check of a workflow definition read this one list.</summary>
    public static readonly IReadOnlySet<string> Strategies = new HashSet<string>(StringComparer.Ordinal) { AllApprovalsRequired, MandatoryRolesOnly, MinimumCount, FirstResponse };

    /// <summary>
    /// The stage's outcome (Approve, Reject, or for a stage that is not parallel, the last action), or null while it waits. <paramref name="parallel"/> is the old StageType == "Parallel";
    /// a stage with one participant decides by that participant's action.
    /// </summary>
    public static string? Decide(bool parallel, string? strategy, int? minimum, IReadOnlyList<ApprovalVote> votes)
    {
        var pendingCount = votes.Count(x => x.Status == "Pending");

        if (!parallel || votes.Count <= 1)
        {
            if (pendingCount > 0) return null;

            // one reviewer: the stage's outcome is exactly that reviewer's action (Approve, Reject, Skip, Return, ...)
            return votes.OrderByDescending(x => x.ActionDate).First().Status;
        }

        // only a real Reject blocks; a Comment is a soft approval (its text stays in the history)
        var rejectedCount = votes.Count(x => x.Status == "Reject");
        var approvedCount = votes.Count(x => x.Status == "Approve" || x.Status == "Comment");

        switch (strategy)
        {
            case FirstResponse:
                return rejectedCount > 0 ? "Reject" : (approvedCount > 0 ? "Approve" : null);

            case MinimumCount:
                var minRequired = minimum ?? votes.Count;
                if (rejectedCount > 0) return "Reject";
                return approvedCount >= minRequired ? "Approve" : (pendingCount == 0 ? "Reject" : null);

            case AllApprovalsRequired:
            case MandatoryRolesOnly:   // phase A: the same as AllApprovalsRequired
            default:
                if (pendingCount > 0) return null;
                return rejectedCount > 0 ? "Reject" : "Approve";
        }
    }
}
