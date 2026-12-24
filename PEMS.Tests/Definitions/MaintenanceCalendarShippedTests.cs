using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1): the maintenance calendar reads are entity grids of the screens <c>core.calendar-my-work</c> and <c>core.maintenance-calendar</c>; CmmsCalendarService, its
/// interface and DTOs and the operations CalendarPage.MyWork, WorkOrderPage.CalendarItems and WorkOrderPage.CalendarUnscheduled are deleted. Spec tests of the generic parts the job added
/// (the day operators of a fixed where, the overlap column, a computed column over read-time columns) and of what the old service did, on the SHIPPED sources: my work of a day (today by
/// default, my own rows, by start, the conflict mark), the calendar window with its title, subtitle and flags, and the unscheduled list (critical first, then the oldest).
/// </summary>
public sealed class MaintenanceCalendarShippedTests
{
    private static readonly DateTime Today = DateTime.Today;

    private static JsonObject Source(string key) => (JsonObject)ShippedDefinitions.Payload("data-source", key)["parameters"]!;

    private static readonly EntityRegistration WorkOrders = EntityCatalog.Default().Get("WorkOrder")!;

    // ---- the day operators of a fixed where

    [Fact]
    public void A_day_is_today_today_moved_by_days_or_a_date()
    {
        Assert.Equal(Today, EntityFilterDays.Day("$today", Today));
        Assert.Equal(Today, EntityFilterDays.Day("", Today));
        Assert.Equal(Today.AddDays(364), EntityFilterDays.Day("$today+364d", Today));
        Assert.Equal(Today.AddDays(-90), EntityFilterDays.Day("$today-90d", Today));
        Assert.Equal(new DateTime(2026, 11, 20), EntityFilterDays.Day("2026-11-20T15:30:00", Today));
        Assert.Null(EntityFilterDays.Day("$today+d", Today));
        Assert.Null(EntityFilterDays.Day("$today7d", Today));
        Assert.Null(EntityFilterDays.Day("tomorrow", Today));
    }

    [Fact]
    public void The_day_operators_are_checked_and_become_comparisons_with_the_ends_of_the_day()
    {
        JsonObject Where(string json) => (JsonObject)JsonNode.Parse(json)!;
        Assert.Empty(EntityFilters.Validate(WorkOrders, Where("""{ "PlannedStart": { "beforeDayEnd": "param:date?" }, "PlannedFinish": { "afterDayStart": "$today-90d" } }"""), "/where", allowParams: true));
        Assert.Contains(EntityFilters.Validate(WorkOrders, Where("""{ "Status": { "beforeDayEnd": "$today" } }"""), "/where"), e => e.Pointer == "/where/Status/beforeDayEnd");
        Assert.Contains(EntityFilters.Validate(WorkOrders, Where("""{ "PlannedStart": { "beforeDayEnd": "soon" } }"""), "/where"), e => e.Pointer == "/where/PlannedStart/beforeDayEnd");
        Assert.Contains(EntityFilters.Validate(WorkOrders, Where("""{ "PlannedStart": { "beforeDayEnd": "param:date" } }"""), "/where"), e => e.Pointer == "/where/PlannedStart/beforeDayEnd");   // no parameters here

        var filters = EntityFilters.FromWhere(Where("""{ "PlannedStart": { "beforeDayEnd": "2026-11-20" }, "PlannedFinish": { "afterDayStart": "2026-11-20" } }"""));
        Assert.Equal([("PlannedStart", "lt", new DateTime(2026, 11, 21)), ("PlannedFinish", "gt", new DateTime(2026, 11, 20))], filters.Select(f => (f.Field, f.Op, DateTime.Parse(f.Value, System.Globalization.CultureInfo.InvariantCulture))));

        // a missing optional parameter is today (the condition stays); a given one is the day asked
        var where = Where("""{ "PlannedStart": { "beforeDayEnd": "param:date?" } }""");
        Assert.Equal("$today", (string?)EntityFilters.BindParams(where, _ => null)!["PlannedStart"]!["beforeDayEnd"]);
        Assert.Equal("$today", (string?)EntityFilters.BindParams(where, _ => " ")!["PlannedStart"]!["beforeDayEnd"]);
        Assert.Equal("2026-11-20", (string?)EntityFilters.BindParams(where, _ => "2026-11-20")!["PlannedStart"]!["beforeDayEnd"]);
    }

