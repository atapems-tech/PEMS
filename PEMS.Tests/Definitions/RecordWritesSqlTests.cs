using System.Text.Json.Nodes;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1302 (E1-A5 of SCRUM-1250), heavy: record.create and record.update through <c>RecordWrites</c> write the rows they wrote before the move (default, formula, numbering, the update
/// of the changed fields only). Run after R17 (the runner leaves SQL classes out of the light tiers).
/// </summary>
public sealed class RecordWritesSqlTests
{
    private const string Ticket = """
        { "titleField": "code",
          "fields": [
            { "slug": "code", "type": "text", "maxLength": 30, "numbering": "TK-{seq:3}", "title": { "fa": "شماره", "en": "Number" } },
            { "slug": "subject", "type": "text", "maxLength": 200, "required": true, "title": { "fa": "موضوع", "en": "Subject" } },
            { "slug": "priority", "type": "number", "default": 3, "title": { "fa": "اولویت", "en": "Priority" } },
            { "slug": "label", "type": "text", "maxLength": 300, "formula": "values.subject + '!'", "title": { "fa": "برچسب", "en": "Label" } } ] }
        """;

    private static readonly JsonObject Map = new() { ["subject"] = "subject", ["priority"] = "priority" };

    [Fact]
    public async Task Create_and_update_through_the_actions_write_their_rows()
    {
        await using var h = await ModelSqlHarness.StartAsync(("ticket", Ticket));
        var first = await h.CreateAsync("ticket", Map, new Dictionary<string, string?> { ["subject"] = "Printer", ["priority"] = null });
        Assert.True(first.Ok);
        Assert.True((await h.CreateAsync("ticket", Map, new Dictionary<string, string?> { ["subject"] = "Mail", ["priority"] = "1" })).Ok);
        Assert.Equal(["TK-001", "TK-002"], await h.ColumnAsync("ticket", "code"));
        Assert.Equal(["3", "1"], await h.ColumnAsync("ticket", "priority"));
        Assert.Equal(["Printer!", "Mail!"], await h.ColumnAsync("ticket", "label"));

        // an update of the subject only: the formula follows, the priority and the number stay
        var update = await h.UpdateAsync("ticket", new JsonObject { ["subject"] = "subject" }, new Dictionary<string, string?> { ["id"] = first.Returned!["id"], ["subject"] = "Scanner" });
        Assert.True(update.Ok);
        Assert.Equal(["Scanner!", "Mail!"], await h.ColumnAsync("ticket", "label"));
        Assert.Equal(["3", "1"], await h.ColumnAsync("ticket", "priority"));
        Assert.Equal(["TK-001", "TK-002"], await h.ColumnAsync("ticket", "code"));

        // what an action gives a stored row itself: written when the post does not carry it, and no default of a new row is written again
        var given = await h.RunAsync(new RecordUpdateAction(h.Scopes), new JsonObject { ["model"] = h.Key("ticket"), ["defaults"] = new JsonObject { ["subject"] = "Given" } },
            new Dictionary<string, string?> { ["id"] = first.Returned!["id"] });
        Assert.True(given.Ok);
        Assert.Equal(["Given!", "Mail!"], await h.ColumnAsync("ticket", "label"));
        Assert.Equal(["3", "1"], await h.ColumnAsync("ticket", "priority"));

        // required on create, for the changed fields on update
        Assert.False((await h.CreateAsync("ticket", Map, new Dictionary<string, string?> { ["subject"] = "", ["priority"] = "2" })).Ok);
        Assert.False((await h.UpdateAsync("ticket", new JsonObject { ["subject"] = "subject" }, new Dictionary<string, string?> { ["id"] = first.Returned!["id"], ["subject"] = "" })).Ok);
    }
}
