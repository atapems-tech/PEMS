using System.Text.Json.Nodes;
using PEMS.WorkflowPlatform.Interfaces;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1012: the rows of the record-workflow data source, from the engine's read model.</summary>
public sealed class RecordWorkflowReadTests
{
    private static WorkflowRuntimeViewModel View(string status = "Running") => new()
    {
        WorkflowInstanceId = 42, Status = status, CurrentStageId = 2, CurrentStageName = "Review",
        Stages =
        [
            new() { StageId = 3, Name = "Approved", NameFa = "تأییدشده", Order = 3 },
            new() { StageId = 1, Name = "Draft", NameFa = "پیش‌نویس", Order = 1, Status = "Completed", BusinessStatus = "draft" },
            new() { StageId = 2, Name = "Review", NameFa = "بررسی", Order = 2, Status = "Current", BusinessStatus = "review" },
        ],
        AvailableActions =
        [
            new() { ActionType = "Approve", Label = "Approve", LabelFa = "تأیید", ToStageId = 3, ToStageName = "Approved", IsAllowed = true },
            new() { ActionType = "Reject", Label = "Reject", IsAllowed = false, DeniedReason = "Not yours" },
        ],
        HistorySummary =
        [
            new() { ActionDate = new DateTime(2026, 11, 9), ActionType = "Start", ToStageName = "Draft" },
            new() { ActionDate = new DateTime(2026, 11, 10), ActionType = "Submit", FromStageName = "Draft", ToStageName = "Review", UserId = 5, Comment = "ready" },
        ],
    };

    private static List<Dictionary<string, object?>> Rows(string? part, bool fa = false, string status = "Running")
        => RecordWorkflowProvider.Rows(View(status), fa, part, new Dictionary<int, string> { [5] = "Sara Ahmadi" }).Cast<Dictionary<string, object?>>().ToList();

    [Fact]
    public void The_stages_come_in_order_with_the_stepper_state_and_the_label_of_the_reader()
    {
        var stages = Rows("stages", fa: true);
        Assert.Equal(["پیش‌نویس", "بررسی", "تأییدشده"], stages.Select(s => (string?)s["label"]));
        Assert.Equal(["done", "current", "upcoming"], stages.Select(s => (string?)s["state"]));
        Assert.All(stages, s => Assert.Equal("stage", s["part"]));
        Assert.Equal("review", stages[1]["key"]);
    }

    [Fact]
    public void The_actions_say_whether_they_are_allowed_need_a_comment_and_ask_first()
    {
        var actions = Rows("actions");
        var approve = actions.Single(a => (string?)a["actionType"] == "Approve");
        Assert.Equal(true, approve["allowed"]);
        Assert.Equal(false, approve["requireComment"]);
        Assert.Equal("success", approve["tone"]);
        Assert.Equal("Approved", approve["target"]);
        Assert.Null(approve["confirm"]);
        var reject = actions.Single(a => (string?)a["actionType"] == "Reject");
        Assert.Equal(false, reject["allowed"]);
        Assert.Equal("Not yours", reject["deniedReason"]);
        Assert.Equal(true, reject["requireComment"]);
        Assert.Equal("danger", reject["tone"]);
        Assert.NotNull(reject["confirm"]);
        Assert.All(actions, a => Assert.Equal(42, a["instanceId"]));
        Assert.Equal("تأیید", Rows("actions", fa: true).First()["label"]);
    }

    [Fact]
    public void A_workflow_that_is_not_running_offers_no_action()
    {
        Assert.Empty(Rows("actions", status: "Completed"));
        Assert.Equal("Completed", Rows("instance", status: "Completed").Single()["status"]);
    }

    [Fact]
    public void The_history_is_newest_first_with_the_route_the_actor_and_the_title_in_the_readers_language()
    {
        var history = Rows("history", fa: true);
        Assert.Equal("ارسال شد", history[0]["title"]);
        Assert.Equal("پیش‌نویس → بررسی", history[0]["detail"]);
        Assert.Equal("Sara Ahmadi", history[0]["actor"]);
        Assert.Equal("ready", history[0]["comment"]);
        Assert.Equal("پیش‌نویس", history[1]["detail"]);                           // the start has only the stage it led to
        Assert.Equal("Started", Rows("history")[1]["title"]);
    }

    [Fact]
    public void Without_a_part_every_row_comes_and_the_instance_names_its_current_stage()
    {
        var all = Rows(null, fa: true);
        Assert.Equal(1 + 3 + 2 + 2, all.Count);
        Assert.Equal("بررسی", all.Single(r => (string?)r["part"] == "instance")["stage"]);
    }

    [Fact]
    public void The_data_source_names_a_record_type_and_a_workflow()
    {
        var provider = new RecordWorkflowProvider(null!);
        Assert.Equal(2, provider.ValidateParameters(new JsonObject()).Count);
        Assert.Empty(provider.ValidateParameters(new JsonObject { ["recordType"] = "km-article", ["workflow"] = "km-article-review" }));
        Assert.Single(provider.ValidateParameters(new JsonObject { ["recordType"] = "km-article", ["workflow"] = "Bad Key" }));
    }
}
