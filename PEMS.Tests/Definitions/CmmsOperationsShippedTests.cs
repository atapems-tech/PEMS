using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Common;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1): the CMMS operations dashboard and the maintenance backlog are data sources of the screens <c>core.cmms-operations</c> and <c>core.maintenance-backlog</c>;
/// CmmsOperationsService, its interface, its two DTOs and the seven operations of the area CmmsOperations are deleted. Spec tests of the generic parts the job added (an expr measure and
/// measure rows of the entity aggregate, <c>whereUnless</c> of the entity grid) and of what the old service did, on the SHIPPED sources: the totals, the two lists by status in the
/// language of the reader, PM compliance, the maintenance type list and its summary, and the backlog (the open work first by due date, a status asked for in its place).
/// </summary>
public sealed class CmmsOperationsShippedTests
{
    private static readonly DateTime Today = DateTime.Today;

    private static readonly string[] AggregateKeys =
        ["cmms-ops-wr-totals", "cmms-ops-wo-totals", "cmms-ops-wr-status", "cmms-ops-wo-status", "cmms-ops-pm", "cmms-ops-type-summary", "cmms-ops-types"];

    private static JsonObject Source(string key) => (JsonObject)ShippedDefinitions.Payload("data-source", key)["parameters"]!;

    private static List<JsonObject> Measures(string key) => Source(key)["measures"]!.AsArray().OfType<JsonObject>().ToList();

    private static JsonObject Json(string json) => (JsonObject)JsonNode.Parse(json)!;

    // ---- an expr measure of the entity aggregate

    [Fact]
    public void An_expr_measure_is_checked_and_reads_the_measures_before_it()
    {
        Assert.Null(AggregateExpressions.Check(Json("""{ "name": "share", "fn": "expr", "expr": "measures.total == 0 ? null : measures.late / measures.total" }"""), 2));
        Assert.Equal("/measures/2/expr", AggregateExpressions.Check(Json("""{ "name": "share", "fn": "expr", "expr": "row.total + " }"""), 2)!.Pointer);
        Assert.Equal("/measures/2/expr", AggregateExpressions.Check(Json("""{ "name": "share", "fn": "expr" }"""), 2)!.Pointer);
        Assert.Equal("/measures/2", AggregateExpressions.Check(Json("""{ "name": "share", "fn": "expr", "expr": "measures.total", "where": { "Status": "Open" } }"""), 2)!.Pointer);

        var measures = new[]
        {
            Json("""{ "name": "total", "fn": "count" }"""),
            Json("""{ "name": "share", "fn": "expr", "expr": "measures.total == 0 ? null : round(measures.late * 100 / measures.total, 1)" }"""),
            Json("""{ "name": "shown", "fn": "expr", "expr": "isEmpty(measures.share) ? 'none' : text(measures.share) + '%'" }"""),
        };
        var rows = new List<Dictionary<string, object?>> { new() { ["total"] = 8, ["late"] = 3 }, new() { ["total"] = 0, ["late"] = 0 } };
        AggregateExpressions.Apply(rows, measures, Today);
        Assert.Equal((37.5m, "37.5%"), ((decimal)rows[0]["share"]!, (string?)rows[0]["shown"]));
        Assert.Null(rows[1]["share"]);
        Assert.Equal("none", (string?)rows[1]["shown"]);
        Assert.Equal(8, (int)rows[0]["total"]!);   // a plain measure is left as it was
    }

    [Fact]
    public void The_entity_aggregate_accepts_an_expr_measure_and_refuses_a_wrong_one()
    {
        var provider = new EntityAggregateProvider(null!, EntityCatalog.Default());
        Assert.Empty(provider.ValidateParameters(Json("""{ "entity": "WorkOrder", "measures": [ { "name": "n", "fn": "count" }, { "name": "twice", "fn": "expr", "expr": "measures.n * 2" } ] }""")));
        Assert.Contains(provider.ValidateParameters(Json("""{ "entity": "WorkOrder", "measures": [ { "name": "n", "fn": "count" }, { "name": "twice", "fn": "expr", "expr": "values.n * 2" } ] }""")),
            e => e.Pointer == "/measures/1/expr");
    }

