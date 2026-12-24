namespace PEMS.Application.Common;

/// <summary>
/// پوشه‌های کارتابل نامه‌نگاری. «پوشه» یک نمای شخصی روی نامه‌هایی است که کاربر اجازه‌ی دیدنشان را دارد؛ هیچ پوشه‌ای
/// قانون محرمانگی را دور نمی‌زند (همه از همان پرس‌وجوی LetterVisibility می‌گذرند).
/// پوشه‌ی خالی (بدون folder) همان نمای قبلی «همه‌ی مکاتبات» است و فیلترهای قبلی status/starred به‌همان شکل کار می‌کنند.
/// </summary>
public static class LetterFolders
{
    public const string Inbox = "inbox";          // نامه‌هایی که به من رسیده (گیرنده/ارجاع‌شده/وارده‌ی ثبت‌شده برای من)
    public const string Sent = "sent";            // نامه‌هایی که خودم نوشته‌ام و از پیش‌نویس گذشته
    public const string Drafts = "drafts";        // پیش‌نویس‌ها و برگشت‌خورده‌های خودم
    public const string Shared = "shared";        // ارجاع‌شده به من
    public const string Delegated = "delegated";  // کارتابل تفویض‌شده به من
    public const string Starred = "starred";
    public const string Archive = "archive";      // آرشیو شخصی
    public const string Trash = "trash";          // سطل زباله‌ی شخصی
    public const string All = "all";              // همه‌ی پیام‌ها (به‌جز حذف دائم شخصی)

    public static readonly string[] Ordered = { Inbox, Shared, Sent, Drafts, Starred, Archive, Trash, All, Delegated };

    public static string? Normalize(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return null;
        var f = folder.Trim().ToLowerInvariant();
        return Ordered.Contains(f) ? f : null;
    }
}

/// <summary>درخت برچسب‌ها (مهندسی/سازمانی/شخصی): عمق و نبودن دور سمت سرور بررسی می‌شود.</summary>
public static class TagTreeRules
{
    public sealed record Node(int TagId, int? ParentTagId, int? OwnerUserId, bool IsActive);

    /// <summary>شناسه‌ی همه‌ی نوادگان یک برچسب (برای فیلتر «این برچسب و زیرمجموعه‌هایش»).</summary>
    public static HashSet<int> DescendantsAndSelf(int tagId, IEnumerable<Node> nodes)
    {
        var list = nodes.ToList();
        var result = new HashSet<int> { tagId };
        var grew = true;
        while (grew)
        {
            grew = false;
            foreach (var n in list)
                if (n.ParentTagId.HasValue && result.Contains(n.ParentTagId.Value) && result.Add(n.TagId)) grew = true;
        }
        return result;
    }

    /// <summary>بیننده برچسب را می‌بیند: سازمانی یا شخصیِ خودش.</summary>
    public static bool IsVisibleTo(int? tagOwnerUserId, int? viewerUserId) => !tagOwnerUserId.HasValue || tagOwnerUserId == viewerUserId;
}

/// <summary>حقایق یک نامه برای ارزیابی قانون مسیریابی (مستقل از EF تا قابل تست باشد).</summary>
public sealed record LetterRoutingFacts(string LetterType, string Priority, string? Category, int? ProjectId, int? DisciplineId, string? Sender, string Subject);

public sealed record LetterRoutingCondition(string? LetterType, string? Priority, string? Category, int? ProjectId, int? DisciplineId,
    string? SenderContains, string? SubjectContains)
{
    public bool IsEmpty => string.IsNullOrWhiteSpace(LetterType) && string.IsNullOrWhiteSpace(Priority) && string.IsNullOrWhiteSpace(Category)
        && !ProjectId.HasValue && !DisciplineId.HasValue && string.IsNullOrWhiteSpace(SenderContains) && string.IsNullOrWhiteSpace(SubjectContains);
}

public static class LetterRoutingRuleEvaluator
{
    /// <summary>همه‌ی شرط‌های پرشده باید برقرار باشند. قانون بدون هیچ شرطی هرگز مچ نمی‌شود (جلوگیری از اقدام روی همه‌ی نامه‌ها).</summary>
    public static bool Matches(LetterRoutingCondition c, LetterRoutingFacts f)
    {
        if (c.IsEmpty) return false;
        bool Eq(string? want, string? have) => string.IsNullOrWhiteSpace(want) || string.Equals(want.Trim(), have?.Trim(), StringComparison.OrdinalIgnoreCase);
        bool Has(string? needle, string? hay) => string.IsNullOrWhiteSpace(needle) || (hay ?? "").Contains(needle.Trim(), StringComparison.OrdinalIgnoreCase);
        return Eq(c.LetterType, f.LetterType) && Eq(c.Priority, f.Priority) && Eq(c.Category, f.Category)
            && (!c.ProjectId.HasValue || c.ProjectId == f.ProjectId)
            && (!c.DisciplineId.HasValue || c.DisciplineId == f.DisciplineId)
            && Has(c.SenderContains, f.Sender) && Has(c.SubjectContains, f.Subject);
    }
}

