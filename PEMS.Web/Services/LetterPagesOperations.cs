using System.Globalization;
using PEMS.Application.Common;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Web.Helpers;
using PEMS.Web.Security;

namespace PEMS.Web.Services;

/// <summary>SCRUM-828: the letter list, counters, export, dashboard and my referrals as operations (see <see cref="ILetterPagesOperations"/>).</summary>
public sealed class LetterPagesOperations(ILetterService letters, ILetterReferralService referrals, ILetterCartableService cartable, ILetterReportService reports, IPermissionService permissions, ICurrentUserService currentUser) : ILetterPagesOperations
{
    private static readonly string[] KnownPriorities = ["Low", "Normal", "High", "Urgent"];
    private static int? Int(string? s) => int.TryParse(s, out var v) ? v : null;
    private static DateTime? Date(string? s) => DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
    private static bool Flag(string? s) => string.Equals(s, "true", StringComparison.OrdinalIgnoreCase);
    private static bool? Tri(string? s) => string.IsNullOrWhiteSpace(s) ? null : Flag(s);
    private static string? Text(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private async Task<bool> ConfidentialAsync() => currentUser.Roles.Contains("SystemAdmin") || await permissions.HasPermissionAsync(currentUser.Roles, "Correspondence", "Approve");

    private static LetterAdvancedFilter Advanced(string? priority, string? hasAttachments, string? hasReferrals, string? overdueReferral, string? overdueResponse, string? unread, string? q, string? folder, string? tagId, string? confidentiality, string? view)
        => new()
        {
            Priority = KnownPriorities.FirstOrDefault(p => string.Equals(p, priority?.Trim(), StringComparison.OrdinalIgnoreCase)), HasAttachments = Tri(hasAttachments), HasReferrals = Tri(hasReferrals), OverdueReferralOnly = Flag(overdueReferral),
            OverdueResponseOnly = Flag(overdueResponse), UnreadOnly = Flag(unread), Query = Text(q), Folder = LetterFolders.Normalize(folder), TagId = Int(tagId), Confidentiality = Text(confidentiality),
            ThreadRootsOnly = string.Equals(view, "thread", StringComparison.OrdinalIgnoreCase), SortDescending = true
        };

    // SCRUM-845 / SCRUM-1249: as the baseline list, a letter I received (incoming, or I am a To/Cc recipient) shows its sender, any other its receiver; MyRole is my To/Cc chip; RowTone highlights overdue/trashed rows
    private static LetterListRow Row(LetterDto l) => new(l.LetterId, l.LetterNumber, l.Subject, l.LetterType,
        string.Equals(l.LetterType, "Incoming", StringComparison.OrdinalIgnoreCase) || !string.IsNullOrEmpty(l.MyRecipientType) ? (l.SenderName ?? l.Sender) : l.Receiver,
        l.Status, l.Priority, l.IsStarred, l.IsUnread, l.ResponseDueDate ?? l.NextResponseDue, l.ResponseOverdue, l.LetterDate, l.DisciplineName, l.AttachmentsCount, l.LastActivityDate, l.Snippet,
        string.IsNullOrEmpty(l.MyRecipientType) ? null : l.MyRecipientType == "To" ? "To" : "Cc",
        l.IsTrashed ? "strikethrough" : (l.HasOverdueReferral || l.ResponseOverdue) ? "danger" : null,
        l.ThreadCount);

    public async Task<List<LetterListRow>> ListAsync(string? letterType = null, string? letterNumber = null, string? subject = null, string? sender = null, string? receiver = null, string? projectId = null, string? disciplineId = null, string? status = null,
        string? fromDate = null, string? toDate = null, string? starred = null, string? priority = null, string? hasAttachments = null, string? hasReferrals = null, string? overdueReferral = null, string? overdueResponse = null, string? unread = null,
        string? q = null, string? folder = null, string? tagId = null, string? confidentiality = null, string? view = null)
    {
        var result = await letters.SearchAsync(Text(letterType), Text(letterNumber), Text(subject), Text(sender), Text(receiver), Int(projectId), Int(disciplineId), Text(status), Date(fromDate), Date(toDate), 1, 2000, await ConfidentialAsync(), currentUser.UserId, Flag(starred),
            Advanced(priority, hasAttachments, hasReferrals, overdueReferral, overdueResponse, unread, q, folder, tagId, confidentiality, view));
        return result.Items.Select(Row).ToList();
    }

    public async Task<List<LetterCountsRow>> CountsAsync()
    {
        var c = currentUser.UserId.HasValue ? await cartable.GetCountsAsync(currentUser.UserId.Value, await ConfidentialAsync()) : new CartableCountsDto();
        // SCRUM-845: the workflow shortcuts carry the counts of the baseline list (visible letters per review state, my open referrals)
        var review = await ConfidentialAsync();
        var states = await letters.GetFolderCountsAsync(review, currentUser.UserId);
        var dash = await letters.GetWorkspaceDashboardAsync(review, currentUser.UserId, review);
        return [new LetterCountsRow(1, c.Inbox, c.InboxUnread, c.Shared, c.Sent, c.Drafts, c.Starred, c.Archive, c.Trash, c.All, c.Delegated,
            states.PendingApproval, states.ReturnedForRevision, states.Approved, dash.MyOpenReferrals)];
    }

    public async Task<LetterFileResult> ExportAsync(string? format = null, string? letterType = null, string? letterNumber = null, string? subject = null, string? sender = null, string? receiver = null, string? projectId = null, string? disciplineId = null, string? status = null,
        string? fromDate = null, string? toDate = null, string? starred = null, string? priority = null, string? hasAttachments = null, string? hasReferrals = null, string? overdueReferral = null, string? overdueResponse = null, string? unread = null,
        string? q = null, string? folder = null, string? tagId = null, string? confidentiality = null, string? view = null)
    {
        var items = await letters.ExportAsync(Text(letterType), Text(letterNumber), Text(subject), Text(sender), Text(receiver), Int(projectId), Int(disciplineId), Text(status), Date(fromDate), Date(toDate), await ConfidentialAsync(), currentUser.UserId, Flag(starred),
            Advanced(priority, hasAttachments, hasReferrals, overdueReferral, overdueResponse, unread, q, folder, tagId, confidentiality, view));
        var stamp = DateTime.Now.ToString("yyyyMMdd_HHmm");
        return string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase)
            ? new(true, null, LetterListExport.BuildCsv(items), $"Correspondence_{stamp}.csv", "text/csv; charset=utf-8")
            : new(true, null, LetterListExport.BuildExcel(items), $"Correspondence_{stamp}.xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
    }

    private async Task<LetterWorkspaceDashboardDto> WorkspaceAsync() { var review = await ConfidentialAsync(); return await letters.GetWorkspaceDashboardAsync(review, currentUser.UserId, review); }

    public async Task<List<LetterDashboardRow>> DashboardAsync()
    {
        var d = await WorkspaceAsync();
        return [new LetterDashboardRow(1, d.TotalActive, d.OpenLetters, d.ReceivedLast30Days, d.IssuedLast30Days, d.OpenReferrals, d.OverdueReferrals, d.OverdueResponses, d.AwaitingApproval, d.MyDrafts, d.MyReturnedForRevision, d.MyOpenReferrals, currentUser.Roles.Contains("SystemAdmin"))];
    }

    private static bool IsFa() => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("fa", StringComparison.OrdinalIgnoreCase);

    private static string LocalizeDashboardKey(string key)
    {
        if (!IsFa()) return key;
        return key switch
        {
            "Draft" => "پیش‌نویس",
            "Registered" => "ثبت‌شده",
            "Issued" => "صادرشده",
            "Referred" => "ارجاع‌شده",
            "Closed" => "بسته‌شده",
            "UnderReview" => "در دست بررسی",
            "PendingReview" => "در انتظار بررسی",
            "PendingApproval" => "در انتظار تأیید",
            "ReturnedForRevision" => "برگشت برای اصلاح",
            "Approved" => "تأیید شده",
            "Sent" => "ارسال شده",
            "Received" => "دریافت شده",
            "Archived" => "بایگانی شده",
            "Rejected" => "رد شده",
            "Cancelled" => "لغو شده",
            "Incoming" => "وارده",
            "Outgoing" => "صادره",
            "Internal" => "داخلی",
            "Low" => "کم",
            "Normal" => "عادی",
            "High" => "زیاد",
            "Urgent" => "فوری",
            "0-7d" => "۰ تا ۷ روز",
            "8-14d" => "۸ تا ۱۴ روز",
            "15-30d" => "۱۵ تا ۳۰ روز",
            "30+d" => "بیش از ۳۰ روز",
            "OverdueResponse" or "Overdue response" => "پاسخ معوق",
            "OverdueReferral" or "Overdue referral" => "ارجاع معوق",
            "AwaitingApproval" or "Awaiting approval" => "در انتظار تأیید",
            "PendingSignature" => "در انتظار امضا",
            "Returned for revision" => "برگشت برای اصلاح",
            _ => key
        };
    }

    public async Task<List<LetterBreakdownRow>> DashboardStatusAsync() => (await WorkspaceAsync()).ByStatus.Select(x => new LetterBreakdownRow(LocalizeDashboardKey(x.Key), x.Value)).ToList();
    public async Task<List<LetterBreakdownRow>> DashboardTypeAsync() => (await WorkspaceAsync()).ByType.Select(x => new LetterBreakdownRow(LocalizeDashboardKey(x.Key), x.Value)).ToList();
    public async Task<List<LetterBreakdownRow>> DashboardPriorityAsync() => (await WorkspaceAsync()).ByPriority.OrderByDescending(x => x.Value).Select(x => new LetterBreakdownRow(LocalizeDashboardKey(x.Key), x.Value)).ToList();

    public async Task<List<LetterBreakdownRow>> DashboardAgingAsync() => (await WorkspaceAsync()).Aging.Select(x => new LetterBreakdownRow(LocalizeDashboardKey(x.Key), x.Count)).ToList();
    public async Task<List<LetterAttentionRow>> AttentionAsync() => (await WorkspaceAsync()).NeedsAttention.Select(a => new LetterAttentionRow(a.LetterId, a.LetterNumber, a.Subject, LocalizeDashboardKey(a.Reason), a.DueDate, a.DaysOverdue)).ToList();

    public async Task<List<LetterListRow>> MyReferralsAsync()
        => currentUser.UserId == null ? [] : (await referrals.GetMyReferralsAsync(currentUser.UserId.Value)).Select(Row).ToList();

    // ---------------------------------------------------------------- cartable report
    private async Task<CartableReportDto> ReportDtoAsync(string? from, string? to)
    {
        var end = (Date(to) ?? DateTime.Today).Date;
        var start = (Date(from) ?? end.AddDays(-89)).Date;
        if (end < start) (start, end) = (end, start);
        if ((end - start).TotalDays > 730) start = end.AddDays(-730);
        return await reports.GetAsync(currentUser.UserId ?? 0, start, end, await ConfidentialAsync());
    }

    private static string Days(double? d) => d.HasValue ? d.Value.ToString("0.0", CultureInfo.InvariantCulture) : "-";

    public async Task<List<LetterReportRow>> ReportAsync(string? from = null, string? to = null)
    {
        var r = await ReportDtoAsync(from, to);
        return [new LetterReportRow(1, r.Received, r.Unread, r.Sent, r.OpenReferrals, r.OverdueReferrals, r.CompletedReferrals, Days(r.AvgReferralDays), r.ResponseRequired, Days(r.AvgResponseDays),
            // SCRUM-845: like the baseline gauge, no rate while no letter asked for a response
            r.ResponseRequired == 0 ? "-" : ((int)Math.Round(r.OnTimePercent)).ToString(System.Globalization.CultureInfo.InvariantCulture), r.AnsweredOnTime, r.AnsweredLate, r.OpenOverdue, r.OpenWithinSla)];
    }

    public async Task<List<LetterBucketRow>> ReportMonthsAsync(string? from = null, string? to = null) => (await ReportDtoAsync(from, to)).ByMonth.Select(b => new LetterBucketRow(b.Label, b.Count)).ToList();
    public async Task<List<LetterBucketRow>> ReportDisciplinesAsync(string? from = null, string? to = null) => (await ReportDtoAsync(from, to)).ByDiscipline.Select(b => new LetterBucketRow(b.Label, b.Count)).ToList();

    public async Task<List<LetterBucketRow>> ReportSlaAsync(string? from = null, string? to = null, string? culture = null)
    {
        var r = await ReportDtoAsync(from, to);
        var fa = string.Equals(culture, "fa", StringComparison.OrdinalIgnoreCase);
        return
        [
            new(fa ? "پاسخ به‌موقع" : "Answered on time", r.AnsweredOnTime),
            new(fa ? "پاسخ با تأخیر" : "Answered late", r.AnsweredLate),
            new(fa ? "باز و عقب‌افتاده" : "Open and overdue", r.OpenOverdue),
            new(fa ? "باز در محدوده SLA" : "Open within the SLA", r.OpenWithinSla)
        ];
    }

    public async Task<List<LetterSubordinateRow>> ReportSubordinatesAsync(string? from = null, string? to = null)
        => (await ReportDtoAsync(from, to)).Subordinates.Select(s => new LetterSubordinateRow(s.EmployeeId, new string('-', Math.Max(0, s.Depth - 1)) + (s.Depth > 1 ? " " : "") + s.Name, s.Position, s.Received, s.Unread, s.OpenReferrals, s.OverdueReferrals, s.CompletedReferrals, Days(s.AvgReferralDays))).ToList();
}