    // ---- measure rows of the entity aggregate

    [Fact]
    public void Measure_rows_are_checked()
    {
        JsonObject P(string rows, string? groupBy = null, string label = "\"Open\"")
        {
            var p = Json("""{ "entity": "WorkOrder", "measures": [ { "name": "open", "fn": "count" } ] }""");
            p["measureRows"] = JsonNode.Parse(rows);
            p["measures"]![0]!["label"] = JsonNode.Parse(label);
            if (groupBy is not null) p["groupBy"] = groupBy;
            return p;
        }
        Assert.Empty(AggregateMeasureRows.Validate(P("""{ "label": "name", "value": "count", "skipZero": true, "largestFirst": false }""")));
        Assert.Empty(AggregateMeasureRows.Validate(P("""{ "label": "name", "value": "count" }""", label: """{ "en": "Open", "fa": "x" }""")));
        Assert.Contains(AggregateMeasureRows.Validate(P("""{ "label": "name", "value": "name" }""")), e => e.Pointer == "/measureRows");
        Assert.Contains(AggregateMeasureRows.Validate(P("""{ "label": "Name", "value": "count" }""")), e => e.Pointer == "/measureRows");
        Assert.Contains(AggregateMeasureRows.Validate(P("""{ "label": "name", "value": "count", "skipZero": "yes" }""")), e => e.Pointer == "/measureRows");
        Assert.Contains(AggregateMeasureRows.Validate(P("""{ "label": "name", "value": "count", "other": 1 }""")), e => e.Pointer == "/measureRows");
        Assert.Contains(AggregateMeasureRows.Validate(P("""[ "name", "count" ]""")), e => e.Pointer == "/measureRows");
        Assert.Contains(AggregateMeasureRows.Validate(P("""{ "label": "name", "value": "count" }""", groupBy: "Status")), e => e.Pointer == "/measureRows");
        Assert.Contains(AggregateMeasureRows.Validate(P("""{ "label": "name", "value": "count" }""", label: "7")), e => e.Pointer == "/measures/0/label");
        Assert.Contains(AggregateMeasureRows.Validate(P("""{ "label": "name", "value": "count" }""", label: """{ "en": "" }""")), e => e.Pointer == "/measures/0/label");
    }

    [Fact]
    public void Measure_rows_give_one_row_per_measure_with_its_label_in_the_language_of_the_reader()
    {
        var measures = new[]
        {
            Json("""{ "name": "open", "fn": "count", "label": { "en": "Open", "fa": "باز" } }"""),
            Json("""{ "name": "held", "fn": "count", "label": "On hold" }"""),
            Json("""{ "name": "closed", "fn": "count" }"""),
            Json("""{ "name": "late", "fn": "count", "label": { "en": "Late" } }"""),
        };
        var totals = new Dictionary<string, object?> { ["open"] = 2, ["held"] = 0, ["closed"] = 5, ["late"] = 2 };
        var plain = Json("""{ "label": "name", "value": "count" }""");

        var rows = AggregateMeasureRows.Rows(totals, measures, plain, "fa-IR");
        Assert.Equal(["باز", "On hold", "closed", "Late"], rows.Select(r => (string?)r["name"]));   // the language, a plain text, the name, English when the language is missing
        Assert.Equal([2, 0, 5, 2], rows.Select(r => (int)r["count"]!));
        Assert.Equal("Open", (string?)AggregateMeasureRows.Rows(totals, measures, plain, "en")[0]["name"]);
        Assert.Equal("Open", (string?)AggregateMeasureRows.Rows(totals, measures, plain, null)[0]["name"]);

        var sorted = AggregateMeasureRows.Rows(totals, measures, Json("""{ "label": "name", "value": "count", "skipZero": true, "largestFirst": true }"""), "en");
        Assert.Equal(["closed", "Open", "Late"], sorted.Select(r => (string?)r["name"]));   // zero left out; equal values keep the order of the definition
    }