/// <summary>ستون‌ها و ترجیحات نمایشی کارتابل (فقط UI؛ مقدار نامعتبر = پیش‌فرض).</summary>
public static class LetterUserSettingsRules
{
    public static readonly string[] ToggleableColumns = { "priority", "discipline", "attachments", "responseDue", "lastActivity", "letterNo", "status", "date" };
    public static readonly string[] Views = { "flat", "thread" };
    public static readonly string[] Densities = { "normal", "dense" };

    public sealed class Settings
    {
        public string View { get; set; } = "flat";
        public string Density { get; set; } = "normal";
        // پیش‌فرض همان ستون‌های پنهانِ قبلی فهرست (دیسیپلین، پیوست، آخرین فعالیت)
        public List<string> HiddenColumns { get; set; } = new() { "discipline", "attachments", "lastActivity" };
        public int FrozenColumns { get; set; }
        public bool OpenPreviewPane { get; set; } = true;
        public bool ConfirmTrash { get; set; } = true;
        public bool MarkReadOnOpen { get; set; } = true;
        public int PageSize { get; set; } = 50;
    }

    /// <summary>هر مقدار ناشناخته/خراب با پیش‌فرض جایگزین می‌شود؛ هرگز استثنا نمی‌دهد.</summary>
    public static Settings Sanitize(Settings? s)
    {
        s ??= new Settings();
        s.View = Views.Contains(s.View) ? s.View : "flat";
        s.Density = Densities.Contains(s.Density) ? s.Density : "normal";
        s.HiddenColumns = (s.HiddenColumns ?? new()).Where(c => ToggleableColumns.Contains(c)).Distinct().ToList();
        s.FrozenColumns = Math.Clamp(s.FrozenColumns, 0, 3);
        s.PageSize = new[] { 20, 50, 100 }.Contains(s.PageSize) ? s.PageSize : 50;
        return s;
    }

    public static Settings Parse(string? json)
    {
        try { return Sanitize(string.IsNullOrWhiteSpace(json) ? null : System.Text.Json.JsonSerializer.Deserialize<Settings>(json)); }
        catch { return Sanitize(null); }
    }

    public static string Serialize(Settings s) => System.Text.Json.JsonSerializer.Serialize(Sanitize(s));
}

/// <summary>فیلتر و ترتیب تاریخچه‌ی گردش نامه بر اساس نقش اقدام‌کننده نسبت به بیننده (چارت سازمانی).</summary>
public static class LetterHistoryFilter
{
    public static readonly string[] Roles = { "all", "me", "manager", "subordinates" };

    public static string NormalizeRole(string? role)
    {
        var r = (role ?? "all").Trim().ToLowerInvariant();
        return Roles.Contains(r) ? r : "all";
    }

    /// <summary>
    /// «همه»: همه‌ی رویدادها. «من»/«مدیر»/«زیردستان»: فقط رویدادهایی که اقدام‌کننده‌شان شناخته‌شده و در آن گروه است؛
    /// رویداد بدون اقدام‌کننده‌ی شناخته‌شده در فیلترهای نقش نمایش داده نمی‌شود (چیزی حدس زده نمی‌شود).
    /// </summary>
    public static List<DTOs.LetterTimelineEventDto> Apply(IEnumerable<DTOs.LetterTimelineEventDto> events, string? role, bool newestFirst,
        int? meEmployeeId, IReadOnlySet<int> managerEmployeeIds, IReadOnlySet<int> subordinateEmployeeIds)
    {
        var r = NormalizeRole(role);
        var q = events.Where(e => r switch
        {
            "me" => meEmployeeId.HasValue && e.ActorEmployeeId == meEmployeeId,
            "manager" => e.ActorEmployeeId.HasValue && managerEmployeeIds.Contains(e.ActorEmployeeId.Value),
            "subordinates" => e.ActorEmployeeId.HasValue && subordinateEmployeeIds.Contains(e.ActorEmployeeId.Value),
            _ => true
        });
        return (newestFirst ? q.OrderByDescending(e => e.EventDate) : q.OrderBy(e => e.EventDate)).ToList();
    }
}
