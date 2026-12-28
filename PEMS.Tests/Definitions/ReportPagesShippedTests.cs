using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1087: the engineering, work order, procurement and operations reports are definitions over the generic aggregate, record and rows-pipeline sources; no report service of them is left in C#.</summary>
public sealed class ReportPagesShippedTests
{
    private static JsonObject Source(string key) => ShippedDefinitions.Payload("data-source", key).AsObject();
    private static JsonObject Parameters(string key) => Source(key)["parameters"]!.AsObject();
    private static JsonArray Content(string report) => ShippedDefinitions.Payload("page", "report-" + report)["regions"]!["content"]!.AsArray();

    [Theory]
    [InlineData("engineering", "EngineeringDocuments.View", 6)]
    [InlineData("cmms", "WorkOrder.View", 6)]
    [InlineData("procurement", "ProcurementPackage.View", 10)]
    [InlineData("operations", "Production.View", 9)]
    public void Each_tile_reads_a_column_of_the_first_row_of_a_shipped_source_that_asks_for_the_right_of_the_report(string report, string permission, int tiles)
    {
        var bindings = Content(report).Select(c => c!["bindings"]?["record"]).OfType<JsonObject>().Where(b => b["map"] is not null).ToList();

        Assert.Equal(tiles, bindings.Count);
        foreach (var binding in bindings)
        {
            var key = binding["source"]!.GetValue<string>()["/d/".Length..].Split('?')[0];
            Assert.True(binding["first"]!.GetValue<bool>());
            Assert.Equal(permission, Source(key)["permission"]!.GetValue<string>());
            Assert.Contains($"\"{binding["map"]!["value"]!.GetValue<string>()}\"", Parameters(key).ToJsonString());   // a measure or a computed column of that name
        }
    }

    [Theory]   // SCRUM-1383: the page says why a custom range shows nothing
    [InlineData("CustomRange", "2026-01-01", "2026-01-31", "", "")]
    [InlineData("CustomRange", "2026-01-01", "", "true", "")]
    [InlineData("CustomRange", null, null, "true", "")]
    [InlineData("CustomRange", "2026-02-01", "2026-01-31", "", "true")]
    [InlineData("Month", "2026-02-01", "", "", "")]
    [InlineData(null, null, null, "", "")]
    public async Task A_custom_range_without_both_days_or_in_the_wrong_order_is_told(string? type, string? from, string? to, string incomplete, string reversed)
    {
        var parameters = Parameters("report-operations-period")["steps"]![0]!["parameters"]!.AsObject();
        Assert.Empty(new ValuesComputeStep().ValidateParameters(parameters));
        var outcome = await new ValuesComputeStep().ExecuteAsync(new ActionInvocation(new Dictionary<string, string?> { ["type"] = type, ["from"] = from, ["to"] = to }, "en", [], "tester", parameters, null, null), default);
        Assert.Equal((incomplete, reversed), (outcome.Returned!["incomplete"], outcome.Returned["reversed"]));

        var notices = Content("operations").Single(c => (string?)c!["id"] == "report-operations-notice")!["inputs"]!["notices"]!.AsArray();
        Assert.Equal(["incomplete", "reversed"], notices.Select(n => (string)n!["when"]!));
        Assert.All(notices, n => Assert.True(Parameters("report-operations-period")["row"]!.AsObject().ContainsKey((string)n!["when"]!)));
    }

    [Theory]
    [InlineData("engineering")]
    [InlineData("cmms")]
    [InlineData("procurement")]
    [InlineData("operations")]
    [InlineData("correspondence")]
    public void No_source_of_the_reports_runs_an_operation(string report)
    {
        var sources = ShippedDefinitions.All("data-source").Where(d => d.Key.StartsWith($"report-{report}-", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(sources);
        Assert.All(sources, s => Assert.DoesNotContain("\"operation\"", ShippedDefinitions.Text("data-source", s.Key)));
    }

    [Theory]
    [InlineData("report-engineering-totals")]
    [InlineData("report-engineering-issued-by-month")]
    [InlineData("report-cmms-totals")]
    [InlineData("report-cmms-spare-cost")]
    [InlineData("report-procurement-totals")]
    [InlineData("report-procurement-orders")]
    [InlineData("report-procurement-chart-by-vendor")]
    [InlineData("report-operations-output")]
    [InlineData("report-operations-target")]
    public void The_aggregates_pass_the_check_of_their_provider(string key)
        => Assert.Empty(new RecordAggregateProvider(null!).ValidateParameters(Parameters(key).DeepClone().AsObject()));

    [Fact]
    public void A_production_target_holds_the_target_only()   // the actual figure and the difference are worked out by report-operations-totals, never stored
        => Assert.DoesNotContain(typeof(PEMS.Domain.Entities.ProductionTarget).GetProperties().Select(p => p.Name), name => name is "ActualQuantity" or "Variance" or "AchievementPercentage");

    [Fact]
    public void The_figures_of_the_procurement_chain_follow_the_packages_the_filters_keep()
    {
        foreach (var key in new[] { "requisitions", "quotations", "tenders", "bids", "contracts", "orders", "ntps" })
        {
            var where = Parameters("report-procurement-" + key)["where"]!.ToJsonString();
            Assert.Contains("supply.procurement-package", where);
            foreach (var asked in new[] { "param:projectId?", "param:disciplineId?", "param:fromDate?", "param:toDate?" }) Assert.Contains(asked, where);
        }
    }

    [Fact]
    public void Output_loss_and_target_of_the_operations_report_read_the_same_period()
    {
        var output = Parameters("report-operations-output")["where"]!["transaction-date"]!.ToJsonString();

        Assert.Contains("\"period\"", output);
        Assert.Equal(output, Parameters("report-operations-loss")["where"]!["transaction-date"]!.ToJsonString());
        Assert.Equal(output, Parameters("report-operations-target")["where"]!["target-date"]!.ToJsonString());
        // no target in the period: no variance, instead of the whole output as one
        var computed = Parameters("report-operations-totals")["stages"]!.AsArray().Single(s => s!["compute"] is not null)!["compute"]!;
        Assert.StartsWith("row.target == 0 ? null", computed["VarianceQuantity"]!.GetValue<string>());
        // the figures whose business meaning is not decided stay out
        Assert.DoesNotContain("Gross", computed.ToJsonString());
        Assert.DoesNotContain("Net", computed.ToJsonString());
    }

    [Fact]
    public void The_pipeline_names_every_column_of_its_table()
    {
        var parameters = Parameters("report-procurement-pipeline-grid");
        var names = parameters["lookups"]!.AsArray().SelectMany(l => new[] { l!["name"]!.GetValue<string>() }.Concat((l["columns"] as JsonObject ?? []).Select(c => c.Key)))
            .Concat(parameters["counts"]!.AsArray().Select(c => c!["name"]!.GetValue<string>())).Concat(parameters["computed"]!.AsArray().Select(c => c!["name"]!.GetValue<string>()))
            .Concat(parameters["as"]!.AsObject().Select(a => a.Key)).ToHashSet();
        var table = Content("procurement").Single(c => c!["id"]!.GetValue<string>() == "report-procurement-pipeline")!["inputs"]!;

        Assert.All(table["columns"]!.AsArray(), c => Assert.Contains(c!["key"]!.GetValue<string>(), names));
    }
}
