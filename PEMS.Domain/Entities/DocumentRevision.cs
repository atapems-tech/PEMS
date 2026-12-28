using System.ComponentModel.DataAnnotations;

namespace PEMS.Domain.Entities;

public class DocumentRevision
{
    [Key]
    public int RevisionId { get; set; }


    public int DocumentId { get; set; }

    public EngineeringDocument? Document { get; set; }



    public string RevisionNo { get; set; } = "00";


    public string? PreviousRevisionNo { get; set; }



    // Draft / Review / Approved / Rejected
    public string Status { get; set; } = "Draft";



    public string? IssuePurpose { get; set; }



    public string? Comment { get; set; }



    public DateTime RevisionDate { get; set; }
        = DateTime.Now;



    public int? PreparedById { get; set; }

    public Employee? PreparedBy { get; set; }



    public int? CheckedById { get; set; }

    public Employee? CheckedBy { get; set; }



    public int? ApprovedById { get; set; }

    public Employee? ApprovedBy { get; set; }


    public string? Reason { get; set; }

    public string? ChangeDescription { get; set; }

    public string? VendorComment { get; set; }

    public int? ReviewerId { get; set; }
    public Employee? Reviewer { get; set; }

    public int? CreatedById { get; set; }
    public Employee? CreatedBy { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public DateTime? IssuedDate { get; set; }

    public DateTime? EffectiveDate { get; set; }

    public int? SupersededRevisionId { get; set; }
    public DocumentRevision? SupersededRevision { get; set; }

    public string? AIRevisionSummary { get; set; }


    public bool IsActive { get; set; } = true;

    public ICollection<DocumentAttachment> Attachments { get; set; } = new List<DocumentAttachment>();

    // پیش از این، پاسخ کارفرما فقط روی EngineeringDocument.ClientApprovalStatus ثبت می‌شد - نه مخصوص یک رویژن - و هنگام ساخت رویژن جدید هرگز پاک نمی‌شد، پس
    // رویژن تازه (بدون بازبینی) به‌اشتباه تاییدشده نشان داده می‌شد. حالا حقیقت مرجع همین‌جاست؛ فیلدهای هم‌نام روی Document فقط یک Cache از آخرین رویژن هستند
    // و روی ساخت رویژن جدید پاک می‌شوند.

    public string? ClientReviewStatus { get; set; }

    public string? ClientReviewComment { get; set; }

    public DateTime? ClientReviewDate { get; set; }

    public int? ClientReviewLetterId { get; set; }
    public Letter? ClientReviewLetter { get; set; }
}