using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Workflow;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-999 (ADR-0017): the workflow kind (the sample of the harness), its refusals, and the parameters of workflow.start.</summary>
public sealed class WorkflowDefinitionKindTests
{
    private const string Sample = """
        { "module": "ToolLoans", "context": "LoanApproval", "name": "Tool loan approval",
          "stages": [
            { "key": "requested", "name": "Requested", "nameFa": "درخواست شده", "order": 1, "stageType": "Sequential", "responsibleRole": "ToolLoans.StoreKeeper", "approvalStrategy": "FirstResponse", "isMandatory": true },
            { "key": "on-loan", "name": "On loan", "nameFa": "در امانت", "order": 2, "stageType": "Sequential", "responsibleRole": "ToolLoans.StoreKeeper", "approvalStrategy": "FirstResponse", "isMandatory": true } ],
          "transitions": [
            { "from": null, "to": "requested", "action": "Start", "priority": 0 },
            { "from": "requested", "to": "on-loan", "action": "Approve", "priority": 0 },
            { "from": "requested", "to": null, "action": "Reject", "priority": 0 },
            { "from": "on-loan", "to": null, "action": "Approve", "priority": 0 } ] }
        """;

    private static IReadOnlyList<DefinitionFieldError> Check(string payload) => new WorkflowDefinitionKind().Validate(payload, new DefinitionLimits());

    [Fact]
    public void The_sample_is_valid_and_is_a_shipped_workflow_document()
    {
        Assert.Empty(Check(Sample));
        var (workflow, problems) = ShippedWorkflow.Parse(Sample);
        Assert.Empty(problems);
        Assert.Equal("LoanApproval", workflow!.Context);
        Assert.Equal(("ToolLoans", "LoanApproval"), WorkflowDefinitionKind.Identity(Sample));
    }

    [Fact]
    public void A_wrong_workflow_is_refused()
    {
        Assert.Contains(Check(Sample.Replace("\"ToolLoans\"", "\"toolLoans\"")), e => e.Pointer == "/module");
        Assert.Contains(Check(Sample.Replace("\"key\": \"on-loan\"", "\"key\": \"On Loan\"")), e => e.Pointer == "/stages/1/key");
        Assert.Contains(Check(Sample.Replace("\"nameFa\": \"در امانت\", ", "")), e => e.Pointer == "/stages/1/nameFa");
        Assert.Contains(Check(Sample.Replace("\"priority\": 0 } ] }", "\"priority\": 0, \"script\": \"x\" } ] }")), e => e.Code == "unknown-property");
        Assert.Contains(Check(Sample.Replace("\"to\": \"on-loan\"", "\"to\": \"returned\"")), e => e.Code == "invalid-workflow");
    }

    /// <summary>26 shipped workflows said AnyApproval, which the engine does not know: every light test passed and no database got them. Now the file itself is refused.</summary>
    [Fact]
    public void SCRUM_767_an_approval_strategy_the_engine_does_not_know_is_refused()
    {
        var error = Assert.Single(Check(Sample.Replace("\"on-loan\", \"name\"", "\"on-loan\", \"minimumApprovalCount\": 1, \"name\"").Replace("\"order\": 2, \"stageType\": \"Sequential\", \"responsibleRole\": \"ToolLoans.StoreKeeper\", \"approvalStrategy\": \"FirstResponse\"",
            "\"order\": 2, \"stageType\": \"Sequential\", \"responsibleRole\": \"ToolLoans.StoreKeeper\", \"approvalStrategy\": \"AnyApproval\"")));
        Assert.Equal(("/stages/1/approvalStrategy", "unknown-value"), (error.Pointer, error.Code));
    }

