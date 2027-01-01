using System.Text.Json.Nodes;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1089: the data provider rows-pipeline: the stages over rows (split, where, compute, join, group, window, sort, limit, select), their check at save time and the filters a source is
/// given. Pure: no database, synthetic rows only.
/// </summary>
public sealed class RowsPipelineTests
{
    private static readonly DateTime Now = new(2026, 12, 23, 10, 0, 0);

    private static JsonObject Obj(string json) => (JsonObject)JsonNode.Parse(json)!;

    private static Dictionary<string, object?> Row(params (string Name, object? Value)[] columns) => columns.ToDictionary(c => c.Name, c => c.Value, StringComparer.Ordinal);

    private static List<Dictionary<string, object?>> Run(string stages, List<Dictionary<string, object?>> rows, Dictionary<string, object?>? param = null, params (int At, List<Dictionary<string, object?>> Rows)[] joined)
        => RowsPipelineStages.Run((JsonArray)JsonNode.Parse(stages)!, rows, joined.ToDictionary(j => j.At, j => j.Rows), param ?? [], Now);

    [Fact]
    public void A_pareto_groups_ranks_and_shows_the_running_share()
    {
        List<Dictionary<string, object?>> rows = [Row(("mode", "leak")), Row(("mode", "wear")), Row(("mode", "leak")), Row(("mode", "leak")), Row(("mode", null))];
        var result = Run("""
            [ { "where": "not isEmpty(row.mode)" },
              { "group": { "by": ["mode"], "measures": { "n": { "calc": "count" } } } },
              { "window": { "by": [], "order": ["-n"], "columns": { "place": { "calc": "rank" }, "running": { "calc": "runningSum", "of": "n" }, "all": { "calc": "sum", "of": "n" }, "least": { "calc": "min", "of": "n" }, "most": { "calc": "max", "of": "n" } } } },
              { "compute": { "share": "row.running * 100 / row.all" } }, { "sort": ["-n"] } ]
            """, rows);

        Assert.Equal(["leak", "wear"], result.Select(r => r["mode"]));
        Assert.Equal([1, 2], result.Select(r => Convert.ToInt32(r["place"])));
        Assert.Equal([75d, 100d], result.Select(r => Convert.ToDouble(r["share"])));
        Assert.All(result, r => Assert.Equal((1, 3), (Convert.ToInt32(r["least"]), Convert.ToInt32(r["most"]))));
    }

    [Fact]
    public void The_interval_between_two_events_of_one_thing_is_a_window_and_a_time_function()
    {
        List<Dictionary<string, object?>> rows =
        [
            Row(("tag", "B"), ("at", new DateTime(2026, 1, 5))), Row(("tag", "A"), ("at", new DateTime(2026, 1, 3, 12, 0, 0))), Row(("tag", "A"), ("at", new DateTime(2026, 1, 1)))
        ];
        var result = Run("""
            [ { "window": { "by": ["tag"], "order": ["at"], "columns": { "before": { "calc": "previous", "of": "at" }, "after": { "calc": "next", "of": "at" }, "events": { "calc": "count" } } } },
              { "compute": { "gap": { "calc": "hours", "from": "before", "to": "at" }, "days": { "calc": "days", "from": "before", "to": "at" } } }, { "sort": ["tag", "at"] } ]
            """, rows);

        Assert.Null(result[0]["gap"]);   // the first event of A has no interval
        Assert.Equal(60d, result[1]["gap"]);
        Assert.Equal(2.5d, result[1]["days"]);
        Assert.Null(result[1]["after"]);
        Assert.Null(result[2]["gap"]);   // B has one event
        Assert.Equal([2, 2, 1], result.Select(r => Convert.ToInt32(r["events"])));
    }

    [Fact]
    public void A_linked_list_is_split_joined_and_counted_once()
    {
        List<Dictionary<string, object?>> rows = [Row(("class", 1), ("causes", "7, 8")), Row(("class", 1), ("causes", "8")), Row(("class", 2), ("causes", null))];
        List<Dictionary<string, object?>> names = [Row(("id", 7L), ("name", "Dirt")), Row(("id", 8L), ("name", "Age"))];
        var result = Run("""
            [ { "split": { "column": "causes", "as": "cause" } },
              { "join": { "source": "cause-names", "match": { "cause": "id" }, "columns": { "causeName": "name" } } },
              { "group": { "by": ["class"], "measures": { "causes": { "calc": "countDistinct", "of": "cause" }, "first": { "calc": "min", "of": "causeName" } } } } ]
            """, rows, null, (1, names));

        var row = Assert.Single(result);   // a row without a value gives no part, as an inner join
        Assert.Equal(2, row["causes"]);
        Assert.Equal("Age", row["first"]);
    }

