using System.ComponentModel.DataAnnotations;
using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class Letter : BaseEntity
{
    public int LetterId { get; set; }

    // Incoming, Outgoing, Internal
    public string LetterType { get; set; } = string.Empty;

    public string LetterNumber { get; set; } = string.Empty;

    public DateTime LetterDate { get; set; } = DateTime.Now;

    public string? Sender { get; set; }

    public string? Receiver { get; set; }

    public int? ReceiverDepartmentId { get; set; }
    public Department? ReceiverDepartment { get; set; }

    public int? ReceiverEmployeeId { get; set; }
    public Employee? ReceiverEmployee { get; set; }

    public string Subject { get; set; } = string.Empty;

    public string? Body { get; set; }

    // Low, Normal, High, Urgent
    public string Priority { get; set; } = "Normal";

    // Public, Internal, Confidential, Restricted, HighlyConfidential
    public string ConfidentialityLevel { get; set; } = "Internal";

    public int? ProjectId { get; set; }
    public Project? Project { get; set; }

    public int? DisciplineId { get; set; }
    public Discipline? Discipline { get; set; }

    public int? RelatedDocumentId { get; set; }
    public Document? RelatedDocument { get; set; }

    public int? RelatedMRId { get; set; }
    public MaterialRequisition? RelatedMR { get; set; }

    // Incoming: Registered, UnderReview, Referred, Closed Outgoing: Draft, PendingApproval, Approved, Rejected, Issued Internal: Sent, Acknowledged, Closed
    public string Status { get; set; } = "Registered";

    public int? RegisteredById { get; set; }

    public DateTime? ApprovedDate { get; set; }
    public int? ApprovedById { get; set; }

    public int? ParentLetterId { get; set; }
    public Letter? ParentLetter { get; set; }

    public DateTime? IssuedDate { get; set; }

    public DateTime? ClosedDate { get; set; }

    public string? SignedByName { get; set; }
    public DateTime? SignedDate { get; set; }

    public int? ReturnedByUserId { get; set; }
    public DateTime? ReturnedDate { get; set; }
    public string? ReturnReason { get; set; }

    public int? RejectedByUserId { get; set; }
    public DateTime? RejectedDate { get; set; }
    public string? RejectReason { get; set; }

    public int RevisionCount { get; set; }

    public bool ResponseRequired { get; set; }

    public DateTime? ResponseDueDate { get; set; }

    // ---- بازطراحی مکاتبات داخلی (Formal Internal Letter) ----
    // نوع محتوایی نامه (Information, Request, Instruction, Approval, Recommendation, Notice, StatusReport) - جدا از LetterType
    // که «جهت» نامه است (Incoming/Outgoing/Internal).
    [MaxLength(30)]
    public string? Category { get; set; }

    [MaxLength(100)]
    public string? ReferenceNumber { get; set; }

    // بلوک فرستنده به‌صورت «عکس لحظه‌ای» (Snapshot) در زمان نوشتن: ارتقای بعدیِ سمت/انتقال دپارتمان فرستنده نباید متن نامه‌ی قبلاً صادرشده را عوض کند.
    public int? SenderEmployeeId { get; set; }

    [MaxLength(150)]
    public string? SenderTitle { get; set; }

    public int? SenderDepartmentId { get; set; }

    public int? RelatedDepartmentId { get; set; }

    public bool ApprovalRequired { get; set; }

    public DateTime? ArchivedDate { get; set; }

    [MaxLength(100)]
    public string? SenderReference { get; set; }

    public DateTime? DocumentDate { get; set; }

    public DateTime? ReceivedDate { get; set; }

    [MaxLength(30)]
    public string? ReceiptChannel { get; set; }

    public int? CorrespondentPartyId { get; set; }
    public CorrespondentParty? CorrespondentParty { get; set; }

    public int? ContractId { get; set; }
    public Contract? Contract { get; set; }

    public bool IsReferral { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public ICollection<DocumentAttachment> Attachments { get; set; } = new List<DocumentAttachment>();

    public ICollection<LetterReferral> Referrals { get; set; } = new List<LetterReferral>();

    public ICollection<LetterLink> Links { get; set; } = new List<LetterLink>();
}
