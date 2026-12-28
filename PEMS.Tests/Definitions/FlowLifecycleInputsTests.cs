using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1350 (ERP round 1, e07): the engine inputs of a flow with two lifecycles, over a made-up model: a status set aside, the statuses of the record's own lifecycle, whom a stage waits for,
/// a required comment; and <c>delete</c> of record.update-where, <c>actAs</c> and the comment of workflow.transition. Pure.
/// </summary>
public sealed class FlowLifecycleInputsTests
{
    private const string Ticket = """
        { "fields": [
            { "slug": "title", "type": "text", "maxLength": 100, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "stage", "type": "status", "title": { "fa": "مرحله", "en": "Stage" } } ],
          "gates": { "plan": { "permission": "Desk.Plan" } } }
        """;

    private const string Flow = """
        { "slug": "ticket", "model": "ticket",
          "statuses": [
            { "slug": "new", "title": { "en": "New", "fa": "جدید" }, "initial": true },
            { "slug": "planned", "title": { "en": "Planned", "fa": "برنامه‌ریزی‌شده" } },
            { "slug": "old-open", "title": { "en": "Open", "fa": "باز" } },
            { "slug": "done", "title": { "en": "Done", "fa": "انجام‌شده" }, "final": true },
            { "slug": "dropped", "title": { "en": "Dropped", "fa": "لغوشده" }, "final": true, "aside": true } ],
          "transitions": [
            { "slug": "plan", "title": { "en": "Plan", "fa": "برنامه‌ریزی" }, "from": [ "new" ], "to": "planned", "gate": "plan", "lifecycle": "flow" },
            { "slug": "finish", "title": { "en": "Finish", "fa": "پایان" }, "from": [ "planned" ], "to": "done", "roles": [ "Clerk", "Lead" ], "lifecycle": "flow" },
            { "slug": "drop", "title": { "en": "Drop", "fa": "لغو" }, "from": [ "new", "planned" ], "to": "dropped", "comment": "required", "inbox": false },
            { "slug": "old-open", "title": { "en": "Open", "fa": "باز کردن" }, "from": [ "new" ], "to": "old-open", "lifecycle": "legacy" } ] }
        """;

    private static RecordType Type => ModelRecords.Parse("desk", "ticket", Ticket);
    private static ModelFlow Parsed(string json = Flow) => ModelFlow.Parse("desk.ticket", json)!;
    private static JsonObject Obj(string json) => JsonNode.Parse(json)!.AsObject();

    private static List<Dictionary<string, object?>> Rows(string stored, string part, bool? started = null, IReadOnlyList<Dictionary<string, object?>>? history = null)
    {
        var flow = Parsed();
        var info = new ModelWorkflowProvider.FlowInfo("Ticket life", 3, ModelWorkflowProvider.WaitingFor(Type, flow, stored), started is { } s ? flow.StatusesOf(s) : null);
        var checks = flow.Leaving(stored).Select(t => (t, FlowCheck.Yes)).ToList();
        return ModelWorkflowProvider.Rows(flow, 5, stored, "en", part, checks, history ?? [], info: info).Cast<Dictionary<string, object?>>().ToList();
    }

    [Fact]
    public void The_shape_takes_a_status_set_aside_and_refuses_one_that_is_no_flag()
    {
        Assert.Empty(SlugWorkflowShape.Validate(Obj(Flow)));
        Assert.Contains(SlugWorkflowShape.Validate(Obj(Flow.Replace("\"aside\": true", "\"aside\": \"yes\"", StringComparison.Ordinal))), e => e.Pointer == "/statuses/4/aside");
    }

    [Fact]
    public void A_status_set_aside_is_a_stage_only_when_the_record_is_in_it_or_was()
    {
        Assert.DoesNotContain(Rows("new", "stages"), r => (string?)r["key"] == "dropped");
        Assert.Contains(Rows("dropped", "stages"), r => (string?)r["key"] == "dropped" && (string?)r["state"] == "current");
        Assert.Contains(Rows("new", "stages", history: [new() { ["from-status"] = "planned", ["to-status"] = "dropped" }]), r => (string?)r["key"] == "dropped" && (string?)r["state"] == "done");
    }

    [Theory]
    [InlineData(true, new[] { "new", "planned", "done" })]
    [InlineData(false, new[] { "new", "old-open" })]
    public void The_stages_are_those_of_the_lifecycle_of_the_record(bool started, string[] expected)
        => Assert.Equal(expected, Rows("new", "stages", started).Select(r => (string?)r["key"]).Where(k => k != "dropped"));

