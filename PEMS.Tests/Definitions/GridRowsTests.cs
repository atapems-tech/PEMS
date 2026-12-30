using PEMS.Application.Grids;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>The rows of a list read whole are narrowed, sorted and cut to a page (<see cref="GridRows"/>). Synthetic rows only.</summary>
public sealed class GridRowsTests
{
    private static readonly IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows =
        [.. new (string Code, int Days)[] { ("A-1", 9), ("B-2", 30), ("a-3", 4) }.Select(r => new Dictionary<string, object?> { ["code"] = r.Code, ["days"] = r.Days })];

    [Fact]
    public void The_search_ignores_case_and_the_filters_apply_with_it()
    {
        Assert.Equal(["A-1", "a-3"], GridRows.Narrow(Rows, "a-", []).Select(r => r["code"]));
        Assert.Equal(["A-1"], GridRows.Narrow(Rows, "a-", [new GridFilter("days", "gt", "5")]).Select(r => r["code"]));
    }

    [Fact]
    public void Numbers_sort_as_numbers_and_the_rows_are_cut_to_the_page()
    {
        Assert.Equal([4, 9], GridRows.Page(Rows, new GridRequest(1, 2, [new GridSort("days", false)], [], null)).Select(r => (int)r["days"]!));
        Assert.Equal([30], GridRows.Page(Rows, new GridRequest(2, 2, [new GridSort("days", false)], [], null)).Select(r => (int)r["days"]!));
    }

    [Fact]
    public void An_answer_follows_the_headers_leaves_out_what_the_source_read_itself_and_searches_no_address()
    {
        Dictionary<string, object?>[] rows =
        [
            new() { ["name"] = "Pump", ["count"] = 2, ["editUrl"] = "/p/valve" },
            new() { ["name"] = "Valve", ["count"] = 10, ["editUrl"] = "/p/x" },
            new() { ["name"] = "Pump B", ["count"] = 1, ["editUrl"] = "/p/x" },
        ];
        string Asked(params string[] query)
        {
            var asked = GridRequest.FromQuery(query.Select(q => new KeyValuePair<string, string?>(q.Split('=')[0], q.Split('=')[1])));
            var (items, total) = GridRows.Answer(rows, asked, "ref");
            return total + ": " + string.Join(",", items.Select(r => ((Dictionary<string, object?>)r)["name"]));
        }

        Assert.Equal("3: Pump B,Pump,Valve", Asked("f.ref=eq:a", "sort=count"));
        Assert.Equal("2: Pump", Asked("f.name=pump", "pageSize=1"));
        Assert.Equal("1: Valve", Asked("q=valve"));
    }

    /// <summary>SCRUM-1469: worked-out rows are filtered as the rows of the database.</summary>
    [Fact]
    public void The_finished_rows_of_a_pipeline_know_the_operators_every_sort_and_the_whole_of_a_day()
    {
        Dictionary<string, object?>[] rows =
        [
            new() { ["no"] = 1, ["share"] = 100L, ["at"] = new DateTime(2026, 1, 15, 16, 30, 0), ["name"] = "ت" },
            new() { ["no"] = 2, ["share"] = 20.5m, ["at"] = new DateTime(2026, 1, 16), ["name"] = "پ" },
            new() { ["no"] = 3, ["share"] = 5L, ["at"] = "2026-01-15T00:00:00", ["name"] = "ب" },
            new() { ["no"] = 4, ["share"] = 5L, ["at"] = null, ["name"] = null },
        ];
        string Asked(string query)
        {
            var asked = GridRequest.FromQuery([new KeyValuePair<string, string?>(query.Split('=')[0], query.Split('=')[1])]);
            return string.Join(",", GridRows.Page(rows, asked, new HashSet<string>()).Items.Select(r => ((Dictionary<string, object?>)r)["no"]));
        }

        Assert.Equal("1,2", Asked("f.share=gte:20"));
        Assert.Equal("3,4", Asked("f.share=5"));             // the number, not each number with a 5 in it
        Assert.Equal("1,3", Asked("f.at=2026-01-15"));
        Assert.Equal("1,3", Asked("f.at=lte:2026-01-15"));
        Assert.Equal("1,2,3", Asked("f.at=range:2026-01-15..2026-01-16"));
        Assert.Equal("3", Asked("f.at=lt:2026-01-15T16:00:00"));
        Assert.Equal("4,3,2,1", Asked("sort=share,-no"));
        var before = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new("fa");
            Assert.Equal("4,3,2,1", Asked("sort=name"));       // the alphabet, not the code points
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = before; }
    }
}