    [Fact]
    public void A_join_without_a_match_gives_the_default_and_one_without_on_gives_the_first_row_to_every_row()
    {
        var result = Run("""[ { "join": { "source": "a", "match": { "id": "classId" }, "columns": { "n": "count" }, "default": 0 } }, { "join": { "source": "b", "columns": { "all": "total" }, "default": 0 } } ]""",
            [Row(("id", 1)), Row(("id", 2))], null, (0, [Row(("classId", 2), ("count", 5))]), (1, [Row(("total", 9))]));

        Assert.Equal([0L, 5L], result.Select(r => Convert.ToInt64(r["n"])));
        Assert.Equal([9L, 9L], result.Select(r => Convert.ToInt64(r["all"])));
    }

    [Fact]
    public void A_straight_line_is_fitted_and_an_empty_group_has_one_row()
    {
        var points = new[] { (1d, 3d), (2d, 5d), (3d, 7d) }.Select(p => Row(("x", p.Item1), ("y", p.Item2))).ToList();
        const string stages = """
            [ { "group": { "by": [], "measures": { "a": { "calc": "slope", "of": "y", "over": "x" }, "b": { "calc": "intercept", "of": "y", "over": "x" }, "n": { "calc": "count", "when": "row.x > 1" }, "mean": { "calc": "avg", "of": "y" } } } } ]
            """;

        var fitted = Assert.Single(Run(stages, points));
        Assert.Equal((2d, 1d), (Math.Round((double)fitted["a"]!, 9), Math.Round((double)fitted["b"]!, 9)));
        Assert.Equal(2, fitted["n"]);
        Assert.Equal(5d, fitted["mean"]);

        var none = Assert.Single(Run(stages, []));   // totals over nothing are still one row
        Assert.Equal(0, none["n"]);
        Assert.Null(none["a"]);
        Assert.Null(none["mean"]);
    }

    [Fact]
    public void The_functions_give_nothing_where_mathematics_gives_nothing_and_a_parameter_is_read()
    {
        var row = Assert.Single(Run("""
            [ { "compute": { "l": { "calc": "ln", "of": "zero" }, "e": { "calc": "exp", "of": "zero" }, "p": { "calc": "pow", "of": "two", "by": "three" }, "none": "row.two / row.zero", "wide": "row.two * param.factor" } } ]
            """, [Row(("zero", 0), ("two", 2), ("three", 3))], new() { ["factor"] = 4 }));

        Assert.Null(row["l"]);
        Assert.Equal(1d, row["e"]);
        Assert.Equal(8d, row["p"]);
        Assert.Null(row["none"]);
        Assert.Equal(8d, row["wide"]);
    }

    [Fact]
    public void The_rows_are_cut_renamed_and_shown_without_needless_decimals()
    {
        var result = RowsPipelineStages.Shown(Run("""[ { "sort": ["-n"] }, { "limit": 2 }, { "select": { "count": "n" } } ]""", [Row(("n", 1d)), Row(("n", 3.123456789d)), Row(("n", 2d))]));

        Assert.Equal(["count"], result[0].Keys);
        Assert.Equal([3.123457m, 2L], result.Select(r => r["count"]));
    }

    [Fact]
    public void The_filters_of_a_source_come_from_the_request_and_a_required_one_that_is_missing_reads_nothing()
    {
        var args = Obj("""{ "id": "param:classId", "state": "literal:Open", "from": "param:from?" }""");

        Assert.Null(RowsPipelineProvider.Filters(args, new Dictionary<string, string?>()));
        Assert.Equal([new("f.id", "4"), new("f.state", "Open")], RowsPipelineProvider.Filters(args, new Dictionary<string, string?> { ["classId"] = "4" })!);
        Assert.Equal("m.x", RowsPipelineProvider.Sources(new Dictionary<string, string?> { ["read"] = """{ "model": "m.x" }""" })[0].Name);
        Assert.Equal(["a", "b"], RowsPipelineProvider.Sources(new Dictionary<string, string?> { ["source"] = "a", ["stages"] = """[ { "join": { "source": "b", "columns": { "x": "y" } } }, { "limit": 1 } ]""" }).Select(s => s.Key));
    }

