using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1, contract): light spec tests in place of the deleted contract workflow service and approval authority rule service. The models parse, the flow carries
/// the steps the service had, the approve step asks the rule table (the <c>authority</c> of a transition, tested here over rows without a database), and the pages write through the
/// models. No database.
/// </summary>
public sealed class ContractOnDefinitionsShippedTests
{
    private static RecordType Type(string slug)
        => ModelRecords.Parse("supply", slug, ShippedDefinitions.Payload("model", "supply." + slug).ToJsonString());

    private static Dictionary<string, JsonObject> Transitions()
        => ShippedDefinitions.Load("workflow", "supply.contract")["payload"]!["transitions"]!.AsArray().ToDictionary(t => t!["slug"]!.GetValue<string>(), t => t!.AsObject());

    private static FlowAuthority Authority() => ModelFlowAuthority.Parse(Transitions()["approve"]["authority"])!;

    private static IReadOnlyDictionary<string, object?> Row(params (string Key, object? Value)[] values) => values.ToDictionary(v => v.Key, v => v.Value);

    [Theory]
    [InlineData("contract")]
    [InlineData("contract-review")]
    [InlineData("contract-revision")]
    [InlineData("contract-ntp")]
    [InlineData("contract-approval-rule")]
    public void The_models_parse_with_their_table(string slug)
        => Assert.NotEmpty(Type(slug).Fields);

    [Fact]
    public void The_workflow_service_and_the_rule_service_are_gone()
    {
        var web = typeof(PEMS.Web.Functions.Supply.ContractPages).Assembly;
        var application = typeof(PEMS.Application.Interfaces.IContractService).Assembly;

        Assert.Null(web.GetType("PEMS.Web.Functions.Supply.ContractWorkflowService"));
        Assert.Null(web.GetType("PEMS.Web.Functions.Supply.ContractApprovalAuthorityRuleService"));
        Assert.Null(application.GetType("PEMS.Application.Interfaces.IContractWorkflowService"));
        Assert.Null(application.GetType("PEMS.Application.Interfaces.IContractApprovalAuthorityRuleService"));
    }

    [Fact]
    public void The_flow_has_the_steps_of_the_service_from_the_statuses_it_allowed()
    {
        var transitions = Transitions();

        Assert.Equal(new[] { "submit", "discipline-reject", "approve", "reject", "sign", "mark-effective", "complete", "terminate", "kickoff-signed", "kickoff-effective" }, transitions.Keys.ToArray());
        string[] From(string slug) => transitions[slug]["from"]!.AsArray().Select(f => f!.GetValue<string>()).ToArray();
        string To(string slug) => transitions[slug]["to"]!.GetValue<string>();
        Assert.Equal(new[] { "draft", "rejected" }, From("submit"));
        Assert.Equal("under-review", To("submit"));
        Assert.Equal("rejected", To("discipline-reject"));
        Assert.Equal("draft", To("reject"));
        Assert.Equal(new[] { "approved" }, From("sign"));
        Assert.Equal(new[] { "signed" }, From("mark-effective"));
        Assert.Equal(new[] { "effective" }, From("complete"));
        // a termination leaves every status that is not final, the old "Active" rows too
        Assert.Equal(new[] { "draft", "under-review", "approved", "signed", "effective", "rejected", "active" }, From("terminate"));
        // the steps that approve ask the approve permission, the others the edit permission, as the operations did
        foreach (var slug in new[] { "approve", "reject", "sign", "mark-effective", "complete", "terminate" }) Assert.Equal("approve", transitions[slug]["gate"]!.GetValue<string>());
        foreach (var slug in new[] { "submit", "discipline-reject", "kickoff-signed", "kickoff-effective" }) Assert.Equal("edit", transitions[slug]["gate"]!.GetValue<string>());
    }

    [Fact]
    public void The_final_approval_waits_for_every_required_review_and_completion_for_the_inspection_plans()
    {
        var transitions = Transitions();

        var pending = transitions["approve"]["guards"]![0]!["counts"]!["pending"]!;
        Assert.Equal("supply.contract-review", pending["recordType"]!.GetValue<string>());
        Assert.Equal("Pending", pending["where"]!["decision"]!.GetValue<string>());
        Assert.True(pending["where"]!["is-required"]!.GetValue<bool>());
        Assert.Equal(2, transitions["complete"]["guards"]!.AsArray().Count);
        Assert.All(transitions["complete"]["guards"]!.AsArray(), g => Assert.Contains("requires-inspection", g!["when"]!.GetValue<string>()));
        // signing freezes the value in force when none is set; a reject and a new submit put every review back to Pending
        Assert.Contains("coalesce(record['current-value'], record['contract-value'])", transitions["sign"]["effects"]!.ToJsonString());
        Assert.Contains("'Pending'", transitions["reject"]["effects"]!.ToJsonString());
        Assert.Contains("'Pending'", transitions["submit"]["effects"]!.ToJsonString());
    }

    [Fact]
    public void Authority_no_rule_row_leaves_the_approval_open_as_the_service_did()
    {
        var decision = ModelFlowAuthority.Decide(Authority(), [], Row(("contract-value", 100m)), ["ContractManager"]);

        Assert.False(decision.Refused);
    }

