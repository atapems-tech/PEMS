using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1066: the generic row sets (<see cref="RecordSets"/>): the steps of a set, the checks of a definition. Pure: the rows of a table are given by the test.</summary>
public sealed class RecordSetsTests
{
    internal static Dictionary<string, object?> Row(params (string Name, object? Value)[] values) => values.ToDictionary(v => v.Name, v => v.Value is int i ? (decimal)i : v.Value, StringComparer.Ordinal);

    internal static async Task<RecordSets> RunAsync(JsonObject sets, Dictionary<string, Dictionary<string, object?>[]> tables, Dictionary<string, object?>? posted = null, params string[] permissions)
    {
        var run = new RecordSets(null!, null!, posted ?? [], new Dictionary<string, object?> { ["employee"] = 7m }, new DateTime(2026, 12, 23, 9, 0, 0), permissions)
        {
            Given = name => tables.GetValueOrDefault(name, []).Select(r => new Dictionary<string, object?>(r, StringComparer.Ordinal)).ToList(),
        };
        await run.RunAsync((JsonObject)Keyed(sets)!, CancellationToken.None);   // every shipped calculation is tested as the store keeps it
        return run;
    }

    internal static string Column(IEnumerable<Dictionary<string, object?>> rows, string name) => string.Join("|", rows.Select(r => RecordSets.TextOf(r[name])));

    /// <summary>The same JSON with the keys of every object sorted, as the definition store keeps a payload, or sorted backwards. Lists keep their order.</summary>
    internal static JsonNode? Keyed(JsonNode? node, bool backwards = false) => node switch
    {
        JsonObject o => new JsonObject((backwards ? o.OrderByDescending(p => p.Key, StringComparer.Ordinal) : o.OrderBy(p => p.Key, StringComparer.Ordinal)).Select(p => KeyValuePair.Create(p.Key, Keyed(p.Value, backwards)))),
        JsonArray a => new JsonArray(a.Select(x => Keyed(x, backwards)).ToArray()),
        _ => node?.DeepClone(),
    };

    private static JsonObject Json(string text) => (JsonObject)JsonNode.Parse(text)!;

    private const string Shop = """
        { "orders": { "model": "shop.order", "fields": { "id": "id", "item": "item", "quantity": "quantity", "notes": "notes" } },
          "stock": { "model": "shop.stock", "fields": { "item": "item", "quantity": "quantity" } },
          "lines": { "from": "orders", "join": { "held": { "set": "stock", "on": { "item": "row.item" } } }, "add": { "left": "coalesce(held.quantity, 0) - row.quantity", "low": "row.left < 0" },
            "codes": { "issues": [ { "code": "NoStock", "when": "isEmpty(held)" }, { "code": "Short", "when": "row.low" } ] }, "digest": { "print": [ "item", "quantity" ] }, "sort": [ "-quantity" ], "number": "index" },
          "totals": { "from": "lines", "group": { "by": [ "item" ], "measures": { "quantity": { "fn": "sum", "expr": "row.quantity" }, "lines": { "fn": "count" }, "issues": { "fn": "list", "expr": "row.issues" } } } },
          "copied": { "from": "totals", "codes": { "all": [ { "list": "row.issues" }, { "code": "Many", "when": "row.lines > 1" } ] } },
          "same": { "from": "lines", "join": { "order": { "set": "orders", "on": "row.id" } }, "add": { "asked": "order.quantity" } },
          "parts": { "from": "orders", "split": { "field": "notes", "by": ";", "as": "note" }, "when": "not isEmpty(row.note)" } }
        """;

    private static readonly Dictionary<string, Dictionary<string, object?>[]> Tables = new()
    {
        ["orders"] = [Row(("id", 1), ("item", 10), ("quantity", 2), ("notes", "a;b")), Row(("id", 2), ("item", 10), ("quantity", 5), ("notes", null)), Row(("id", 3), ("item", 11), ("quantity", 1), ("notes", "c"))],
        ["stock"] = [Row(("item", 10), ("quantity", 4))],
    };

    [Fact]
    public async Task A_set_joins_adds_codes_sorts_and_numbers_its_rows()
    {
        var lines = (await RunAsync(Json(Shop), Tables))["lines"];

        Assert.Equal("5|2|1", Column(lines, "quantity"));
        Assert.Equal("-1|2|-1", Column(lines, "left"));
        Assert.Equal("Short||NoStock,Short", Column(lines, "issues"));
        Assert.Equal("1|2|3", Column(lines, "index"));
        Assert.Equal(3, lines.Select(l => l["print"]).Distinct().Count());
    }

    [Fact]
    public async Task A_group_measures_its_rows_and_a_code_list_takes_the_codes_of_another()
    {
        var run = await RunAsync(Json(Shop), Tables);

        Assert.Equal(("10|11", "7|1"), (Column(run["totals"], "item"), Column(run["totals"], "quantity")));
        Assert.Equal("Many,Short|NoStock,Short", Column(run["copied"], "all"));
        Assert.Equal("5|2|1", Column(run["same"], "asked"));
        Assert.Equal("a|b|c", Column(run["parts"], "note"));
    }