    [Fact]
    public void A_list_the_request_does_not_ask_needs_no_right()
    {
        var parameters = new Dictionary<string, string?>
        {
            ["source"] = "a", ["stages"] = """[ { "union": { "source": "b", "when": "param.list == 'b'" } }, { "union": { "source": "c", "when": "param.list == 'c'" } } ]""",
        };
        Assert.Equal(["a", "b", "c"], RowsPipelineProvider.Sources(parameters).Select(s => s.Key));
        Assert.Equal(["a", "c"], RowsPipelineProvider.Sources(parameters, new Dictionary<string, string?> { ["list"] = "c" }).Select(s => s.Key));
    }

    [Theory]
    [InlineData("""{ "source": "a", "stages": [ { "limit": 5 } ] }""")]
    [InlineData("""{ "source": "a", "stages": [ { "join": { "source": "b", "args": { "id": "row:orderId" }, "columns": { "x": "y" } } }, { "union": { "source": "b", "args": { "id": "row:orderId" }, "columns": { "x": "y" } } } ] }""")]
    [InlineData("""{ "source": "a", "args": { "id": "row:orderId" }, "stages": [ { "limit": 5 } ] }""", "/args")]
    [InlineData("""{ "read": { "model": "m.x", "fields": ["name"], "where": { "id": "row:order" } }, "stages": [ { "limit": 5 } ] }""", "/read")]
    [InlineData("""{ "source": "a", "read": { "model": "m.x", "fields": ["name"] }, "stages": [ { "limit": 5 } ] }""", "/read")]
    [InlineData("""{ "source": "a", "stages": [ { "join": { "source": "b", "args": { "id": "row:" }, "columns": { "x": "y" } } } ] }""", "/stages/0/join/args")]
    [InlineData("""{ "stages": [ { "limit": 5 } ] }""", "/source")]
    [InlineData("""{ "source": "a" }""", "/stages")]
    [InlineData("""{ "source": "a", "stages": [ { "shuffle": 1 } ] }""", "/stages/0", "/stages/0/shuffle")]
    [InlineData("""{ "source": "a", "stages": [ { "where": "row.x >" } ] }""", "/stages/0/where")]
    [InlineData("""{ "source": "a", "stages": [ { "where": "other.x > 1" } ] }""", "/stages/0/where")]
    [InlineData("""{ "source": "a", "stages": [ { "group": { "by": [], "measures": { "n": { "calc": "mode", "of": "x" } } } } ] }""", "/stages/0/group/measures/n")]
    [InlineData("""{ "source": "a", "stages": [ { "group": { "by": [], "measures": { "n": { "calc": "slope", "of": "x" } } } } ] }""", "/stages/0/group/measures/n/over")]
    [InlineData("""{ "source": "a", "stages": [ { "join": { "source": "b", "columns": { "x": "y" }, "outer": true } } ] }""", "/stages/0/join/outer")]
    [InlineData("""{ "source": "a", "stages": [ { "union": { "source": "b", "when": "row.x == 1" } } ] }""", "/stages/0/union/when")]
    [InlineData("""{ "source": "a", "args": { "id": "classId" }, "stages": [ { "limit": 5 } ] }""", "/args")]
    [InlineData("""{ "source": "a", "maxRows": 60000, "stages": [ { "limit": 5 } ] }""", "/maxRows")]
    [InlineData("""{ "source": "a", "sorts": [], "stages": [ { "limit": 5 } ] }""", "/sorts")]
    public void A_wrong_pipeline_is_refused_when_it_is_saved(string parameters, params string[] pointers)
        => Assert.Equal(pointers, new RowsPipelineProvider(null!).ValidateParameters(Obj(parameters)).Select(e => e.Pointer));

    // SCRUM-1349: arguments taken from the rows (row:column)
    private static async Task<(List<Dictionary<string, object?>> Rows, List<string> Asked)> RunEach(string stages, List<Dictionary<string, object?>> rows, params (string Name, string? Value)[] given)
    {
        var asked = new List<string>();
        var result = await RowsPipelineEach.RunAsync((JsonArray)JsonNode.Parse(stages)!, rows, given.ToDictionary(g => g.Name, g => g.Value), Now, 100, (source, filters) =>
        {
            asked.Add(source.Name + "?" + string.Join('&', filters.Select(f => $"{f.Key}={f.Value}")));
            var order = filters.FirstOrDefault(f => f.Key == "f.order").Value;
            return Task.FromResult<List<Dictionary<string, object?>>>(order == "9" ? [] : [Row(("id", $"{order}a"), ("state", "open")), Row(("id", $"{order}b"), ("state", "closed"))]);
        });
        return (result, asked);
    }

