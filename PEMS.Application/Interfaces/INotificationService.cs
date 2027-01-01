using System.Globalization;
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

    /// <summary>A notification to every user of <paramref name="userIds"/>, each in the language they read in; <paramref name="otherwise"/> is the language
    /// of a user whose own is not known.</summary>
    Task TellAsync(IReadOnlyCollection<int> userIds, Func<CultureInfo, (string Title, string Message)> text, CultureInfo otherwise, string? linkUrl = null,
        string? relatedType = null, int? relatedId = null)
    {
        var (title, message) = text(otherwise);
        return CreateManyAsync(userIds, title, message, linkUrl, relatedType, relatedId);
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
