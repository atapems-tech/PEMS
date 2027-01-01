using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PEMS.Application.Common;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Services;

public class NotificationService : INotificationService
{
    private readonly PEMSDbContext _context;
    private readonly INotificationBroadcaster _broadcaster;
    private readonly ILogger<NotificationService>? _log;

    public NotificationService(PEMSDbContext context, INotificationBroadcaster broadcaster, ILogger<NotificationService>? log = null)
    {
        _log = log;
        _context = context;
        _broadcaster = broadcaster;
    }

    private IQueryable<Notification> Active(int userId) =>
        _context.Notifications.Where(x => x.UserId == userId && x.DismissedDate == null);

    private static NotificationDto Map(Notification x) => new()
    {
        NotificationId = x.NotificationId,
        Title = x.Title,
        Message = x.Message,
        LinkUrl = x.LinkUrl,
        RelatedType = x.RelatedType,
        RelatedId = x.RelatedId,
        IsRead = x.IsRead,
        DismissedDate = x.DismissedDate,
        CreatedDate = x.CreatedDate
    };

    public Task CreateAsync(int userId, string title, string message, string? linkUrl = null,
        string? relatedType = null, int? relatedId = null) => CreateManyAsync([userId], title, message, linkUrl, relatedType, relatedId);

    public async Task CreateManyAsync(IReadOnlyCollection<int> userIds, string title, string message, string? linkUrl = null,
        string? relatedType = null, int? relatedId = null)
    {
        foreach (var chunk in userIds.Chunk(500))   // one write and one count for each 500
        {
            var some = chunk.ToList();
            var created = some.Select(userId => new Notification
            {
                UserId = userId,
                Title = title,
                Message = message,
                LinkUrl = linkUrl,
                RelatedType = relatedType,
                RelatedId = relatedId,
                IsRead = false
            }).ToList();
            _context.Notifications.AddRange(created);
            await _context.SaveChangesAsync();

            try
            {
                var unread = await _context.Notifications.Where(x => some.Contains(x.UserId) && x.DismissedDate == null && !x.IsRead)
                    .GroupBy(x => x.UserId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count);
                foreach (var entity in created)
                    await _broadcaster.BroadcastNotificationAsync(entity.UserId, Map(entity), unread.GetValueOrDefault(entity.UserId));
            }
            catch (Exception ex)
            {
                // the live message is optional: its failure must not undo the notification
                _log?.LogWarning(ex, "The live message of a notification could not be sent.");
            }
        }
    }

    public async Task TellAsync(IReadOnlyCollection<int> userIds, Func<CultureInfo, (string Title, string Message)> text, CultureInfo otherwise,
        string? linkUrl = null, string? relatedType = null, int? relatedId = null)
    {
        var known = new Dictionary<int, string?>();
        foreach (var some in userIds.Chunk(500))
            foreach (var user in await _context.Users.Where(u => some.Contains(u.Id) && u.Language != null).Select(u => new { u.Id, u.Language }).ToListAsync())
                known[user.Id] = user.Language;
        foreach (var readers in userIds.GroupBy(id => known.GetValueOrDefault(id)))
        {
            var (title, message) = text(readers.Key is { } language ? CultureInfo.GetCultureInfo(language) : otherwise);
            await CreateManyAsync([.. readers], title, message, linkUrl, relatedType, relatedId);
        }
    }

    public async Task<PagedResult<NotificationDto>> GetInboxAsync(int userId, string? filter, int page, int pageSize)
    {
        IQueryable<Notification> query = (filter ?? "all").ToLowerInvariant() switch
        {
            "unread" => Active(userId).Where(x => !x.IsRead),
            "read" => Active(userId).Where(x => x.IsRead),
            "dismissed" => _context.Notifications.Where(x => x.UserId == userId && x.DismissedDate != null),
            _ => Active(userId)
        };

        page = page < 1 ? 1 : page;
        pageSize = DataGridPageSize.Normalize(pageSize);

        var total = await query.CountAsync();
        var items = await query.AsNoTracking()
            .OrderByDescending(x => x.CreatedDate)
            .ThenByDescending(x => x.NotificationId)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return new PagedResult<NotificationDto> { Items = items.Select(Map).ToList(), Page = page, PageSize = pageSize, TotalCount = total };
    }

