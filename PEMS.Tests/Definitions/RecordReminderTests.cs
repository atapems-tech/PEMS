using System.Globalization;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1210: record-type reminders: the definition check, the rows a reminder is due for and the filled texts.</summary>
public sealed class RecordReminderTests
{
    private const string Fields = """
        "titleField": "code",
        "fields": [ { "slug": "code", "type": "text", "maxLength": 30, "title": { "fa": "کد", "en": "Code" } }, { "slug": "description", "type": "text", "title": { "fa": "شرح", "en": "Description" } },
                    { "slug": "description-fa", "type": "text", "title": { "fa": "شرح فارسی", "en": "Persian description" } },
                    { "slug": "doer", "type": "user", "title": { "fa": "انجام‌دهنده", "en": "Doer" } }, { "slug": "owner", "type": "user", "title": { "fa": "مالک", "en": "Owner" } },
                    { "slug": "due-on", "type": "date", "title": { "fa": "سررسید", "en": "Due on" } }, { "slug": "state", "type": "text", "maxLength": 20, "title": { "fa": "وضعیت", "en": "State" } } ]
        """;

    private const string Overdue = """
        { "name": "overdue", "when": "values['due-on'] != null and diffDays(today(), values['due-on']) > 0 and values.state != 'DONE'", "to": ["doer", "owner"],
          "title": { "fa": "اقدام سررسید گذشته", "en": "Overdue action" }, "message": { "fa": "{description} در {due-on}", "en": "{code}: {description} was due on {due-on}" }, "url": "/p/x-details?id={id}" }
        """;

    private static IReadOnlyList<DefinitionFieldError> Check(string reminders)
        => new ModelDefinitionKind().Validate("{" + Fields + ", \"reminders\": " + reminders + "}", new DefinitionLimits());

    [Fact]
    public void A_valid_reminder_is_read_and_a_wrong_one_is_named()
    {
        Assert.Empty(Check("[" + Overdue + "]"));
        var type = ModelRecords.Parse("x", "action", "{" + Fields + ", \"reminders\": [" + Overdue + "]}");
        var reminder = Assert.Single(type.Reminders!);
        Assert.Equal(new[] { "doer", "owner" }, reminder.To);
        Assert.Equal("Overdue action", reminder.Title.Resolve(CultureInfo.GetCultureInfo("en")));

        Assert.Contains(Check("[]"), e => e.Pointer == "/reminders");
        Assert.Contains(Check("[" + Overdue.Replace("[\"doer\", \"owner\"]", "[\"code\"]") + "]"), e => e.Pointer == "/reminders/0/to/0");
        Assert.Contains(Check("[" + Overdue.Replace("\"when\": \"values['due-on']", "\"when\": \"values['due-on'] ((") + "]"), e => e.Pointer == "/reminders/0/when");
        Assert.Contains(Check("[" + Overdue.Replace("/p/x-details", "https://x/p") + "]"), e => e.Pointer == "/reminders/0/url");
        Assert.Contains(Check("[" + Overdue.Replace("{code}:", "{missing}:") + "]"), e => e.Pointer == "/reminders/0/message");
        Assert.Contains(Check("[" + Overdue + ", " + Overdue + "]"), e => e.Pointer == "/reminders/1/name");
        Assert.Contains(Check("[" + Overdue.Replace("\"to\":", "\"cc\": [], \"to\":") + "]"), e => e.Pointer == "/reminders/0/cc");
    }

    [Fact]
    public void A_reminder_is_due_for_the_matching_rows_once_per_person()
    {
        var type = ModelRecords.Parse("x", "action", "{" + Fields + ", \"reminders\": [" + Overdue + "]}");
        var rows = new List<IReadOnlyDictionary<string, object?>>
        {
            new Dictionary<string, object?> { ["id"] = 1, ["due-on"] = new DateTime(2026, 12, 1), ["state"] = "OPEN", ["doer"] = "ali", ["owner"] = "sara" },
            new Dictionary<string, object?> { ["id"] = 2, ["due-on"] = new DateTime(2026, 12, 1), ["state"] = "DONE", ["doer"] = "ali", ["owner"] = null },
            new Dictionary<string, object?> { ["id"] = 3, ["due-on"] = new DateTime(2026, 12, 20), ["state"] = "OPEN", ["doer"] = "ali", ["owner"] = null },
            new Dictionary<string, object?> { ["id"] = 4, ["due-on"] = null, ["state"] = "OPEN", ["doer"] = "ali", ["owner"] = null },
            new Dictionary<string, object?> { ["id"] = 5, ["due-on"] = new DateTime(2026, 11, 1), ["state"] = "OPEN", ["doer"] = "ALI", ["owner"] = "ali" },
        };
        var due = RecordReminders.Due(type.Reminders![0], rows, new DateTime(2026, 12, 9, 7, 0, 0));
        Assert.Equal(new[] { (1, "ali"), (1, "sara"), (5, "ALI") }, due.ToArray());
    }

    [Fact]
    public void The_texts_take_the_row_values_and_the_persian_twin()
    {
        var row = new Dictionary<string, object?> { ["id"] = 7, ["code"] = "A-1", ["description"] = "Fence", ["description-fa"] = "حصار", ["due-on"] = new DateTime(2026, 12, 1) };
        Assert.Equal("A-1: Fence was due on 2026-12-01", RecordReminders.Fill("{code}: {description} was due on {due-on}", row, CultureInfo.GetCultureInfo("en")));
        Assert.Equal("حصار در 2026-12-01", RecordReminders.Fill("{description} در {due-on}", row, CultureInfo.GetCultureInfo("fa")));
        Assert.Equal("/p/x?id=7&c=A-1%20x", RecordReminders.Fill("/p/x?id={id}&c={code}", new Dictionary<string, object?>(row) { ["code"] = "A-1 x" }, CultureInfo.InvariantCulture, escape: true));
        Assert.Equal("{unknown}", RecordReminders.Fill("{unknown}", row, CultureInfo.InvariantCulture));
    }
}
