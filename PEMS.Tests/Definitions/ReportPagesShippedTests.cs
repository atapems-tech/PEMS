using System.Text.Json.Nodes;
using PEMS.Application.Expressions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1087: the engineering, work order, procurement, operations and VDR reports: every tile and column is given by its source under the right of the report,
/// a custom range that shows nothing is told, and the figures of a period belong to the same days.
/// </summary>
public sealed class ReportPagesShippedTests
{
    private static JsonObject Source(string key) => ShippedDefinitions.Payload("data-source", key).AsObject();
    private static JsonObject Parameters(string key) => Source(key)["parameters"]!.AsObject();
    private static JsonArray Content(string report) => ShippedDefinitions.Payload("page", "report-" + report)["regions"]!["content"]!.AsArray();

    [Theory]
    [InlineData("engineering", "EngineeringDocuments.View")]
    [InlineData("cmms", "WorkOrder.View")]
    [InlineData("procurement", "ProcurementPackage.View")]
    [InlineData("operations", "Production.View")]
    [InlineData("vdr", "VDR.View")]
    public void Each_tile_reads_a_column_of_the_first_row_of_a_shipped_source_that_asks_for_the_right_of_the_report(string report, string permission)
    {
        var bindings = Content(report).Select(c => c!["bindings"]?["record"]).OfType<JsonObject>().Where(b => b["map"] is not null).ToList();

        Assert.NotEmpty(bindings);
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
        var outcome = await new ValuesComputeStep().ExecuteAsync(new ActionInvocation(new Dictionary<string, string?> { ["type"] = type, ["from"] = from, ["to"] = to }, "en", [], "tester", parameters, null, null), default);
        Assert.Equal((incomplete, reversed), (outcome.Returned!["incomplete"], outcome.Returned["reversed"]));
    }

    [Fact]
    public void Output_loss_and_target_of_the_operations_report_read_the_same_period()
    {
        var output = Parameters("report-operations-output")["where"]!["transaction-date"]!.ToJsonString();

        Assert.Contains("\"period\"", output);
        Assert.Equal(output, Parameters("report-operations-loss")["where"]!["transaction-date"]!.ToJsonString());
        Assert.Equal(output, Parameters("report-operations-target")["where"]!["target-date"]!.ToJsonString());
    }

    [Fact]
    public void Without_a_target_in_the_period_there_is_no_variance()
    {
        var computed = Parameters("report-operations-totals")["stages"]!.AsArray().Single(s => s!["compute"] is not null)!["compute"]!;
        var variance = ExpressionCompiler.Compile(computed["VarianceQuantity"]!.GetValue<string>(), ["row"]);
        object? Of(decimal output, decimal target) => variance.Evaluate(new ExpressionContext(new Dictionary<string, object?> { ["row"] = new Dictionary<string, object?> { ["output"] = output, ["target"] = target } }, DateTime.Now));
        Assert.Null(Of(8m, 0m));
        Assert.Equal(-2d, Of(8m, 10m));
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
