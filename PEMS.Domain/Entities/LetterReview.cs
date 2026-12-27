using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

/// <summary>The decision of a reviewer (approve, return, reject): may the letter go on? LetterReferral is another thing: sent for information or action.
/// Every decision is a new row, so the table is its own history. Snapshot is filled only for a return: the text the reviewer saw, before the author edits
/// it.</summary>
public class LetterReview : BaseEntity
{
    public int LetterReviewId { get; set; }

    public int LetterId { get; set; }
    public Letter? Letter { get; set; }

    // بدون Navigation/FK - همون قرارداد Letter.RegisteredById/ApprovedById (ApplicationUserId)
    public int? ReviewerUserId { get; set; }

    // Approved, ReturnedForRevision, Rejected
    public string Decision { get; set; } = string.Empty;

    public string? Comment { get; set; }

    // فقط برای ReturnedForRevision پر می‌شود - محتوایی که بازبین در همین لحظه دیده است
    public string? PreviousSubjectSnapshot { get; set; }
    public string? PreviousBodySnapshot { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public bool IsActive { get; set; } = true;
}