    public async Task<int> GetUnreadCountAsync(int userId)
    {
        return await Active(userId).CountAsync(x => !x.IsRead);
    }

    public async Task<bool> MarkAsReadAsync(int userId, int notificationId)
    {
        var n = await _context.Notifications
            .FirstOrDefaultAsync(x => x.NotificationId == notificationId && x.UserId == userId);
        if (n == null) return false;

        if (!n.IsRead)
        {
            n.IsRead = true;
            n.ReadDate = Clock.Now;
            await _context.SaveChangesAsync();
            await SyncCountAsync(userId);
        }

        return true;
    }

    public async Task MarkAllAsReadAsync(int userId)
    {
        var items = await Active(userId).Where(x => !x.IsRead).ToListAsync();
        if (items.Count == 0) return;

        var now = Clock.Now;
        foreach (var n in items)
        {
            n.IsRead = true;
            n.ReadDate = now;
        }

        await _context.SaveChangesAsync();
        await SyncCountAsync(userId);
    }

    public async Task<string?> OpenAsync(int userId, int notificationId)
    {
        var n = await _context.Notifications
            .FirstOrDefaultAsync(x => x.NotificationId == notificationId && x.UserId == userId);
        if (n == null) return null;

        if (!n.IsRead)
        {
            n.IsRead = true;
            n.ReadDate = Clock.Now;
            await _context.SaveChangesAsync();
            await SyncCountAsync(userId);
        }

        return n.LinkUrl;
    }

    public async Task<bool> DismissAsync(int userId, int notificationId)
    {
        var n = await _context.Notifications
            .FirstOrDefaultAsync(x => x.NotificationId == notificationId && x.UserId == userId);
        if (n == null) return false;

        if (n.DismissedDate == null)
        {
            var now = Clock.Now;
            if (!n.IsRead) { n.IsRead = true; n.ReadDate = now; }
            n.DismissedDate = now;
            await _context.SaveChangesAsync();
            await SyncCountAsync(userId);
        }

        return true;
    }

    public async Task DismissAllAsync(int userId)
    {
        var items = await Active(userId).ToListAsync();
        if (items.Count == 0) return;

        var now = Clock.Now;
        foreach (var n in items)
        {
            if (!n.IsRead) { n.IsRead = true; n.ReadDate = now; }
            n.DismissedDate = now;
        }

        await _context.SaveChangesAsync();
        await SyncCountAsync(userId);
    }

    public async Task MarkRelatedReadAsync(int userId, string relatedType, int relatedId)
    {
        var items = await Active(userId)
            .Where(x => !x.IsRead && x.RelatedType == relatedType && x.RelatedId == relatedId)
            .ToListAsync();
        if (items.Count == 0) return;

        var now = Clock.Now;
        foreach (var n in items) { n.IsRead = true; n.ReadDate = now; }

        await _context.SaveChangesAsync();
        await SyncCountAsync(userId);
    }

    public async Task ResolveRelatedAsync(int? userId, string relatedType, int relatedId)
    {
        var query = _context.Notifications.Where(x =>
            x.DismissedDate == null && x.RelatedType == relatedType && x.RelatedId == relatedId);
        if (userId.HasValue) query = query.Where(x => x.UserId == userId.Value);

        var items = await query.ToListAsync();
        if (items.Count == 0) return;

        var now = Clock.Now;
        foreach (var n in items)
        {
            if (!n.IsRead) { n.IsRead = true; n.ReadDate = now; }
            n.DismissedDate = now;
        }

        await _context.SaveChangesAsync();

        foreach (var uid in items.Select(x => x.UserId).Distinct())
            await SyncCountAsync(uid);
    }

    private async Task SyncCountAsync(int userId)
    {
        try
        {
            await _broadcaster.BroadcastUnreadCountAsync(userId, await GetUnreadCountAsync(userId));
        }
        catch (Exception ex)
        {
            _log?.LogWarning(ex, "The live count of unread notifications could not be sent.");
        }
    }
}