    private const string SlugSample = """
        { "slug": "approval", "model": "order",
          "statuses": [ { "slug": "draft", "title": { "en": "Draft", "fa": "پیش‌نویس" }, "initial": true }, { "slug": "done", "title": { "en": "Done", "fa": "انجام‌شده" }, "final": true } ],
          "transitions": [ { "slug": "finish", "title": { "en": "Finish", "fa": "پایان" }, "from": [ "draft" ], "to": "done", "roles": [ "Shop.Manager" ], "condition": "record.total > 0",
                             "effects": [ { "kind": "set-field", "field": "closed-at", "value": "now" }, { "kind": "create-record", "model": "shop.invoice" },
                                          { "kind": "notify", "roles": [ "Shop.Clerk" ], "text": { "en": "Done", "fa": "انجام شد" } }, { "kind": "call", "function": "shop.close-order" } ] } ] }
        """;

    [Fact]
    public void SCRUM_1255_the_redesign_workflow_of_one_model_is_valid_by_slug_and_the_old_document_stays_valid()
    {
        Assert.Empty(Check(SlugSample));
        Assert.Empty(Check(Sample));
        Assert.Equal([new DefinitionRef("model", "shop.invoice", "workflow-effect")], new WorkflowDefinitionKind().References(SlugSample));
        Assert.Empty(new WorkflowDefinitionKind().References(Sample));
    }

    [Theory]
    [InlineData("\"slug\": \"approval\"", "\"slug\": \"Approval\"", "/slug")]
    [InlineData("\"model\": \"order\"", "\"model\": \"\"", "/model")]
    [InlineData("\"slug\": \"done\"", "\"slug\": \"draft\"", "/statuses/1/slug")]
    [InlineData("\"to\": \"done\"", "\"to\": \"closed\"", "/transitions/0/to")]
    [InlineData("\"from\": [ \"draft\" ]", "\"from\": [ ]", "/transitions/0/from")]
    [InlineData("\"final\": true", "\"initial\": true", "/statuses")]
    [InlineData("record.total > 0", "record.total >", "/transitions/0/condition")]
    [InlineData("\"model\": \"shop.invoice\"", "\"model\": \"invoice\"", "/transitions/0/effects/1/model")]
    [InlineData("\"function\": \"shop.close-order\"", "\"function\": \"Close Order\"", "/transitions/0/effects/3/function")]
    [InlineData("\"kind\": \"call\"", "\"kind\": \"script\"", "/transitions/0/effects/3/kind")]
    [InlineData("\"to\": \"done\", ", "\"to\": \"done\", \"stage\": 1, ", "/transitions/0/stage")]
    public void SCRUM_1255_a_wrong_redesign_workflow_is_refused_where_it_is_wrong(string from, string to, string pointer)
    {
        Assert.Contains(from, SlugSample);
        Assert.Contains(Check(SlugSample.Replace(from, to)), e => e.Pointer == pointer);
    }

    [Fact]
    public void Workflow_start_names_the_workflow_and_the_record_type()
    {
        Assert.Empty(new WorkflowStartAction(null!).ValidateParameters((JsonObject)JsonNode.Parse("""{ "workflow": "tool-loans-loan-approval", "recordType": "tool-loans-loan" }""")!));
        Assert.Contains(new WorkflowStartAction(null!).ValidateParameters((JsonObject)JsonNode.Parse("""{ "recordType": "tool-loans-loan" }""")!), e => e.Pointer == "/workflow");
        Assert.Contains(new WorkflowStartAction(null!).ValidateParameters((JsonObject)JsonNode.Parse("""{ "workflow": "tool-loans-loan-approval" }""")!), e => e.Pointer == "/recordType");

        // SCRUM-1350: module and context together stand in for workflow, one alone does not
        Assert.Empty(new WorkflowStartAction(null!).ValidateParameters((JsonObject)JsonNode.Parse("""{ "module": "Loans", "context": "Standard", "recordType": "tool-loans-loan" }""")!));
        Assert.Contains(new WorkflowStartAction(null!).ValidateParameters((JsonObject)JsonNode.Parse("""{ "module": "Loans", "recordType": "tool-loans-loan" }""")!), e => e.Pointer == "/context");
    }
}