    // ---- the overlap column and the computed column over read-time columns

    [Fact]
    public void An_overlap_column_names_fields_of_the_source_and_marks_the_rows_that_overlap_for_the_same_value()
    {
        string[] fields = ["AssignedEmployeeId", "PlannedStart", "PlannedFinish", "Status"];
        JsonObject P(string overlaps) => new() { ["overlaps"] = JsonNode.Parse(overlaps) };
        const string rule = """[ { "name": "inConflict", "by": "AssignedEmployeeId", "start": "PlannedStart", "end": "PlannedFinish", "except": { "Status": ["Cancelled"] } } ]""";
        Assert.Empty(EntityGridColumns.Validate(P(rule), fields, "WorkOrderId"));
        Assert.Contains(EntityGridColumns.Validate(P("""{ "name": "x" }"""), fields, "WorkOrderId"), e => e.Pointer == "/overlaps");
        Assert.Contains(EntityGridColumns.Validate(P("""[ { "name": "status", "by": "AssignedEmployeeId", "start": "PlannedStart", "end": "PlannedFinish" } ]"""), fields, "WorkOrderId"), e => e.Pointer == "/overlaps/0/name");
        Assert.Contains(EntityGridColumns.Validate(P("""[ { "name": "c", "by": "AssignedEmployeeId", "start": "PlannedStart" } ]"""), fields, "WorkOrderId"), e => e.Pointer == "/overlaps/0");
        Assert.Contains(EntityGridColumns.Validate(P("""[ { "name": "c", "by": "AssignedTeamId", "start": "PlannedStart", "end": "PlannedFinish" } ]"""), fields, "WorkOrderId"), e => e.Pointer == "/overlaps/0/by");
        Assert.Contains(EntityGridColumns.Validate(P("""[ { "name": "c", "by": "AssignedEmployeeId", "start": "PlannedStart", "end": "PlannedFinish", "except": { "Priority": ["Low"] } } ]"""), fields, "WorkOrderId"), e => e.Pointer == "/overlaps/0/except/Priority");

        Dictionary<string, object?> Row(int? employee, int from, int to, string status = "Open")
            => new() { ["assignedEmployeeId"] = employee, ["plannedStart"] = Today.AddHours(from), ["plannedFinish"] = Today.AddHours(to), ["status"] = status };
        var rows = new List<Dictionary<string, object?>> { Row(7, 8, 10), Row(7, 9, 11), Row(7, 11, 12), Row(8, 9, 10), Row(7, 8, 12, "Cancelled"), Row(null, 8, 12) };
        EntityGridColumns.Overlaps(rule, rows);
        Assert.Equal([true, true, false, false, false, false], rows.Select(r => (bool)r["inConflict"]!));

        Assert.Equal(["tag", "full", "n", "inConflict"], EntityGridColumns.Names(new JsonObject
        {
            ["lookups"] = JsonNode.Parse("""[ { "name": "tag" } ]"""), ["labels"] = JsonNode.Parse("""[ { "name": "full" } ]"""), ["counts"] = JsonNode.Parse("""[ { "name": "n" } ]"""), ["overlaps"] = JsonNode.Parse(rule)
        }));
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

        var others = await EntityGridOverlaps.OthersAsync(rule, page, 3, grid, "workOrderId", Read);
        Assert.Equal(3, Assert.Single(others["inConflict"])["workOrderId"]);   // the rows of the page are not compared with themselves
        EntityGridColumns.Overlaps(rule, page, others);
        Assert.Equal([true, false], page.Select(r => (bool)r["inConflict"]!));
        // the same list without paging: the filters of the user stay, the span of the page is added
        var request = Assert.Single(asked);
        Assert.Equal((1, int.MaxValue), (request.Page, request.PageSize));
        Assert.Equal(["status eq", "plannedStart lt", "plannedFinish gt"], request.Filters.Select(f => f.Field + " " + f.Op));
        Assert.Equal((Today.AddHours(11).ToString("s"), Today.AddHours(8).ToString("s")), (request.Filters[1].Value, request.Filters[2].Value));

        Assert.Empty(await EntityGridOverlaps.OthersAsync(rule, page, 2, grid, "workOrderId", Read));   // the page is the whole list
        Assert.Empty(await EntityGridOverlaps.OthersAsync(rule.Replace("all", "page"), page, 3, grid, "workOrderId", Read));
        Assert.Single(asked);

        string[] fields = ["AssignedEmployeeId", "PlannedStart", "PlannedFinish"];
        Assert.Empty(EntityGridColumns.Validate(new JsonObject { ["overlaps"] = JsonNode.Parse(rule) }, fields, "WorkOrderId"));
        Assert.Contains(EntityGridColumns.Validate(new JsonObject { ["overlaps"] = JsonNode.Parse(rule.Replace("all", "some")) }, fields, "WorkOrderId"), e => e.Pointer == "/overlaps/0/over");
    }

