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

    // Code128, QR - طبق بند «Barcode Types» ممیزی؛ Code39/GS1 عمداً پیاده‌سازی نشدند (سند معماری)
    public string Symbology { get; set; } = "Code128";

    // Equipment, MaterialItem, Warehouse, StorageLocation - طبق ممیزی Source-Level (بخش ۳)،
    // فقط موجودیت‌هایی که واقعاً در PEMS وجود دارند - رشته (نه Enum) طبق قرارداد موجود پروژه
    // (StrategyType/WorkOrderType/...و غیره همگی رشته‌اند، نه Enum جدید).
    public string TargetType { get; set; } = string.Empty;

    public int TargetId { get; set; }

    // Active, Disabled, Revoked, Replaced - طبق بند «Barcode Lifecycle»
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

    // طبق بند «Do not silently delete barcode history»: Revoke هرگز رکورد را حذف نمی‌کند -
    // فقط Status را تغییر می‌دهد؛ تاریخچه برای Audit همیشه باقی می‌ماند.
    public DateTime? RevokedDate { get; set; }
    public int? RevokedById { get; set; }
    public Employee? RevokedBy { get; set; }
    public string? RevokeReason { get; set; }

    // طبق بند «Replace»: بارکد قدیمی → Revoked/Replaced، بارکد جدید → همان رکورد کسب‌وکاری.
    // هر دو جهت این زنجیره برای بازسازی آسان تاریخچه نگه داشته می‌شوند.
    public int? ReplacedByBarcodeIdentityId { get; set; }
    public BarcodeIdentity? ReplacedByBarcodeIdentity { get; set; }

    public int? ReplacesBarcodeIdentityId { get; set; }
    public BarcodeIdentity? ReplacesBarcodeIdentity { get; set; }
}
