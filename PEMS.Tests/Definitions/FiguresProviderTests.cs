using System.Text.Json.Nodes;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1087: the data source provider figures (named figures of other sources, and the rows worked out from them) and the open counts of an aggregate.</summary>
public sealed class FiguresProviderTests
{
    private static JsonObject Json(string text) => JsonNode.Parse(text)!.AsObject();
    private static IReadOnlyList<string> Errors(string parameters) => new FiguresProvider(null!).ValidateParameters(Json(parameters)).Select(e => e.Pointer + ":" + e.Code).ToList();

    private static PEMS.Application.Expressions.ExpressionContext Context(Dictionary<string, object?> figures, string[]? roles = null, string[]? permissions = null)
        => FiguresProvider.Context(figures, new Dictionary<string, object?>(), new Dictionary<string, object?> { ["roles"] = (roles ?? []).ToList() }, new Dictionary<string, object?> { ["ai"] = true }, permissions ?? []);

    [Fact]
    public void A_row_stands_when_its_condition_holds_and_shows_the_figures_in_the_language_of_the_reader()
    {
        var rows = Json("""
            { "rows": [
              { "when": "hasPermission('Order.View') and figures.orders > 0", "columns": { "name": { "en": "{orders} open orders", "fa": "{orders} سفارش باز" }, "count": "figures.orders" } },
              { "when": "hasPermission('Order.Approve')", "columns": { "name": { "en": "To approve", "fa": "برای تأیید" } } } ] }
            """)["rows"]!.AsArray();
        var figures = new Dictionary<string, object?> { ["orders"] = 3 };

        var row = Assert.Single(FiguresProvider.Rows(rows, figures, Context(figures, permissions: ["Order.View"]), "fa"));

        Assert.Equal("3 سفارش باز", row["name"]);
        Assert.Equal("3", Convert.ToString(row["count"], System.Globalization.CultureInfo.InvariantCulture));
        Assert.Empty(FiguresProvider.Rows(rows, figures, Context(figures), "en"));
    }

    [Fact]
    public void A_list_of_texts_joins_the_ones_that_stand()
    {
        var rows = Json("""
            { "rows": [ { "columns": { "missing": [ { "when": "figures.a == 0", "en": "A", "fa": "الف" }, { "when": "figures.b == 0", "en": "B", "fa": "ب" }, { "when": "figures.c == 0", "en": "C", "fa": "پ" } ] } } ] }
            """)["rows"]!.AsArray();
        var figures = new Dictionary<string, object?> { ["a"] = 0, ["b"] = 2, ["c"] = 0 };

        Assert.Equal("A; C", Assert.Single(FiguresProvider.Rows(rows, figures, Context(figures), "en"))["missing"]);
    }

    [Fact]
    public void The_definition_is_checked_before_it_is_published()
    {
        Assert.Empty(Errors("""{ "figures": { "orders": { "source": "orders-open", "column": "number", "else": 0 }, "twice": { "expr": "figures.orders * 2" } } }"""));
        Assert.Empty(Errors("""{ "rows": [ { "columns": { "key": "'a'" } } ] }"""));   // a fixed list
        Assert.Contains("/figures:required", Errors("{}"));
        Assert.Contains("/figures/orders/column:required", Errors("""{ "figures": { "orders": { "source": "orders-open" } } }"""));
        Assert.Contains("/figures/orders:wrong-type", Errors("""{ "figures": { "orders": { "source": "orders-open", "column": "number", "expr": "1" } } }"""));
        Assert.Contains("/rows/0/columns/name:unknown-field", Errors("""{ "figures": { "a": { "expr": "1" } }, "rows": [ { "columns": { "name": { "en": "{b}", "fa": "{b}" } } } ] }"""));
        Assert.Contains("/rows/0/columns/name:missing-translation", Errors("""{ "figures": { "a": { "expr": "1" } }, "rows": [ { "columns": { "name": { "en": "x" } } } ] }"""));
        Assert.Contains("/more:unknown-property", Errors("""{ "figures": { "a": { "expr": "1" } }, "more": 1 }"""));
    }

    private static Dictionary<string, string?> Counts(string measures, string? where = null, params string[] more)
    {
        var parameters = new Dictionary<string, string?> { ["recordType"] = "shop.order", ["openCounts"] = "true", ["measures"] = measures, ["where"] = where };
        foreach (var name in more) parameters[name] = "true";
        return parameters;
    }

    [Fact]
    public void Counts_are_open_only_for_a_fixed_condition()
    {
        const string count = """[{ "name": "number", "fn": "count" }]""";

        Assert.True(OpenCounts.On(Counts(count, """{ "is-active": true, "owner": "$userId" }""")));
        Assert.False(OpenCounts.On(Counts("""[{ "name": "total", "fn": "sum", "field": "price" }]""")));   // an amount is never open
        Assert.False(OpenCounts.On(Counts(count, """{ "customer": "param:customer?" }""")));                 // nor a question of the request
        Assert.False(OpenCounts.On(Counts(count, null, "filterable")));
        Assert.False(OpenCounts.On(Counts(count, null, "allRows")));
        Assert.False(OpenCounts.On(new Dictionary<string, string?> { ["measures"] = count }));
    }
}
