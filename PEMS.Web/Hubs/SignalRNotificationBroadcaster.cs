using Microsoft.AspNetCore.SignalR;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Web.Definitions;

namespace PEMS.Web.Hubs;

/// <summary>
/// پیاده‌سازی واقعی INotificationBroadcaster با استفاده از IHubContext - این کلاس در PEMS.Web
/// است (نه Persistence) تا وابستگی معماری درست‌جهت بماند.
/// SCRUM-1379: a message of a running transaction goes out after its commit and never when it is rolled back.
/// </summary>
public class SignalRNotificationBroadcaster(IHubContext<NotificationHub> hubContext, PEMSDbContext db) : INotificationBroadcaster
{
    private Task SendAsync(int userId, string method, params object?[] args)
    {
        ActionAfterCommit.Run(db, () => _ = hubContext.Clients.Group(NotificationHub.GroupFor(userId)).SendCoreAsync(method, args));
        return Task.CompletedTask;
    }

    public Task BroadcastNotificationAsync(int userId, NotificationDto notification, int unreadCount) => SendAsync(userId, "ReceiveNotification", new
    {
        notification.NotificationId,
        notification.Title,
        notification.Message,
        notification.LinkUrl,
        notification.RelatedType,
        notification.RelatedId,
        notification.CreatedDate,
        notification.IsRead
    }, unreadCount);

    public Task BroadcastUnreadCountAsync(int userId, int unreadCount) => SendAsync(userId, "UnreadCountChanged", unreadCount);
}
