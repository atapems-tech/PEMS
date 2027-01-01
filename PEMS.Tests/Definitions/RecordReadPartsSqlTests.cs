using System.Text.Json.Nodes;
using PEMS.Application.Grids;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1548, heavy: what the record engine reads beside a record, on SQL Server: the record whose number is nearest to a typed one, and the facts a list of checks judges by. Synthetic slugs
/// only.
/// </summary>
public sealed class RecordReadPartsSqlTests
{
    private static string Text(string slug) => $$"""{ "slug": "{{slug}}", "type": "text", "maxLength": 100, "title": { "fa": "متن", "en": "Text" } }""";

    private static string Model(params string[] texts) => $$"""{ "fields": [ {{string.Join(", ", texts.Select(Text))}} ] }""";

    private static async Task<List<Dictionary<string, object?>>> RowsAsync(IGridDataProvider provider, ModelSqlHarness h, string parameters, params (string Name, string Value)[] asked)
    {
        var given = JsonNode.Parse(h.Own(parameters))!.AsObject().ToDictionary(p => p.Key, p => (string?)(p.Value is JsonValue text ? text.ToString() : p.Value!.ToJsonString()));
        var request = new GridDataRequest(GridRequest.FromQuery(asked.Select(a => KeyValuePair.Create(a.Name, (string?)a.Value))), "en", ["Tester"], "tester", given);
        return (await provider.QueryAsync(request, default)).Items.Select(GridRows.Of).ToList();
    }

    [Fact]
    public async Task A_typed_number_finds_the_nearest_record_of_its_area()
    {
        await using var h = await ModelSqlHarness.StartAsync(("drawing", Model("number", "area", "name")), ("typed", Model("number", "area")));
        var plan = await h.AddAsync("drawing", ("number", "D-100"), ("area", "north"), ("name", "Plan"));
        var second = await h.AddAsync("drawing", ("number", "D-100 Rev 2"), ("area", "north"), ("name", "Second plan"));
        var south = await h.AddAsync("drawing", ("number", "D-200"), ("area", "south"), ("name", "South plan"));
        foreach (var (number, area) in new (string?, string)[] { ("D-100 Rev 2", "north"), ("D-100 Rev 7", "north"), ("D-200-A", "south"), ("D-200", "north"), (null, "north") })
            await h.AddAsync("typed", ("number", number), ("area", area));

        var rows = await RowsAsync(new RecordGridProvider(h.Scopes), h, """
            { "model": "@module.typed", "fields": ["number", "area"], "sort": ["id"],
              "nearest": [ { "name": "drawingId", "field": "number", "model": "@module.drawing", "code": "number", "match": { "area": "area" } },
                           { "name": "drawings", "field": "number", "model": "@module.drawing", "code": "number", "match": { "area": "area" }, "list": "name" } ] }
            """);

        // the same number, the same without its revision, the one that starts it; one of another area and an empty number find none
        Assert.Equal([second, plan, south, null, null], rows.OrderBy(r => (int)r["id"]!).Select(r => r["drawingId"]?.ToString()));
        Assert.Equal(["Plan, Second plan", "Plan, Second plan", "South plan", null, null], rows.OrderBy(r => (int)r["id"]!).Select(r => r["drawings"] as string));
    }

    [Fact]
    public async Task The_checks_of_a_record_judge_by_what_is_stored_now()
    {
        const string line = """
            { "fields": [ { "slug": "permit", "type": "lookup", "target": "@module.permit", "title": { "fa": "مجوز", "en": "Permit" } },
                          { "slug": "state", "type": "text", "maxLength": 20, "title": { "fa": "وضعیت", "en": "State" } },
                          { "slug": "part", "type": "text", "maxLength": 20, "title": { "fa": "قطعه", "en": "Part" } },
                          { "slug": "rank", "type": "number", "title": { "fa": "رتبه", "en": "Rank" } } ] }
            """;
        await using var h = await ModelSqlHarness.StartAsync(("permit", Model("title")), ("line", line), ("part", Model("code", "name")));
        await h.AddAsync("part", ("code", "P1"), ("name", "Pump"));
        var permit = await h.AddAsync("permit", ("title", "First"));
        var other = await h.AddAsync("permit", ("title", "Second"));
        var open = await h.AddAsync("line", ("permit", permit), ("state", "open"), ("part", "P1"), ("rank", "2"));
        await h.AddAsync("line", ("permit", permit), ("state", "closed"), ("part", "X9"), ("rank", "1"));
        await h.AddAsync("line", ("permit", other), ("state", "closed"), ("part", "X9"), ("rank", "1"));
        async Task<IReadOnlyList<(bool, string)>> AnswersAsync(string id) => (await RowsAsync(new RecordChecksProvider(h.Scopes), h, """
            { "model": "@module.permit",
              "facts": [ { "as": "open", "model": "@module.line", "where": { "permit": "param:id", "state": "open" }, "count": true },
                         { "as": "last", "model": "@module.line", "where": { "permit": "param:id" }, "order": "rank", "desc": true },
                         { "as": "part", "model": "@module.part", "where": { "code": "param:facts.last.part" } } ],
              "checks": [ { "name": { "fa": "ردیف‌ها", "en": "Lines" }, "pass": "facts.open == 0", "passed": { "fa": "همه بسته است.", "en": "All are closed." },
                            "failed": { "fa": "باز: {= facts.open}", "en": "Open: {= facts.open}" } },
                          { "name": { "fa": "قطعه", "en": "Part" }, "pass": "facts.part != null", "passed": { "fa": "{= facts.part.name}", "en": "{= facts.part.name}" },
                            "failed": { "fa": "ناشناخته: {= facts.last.part}", "en": "Unknown: {= facts.last.part}" } } ] }
            """, ("f.id", id))).Select(r => ((bool)r["passed"]!, (string)r["detail"]!)).ToList();

        Assert.Equal([(false, "Open: 1"), (true, "Pump")], await AnswersAsync(permit));
        Assert.Equal([(true, "All are closed."), (false, "Unknown: X9")], await AnswersAsync(other));

        Assert.True((await h.UpdateAsync("line", new JsonObject { ["state"] = "state" }, new Dictionary<string, string?> { ["id"] = open, ["state"] = "closed" })).Ok);
        Assert.Equal([(true, "All are closed."), (true, "Pump")], await AnswersAsync(permit));
        Assert.Empty(await AnswersAsync("2000000000"));   // no such record
    }
}
