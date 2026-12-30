using System.Text.Json.Nodes;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1120: workflow-rows, the flow of a record as rows: its parameters, whose turn it is and what happened since the last start.</summary>
public sealed class WorkflowRowsTests
{
    [Theory]
    [InlineData("""{ "model": "shop.order", "rows": "instance", "flow": "shop.order-approval" }""", null)]
    [InlineData("""{ "model": "shop.order", "rows": "tasks" }""", null)]
    [InlineData("""{ "model": "shop.order" }""", "/rows")]
    [InlineData("""{ "model": "shop.order", "rows": "all" }""", "/rows")]
    [InlineData("""{ "model": "shop.order", "rows": "history", "flow": "order approval" }""", "/flow")]
    [InlineData("""{ "model": "shop.order", "rows": "history", "colour": "red" }""", "/colour")]
    public void The_parameters_are_checked(string parameters, string? pointer)
    {
        var errors = new WorkflowRowsProvider(null!).ValidateParameters((JsonObject)JsonNode.Parse(parameters)!);
        if (pointer is null) Assert.Empty(errors); else Assert.Contains(errors, e => e.Pointer == pointer);
    }

    private static readonly ModelFlow Flow = ModelFlow.Parse("shop.order-approval", """
        { "slug": "order-approval", "of": "shop.order",
          "statuses": [ { "slug": "check", "title": { "en": "Check", "fa": "بررسی" }, "initial": true }, { "slug": "done", "title": { "en": "Done", "fa": "پایان" }, "final": true } ],
          "transitions": [ { "slug": "approve-check", "from": ["check"], "to": "done", "action": "Approve", "roles": ["QAManager", "SystemAdmin"] } ] }
        """)!;

    [Theory]
    [InlineData("QAManager", true)]
    [InlineData("QAManagers", false)]
    [InlineData(null, false)]
    public void A_step_is_mine_when_one_of_its_roles_is_mine(string? role, bool mine)
    {
        var row = WorkflowRowsProvider.InstanceRow(Flow, 7, new FlowTask(1, "check", DateTime.UtcNow, []), null, null, role is null ? [] : [role], "en");
        Assert.Equal((7, "Check", "Running", "QAManager / SystemAdmin", mine), ((int)row["recordId"]!, (string)row["stage"]!, (string)row["status"]!, (string)row["owner"]!, (bool)row["mine"]!));
    }

    [Fact]
    public void A_vote_waits_for_those_who_have_not_voted_and_an_ended_flow_for_nobody()
    {
        VoteSlot[] slots = [new(1, "role:Unit:3", "Approve", "a", DateTime.UtcNow), new(2, "role:Unit:4", "Pending", null, null)];
        var open = WorkflowRowsProvider.InstanceRow(Flow, 7, new FlowTask(1, "check", DateTime.UtcNow, []), null, slots, ["Unit:3"], "en");
        Assert.Equal(("Unit:4", false), ((string)open["owner"]!, (bool)open["mine"]!));
        var ended = WorkflowRowsProvider.InstanceRow(Flow, 7, new FlowTask(2, "done", DateTime.UtcNow, []), null, null, ["QAManager"], "fa");
        Assert.Equal(("", "Done", "", false), ((string)ended["stage"]!, (string)ended["status"]!, (string)ended["owner"]!, (bool)ended["mine"]!));
        Assert.NotNull(ended["completed"]);
        Assert.Equal(("پایان", "Running"), ((string)ended["statusText"]!, (string)open["statusText"]!));   // the reader's word beside the one conditions compare with
    }

    [Fact]
    public void The_history_is_that_of_the_last_run_the_oldest_first()
    {
        static Dictionary<string, object?> Row(string? transition, string? from, string to, int minute)
            => new() { ["transition"] = transition, ["from-status"] = from, ["to-status"] = to, ["created-at"] = new DateTime(2026, 12, 1, 8, minute, 0, DateTimeKind.Utc) };
        var newestFirst = new[] { Row("approve-check", "check", "done", 4), Row(null, null, "check", 3), Row("approve-check", "check", "done", 2), Row(null, null, "check", 1) };
        var rows = WorkflowRowsProvider.HistoryRows(Flow, WorkflowRowsProvider.SinceStart(newestFirst), "en").ToList();
        Assert.Equal([("Started", "", "Check", ""), ("Approved", "Check", "", "Approved")], rows.Select(r => ((string)r["actionType"]!, (string)r["fromStage"]!, (string)r["toStage"]!, (string)r["decision"]!)));
        var persian = WorkflowRowsProvider.HistoryRows(Flow, WorkflowRowsProvider.SinceStart(newestFirst), "fa").Last();
        Assert.Equal(("تأیید شد", "بررسی"), ((string)persian["actionType"]!, (string)persian["fromStage"]!));
    }
}
