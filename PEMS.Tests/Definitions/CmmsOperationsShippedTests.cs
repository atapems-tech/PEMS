using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250: the measure rows of a total, and the figures of the maintenance operations dashboard: PM compliance and the emergency share.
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
    [InlineData(8, 7, 1, 0, "READY", "87.5%")]
    [InlineData(5, 5, 0, 0, "READY", "100.0%")]
    [InlineData(3, 1, 1, 1, "PARTIAL", "33.3%")]
    [InlineData(2, 0, 0, 0, "INSUFFICIENT_DATA", "N/A")]
    [InlineData(0, 0, 0, 0, "NOT_READY", "N/A")]
    public void Pm_compliance_shows_one_decimal_and_says_how_complete_its_data_is(int total, int compliant, int late, int overdue, string status, string percent)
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
    }

    [Fact]
    public void Every_figure_the_page_shows_of_the_planned_work_is_given_by_its_source()
    {
        var pages = ShippedDefinitions.ContainerPayload("screen", "work.cmms-operations")["pages"]!;
        var record = pages["cmms-operations"]!["payload"]!["regions"]!.AsObject().SelectMany(r => r.Value!.AsArray()).OfType<JsonObject>().Single(r => (string?)r["id"] == "pm");
        var given = Measures("cmms-ops-pm").Select(m => (string?)m["name"]).ToList();
        Assert.All(record["inputs"]!["fields"]!.AsArray(), f => Assert.Contains(f is JsonObject field ? (string?)field["key"] : (string?)f, given));
    }
}
