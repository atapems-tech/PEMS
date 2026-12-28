using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1, e06): light spec tests over the shipped definitions in place of the deleted QualityControl code and its named queries and functions: the four models parse on
/// their tables, the three flows carry the status steps the code had, and every page reads and writes through the models. No database.
/// </summary>
public sealed class QualityServicesGoneShippedTests
{
    private static RecordType Type(string slug)
        => ModelRecords.Parse("quality", slug, ShippedDefinitions.Payload("model", "quality." + slug).ToJsonString());

    private static Dictionary<string, System.Text.Json.Nodes.JsonObject> Transitions(string flow)
        => ShippedDefinitions.Load("workflow", flow)["payload"]!["transitions"]!.AsArray().ToDictionary(t => t!["slug"]!.GetValue<string>(), t => t!.AsObject());

    [Theory]
    [InlineData("itp")]
    [InlineData("itp-line")]
    [InlineData("ncr")]
    [InlineData("inspection-record")]
    public void The_models_parse_with_their_table(string slug)
        => Assert.NotEmpty(Type(slug).Fields);

    [Fact]
    public void The_quality_code_is_gone()
    {
        var web = typeof(PEMS.Web.Definitions.RecordType).Assembly;
        Assert.DoesNotContain(web.GetTypes(), t => t.Namespace == "PEMS.Web.Functions.Quality");
    }

    [Fact]
    public void The_itp_flow_approves_a_draft_and_stamps_the_approver()
    {
        var approve = Transitions("quality.itp")["approve"];

        Assert.Equal(new[] { "draft" }, approve["from"]!.AsArray().Select(s => s!.GetValue<string>()).ToArray());
        Assert.Equal("active", approve["to"]!.GetValue<string>());
        Assert.Contains("approved-by", approve["effects"]!.ToJsonString());
        Assert.Contains("approved-date", approve["effects"]!.ToJsonString());
    }

    [Fact]
    public void A_line_is_notified_only_from_pending_and_an_inspection_passes_or_fails_it_from_any_status()
    {
        var transitions = Transitions("quality.itp-line");

        Assert.Equal(new[] { "notify", "pass", "fail" }, transitions.Keys.ToArray());
        Assert.Equal(new[] { "pending" }, transitions["notify"]["from"]!.AsArray().Select(s => s!.GetValue<string>()).ToArray());
        Assert.Equal(4, transitions["pass"]["from"]!.AsArray().Count);
        Assert.Equal(4, transitions["fail"]["from"]!.AsArray().Count);
    }

    [Fact]
    public void A_critical_ncr_waits_for_the_qa_roles_and_a_rejection_clears_the_disposition()
    {
        var transitions = Transitions("quality.ncr");

        Assert.Equal("record.severity != 'critical'", transitions["disposition"]["condition"]!.GetValue<string>());
        Assert.Equal("pending-approval", transitions["disposition-critical"]["to"]!.GetValue<string>());
        Assert.Equal(4, transitions["disposition"]["from"]!.AsArray().Count);   // the old code checked no status before a disposition
        foreach (var step in new[] { "approve", "reject" })
            Assert.Equal(new[] { "SystemAdmin", "QAManager" }, transitions[step]["roles"]!.AsArray().Select(r => r!.GetValue<string>()).ToArray());
        Assert.Equal("open", transitions["reject"]["to"]!.GetValue<string>());
        var clear = transitions["reject"]["effects"]![0]!;
        Assert.Equal("disposition", clear["field"]!.GetValue<string>());
        Assert.Null(clear["value"]);
        Assert.Equal(new[] { "dispositioned" }, transitions["close"]["from"]!.AsArray().Select(s => s!.GetValue<string>()).ToArray());
    }

    [Fact]
    public void The_ncr_flow_cuts_the_running_critical_approvals_over()
    {
        var legacy = ShippedDefinitions.Load("workflow", "quality.ncr")["payload"]!["legacy"]!;

        Assert.Equal("NonConformanceReport", legacy["businessObjectType"]!.GetValue<string>());
        Assert.Equal("pending-approval", legacy["stages"]!["QAApproval"]!.GetValue<string>());
    }