    // ---- the shipped sources

    [Theory]
    [InlineData("calendar-my-work")]
    [InlineData("maintenance-calendar-items")]
    [InlineData("maintenance-calendar-unscheduled")]
    public void The_shipped_source_is_a_valid_entity_grid_of_work_orders(string key)
    {
        Assert.Equal("entity", (string?)ShippedDefinitions.Payload("data-source", key)["provider"]);
        Assert.Equal("WorkOrder", (string?)Source(key)["entity"]);
        Assert.Empty(new EntityGridProvider(null!, EntityCatalog.Default()).ValidateParameters(Source(key)));
    }

    private static async Task<IServiceScopeFactory> SeedAsync(int? employeeOfTheUser)
    {
        var db = "cal-" + Guid.NewGuid();
        var scopes = new ServiceCollection().AddScoped(_ => PemsDbContextFactory.CreateInMemory(db)).AddSingleton<IDefinitionAccess>(new OpenDefinitionAccess())
            .AddSingleton<ICurrentUserContext>(new FakeCurrentUserContext { EmployeeId = employeeOfTheUser, UserId = 1 }).BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        using var ctx = PemsDbContextFactory.CreateInMemory(db);
        ctx.Equipments.Add(new Equipment { EquipmentId = 1, TagNumber = "P-101", Name = "P-101", EquipmentType = "Pump", Description = "Feed pump", IsActive = true });
        ctx.Teams.Add(new Team { TeamId = 3, Code = "MECH", Name = "Mech", MaintenanceGroupId = 1, IsActive = true });
        ctx.Employees.Add(new Employee { EmployeeId = 7, FirstName = "Ana", LastName = "A", DepartmentId = 5, IsActive = true });
        WorkOrder Wo(int id, int? employee, DateTime? start, DateTime? finish, string status = "Open", string priority = "Medium", int? team = null, int? discipline = null, DateTime? created = null) => new()
        {
            WorkOrderId = id, WorkOrderNumber = "WO-" + id, EquipmentId = 1, WorkOrderType = "Corrective", Priority = priority, Status = status, AssignedEmployeeId = employee, AssignedTeamId = team,
            PlannedStart = start, PlannedFinish = finish, ResponsibleDisciplineId = discipline, IsActive = true, CreatedDate = created ?? Today.AddDays(-5)
        };
        ctx.WorkOrders.AddRange(
            Wo(1, 7, Today.AddHours(13), Today.AddHours(15), team: 3),                       // mine, today, overlaps 2
            Wo(2, 7, Today.AddHours(8), Today.AddHours(14)),                                 // mine, today, overlaps 1
            Wo(3, 7, Today.AddDays(-1).AddHours(8), Today.AddDays(-1).AddHours(9)),          // mine, yesterday, open: overdue
            Wo(4, 8, Today.AddHours(8), Today.AddHours(9)),                                  // another employee's
            Wo(5, 7, Today.AddHours(9), Today.AddHours(16), status: "Cancelled"),            // mine, today, cancelled: no conflict from it
            Wo(6, 7, Today.AddDays(-200), Today.AddDays(-199)),                              // before the calendar window
            Wo(10, null, null, null, status: "Assigned", discipline: 2, created: Today.AddDays(-3)),
            Wo(11, null, null, null, status: "Assigned", priority: "Critical", discipline: 2, created: Today.AddDays(-1)),
            Wo(12, null, null, null, status: "Assigned", discipline: 2, created: Today.AddDays(-9), team: 3),
            Wo(13, null, null, null, status: "Assigned"),                                     // no responsible discipline: not offered
            Wo(14, null, null, null, status: "Open", discipline: 2));                         // not assigned yet: not offered
        await ctx.SaveChangesAsync();
        // the context stamps the created date of a new row with now: the dates the order is tested with are set after the insert
        foreach (var (id, daysAgo) in new[] { (10, 3), (11, 1), (12, 9) }) ctx.WorkOrders.Local.First(w => w.WorkOrderId == id).CreatedDate = Today.AddDays(-daysAgo);
        await ctx.SaveChangesAsync();
        return scopes;
    }

