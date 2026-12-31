using System.Text.Json.Nodes;
using PEMS.Application.Grids;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1086 (ERP finish B3): a record grid is filtered and sorted by a count, by the path of a row in its tree, and by the columns that are worked out after the read.</summary>
public sealed class RecordShownColumnsTests
{
    private const string Item = """
        { "fields": [
            { "slug": "code", "type": "text", "title": { "fa": "کد", "en": "Code" } },
            { "slug": "place", "type": "lookup", "target": "wq.item", "title": { "fa": "محل", "en": "Place" } },
            { "slug": "points", "type": "decimal", "title": { "fa": "امتیاز", "en": "Points" } } ] }
        """;

    private static RecordModel Type() => ModelRecords.Parse("wq", "item", Item);

    private static JsonObject Source(string more) => JsonNode.Parse($$"""
        { "model": "wq.item", "fields": ["id", "code", "place"],
          "lookups": [ { "name": "placeCode", "field": "place", "label": "code" }, { "name": "placePath", "field": "place", "label": "code", "path": true }, { "name": "placeText", "field": "place", "label": "{code}!" } ],
          "counts": [ { "name": "children", "model": "wq.item", "parent": "place" }, { "name": "texts", "model": "wq.item", "parent": "place", "measure": "list", "field": "code" } ]
          {{more}} }
        """)!.AsObject();

    [Theory]
    [InlineData("children", true)]
    [InlineData("placePath", true)]
    [InlineData("placeCode", true)]
    [InlineData("texts", false)]       // a list of texts
    [InlineData("placeText", false)]   // a composed label
    [InlineData("other", false)]
    public void The_default_sort_may_name_a_count_a_path_or_one_plain_label(string name, bool allowed)
    {
        var errors = new RecordGridProvider(null!).ValidateParameters(Source($$""", "sort": ["-{{name}}"]"""));
        Assert.Equal(allowed, errors.Count == 0);
        Assert.NotEmpty(new RecordGridProvider(null!).ValidateParameters(Source($$""", "sort": ["{{name}}"], "limit": 5""")));
    }

    [Fact]
    public void A_count_without_ids_reads_every_parent_and_is_matched_to_the_row()
    {
        var p = new List<object?>();
        var sql = RecordReadColumns.CountSql(Type(), JsonNode.Parse("""{ "name": "n", "model": "wq.item", "parent": "place", "where": { "code": "A" } }""")!.AsObject(), null, [], null, p);
        Assert.Contains("[place] IS NOT NULL", sql, StringComparison.Ordinal);
        Assert.DoesNotContain(" IN (", sql, StringComparison.Ordinal);
        Assert.Equal(new object?[] { "A" }, p);

        Assert.Equal("COALESCE((SELECT c.[v] FROM (SELECT 1 AS [k], 2 AS [v]) c WHERE c.[k] = [id]), 0)", RecordShownColumns.CountValue("SELECT 1 AS [k], 2 AS [v];", "[id]", "count"));
        Assert.Equal("(SELECT c.[v] FROM (X) c WHERE c.[k] = [place])", RecordShownColumns.CountValue("X;", "[place]", "latest"));
    }

    [Fact]
    public void A_path_joins_the_row_to_its_parents_as_deep_as_the_tree_may_be()
    {
        var parent = Type().Field("place")! with { TreeDepth = 3 };
        var sql = RecordShownColumns.PathValue(Type(), parent, "code", "en", "[x] = @p0", "@p1", "[place]");
        Assert.StartsWith("(SELECT CASE WHEN n2.[i] IS NULL THEN N'' ELSE n2.[v] + @p1 END + CASE WHEN n1.[i] IS NULL THEN N'' ELSE n1.[v] + @p1 END + n0.[v] FROM ", sql, StringComparison.Ordinal);
        Assert.EndsWith(" WHERE n0.[i] = [place])", sql, StringComparison.Ordinal);
        Assert.Equal(2, sql.Split(" LEFT JOIN ").Length - 1);
        Assert.Equal(3, sql.Split(" WHERE [x] = @p0)").Length - 1);   // the row access holds on every level
    }

