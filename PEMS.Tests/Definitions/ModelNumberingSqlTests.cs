using System.Text.Json.Nodes;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1284 (E1-A6 part a of SCRUM-1250), heavy: a numbered field of a model is filled inside the insert of the record engine (<see cref="RecordNumbering"/>, under an update lock) on SQL Server,
/// by record.create and by a workflow's create-record effect. Each test makes its own throwaway module schema (<see cref="ModelSqlHarness"/>). Run after R17.
/// </summary>
public sealed class ModelNumberingSqlTests
{
    private const string Request = """
        { "titleField": "request-no",
          "fields": [
            { "slug": "request-no", "type": "text", "maxLength": 30, "required": true, "numbering": "TXR-{jyyyy}-{seq:4}", "title": { "fa": "شماره درخواست", "en": "Request no." } },
            { "slug": "subject", "type": "text", "maxLength": 200, "title": { "fa": "موضوع", "en": "Subject" } },
            { "slug": "stage", "type": "status", "title": { "fa": "مرحله", "en": "Stage" } } ] }
        """;

    private const string Note = """
        { "fields": [
            { "slug": "note-no", "type": "text", "maxLength": 30, "required": true, "numbering": "NT-{seq:3}", "title": { "fa": "شماره یادداشت", "en": "Note no." } },
            { "slug": "request", "type": "lookup", "target": "@module.request", "title": { "fa": "درخواست", "en": "Request" } } ] }
        """;

    private const string Flow = """
        { "slug": "review",
          "statuses": [
            { "slug": "open", "title": { "en": "Open", "fa": "باز" }, "initial": true },
            { "slug": "closed", "title": { "en": "Closed", "fa": "بسته" }, "final": true } ],
          "transitions": [
            { "slug": "close", "title": { "en": "Close", "fa": "بستن" }, "from": [ "open" ], "to": "closed", "effects": [ { "kind": "create-record", "model": "@module.note" } ] } ] }
        """;

    private static readonly JsonObject Map = new() { ["request-no"] = "request-no", ["subject"] = "subject" };

    private static string Prefix => RecordNumbering.Prefix("TXR-{jyyyy}-{seq:4}", DateTime.Now);

    private static Dictionary<string, string?> Values(string? number, string subject) => new(StringComparer.Ordinal) { ["request-no"] = number, ["subject"] = subject };

    [Fact]
    public async Task Two_creates_get_consecutive_numbers()
    {
        await using var h = await ModelSqlHarness.StartAsync(("request", Request));
        var first = await h.CreateAsync("request", Map, Values(null, "One"));
        var second = await h.CreateAsync("request", Map, Values("", "Two"));
        Assert.True(first.Ok && second.Ok);
        Assert.Equal(new[] { Prefix + "0001", Prefix + "0002" }, await h.ColumnAsync("request", "request-no"));
        Assert.Equal(Prefix + "0002", second.Returned!["request-no"]);
    }

    [Fact]
    public async Task A_posted_number_is_kept()
    {
        await using var h = await ModelSqlHarness.StartAsync(("request", Request));
        Assert.True((await h.CreateAsync("request", Map, Values("OLD-7", "Moved"))).Ok);
        Assert.True((await h.CreateAsync("request", Map, Values(null, "New"))).Ok);
        Assert.Equal(new[] { "OLD-7", Prefix + "0001" }, await h.ColumnAsync("request", "request-no"));
    }

    [Fact]
    public async Task The_sequence_restarts_with_a_new_prefix()
    {
        await using var h = await ModelSqlHarness.StartAsync(("request", Request));
        var lastYear = RecordNumbering.Prefix("TXR-{jyyyy}-{seq:4}", DateTime.Now.AddYears(-1));
        Assert.True((await h.CreateAsync("request", Map, Values(lastYear + "0041", "Last year"))).Ok);
        Assert.True((await h.CreateAsync("request", Map, Values(null, "This year"))).Ok);
        Assert.Equal(Prefix + "0001", (await h.ColumnAsync("request", "request-no"))[1]);
    }

    [Fact]
    public async Task A_create_record_effect_numbers_the_new_row()
    {
        await using var h = await ModelSqlHarness.StartAsync(("request", Request), ("note", Note));
        h.Workflow("request", Flow);
        var created = await h.CreateAsync("request", Map, Values(null, "One"));
        Assert.True(created.Ok);
        var moved = await h.RunAsync(new WorkflowTransitionAction(h.Scopes), new JsonObject { ["recordType"] = h.Key("request") },
            new Dictionary<string, string?>(StringComparer.Ordinal) { ["id"] = created.Returned!["id"], ["transition"] = "close" });
        Assert.True(moved.Ok);
        Assert.Equal(new[] { "NT-001" }, await h.ColumnAsync("note", "note-no"));
        Assert.Equal(new[] { created.Returned!["id"] }, await h.ColumnAsync("note", "request"));
    }

    private const string Letter = """
        { "titleField": "letter-no",
          "fields": [
            { "slug": "letter-no", "type": "text", "maxLength": 30, "unique": true, "numbering": "ENG-{yyyy}-{counter:Letter:ENG-{yyyy}:5}", "title": { "fa": "شماره", "en": "No." } },
            { "slug": "subject", "type": "text", "maxLength": 200, "title": { "fa": "موضوع", "en": "Subject" } } ] }
        """;

    private static readonly JsonObject LetterMap = new() { ["letter-no"] = "letter-no", ["subject"] = "subject" };

    private static Dictionary<string, string?> LetterValues(string? number, string subject) => new(StringComparer.Ordinal) { ["letter-no"] = number, ["subject"] = subject };

    // SCRUM-1250 (wave 2 letters): a number typed above the counter is never given twice; the counter is lifted to the highest number the field holds
    [Fact]
    public async Task A_counter_pattern_skips_a_number_typed_above_the_counter()
    {
        await using var h = await ModelSqlHarness.StartAsync(("letter", Letter));
        var year = DateTime.Now.Year;
        string No(int n) => $"ENG-{year}-{n:D5}";
        for (var i = 0; i < 5; i++) Assert.True((await h.CreateAsync("letter", LetterMap, LetterValues(null, "Auto"))).Ok);
        Assert.True((await h.CreateAsync("letter", LetterMap, LetterValues(No(6), "Typed"))).Ok);   // above the counter (at 5)
        var next = await h.CreateAsync("letter", LetterMap, LetterValues(null, "Auto"));
        Assert.True(next.Ok);
        Assert.Equal(No(7), next.Returned!["letter-no"]);
        Assert.True((await h.CreateAsync("letter", LetterMap, LetterValues(No(8), "Typed"))).Ok);
        var after = await h.CreateAsync("letter", LetterMap, LetterValues(null, "Auto"));
        Assert.Equal(No(9), after.Returned!["letter-no"]);
        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 }.Select(No), await h.ColumnAsync("letter", "letter-no"));
    }

    [Fact]
    public async Task Two_counter_numbers_in_a_row_are_consecutive()
    {
        await using var h = await ModelSqlHarness.StartAsync(("letter", Letter));
        var first = await h.CreateAsync("letter", LetterMap, LetterValues(null, "One"));
        var second = await h.CreateAsync("letter", LetterMap, LetterValues(null, "Two"));
        Assert.Equal($"ENG-{DateTime.Now.Year}-00001", first.Returned!["letter-no"]);
        Assert.Equal($"ENG-{DateTime.Now.Year}-00002", second.Returned!["letter-no"]);
    }
}
