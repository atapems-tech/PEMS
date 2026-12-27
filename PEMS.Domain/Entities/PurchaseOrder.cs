using System.ComponentModel.DataAnnotations;
using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class PurchaseOrder : BaseEntity
{
    [Key]
    public int PoId { get; set; }

    public string PoNumber { get; set; } = string.Empty;

    public int ProjectId { get; set; }
    public Project? Project { get; set; }

    public int VendorId { get; set; }
    public Vendor? Vendor { get; set; }

    // در صورت وجود قرارداد رسمی (اختیاری - در بسیاری از PO های واقعی هنوز ثبت نشده)
    public int? ContractId { get; set; }
    public Contract? Contract { get; set; }

    public string? Description { get; set; }

    public decimal? Value { get; set; }

    public string? Currency { get; set; } = "USD";

    // Draft, Issued, Closed, Cancelled
    // پیش‌فرض Issued برای سازگاری با داده‌ی قدیمی و مسیرهای Import حفظ شده؛ PO های دستی جدید
    // توسط the action po-create of the model core.purchase-order با Draft ساخته می‌شوند و فقط با IssueAsync (مجوز
    // Approve + SoD) به Issued می‌روند.
    public string Status { get; set; } = "Issued";

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    /// <summary>The MR the lines came from (the pre-procurement path); null for imported or legacy POs.</summary>
    public int? MaterialRequisitionId { get; set; }
    public MaterialRequisition? MaterialRequisition { get; set; }

    public DateTime? SubmittedAt { get; set; }
    public string? SubmittedByUserName { get; set; }

    /// <summary>The authority rule matched at submission; null while the responsible is not set.</summary>
    public int? AuthorityRuleId { get; set; }
    public string? ApproverRole { get; set; }

    public DateTime? ApprovedAt { get; set; }
    public string? ApprovedByUserName { get; set; }

    /// <summary>Reason of the last rejection (the PO is back in Draft).</summary>
    public string? RejectionReason { get; set; }
}
