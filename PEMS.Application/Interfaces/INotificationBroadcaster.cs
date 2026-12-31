using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

public interface INotificationBroadcaster
{
    Task BroadcastNotificationAsync(int userId, NotificationDto notification, int unreadCount);

    /// <summary>Brings the counter of all tabs of the same user up to date (read, dismiss, mark all).</summary>
    Task BroadcastUnreadCountAsync(int userId, int unreadCount);
}
