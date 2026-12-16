using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;

namespace PEMS.Web.Functions.Workspace;

/// <summary>One notification of the inbox page; <c>Status</c> is Unread, Read or Dismissed.</summary>
public sealed record NotificationRow(int NotificationId, string Title, string Message, string CreatedDate, string Status, bool IsUnread = false);

/// <summary>The answer of a notification action: the error is a resource key.</summary>
public sealed record NotificationActionResult(bool Success, string? ErrorKey);

/// <summary>The notification inbox page as operations (SCRUM-731): only the notifications of the signed-in user, never an id from the input for the user; the user is the context user name.</summary>
public sealed record NotificationCountAnswer(int Unread);

/// <summary>SCRUM-841: one line of the bell dropdown: the newest notifications of the signed-in user; OpenUrl marks it read and goes to its link (/x/notification-open).</summary>
public sealed record NotificationItemRow(int NotificationId, string Title, string Message, string Created, bool IsRead, string OpenUrl);

/// <summary>
/// SCRUM-1331 (W3-S): in the named-function home of the module workspace: the operations of the area Notification, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-731: the notification inbox and its actions for the signed-in user (found by user name), over the same INotificationService the controller used; an id of another user's notification is "not found".
/// </summary>
public sealed class NotificationFunctions(INotificationService service, PEMSDbContext context)
{
    private const int PageSize = 100;
    private const int MaxPages = 10;

    [PEMS.Application.Common.PemsOperation("Notification", "Inbox")]
    public async Task<List<NotificationRow>> InboxAsync(string userName, string? filter = null)
    {
        var userId = await UserIdAsync(userName);
        if (userId is null) return [];
        var rows = new List<NotificationRow>();
        for (var page = 1; page <= MaxPages; page++)
        {
            var result = await service.GetInboxAsync(userId.Value, string.IsNullOrWhiteSpace(filter) ? "all" : filter, page, PageSize);
            rows.AddRange(result.Items.Select(n => new NotificationRow(n.NotificationId, n.Title, n.Message, n.CreatedDate.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                n.DismissedDate.HasValue ? "Dismissed" : n.IsRead ? "Read" : "Unread", !n.IsRead && !n.DismissedDate.HasValue)));
            if (result.Items.Count == 0 || rows.Count >= result.TotalCount) break;
        }
        return rows;
    }

    [PEMS.Application.Common.PemsOperation("Notification", "MarkRead")]
    public async Task<NotificationActionResult> MarkReadAsync(string userName, int id)
        => await UserIdAsync(userName) is { } userId && await service.MarkAsReadAsync(userId, id) ? new(true, null) : new(false, "Notif_Err_NotFound");

    [PEMS.Application.Common.PemsOperation("Notification", "Dismiss")]
    public async Task<NotificationActionResult> DismissAsync(string userName, int id)
        => await UserIdAsync(userName) is { } userId && await service.DismissAsync(userId, id) ? new(true, null) : new(false, "Notif_Err_NotFound");

    [PEMS.Application.Common.PemsOperation("Notification", "MarkAllRead")]
    public async Task<NotificationActionResult> MarkAllReadAsync(string userName)
    {
        if (await UserIdAsync(userName) is not { } userId) return new(false, "Notif_Err_NotFound");
        await service.MarkAllAsReadAsync(userId);
        return new(true, null);
    }

    [PEMS.Application.Common.PemsOperation("Notification", "DismissAll")]
    public async Task<NotificationActionResult> DismissAllAsync(string userName)
    {
        if (await UserIdAsync(userName) is not { } userId) return new(false, "Notif_Err_NotFound");
        await service.DismissAllAsync(userId);
        return new(true, null);
    }

    /// <summary>SCRUM-831: the unread count of the signed-in user for the bell (served as JSON at /x/notification-unread-count: { unread }).</summary>
    [PEMS.Application.Common.PemsOperation("Notification", "UnreadCount")]
    public async Task<NotificationCountAnswer> UnreadCountAsync(string userName)
        => new(await UserIdAsync(userName) is { } userId ? await service.GetUnreadCountAsync(userId) : 0);

    private async Task<int?> UserIdAsync(string userName)
        => string.IsNullOrEmpty(userName) ? null : await context.Users.AsNoTracking().Where(u => u.UserName == userName).Select(u => (int?)u.Id).FirstOrDefaultAsync();

    /// <summary>SCRUM-841: the bell dropdown (the newest 15, served as JSON at /x/notification-dropdown).</summary>
    [PEMS.Application.Common.PemsOperation("Notification", "Recent")]
    public async Task<List<NotificationItemRow>> RecentAsync(string userName)
        => await UserIdAsync(userName) is not { } userId ? [] : (await service.GetForUserAsync(userId)).Take(15)
            .Select(n => new NotificationItemRow(n.NotificationId, n.Title, n.Message, PEMS.UI.PemsDates.DateTime(n.CreatedDate), n.IsRead, "/x/notification-open?id=" + n.NotificationId)).ToList();
}
