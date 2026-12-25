using PEMS.Application.Grids;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-592: the groups of a total and their measures, sorted and paged; the grouped query is in <see cref="AggregateInDatabaseTests"/>.</summary>
public sealed class AggregateGroupsTests
{
    // rows as the provider reads them: the group column first, then the value columns
    private static readonly object?[][] Rows =
    [
        ["Open", 10m, 2], ["Open", 5m, null], ["Closed", 1.5m, 4], ["Open", null, 6], [null, 7m, 1], ["Closed", 2.5m, 8],
    ];

    private static readonly AggregateMeasure[] Measures =
    [
        new("orders", "count", null), new("hours", "sum", 1), new("average", "avg", 1), new("smallest", "min", 2), new("largest", "max", 2),
    ];

    private static Dictionary<string, object?> Group(string key) => AggregateGroups.Aggregate(Rows, "status", Measures).Single(r => (string?)r["status"] == key);

    [Fact]
    public void Rows_are_grouped_by_the_first_column_and_every_function_is_computed_per_group()
    {
        var open = Group("Open");
        Assert.Equal(3, open["orders"]);
        Assert.Equal(15m, open["hours"]);            // the null value is skipped, not counted as 0
        Assert.Equal(7.5m, open["average"]);         // 15 over the two values that exist
        Assert.Equal((2m, 6m), ((decimal?)open["smallest"], (decimal?)open["largest"]));
        var closed = Group("Closed");
        Assert.Equal((2, 4m, 2m), ((int)closed["orders"]!, (decimal)closed["hours"]!, (decimal)closed["average"]!));
        Assert.Equal((4m, 8m), ((decimal?)closed["smallest"], (decimal?)closed["largest"]));
    }

    [Fact]
    public void A_row_without_a_group_key_is_one_group_with_an_empty_key_and_an_all_null_column_gives_null()
    {
        var none = Group("");
        Assert.Equal(1, none["orders"]);
        Assert.Equal(7m, none["hours"]);
        var onlyNulls = AggregateGroups.Aggregate([["A", null, null]], "g", [new("total", "sum", 1), new("n", "count", null)]).Single();
        Assert.Null(onlyNulls["total"]);
        Assert.Equal(1, onlyNulls["n"]);
        Assert.Empty(AggregateGroups.Aggregate([], "g", Measures));
    }

    [Fact]
    public void The_result_is_sorted_by_a_measure_descending_and_paged_with_the_number_of_groups_as_total()
    {
        var grouped = AggregateGroups.Aggregate(Rows, "status", Measures);
        var (items, total) = AggregateGroups.Shape(grouped, new GridRequest(1, 2, [new GridSort("hours", true)], [], null));
        Assert.Equal(3, total);
        Assert.Equal(["Open", ""], items.Cast<Dictionary<string, object?>>().Select(r => (string?)r["status"]));       // 15, then 7, (Closed has 4)
        var (second, _) = AggregateGroups.Shape(grouped, new GridRequest(2, 2, [new GridSort("hours", true)], [], null));
        Assert.Equal(["Closed"], second.Cast<Dictionary<string, object?>>().Select(r => (string?)r["status"]));
    }

    [Fact]
    public void Without_a_sort_the_groups_come_in_the_order_of_the_group_column_and_a_second_sort_breaks_ties()
    {
        var grouped = AggregateGroups.Aggregate(Rows, "status", Measures);
        var (items, _) = AggregateGroups.Shape(grouped, new GridRequest(1, 10, [], [], null));
        Assert.Equal(["", "Closed", "Open"], items.Cast<Dictionary<string, object?>>().Select(r => (string?)r["status"]));
        var tied = AggregateGroups.Aggregate([["a", 1m], ["b", 1m], ["c", 2m]], "g", [new("v", "sum", 1)]);
        var (byValueThenName, _) = AggregateGroups.Shape(tied, new GridRequest(1, 10, [new GridSort("v", false), new GridSort("g", true)], [], null));
        Assert.Equal(["b", "a", "c"], byValueThenName.Cast<Dictionary<string, object?>>().Select(r => (string?)r["g"]));
    }

    // SCRUM-1104 ------------------------------------------------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_filtered_measure_counts_and_sums_only_the_rows_whose_filter_column_is_true()
    {
        // rows: group, value, filter of measure "big" (value over 4)
        object?[][] rows = [["Open", 10m, true], ["Open", 5m, true], ["Open", 2m, false], ["Closed", 1m, false]];
        AggregateMeasure[] measures = [new("all", "count", null), new("big", "count", null, 2), new("bigHours", "sum", 1, 2)];
        var open = AggregateGroups.Aggregate(rows, "status", measures).Single(r => (string?)r["status"] == "Open");
        Assert.Equal((3, 2, 15m), ((int)open["all"]!, (int)open["big"]!, (decimal)open["bigHours"]!));
        var closed = AggregateGroups.Aggregate(rows, "status", measures).Single(r => (string?)r["status"] == "Closed");
        Assert.Equal(0, closed["big"]);
        Assert.Null(closed["bigHours"]);
    }

    [Fact]
    public void A_month_bucket_groups_by_month_and_a_window_keeps_every_month_up_to_now_oldest_first()
    {
        object?[][] rows = [[new DateTime(2026, 10, 3), 1m], [new DateTime(2026, 10, 28), 2m], [new DateTime(2026, 12, 1), 4m], [new DateTime(2025, 1, 5), 8m], [null, 16m]];
        AggregateMeasure[] measures = [new("count", "count", null), new("total", "sum", 1)];
        var window = AggregateGroups.Months(rows, "month", measures, 3, new DateTime(2026, 12, 15));
        Assert.Equal(["2026-10", "2026-11", "2026-12"], window.Select(r => (string?)r["month"]));
        Assert.Equal([2, 0, 1], window.Select(r => (int)r["count"]!));
        Assert.Equal([3m, null, 4m], window.Select(r => (decimal?)r["total"]));
        // without a window: the months that have rows, oldest first; a row without a date is left out
        var all = AggregateGroups.Months(rows, "month", measures, null, new DateTime(2026, 12, 15));
        Assert.Equal(["2025-01", "2026-10", "2026-12"], all.Select(r => (string?)r["month"]));
        // a window that crosses a year
        Assert.Equal(["2025-12", "2026-01"], AggregateGroups.Months([], "m", measures, 2, new DateTime(2026, 1, 31)).Select(r => (string?)r["m"]));
    }

    [Fact]
    public void Numbers_sort_as_numbers_so_ten_comes_after_nine()
    {
        var grouped = AggregateGroups.Aggregate([["a", 9m], ["b", 10m], ["c", 100m]], "g", [new("v", "sum", 1)]);
        var (items, _) = AggregateGroups.Shape(grouped, new GridRequest(1, 10, [new GridSort("v", false)], [], null));
        Assert.Equal(["a", "b", "c"], items.Cast<Dictionary<string, object?>>().Select(r => (string?)r["g"]));
    }
}