    [Fact]
    public void A_stage_waits_for_the_permission_of_the_gate_or_the_roles_of_its_forward_steps()
    {
        Assert.Equal(["Desk.Plan"], ModelWorkflowProvider.WaitingFor(Type, Parsed(), "new"));            // drop makes no inbox row, the old step names nobody
        Assert.Equal(["Clerk", "Lead"], ModelWorkflowProvider.WaitingFor(Type, Parsed(), "planned"));
        Assert.Empty(ModelWorkflowProvider.WaitingFor(Type, Parsed(), "done"));
        var instance = Assert.Single(Rows("planned", "instance"));
        Assert.Equal(("Ticket life", (object?)3, "Clerk, Lead"), ((string?)instance["workflow"], instance["version"], (string?)instance["waitingFor"]));
        Assert.Equal("Clerk, Lead", (string?)Rows("planned", "stages").Single(r => (string?)r["state"] == "current")["waitingFor"]);
        Assert.Equal("", (string?)instance["warnings"]);
    }

    [Fact]   // SCRUM-1385
    public void The_instance_warns_when_nobody_may_go_on_or_the_stage_is_past_its_time()
    {
        var now = new DateTime(2026, 12, 24, 10, 0, 0);
        var nobody = new ModelWorkflowProvider.FlowInfo("x", 1, [], null);
        var stage = new FlowStatus("wait", "Wait", "انتظار", false, false, false) { SlaHours = 2 };
        Assert.Equal(2, ModelWorkflowProvider.Warnings(stage, nobody, [now.AddHours(-3)], now).Count());
        Assert.Empty(ModelWorkflowProvider.Warnings(stage, nobody with { Started = false }, [now.AddHours(-1)], now));
        Assert.Empty(ModelWorkflowProvider.Warnings(stage with { Final = true }, nobody, [now.AddHours(-3)], now));
    }

    [Fact]
    public void An_action_says_that_its_step_needs_a_comment()
    {
        var actions = Rows("new", "actions").ToDictionary(r => (string)r["actionType"]!, r => r["requireComment"]);
        Assert.Equal(true, actions["drop"]);
        Assert.Equal(false, actions["plan"]);
    }

    // ---- record.update-where: delete

    [Fact]
    public void Update_where_changes_the_rows_or_removes_them_one_of_the_two()
    {
        var step = new RecordUpdateWhereAction(null!);
        IReadOnlyList<DefinitionFieldError> Check(string more) => step.ValidateParameters(Obj($$"""{ "recordType": "desk.line", "where": { "ticket": "param:id" }{{more}} }"""));
        Assert.Empty(Check(""", "delete": true"""));
        Assert.Empty(Check(""", "set": { "note": "'x'" }"""));
        Assert.Contains(Check(""), e => e.Pointer == "/set");
        Assert.Contains(Check(""", "delete": true, "set": { "note": "'x'" }"""), e => e.Pointer == "/set");
        Assert.Contains(Check(""", "delete": "yes" """), e => e.Pointer == "/delete");
    }

    // ---- workflow.transition: actAs and Comment

    [Fact]
    public void Act_as_stands_for_a_fact_of_the_signed_in_user_or_for_nobody()
    {
        var user = new FlowUser("ana", ["Clerk"]) { Employee = 70, Discipline = 4 };
        Assert.Equal("Unit:4", WorkflowTransitionAction.Participant("Unit:{discipline}", user));
        Assert.Equal("Person:70", WorkflowTransitionAction.Participant("Person:{employee}", user));
        Assert.Null(WorkflowTransitionAction.Participant("Unit:{discipline}", user with { Discipline = null }));
        Assert.Null(WorkflowTransitionAction.Participant("Person:{employee}", user with { Employee = null }));
    }

    [Fact]
    public void A_comment_is_taken_where_approve_is_offered_and_nothing_else_is()
    {
        var flow = ModelFlow.Parse("shop.order-approval", """
            { "slug": "order-approval", "of": "shop.order",
              "statuses": [ { "slug": "check", "initial": true }, { "slug": "sign" }, { "slug": "done", "final": true } ],
              "transitions": [ { "slug": "ok", "from": ["check"], "to": "sign", "action": "Approve" }, { "slug": "no", "from": ["check", "sign"], "to": "done", "action": "Reject" } ] }
            """)!;
        Assert.Equal(("ok", ModelFlow.CommentAct), (flow.Named("check", "Comment")!.Slug, flow.Named("check", "Comment")!.Action));
        Assert.Equal("ok", flow.Named("check", "Approve")!.Slug);
        Assert.Null(flow.Named("sign", "Comment"));
        Assert.Null(flow.Named("sign", "Approve"));
    }
}