    [Theory]
    [InlineData("""{ "a": { "from": "b" } }""")]                                                                             // a set that is not declared
    [InlineData("""{ "a": { "from": "a" } }""")]                                                                             // itself
    [InlineData("""{ "a": { "from": "b" }, "b": { "from": "a" } }""")]                                                       // a circle
    [InlineData("""{ "a": { "model": "shop.order", "fields": { "id": "id" }, "when": "sets.b.size > 0" }, "b": { "from": "a" } }""")]                                       // a circle through an expression
    [InlineData("""{ "a": { "model": "shop.order", "fields": { "id": "id" }, "when": "sets.c.size > 0" } }""")]                                                             // an expression names an unknown set
    [InlineData("""{ "a": { "model": "shop.order", "fields": { "id": "id" }, "add": { "x": "row.y", "y": "row.x" } } }""")]                                                 // columns in a circle
    [InlineData("""{ "a": { "model": "shop.order", "fields": { "id": "id" }, "add": { "x": "row[posted.name]" } } }""")]                                                    // which column it reads is not said
    [InlineData("""{ "a": { "model": "shop.order", "fields": { "id": "id" } }, "b": { "from": "a", "join": { "p": { "set": "a", "on": "q.id" }, "q": { "set": "a", "on": "p.id" } } } }""")]   // joins in a circle
    [InlineData("""{ "a": { "model": "shop.order" } }""")]                                                                   // no fields
    [InlineData("""{ "a": { "model": "shop.order", "fields": { "id": "id" }, "wrong": 1 } }""")]
    [InlineData("""{ "a": { "model": "shop.order", "fields": { "id": "id" }, "add": { "x": "other.id" } } }""")]             // an unknown root
    [InlineData("""{ "a": { "model": "shop.order", "fields": { "id": "id" }, "codes": { "x": [ { "list": "row.id", "code": "A" } ] } } }""")]
    [InlineData("""{ "a": { "rows": [] } }""")]                                                                              // SCRUM-1373: no fixed row
    [InlineData("""{ "a": { "rows": [ { "x": [ 1 ] } ] } }""")]                                                              // a value that is none
    [InlineData("""{ "a": { "rows": [ {} ], "from": "b" }, "b": { "rows": [ {} ] } }""")]                                    // two sources
    [InlineData("""{ "a": { "model": "shop.order", "fields": { "id": "id" }, "where": { "day": { "gte": "expr:row.day" } } } }""")]                                        // a where value has no row
    [InlineData("""{ "a": { "model": "shop.order", "fields": { "id": "id" }, "where": { "day": "expr:sets.a.size" } } }""")]                                               // it reads its own set
    [InlineData("""{ "b": { "rows": [ { "code": "x" } ] }, "a": { "model": "shop.item", "fields": { "id": "id" }, "where": { "code": "x" }, "by": { "field": "code", "set": "b", "column": "code", "text": true } } }""")]   // the field twice
    public void A_wrong_set_is_refused(string sets)
    {
        var errors = new List<DefinitionFieldError>();
        RecordSets.Check(JsonNode.Parse(sets), "/sets", errors);
        Assert.NotEmpty(errors);
    }

    [Fact]
    public async Task Fixed_rows_hold_values_worked_out_once_and_a_where_reads_them()   // SCRUM-1373
    {
        var sets = Json("""
            { "a": { "model": "shop.order", "fields": { "id": "id" }, "where": { "day": { "gte": "expr:sets.period.first.start" } } },
              "period": { "rows": [ { "days": 3, "name": "x", "open": true, "none": null } ], "add": { "start": "coalesce(posted.start, addDays(today(), 1 - row.days))" } } }
            """);
        var errors = new List<DefinitionFieldError>();
        RecordSets.Check(sets, "/sets", errors);
        Assert.Empty(errors);

        var run = await RunAsync(sets, []);
        var period = Assert.Single(run["period"]);
        Assert.Null(period["none"]);
        Assert.Equal((3m, "x", true, "2026-12-21"), ((decimal)period["days"]!, (string)period["name"]!, (bool)period["open"]!, (string)period["start"]!));
        Assert.Equal("2026-12-01", Assert.Single((await RunAsync(sets, [], new() { ["start"] = "2026-12-01" }))["period"])["start"]);
    }

    [Fact]
    public void A_where_value_is_worked_out_and_one_without_a_value_empties_the_set()   // SCRUM-1373
    {
        object? Work(string e) => e switch { "day" => "2026-12-01", "number" => 5m, "yes" => true, _ => null };
        Assert.True(RecordSets.Bind(Json("""{ "day": { "gte": "expr:day" }, "size": "expr:number", "open": "expr:yes" }"""), new Dictionary<string, object?>(), out var bound, Work));
        Assert.Equal("""{"day":{"gte":"2026-12-01"},"size":5,"open":true}""", bound.ToJsonString());
        Assert.False(RecordSets.Bind(Json("""{ "day": { "gte": "expr:none" } }"""), new Dictionary<string, object?>(), out _, Work));
    }

