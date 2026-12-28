using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class Tag : BaseEntity
{
    public int TagId { get; set; }

    public string Name { get; set; } = string.Empty;

    // کد رنگ Bootstrap badge: primary, secondary, success, danger, warning, info, dark
    public string Color { get; set; } = "secondary";

    public int? CreatedById { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public bool IsActive { get; set; } = true;

    /// <summary>برچسب والد (درخت برچسب مهندسی: مثلاً «مهندسی ← برق ← کابل‌کشی»). null = برچسب ریشه. عمق مجاز و نبودن دور در TagTreeRules سمت سرور بررسی
    /// می‌شود؛ برچسب هرگز حذف فیزیکی نمی‌شود (غیرفعال‌سازی نرم).</summary>
    public int? ParentTagId { get; set; }
    public Tag? ParentTag { get; set; }

    public int? OwnerUserId { get; set; }

    public int SortOrder { get; set; }
}