    [Fact]
    public void The_inspection_writes_the_record_of_the_plans_equipment_and_refuses_a_plan_without_one()
    {
        var steps = ShippedDefinitions.Load("action", "qc-itp-perform-inspection")["payload"]!["parameters"]!["steps"]!.AsArray();
        var create = steps.Single(s => s!["handler"]!.GetValue<string>() == "record.create")!;

        Assert.Equal("quality.inspection-record", create["parameters"]!["recordType"]!.GetValue<string>());
        Assert.Equal("step:plan.equipment", create["values"]!["equipmentId"]!.GetValue<string>());
        Assert.Equal("isEmpty(values.equipment)", create["parameters"]!["deny"]![0]!["when"]!.GetValue<string>());
        Assert.Equal(new[] { "values.result == 'Acceptable'", "values.result != 'Acceptable'" },
            steps.Where(s => s!["handler"]!.GetValue<string>() == "workflow.transition").Select(s => s!["when"]!.GetValue<string>()).ToArray());
    }

    [Fact]
    public void A_new_line_takes_the_next_sequence_number_of_its_plan()
        => Assert.Equal("itp", ShippedDefinitions.Payload("model", "quality.itp-line")["fields"]!.AsArray()
            .Single(f => f!["slug"]!.GetValue<string>() == "sequence-no")!["default"]!["next"]!["scope"]![0]!.GetValue<string>());

    [Fact]
    public void Every_source_and_action_of_the_pages_is_a_definition_over_the_models()
    {
        foreach (var key in new[] { "qc-itp-list", "qc-itp-head", "qc-itp-line-items", "qc-ncr-list", "qc-ncr-head", "qc-recent-itps", "qc-recent-ncrs", "qc-open-ncr-count", "qc-active-itp-count",
                     "qc-kpi", "qc-kpi-by-discipline", "qc-kpi-by-severity", "qc-kpi-by-month", "qc-project-options", "qc-equipment-options", "qc-package-options", "qc-contract-options", "qc-discipline-options" })
        {
            var text = ShippedDefinitions.Load("data-source", key).ToJsonString();
            Assert.DoesNotContain("computed", System.Text.RegularExpressions.Regex.Replace(text, "\"computed\":\\[(\\{\"name\":\"\\w+\",\"gate\":\"[\\w-]+\"\\},?)+\\]", ""));   // SCRUM-1367: only the answer of a gate
            Assert.DoesNotContain("\"query\"", text);
        }
        foreach (var key in new[] { "qc-itp-create", "qc-ncr-create", "qc-itp-add-line-item", "qc-itp-approve", "qc-itp-notify-hold-point", "qc-itp-perform-inspection", "qc-ncr-disposition",
                     "qc-ncr-approve", "qc-ncr-close" })
            Assert.DoesNotContain("function.call", ShippedDefinitions.Load("action", key).ToJsonString());
    }

    [Fact]
    public void The_on_time_rate_counts_the_closed_reports_closed_within_the_days_of_the_setting()
    {
        var measures = ShippedDefinitions.Load("data-source", "qc-kpi")["payload"]!["parameters"]!["measures"]!.AsArray();

        Assert.Contains("addDays(row['raised-date'], settings['quality.settings']['ncr-close-days'])", measures.Single(m => m!["name"]!.GetValue<string>() == "onTime")!["where"]!["$expr"]!.GetValue<string>());
        Assert.Equal("14", ShippedDefinitions.Payload("model", "quality.settings")["fields"]!.AsArray().Single(f => (string?)f!["slug"] == "ncr-close-days")!["default"]!.ToJsonString());   // as before, until somebody changes it
        Assert.Equal("measures.closed == 0 ? 0 : round(100 * measures.onTime / measures.closed, 1)", measures.Single(m => m!["name"]!.GetValue<string>() == "closedOnTimeRate")!["expr"]!.GetValue<string>());
    }
}
