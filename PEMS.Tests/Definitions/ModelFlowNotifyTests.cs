using System.Reflection;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1303 (redesign C6, E1-C1 reframed): the <c>notify</c> effect of a model flow writes through the platform's <see cref="INotificationService"/>: one in-app notification to each active
/// user in one of the effect's roles, with the link to the record, in the language of the request. The effect is the runtime's own
/// (<c>ModelFlows.NotifyAsync</c>, which the move runs inside its transaction); it reads users and roles through EF, so it runs here on EF InMemory with synthetic users (desk.ticket).
/// </summary>
public sealed class ModelFlowNotifyTests
{
    private const string Reviewer = "Desk.Reviewer", Lead = "Desk.Lead";

    private static readonly RecordModel Ticket = ModelRecords.Parse("desk", "ticket", """{ "fields": [ { "slug": "title", "type": "text" } ] }""");

    private static readonly FlowTransition Approve = new("approve", "Approve", "تأیید", ["review"], "approved", [Reviewer], null, [], false);

    private static PEMSDbContext World(params (int Id, bool Active, string[] Roles)[] users)
    {
        var db = PemsDbContextFactory.CreateInMemory(nameof(ModelFlowNotifyTests) + Guid.NewGuid().ToString("N"));
        db.Roles.Add(new ApplicationRole(Reviewer) { Id = 1, NormalizedName = Reviewer.ToUpperInvariant() });
        db.Roles.Add(new ApplicationRole(Lead) { Id = 2, NormalizedName = Lead.ToUpperInvariant() });
        foreach (var (id, active, roles) in users)
        {
            db.Users.Add(new ApplicationUser { Id = id, UserName = "user" + id, NormalizedUserName = "USER" + id, IsActive = active, FullName = "User " + id });
            foreach (var role in roles) db.UserRoles.Add(new IdentityUserRole<int> { UserId = id, RoleId = role == Reviewer ? 1 : 2 });
        }
        db.SaveChanges();
        return db;
    }

    private static async Task<LetterTestNotifications> NotifyAsync(PEMSDbContext db, string culture, JsonObject? text = null, params string[] roles)
    {
        var notifications = new LetterTestNotifications();
        var services = new ServiceCollection().AddSingleton<INotificationService>(notifications).BuildServiceProvider();
        var effect = new FlowEffect("notify", null, null, null, roles.Length == 0 ? [Reviewer] : roles, text);
        var invocation = new ActionInvocation(new Dictionary<string, string?> { ["id"] = "7" }, culture, [Reviewer], "user1");
        var method = typeof(ModelFlows).GetMethod("NotifyAsync", BindingFlags.NonPublic | BindingFlags.Static)!;
        var on = Activator.CreateInstance(method.GetParameters()[0].ParameterType, services, db, Ticket, 7, new Dictionary<string, object?>(), null, invocation);
        await (Task)method.Invoke(null, [on, Approve, effect, CancellationToken.None])!;
        return notifications;
    }

    [Fact]
    public async Task Active_users_in_the_roles_get_one_notification_with_the_record_link()
    {
        using var db = World((1, true, new[] { Reviewer }), (2, true, new[] { Reviewer, Lead }), (3, true, new[] { Lead }), (4, true, Array.Empty<string>()));

        var sent = (await NotifyAsync(db, "en", null, Reviewer, Lead)).Sent;

        Assert.Equal(new[] { 1, 2, 3 }, sent.Select(s => s.UserId).Order());   // user 2 holds both roles and gets one
        Assert.All(sent, s => Assert.Equal("/desk/ticket/7", s.Link));
        Assert.All(sent, s => Assert.Equal(7, s.RelatedId));
        Assert.DoesNotContain(sent, s => s.UserId == 4);   // no role of the effect
    }

    [Fact]
    public async Task Inactive_users_are_skipped()
    {
        using var db = World((1, true, new[] { Reviewer }), (2, false, new[] { Reviewer }));

        var sent = (await NotifyAsync(db, "en")).Sent;

        Assert.Equal(1, Assert.Single(sent).UserId);
    }

    [Fact]
    public async Task Every_user_of_the_roles_is_notified_however_many()   // SCRUM-1384
    {
        using var db = World(Enumerable.Range(1, 250).Select(i => (i, true, new[] { Reviewer })).ToArray());

        var sent = (await NotifyAsync(db, "en")).Sent;

        Assert.Equal(250, sent.Count);
        Assert.Equal(250, sent.Select(s => s.UserId).Distinct().Count());
    }

    [Fact]
    public async Task The_text_follows_the_request_culture()
    {
        using var db = World((1, true, new[] { Reviewer }));
        var text = new JsonObject { ["en"] = "A ticket waits for you.", ["fa"] = "یک تیکت منتظر شماست." };

        var fa = Assert.Single((await NotifyAsync(db, "fa-IR", text)).Sent);
        Assert.Equal("تأیید", fa.Title);
        Assert.Equal("یک تیکت منتظر شماست.", fa.Message);

        var en = Assert.Single((await NotifyAsync(db, "en-US", text)).Sent);
        Assert.Equal("Approve", en.Title);
        Assert.Equal("A ticket waits for you.", en.Message);

        // no text in the effect: the record and the step, in the request's language
        Assert.Equal("desk.ticket record 7: Approve", Assert.Single((await NotifyAsync(db, "en")).Sent).Message);
        Assert.Equal("رکورد 7 از desk.ticket: تأیید", Assert.Single((await NotifyAsync(db, "fa")).Sent).Message);
    }
}
