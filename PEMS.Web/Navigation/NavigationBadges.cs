using System.Text.RegularExpressions;
using PEMS.Application.Interfaces;

namespace PEMS.Web.Navigation;

/// <summary>
/// The badges of the side menu (no free SQL, no formula). A badge is one of the user's own numbers (<see cref="All"/>), the user's own work of one module
/// (<c>mywork.module.&lt;module&gt;</c>), or the count of a published data source (<c>source:&lt;slug&gt;</c>, or <c>source:&lt;slug&gt;:danger</c> in red): the source states its own
/// permission and filters, so without the right nothing is counted. The menu entry names its badge; no module is named here (SCRUM-1387).
/// </summary>
public static class NavigationBadges
{
    public const string MyWorkPending = "mywork.pending";
    public const string MyWorkOverdue = "mywork.overdue";
    public const string NotificationsUnread = "notifications.unread";
    public const string MyWorkModulePrefix = "mywork.module.";
    public const string SourcePrefix = "source:";
    private const string Danger = "danger";

    private static readonly Regex Source = new("^source:(?<slug>[a-z0-9][a-z0-9-]{0,50})(:(?<tone>danger))?$", RegexOptions.Compiled);
    private static readonly Regex MyWorkModule = new(@"^mywork\.module\.[A-Za-z0-9-]{1,40}$", RegexOptions.Compiled);

    /// <param name="TitleKey">The resource key of the name of the badge on the menu management page; for a badge an entry names, its key.</param>
    /// <param name="Tone">primary (information) or danger (overdue, urgent).</param>
    public sealed record Definition(string Key, string TitleKey, string Tone = "primary");

    /// <summary>The badges every menu entry may have.</summary>
    public static readonly IReadOnlyList<Definition> All =
    [
        new(MyWorkPending, "Nav_Badge_MyWorkPending"),
        new(MyWorkOverdue, "Nav_Badge_MyWorkOverdue", Danger),
        new(NotificationsUnread, "Nav_Badge_NotificationsUnread"),
    ];

    public static Definition? Find(string? key)
    {
        if (key is null) return null;
        if (All.FirstOrDefault(d => d.Key == key) is { } own) return own;
        if (MyWorkModule.IsMatch(key)) return new Definition(key, key);
        return Source.Match(key) is { Success: true } m ? new Definition(key, key, m.Groups["tone"].Success ? Danger : "primary") : null;
    }

    /// <summary>The data source slug of a <c>source:</c> badge key; null when the key is not one.</summary>
    public static string? SourceSlug(string key) => Source.Match(key) is { Success: true } m ? m.Groups["slug"].Value : null;
}

/// <summary>محاسبه‌ی شمارنده‌ها برای کاربر جاری؛ فقط کلیدهایی که در سایدبار همین کاربر نمایان‌اند درخواست می‌شوند.</summary>
public class NavigationBadgeService(IMyWorkService myWork, INotificationService notifications, PEMS.Web.Definitions.IDefinedReads reads, INavigationMenuService menu)
{
    public async Task<Dictionary<string, int>> GetCountsAsync(IEnumerable<string> keys, int? userId, int? employeeId, IReadOnlyList<string> roles)
    {
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        var wanted = keys.Where(k => NavigationBadges.Find(k) != null).Distinct().ToList();
        if (wanted.Count == 0) return result;

        // کارهای من (یک‌بار برای همه‌ی کلیدهای mywork.*)
        if (wanted.Any(k => k.StartsWith("mywork.", StringComparison.Ordinal)) && employeeId is > 0)
        {
            var summary = await myWork.GetSummaryAsync(employeeId.Value, roles);
            foreach (var k in wanted)
            {
                if (k == NavigationBadges.MyWorkPending) result[k] = summary.Total;
                else if (k == NavigationBadges.MyWorkOverdue) result[k] = summary.Overdue;
                else if (k.StartsWith(NavigationBadges.MyWorkModulePrefix, StringComparison.Ordinal))
                    result[k] = summary.ByModule.GetValueOrDefault(k[NavigationBadges.MyWorkModulePrefix.Length..]);
            }
        }

        if (wanted.Contains(NavigationBadges.NotificationsUnread) && userId.HasValue)
            result[NavigationBadges.NotificationsUnread] = await notifications.GetUnreadCountAsync(userId.Value);

        // A source key is counted only when an active menu item declares it: the client cannot probe an arbitrary data source through the badge endpoint.
        if (userId.HasValue && wanted.Any(k => NavigationBadges.SourceSlug(k) is not null))
        {
            var declared = (await menu.GetMenuAsync()).Select(i => i.BadgeKey).Where(b => b != null).ToHashSet(StringComparer.Ordinal);
            foreach (var k in wanted)
                if (NavigationBadges.SourceSlug(k) is { } slug && declared.Contains(k)) result[k] = await reads.CountAsync(slug);
        }
        return result;
    }
}
