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

    /// <summary>SCRUM-1433: the rows of other models keep the value of a value list, so a value in use keeps its text and its row; its title stays free.</summary>
    [Fact]
    public async Task A_value_of_a_list_that_a_record_keeps_is_neither_renamed_nor_deleted()
    {
        await using var h = await ModelSqlHarness.StartAsync(("state", """
            { "titleField": "name", "options": { "value": "code", "label": "name" },
              "fields": [
                { "slug": "code", "type": "text", "maxLength": 20, "title": { "fa": "کد", "en": "Code" } },
                { "slug": "name", "type": "text", "maxLength": 100, "title": { "fa": "نام", "en": "Name" } } ] }
            """), ("job", """
            { "fields": [ { "slug": "state", "type": "choice", "list": "@module.state", "title": { "fa": "وضعیت", "en": "State" } } ] }
            """));
        JsonObject Both() => new() { ["code"] = "code", ["name"] = "name" };
        var used = await h.CreateAsync("state", Both(), new Dictionary<string, string?> { ["code"] = "PLANNED", ["name"] = "Planned" });
        var spare = await h.CreateAsync("state", Both(), new Dictionary<string, string?> { ["code"] = "SPARE", ["name"] = "Spare" });
        Assert.True((await h.CreateAsync("job", new JsonObject { ["state"] = "state" }, new Dictionary<string, string?> { ["state"] = "PLANNED" })).Ok);
        Task<ActionOutcome> Rename(ActionOutcome row, string code, string name)
            => h.UpdateAsync("state", Both(), new Dictionary<string, string?> { ["id"] = row.Returned!["id"], ["code"] = code, ["name"] = name });
        Task<ActionOutcome> Delete(ActionOutcome row)
            => h.RunAsync(new RecordDeleteAction(h.Scopes), new JsonObject { ["model"] = h.Key("state") }, new Dictionary<string, string?> { ["id"] = row.Returned!["id"] });

        Assert.False((await Rename(used, "READY", "Planned")).Ok);
        Assert.True((await Rename(used, "PLANNED", "In the plan")).Ok);
        Assert.True((await Rename(spare, "FREE", "Free")).Ok);
        Assert.False((await Delete(used)).Ok);
        Assert.True((await Delete(spare)).Ok);
        Assert.Equal(["PLANNED"], await h.ColumnAsync("state", "code"));
        Assert.Equal(["In the plan"], await h.ColumnAsync("state", "name"));
    }
}
