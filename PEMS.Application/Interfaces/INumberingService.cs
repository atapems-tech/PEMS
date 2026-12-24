namespace PEMS.Application.Interfaces;

/// <summary>
/// طبق CMMS Production Baseline v1 بند P0-04: سرویس شماره‌گذاری مرکزی، جایگزین الگوی ناامن
/// Count()+1 که در چند کنترلر مستقل (و ناهماهنگ با هم) تکرار شده بود. هیچ Controller/Service
/// دیگری نباید مستقیماً شماره تولید کند - همه از اینجا می‌گیرند.
/// </summary>
public interface INumberingService
{
    /// <summary>
    /// مقدار بعدی شمارنده‌ی اتمیک یک نوع سند در یک دامنه (برای کلیدهایی که قالبشان را خود ماژول می‌سازد، مثل کلید وظیفه‌ی
    /// Task Manager «{کلید فضا}-{n}»). پیاده‌سازی پیش‌فرض فقط برای سازگاری پیاده‌سازی‌های قدیمی/جعلی است.
    /// </summary>
    Task<int> GetNextValueAsync(string documentType, string scopeKey) =>
        throw new NotSupportedException("GetNextValueAsync is not supported by this numbering implementation.");

    /// <summary>
    /// Lifts the counter <paramref name="documentType"/> of <paramref name="scopeKey"/> to <paramref name="floor"/> when it is below it, so the next value is above numbers made outside the counter
    /// (typed by hand, imported). The counter is never lowered. The default is for implementations that keep no counters.
    /// </summary>
    Task RaiseValueAsync(string documentType, string scopeKey, int floor) => Task.CompletedTask;

    /// <summary>
    /// SCRUM-40: شماره‌ی نهایی سند تازه. با الگوی فعال: شماره‌ی خودکار، مگر الگو ورود دستی را مجاز کرده و شماره‌ای وارد شده باشد.
    /// بدون الگوی فعال: همان شماره‌ی واردشده (Trim‌شده؛ خالی بودنش را سرویس سند مثل قبل رد می‌کند).
    /// </summary>
    Task<string> ResolveNumberAsync(string documentType, string? enteredNumber, int? projectId = null, int? disciplineId = null) =>
        Task.FromResult(enteredNumber?.Trim() ?? string.Empty);
}