    [Fact]
    public void Authority_the_first_rule_in_order_whose_range_and_class_fit_names_the_role_and_nobody_else_approves()
    {
        var authority = Authority();
        IReadOnlyList<IReadOnlyDictionary<string, object?>> rules =
        [
            Row(("min-value", 0m), ("max-value", 1000m), ("criticality-class", null), ("approver-role", "ContractManager")),
            Row(("min-value", 500m), ("max-value", null), ("criticality-class", "A"), ("approver-role", "ProjectManager")),
            Row(("min-value", 1000.01m), ("max-value", null), ("criticality-class", null), ("approver-role", "SystemAdmin")),
        ];

        // inside the first range: its role, whatever comes after
        var small = ModelFlowAuthority.Decide(authority, rules, Row(("contract-value", 800m), ("current-value", null), ("criticality-class", "A")), ["ContractManager"]);
        Assert.False(small.Refused);
        Assert.Equal("ContractManager", small.Role);
        // the value in force (a changed value) is the one asked, and an administrator is not exempt
        var changed = ModelFlowAuthority.Decide(authority, rules, Row(("contract-value", 800m), ("current-value", 5000m), ("criticality-class", "A")), ["SystemAdmin"]);
        Assert.True(changed.Refused);
        Assert.Equal("ProjectManager", changed.Role);
        Assert.False(changed.NoMatch);
        // another class skips the rule of class A
        var other = ModelFlowAuthority.Decide(authority, rules, Row(("contract-value", 5000m), ("current-value", null), ("criticality-class", "B")), ["SystemAdmin"]);
        Assert.False(other.Refused);
        Assert.Equal("SystemAdmin", other.Role);
    }

    [Fact]
    public void Authority_rules_but_none_that_fits_blocks_the_approval()
    {
        IReadOnlyList<IReadOnlyDictionary<string, object?>> rules = [Row(("min-value", 1000m), ("max-value", 2000m), ("criticality-class", null), ("approver-role", "ContractManager"))];

        var decision = ModelFlowAuthority.Decide(Authority(), rules, Row(("contract-value", 10m), ("current-value", null), ("criticality-class", null)), ["ContractManager", "SystemAdmin"]);

        Assert.True(decision.Refused);
        Assert.True(decision.NoMatch);
    }

    [Fact]
    public void The_contract_actions_are_steps_over_the_models_and_the_approvals_ask_the_access_decision_first()
    {
        var actions = ShippedDefinitions.Payload("model", "supply.contract")["actions"]!.AsObject();

        Assert.Equal(12, actions.Count);
        foreach (var (key, action) in actions)
        {
            Assert.Equal("action.steps", action!["payload"]!["handler"]!.GetValue<string>());
            Assert.DoesNotContain("operation.invoke", action.ToJsonString());
            Assert.True(ShippedDefinitions.Exists("action", key), key);
            Assert.True(ShippedDefinitions.Exists("form", key), key);
        }
        JsonArray Steps(string key) => actions[key]!["payload"]!["parameters"]!["steps"]!.AsArray();
        // the final approval and the approval of a value change: the access decision (scope, policy, separation of duties) before any write, and only an explicit allow passes
        Assert.Equal("access.check", Steps("contract-approve")[0]!["handler"]!.GetValue<string>());
        Assert.Equal("strict", Steps("contract-approve")[0]!["parameters"]!["mode"]!.GetValue<string>());
        Assert.Equal(new[] { "record.read", "access.check", "record.update", "record.update" }, Steps("contract-approve-revision").Select(s => s!["handler"]!.GetValue<string>()).ToArray());
        // the editor events a later separation of duties reads
        Assert.Contains(Steps("contract-submit-for-review"), s => s!["handler"]!.GetValue<string>() == "access.record");
        Assert.Contains(Steps("contract-request-revision"), s => s!["handler"]!.GetValue<string>() == "access.record");
        // six review rows, one per discipline, kept when they exist; a rejected review moves the contract
        Assert.Equal(6, Steps("contract-submit-for-review").Count(s => s!["handler"]!.GetValue<string>() == "record.save"));
        Assert.Equal("values.decision == 'Rejected'", Steps("contract-record-discipline-review")[2]!["when"]!.GetValue<string>());
    }

    [Fact]
    public void The_pages_keep_no_action_of_the_deleted_operations()
    {
        foreach (var screen in new[] { "contract-details", "contract-approval-authority" })
        {
            var text = ShippedDefinitions.Load("page", screen).ToJsonString();
            Assert.DoesNotContain("\"model\":\"Contract\"", text);
            Assert.DoesNotContain("\"model\":\"ContractApprovalRule\"", text);
        }
        foreach (var key in new[] { "contract-approval-authority-create", "contract-approval-authority-edit" })
            Assert.Equal("supply.contract-approval-rule", ShippedDefinitions.Load("action", key)["payload"]!["parameters"]!["recordType"]!.GetValue<string>());
    }

    [Fact]
    public void The_approval_rule_model_keeps_the_checks_of_the_service_and_only_an_administrator_reaches_its_rows()
    {
        var payload = ShippedDefinitions.Payload("model", "supply.contract-approval-rule");
        var rules = payload["rules"]!["validation"]!.AsArray();

        Assert.Equal(3, rules.Count);   // the role is known, the range is in order, no second active rule with the same range and class
        Assert.Equal("ApplicationRole", rules[0]!["counts"]!["role"]!["entity"]!.GetValue<string>());
        Assert.Equal("SystemAdmin", payload["access"]!["rowAccess"]!["rules"]![0]!["roles"]![0]!.GetValue<string>());
    }
}
