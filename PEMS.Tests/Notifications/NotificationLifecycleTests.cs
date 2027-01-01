using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Controllers;
using PEMS.Web.Hubs;

namespace PEMS.Tests.Notifications;

/// <summary>
/// The life of a notification (unread, read, dismissed or resolved), its owner, the SignalR identity and the hooks that make one (task, letter).
/// Database in memory; a fake records the live messages.
/// </summary>
public class NotificationLifecycleTests
{
    private sealed class RecordingBroadcaster : INotificationBroadcaster
    {
        public List<(int UserId, NotificationDto N, int Unread)> Sent { get; } = new();
        public List<(int UserId, int Unread)> Counts { get; } = new();

        public Task BroadcastNotificationAsync(int userId, NotificationDto notification, int unreadCount)
        { Sent.Add((userId, notification, unreadCount)); return Task.CompletedTask; }

        public Task BroadcastUnreadCountAsync(int userId, int unreadCount)
        { Counts.Add((userId, unreadCount)); return Task.CompletedTask; }
    }

    private static (NotificationService Svc, PEMSDbContext Ctx, RecordingBroadcaster Bc) Create(string name)
    {
        var ctx = PemsDbContextFactory.CreateInMemory($"Notif_{name}");
        var bc = new RecordingBroadcaster();
        return (new NotificationService(ctx, bc), ctx, bc);
    }

    // ---------------- The life of a notification ----------------

    private static async Task<List<NotificationDto>> ActiveAsync(NotificationService svc, int userId) => (await svc.GetInboxAsync(userId, "all", 1, 25)).Items;

    [Fact]
    public async Task CreateMany_tells_every_user_once_with_their_own_unread_count()   // SCRUM-1384
    {
        var (svc, ctx, bc) = Create(nameof(CreateMany_tells_every_user_once_with_their_own_unread_count));
        await svc.CreateAsync(7, "before", "m");

        await svc.CreateManyAsync(Enumerable.Range(1, 1201).ToList(), "t", "m", "/x", "model:a.b", 5);

        Assert.Equal(1201, await ctx.Notifications.CountAsync(x => x.RelatedId == 5));
        Assert.Equal(1201, bc.Sent.Where(s => s.N.Title == "t").Select(s => s.UserId).Distinct().Count());
        Assert.Equal(2, bc.Sent.Single(s => s.UserId == 7 && s.N.Title == "t").Unread);
        Assert.Equal(1, bc.Sent.Single(s => s.UserId == 1201).Unread);
    }

    [Fact]
    public async Task Each_reader_is_told_in_their_own_language_and_an_unknown_one_in_the_language_of_the_sender()   // SCRUM-1413
    {
        var (svc, ctx, bc) = Create(nameof(Each_reader_is_told_in_their_own_language_and_an_unknown_one_in_the_language_of_the_sender));
        foreach (var (id, language) in new[] { (1, "fa"), (2, "en"), (3, null) })
            ctx.Users.Add(new() { Id = id, UserName = "u" + id, FullName = "User " + id, Language = language });
        await ctx.SaveChangesAsync();

        await svc.TellAsync([1, 2, 3], culture => (culture.Name, "m"), System.Globalization.CultureInfo.GetCultureInfo("fa"));

        Assert.Equal([(1, "fa"), (2, "en"), (3, "fa")], bc.Sent.Select(s => (s.UserId, s.N.Title)).Order());
    }

    [Fact]
    public async Task Create_PersistsUnread_AndBroadcastsOnlyToRecipientWithAuthoritativeCount()
    {
        var (svc, ctx, bc) = Create(nameof(Create_PersistsUnread_AndBroadcastsOnlyToRecipientWithAuthoritativeCount));

        await svc.CreateAsync(1, "t1", "m", "/x", "Letter", 5);
        await svc.CreateAsync(1, "t2", "m");

        var n = await ctx.Notifications.FirstAsync(x => x.Title == "t1");
        Assert.False(n.IsRead);
        Assert.Null(n.DismissedDate);
        Assert.Equal(2, bc.Sent.Count);
        Assert.All(bc.Sent, s => Assert.Equal(1, s.UserId));
        Assert.Equal(new[] { 1, 2 }, bc.Sent.Select(s => s.Unread).ToArray());
        Assert.NotEqual(0, bc.Sent[0].N.NotificationId);
        Assert.Equal("Letter", bc.Sent[0].N.RelatedType);
    }

