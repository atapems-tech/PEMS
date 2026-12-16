namespace PEMS.Application.Common;

/// <summary>
/// SCRUM-1282: the one list of the statuses a letter has (<c>Letter.Status</c>). The rules that name a part of them (<see cref="LetterAccessRules.PreSendStatuses"/>,
/// <see cref="LetterResponseRules.AnsweredChildStatuses"/>, <see cref="LetterResponseRules.FinishedStatuses"/>) take them from here, and every one of them has its dashboard label,
/// the engine text <c>letters.dashboard.{status}</c>. A new status is added here and gets its text in the same change.
/// </summary>
public static class LetterStatuses
{
    public const string Draft = "Draft", PendingApproval = "PendingApproval", ReturnedForRevision = "ReturnedForRevision", Approved = "Approved", Rejected = "Rejected",
        Issued = "Issued", Sent = "Sent", Acknowledged = "Acknowledged", Registered = "Registered", UnderReview = "UnderReview", Referred = "Referred", Closed = "Closed", Archived = "Archived";

    public static readonly IReadOnlyList<string> All =
        [Draft, PendingApproval, ReturnedForRevision, Approved, Rejected, Issued, Sent, Acknowledged, Registered, UnderReview, Referred, Closed, Archived];
}
