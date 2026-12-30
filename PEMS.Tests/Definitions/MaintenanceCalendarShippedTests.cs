using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Grids;
using PEMS.Application.Interfaces;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250, SCRUM-1350: the days of the maintenance calendar (the day operators of a where), the mark on work that overlaps for the same employee,
/// and what the calendar shows of an order: its title, subtitle and flags.
/// </summary>
public sealed class MaintenanceCalendarShippedTests
{
    private static readonly DateTime Today = DateTime.Today;

    private static JsonObject Source(string key) => (JsonObject)ShippedDefinitions.Payload("data-source", key)["parameters"]!;

    // ---- the day operators of a fixed where

    [Fact]
    public void A_day_is_today_today_moved_by_days_or_a_date()
    {
        Assert.Equal(Today, WhereDays.Day("$today", Today));
        Assert.Equal(Today, WhereDays.Day("", Today));
        Assert.Equal(Today.AddDays(364), WhereDays.Day("$today+364d", Today));
        Assert.Equal(Today.AddDays(-90), WhereDays.Day("$today-90d", Today));
        Assert.Equal(new DateTime(2026, 11, 20), WhereDays.Day("2026-11-20T15:30:00", Today));
        Assert.Null(WhereDays.Day("$today+d", Today));
        Assert.Null(WhereDays.Day("$today7d", Today));
        Assert.Null(WhereDays.Day("tomorrow", Today));
    }

