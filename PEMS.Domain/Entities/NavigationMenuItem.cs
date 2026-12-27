using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

/// <summary>سایدبار داده‌محور: یک بخش (Section)، زیرتیتر (Subheading) یا پیوند (Link) منو. مدیر سیستم ترتیب، والد، عنوان (فارسی/انگلیسی)، آیکون، نمایان/پنهان
/// و شمارنده را بدون تغییر کد عوض می‌کند. قاعده‌ی نمایش (VisibilityRule) و مسیر آیتم‌های سیستمی متعلق به کد است (همان دروازه‌ای که کنترلر مقصد واقعاً اعمال
/// می‌کند) و در هر Startup از کد همگام می‌شود؛ تغییرات مدیر هرگز بازنویسی نمی‌شوند. پنهان‌بودن در منو هیچ مجوزی را نمی‌دهد یا نمی‌گیرد - کنترلر مقصد همچنان
/// مرجع نهایی است (Hidden ≠ Unauthorized). آیتم سیستمی حذف نمی‌شود، فقط IsActive=false می‌شود.</summary>
public class NavigationMenuItem : BaseEntity
{
    public int NavigationMenuItemId { get; set; }

    public string Key { get; set; } = string.Empty;

    public string? ParentKey { get; set; }

    /// <summary>Section | Subheading | Link</summary>
    public string Kind { get; set; } = NavigationMenuItemKinds.Link;

    public int SortOrder { get; set; }

    public string TitleKey { get; set; } = string.Empty;

    public string? TitleEn { get; set; }
    public string? TitleFa { get; set; }

    public string? Icon { get; set; }

    public string? Area { get; set; }
    public string? Controller { get; set; }
    public string? Action { get; set; }

    public string? ExternalPath { get; set; }

    public bool OpenInNewTab { get; set; }

    public string VisibilityRule { get; set; } = NavigationVisibilityRules.Always;

    public bool IsDefaultForController { get; set; }

    public string? ExtraActiveControllers { get; set; }

    public string? ActiveArea { get; set; }

    public string? BadgeKey { get; set; }

    public bool IsActive { get; set; } = true;

    public bool IsSystem { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;
    public DateTime? ModifiedDate { get; set; }
}

public static class NavigationMenuItemKinds
{
    public const string Section = "Section";
    public const string Subheading = "Subheading";
    public const string Link = "Link";
}

public static class NavigationVisibilityRules
{
    public const string Always = "Always";
}
