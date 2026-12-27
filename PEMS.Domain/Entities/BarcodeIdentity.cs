namespace PEMS.Domain.Entities;

/// <summary>One identification layer for the whole program. A barcode carries only a stable token (TargetType and TargetId) that leads to an existing
/// record; no business data is encoded in it. Code depends on no field that may change (tag, name, location, bin), so a change of those never makes a
/// printed barcode wrong.</summary>
public class BarcodeIdentity
{
    public int BarcodeIdentityId { get; set; }

    // توکن پایدار و غیرقابل‌حدس - طبق بند «Barcode Identity Model»: هرگز مشتق از TargetId خام
    // نیست (که قابل شمارش/حدس می‌بود) - یک رشته‌ی تصادفی رمزنگاری‌شده با پیشوند PEMS-BR-.
    public string Code { get; set; } = string.Empty;

    public string Symbology { get; set; } = "Code128";

    public string TargetType { get; set; } = string.Empty;

    public int TargetId { get; set; }

    public string Status { get; set; } = "Active";

    public int? CreatedById { get; set; }
    public Employee? CreatedBy { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public int PrintCount { get; set; }
    public DateTime? LastPrintedDate { get; set; }

    public DateTime? DisabledDate { get; set; }
    public int? DisabledById { get; set; }
    public Employee? DisabledBy { get; set; }
    public string? DisableReason { get; set; }

    // Revoke هرگز رکورد را حذف نمی‌کند - فقط Status را تغییر می‌دهد؛ تاریخچه برای Audit همیشه باقی می‌ماند.
    public DateTime? RevokedDate { get; set; }
    public int? RevokedById { get; set; }
    public Employee? RevokedBy { get; set; }
    public string? RevokeReason { get; set; }

    public int? ReplacedByBarcodeIdentityId { get; set; }
    public BarcodeIdentity? ReplacedByBarcodeIdentity { get; set; }

    public int? ReplacesBarcodeIdentityId { get; set; }
    public BarcodeIdentity? ReplacesBarcodeIdentity { get; set; }
}