    [Fact]
    public async Task MarkRead_ThenCounts_Decrease_AndStayInActiveList()
    {
        var (svc, _, _) = Create(nameof(MarkRead_ThenCounts_Decrease_AndStayInActiveList));
        await svc.CreateAsync(1, "a", "m");
        var id = (await ActiveAsync(svc, 1)).Single().NotificationId;

        Assert.True(await svc.MarkAsReadAsync(1, id));

        Assert.Equal(0, await svc.GetUnreadCountAsync(1));
        Assert.True((await ActiveAsync(svc, 1)).Single().IsRead);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Dismiss_UnreadOrRead_RemovesFromActive_KeepsRecord(bool readFirst)
    {
        var (svc, ctx, _) = Create($"{nameof(Dismiss_UnreadOrRead_RemovesFromActive_KeepsRecord)}_{readFirst}");
        await svc.CreateAsync(1, "a", "m");
        var id = (await ActiveAsync(svc, 1)).Single().NotificationId;
        if (readFirst) await svc.MarkAsReadAsync(1, id);

        Assert.True(await svc.DismissAsync(1, id));

        Assert.Empty(await ActiveAsync(svc, 1));
        Assert.Equal(0, await svc.GetUnreadCountAsync(1));
        Assert.Equal(1, await ctx.Notifications.CountAsync());           // soft: never deleted from the table
        var inbox = await svc.GetInboxAsync(1, "dismissed", 1, 25);
        Assert.Single(inbox.Items);
        Assert.Empty((await svc.GetInboxAsync(1, "all", 1, 25)).Items);
    }

    [Fact]
    public async Task MarkAll_AffectsOnlyCallerNotifications()
    {
        var (svc, _, _) = Create(nameof(MarkAll_AffectsOnlyCallerNotifications));
        await svc.CreateAsync(1, "a", "m");
        await svc.CreateAsync(2, "b", "m");

        await svc.MarkAllAsReadAsync(1);

        Assert.Equal(0, await svc.GetUnreadCountAsync(1));
        Assert.Equal(1, await svc.GetUnreadCountAsync(2));
    }

    [Fact]
    public async Task DismissAll_AffectsOnlyCallerNotifications()
    {
        var (svc, _, _) = Create(nameof(DismissAll_AffectsOnlyCallerNotifications));
        await svc.CreateAsync(1, "a", "m");
        await svc.CreateAsync(2, "b", "m");

        await svc.DismissAllAsync(1);

        Assert.Empty(await ActiveAsync(svc, 1));
        Assert.Single(await ActiveAsync(svc, 2));
    }

    [Fact]
    public async Task InboxFilters_SeparateUnreadReadAndDismissed()
    {
        var (svc, _, _) = Create(nameof(InboxFilters_SeparateUnreadReadAndDismissed));
        await svc.CreateAsync(1, "unread", "m");
        await svc.CreateAsync(1, "read", "m");
        await svc.CreateAsync(1, "dismissed", "m");
        var all = await ActiveAsync(svc, 1);
        await svc.MarkAsReadAsync(1, all.Single(x => x.Title == "read").NotificationId);
        await svc.DismissAsync(1, all.Single(x => x.Title == "dismissed").NotificationId);

        Assert.Equal(new[] { "unread" }, (await svc.GetInboxAsync(1, "unread", 1, 25)).Items.Select(x => x.Title).ToArray());
        Assert.Equal(new[] { "read" }, (await svc.GetInboxAsync(1, "read", 1, 25)).Items.Select(x => x.Title).ToArray());
        Assert.Equal(new[] { "dismissed" }, (await svc.GetInboxAsync(1, "dismissed", 1, 25)).Items.Select(x => x.Title).ToArray());
        Assert.Equal(2, (await svc.GetInboxAsync(1, "all", 1, 25)).TotalCount);
    }

    [Fact]
    public async Task Inbox_IsPaged_NotUnbounded()
    {
        var (svc, _, _) = Create(nameof(Inbox_IsPaged_NotUnbounded));
        for (var i = 0; i < 30; i++) await svc.CreateAsync(1, $"n{i}", "m");

        var page = await svc.GetInboxAsync(1, "all", 1, 20);

        Assert.Equal(20, page.Items.Count);
        Assert.Equal(30, page.TotalCount);
    }

    // ---------------- The owner (another user) ----------------

    [Fact]
    public async Task CrossUser_MarkRead_Dismiss_Open_AreRejected_AndNothingChanges()
    {
        var (svc, ctx, _) = Create(nameof(CrossUser_MarkRead_Dismiss_Open_AreRejected_AndNothingChanges));
        await svc.CreateAsync(2, "B's", "m", "/secret");
        var bId = (await ActiveAsync(svc, 2)).Single().NotificationId;

        Assert.False(await svc.MarkAsReadAsync(1, bId));
        Assert.False(await svc.DismissAsync(1, bId));
        Assert.Null(await svc.OpenAsync(1, bId));

        var n = await ctx.Notifications.SingleAsync();
        Assert.False(n.IsRead);
        Assert.Null(n.DismissedDate);
        Assert.Empty(await ActiveAsync(svc, 1));
    }

    // ---------------- Opening ----------------

    [Fact]
    public async Task Open_MarksReadAndReturnsLink()
    {
        var (svc, _, _) = Create(nameof(Open_MarksReadAndReturnsLink));
        await svc.CreateAsync(1, "a", "m", "/Letter/Details/9");
        var id = (await ActiveAsync(svc, 1)).Single().NotificationId;

        var link = await svc.OpenAsync(1, id);

        Assert.Equal("/Letter/Details/9", link);
        Assert.Equal(0, await svc.GetUnreadCountAsync(1));
        Assert.Equal("/Letter/Details/9", await svc.OpenAsync(1, id)); // a read notification opens its page too
    }

    // GET /x/notification-open: the shipped definition over the provider link-to (SCRUM-1087)
    private static Task<string?> OpenPathAsync(INotificationService service, int id)
        => PEMS.Web.Definitions.LinkToProvider.PathAsync(
            new ServiceCollection().AddSingleton<PEMS.Web.Definitions.ILinkTarget, PEMS.Web.Definitions.NotificationLinkTarget>().AddSingleton(service).AddSingleton<PEMS.Web.Security.ICurrentUserService>(new FakeCurrentUserService { UserId = 1 }).BuildServiceProvider(),
            ShippedDefinitions.Payload("data-source", "notification-open")["parameters"]!.AsObject(),
            new PEMS.Web.Definitions.DataSourceRequest("en", [], "someone", new Dictionary<string, string?>(), new Dictionary<string, string?> { ["id"] = id.ToString() }), CancellationToken.None);

    [Fact]
    public async Task Controller_Open_FollowsLinkAndMarksRead()
    {
        var (svc, _, _) = Create(nameof(Controller_Open_FollowsLinkAndMarksRead));
        await svc.CreateAsync(1, "a", "m", "/Task/Index");
        var id = (await ActiveAsync(svc, 1)).Single().NotificationId;

        var result = await OpenPathAsync(svc, id);

        Assert.Equal("/Task/Index", result);
        Assert.Equal(0, await svc.GetUnreadCountAsync(1));
    }

    [Fact]
    public async Task Controller_Open_ExternalUrl_IsNotFollowed()
    {
        var (svc, _, _) = Create(nameof(Controller_Open_ExternalUrl_IsNotFollowed));
        await svc.CreateAsync(1, "a", "m", "https://evil.example/x");
        var id = (await ActiveAsync(svc, 1)).Single().NotificationId;

        var result = await OpenPathAsync(svc, id);

        Assert.Equal("/p/notifications", result);
    }

    [Fact]
    public async Task UnreadCount_IsAuthoritativeAfterReconnect()
    {
        var (svc, _, _) = Create(nameof(UnreadCount_IsAuthoritativeAfterReconnect));
        await svc.CreateAsync(1, "missed while disconnected", "m");   // it came while SignalR was disconnected
        await svc.CreateAsync(1, "second", "m");

        Assert.Equal(2, await svc.GetUnreadCountAsync(1));
    }

    // ---------------- Resolve, and the hooks that make one ----------------

    [Fact]
    public async Task MarkRelatedRead_DoesNotDismiss_AndIsScopedToUser()
    {
        var (svc, _, _) = Create(nameof(MarkRelatedRead_DoesNotDismiss_AndIsScopedToUser));
        await svc.CreateAsync(1, "a", "m", null, "Letter", 7);
        await svc.CreateAsync(2, "b", "m", null, "Letter", 7);

        await svc.MarkRelatedReadAsync(1, "Letter", 7);

        Assert.True((await ActiveAsync(svc, 1)).Single().IsRead);   // still in the active box
        Assert.Equal(1, await svc.GetUnreadCountAsync(2));
    }

    // ---------------- SignalR ----------------

    private sealed class FakeCaller : HubCallerContext
    {
        private readonly ClaimsPrincipal? _user;
        public FakeCaller(string connectionId, ClaimsPrincipal? user) { ConnectionId = connectionId; _user = user; }
        public override string ConnectionId { get; }
        public override string? UserIdentifier => null;
        public override ClaimsPrincipal? User => _user;
        public override IDictionary<object, object?> Items { get; } = new Dictionary<object, object?>();
        public override Microsoft.AspNetCore.Http.Features.IFeatureCollection Features { get; } = new Microsoft.AspNetCore.Http.Features.FeatureCollection();
        public override CancellationToken ConnectionAborted => CancellationToken.None;
        public override void Abort() { }
    }

    private sealed class RecordingGroups : IGroupManager
    {
        public List<(string ConnectionId, string Group)> Added { get; } = new();
        public Task AddToGroupAsync(string connectionId, string groupName, CancellationToken ct = default)
        { Added.Add((connectionId, groupName)); return Task.CompletedTask; }
        public Task RemoveFromGroupAsync(string connectionId, string groupName, CancellationToken ct = default) => Task.CompletedTask;
    }

    private static ClaimsPrincipal Principal(string? id) =>
        id == null ? new ClaimsPrincipal(new ClaimsIdentity())
                   : new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, id) }, "test"));

    [Fact]
    public void Hub_RequiresAuthentication()
    {
        Assert.NotNull(typeof(NotificationHub).GetCustomAttributes(typeof(AuthorizeAttribute), true).SingleOrDefault());
    }

    [Fact]
    public void Hub_JoinUserGroup_AcceptsNoClientSuppliedUserId()
    {
        Assert.Empty(typeof(NotificationHub).GetMethod(nameof(NotificationHub.JoinUserGroup))!.GetParameters());
    }

    [Fact]
    public async Task Hub_OnConnected_JoinsOnlyGroupOfAuthenticatedIdentity()
    {
        var groups = new RecordingGroups();
        var hub = new NotificationHub { Context = new FakeCaller("conn-A", Principal("1")), Groups = groups };

        await hub.OnConnectedAsync();

        Assert.Equal(new[] { ("conn-A", "user-1") }, groups.Added.ToArray());
        Assert.DoesNotContain(groups.Added, a => a.Group == "user-2");
    }

    [Fact]
    public async Task Hub_WithoutIdentityClaim_JoinsNoGroup()
    {
        var groups = new RecordingGroups();
        var hub = new NotificationHub { Context = new FakeCaller("conn-X", Principal(null)), Groups = groups };

        await hub.OnConnectedAsync();

        Assert.Empty(groups.Added);
    }

    private sealed class RecordingProxy : IClientProxy
    {
        public List<(string Method, object?[] Args)> Calls { get; } = new();
        public Task SendCoreAsync(string method, object?[] args, CancellationToken ct = default)
        { Calls.Add((method, args)); return Task.CompletedTask; }
    }

    private sealed class FakeClients : IHubClients
    {
        public Dictionary<string, RecordingProxy> Groups { get; } = new();
        public IClientProxy Group(string groupName)
        {
            if (!Groups.TryGetValue(groupName, out var p)) Groups[groupName] = p = new RecordingProxy();
            return p;
        }
        public IClientProxy All => throw new NotSupportedException();
        public IClientProxy AllExcept(IReadOnlyList<string> c) => throw new NotSupportedException();
        public IClientProxy Client(string c) => throw new NotSupportedException();
        public IClientProxy Clients(IReadOnlyList<string> c) => throw new NotSupportedException();
        public IClientProxy GroupExcept(string g, IReadOnlyList<string> c) => throw new NotSupportedException();
        public IClientProxy Groups_(IReadOnlyList<string> g) => throw new NotSupportedException();
        IClientProxy IHubClients<IClientProxy>.Groups(IReadOnlyList<string> g) => throw new NotSupportedException();
        public IClientProxy User(string u) => throw new NotSupportedException();
        public IClientProxy Users(IReadOnlyList<string> u) => throw new NotSupportedException();
    }

    private sealed class FakeHubContext : IHubContext<NotificationHub>
    {
        public FakeClients FakeClients { get; } = new();
        public IHubClients Clients => FakeClients;
        public IGroupManager Groups => new RecordingGroups();
    }

    [Fact]
    public async Task Broadcaster_SendsOnlyToRecipientGroup_WithNotificationIdAndCount()
    {
        var ctx = new FakeHubContext();
        var b = new SignalRNotificationBroadcaster(ctx, PemsDbContextFactory.CreateInMemory("Notif_push"));

        await b.BroadcastNotificationAsync(1, new NotificationDto { NotificationId = 42, Title = "t", RelatedType = "Letter", RelatedId = 3 }, 5);
        await b.BroadcastUnreadCountAsync(1, 4);

        Assert.Equal(new[] { "user-1" }, ctx.FakeClients.Groups.Keys.ToArray());
        var calls = ctx.FakeClients.Groups["user-1"].Calls;
        Assert.Equal("ReceiveNotification", calls[0].Method);
        Assert.Equal(5, calls[0].Args[1]);
        Assert.Contains("NotificationId = 42", calls[0].Args[0]!.ToString());
        Assert.Equal(("UnreadCountChanged", 4), (calls[1].Method, calls[1].Args[0]));
    }
}