    [Fact]
    public async Task A_join_reads_its_source_once_for_each_value_of_the_rows()
    {
        List<Dictionary<string, object?>> rows = [Row(("order", 5)), Row(("order", 7)), Row(("order", 5)), Row(("order", null)), Row(("order", 9))];
        var (joined, asked) = await RunEach("""[ { "join": { "source": "lines", "args": { "order": "row:order", "site": "param:site?" }, "columns": { "line": "id" } } } ]""", rows, ("site", "X"));

        Assert.Equal(["lines?f.order=5&f.site=X", "lines?f.order=7&f.site=X", "lines?f.order=9&f.site=X"], asked);
        Assert.Equal(["5a", "7a", "5a", null, null], joined.Select(r => r["line"]));   // an empty value asks nothing

        var (closed, _) = await RunEach("""[ { "compute": { "wanted": "'closed'" } }, { "join": { "source": "lines", "args": { "order": "row:order" }, "match": { "wanted": "state" }, "columns": { "line": "id" } } } ]""", [Row(("order", 5))]);
        Assert.Equal("5b", Assert.Single(closed)["line"]);
    }

    [Theory]
    [InlineData("list", 0, 2)]
    [InlineData("tree", 1, 4)]
    public async Task A_source_that_is_not_needed_is_not_asked(string view, int reads, int rows)
    {
        var (all, asked) = await RunEach("""[ { "union": { "source": "lines", "when": "param.view == 'tree'", "columns": { "order": "id" } } } ]""", [Row(("order", 5)), Row(("order", 7))], ("view", view));
        Assert.Equal((reads, rows), (asked.Count, all.Count));
    }

    [Fact]
    public async Task A_union_adds_the_rows_each_value_gives_and_a_later_stage_may_ask_with_them()
    {
        var (all, asked) = await RunEach("""[ { "union": { "source": "lines", "args": { "order": "row:order" }, "columns": { "line": "id" } } }, { "union": { "source": "parts", "args": { "order": "row:line" }, "columns": { "part": "id" } } } ]""",
            [Row(("order", 5)), Row(("order", 5))]);

        Assert.Equal(["lines?f.order=5", "parts?f.order=5a", "parts?f.order=5b"], asked);
        Assert.Equal(["5aa", "5ab", "5ba", "5bb"], all.Select(r => r.GetValueOrDefault("part")).OfType<string>());
    }

    private const string Read = """{ "model": "shop.line", "fields": ["id"], "where": { "order": "row:order", "site": "param:site?" } }""";

    [Fact]
    public async Task A_stage_reads_a_model_itself_with_the_values_of_its_rows()
    {
        var stages = $$"""[ { "join": { "read": {{Read}}, "columns": { "line": "id" } } } ]""";
        var (joined, asked) = await RunEach(stages.Replace("\"order\": \"row:order\"", "\"order\": \"row:order\", \"kind\": \"row:order\""),
            [Row(("order", 5)), Row(("order", null)), Row(("order", 5))], ("site", "X"));
        Assert.Equal(["shop.line?f.row_order=5&f.site=X"], asked);
        Assert.Equal(["a", null, "a"], joined.Select(r => r["line"]));

        var source = RowsPipelineProvider.Sources(new Dictionary<string, string?> { ["source"] = "a", ["stages"] = stages })[1];
        Assert.Equal(("shop.line", "param:row_order", "param:site?"),
            (source.Name, (string?)source.Read!["where"]!["order"], (string?)source.Read["where"]!["site"]));
    }

    [Theory]
    [InlineData("""{ "read": READ, "columns": { "x": "id" } }""", null)]
    [InlineData("""{ "source": "b", "read": READ, "columns": { "x": "id" } }""", "/stages/0/join/read")]
    [InlineData("""{ "read": { "model": "shop.line", "fields": ["id"], "permission": "Shop.View" }, "columns": { "x": "id" } }""", "/stages/0/join/read/permission")]
    [InlineData("""{ "read": { "model": "shop.line" }, "columns": { "x": "id" } }""", "/stages/0/join/read/fields")]
    public void A_read_of_a_stage_is_checked_as_a_source_of_the_provider_record(string join, string? pointer)
        => Assert.Equal(pointer is null ? [] : new[] { pointer }, new RowsPipelineProvider(null!)
            .ValidateParameters(Obj($$"""{ "source": "a", "stages": [ { "join": {{join.Replace("READ", Read)}} } ] }""")).Select(e => e.Pointer));