    [Fact]
    public void The_grid_sorts_filters_and_pages_the_measure_rows()
    {
        var shape = Json("""{ "label": "name", "value": "count" }""");
        List<Dictionary<string, object?>> Rows() => [new() { ["name"] = "Open", ["count"] = 2 }, new() { ["name"] = "On hold", ["count"] = 0 }, new() { ["name"] = "Closed", ["count"] = 5 }];
        GridRequest Ask(params (string Key, string Value)[] query) => GridRequest.FromQuery(query.Select(q => new KeyValuePair<string, string?>(q.Key, q.Value)));
        string?[] Names((IReadOnlyList<object> Items, int Total) page) => page.Items.Cast<Dictionary<string, object?>>().Select(r => (string?)r["name"]).ToArray();

        var all = AggregateMeasureRows.Page(Rows(), shape, Ask());
        Assert.Equal(["Open", "On hold", "Closed"], Names(all));   // the order of the definition when the grid asks for none
        Assert.Equal(3, all.Total);
        Assert.Equal(["Closed", "Open", "On hold"], Names(AggregateMeasureRows.Page(Rows(), shape, Ask(("sort", "-count")))));
        Assert.Equal(["On hold"], Names(AggregateMeasureRows.Page(Rows(), shape, Ask(("f.name", "contains:hold")))));
        Assert.Equal(["Closed"], Names(AggregateMeasureRows.Page(Rows(), shape, Ask(("f.count", "eq:5")))));
        Assert.Equal(["On hold"], Names(AggregateMeasureRows.Page(Rows(), shape, Ask(("q", "hold")))));
        var second = AggregateMeasureRows.Page(Rows(), shape, Ask(("page", "2"), ("pageSize", "2")));
        Assert.Equal(["Closed"], Names(second));
        Assert.Equal(3, second.Total);
        Assert.True(AggregateMeasureRows.IsColumn(shape, "Name") && AggregateMeasureRows.IsColumn(shape, "count") && !AggregateMeasureRows.IsColumn(shape, "status"));
    }

    // ---- whereUnless of the entity grid

    [Fact]
    public void Where_unless_is_checked_and_holds_while_the_request_does_not_give_the_parameter()
    {
        var workOrders = EntityCatalog.Default().Get("WorkOrder")!;
        JsonObject P(string unless) => new() { ["whereUnless"] = JsonNode.Parse(unless) };
        Assert.Empty(EntityWhereUnless.Validate(workOrders, P("""{ "status": { "Status": { "in": ["Open", "Assigned"] } } }"""), null));
        Assert.Empty(EntityWhereUnless.Validate(workOrders, new JsonObject(), null));
        Assert.Contains(EntityWhereUnless.Validate(workOrders, P("""[ "status" ]"""), null), e => e.Pointer == "/whereUnless");
        Assert.Contains(EntityWhereUnless.Validate(workOrders, P("""{ }"""), null), e => e.Pointer == "/whereUnless");
        Assert.Contains(EntityWhereUnless.Validate(workOrders, P("""{ "status": { } }"""), null), e => e.Pointer == "/whereUnless/status");
        Assert.Contains(EntityWhereUnless.Validate(workOrders, P("""{ "status": { "Status": "param:other" } }"""), null), e => e.Pointer == "/whereUnless/status");
        Assert.Contains(EntityWhereUnless.Validate(workOrders, P("""{ "status": { "NoSuchField": "x" } }"""), null), e => e.Pointer.StartsWith("/whereUnless/status", StringComparison.Ordinal));

        const string where = """{"IsActive":true}""";
        const string unless = """{ "status": { "Status": { "in": ["Open", "Assigned"] } } }""";
        Assert.Equal(where, EntityWhereUnless.Apply(where, null, _ => null));
        Assert.Equal(where, EntityWhereUnless.Apply(where, unless, name => name == "status" ? "Closed" : null));   // the request names a status: nothing is added
        var added = Json(EntityWhereUnless.Apply(where, unless, _ => " ")!);
        Assert.True((bool)added["IsActive"]!);
        Assert.Equal(["Open", "Assigned"], added["Status"]!["in"]!.AsArray().Select(v => (string?)v));
        Assert.Equal("""{"Status":{"in":["Open","Assigned"]}}""", EntityWhereUnless.Apply(null, unless, _ => null));
        Assert.Equal(["Status"], EntityWhereUnless.Names(unless));
        Assert.Empty(EntityWhereUnless.Names(null));
    }

