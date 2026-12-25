using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-999 (ADR-0017): the workflow kind, its refusals, and the parameters of workflow.start.</summary>
public sealed class WorkflowDefinitionKindTests
{
    private static IReadOnlyList<DefinitionFieldError> Check(string payload) => new WorkflowDefinitionKind().Validate(payload, new DefinitionLimits());

    private const string Sample = """
        { "slug": "approval", "model": "order",
          "statuses": [ { "slug": "draft", "title": { "en": "Draft", "fa": "پیش‌نویس" }, "initial": true }, { "slug": "done", "title": { "en": "Done", "fa": "انجام‌شده" }, "final": true } ],
          "transitions": [ { "slug": "finish", "title": { "en": "Finish", "fa": "پایان" }, "from": [ "draft" ], "to": "done", "roles": [ "Shop.Manager" ], "condition": "record.total > 0",
                             "effects": [ { "kind": "set-field", "field": "closed-at", "value": "now" }, { "kind": "create-record", "model": "shop.invoice" },
                                          { "kind": "notify", "roles": [ "Shop.Clerk" ], "text": { "en": "Done", "fa": "انجام شد" } }, { "kind": "call", "function": "shop.close-order" } ] } ] }
        """;

    [Fact]
    public void SCRUM_1255_the_workflow_of_one_model_is_valid_by_slug()
    {
        Assert.Empty(Check(Sample));
        Assert.Equal([new DefinitionRef("model", "shop.invoice", "workflow-effect")], new WorkflowDefinitionKind().References(Sample));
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
        Assert.Contains(from, Sample);
        Assert.Contains(Check(Sample.Replace(from, to)), e => e.Pointer == pointer);
    }

    [Fact]
    public void Workflow_start_names_the_record_type_and_the_flow()
    {
        static IEnumerable<string> Pointers(string json) => new WorkflowStartAction(null!).ValidateParameters((JsonObject)JsonNode.Parse(json)!).Select(e => e.Pointer);
        Assert.Empty(Pointers("""{ "recordType": "tool-loans.loan", "flow": "tool-loans.loan-approval" }"""));
        Assert.Contains("/flow", Pointers("""{ "recordType": "tool-loans.loan" }"""));
        Assert.Contains("/recordType", Pointers("""{ "flow": "tool-loans.loan-approval" }"""));
        Assert.Contains("/workflow", Pointers("""{ "recordType": "tool-loans.loan", "flow": "tool-loans.loan-approval", "workflow": "tool-loans-loan-approval" }"""));
    }
}