    /// <summary>One page of one row of the source.</summary>
    private static async Task<List<Dictionary<string, object?>>> RowsAsync(IServiceScopeFactory scopes, string key, int page)
    {
        var request = new GridDataRequest(GridRequest.FromQuery([new("page", page.ToString(System.Globalization.CultureInfo.InvariantCulture)), new("pageSize", "1")]), "en", ["Viewer"], "x",
            Source(key).ToDictionary(x => x.Key, x => (string?)(x.Value is JsonValue v && v.TryGetValue<string>(out var s) ? s : x.Value!.ToJsonString())));
        return (await new EntityGridProvider(scopes, EntityCatalog.Default()).QueryAsync(request, CancellationToken.None)).Items.Cast<Dictionary<string, object?>>().ToList();
    }

    private static async Task<List<Dictionary<string, object?>>> RowsAsync(IServiceScopeFactory scopes, string key, params (string Name, string Value)[] filters)
    {
        var request = new GridDataRequest(GridRequest.FromQuery(filters.Select(f => new KeyValuePair<string, string?>("f." + f.Name, f.Value))), "en", ["Viewer"], "x",
            Source(key).ToDictionary(x => x.Key, x => (string?)(x.Value is JsonValue v && v.TryGetValue<string>(out var s) ? s : x.Value!.ToJsonString())));
        return (await new EntityGridProvider(scopes, EntityCatalog.Default()).QueryAsync(request, CancellationToken.None)).Items.Cast<Dictionary<string, object?>>().ToList();
    }

    [Fact]
    public async Task My_work_is_my_planned_work_of_today_by_start_with_the_tag_the_team_and_the_conflict_mark()
    {
        var rows = await RowsAsync(await SeedAsync(7), "calendar-my-work");

        Assert.Equal(["WO-2", "WO-5", "WO-1"], rows.Select(r => (string?)r["workOrderNumber"]));
        Assert.Equal(["!", "", "!"], rows.Select(r => (string?)r["conflict"]));   // the cancelled one neither gets nor causes a conflict
        Assert.Equal(("P-101", "Feed pump", "Mech"), ((string?)rows[2]["equipment"], (string?)rows[2]["description"], (string?)rows[2]["team"]));
        Assert.Equal(1, Convert.ToInt32(rows[2]["workOrderId"]));
    }

    [Fact]
    public async Task My_work_of_a_given_day_is_that_day_and_a_user_without_an_employee_sees_nothing()
    {
        var scopes = await SeedAsync(7);
        Assert.Equal(["WO-3"], (await RowsAsync(scopes, "calendar-my-work", ("date", Today.AddDays(-1).ToString("yyyy-MM-dd")))).Select(r => (string?)r["workOrderNumber"]));
        Assert.Equal(3, (await RowsAsync(scopes, "calendar-my-work", ("date", ""))).Count);   // an empty day is today
        Assert.Empty(await RowsAsync(await SeedAsync(null), "calendar-my-work"));
    }

