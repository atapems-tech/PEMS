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
            { "key": "requested", "name": "Requested", "nameFa": "درخواست شده", "order": 1, "stageType": "Sequential", "responsibleRole": "ToolLoans.StoreKeeper", "approvalStrategy": "AnyApproval", "isMandatory": true },
            { "key": "on-loan", "name": "On loan", "nameFa": "در امانت", "order": 2, "stageType": "Sequential", "responsibleRole": "ToolLoans.StoreKeeper", "approvalStrategy": "AnyApproval", "isMandatory": true } ],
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

    [Fact]
    public void Workflow_start_names_the_workflow_and_the_record_type()
    {
        Assert.Empty(new WorkflowStartAction(null!).ValidateParameters((JsonObject)JsonNode.Parse("""{ "workflow": "tool-loans-loan-approval", "recordType": "tool-loans-loan" }""")!));
        Assert.Contains(new WorkflowStartAction(null!).ValidateParameters((JsonObject)JsonNode.Parse("""{ "recordType": "tool-loans-loan" }""")!), e => e.Pointer == "/workflow");
        Assert.Contains(new WorkflowStartAction(null!).ValidateParameters((JsonObject)JsonNode.Parse("""{ "workflow": "tool-loans-loan-approval" }""")!), e => e.Pointer == "/recordType");
    }
}
