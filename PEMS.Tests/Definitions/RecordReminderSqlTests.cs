using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Identity;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1384, heavy: a reminder run reaches the last row, though the rows before it stay in the condition (nobody to tell, so no stamp). Synthetic names only.</summary>
public sealed class RecordReminderSqlTests
{
    private const string Payload = """
        { "fields": [
            { "slug": "title", "type": "text", "maxLength": 120, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "owner", "type": "user", "title": { "fa": "مسئول", "en": "Owner" } },
            { "slug": "remind-at", "type": "datetime", "title": { "fa": "یادآوری", "en": "Remind at" } },
            { "slug": "notified-at", "type": "datetime", "title": { "fa": "گفته‌شده", "en": "Told at" } } ],
          "reminders": [
            { "name": "due", "at": "remind-at", "stamp": "notified-at", "to": [ "owner" ], "title": { "fa": "یادآوری", "en": "Reminder" }, "message": { "fa": "{title}", "en": "{title}" } } ] }
        """;

    [Fact]
    public async Task Rows_that_stay_in_the_condition_keep_no_later_row_waiting()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        await using var db = sql.NewContext();
        foreach (var statement in new[] { ModelSql.EnsureSchema("desk"), ModelSql.CreateTable(ModelTable.Parse("desk", "note", JsonNode.Parse(Payload)!.AsObject())) }) await db.Database.ExecuteSqlRawAsync(statement);
        db.Users.Add(new ApplicationUser { UserName = "note.owner", Email = "note.owner@example.test", FullName = "Note Owner" });
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO [desk].[note] ([title], [owner], [remind-at])
            SELECT TOP (1201) N'Nobody', N'gone.user', '2026-01-01' FROM sys.all_objects a CROSS JOIN sys.all_objects b;
            INSERT INTO [desk].[note] ([title], [owner], [remind-at]) VALUES (N'The last one', N'note.owner', '2026-01-02');
            """);
        var notifications = new LetterTestNotifications();
        var services = new ServiceCollection()
            .AddSingleton(db)
            .AddSingleton<IDefinitionStore>(new StubDefinitionStore(new PublishedDefinition(SlugKinds.Model, "desk.note", "core", 1, Payload, "n1")))
            .AddSingleton(sp => new RecordModelRegistry(sp.GetRequiredService<IDefinitionStore>()))
            .AddSingleton<INotificationService>(notifications)
            .BuildServiceProvider();

        var en = CultureInfo.GetCultureInfo("en");
        Assert.Equal(1, await RecordReminders.RunAsync(services, new DateTime(2026, 2, 1), en, timed: true, _ => true, default));
        Assert.Equal("The last one", Assert.Single(notifications.Sent).Message);
        Assert.Equal(0, await RecordReminders.RunAsync(services, new DateTime(2026, 2, 1), en, timed: true, _ => true, default));   // stamped: told once
    }
}