    // ---- the shipped sources

    [Fact]
    public void The_shipped_dashboard_sources_are_valid_entity_aggregates()
    {
        var provider = new EntityAggregateProvider(null!, EntityCatalog.Default());
        foreach (var key in AggregateKeys)
        {
            Assert.Equal("entity-aggregate", (string?)ShippedDefinitions.Payload("data-source", key)["provider"]);
            Assert.Empty(provider.ValidateParameters(Source(key)));
        }
    }

    [Fact]
    public void The_shipped_backlog_source_is_a_valid_entity_grid_of_work_orders()
    {
        Assert.Equal("entity", (string?)ShippedDefinitions.Payload("data-source", "maintenance-backlog-grid")["provider"]);
        Assert.Equal("WorkOrder", (string?)Source("maintenance-backlog-grid")["entity"]);
        Assert.Empty(new EntityGridProvider(null!, EntityCatalog.Default()).ValidateParameters(Source("maintenance-backlog-grid")));
    }

    private static async Task<IServiceScopeFactory> SeedAsync(Action<PEMSDbContext> fill)
    {
        var db = "cmms-ops-" + Guid.NewGuid();
        var scopes = new ServiceCollection().AddScoped(_ => PemsDbContextFactory.CreateInMemory(db)).AddSingleton<IDefinitionAccess>(new OpenDefinitionAccess())
            .AddSingleton<ICurrentUserContext>(new FakeCurrentUserContext { EmployeeId = 7, UserId = 1 }).BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        using var ctx = PemsDbContextFactory.CreateInMemory(db);
        fill(ctx);
        // the context stamps the created date of a new row with now: the dates the rows were given are set again after the insert
        var created = ctx.WorkOrders.Local.ToDictionary(w => w, w => w.CreatedDate);
        await ctx.SaveChangesAsync();
        foreach (var (order, date) in created) order.CreatedDate = date;
        await ctx.SaveChangesAsync();
        return scopes;
    }

    private static int _nextId;

    private static WorkOrder Wo(string status, string priority = "Medium", DateTime? due = null, DateTime? created = null, string type = "Corrective", int? plan = null, DateTime? completed = null, bool active = true)
    {
        var id = Interlocked.Increment(ref _nextId);
        return new WorkOrder
        {
            WorkOrderId = id, WorkOrderNumber = "WO-" + id, EquipmentId = 1, WorkOrderType = type, Priority = priority, Status = status, DueDate = due, CreatedDate = created ?? Today.AddDays(-5),
            MaintenancePlanId = plan, CompletionDate = completed, IsActive = active
        };
    }

    private static WorkRequest Wr(string status, bool active = true)
    {
        var id = Interlocked.Increment(ref _nextId);
        return new WorkRequest { WorkRequestId = id, RequestNumber = "WR-" + id, Title = "Test", RequestedById = 1, RequestedDate = Today, Priority = "Medium", Status = status, IsActive = active };
    }

