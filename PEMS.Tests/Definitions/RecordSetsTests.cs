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
        await run.RunAsync(sets, CancellationToken.None);
        return run;
    }

    internal static string Column(IEnumerable<Dictionary<string, object?>> rows, string name) => string.Join("|", rows.Select(r => RecordSets.TextOf(r[name])));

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
    [InlineData("""{ "a": { "from": "b" } }""")]                                                                             // a set that is not read yet
    [InlineData("""{ "a": { "model": "shop.order" } }""")]                                                                   // no fields
    [InlineData("""{ "a": { "model": "shop.order", "fields": { "id": "id" }, "wrong": 1 } }""")]
    [InlineData("""{ "a": { "model": "shop.order", "fields": { "id": "id" }, "add": { "x": "other.id" } } }""")]             // an unknown root
    [InlineData("""{ "a": { "model": "shop.order", "fields": { "id": "id" }, "codes": { "x": [ { "list": "row.id", "code": "A" } ] } } }""")]
    public void A_wrong_set_is_refused(string sets)
    {
        var errors = new List<DefinitionFieldError>();
        RecordSets.Check(JsonNode.Parse(sets), "/sets", errors);
        Assert.NotEmpty(errors);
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
