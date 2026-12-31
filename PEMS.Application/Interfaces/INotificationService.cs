using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

/// <summary>Notifications inside the program, for every module.</summary>
public interface INotificationService
{
    Task CreateAsync(int userId, string title, string message, string? linkUrl = null,
        string? relatedType = null, int? relatedId = null);

    /// <summary>The same notification to every user of <paramref name="userIds"/>, however many.</summary>
    async Task CreateManyAsync(IReadOnlyCollection<int> userIds, string title, string message, string? linkUrl = null, string? relatedType = null,
        int? relatedId = null)
    {
        foreach (var userId in userIds) await CreateAsync(userId, title, message, linkUrl, relatedType, relatedId);
    }

    /// <summary>Filter: all (the active ones) | unread | read | dismissed.</summary>
    Task<PagedResult<NotificationDto>> GetInboxAsync(int userId, string? filter, int page, int pageSize);

    Task<int> GetUnreadCountAsync(int userId);

    Task<bool> MarkAsReadAsync(int userId, int notificationId);

    Task MarkAllAsReadAsync(int userId);

    Task<string?> OpenAsync(int userId, int notificationId);

    Task<bool> DismissAsync(int userId, int notificationId);

    Task DismissAllAsync(int userId);

    Task MarkRelatedReadAsync(int userId, string relatedType, int relatedId);

    Task ResolveRelatedAsync(int? userId, string relatedType, int relatedId);
}