    private static Dictionary<string, string?> Parameters(string key)
        => Source(key).ToDictionary(x => x.Key, x => (string?)(x.Value is JsonValue v && v.TryGetValue<string>(out var s) ? s : x.Value!.ToJsonString()));

    private static GridRequest Grid((string Name, string Value)[] filters) => GridRequest.FromQuery(filters.Select(f => new KeyValuePair<string, string?>("f." + f.Name, f.Value)));

    private static async Task<List<Dictionary<string, object?>>> AggregateAsync(IServiceScopeFactory scopes, string key, string culture = "en")
    {
        var request = new GridDataRequest(Grid([]), culture, ["Viewer"], "x", Parameters(key));
        return (await new EntityAggregateProvider(scopes, EntityCatalog.Default()).QueryAsync(request, CancellationToken.None)).Items.Cast<Dictionary<string, object?>>().ToList();
    }

    private static async Task<List<Dictionary<string, object?>>> BacklogAsync(IServiceScopeFactory scopes, params (string Name, string Value)[] filters)
    {
        var request = new GridDataRequest(Grid(filters), "en", ["Viewer"], "x", Parameters("maintenance-backlog-grid"));
        return (await new EntityGridProvider(scopes, EntityCatalog.Default()).QueryAsync(request, CancellationToken.None)).Items.Cast<Dictionary<string, object?>>().ToList();
    }

