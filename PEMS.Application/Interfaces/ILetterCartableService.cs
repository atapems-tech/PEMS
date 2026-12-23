using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

/// <summary>
/// کارتابل نامه‌نگاری: پوشه‌ها و شمارنده‌ها، سطل زباله/آرشیو/خوانده‌شدن شخصی، رشته‌ی گفتگو و فیلتر تاریخچه‌ی گردش بر پایه‌ی چارت سازمانی.
/// همه‌ی عملیات شخصی‌اند و خودِ نامه را تغییر نمی‌دهند؛ فقط روی نامه‌هایی کار می‌کنند که کاربر اجازه‌ی دیدنشان را دارد.
/// </summary>
public interface ILetterCartableService
{
    Task<CartableCountsDto> GetCountsAsync(int userId, bool canViewConfidential);

    Task<CartableOpResult> TrashAsync(IReadOnlyCollection<int> letterIds, int userId, bool canViewConfidential);
    Task<CartableOpResult> RestoreAsync(IReadOnlyCollection<int> letterIds, int userId);
    /// <summary>حذف دائم = پنهان‌سازی دائم برای همین کاربر؛ فقط برای نامه‌های موجود در سطل. خود نامه حذف نمی‌شود.</summary>
    Task<CartableOpResult> PurgeAsync(IReadOnlyCollection<int> letterIds, int userId);
    Task<CartableOpResult> EmptyTrashAsync(int userId);

    Task<CartableOpResult> ArchiveForMeAsync(IReadOnlyCollection<int> letterIds, int userId, bool canViewConfidential);
    Task<CartableOpResult> UnarchiveForMeAsync(IReadOnlyCollection<int> letterIds, int userId);

    /// <summary>خوانده/نخوانده‌کردن ردیف گیرنده‌ی خودِ کاربر (گیرنده‌ی نامه). نامه‌ی پیش‌ازارسال یا بدون گیرندگی کاربر بی‌اثر است.</summary>
    Task<CartableOpResult> SetReadAsync(IReadOnlyCollection<int> letterIds, int userId, bool read, bool canViewConfidential);

    /// <summary>اعضای قابل‌دیدن رشته‌ی گفتگوی یک نامه به‌ترتیب درخت.</summary>
    Task<List<LetterThreadMemberDto>> GetThreadAsync(int letterId, int? userId, bool canViewConfidential);

    /// <summary>
    /// گردش پیام‌های یک نامه با متن کامل (نامه‌ی اصلی + پاسخ‌ها + ارجاع‌ها، از قدیم به جدید). فقط نامه‌هایی که بیننده اجازه‌ی دیدنشان را دارد؛
    /// گیرنده‌ی Bcc هرگز نمایش داده نمی‌شود. نامه‌ی ارجاعی با Kind=Referral مشخص می‌شود.
    /// </summary>
    Task<List<ConversationMessageDto>> GetConversationAsync(int letterId, int? userId, bool canViewConfidential);

    /// <summary>
    /// تاریخچه‌ی گردش را مرتب و بر اساس نقش اقدام‌کننده نسبت به بیننده فیلتر می‌کند. role: all | me | manager | subordinates.
    /// مدیر و زیردستان از چارت سازمانی می‌آیند (سمت مافوق / سمت‌های فرزند)؛ بدون سمت اصلی معتبر، فقط «همه» و «من» معنا دارند.
    /// </summary>
    Task<List<LetterTimelineEventDto>> FilterHistoryAsync(List<LetterTimelineEventDto> events, string? role, bool newestFirst, int userId);
}

/// <summary>درخت برچسب‌ها (سازمانی + شخصی) و اعمال گروهی برچسب روی نامه‌ها.</summary>
public interface ILetterTagTreeService
{
    /// <summary>زدن/برداشتن یک برچسب روی چند نامه‌ی قابل‌دیدن. برچسب باید برای کاربر قابل‌استفاده باشد (سازمانی یا شخصیِ خودش).</summary>
    Task<CartableOpResult> ApplyAsync(int tagId, IReadOnlyCollection<int> letterIds, bool attach, int userId, bool canViewConfidential);
}

/// <summary>تنظیمات شخصی کارتابل (نمایشی).</summary>
public interface ILetterUserSettingsService
{
    Task<PEMS.Application.Common.LetterUserSettingsRules.Settings> GetAsync(int userId);
    Task SaveAsync(int userId, PEMS.Application.Common.LetterUserSettingsRules.Settings settings);
}

/// <summary>قوانین مسیریابی خودکار شخصی.</summary>
public interface ILetterRoutingRuleService
{
    Task<List<LetterRoutingRuleDto>> GetAsync(int userId);
    Task<CartableOpResult> SaveAsync(LetterRoutingRuleDto rule, int userId);
    Task<CartableOpResult> SetActiveAsync(int ruleId, bool active, int userId);
    Task<CartableOpResult> DeleteAsync(int ruleId, int userId);

    /// <summary>
    /// قوانین گیرندگان یک نامه‌ی تازه‌رسیده را اجرا می‌کند (برچسب، ستاره، ارجاع به زیردست). هرگز استثنا نمی‌دهد
    /// و ارسال/ثبت نامه را متوقف نمی‌کند. تعداد قانون‌های اجراشده را برمی‌گرداند.
    /// </summary>
    Task<int> ApplyToArrivedLetterAsync(int letterId);
}

/// <summary>گزارش شخصی کارتابل، SLA و عملکرد زیردستان (چارت سازمانی).</summary>
public interface ILetterReportService
{
    Task<CartableReportDto> GetAsync(int userId, DateTime fromDate, DateTime toDate, bool canViewConfidential);
}
