using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250: the month bucket of record-aggregate, the right of the VDR report and the VDR section of the executive dashboard.
/// The tiles of the report page are in <see cref="ReportPagesShippedTests"/>.
/// </summary>
public sealed class VdrReportShippedTests
{
    private static readonly DateTime Now = new(2026, 12, 20, 10, 0, 0);

    private static IReadOnlyList<DefinitionFieldError> Check(string parameters) => new RecordAggregateProvider(null!).ValidateParameters((JsonObject)JsonNode.Parse(parameters)!);

    // ------------------------------------------------------------------ the month bucket of record-aggregate

    [Fact]
    public void A_month_bucket_keeps_the_last_months_each_present_and_leaves_out_rows_without_a_date()
    {
        object?[][] rows = [[new DateTime(2026, 12, 3)], [new DateTime(2026, 12, 19)], [new DateTime(2026, 10, 1)], [new DateTime(2025, 1, 1)], [null]];

        var grouped = RecordAggregateProvider.Compute(rows, ["issued"], [new AggregateMeasure("number", "count", null)], [], null, new RecordAggregateProvider.MonthBucket(4, Now));

        Assert.Equal(["2026-09", "2026-10", "2026-11", "2026-12"], grouped.Select(r => (string)r["issued"]!));
        Assert.Equal([0, 1, 0, 2], grouped.Select(r => Convert.ToInt32(r["number"])));   // a month without rows counts 0; the row of 2025 and the one without a date are outside
    }

    [Fact]
    public void A_month_bucket_without_a_window_gives_the_months_that_have_rows_oldest_first()
    {
        object?[][] rows = [[new DateTime(2026, 12, 3)], [new DateTime(2026, 2, 3)]];

        var grouped = RecordAggregateProvider.Compute(rows, ["issued"], [new AggregateMeasure("number", "count", null)], [], null, new RecordAggregateProvider.MonthBucket(null, Now));

        Assert.Equal(["2026-02", "2026-12"], grouped.Select(r => (string)r["issued"]!));
    }

    [Fact]
    public void The_bucket_and_months_inputs_are_checked()
    {
        const string measures = "\"measures\": [ { \"name\": \"n\", \"fn\": \"count\" } ]";
        Assert.Empty(Check("{ \"model\": \"a.b\", \"groupBy\": \"d\", \"bucket\": \"month\", \"months\": 12, " + measures + " }"));
        Assert.Contains(Check("{ \"model\": \"a.b\", \"groupBy\": \"d\", \"bucket\": \"week\", " + measures + " }"), e => e.Pointer == "/bucket");
        Assert.Contains(Check("{ \"model\": \"a.b\", \"bucket\": \"month\", " + measures + " }"), e => e.Pointer == "/bucket");   // no group field
        Assert.Contains(Check("{ \"model\": \"a.b\", \"groupBy\": [\"d\", \"e\"], \"bucket\": \"month\", " + measures + " }"), e => e.Pointer == "/bucket");
        Assert.Contains(Check("{ \"model\": \"a.b\", \"groupBy\": \"d\", \"months\": 12, " + measures + " }"), e => e.Pointer == "/months");   // months needs the bucket
        Assert.Contains(Check("{ \"model\": \"a.b\", \"groupBy\": \"d\", \"bucket\": \"month\", \"months\": 0, " + measures + " }"), e => e.Pointer == "/months");
    }

    [Theory]
    [InlineData("report-vdr-totals")]
    [InlineData("report-vdr-submission-totals")]
    [InlineData("report-vdr-chart-submissions-by-month")]
    [InlineData("report-vdr-chart-by-workflow-status")]
    [InlineData("report-vdr-chart-by-review-category")]
    [InlineData("report-vdr-top-vendors")]
    public void Each_source_of_the_report_asks_the_view_right(string source) => Assert.Equal("VDR.View", (string?)ShippedDefinitions.Payload("data-source", source)["permission"]);

    [Fact]
    public void The_vdr_section_of_the_dashboard_reads_sources_texts_and_numbers_that_exist()
    {
        var island = ShippedDefinitions.Payload("page", "executive-dashboard")["regions"]!["content"]![0]!["inputs"]!.AsObject();
        var sections = JsonNode.Parse(island["values"]!["sections"]!.GetValue<string>())!.AsArray();
        var vdr = Assert.Single(sections)!.AsObject();
        foreach (var total in vdr["totals"]!.AsArray()) Assert.True(ShippedDefinitions.Exists("data-source", total!["source"]!.GetValue<string>()));
        Assert.True(ShippedDefinitions.Exists("data-source", vdr["series"]!["source"]!.GetValue<string>()));
        var i18n = island["i18n"]!.AsObject();
        foreach (var attention in vdr["attention"]!.AsArray()) Assert.True(i18n.ContainsKey("Exec_Attn_" + attention!["key"]!.GetValue<string>()));
        Assert.All(new[] { vdr["title"]!.GetValue<string>(), vdr["subtitle"]!.GetValue<string>(), vdr["defaultLabel"]!.GetValue<string>() }, k => Assert.True(i18n.ContainsKey(k), k));
        var numbers = vdr["totals"]!.AsArray().SelectMany(t => t!["fields"]!.AsObject().Select(f => f.Key)).ToHashSet();
        Assert.All(vdr["attention"]!.AsArray().Select(a => a!["number"]!.GetValue<string>()).Concat(new[] { vdr["showWhen"]!.GetValue<string>() }), n => Assert.Contains(n, numbers));
    }
}
