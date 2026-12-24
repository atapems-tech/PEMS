using System.Text.Json.Nodes;
using PEMS.Application.Grids;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1384: a rows-pipeline reads its source page by page and holds only what its first stages leave. Pure: synthetic rows and the shipped definitions, no database.</summary>
public sealed class PipelineInBatchesTests
{
    private static readonly DateTime Now = new(2026, 12, 23, 10, 0, 0);

    private static JsonArray Stages(string json) => (JsonArray)JsonNode.Parse(json)!;

    private static List<Dictionary<string, object?>> Numbers(int count)
        => Enumerable.Range(1, count).Select(i => ShippedRows.Row(("id", i), ("site", i % 3 == 0 ? "south" : "north"), ("n", i))).ToList();

    private static async Task<(List<Dictionary<string, object?>> Rows, int Pages)> InPagesAsync(string stages, List<Dictionary<string, object?>> all, int maxRows = 100, int size = 10)
    {
        var pages = 0;
        var rows = await RowsPipelineBatches.RunAsync(Stages(stages), maxRows, page =>
        {
            pages++;
            return Task.FromResult((all.Skip((page - 1) * size).Take(size).Select(r => new Dictionary<string, object?>(r)).ToList(), all.Count > page * size));
        }, (some, over) => RowsPipelineEach.RunAsync(some, over, new Dictionary<string, string?>(), Now, maxRows, (_, _) => throw new InvalidOperationException()));
        return (rows, pages);
    }

    [Fact]
    public async Task A_group_over_more_rows_than_may_be_held_is_folded_page_by_page()
    {
        const string stages = """
            [ { "compute": { "twice": "row.n * 2" } },
              { "group": { "by": ["site"], "measures": { "rows": { "calc": "count" }, "big": { "calc": "count", "when": "row.n > 200" }, "sum": { "calc": "sum", "of": "twice" }, "least": { "calc": "min", "of": "n" },
                "most": { "calc": "max", "of": "n" }, "first": { "calc": "first", "of": "id" }, "last": { "calc": "last", "of": "id" } } } },
              { "sort": ["site"] } ]
            """;
        var (rows, pages) = await InPagesAsync(stages, Numbers(301));

        Assert.Equal(31, pages);
        Assert.Equal(["north", "south"], rows.Select(r => r["site"]));
        double[] Of(string column) => rows.Select(r => Convert.ToDouble(r[column])).ToArray();
        Assert.Equal([201d, 100d], Of("rows"));
        Assert.Equal([67d, 34d], Of("big"));
        Assert.Equal([60602d, 30300d], Of("sum"));
        Assert.Equal([1d, 3d], Of("least"));
        Assert.Equal([301d, 300d], Of("most"));
        Assert.Equal([1d, 3d], Of("first"));
        Assert.Equal([301d, 300d], Of("last"));
    }

    [Fact]
    public async Task Only_the_rows_a_where_keeps_are_held_and_more_than_allowed_is_refused()
    {
        var (rows, _) = await InPagesAsync("""[ { "where": "row.n > 250" }, { "sort": ["-n"] } ]""", Numbers(300));
        Assert.Equal((50, 300), (rows.Count, (int)rows[0]["n"]!));

        await Assert.ThrowsAsync<GridQueryException>(() => InPagesAsync("""[ { "sort": ["-n"] } ]""", Numbers(101)));
        await Assert.ThrowsAsync<GridQueryException>(() => InPagesAsync("""[ { "group": { "by": ["site"], "measures": { "middle": { "calc": "median", "of": "n" } } } } ]""", Numbers(101)));   // a median needs every row
    }

    [Fact]
    public async Task A_limit_ends_the_read_when_it_is_full()
    {
        var (rows, pages) = await InPagesAsync("""[ { "where": "row.site == 'north'" }, { "limit": 12 } ]""", Numbers(1000));
        Assert.Equal((12, 2), (rows.Count, pages));
    }

