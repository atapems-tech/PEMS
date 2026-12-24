using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1304 (E1-B12 of SCRUM-1250), heavy: an overdue letter gets one reminder per day through the timer run, and none once it is closed. Written now, run with the heavy tier after R17.
/// Synthetic names only.
/// </summary>
public sealed class ModelFlowTimerSqlTests
{
    private const string ModelPayload = """
        { "fields": [
            { "slug": "subject", "type": "text", "maxLength": 120, "title": { "fa": "موضوع", "en": "Subject" } },
            { "slug": "stage", "type": "status", "title": { "fa": "مرحله", "en": "Stage" } } ] }
        """;

    private const string Workflow = """
        { "slug": "letter", "model": "letter",
          "statuses": [
            { "slug": "sent", "title": { "en": "Sent", "fa": "ارسال‌شده" }, "initial": true },
            { "slug": "closed", "title": { "en": "Closed", "fa": "بسته" }, "final": true } ],
          "transitions": [
            { "slug": "close", "title": { "en": "Close", "fa": "بستن" }, "from": [ "sent" ], "to": "closed", "roles": [ "Letters.Secretary" ] } ],
          "timers": [
            { "status": "sent", "afterHours": 72, "repeatHours": 24,
              "notify": { "roles": [ "Letters.Secretary" ], "text": { "en": "The letter waits for an answer.", "fa": "نامه منتظر پاسخ است." } } } ] }
        """;

    private sealed class PersistingNotifications(PEMSDbContext db) : INotificationService
    {
        public async Task CreateAsync(int userId, string title, string message, string? linkUrl = null, string? relatedType = null, int? relatedId = null)
        {
            db.Notifications.Add(new Notification { UserId = userId, Title = title, Message = message, LinkUrl = linkUrl, RelatedType = relatedType, RelatedId = relatedId, CreatedDate = DateTime.Now });
            await db.SaveChangesAsync();
        }
        public Task<List<NotificationDto>> GetForUserAsync(int userId, bool unreadOnly = false) => throw new NotImplementedException();
        public Task<PagedResult<NotificationDto>> GetInboxAsync(int userId, string? filter, int page, int pageSize) => throw new NotImplementedException();
        public Task<int> GetUnreadCountAsync(int userId) => throw new NotImplementedException();
        public Task<bool> MarkAsReadAsync(int userId, int notificationId) => throw new NotImplementedException();
        public Task MarkAllAsReadAsync(int userId) => throw new NotImplementedException();
        public Task<string?> OpenAsync(int userId, int notificationId) => throw new NotImplementedException();
        public Task<bool> DismissAsync(int userId, int notificationId) => throw new NotImplementedException();
        public Task DismissAllAsync(int userId) => throw new NotImplementedException();
        public Task MarkRelatedReadAsync(int userId, string relatedType, int relatedId) => throw new NotImplementedException();
        public Task ResolveRelatedAsync(int? userId, string relatedType, int relatedId) => throw new NotImplementedException();
    }

    [Fact]
    public async Task An_overdue_letter_gets_one_reminder_per_day()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        await using var db = sql.NewContext();
        foreach (var key in new[] { "admin.workflow-history", "admin.workflow-task", "admin.workflow-candidate" })
        {
            var table = ModelTable.From(AdminModule.ShippedModels().Single(d => d.Key == key))!;
            foreach (var statement in new[] { ModelSql.EnsureSchema("admin"), ModelSql.CreateTable(table) }) await db.Database.ExecuteSqlRawAsync(statement);
        }
        foreach (var statement in new[] { ModelSql.EnsureSchema("mail"), ModelSql.CreateTable(ModelTable.Parse("mail", "letter", JsonNode.Parse(ModelPayload)!.AsObject())) })
            await db.Database.ExecuteSqlRawAsync(statement);
        var role = new ApplicationRole("Letters.Secretary") { NormalizedName = "LETTERS.SECRETARY" };
        var user = new ApplicationUser { UserName = "secretary.one", Email = "secretary.one@example.test", FullName = "Secretary One" };
        db.Roles.Add(role);
        db.Users.Add(user);
        await db.SaveChangesAsync();
        db.UserRoles.Add(new Microsoft.AspNetCore.Identity.IdentityUserRole<int> { UserId = user.Id, RoleId = role.Id });
        await db.SaveChangesAsync();

        var services = new ServiceCollection()
            .AddSingleton(db)
            .AddSingleton<IDefinitionStore>(new StubDefinitionStore(
                new PublishedDefinition(SlugKinds.Model, "mail.letter", "core", 1, ModelPayload, "m1"),
                new PublishedDefinition(SlugKinds.Workflow, "mail.letter", "core", 1, Workflow, "w1")))
            .AddSingleton<IDefinitionAccess>(new OpenDefinitionAccess())
            .AddSingleton(sp => new RecordTypeRegistry(sp.GetRequiredService<IDefinitionStore>()))
            .AddSingleton<INotificationService>(new PersistingNotifications(db))
            .BuildServiceProvider();
        var type = ModelRecords.Parse("mail", "letter", ModelPayload);
        var row = new Dictionary<string, object?>(StringComparer.Ordinal) { ["subject"] = "Request for the pump datasheet" };
        Assert.Null(await RecordWrites.CreateAsync(services, db, type, row, "mail.clerk", ["Mail.Clerk"], null, default));
        var id = Convert.ToInt32(row["id"], CultureInfo.InvariantCulture);
        var now = DateTime.UtcNow;
        var en = CultureInfo.GetCultureInfo("en");

        Assert.Equal(0, await ModelFlowTimers.RunAsync(services, now.AddHours(71), en, default));
        Assert.Equal(1, await ModelFlowTimers.RunAsync(services, now.AddHours(73), en, default));
        Assert.Equal(0, await ModelFlowTimers.RunAsync(services, now.AddHours(80), en, default));   // the same day: told already
        Assert.Equal(1, await ModelFlowTimers.RunAsync(services, now.AddHours(97), en, default));   // the next day
        Assert.Equal(2, await db.Notifications.CountAsync(n => n.RelatedId == id && n.RelatedType!.StartsWith("flow-timer:")));

        Assert.True((await ModelFlows.MoveAsync(services, type, id, "close", null, new ActionInvocation(new Dictionary<string, string?>(), "en", ["Letters.Secretary"], "secretary.one"), default)).Ok);
        Assert.Equal(0, await ModelFlowTimers.RunAsync(services, now.AddHours(200), en, default));   // closed: the timer stops

        // SCRUM-1384: a run reaches every record, however many wait before the last one
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO [admin].[workflow-task] ([module], [model], [record], [status], [entered-at])
            SELECT TOP (1201) N'mail', N'letter', 1000 + ROW_NUMBER() OVER (ORDER BY (SELECT NULL)), N'sent', SYSUTCDATETIME() FROM sys.all_objects a CROSS JOIN sys.all_objects b;
            """);
        Assert.Equal(1201, await ModelFlowTimers.RunAsync(services, now.AddHours(73), en, default));
        Assert.Equal(0, await ModelFlowTimers.RunAsync(services, now.AddHours(73), en, default));   // each told once
    }
}