    [Fact]
    public void The_day_operators_are_checked_and_become_comparisons_with_the_ends_of_the_day()
    {
        static JsonObject Where(string json) => (JsonObject)JsonNode.Parse(json)!;
        static bool Fits(string value) => RecordWhereDays.IsShape("beforeDayEnd", JsonValue.Create(value));
        Assert.True(Fits("param:date?") && Fits("$today-90d") && Fits("2026-11-20"));
        Assert.False(Fits("soon") || Fits("") || RecordWhereDays.IsShape("lt", JsonValue.Create("$today")));

        var asked = Where("""{ "is-active": true, "planned-start": { "beforeDayEnd": "2026-11-20" }, "$or": [ { "planned-finish": { "afterDayStart": "$today" } }, { "planned-finish": { "null": true } } ] }""");
        Assert.True(RecordWhereDays.Has(asked));
        var resolved = RecordWhereDays.Resolve(asked, Today)!;
        static DateTime Moment(JsonNode? value) => DateTime.Parse((string)value!, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(new DateTime(2026, 11, 21), Moment(resolved["planned-start"]!["lt"]));   // the first moment of the next day
        Assert.Equal(Today, Moment(resolved["$or"]![0]!["planned-finish"]!["gt"]));           // a day inside a branch too
        Assert.True((bool)resolved["is-active"]! && (bool)resolved["$or"]![1]!["planned-finish"]!["null"]!);
        Assert.True(RecordWhereDays.Has(asked) && !RecordWhereDays.Has(resolved));             // the where of the definition is not changed
        Assert.Null(RecordWhereDays.Resolve(Where("""{ "planned-start": { "beforeDayEnd": "no day" } }"""), Today));   // no day keeps no row

        // a missing optional parameter is today (the condition stays); a given one is the day asked
        var where = Where("""{ "planned-start": { "beforeDayEnd": "param:date?" } }""");
        Assert.Equal("$today", (string?)WhereWords.BindParams(where, _ => null)!["planned-start"]!["beforeDayEnd"]);
        Assert.Equal("$today", (string?)WhereWords.BindParams(where, _ => " ")!["planned-start"]!["beforeDayEnd"]);
        Assert.Equal("2026-11-20", (string?)WhereWords.BindParams(where, _ => "2026-11-20")!["planned-start"]!["beforeDayEnd"]);
    }

    // ---- the overlap column and the computed column over read-time columns

    [Fact]
    public void An_overlap_column_names_fields_of_the_source_and_marks_the_rows_that_overlap_for_the_same_value()
    {
        string[] fields = ["AssignedEmployeeId", "PlannedStart", "PlannedFinish", "Status"];
        JsonObject P(string overlaps) => new() { ["overlaps"] = JsonNode.Parse(overlaps) };
        const string rule = """[ { "name": "inConflict", "by": "AssignedEmployeeId", "start": "PlannedStart", "end": "PlannedFinish", "except": { "Status": ["Cancelled"] } } ]""";
        Assert.Empty(GridOverlaps.Validate(P(rule), fields, "WorkOrderId"));
        Assert.Contains(GridOverlaps.Validate(P("""{ "name": "x" }"""), fields, "WorkOrderId"), e => e.Pointer == "/overlaps");
        Assert.Contains(GridOverlaps.Validate(P("""[ { "name": "status", "by": "AssignedEmployeeId", "start": "PlannedStart", "end": "PlannedFinish" } ]"""), fields, "WorkOrderId"), e => e.Pointer == "/overlaps/0/name");
        Assert.Contains(GridOverlaps.Validate(P("""[ { "name": "c", "by": "AssignedEmployeeId", "start": "PlannedStart" } ]"""), fields, "WorkOrderId"), e => e.Pointer == "/overlaps/0");
        Assert.Contains(GridOverlaps.Validate(P("""[ { "name": "c", "by": "AssignedTeamId", "start": "PlannedStart", "end": "PlannedFinish" } ]"""), fields, "WorkOrderId"), e => e.Pointer == "/overlaps/0/by");
        Assert.Contains(GridOverlaps.Validate(P("""[ { "name": "c", "by": "AssignedEmployeeId", "start": "PlannedStart", "end": "PlannedFinish", "except": { "Priority": ["Low"] } } ]"""), fields, "WorkOrderId"), e => e.Pointer == "/overlaps/0/except/Priority");

        Dictionary<string, object?> Row(int? employee, int from, int to, string status = "Open")
            => new() { ["assignedEmployeeId"] = employee, ["plannedStart"] = Today.AddHours(from), ["plannedFinish"] = Today.AddHours(to), ["status"] = status };
        var rows = new List<Dictionary<string, object?>> { Row(7, 8, 10), Row(7, 9, 11), Row(7, 11, 12), Row(8, 9, 10), Row(7, 8, 12, "Cancelled"), Row(null, 8, 12) };
        GridOverlaps.Mark(rule, rows);
        Assert.Equal([true, true, false, false, false, false], rows.Select(r => (bool)r["inConflict"]!));
    }

    /// <summary>SCRUM-1350: <c>over: all</c>: the rows outside the page cause marks too, and are read only when the page does not hold the whole list.</summary>
    [Fact]
    public async Task An_overlap_column_over_all_compares_the_rows_outside_the_page()
    {
        const string rule = """[ { "name": "inConflict", "by": "AssignedEmployeeId", "start": "PlannedStart", "end": "PlannedFinish", "over": "all" } ]""";
        Dictionary<string, object?> Row(int id, int employee, int from, int to) => new()
            { ["workOrderId"] = id, ["assignedEmployeeId"] = employee, ["plannedStart"] = Today.AddHours(from).ToString("s"), ["plannedFinish"] = Today.AddHours(to).ToString("s") };
        var page = new List<Dictionary<string, object?>> { Row(1, 7, 8, 10), Row(2, 8, 9, 11) };
        var asked = new List<GridRequest>();
        Task<List<Dictionary<string, object?>>> Read(GridRequest request) { asked.Add(request); return Task.FromResult(new List<Dictionary<string, object?>> { Row(1, 7, 8, 10), Row(2, 8, 9, 11), Row(3, 7, 9, 12) }); }
        var grid = new GridRequest(2, 2, [new GridSort("plannedStart", false)], [new GridFilter("status", "eq", "Open")], null);

        var others = await GridOverlaps.OthersAsync(rule, page, 3, grid, "workOrderId", Read);
        Assert.Equal(3, Assert.Single(others["inConflict"])["workOrderId"]);   // the rows of the page are not compared with themselves
        GridOverlaps.Mark(rule, page, others);
        Assert.Equal([true, false], page.Select(r => (bool)r["inConflict"]!));
        // the same list without paging: the filters of the user stay, the span of the page is added
        var request = Assert.Single(asked);
        Assert.Equal((1, int.MaxValue), (request.Page, request.PageSize));
        Assert.Equal(["status eq", "plannedStart lt", "plannedFinish gt"], request.Filters.Select(f => f.Field + " " + f.Op));
        Assert.Equal((Today.AddHours(11).ToString("s"), Today.AddHours(8).ToString("s")), (request.Filters[1].Value, request.Filters[2].Value));

        Assert.Empty(await GridOverlaps.OthersAsync(rule, page, 2, grid, "workOrderId", Read));   // the page is the whole list
        Assert.Empty(await GridOverlaps.OthersAsync(rule.Replace("all", "page"), page, 3, grid, "workOrderId", Read));
        Assert.Single(asked);

        string[] fields = ["AssignedEmployeeId", "PlannedStart", "PlannedFinish"];
        Assert.Empty(GridOverlaps.Validate(new JsonObject { ["overlaps"] = JsonNode.Parse(rule) }, fields, "WorkOrderId"));
        Assert.Contains(GridOverlaps.Validate(new JsonObject { ["overlaps"] = JsonNode.Parse(rule.Replace("all", "some")) }, fields, "WorkOrderId"), e => e.Pointer == "/overlaps/0/over");
    }

    // ---- the shipped sources

    /// <summary>A right: my work of a day is the work of the signed-in employee, whatever the address asks for.</summary>
    [Fact]
    public void My_work_shows_only_the_orders_of_the_signed_in_employee()
        => Assert.Equal("$userEmployee", (string?)Source("calendar-my-work")["where"]!["assigned-employee"]);

    [Fact]
    public void The_calendar_marks_late_work_and_a_double_booked_employee_and_names_the_row()
    {
        object? Shown(string column, params (string Name, object? Value)[] row)
        {
            var expression = (string)Source("maintenance-calendar-items")["computed"]!.AsArray().Single(c => (string?)c!["name"] == column)!["expression"]!;
            Assert.True(ExpressionCompiler.TryCompile(expression, out var compiled, out _, (IReadOnlyCollection<string>)["row"]));
            return compiled!.Evaluate(new ExpressionContext(new Dictionary<string, object?> { ["row"] = row.ToDictionary(r => r.Name, r => r.Value) }, Today));
        }
        Assert.Equal("overdue,conflict", Shown("flags", ("overdueCount", 1), ("inConflict", true)));
        Assert.Equal(("overdue", "conflict", ""), (Shown("flags", ("overdueCount", 1), ("inConflict", false)), Shown("flags", ("overdueCount", 0), ("inConflict", true)), Shown("flags", ("overdueCount", 0), ("inConflict", false))));
        Assert.Equal(("WO-1 - P-101", "WO-1"), (Shown("title", ("work-order-number", "WO-1"), ("tag", "P-101")), Shown("title", ("work-order-number", "WO-1"), ("tag", null))));
        Assert.Equal(("Mech - Ana A", "Ana A", "Mech"), (Shown("subtitle", ("team", "Mech"), ("employee", "Ana A")), Shown("subtitle", ("team", null), ("employee", "Ana A")), Shown("subtitle", ("team", "Mech"), ("employee", null))));
    }

    [Fact]
    public void Both_calendar_views_show_the_title_the_days_and_the_flags_of_an_order()
    {
        var views = ShippedDefinitions.Payload("page", "maintenance-calendar")["regions"]!["content"]!.AsArray().OfType<JsonObject>().Where(r => (string?)r["component"] == "data-view").ToList();
        Assert.Equal(2, views.Count);
        foreach (var view in views)
            Assert.Equal(("workOrderId", "title", "priority", "plannedStart", "plannedFinish", "flags"),
                ((string?)view["inputs"]!["fields"]!["id"], (string?)view["inputs"]!["fields"]!["title"], (string?)view["inputs"]!["fields"]!["badge"], (string?)view["inputs"]!["fields"]!["date"],
                    (string?)view["inputs"]!["fields"]!["end"], (string?)view["inputs"]!["fields"]!["flags"]));
    }
}