    private static int Int(object? value) => Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture);

    private static Task<IServiceScopeFactory> SeedStatusesAsync() => SeedAsync(ctx =>
    {
        var past = DateTime.Now.AddDays(-5);
        var future = DateTime.Now.AddDays(5);
        ctx.WorkOrders.AddRange(
            Wo("Open", priority: "Critical", due: past),      // overdue, critical and open
            Wo("Open", due: future),
            Wo("Assigned", due: past),                        // overdue
            Wo("InProgress"),                                 // no due date: never overdue
            Wo("OnHold", priority: "Critical"),               // critical and open
            Wo("Completed", priority: "Critical", due: past), // done: neither overdue nor critical and open
            Wo("Closed"), Wo("Closed"), Wo("Closed"),
            Wo("Cancelled"),
            Wo("Rejected"),
            Wo("Open", due: past, active: false));            // not active: never counted
        ctx.WorkRequests.AddRange(Wr("Draft"), Wr("Draft"), Wr("Submitted"), Wr("UnderReview"), Wr("Approved"), Wr("Planned"), Wr("Converted"), Wr("Rejected"), Wr("Cancelled"), Wr("Draft", active: false));
    });

    [Fact]
    public async Task The_totals_count_the_active_requests_and_orders_the_requests_that_wait_and_the_open_orders_past_their_due_date()
    {
        var scopes = await SeedStatusesAsync();

        var requests = Assert.Single(await AggregateAsync(scopes, "cmms-ops-wr-totals"));
        Assert.Equal((9, 3), (Int(requests["workRequestTotal"]), Int(requests["workRequestPendingAction"])));   // submitted, under review, approved: not draft, not planned
        var orders = Assert.Single(await AggregateAsync(scopes, "cmms-ops-wo-totals"));
        Assert.Equal((11, 2), (Int(orders["workOrderTotal"]), Int(orders["workOrderOverdue"])));

        var empty = await SeedAsync(_ => { });
        Assert.Equal(0, Int(Assert.Single(await AggregateAsync(empty, "cmms-ops-wr-totals"))["workRequestTotal"]));
        Assert.Equal(0, Int(Assert.Single(await AggregateAsync(empty, "cmms-ops-wo-totals"))["workOrderOverdue"]));
    }

    [Fact]
    public async Task The_lists_by_status_have_every_status_in_the_old_order_with_its_text_and_its_count()
    {
        var scopes = await SeedStatusesAsync();

        var orders = await AggregateAsync(scopes, "cmms-ops-wo-status");
        Assert.Equal(["Open", "Assigned", "In Progress", "On Hold", "Completed", "Closed", "Cancelled", "Rejected", "Critical & Open"], orders.Select(r => (string?)r["name"]));
        Assert.Equal([2, 1, 1, 1, 1, 3, 1, 1, 2], orders.Select(r => Int(r["count"])));

        var requests = await AggregateAsync(scopes, "cmms-ops-wr-status");
        Assert.Equal(["Draft", "Submitted", "Under Review", "Approved", "Planned", "Converted", "Rejected", "Cancelled"], requests.Select(r => (string?)r["name"]));
        Assert.Equal([2, 1, 1, 1, 1, 1, 1, 1], requests.Select(r => Int(r["count"])));

        // a Persian reader gets the Persian text of each status (the text of the definition); a row without one keeps its one text
        var persian = await AggregateAsync(scopes, "cmms-ops-wo-status", "fa");
        var labels = Measures("cmms-ops-wo-status").Select(m => m["label"] is JsonObject texts ? (string?)texts["fa"] : (string?)m["label"]).ToList();
        Assert.Equal(labels, persian.Select(r => (string?)r["name"]));
        Assert.NotEqual("Open", labels[0]);
        Assert.Equal("Critical & Open", labels[8]);
        Assert.All(Measures("cmms-ops-wr-status"), m => Assert.False(string.IsNullOrWhiteSpace((string?)m["label"]!["fa"])));

        // a status without rows is still a row
        var empty = await AggregateAsync(await SeedAsync(_ => { }), "cmms-ops-wr-status");
        Assert.Equal(8, empty.Count);
        Assert.All(empty, r => Assert.Equal(0, Int(r["count"])));
    }

    [Fact]
    public async Task Pm_compliance_counts_the_orders_of_plans_by_day_and_gives_the_percent_and_the_data_status()
    {
        var scopes = await SeedAsync(ctx => ctx.WorkOrders.AddRange(
            Wo("Completed", plan: 1, due: Today.AddDays(1), completed: Today),                  // compliant
            Wo("Closed", plan: 1, due: Today, completed: Today.AddHours(23)),                   // compliant: the same day
            Wo("Completed", plan: 1, due: Today.AddDays(-3), completed: Today.AddDays(-1)),     // completed late
            Wo("Open", plan: 1, due: Today.AddDays(-1).AddHours(18)),                           // overdue
            Wo("Open", plan: 1, due: Today),                                                    // due today: not yet due
            Wo("InProgress", plan: 1, due: Today.AddDays(1)),                                   // not yet due
            Wo("Cancelled", plan: 1, due: Today.AddDays(-1)),                                   // cancelled: no state
            Wo("Open", plan: 1),                                                                // no due date: no state
            Wo("Completed", plan: 1, due: Today.AddDays(-1)),                                   // no completion date: no state
            Wo("Open", due: Today.AddDays(-1))));                                               // not from a plan: not counted

        var row = Assert.Single(await AggregateAsync(scopes, "cmms-ops-pm"));
        Assert.Equal((2, 1, 1, 2), (Int(row["compliantCount"]), Int(row["completedLateCount"]), Int(row["overdueCount"]), Int(row["notYetDueCount"])));
        Assert.Equal(("PARTIAL", "50.0%"), ((string?)row["dataStatus"], (string?)row["compliancePercent"]));   // 2 of 4 that reached a state; fewer than 5

        var none = Assert.Single(await AggregateAsync(await SeedAsync(_ => { }), "cmms-ops-pm"));
        Assert.Equal(("NOT_READY", "N/A", 0), ((string?)none["dataStatus"], (string?)none["compliancePercent"], Int(none["compliantCount"])));
    }

    [Theory]
    [InlineData(8, 7, 1, 0, "READY", "87.5%")]
    [InlineData(5, 5, 0, 0, "READY", "100.0%")]
    [InlineData(3, 1, 1, 1, "PARTIAL", "33.3%")]
    [InlineData(2, 0, 0, 0, "INSUFFICIENT_DATA", "N/A")]
    [InlineData(0, 0, 0, 0, "NOT_READY", "N/A")]
    public void Pm_compliance_shows_one_decimal_and_the_status_of_the_old_rules(int total, int compliant, int late, int overdue, string status, string percent)
    {
        var row = new Dictionary<string, object?> { ["total"] = total, ["compliantCount"] = compliant, ["completedLateCount"] = late, ["overdueCount"] = overdue, ["notYetDueCount"] = 0 };
        AggregateExpressions.Apply([row], Measures("cmms-ops-pm"), Today);
        Assert.Equal((status, percent), ((string?)row["dataStatus"], (string?)row["compliancePercent"]));
    }

    [Fact]
    public async Task The_type_list_has_the_types_with_orders_the_largest_first_and_the_summary_the_emergency_share()
    {
        var scopes = await SeedAsync(ctx => ctx.WorkOrders.AddRange(
            Wo("Open", type: "Preventive"), Wo("Open", type: "Corrective"), Wo("Closed", type: "Corrective"), Wo("Open", type: "Corrective", active: false),   // an order that is not active counts too, as before
            Wo("Open", type: "Emergency"), Wo("Open", type: "Overhaul")));

        var types = await AggregateAsync(scopes, "cmms-ops-types");
        Assert.Equal([("Corrective", 3), ("Preventive", 1), ("Emergency", 1), ("Other", 1)], types.Select(r => ((string)r["name"]!, Int(r["count"]))));
        var summary = Assert.Single(await AggregateAsync(scopes, "cmms-ops-type-summary"));
        Assert.Equal(("READY", "16.7%"), ((string?)summary["dataStatus"], (string?)summary["emergencyWorkRatio"]));

        var empty = await SeedAsync(_ => { });
        Assert.Empty(await AggregateAsync(empty, "cmms-ops-types"));
        var none = Assert.Single(await AggregateAsync(empty, "cmms-ops-type-summary"));
        Assert.Equal(("NOT_READY", "N/A"), ((string?)none["dataStatus"], (string?)none["emergencyWorkRatio"]));
    }

    [Fact]
    public async Task The_backlog_is_the_open_work_by_due_date_then_critical_then_the_oldest_and_a_status_asked_for_takes_its_place()
    {
        var due = Today.AddDays(3);
        var ids = new Dictionary<string, int>();
        var scopes = await SeedAsync(ctx =>
        {
            ctx.Equipments.Add(new Equipment { EquipmentId = 1, TagNumber = "P-101", Name = "P-101", EquipmentType = "Pump", Description = "Feed pump", IsActive = true });
            ctx.Teams.Add(new Team { TeamId = 3, Code = "MECH", Name = "Mech", MaintenanceGroupId = 1, IsActive = true });
            ctx.Employees.Add(new Employee { EmployeeId = 7, FirstName = "Ana", LastName = "A", DepartmentId = 5, IsActive = true });
            WorkOrder Add(string name, WorkOrder order) { ids[name] = order.WorkOrderId; ctx.WorkOrders.Add(order); return order; }
            var first = Add("late", Wo("Open", due: Today.AddDays(-2), created: Today.AddDays(-10)));
            first.AssignedEmployeeId = 7;
            first.AssignedTeamId = 3;
            Add("normal", Wo("InProgress", due: due, created: Today.AddDays(-6)));
            Add("critical", Wo("Assigned", priority: "Critical", due: due, created: Today.AddDays(-4)));
            Add("noDue", Wo("OnHold", created: Today.AddDays(-1)));
            Add("noDueCritical", Wo("Open", priority: "Critical", created: Today.AddDays(-8)));
            Add("done", Wo("Completed", due: Today.AddDays(-1)));
            Add("inactive", Wo("Open", active: false));
        });

        var rows = await BacklogAsync(scopes);
        Assert.Equal([ids["late"], ids["critical"], ids["normal"], ids["noDueCritical"], ids["noDue"]], rows.Select(r => Int(r["workOrderId"])));
        var late = rows[0];
        Assert.Equal(("WO-" + ids["late"], "P-101", "Feed pump", "Ana A", "Mech"),
            ((string?)late["workOrderNumber"], (string?)late["equipmentTagNumber"], (string?)late["equipmentDescription"], (string?)late["assignedEmployeeName"], (string?)late["assignedTeamName"]));
        Assert.Equal((true, 10), ((bool)late["isOverdue"]!, Int(late["ageDays"])));
        Assert.Equal((false, 4), ((bool)rows[1]["isOverdue"]!, Int(rows[1]["ageDays"])));
        Assert.Null(rows[1]["assignedEmployeeName"]);
        Assert.Equal(("Corrective", "Critical", "Assigned"), ((string?)rows[1]["workOrderType"], (string?)rows[1]["priority"], (string?)rows[1]["status"]));

        // a status asked for replaces the open statuses; a priority narrows them
        Assert.Equal([ids["done"]], (await BacklogAsync(scopes, ("status", "Completed"))).Select(r => Int(r["workOrderId"])));
        Assert.Equal([ids["critical"], ids["noDueCritical"]], (await BacklogAsync(scopes, ("priority", "Critical"))).Select(r => Int(r["workOrderId"])));
        Assert.Equal(5, (await BacklogAsync(scopes, ("status", ""))).Count);   // an empty status is no status
    }

    [Fact]
    public void The_pages_read_the_sources_of_their_screen_and_the_old_code_is_gone()
    {
        foreach (var screen in new[] { "core.cmms-operations", "core.maintenance-backlog" })
        {
            var payload = ShippedDefinitions.ContainerPayload("screen", screen);
            var sources = (JsonObject)payload["sources"]!;
            Assert.All(sources, s => Assert.NotEqual("operation", (string?)s.Value!["payload"]!["provider"]));
            var asked = System.Text.RegularExpressions.Regex.Matches(payload["pages"]!.ToJsonString(), "\"/d/([a-z0-9-]+)").Select(m => m.Groups[1].Value).Distinct().ToList();
            Assert.NotEmpty(asked);
            Assert.All(asked, key => Assert.True(sources.ContainsKey(key), key));
            Assert.All(sources, s => Assert.Contains(s.Key, asked));
        }
        var record = ShippedDefinitions.ContainerPayload("screen", "core.cmms-operations")["pages"]!["cmms-operations"]!["payload"]!["regions"]!["content"]!.AsArray().OfType<JsonObject>()
            .Single(r => (string?)r["id"] == "pm");
        var given = Measures("cmms-ops-pm").Select(m => (string?)m["name"]).ToList();
        Assert.All(record["inputs"]!["fields"]!.AsArray(), f => Assert.Contains((string?)f!["key"], given));

        var web = typeof(EntityGridProvider).Assembly;
        var application = typeof(ICurrentUserContext).Assembly;
        Assert.Null(web.GetType("PEMS.Web.Functions.Work.CmmsOperationsReads"));
        Assert.Null(typeof(PEMSDbContext).Assembly.GetType("PEMS.Persistence.Services.CmmsOperationsService"));
        Assert.Null(application.GetType("PEMS.Application.Interfaces.ICmmsOperationsService"));
        Assert.Null(application.GetType("PEMS.Application.DTOs.CmmsOperationsDashboardDto"));
        Assert.Null(application.GetType("PEMS.Application.DTOs.MaintenanceBacklogItemDto"));
        var operations = OperationCatalog.Scan(typeof(PemsOperationAttribute).Assembly);
        foreach (var action in new[] { "Totals", "WorkRequestsByStatus", "WorkOrdersByStatus", "PmCompliance", "TypeBreakdown", "TypeSummary", "Backlog" })
            Assert.Null(operations.Get("CmmsOperations", action));
    }
}