    [Fact]
    public void A_number_is_filtered_as_a_number_and_a_text_as_a_text()
    {
        var p = new List<object?>();
        string Param(object? v) { p.Add(v); return "@p" + (p.Count - 1); }
        var number = new RecordShownColumns.Column("N", Type().Field("points")!);
        Assert.Equal("N = @p0", RecordShownColumns.Condition(number, new("children", "", "3"), Param));
        Assert.Equal("N >= @p1 AND N < @p2", RecordShownColumns.Condition(number, new("children", "range", "1..5"), Param));
        Assert.Throws<GridQueryException>(() => RecordShownColumns.Condition(number, new("children", "eq", "many"), Param));
        var latest = new RecordShownColumns.Column("L", RecordFields.Of(Type(), "created-at")!, Type());   // a stamp in UTC, asked in local time
        Assert.Equal("L >= @p3", RecordShownColumns.Condition(latest, new("latest", "gte", "2026-03-03T00:30:00"), Param));
        Assert.Equal(new DateTime(2026, 3, 3, 0, 30, 0, DateTimeKind.Local).ToUniversalTime(), p[3]);
        Assert.Equal("L < @p4", RecordShownColumns.Condition(latest, new("latest", "lte", "2026-03-03"), Param));   // the whole of the day
        Assert.Equal(new DateTime(2026, 3, 4, 0, 0, 0, DateTimeKind.Local).ToUniversalTime(), p[4]);
        Assert.Throws<GridQueryException>(() => RecordShownColumns.Condition(number, new("children", "contains", "3"), Param));
        Assert.StartsWith("T LIKE ", RecordShownColumns.Condition(new("T", Type().Field("code")!), new("placePath", "", "North"), Param), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_worked_out_column_narrows_and_orders_the_whole_list()
    {
        var all = Enumerable.Range(1, 700).Select(i => (object)new Dictionary<string, object?> { ["id"] = i, ["code"] = "C" + i, ["heading"] = i % 2 == 0 ? "even " + i.ToString("000") : "odd" }).ToList();
        var pages = new List<GridRequest>();
        Task<(IReadOnlyList<object>, int)> Read(GridDataRequest r)
        {
            pages.Add(r.Grid);
            return Task.FromResult<(IReadOnlyList<object>, int)>((all.Skip((r.Grid.Page - 1) * r.Grid.PageSize).Take(r.Grid.PageSize).ToList(), all.Count));
        }
        var asked = new GridDataRequest(new GridRequest(2, 10, [new("Heading", true)], [new("HEADING", "startsWith", "even"), new("code", "", "C")], null), "en", [], null, new Dictionary<string, string?>());
        var (items, total) = await RecordWholeList.ReadAsync(asked, ["heading"], [new("heading", true)], Read);

        Assert.Equal(350, total);
        Assert.Equal("even 680", ((IReadOnlyDictionary<string, object?>)items[0])["heading"]);
        Assert.Equal(10, items.Count);
        Assert.Equal(2, pages.Count);
        Assert.All(pages, g => { Assert.Empty(g.Sort); Assert.Equal("code", Assert.Single(g.Filters).Field); });   // the other filter stays with the database

        await Assert.ThrowsAsync<GridQueryException>(() => RecordWholeList.ReadAsync(asked, ["heading"], [], _ => Task.FromResult<(IReadOnlyList<object>, int)>(([], RecordWholeList.MaxRows + 1))));
    }

    [Theory]
    [InlineData("gt", "9", true)]
    [InlineData("lt", "9", false)]
    [InlineData("in", "3, 10", true)]
    [InlineData("ne", "10", false)]
    [InlineData("range", "5..10", false)]
    [InlineData("range", "10..", true)]
    [InlineData("gt", "x", false)]
    [InlineData("", "10", true)]
    [InlineData("", "1", false)]
    public void A_filter_in_memory_compares_a_number_as_a_number(string op, string value, bool holds)
        => Assert.Equal(holds, GridFilterMatch.Holds(10, new("n", op, value)));

    [Fact]
    public void The_added_columns_of_a_source_are_named_once_in_one_place()
        => Assert.Equal(new[] { "placeCode", "a", "n", "l", "c" }, RecordWholeList.Added(new Dictionary<string, string?>
        {
            ["lookups"] = """[ { "name": "placeCode", "field": "place", "columns": { "a": "code" } } ]""", ["counts"] = """[ { "name": "n" } ]""", ["labels"] = """[ { "name": "l" } ]""", ["computed"] = """[ { "name": "c" } ]""",
        }));
}
