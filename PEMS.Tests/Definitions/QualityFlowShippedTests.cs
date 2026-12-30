using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Expressions;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250: quality control: what a rejection clears, the running approvals an upgrade takes over, the number of a new line and the on-time rate of the closed reports.
/// Who may take a step is in <see cref="QualityRightsShippedTests"/>. No database.
/// </summary>
public sealed class QualityFlowShippedTests
{
    [Fact]
    public void A_rejection_clears_the_disposition()
    {
        var reject = ShippedDefinitions.Load("flow", "quality.ncr")["payload"]!["transitions"]!.AsArray().Single(t => (string?)t!["slug"] == "reject")!;
        var clear = reject["effects"]![0]!;
        Assert.Equal("disposition", (string?)clear["field"]);
        Assert.Null(clear["value"]);
    }

    [Fact]
    public void An_upgrade_takes_over_the_running_approvals_of_critical_reports()
    {
        var legacy = ShippedDefinitions.Load("flow", "quality.ncr")["payload"]!["legacy"]!;

        Assert.Equal("NonConformanceReport", legacy["businessObjectType"]!.GetValue<string>());
        Assert.Equal("pending-approval", legacy["stages"]!["QAApproval"]!.GetValue<string>());
    }

    [Fact]
    public void A_new_line_takes_the_next_sequence_number_of_its_plan()
        => Assert.Equal("itp", ShippedDefinitions.Payload("model", "quality.itp-line")["fields"]!.AsArray()
            .Single(f => f!["slug"]!.GetValue<string>() == "sequence-no")!["default"]!["next"]!["scope"]![0]!.GetValue<string>());

    [Theory]
    [InlineData(14, true)]
    [InlineData(15, false)]
    [InlineData(null, false)]
    public void A_report_is_on_time_when_it_is_closed_within_the_days_of_the_setting(int? days, bool onTime)
    {
        var limit = ShippedDefinitions.Payload("model", "quality.settings")["fields"]!.AsArray().Single(f => (string?)f!["slug"] == "ncr-close-days")!["default"]!.GetValue<int>();
        var raised = new DateTime(2026, 5, 1);
        var roots = new Dictionary<string, object?>
        {
            ["row"] = new Dictionary<string, object?> { ["raised-date"] = raised, ["closed-date"] = days is { } d ? raised.AddDays(d) : null },
            ["settings"] = new Dictionary<string, object?> { ["quality.settings"] = new Dictionary<string, object?> { ["ncr-close-days"] = limit } },
        };
        Assert.Equal(14, limit);
        Assert.Equal(onTime, ExpressionCompiler.Compile((string)Measure("onTime")["where"]!["$expr"]!, ["row", "settings"]).EvaluateCondition(new ExpressionContext(roots, raised)));
    }

    [Theory]
    [InlineData(0, 0, 0d)]
    [InlineData(3, 2, 66.7)]
    public void The_on_time_rate_is_the_share_of_the_closed_reports(int closed, int onTime, double rate)
    {
        var measures = new Dictionary<string, object?> { ["closed"] = closed, ["onTime"] = onTime };
        var worked = ExpressionCompiler.Compile((string)Measure("closedOnTimeRate")["expr"]!, ["measures"]).Evaluate(new ExpressionContext(new Dictionary<string, object?> { ["measures"] = measures }, DateTime.Now));
        Assert.Equal((decimal)rate, Convert.ToDecimal(worked, CultureInfo.InvariantCulture));
    }

    private static JsonNode Measure(string name)
        => ShippedDefinitions.Load("data-source", "qc-kpi")["payload"]!["parameters"]!["measures"]!.AsArray().Single(m => (string?)m!["name"] == name)!;
}