    /// <summary>Every name here comes, by the alphabet, before what it reads: a set, a join, a column, a list of codes, a digest.</summary>
    private const string Chain = """
        { "z": { "model": "shop.order", "fields": { "id": "id", "next": "next", "quantity": "quantity" } },
          "m": { "from": "z", "add": { "quantity": "row.quantity * 10" } },
          "a": { "from": "m", "when": "sets.z.size == 2",
            "join": { "second": { "set": "z", "on": "row.next" }, "first": { "set": "z", "on": "second.next" } },
            "add": { "c": "second.quantity", "b": "row.c + 1", "a": "row.b + first.quantity" },
            "codes": { "y": [ { "code": "Y", "when": "row.a > 0" } ], "x": [ { "list": "row.y" }, { "code": "X", "when": "true" } ] },
            "digest": { "q": [ "a" ], "p": [ "q" ] } } }
        """;

    [Fact]
    public async Task The_order_of_the_keys_never_counts()
    {
        Dictionary<string, Dictionary<string, object?>[]> tables = new() { ["z"] = [Row(("id", 1), ("next", 2), ("quantity", 3)), Row(("id", 2), ("next", 1), ("quantity", 5))] };
        foreach (var chain in new[] { Json(Chain), (JsonObject)Keyed(Json(Chain))!, (JsonObject)Keyed(Json(Chain), backwards: true)! })
        {
            var errors = new List<DefinitionFieldError>();
            RecordSets.Check(chain, "/sets", errors);
            Assert.Empty(errors);
            var run = new RecordSets(null!, null!, new Dictionary<string, object?>(), new Dictionary<string, object?>(), new DateTime(2026, 12, 24)) { Given = name => tables[name].Select(r => new Dictionary<string, object?>(r, StringComparer.Ordinal)).ToList() };
            await run.RunAsync(chain, CancellationToken.None);
            var rows = run["a"];
            Assert.Equal("30|50", Column(rows, "quantity"));   // a column that reads its own name reads the value the row came with
            Assert.Equal(("5|3", "6|4", "9|9"), (Column(rows, "c"), Column(rows, "b"), Column(rows, "a")));
            Assert.Equal("X,Y|X,Y", Column(rows, "x"));
            Assert.Equal(RecordSets.Digest([RecordSets.Digest([9m])]), (string)rows[0]["p"]!);
        }
    }

    [Fact]
    public void Every_shipped_set_is_valid_whatever_the_order_of_its_keys()
    {
        static IEnumerable<JsonObject> Of(JsonNode? node) => node switch
        {
            JsonObject o => (o["sets"] is JsonObject sets && (o.ContainsKey("rows") || o.ContainsKey("cases")) ? new[] { sets } : []).Concat(o.SelectMany(p => Of(p.Value))),
            JsonArray a => a.SelectMany(Of),
            _ => [],
        };
        var shipped = new[] { "data-source", "action" }.SelectMany(kind => PEMS.Tests.TestSupport.ShippedDefinitions.All(kind)).SelectMany(d => Of(ParameterSettings.Checked((JsonObject)d.Envelope["payload"]!)).Select(s => (d.Key, Sets: s))).ToList();
        Assert.True(shipped.Count >= 10, $"{shipped.Count} shipped sets were found.");
        Assert.All(shipped, s =>
        {
            foreach (var backwards in new[] { false, true })
            {
                var errors = new List<DefinitionFieldError>();
                RecordSets.Check(Keyed(s.Sets, backwards), "/sets", errors);
                Assert.True(errors.Count == 0, $"{s.Key}: {string.Join("; ", errors.Select(e => e.Pointer + " " + e.Message))}");
            }
        });
    }

    [Fact]
    public void A_log_row_of_a_merge_keeps_the_text_in_every_language()
    {
        Assert.Equal("هیچ چیز تغییر نکرد / Nothing changed", RecordMergeAction.EveryLanguage(PEMS.UI.Abstractions.TranslatableText.Of(("en", "Nothing changed"), ("fa", "هیچ چیز تغییر نکرد"))));
        Assert.Equal("A-1", RecordMergeAction.EveryLanguage("A-1"));
        Assert.Null(RecordMergeAction.EveryLanguage(null));
    }

    [Fact]
    public void The_sample_is_valid_and_a_parameter_without_a_value_empties_the_where_only_when_it_is_required()
    {
        var errors = new List<DefinitionFieldError>();
        RecordSets.Check(JsonNode.Parse(Shop), "/sets", errors);
        Assert.Empty(errors);
        Assert.False(RecordSets.Bind(Json("""{ "id": "param:id" }"""), new Dictionary<string, object?>(), out _));
        Assert.True(RecordSets.Bind(Json("""{ "id": "param:id?", "active": true }"""), new Dictionary<string, object?>(), out var bound));
        Assert.Equal("active", Assert.Single(bound).Key);
    }
}