    [Fact]
    public async Task The_values_of_many_rows_are_asked_together()
    {
        var asked = new List<string>();
        var rows = Numbers(GridRequest.MaxPageSize + 1);
        rows[0]["id"] = "a,b";
        var stages = Stages("""[ { "join": { "source": "ratings", "args": { "item": "rows:id", "kind": "literal:x" }, "match": { "id": "item" }, "columns": { "rating": "rating" } } } ]""");
        var joined = await RowsPipelineEach.RunAsync(stages, rows, new Dictionary<string, string?>(), Now, 1000, (_, filters) =>
        {
            Assert.Contains(filters, f => f is { Key: "f.kind", Value: "x" });
            asked.Add(filters.Single(f => f.Key == "f.item").Value!);
            return Task.FromResult<List<Dictionary<string, object?>>>(asked[^1].StartsWith("in:") ? [ShippedRows.Row(("item", 7), ("rating", "high"))] : []);
        });

        Assert.Equal(2, asked.Count);
        Assert.Equal(GridRequest.MaxPageSize, asked[0]["in:".Length..].Split(',').Length);
        Assert.Equal("eq:a,b", asked[1]);   // a comma would split it
        Assert.Equal("high", Assert.Single(joined, r => r["rating"] is not null)["rating"]);
    }

    [Theory]
    [InlineData("""{ "source": "a", "stages": [ { "join": { "source": "b", "args": { "id": "rows:id" }, "match": { "id": "id" }, "columns": { "x": "y" } } } ] }""", true)]
    [InlineData("""{ "source": "a", "stages": [ { "join": { "source": "b", "args": { "id": "rows:id" }, "columns": { "x": "y" } } } ] }""", false)]   // without a match any row would do
    [InlineData("""{ "source": "a", "stages": [ { "union": { "source": "b", "args": { "id": "rows:id" } } } ] }""", false)]
    [InlineData("""{ "source": "a", "args": { "id": "rows:id" }, "stages": [ { "limit": 5 } ] }""", false)]
    public void Only_a_join_with_a_match_asks_for_many_rows(string parameters, bool good)
        => Assert.Equal(good, new RowsPipelineProvider(null!).ValidateParameters((JsonObject)JsonNode.Parse(parameters)!).Count == 0);

    /// <summary>The tag register is read page by page: a row for each tag, and the tables as large as the register are asked for the tags of the page.</summary>
    [Theory]
    [InlineData("strategy-coverage-rows", "strategy-coverage-covered", "equipment-published-criticality")]
    [InlineData("strategy-tag-fit", "strategy-active-assignments", "equipment-published-criticality")]
    public void The_pages_over_the_tag_register_read_it_in_pages(string source, params string[] large)
    {
        var stages = (JsonArray)ShippedRows.Source(source)["parameters"]!["stages"]!;
        Assert.True(RowsPipelineBatches.RowForRow(stages));
        var joins = stages.Select(s => s!["join"]).OfType<JsonObject>().Where(j => large.Contains((string?)j["source"])).ToList();
        Assert.NotEmpty(joins);
        Assert.All(joins, j => Assert.Equal("rows:equipmentId", (string?)j["args"]!["equipmentId"]));
        Assert.NotNull(RowsPipelineBatches.Merge((JsonObject)ShippedRows.Source("strategy-coverage-summary")["parameters"]!["stages"]![0]!["group"]!));
    }

    [Fact]
    public void The_trend_of_a_point_counts_and_shows_the_readings_of_its_dates()
    {
        var readings = Enumerable.Range(0, 40).Select(i => ShippedRows.Row(("id", i), ("pointId", 1), ("readingDate", Now.AddDays(-i).AddMinutes(-1)))).Reverse().ToArray();
        var world = new ShippedRows(Now, new Dictionary<string, List<Dictionary<string, object?>>> { ["condition-point-row"] = [ShippedRows.Row(("id", 1))], ["condition-reading-rows"] = [.. readings] });

        Assert.Equal(30, Convert.ToInt32(Assert.Single(world.Read("condition-trend-total", ("pointId", "1"), ("range", "30")))["totalInRange"]));
        Assert.Equal(7, world.Read("rel-trend-points", ("pointId", "1"), ("range", "7")).Count);
    }
}
