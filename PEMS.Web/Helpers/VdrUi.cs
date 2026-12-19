using Microsoft.Extensions.Localization;
using PEMS.Web.Resources;

namespace PEMS.Web.Helpers;

/// <summary>
/// طبق بازطراحی Stitch بخش Vendor/VDR: فقط نگاشت وضعیت واقعی → کلاس ظاهری (Pill). هیچ منطق
/// کسب‌وکاری و هیچ وضعیت جدیدی این‌جا ساخته نمی‌شود؛ همان نگاشت‌های قبلی Views (Closed=سبز،
/// PendingResubmission=هشدار، UnderReview=آبی، ...) فقط یک‌جا جمع شده‌اند.
/// </summary>
public static class VdrUi
{
    /// <summary>فقط ترجمه‌ی نمایشی مقدار ذخیره‌شده (Status/Risk/...)؛ مقدار پایگاه‌داده هرگز تغییر نمی‌کند. اگر کلید نبود همان مقدار خام برمی‌گردد.</summary>
    public static string Loc(IStringLocalizer<SharedResource> localizer, string prefix, string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var s = localizer[prefix + value];
        if (!s.ResourceNotFound) return s.Value;
        var shared = localizer[value];
        return shared.ResourceNotFound ? value : shared.Value;
    }
}
