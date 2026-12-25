using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1399: the changes an installation made in an old workflow, said as a flow (<see cref="LegacyFlowChanges.Overlay"/>) and carried stage by stage into the delivered one
/// (<see cref="LegacyFlowStages"/>). A made-up flow; no database.
/// </summary>
public sealed class LegacyFlowChangesTests
{
    private const string Key = "desk.request";

    private const string Delivered = """
        { "slug": "request", "model": "request",
          "statuses": [
            { "slug": "review", "title": { "fa": "بررسی", "en": "Review" }, "initial": true, "slaHours": 24 },
            { "slug": "head", "title": { "fa": "رئیس", "en": "Head" } },
            { "slug": "completed", "title": { "fa": "تکمیل‌شده", "en": "Completed" }, "final": true, "aside": true },
            { "slug": "rejected", "title": { "fa": "ردشده", "en": "Rejected" }, "final": true, "aside": true } ],
          "transitions": [
            { "slug": "approve-review", "title": { "fa": "تأیید", "en": "Approve" }, "from": [ "review" ], "to": "head", "action": "Approve", "roles": [ "Desk.Clerk" ] },
            { "slug": "reject", "title": { "fa": "رد", "en": "Reject" }, "from": [ "review" ], "to": "rejected", "action": "Reject", "roles": [ "Desk.Clerk" ] },
            { "slug": "approve-head", "title": { "fa": "تأیید", "en": "Approve" }, "from": [ "head" ], "to": "completed", "action": "Approve", "roles": [ "Desk.Head" ] } ],
          "legacy": { "workflow": "desk-request", "module": "Desk", "context": "Request", "recordType": "desk-request", "permissions": [ "Desk.Approve" ],
            "stages": { "Review": "review", "Head": "head" }, "completed": "completed", "rejected": "rejected", "returned": "review" } }
        """;

    private static WorkflowStage Stage(int id, string name, string? roles, Action<WorkflowStage>? change = null)
    {
        var stage = new WorkflowStage { WorkflowStageId = id, Name = name, StageOrder = id, StageType = "Sequential", ResponsibleRole = roles, ApprovalStrategy = "AllApprovalsRequired" };
        change?.Invoke(stage);
        return stage;
    }

    private static WorkflowTransition Step(int id, int? from, int? to, string action, Action<WorkflowTransition>? change = null)
    {
        var step = new WorkflowTransition { WorkflowTransitionId = id, FromStageId = from, ToStageId = to, ActionType = action };
        change?.Invoke(step);
        return step;
    }

    /// <summary>The old workflow as it was delivered; each test changes one thing of it.</summary>
    private static (List<WorkflowStage> Stages, List<WorkflowTransition> Steps) AsDelivered() =>
        ([Stage(1, "Review", "Desk.Clerk", s => s.TimeoutHours = 24), Stage(2, "Head", "Desk.Head")],
         [Step(1, null, 1, "Start"), Step(2, 1, 2, "Approve"), Step(3, 1, null, "Reject"), Step(4, 2, null, "Approve")]);

    /// <summary>What is carried when the installation changed <paramref name="change"/>; <paramref name="shipped"/>: how the version shipped before it differs from today's delivered flow.</summary>
    private static (JsonObject? Flow, IReadOnlyList<string> Left) Lay(Action<List<WorkflowStage>, List<WorkflowTransition>> change, string delivered = Delivered,
        Action<List<WorkflowStage>, List<WorkflowTransition>>? shipped = null)
    {
        var root = JsonNode.Parse(delivered)!.AsObject();
        LegacyFlowChanges.Overlay Version(params Action<List<WorkflowStage>, List<WorkflowTransition>>?[] changes)
        {
            var (stages, steps) = AsDelivered();
            foreach (var one in changes) one?.Invoke(stages, steps);
            var overlay = new LegacyFlowChanges.Overlay(root, CutoverLegacy.Of(root)!, Key);
            overlay.Lay(new WorkflowVersion { Stages = stages, Transitions = steps });
            return overlay;
        }
        var mine = Version(shipped, change);
        var (flow, unfit) = LegacyFlowStages.Carry(root, shipped is null ? root : Version(shipped).Flow, mine.Flow, LegacyFlowChanges.ProblemOf);
        if (flow is not null) Assert.Null(LegacyFlowChanges.ProblemOf(flow));   // what is published is a valid flow
        return (flow, [.. mine.Left, .. unfit]);
    }

