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
}
