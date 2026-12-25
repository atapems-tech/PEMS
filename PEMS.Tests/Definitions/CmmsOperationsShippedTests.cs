using System.Text.Json.Nodes;
using PEMS.Application.Common;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1): the CMMS operations dashboard and the maintenance backlog are data sources of the screens <c>core.cmms-operations</c> and <c>core.maintenance-backlog</c>;
/// CmmsOperationsService, its interface, its two DTOs and the seven operations of the area CmmsOperations are deleted. Spec tests of the measure rows of a total and of the rules the SHIPPED
/// sources keep: the statuses in their order and in the language of the reader, PM compliance, the emergency share, and the order and the default statuses of the backlog.
/// </summary>
public sealed class CmmsOperationsShippedTests
{
    private static JsonObject Source(string key) => (JsonObject)ShippedDefinitions.Payload("data-source", key)["parameters"]!;

    private static List<JsonObject> Measures(string key) => Source(key)["measures"]!.AsArray().OfType<JsonObject>().ToList();

    private static JsonObject Json(string json) => (JsonObject)JsonNode.Parse(json)!;

    // ---- measure rows of a total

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

    // ---- the shipped sources

    /// <summary>One row of totals as the source gives it: the counts of the database first, then the measures worked out from them.</summary>
    private static Dictionary<string, object?> Totals(string key, params (string Name, int Count)[] counts)
        => RecordAggregateProvider.Compute([counts.Select(c => (object?)c.Count).ToArray()], [], counts.Select((c, i) => new AggregateMeasure(c.Name, "sum", i)).ToList(),
            Measures(key).Where(m => (string?)m["fn"] == "expr").Select(m => new RecordAggregateProvider.DerivedMeasure((string)m["name"]!, "expr", "", null, (string)m["expr"]!)).ToList()).Single();

    [Theory]
    [InlineData("cmms-ops-wr-totals", "work.work-request")]
    [InlineData("cmms-ops-wr-status", "work.work-request")]
    [InlineData("cmms-ops-wo-totals", "work.work-order")]
    [InlineData("cmms-ops-wo-status", "work.work-order")]
    [InlineData("cmms-ops-pm", "work.work-order")]
    [InlineData("cmms-ops-type-summary", "work.work-order")]
    [InlineData("cmms-ops-types", "work.work-order")]
    public void The_shipped_dashboard_sources_are_totals_of_the_records(string key, string model)
    {
        Assert.Equal("record-aggregate", (string?)ShippedDefinitions.Payload("data-source", key)["provider"]);
        Assert.Equal(model, (string?)Source(key)["recordType"]);
        Assert.Empty(new RecordAggregateProvider(null!).ValidateParameters(Source(key)));
    }

    [Fact]
    public void The_lists_by_status_have_every_status_in_the_old_order_with_its_text_in_both_languages()
    {
        string?[] Labels(string key, string culture) => Measures(key).Select(m => m["label"] is JsonObject texts ? (string?)texts[culture] : (string?)m["label"]).ToArray();
        Assert.Equal(["Open", "Assigned", "In Progress", "On Hold", "Completed", "Closed", "Cancelled", "Rejected", "Critical & Open"], Labels("cmms-ops-wo-status", "en"));
        Assert.Equal(["Draft", "Submitted", "Under Review", "Approved", "Planned", "Converted", "Rejected", "Cancelled"], Labels("cmms-ops-wr-status", "en"));
        Assert.All(Labels("cmms-ops-wo-status", "fa").Concat(Labels("cmms-ops-wr-status", "fa")), text => Assert.False(string.IsNullOrWhiteSpace(text)));
        Assert.NotEqual("Open", Labels("cmms-ops-wo-status", "fa")[0]);
        Assert.All(["cmms-ops-wo-status", "cmms-ops-wr-status"], key => Assert.Null(Source(key)["measureRows"]!["skipZero"]));   // a status without rows is still a row
    }

    [Theory]
    [InlineData(8, 7, 1, 0, "READY", "87.5%")]
    [InlineData(5, 5, 0, 0, "READY", "100.0%")]
    [InlineData(3, 1, 1, 1, "PARTIAL", "33.3%")]
    [InlineData(2, 0, 0, 0, "INSUFFICIENT_DATA", "N/A")]
    [InlineData(0, 0, 0, 0, "NOT_READY", "N/A")]
    public void Pm_compliance_shows_one_decimal_and_the_status_of_the_old_rules(int total, int compliant, int late, int overdue, string status, string percent)
    {
        var row = Totals("cmms-ops-pm", ("total", total), ("compliantCount", compliant), ("completedLateCount", late), ("overdueCount", overdue), ("notYetDueCount", 0));
        Assert.Equal((status, percent), ((string?)row["dataStatus"], (string?)row["compliancePercent"]));
    }

    [Theory]
    [InlineData(6, 1, "READY", "16.7%")]
    [InlineData(0, 0, "NOT_READY", "N/A")]
    public void The_type_summary_gives_the_emergency_share(int total, int emergency, string status, string ratio)
    {
        var row = Totals("cmms-ops-type-summary", ("total", total), ("emergency", emergency));
        Assert.Equal((status, ratio), ((string?)row["dataStatus"], (string?)row["emergencyWorkRatio"]));
        Assert.Null(Source("cmms-ops-types")["where"]);   // an order that is not active counts too, as before
        Assert.True((bool)Source("cmms-ops-types")["measureRows"]!["skipZero"]! && (bool)Source("cmms-ops-types")["measureRows"]!["largestFirst"]!);
    }

    [Fact]
    public void The_backlog_is_the_open_work_by_due_date_then_critical_then_the_oldest_and_a_status_asked_for_takes_its_place()
    {
        var source = Source("maintenance-backlog-grid");
        Assert.Empty(new RecordGridProvider(null!).ValidateParameters(source));
        Assert.Equal(["row['due-date'] == null", "row['due-date']", "row.priority == 'Critical'"], source["orderBy"]!.AsArray().Select(o => (string?)o!["expression"]));
        Assert.True((bool)source["orderBy"]![2]!["desc"]!);
        Assert.Equal(["created-at"], EntityJson.Names(source["sort"]));
        var open = Assert.Single(source["where"]!["$when"]!.AsArray())!;
        Assert.Equal(("status", false), ((string?)open["param"], (bool)open["given"]!));   // the open statuses hold only while no status is asked for
        Assert.Equal(["Open", "Assigned", "InProgress", "OnHold"], EntityJson.Names(open["where"]!["status"]!["in"]));
        Assert.Equal(("param:status?", "param:priority?"), ((string?)source["where"]!["status"], (string?)source["where"]!["priority"]));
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