    private static JsonObject Of(JsonObject? flow, string list, string slug) => ((JsonArray)flow![list]!).OfType<JsonObject>().Single(x => (string?)x["slug"] == slug);
    private static string[] Slugs(JsonObject? flow, string list) => ((JsonArray)flow![list]!).Select(x => (string)x!["slug"]!).ToArray();

    [Fact]
    public void A_workflow_nobody_changed_gives_no_version_of_its_own()
    {
        var (flow, left) = Lay((_, steps) => steps[1].RequiredPermission = "Desk.Approve");   // a right the delivered steps give to their roles alone
        Assert.Null(flow);
        Assert.Empty(left);
    }

    [Fact]
    public void Hours_roles_names_a_right_and_the_bar_for_the_initiator_are_carried()
    {
        var (flow, left) = Lay((stages, steps) =>
        {
            stages[0].TimeoutHours = 48;
            stages[0].EscalationRole = "Desk.Lead";
            stages[1].ResponsibleRole = "Desk.Head, Desk.Deputy";
            steps[3].RequiredPermission = "Desk.Close";
            steps[3].ForbidInitiator = true;
            (steps[3].Label, steps[3].LabelFa) = ("Close", "بستن");
        });

        Assert.Empty(left);
        Assert.Equal((48, "Desk.Lead"), ((int)Of(flow, "statuses", "review")["slaHours"]!, (string)Of(flow, "statuses", "review")["escalationRole"]!));
        var close = Of(flow, "transitions", "approve-head");
        Assert.Equal(["Desk.Head", "Desk.Deputy"], close["roles"]!.AsArray().Select(r => (string)r!));
        Assert.Equal(("Desk.Close", true, "بستن"), ((string)close["permission"]!, (bool)close["forbidInitiator"]!, (string)close["title"]!["fa"]!));
    }

    [Fact]
    public void An_added_stage_stands_in_its_place_with_its_steps_and_a_place_for_its_running_approvals()
    {
        var (flow, left) = Lay((stages, steps) =>
        {
            stages[1].StageOrder = 3;
            stages.Add(Stage(9, "Budget check", "Desk.Finance", s => (s.StageOrder, s.NameFa) = (2, "بررسی بودجه")));
            steps[1].ToStageId = 9;
            steps.Add(Step(9, 9, 2, "Approve"));
        });

        Assert.Empty(left);
        Assert.Equal(["review", "budget-check", "head", "completed", "rejected"], Slugs(flow, "statuses"));
        Assert.Equal("budget-check", (string?)Of(flow, "transitions", "approve-review")["to"]);
        var added = ((JsonArray)flow!["transitions"]!).OfType<JsonObject>().Single(t => (string)t["from"]![0]! == "budget-check");
        Assert.Equal(("head", "Desk.Finance"), ((string)added["to"]!, (string)added["roles"]![0]!));
        Assert.Equal("budget-check", CutoverLegacy.Of(flow)!.StatusOf(ModelFlow.Parse(Key, flow.ToJsonString())!, Stage(9, "Budget check", null)));
    }

    [Fact]
    public void A_removed_step_and_a_skipped_stage_are_carried()
    {
        var (flow, _) = Lay((_, steps) => { steps[1].ToStageId = null; steps.RemoveAt(2); });
        Assert.DoesNotContain("reject", Slugs(flow, "transitions"));
        Assert.Equal("completed", (string?)Of(flow, "transitions", "approve-review")["to"]);
        Assert.Contains("head", Slugs(flow, "statuses"));   // a running approval may still stand there
    }

    [Fact]
    public void A_stage_given_to_a_responsibility_gets_that_owner_in_place_of_roles()
    {
        var (flow, left) = Lay((stages, _) => stages[1].ResponsibilityKey = "desk-owner");
        Assert.Empty(left);
        var owner = Of(flow, "statuses", "head")["responsible"]!;
        Assert.Equal(("responsibility", "desk-owner", "approve-head"), ((string)owner["kind"]!, (string)owner["key"]!, (string)owner["skip"]!));
        Assert.Null(Of(flow, "transitions", "approve-head")["roles"]);
    }

