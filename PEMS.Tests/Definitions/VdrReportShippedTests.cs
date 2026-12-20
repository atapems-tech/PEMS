using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (E6, Vdr): the VDR report page and the Vdr section of the executive dashboard are definitions over the generic aggregate (record-aggregate with a month bucket, path wheres on the
/// parent item), the home widget is a data source named after the widget key; no Vdr report service, DTO or dashboard section is left in C#.
/// </summary>
public sealed class VdrReportShippedTests
{
    private static readonly DateTime Now = new(2026, 12, 20, 10, 0, 0);

    private static IReadOnlyList<DefinitionFieldError> Check(string parameters) => new RecordAggregateProvider(null!).ValidateParameters((JsonObject)JsonNode.Parse(parameters)!);

    private static string Root => Path.GetFullPath(Path.Combine(ShippedDefinitions.Folder, "..", "..", ".."));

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
        Assert.Empty(Check("{ \"recordType\": \"a.b\", \"groupBy\": \"d\", \"bucket\": \"month\", \"months\": 12, " + measures + " }"));
        Assert.Contains(Check("{ \"recordType\": \"a.b\", \"groupBy\": \"d\", \"bucket\": \"week\", " + measures + " }"), e => e.Pointer == "/bucket");
        Assert.Contains(Check("{ \"recordType\": \"a.b\", \"bucket\": \"month\", " + measures + " }"), e => e.Pointer == "/bucket");   // no group field
        Assert.Contains(Check("{ \"recordType\": \"a.b\", \"groupBy\": [\"d\", \"e\"], \"bucket\": \"month\", " + measures + " }"), e => e.Pointer == "/bucket");
        Assert.Contains(Check("{ \"recordType\": \"a.b\", \"groupBy\": \"d\", \"months\": 12, " + measures + " }"), e => e.Pointer == "/months");   // months needs the bucket
        Assert.Contains(Check("{ \"recordType\": \"a.b\", \"groupBy\": \"d\", \"bucket\": \"month\", \"months\": 0, " + measures + " }"), e => e.Pointer == "/months");
    }

    // ------------------------------------------------------------------ the report page

    private static readonly string[] ReportSources = ["report-vdr-totals", "report-vdr-submission-totals", "report-vdr-chart-submissions-by-month", "report-vdr-chart-by-workflow-status", "report-vdr-chart-by-review-category", "report-vdr-top-vendors"];

    [Fact]
    public void Every_source_of_the_report_page_is_a_checked_aggregate_over_the_vdr_models_and_no_report_operation_is_named()
    {
        foreach (var key in ReportSources)
        {
            var payload = ShippedDefinitions.Payload("data-source", key);
            Assert.Equal("record-aggregate", payload["provider"]!.GetValue<string>());
            Assert.Equal("VDR.View", payload["permission"]!.GetValue<string>());
            var parameters = payload["parameters"]!.AsObject();
            Assert.Contains(parameters["recordType"]!.GetValue<string>(), new[] { "vdr.item", "vdr.submission" });
            Assert.Empty(Check(parameters.ToJsonString()));
        }
        Assert.False(ShippedDefinitions.Exists("data-source", "report-vdr-grid"));
        var page = ShippedDefinitions.Text("page", "report-vdr");
        Assert.DoesNotContain("\"Report\"", page);
        Assert.DoesNotContain("report-vdr-grid", page);
    }

    [Fact]
    public void The_submission_sources_read_the_parent_item_through_a_path_and_the_months_through_the_bucket()
    {
        var months = ShippedDefinitions.Payload("data-source", "report-vdr-chart-submissions-by-month")["parameters"]!.AsObject();
        Assert.Equal("month", months["bucket"]!.GetValue<string>());
        Assert.Equal(12, months["months"]!.GetValue<int>());
        Assert.Equal("vendor-issued-date", months["groupBy"]!.GetValue<string>());
        foreach (var key in new[] { "report-vdr-submission-totals", "report-vdr-chart-submissions-by-month", "report-vdr-chart-by-review-category" })
        {
            var where = ShippedDefinitions.Payload("data-source", key)["parameters"]!["where"]!.AsObject();
            Assert.True(where.ContainsKey("vdr-item.is-active"), key);
            Assert.Equal("param:projectId?", where["vdr-item.project"]!.GetValue<string>());
            Assert.Equal("param:fromDate?", where["vdr-item.created-at"]!["gte"]!.GetValue<string>());
        }
        var vendors = ShippedDefinitions.Payload("data-source", "report-vdr-top-vendors")["parameters"]!.AsObject();
        Assert.Equal(10, vendors["limit"]!.GetValue<int>());
        Assert.Equal("vendor", vendors["groupBy"]!.GetValue<string>());
    }

    [Fact]
    public void The_six_tiles_read_the_first_row_of_the_two_total_sources()
    {
        var text = ShippedDefinitions.Text("page", "report-vdr");
        foreach (var tile in new[] { "TotalItems", "ClosedCount", "UnderReviewCount", "PendingResubmissionCount", "OverdueCount" })
            Assert.Contains($"/d/report-vdr-totals?", text[text.IndexOf($"\"kpi-{tile}\"", StringComparison.Ordinal)..][..1200]);
        var submissions = text[text.IndexOf("\"kpi-TotalSubmissions\"", StringComparison.Ordinal)..][..1200];
        Assert.Contains("/d/report-vdr-submission-totals?", submissions);
    }

    // ------------------------------------------------------------------ the executive dashboard section and the home widget

    [Fact]
    public void The_dashboard_vdr_section_is_declared_in_the_definition_over_shipped_sources_with_translated_texts()
    {
        var island = ShippedDefinitions.Payload("page", "executive-dashboard")["regions"]!["content"]![0]!["inputs"]!.AsObject();
        var sections = JsonNode.Parse(island["values"]!["sections"]!.GetValue<string>())!.AsArray();
        var vdr = Assert.Single(sections)!.AsObject();
        Assert.Equal("Vdr", vdr["key"]!.GetValue<string>());
        foreach (var total in vdr["totals"]!.AsArray()) Assert.True(ShippedDefinitions.Exists("data-source", total!["source"]!.GetValue<string>()));
        Assert.True(ShippedDefinitions.Exists("data-source", vdr["series"]!["source"]!.GetValue<string>()));
        var i18n = island["i18n"]!.AsObject();
        foreach (var attention in vdr["attention"]!.AsArray()) Assert.True(i18n.ContainsKey("Exec_Attn_" + attention!["key"]!.GetValue<string>()));
        Assert.All(new[] { vdr["title"]!.GetValue<string>(), vdr["subtitle"]!.GetValue<string>(), vdr["defaultLabel"]!.GetValue<string>() }, k => Assert.True(i18n.ContainsKey(k), k));
        var numbers = vdr["totals"]!.AsArray().SelectMany(t => t!["fields"]!.AsObject().Select(f => f.Key)).ToHashSet();
        Assert.All(vdr["attention"]!.AsArray().Select(a => a!["number"]!.GetValue<string>()).Concat(new[] { vdr["showWhen"]!.GetValue<string>() }), n => Assert.Contains(n, numbers));
    }

    [Fact]
    public void The_home_widget_is_the_data_source_named_after_its_key()
    {
        Assert.True(ShippedDefinitions.Exists("data-source", "widget-vdrsummary"));
        var parameters = ShippedDefinitions.Payload("data-source", "widget-vdrsummary")["parameters"]!.AsObject();
        Assert.Empty(Check(parameters.ToJsonString()));
        Assert.Equal("count", parameters["measures"]![0]!["name"]!.GetValue<string>());   // IDefinedReads.CountAsync reads the column count
    }

    [Fact]
    public void No_vdr_report_service_dto_dashboard_section_or_widget_is_left_in_code()
    {
        foreach (var gone in new[] { "PEMS.Web/Functions/Workspace/VDRReportService.cs", "PEMS.Application/Interfaces/IVDRReportService.cs", "PEMS.Application/DTOs/VDRReportDto.cs" })
            Assert.False(File.Exists(Path.Combine(Root, gone)), gone);
        foreach (var file in new[] { "PEMS.Web/Functions/Workspace/ExecutiveDashboardService.cs", "PEMS.Web/Functions/Workspace/ExecutiveDashboard.cs", "PEMS.Web/Functions/Workspace/ReportReads.cs", "PEMS.Web/Functions/Workspace/Home.cs", "PEMS.Application/DTOs/ExecutiveDashboardDtos.cs" })
            Assert.DoesNotContain("vdr", File.ReadAllText(Path.Combine(Root, file)), StringComparison.OrdinalIgnoreCase);
        foreach (var file in Directory.EnumerateFiles(Path.Combine(Root, "frontend", "dashboards", "src"), "*.ts*", SearchOption.AllDirectories))
            Assert.DoesNotContain("vdr", File.ReadAllText(file), StringComparison.OrdinalIgnoreCase);
    }
}