    [Fact]
    public async Task The_calendar_gives_the_work_of_its_window_with_title_subtitle_and_the_overdue_and_conflict_flags()
    {
        var scopes = await SeedAsync(7);
        var rows = (await RowsAsync(scopes, "maintenance-calendar-items")).ToDictionary(r => (string)r["workOrderNumber"]!);

        Assert.Equal(["WO-1", "WO-2", "WO-3", "WO-4", "WO-5"], rows.Keys.Order());   // WO-6 is before the window, the unscheduled ones have no plan
        Assert.Equal("WO-1 - P-101", (string?)rows["WO-1"]["title"]);
        Assert.Equal("Mech - Ana A", (string?)rows["WO-1"]["subtitle"]);
        Assert.Equal("Ana A", (string?)rows["WO-2"]["subtitle"]);
        Assert.Equal("", (string?)rows["WO-4"]["subtitle"]);   // employee 8 is not a row: no name, no team
        Assert.Equal("overdue", (string?)rows["WO-3"]["flags"]);
        Assert.Equal("", (string?)rows["WO-5"]["flags"]);   // cancelled: never overdue, never in conflict
        Assert.Contains("conflict", (string?)rows["WO-1"]["flags"]);
        Assert.Contains("conflict", (string?)rows["WO-2"]["flags"]);
        Assert.Equal("Mech", (string?)rows["WO-1"]["team"]);

        // SCRUM-1350: a page of one row knows the conflict with a row of another page
        var second = Assert.Single(await RowsAsync(scopes, "maintenance-calendar-items", 2));
        Assert.Equal("WO-2", (string?)second["workOrderNumber"]);
        Assert.Contains("conflict", (string?)second["flags"]);

        // the filters of the page are parameters of the where; an empty one filters nothing
        Assert.Equal(["WO-4"], (await RowsAsync(scopes, "maintenance-calendar-items", ("employeeId", "8"), ("teamId", ""))).Select(r => (string?)r["workOrderNumber"]));
        Assert.Equal(["WO-5"], (await RowsAsync(scopes, "maintenance-calendar-items", ("status", "Cancelled"))).Select(r => (string?)r["workOrderNumber"]));
    }

    [Fact]
    public async Task The_unscheduled_list_is_the_assigned_work_with_a_discipline_and_no_plan_critical_first_then_the_oldest()
    {
        var scopes = await SeedAsync(7);
        var rows = await RowsAsync(scopes, "maintenance-calendar-unscheduled");

        Assert.Equal(["WO-11", "WO-12", "WO-10"], rows.Select(r => (string?)r["workOrderNumber"]));
        Assert.Equal(("P-101", "Mech"), ((string?)rows[1]["equipment"], (string?)rows[1]["team"]));
        Assert.Equal(["WO-12"], (await RowsAsync(scopes, "maintenance-calendar-unscheduled", ("teamId", "3"))).Select(r => (string?)r["workOrderNumber"]));
        Assert.Null(Source("maintenance-calendar-unscheduled")["limit"]);   // SCRUM-1384: every row, paged
    }

    [Fact]
    public void The_pages_bind_the_names_the_sources_give_and_the_old_code_is_gone()
    {
        JsonNode Screen(string key) => JsonNode.Parse(System.IO.File.ReadAllText(System.IO.Path.Combine(ShippedDefinitions.Folder, "screen", "core", key + ".json")))!["payload"]!["pages"]!;
        var views = Screen("core.maintenance-calendar")["maintenance-calendar"]!["payload"]!["regions"]!["content"]!.AsArray().OfType<JsonObject>().Where(r => (string?)r["component"] == "data-view").ToList();
        Assert.Equal(2, views.Count);
        foreach (var view in views)
            Assert.Equal(("workOrderId", "title", "priority", "plannedStart", "plannedFinish", "flags"),
                ((string?)view["inputs"]!["fields"]!["id"], (string?)view["inputs"]!["fields"]!["title"], (string?)view["inputs"]!["fields"]!["badge"], (string?)view["inputs"]!["fields"]!["date"],
                    (string?)view["inputs"]!["fields"]!["end"], (string?)view["inputs"]!["fields"]!["flags"]));

        var web = typeof(EntityGridProvider).Assembly;
        Assert.Null(web.GetType("PEMS.Web.Functions.Work.CmmsCalendarService"));
        Assert.Null(web.GetType("PEMS.Web.Functions.Work.CalendarFunctions"));
        Assert.Null(typeof(ICurrentUserContext).Assembly.GetType("PEMS.Application.Interfaces.ICmmsCalendarService"));
    }
}