    [Fact]
    public void The_rule_of_the_votes_is_carried()
    {
        var delivered = Delivered.Replace("\"en\": \"Head\" } }", "\"en\": \"Head\" }, \"vote\": { \"participants\": { \"given\": true }, \"strategy\": \"all\", \"empty\": \"approve\", \"approve\": \"approve-head\", \"reject\": \"reject\" } }", StringComparison.Ordinal)
            .Replace("\"from\": [ \"review\" ], \"to\": \"rejected\"", "\"from\": [ \"review\", \"head\" ], \"to\": \"rejected\"", StringComparison.Ordinal)
            .Replace(", \"roles\": [ \"Desk.Head\" ]", "", StringComparison.Ordinal);
        var (flow, left) = Lay((stages, _) => (stages[1].StageType, stages[1].ResponsibleRole, stages[1].ApprovalStrategy, stages[1].MinimumApprovalCount) = ("Parallel", null, "MinimumCount", 2), delivered);
        Assert.Empty(left);
        Assert.Equal(("minimum", 2), ((string)Of(flow, "statuses", "head")["vote"]!["strategy"]!, (int)Of(flow, "statuses", "head")["vote"]!["minimum"]!));
    }

    [Fact]
    public void A_step_with_a_condition_stays_as_it_is_delivered_and_a_named_employee_is_told()
    {
        var (flow, left) = Lay((stages, steps) =>
        {
            stages[0].TimeoutHours = 12;
            stages[0].ResponsibleEmployeeId = 7;
            steps[3].ConditionExpression = "Amount > 5";
        });
        Assert.Equal(12, (int)Of(flow, "statuses", "review")["slaHours"]!);
        Assert.Equal("completed", (string?)Of(flow, "transitions", "approve-head")["to"]);
        Assert.Equal(2, left.Count);
        Assert.Contains(left, l => l.Contains("names one employee (7)", StringComparison.Ordinal));
        Assert.Contains(left, l => l.Contains("Amount > 5", StringComparison.Ordinal));
    }

    [Fact]
    public void A_stage_that_does_not_fit_is_left_out_and_told_and_the_others_are_carried()
    {
        var (flow, left) = Lay((stages, steps) =>
        {
            stages[1].ResponsibleRole = "Desk.Deputy";
            stages.Add(Stage(9, "Budget check", "Desk.Finance", s => s.StageOrder = 2));
            stages[1].StageOrder = 3;
            steps[1].ToStageId = 9;
            steps.Add(Step(9, 9, 2, "Approve", t => t.ConditionExpression = "Amount > 5"));   // its only step
        });
        Assert.Equal(["Desk.Deputy"], Of(flow, "transitions", "approve-head")["roles"]!.AsArray().Select(r => (string)r!));
        Assert.Equal("head", (string?)Of(flow, "transitions", "approve-review")["to"]);   // the product's: the stage it would lead to is not there
        Assert.DoesNotContain("budget-check", Slugs(flow, "statuses"));
        Assert.Contains(left, l => l.StartsWith("the changes of the stage 'Budget check': nobody could leave it", StringComparison.Ordinal));
        Assert.Contains(left, l => l.StartsWith("the changes of the stage 'Review': ", StringComparison.Ordinal));
    }

    [Fact]
    public void What_the_installation_did_not_change_since_it_was_shipped_is_the_products_of_now()
    {
        var (flow, left) = Lay((stages, _) => stages[1].ResponsibleRole = "Desk.Deputy", shipped: (stages, _) => stages[0].TimeoutHours = 12);
        Assert.Empty(left);
        Assert.Equal(24, (int)Of(flow, "statuses", "review")["slaHours"]!);
        Assert.Equal(["Desk.Deputy"], Of(flow, "transitions", "approve-head")["roles"]!.AsArray().Select(r => (string)r!));

        Assert.Null(Lay((_, _) => { }, shipped: (stages, _) => stages[0].TimeoutHours = 12).Flow);
    }
}