    [Fact]
    public async Task Too_many_values_are_refused_not_cut()
        => await Assert.ThrowsAsync<PEMS.Application.Grids.GridQueryException>(() => RunEach("""[ { "join": { "source": "lines", "args": { "order": "row:order" }, "columns": { "line": "id" } } } ]""",
            Enumerable.Range(10, RowsPipelineEach.MaxAsked + 1).Select(i => Row(("order", i))).ToList()));
    // SCRUM-1067: union, unpivot, texts and the median
    [Fact]
    public void The_rows_of_another_source_are_added_under_the_names_of_these()
    {
        var result = Run("""[ { "union": { "source": "x", "columns": { "kind": "type", "n": "count" } } }, { "sort": ["-n"] } ]""",
            [Row(("kind", "a"), ("n", 2))], null, (0, [Row(("type", "b"), ("count", 5), ("other", 1))]));
        Assert.Equal(["b", "a"], result.Select(r => r["kind"]));
        Assert.False(result[0].ContainsKey("other"));
    }

    [Fact]
    public void A_row_of_totals_becomes_a_list_with_the_texts_of_the_reader()
    {
        var rows = new List<Dictionary<string, object?>> { Row(("open", 4), ("closed", null), ("year", 2026)) };
        const string stages = """
            [ { "unpivot": { "columns": ["open", "closed"], "name": "state", "value": "n", "skipEmpty": true } },
              { "texts": { "title": { "of": "state", "texts": { "open": { "en": "Open", "fa": "باز" } } } } } ]
            """;
        List<Dictionary<string, object?>> In(string culture) => RowsPipelineStages.Run((JsonArray)JsonNode.Parse(stages)!, rows, new Dictionary<int, List<Dictionary<string, object?>>>(), new Dictionary<string, object?>(), Now, culture);
        var one = Assert.Single(In("en"));
        Assert.Equal<(object?, object?, object?, object?)>(("open", 4, 2026, "Open"), (one["state"], one["n"], one["year"], one["title"]));
        Assert.Equal("باز", Assert.Single(In("fa"))["title"]);
        // SCRUM-1385: {column} in a text is that column of the row; a name that is no column stays as it is, and so does a value without a text
        var counted = Run("""[ { "texts": { "advice": { "of": "state", "texts": { "many": { "en": "{n} of {all}", "fa": "{n}" } } } } } ]""", [Row(("state", "many"), ("n", 4)), Row(("state", "{n}"), ("n", 5))]);
        Assert.Equal(["4 of {all}", "{n}"], counted.Select(r => (string?)r["advice"]));
    }

    [Fact]
    public void The_median_is_the_middle_number_or_the_mean_of_the_two_middle_ones()
    {
        const string stages = """[ { "group": { "by": ["g"], "measures": { "m": { "calc": "median", "of": "n" } } } }, { "sort": ["g"] } ]""";
        var result = Run(stages, [Row(("g", "a"), ("n", 9)), Row(("g", "a"), ("n", 1)), Row(("g", "a"), ("n", 2)), Row(("g", "b"), ("n", 4)), Row(("g", "b"), ("n", 1))]);
        Assert.Equal([2d, 2.5d], result.Select(r => Convert.ToDouble(r["m"])));
    }

    /// <summary>The store sorts the names of an object, so a column is worked out after the ones it reads, wherever it stands.</summary>
    [Fact]
    public void A_computed_column_comes_after_the_ones_it_reads()
    {
        var row = Assert.Single(Run("""[{ "compute": { "a": "row.b + 1", "b": "row.z * 2", "z": "row.n + 1" } }]""", [new() { ["n"] = 4d }]));
        Assert.Equal(11d, row["a"]);
    }

    [Fact]
    public void Columns_that_read_each_other_in_a_circle_are_refused()
    {
        var errors = new RowsPipelineProvider(null!).ValidateParameters(Obj("""{ "source": "a", "stages": [{ "compute": { "a": "row.b", "b": "row.a", "c": "row.c" } }] }"""));
        Assert.Contains("a, b.", Assert.Single(errors).Message);
    }
}
