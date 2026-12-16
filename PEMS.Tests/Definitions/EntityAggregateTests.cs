using PEMS.Application.Grids;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-592: group by with count, sum, avg, min and max over the rows of a registered entity; the grouping and the shaping are pure and tested here, the query is a QA line (SQL Server).</summary>
public sealed class EntityAggregateTests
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

    private static Dictionary<string, object?> Group(string key) => EntityAggregateProvider.Aggregate(Rows, "status", Measures).Single(r => (string?)r["status"] == key);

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
        var onlyNulls = EntityAggregateProvider.Aggregate([["A", null, null]], "g", [new("total", "sum", 1), new("n", "count", null)]).Single();
        Assert.Null(onlyNulls["total"]);
        Assert.Equal(1, onlyNulls["n"]);
        Assert.Empty(EntityAggregateProvider.Aggregate([], "g", Measures));
    }

    [Fact]
    public void The_result_is_sorted_by_a_measure_descending_and_paged_with_the_number_of_groups_as_total()
    {
        var grouped = EntityAggregateProvider.Aggregate(Rows, "status", Measures);
        var (items, total) = EntityAggregateProvider.Shape(grouped, new GridRequest(1, 2, [new GridSort("hours", true)], [], null));
        Assert.Equal(3, total);
        Assert.Equal(["Open", ""], items.Cast<Dictionary<string, object?>>().Select(r => (string?)r["status"]));       // 15, then 7, (Closed has 4)
        var (second, _) = EntityAggregateProvider.Shape(grouped, new GridRequest(2, 2, [new GridSort("hours", true)], [], null));
        Assert.Equal(["Closed"], second.Cast<Dictionary<string, object?>>().Select(r => (string?)r["status"]));
    }

    [Fact]
    public void Without_a_sort_the_groups_come_in_the_order_of_the_group_column_and_a_second_sort_breaks_ties()
    {
        var grouped = EntityAggregateProvider.Aggregate(Rows, "status", Measures);
        var (items, _) = EntityAggregateProvider.Shape(grouped, new GridRequest(1, 10, [], [], null));
        Assert.Equal(["", "Closed", "Open"], items.Cast<Dictionary<string, object?>>().Select(r => (string?)r["status"]));
        var tied = EntityAggregateProvider.Aggregate([["a", 1m], ["b", 1m], ["c", 2m]], "g", [new("v", "sum", 1)]);
        var (byValueThenName, _) = EntityAggregateProvider.Shape(tied, new GridRequest(1, 10, [new GridSort("v", false), new GridSort("g", true)], [], null));
        Assert.Equal(["b", "a", "c"], byValueThenName.Cast<Dictionary<string, object?>>().Select(r => (string?)r["g"]));
    }

    // SCRUM-1104 ------------------------------------------------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Without_a_group_the_answer_is_one_row_of_totals_also_when_no_row_matches()
    {
        var totals = EntityAggregateProvider.Totals(Rows, Measures);
        Assert.Equal(6, totals["orders"]);
        Assert.Equal(26m, totals["hours"]);
        Assert.False(totals.ContainsKey("status"));
        var none = EntityAggregateProvider.Totals([], Measures);
        Assert.Equal(0, none["orders"]);
        Assert.Null(none["hours"]);
        var (items, total) = EntityAggregateProvider.Shape([totals], new GridRequest(1, 10, [], [], null));
        Assert.Equal((1, 1), (items.Count, total));
    }

    [Fact]
    public void A_filtered_measure_counts_and_sums_only_the_rows_whose_filter_column_is_true()
    {
        // rows: group, value, filter of measure "big" (value over 4)
        object?[][] rows = [["Open", 10m, true], ["Open", 5m, true], ["Open", 2m, false], ["Closed", 1m, false]];
        AggregateMeasure[] measures = [new("all", "count", null), new("big", "count", null, 2), new("bigHours", "sum", 1, 2)];
        var open = EntityAggregateProvider.Aggregate(rows, "status", measures).Single(r => (string?)r["status"] == "Open");
        Assert.Equal((3, 2, 15m), ((int)open["all"]!, (int)open["big"]!, (decimal)open["bigHours"]!));
        var closed = EntityAggregateProvider.Aggregate(rows, "status", measures).Single(r => (string?)r["status"] == "Closed");
        Assert.Equal(0, closed["big"]);
        Assert.Null(closed["bigHours"]);
        Assert.Equal(2, EntityAggregateProvider.Totals(rows, measures)["big"]);
    }

    [Fact]
    public void A_month_bucket_groups_by_month_and_a_window_keeps_every_month_up_to_now_oldest_first()
    {
        object?[][] rows = [[new DateTime(2026, 10, 3), 1m], [new DateTime(2026, 10, 28), 2m], [new DateTime(2026, 12, 1), 4m], [new DateTime(2025, 1, 5), 8m], [null, 16m]];
        AggregateMeasure[] measures = [new("count", "count", null), new("total", "sum", 1)];
        var window = EntityAggregateProvider.Months(rows, "month", measures, 3, new DateTime(2026, 12, 15));
        Assert.Equal(["2026-10", "2026-11", "2026-12"], window.Select(r => (string?)r["month"]));
        Assert.Equal([2, 0, 1], window.Select(r => (int)r["count"]!));
        Assert.Equal([3m, null, 4m], window.Select(r => (decimal?)r["total"]));
        // without a window: the months that have rows, oldest first; a row without a date is left out
        var all = EntityAggregateProvider.Months(rows, "month", measures, null, new DateTime(2026, 12, 15));
        Assert.Equal(["2025-01", "2026-10", "2026-12"], all.Select(r => (string?)r["month"]));
        // a window that crosses a year
        Assert.Equal(["2025-12", "2026-01"], EntityAggregateProvider.Months([], "m", measures, 2, new DateTime(2026, 1, 31)).Select(r => (string?)r["m"]));
    }

    [Fact]
    public void The_new_inputs_are_optional_and_checked_when_given()
    {
        var catalog = new EntityCatalog().Add<PEMS.Domain.Entities.Project>("ProjectId", e => e.Readable("ProjectName", "Status", "IsActive", "CreatedDate"));
        var provider = new EntityAggregateProvider(null!, catalog);
        string[] Codes(string json) => provider.ValidateParameters(System.Text.Json.Nodes.JsonNode.Parse(json) as System.Text.Json.Nodes.JsonObject).Select(e => e.Pointer + " " + e.Code).ToArray();
        // what was valid stays valid; no groupBy is now a totals row
        Assert.Empty(Codes("""{ "entity": "Project", "groupBy": "Status", "measures": [ { "name": "n", "fn": "count" } ], "where": { "IsActive": true } }"""));
        Assert.Empty(Codes("""{ "entity": "Project", "measures": [ { "name": "n", "fn": "count" }, { "name": "open", "fn": "count", "where": { "Status": { "in": ["Open", "Planning"] } } } ] }"""));
        Assert.Empty(Codes("""{ "entity": "Project", "groupBy": "CreatedDate", "bucket": "month", "months": 12, "measures": [ { "name": "n", "fn": "count" } ], "where": { "Status": { "notIn": ["Closed"] } } }"""));
        Assert.Equal(["/bucket wrong-type"], Codes("""{ "entity": "Project", "groupBy": "Status", "bucket": "month", "measures": [ { "name": "n", "fn": "count" } ] }"""));
        Assert.Equal(["/bucket wrong-type"], Codes("""{ "entity": "Project", "groupBy": "CreatedDate", "bucket": "week", "measures": [ { "name": "n", "fn": "count" } ] }"""));
        Assert.Equal(["/months range"], Codes("""{ "entity": "Project", "groupBy": "CreatedDate", "months": 12, "measures": [ { "name": "n", "fn": "count" } ] }"""));
        Assert.Equal(["/months range"], Codes("""{ "entity": "Project", "groupBy": "CreatedDate", "bucket": "month", "months": 0, "measures": [ { "name": "n", "fn": "count" } ] }"""));
        Assert.Equal(["/measures/0/where wrong-type"], Codes("""{ "entity": "Project", "measures": [ { "name": "n", "fn": "count", "where": { } } ] }"""));
        Assert.Equal(["/measures/0/where/ClientName not-readable"], Codes("""{ "entity": "Project", "measures": [ { "name": "n", "fn": "count", "where": { "ClientName": "A" } } ] }"""));
        Assert.Equal(["/where/Status/gte wrong-type"], Codes("""{ "entity": "Project", "measures": [ { "name": "n", "fn": "count" } ], "where": { "Status": { "gte": "A" } } }"""));
        Assert.Equal(["/groupBy not-readable"], Codes("""{ "entity": "Project", "groupBy": "ClientName", "measures": [ { "name": "n", "fn": "count" } ] }"""));
    }

    [Fact]
    public void A_days_measure_averages_the_days_between_two_dates_and_skips_a_row_without_either()   // SCRUM-1161
    {
        // rows: group, created (from), completed (to); a days measure reads both columns
        object?[][] rows =
        [
            ["Open", new DateTime(2026, 1, 1), new DateTime(2026, 1, 3)],
            ["Open", new DateTime(2026, 1, 1, 0, 0, 0), new DateTime(2026, 1, 2, 12, 0, 0)],   // a day and a half
            ["Open", new DateTime(2026, 1, 1), null],                                         // not completed: skipped
            ["Closed", null, new DateTime(2026, 1, 9)],                                        // no start: skipped
            ["Closed", new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 11)],
        ];
        AggregateMeasure[] measures = [new("n", "count", null), new("avgDays", "avg", 2, null, 1), new("maxDays", "max", 2, null, 1), new("sumDays", "sum", 2, null, 1)];
        var open = EntityAggregateProvider.Aggregate(rows, "status", measures).Single(r => (string?)r["status"] == "Open");
        Assert.Equal((3, 1.75m, 2m, 3.5m), ((int)open["n"]!, (decimal)open["avgDays"]!, (decimal)open["maxDays"]!, (decimal)open["sumDays"]!));
        var closed = EntityAggregateProvider.Aggregate(rows, "status", measures).Single(r => (string?)r["status"] == "Closed");
        Assert.Equal(10m, closed["avgDays"]);
        // no row with both dates: null, as any other measure without a value
        Assert.Null(EntityAggregateProvider.Totals([["x", null, new DateTime(2026, 1, 9)]], measures)["avgDays"]);
        // a measure without FromIndex reads its value as before
        Assert.Equal(2m, EntityAggregateProvider.Totals([["x", 2m]], [new AggregateMeasure("v", "sum", 1)])["v"]);
    }

    [Fact]
    public void A_days_measure_reads_two_readable_dates_and_is_checked_when_given()   // SCRUM-1161
    {
        var catalog = new EntityCatalog().Add<PEMS.Domain.Entities.Project>("ProjectId", e => e.Readable("ProjectName", "Status", "CreatedDate", "StartDate", "EndDate"));
        var provider = new EntityAggregateProvider(null!, catalog);
        string[] Codes(string measure) => provider.ValidateParameters(System.Text.Json.Nodes.JsonNode.Parse($$"""{ "entity": "Project", "groupBy": "Status", "measures": [ {{measure}} ] }""") as System.Text.Json.Nodes.JsonObject)
            .Select(e => e.Pointer + " " + e.Code).ToArray();
        Assert.Empty(Codes("""{ "name": "avgDays", "fn": "avg", "days": { "from": "CreatedDate", "to": "EndDate" } }"""));
        Assert.Empty(Codes("""{ "name": "late", "fn": "max", "days": { "from": "StartDate", "to": "EndDate" }, "where": { "Status": "Completed" } }"""));
        Assert.Equal(["/measures/0/days not-date"], Codes("""{ "name": "d", "fn": "avg", "days": { "from": "CreatedDate", "to": "ProjectId" } }"""));       // not a date
        Assert.Equal(["/measures/0/days not-date"], Codes("""{ "name": "d", "fn": "avg", "days": { "from": "CreatedDate", "to": "ActualEndDate" } }"""));   // not a readable property
        Assert.Equal(["/measures/0/days not-date"], Codes("""{ "name": "d", "fn": "avg", "days": { "from": "CreatedDate" } }"""));
        Assert.Equal(["/measures/0/days not-date"], Codes("""{ "name": "d", "fn": "avg", "days": "CreatedDate" }"""));
        Assert.Equal(["/measures/0/days wrong-type"], Codes("""{ "name": "d", "fn": "avg", "property": "ProjectId", "days": { "from": "CreatedDate", "to": "EndDate" } }"""));
        Assert.Equal(["/measures/0/property not-numeric"], Codes("""{ "name": "d", "fn": "avg" }"""));   // neither: as before
    }

    [Fact]
    public void A_lookup_labels_the_group_key_and_is_checked_when_given()
    {
        var catalog = new EntityCatalog().Add<PEMS.Domain.Entities.Project>("ProjectId", e => e.Readable("ProjectName", "Status", "CreatedDate"));
        var provider = new EntityAggregateProvider(null!, catalog);
        string[] Codes(string json) => provider.ValidateParameters(System.Text.Json.Nodes.JsonNode.Parse(json) as System.Text.Json.Nodes.JsonObject).Select(e => e.Pointer + " " + e.Code).ToArray();
        Assert.Empty(Codes("""{ "entity": "Project", "groupBy": "ProjectId", "measures": [ { "name": "n", "fn": "count" } ], "lookups": [ { "name": "projectName", "entity": "Project", "foreignKey": "ProjectId", "label": "ProjectName" } ] }"""));
        Assert.Equal(["/lookups/0/foreignKey not-group"], Codes("""{ "entity": "Project", "groupBy": "ProjectId", "measures": [ { "name": "n", "fn": "count" } ], "lookups": [ { "name": "p", "entity": "Project", "foreignKey": "Status", "label": "ProjectName" } ] }"""));
        Assert.Equal(["/lookups/0/foreignKey not-group"], Codes("""{ "entity": "Project", "measures": [ { "name": "n", "fn": "count" } ], "lookups": [ { "name": "p", "entity": "Project", "foreignKey": "ProjectId", "label": "ProjectName" } ] }"""));
        Assert.Equal(["/lookups/0/foreignKey not-group"], Codes("""{ "entity": "Project", "groupBy": "CreatedDate", "bucket": "month", "measures": [ { "name": "n", "fn": "count" } ], "lookups": [ { "name": "p", "entity": "Project", "foreignKey": "CreatedDate", "label": "ProjectName" } ] }"""));
        Assert.Equal(["/lookups/0/foreignKey wrong-type"], Codes("""{ "entity": "Project", "groupBy": "Status", "measures": [ { "name": "n", "fn": "count" } ], "lookups": [ { "name": "p", "entity": "Project", "foreignKey": "Status", "label": "ProjectName" } ] }"""));
        Assert.Equal(["/lookups/0/label not-readable"], Codes("""{ "entity": "Project", "groupBy": "ProjectId", "measures": [ { "name": "n", "fn": "count" } ], "lookups": [ { "name": "p", "entity": "Project", "foreignKey": "ProjectId", "label": "ClientName" } ] }"""));
        Assert.Equal(["/lookups/0/entity unknown-entity"], Codes("""{ "entity": "Project", "groupBy": "ProjectId", "measures": [ { "name": "n", "fn": "count" } ], "lookups": [ { "name": "p", "entity": "Nothing", "foreignKey": "ProjectId", "label": "ProjectName" } ] }"""));
        Assert.Equal(["/lookups/0/name duplicate"], Codes("""{ "entity": "Project", "groupBy": "ProjectId", "measures": [ { "name": "n", "fn": "count" } ], "lookups": [ { "name": "n", "entity": "Project", "foreignKey": "ProjectId", "label": "ProjectName" } ] }"""));
        Assert.Equal(["/lookups/0/name duplicate"], Codes("""{ "entity": "Project", "groupBy": "ProjectId", "measures": [ { "name": "n", "fn": "count" } ], "lookups": [ { "name": "projectId", "entity": "Project", "foreignKey": "ProjectId", "label": "ProjectName" } ] }"""));
        Assert.Equal(["/lookups wrong-type"], Codes("""{ "entity": "Project", "groupBy": "ProjectId", "measures": [ { "name": "n", "fn": "count" } ], "lookups": { } }"""));
    }

    [Fact]
    public void Group_keys_get_their_label_and_the_empty_group_or_a_missing_label_gets_null()
    {
        var rows = new List<Dictionary<string, object?>>
        {
            new() { ["disciplineId"] = 2, ["n"] = 3 }, new() { ["disciplineId"] = 7, ["n"] = 1 }, new() { ["disciplineId"] = "", ["n"] = 4 }, new() { ["disciplineId"] = 2, ["n"] = 5 },
        };
        Assert.Equal([2, 7], EntityAggregateProvider.GroupIds(rows, "disciplineId").Cast<int>());
        EntityAggregateProvider.Label(rows, "disciplineId", "disciplineName", new Dictionary<string, string> { ["2"] = "Piping" });
        Assert.Equal(["Piping", null, null, "Piping"], rows.Select(r => (string?)r["disciplineName"]));
        // no read right on the looked-up entity: no labels, every row gets null, the counts stay
        EntityAggregateProvider.Label(rows, "disciplineId", "disciplineName", new Dictionary<string, string>());
        Assert.All(rows, r => Assert.Null(r["disciplineName"]));
        Assert.Equal([3, 1, 4, 5], rows.Select(r => (int)r["n"]!));
    }

    [Fact]
    public void Numbers_sort_as_numbers_so_ten_comes_after_nine()
    {
        var grouped = EntityAggregateProvider.Aggregate([["a", 9m], ["b", 10m], ["c", 100m]], "g", [new("v", "sum", 1)]);
        var (items, _) = EntityAggregateProvider.Shape(grouped, new GridRequest(1, 10, [new GridSort("v", false)], [], null));
        Assert.Equal(["a", "b", "c"], items.Cast<Dictionary<string, object?>>().Select(r => (string?)r["g"]));
    }
}
