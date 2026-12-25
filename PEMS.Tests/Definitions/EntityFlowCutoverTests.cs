using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Persistence.Context;
using PEMS.Web.Definitions;
using PEMS.Domain.Entities;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1300 (E2-IC1a, spec IC1 and ruling 3): the cut-over of an EF entity flow, pure. A <c>legacy</c> block with <c>entity</c> maps the entity's stored status column through an explicit, case
/// sensitive <c>values</c> map, imports its <c>*StatusHistory</c> rows as legacy history rows, decides by the column first (the instance only supplies the open task) and is checked here, not by C2.
/// </summary>
public sealed class EntityFlowCutoverTests
{
    private const string Moc = """
        { "entity": "MOC", "businessObjectType": "MOC", "workflow": "moc",
          "values": { "PendingRiskAssessment": "pending-risk-assessment", "PendingApproval": "pending-approval", "PendingSeniorApproval": "pending-senior-approval",
                      "Approved": "approved", "Implementing": "implementing", "PendingClosure": "pending-closure", "Closed": "closed", "Rejected": "rejected" },
          "stages": { "RiskAssessment": "pending-risk-assessment", "Approval": "pending-approval", "SeniorApproval": "pending-senior-approval", "Closure": "pending-closure" },
          "histories": [] }
        """;

    private const string Isolation = """
        { "entity": "IsolationPoint",
          "values": { "Requested": "requested", "Isolated": "isolated", "Verified": "verified", "Deisolated": "deisolated", "Cancelled": "cancelled" },
          "histories": [ { "table": "IsolationStatusHistories", "key": "IsolationPointId", "from": "FromStatus", "to": "ToStatus", "by": "ChangedById", "at": "ChangedDate", "comment": "Reason" } ] }
        """;

    private static readonly string[] MocStatuses = ["pending-risk-assessment", "pending-approval", "pending-senior-approval", "approved", "implementing", "pending-closure", "closed", "rejected"];
    private static readonly string[] IsolationStatuses = ["requested", "isolated", "verified", "deisolated", "cancelled"];

    private static EntityFlowLegacy Parse(string json) => EntityFlowCutover.Parse(JsonNode.Parse(json))!;

    private static IReadOnlyDictionary<string, object?> Row(int id, string? from, string to, int by, DateTime at, string? reason) => new Dictionary<string, object?>
    {
        ["IsolationPointId"] = id, ["FromStatus"] = from, ["ToStatus"] = to, ["ChangedById"] = by, ["ChangedDate"] = at, ["Reason"] = reason,
    };

    private static string? User(object? id) => id is 7 ? "desk.agent" : null;

    [Fact]
    public void A_stored_value_maps_through_the_values_map_case_sensitively()
    {
        var legacy = Parse(Moc);
        Assert.Equal(new EntityValue("PendingClosure", "pending-closure", true), EntityFlowCutover.ValueOf(legacy, "PendingClosure"));
        Assert.False(EntityFlowCutover.ValueOf(legacy, "pendingclosure").Mapped);
        Assert.False(EntityFlowCutover.ValueOf(legacy, "PENDINGCLOSURE").Mapped);
    }

    [Fact]
    public void A_value_missing_from_the_map_is_reported_and_left_unchanged()
    {
        var legacy = Parse(Moc);
        var value = EntityFlowCutover.ValueOf(legacy, "OnHold");
        Assert.False(value.Mapped);
        Assert.Equal("OnHold", value.Status);
        var decision = EntityFlowCutover.Decide(legacy, "OnHold", instanceType: null, instanceStage: null);
        Assert.Equal("OnHold", decision.Status);
        Assert.Contains("OnHold", decision.Report);
    }

    [Fact]
    public void The_column_wins_over_a_disagreeing_instance_and_the_row_is_reported()
    {
        var legacy = Parse(Moc);
        // MOC PendingClosure is set by the service with no runtime move (MOCService.cs:150-156): the instance still stands at Approval.
        var decision = EntityFlowCutover.Decide(legacy, "PendingClosure", "MOC", "Approval");
        Assert.True(decision.Applies);
        Assert.Equal("pending-closure", decision.Status);
        Assert.NotNull(decision.Report);
        Assert.Contains("Approval", decision.Report);

        var agreeing = EntityFlowCutover.Decide(legacy, "PendingApproval", "MOC", "Approval");
        Assert.Equal("pending-approval", agreeing.Status);
        Assert.Null(agreeing.Report);
    }

    [Fact]
    public void Status_history_table_rows_become_legacy_history_rows_in_time_order()
    {
        var legacy = Parse(Isolation);
        var t0 = new DateTime(2026, 1, 1, 8, 0, 0, DateTimeKind.Utc);
        var existing = new[] { new EntityHistoryRow("41", "requested", "isolated", "desk.lead", t0.AddHours(1), null, Legacy: false) };
        var rows = new[]
        {
            Row(41, "Isolated", "Verified", 7, t0.AddHours(2), "checked"),
            Row(41, null, "Requested", 9, t0, null),
            Row(41, "Isolated", "Verified", 7, t0.AddHours(2), "checked"),
        };
        var result = EntityFlowCutover.HistoryOf(legacy, legacy.Histories[0], rows, existing, User);

        Assert.Equal(4, result.Rows.Count); // merged, not de-duplicated (G13)
        Assert.Equal(result.Rows.OrderBy(r => r.At).Select(r => r.At), result.Rows.Select(r => r.At));
        Assert.Equal(new EntityHistoryRow("41", null, "requested", null, t0, null, Legacy: true) { Employee = 9, Action = "Requested" }, result.Rows[0]);
        Assert.False(result.Rows[1].Legacy);
        Assert.Equal(new EntityHistoryRow("41", "isolated", "verified", "desk.agent", t0.AddHours(2), "checked", Legacy: true) { Employee = 7, Action = "Verified" }, result.Rows[2]);
        Assert.Equal(1, result.UnknownUsers);
        Assert.Equal(0, result.UnmappedValues);
    }

    [Fact]
    public void Both_lifecycles_of_one_entity_map_into_one_flow()
    {
        // WorkOrder V2 and legacy: the union of both value maps; a legacy-only status is a flow status with no inbound transition (G14).
        const string block = """
            { "entity": "WorkOrder", "businessObjectType": "WorkOrder", "workflow": "work-order",
              "values": { "Open": "open", "Draft": "draft", "InProgress": "in-progress", "Completed": "completed", "Closed": "closed" } }
            """;
        var legacy = Parse(block);
        string[] flow = ["open", "draft", "in-progress", "completed", "closed"];
        Assert.Empty(EntityFlowCutover.Check(JsonNode.Parse(block), flow));
        Assert.Equal("open", EntityFlowCutover.ValueOf(legacy, "Open").Status);
        Assert.Equal("in-progress", EntityFlowCutover.ValueOf(legacy, "InProgress").Status);
    }

    [Fact]
    public void A_row_without_a_running_instance_is_taken_up_only_when_the_block_says_so()
    {
        static JsonObject Block(string unstarted) { var o = JsonNode.Parse(Moc)!.AsObject(); o["unstarted"] = JsonNode.Parse(unstarted); return o; }
        var block = Block("""{ "initiator": "requester", "otherwise": "approved", "set": { "reason": "Old", "step": null } }""");
        Assert.Empty(EntityFlowCutover.Check(block, MocStatuses));
        var legacy = EntityFlowCutover.Parse(block)!;
        Assert.Equal(("requester", "approved", "Old", (string?)null), (legacy.Unstarted!.Initiator, legacy.Unstarted.Otherwise, legacy.Unstarted.Set["reason"], legacy.Unstarted.Set["step"]));
        var flow = ModelFlow.Parse("desk.change", """
            { "flow": { "slug": "change", "model": "change" },
              "statuses": [ { "slug": "pending-approval", "title": { "fa": "ا", "en": "A" }, "initial": true, "responsible": { "kind": "responsibility", "key": "Approver" } }, { "slug": "approved", "title": { "fa": "ب", "en": "B" } } ],
              "transitions": [ { "slug": "approve", "title": { "fa": "ت", "en": "C" }, "from": ["pending-approval"], "to": "approved" } ] }
            """)!;
        var waiting = EntityFlowCutover.Decide(legacy, "PendingApproval", null, null);
        Assert.True(EntityFlowCutover.TakesUp(legacy, flow, waiting, running: false));
        Assert.False(EntityFlowCutover.TakesUp(legacy, flow, waiting, running: true));
        Assert.False(EntityFlowCutover.TakesUp(Parse(Moc), flow, waiting, running: false));                                       // no unstarted: as before
        Assert.False(EntityFlowCutover.TakesUp(legacy, flow, EntityFlowCutover.Decide(legacy, "Approved", null, null), false));   // nobody is waited for
        Assert.Contains(EntityFlowCutover.Check(Block("""{ "otherwise": "nowhere" }"""), MocStatuses), e => e.Pointer == "/legacy/unstarted/otherwise");
        Assert.Contains(EntityFlowCutover.Check(Block("""{ "otherwise": "approved", "set": { "reason": 1 } }"""), MocStatuses), e => e.Pointer == "/legacy/unstarted/set");
        Assert.Contains(EntityFlowCutover.Check(Block("""{ "otherwise": "approved", "who": "x" }"""), MocStatuses), e => e.Pointer == "/legacy/unstarted/who");
    }

    [Fact]
    public void The_person_of_the_open_step_is_read_from_the_steps_of_the_record()   // SCRUM-1386
    {
        static JsonObject Block(string assigned) { var o = JsonNode.Parse(Moc)!.AsObject(); o["unstarted"] = new JsonObject { ["otherwise"] = "approved", ["assigned"] = JsonNode.Parse(assigned) }; return o; }
        var block = Block("""{ "model": "desk.step", "match": "change", "employee": "assigned-to", "where": { "status": "Active" } }""");
        Assert.Empty(EntityFlowCutover.Check(block, MocStatuses));
        var assigned = EntityFlowCutover.Parse(block)!.Unstarted!.Assigned!;
        Assert.Equal(("desk.step", "change", "assigned-to"), (assigned.Model, assigned.Match, assigned.Employee));
        foreach (var wrong in new[] { """{ "model": "desk.step", "match": "change" }""", """{ "model": "x", "match": "change", "employee": "e" }""", """{ "model": "desk.step", "match": "change", "employee": "e", "who": 1 }""", "1" })
            Assert.Contains(EntityFlowCutover.Check(Block(wrong), MocStatuses), e => e.Pointer == "/legacy/unstarted/assigned");
    }

    [Fact]
    public void A_row_on_a_stage_an_administrator_added_keeps_the_status_of_its_column()   // SCRUM-1386
    {
        var legacy = Parse(Moc);
        Assert.Equal(("pending-approval", (string?)null), (EntityFlowCutover.DecideAdded(legacy, "PendingApproval", "RiskAssessment").Status, EntityFlowCutover.DecideAdded(legacy, "PendingApproval", "RiskAssessment").Report));
        Assert.Equal("pending-risk-assessment", EntityFlowCutover.DecideAdded(legacy, "LegalCheck", "RiskAssessment").Status);   // the added stage wrote its own value
    }

    [Fact]
    public void An_entity_without_a_platform_flow_imports_its_values_and_history_and_has_no_instance_step()
    {
        var legacy = Parse(Isolation);
        Assert.False(legacy.HasInstanceStep);
        Assert.Empty(EntityFlowCutover.Check(JsonNode.Parse(Isolation), IsolationStatuses));
        Assert.Equal("cancelled", EntityFlowCutover.ValueOf(legacy, "Cancelled").Status); // ruling 3
        var decision = EntityFlowCutover.Decide(legacy, "Verified", instanceType: null, instanceStage: null);
        Assert.True(decision.Applies);
        Assert.Equal("verified", decision.Status);
        Assert.False(decision.InstanceStep);
        var history = EntityFlowCutover.HistoryOf(legacy, legacy.Histories[0], [Row(5, "Requested", "Cancelled", 7, DateTime.UtcNow, "x")], [], User);
        Assert.Single(history.Rows);
        Assert.True(history.Rows[0].Legacy);
    }

    [Fact]
    public void Instances_of_other_business_object_types_are_left_alone()
    {
        var legacy = Parse(Moc);
        var decision = EntityFlowCutover.Decide(legacy, "PendingApproval", "TechnicalQuery", "Approval");
        Assert.False(decision.Applies);
        Assert.Null(decision.Status);
        Assert.True(EntityFlowCutover.Decide(legacy, "PendingApproval", "MOC", "Approval").InstanceStep);
    }

    [Fact]
    public void legacy_values_must_cover_every_status_of_the_flow_it_names()
    {
        Assert.Empty(EntityFlowCutover.Check(JsonNode.Parse(Moc), MocStatuses));
        var missing = EntityFlowCutover.Check(JsonNode.Parse(Moc), [.. MocStatuses, "on-hold"]);
        Assert.Contains(missing, e => e.Pointer == "/legacy/values" && e.Message.Contains("on-hold"));
        var unknown = EntityFlowCutover.Check(JsonNode.Parse(Moc), MocStatuses.Where(s => s != "rejected").ToArray());
        Assert.Contains(unknown, e => e.Pointer == "/legacy/values/Rejected");
        var badStage = EntityFlowCutover.Check(JsonNode.Parse(Moc.Replace("\"Closure\": \"pending-closure\"", "\"Closure\": \"closing\"")), MocStatuses);
        Assert.Contains(badStage, e => e.Pointer == "/legacy/stages/Closure");
    }

    [Fact]
    public void An_entity_block_needs_no_four_ends_and_a_block_without_entity_is_not_checked_here()
    {
        Assert.True(EntityFlowCutover.IsEntityBlock(JsonNode.Parse(Moc)));
        Assert.DoesNotContain(EntityFlowCutover.Check(JsonNode.Parse(Moc), MocStatuses), e => e.Message.Contains("cancelled") || e.Message.Contains("returned"));
        var recordWorkflow = JsonNode.Parse("""{ "workflow": "desk.ticket", "stages": { "Open": "open" } }""");
        Assert.False(EntityFlowCutover.IsEntityBlock(recordWorkflow));
        Assert.Empty(EntityFlowCutover.Check(recordWorkflow, ["open", "closed"]));
        Assert.Null(EntityFlowCutover.Parse(recordWorkflow));
    }

    [Fact]
    public async Task The_workflow_keyed_check_checks_an_entity_block_against_the_flows_statuses_and_leaves_other_blocks_to_C2()
    {
        var check = new EntityFlowCheck();
        Assert.Equal("workflow", check.Kind);
        var flow = new JsonObject
        {
            ["slug"] = "moc", ["model"] = "moc", ["transitions"] = new JsonArray(), ["legacy"] = JsonNode.Parse(Moc),
            ["statuses"] = new JsonArray(MocStatuses.Select(s => (JsonNode?)new JsonObject { ["slug"] = s }).ToArray()),
        };
        Assert.Empty(await check.CheckAsync("core", "desk.moc", flow.ToJsonString()));

        flow["statuses"]!.AsArray().Add(new JsonObject { ["slug"] = "on-hold" });
        Assert.Contains(await check.CheckAsync("core", "desk.moc", flow.ToJsonString()), e => e.Pointer == "/legacy/values" && e.Message.Contains("on-hold"));

        flow["legacy"] = JsonNode.Parse("""{ "workflow": "desk.ticket", "stages": { "Open": "open" } }""");
        Assert.Empty(await check.CheckAsync("core", "desk.moc", flow.ToJsonString()));
    }

    [Fact]
    public void Each_status_history_table_is_read_through_its_EF_table_and_columns_and_an_unknown_one_is_reported()
    {
        // a SQL Server model with no connection: the EF table and column names, nothing is opened
        using var db = new PEMSDbContext(new DbContextOptionsBuilder<PEMSDbContext>().UseSqlServer("Server=cutover.invalid;Database=none;Trusted_Connection=True;TrustServerCertificate=True").Options);
        var (sql, problem) = EntityFlowCutover.HistorySelect(db.Model, Parse(Isolation).Histories[0]);
        Assert.Null(problem);
        Assert.Equal("SELECT [IsolationPointId], [FromStatus], [ToStatus], [ChangedById], [ChangedDate], [Reason] FROM [dbo].[IsolationStatusHistories]", sql);

        // the 9 *StatusHistory tables of the spec (G13) share these columns
        foreach (var (table, key) in new[] { ("IrnReceiptStatusHistories", "IrnReceiptId"), ("WorkRequestStatusHistories", "WorkRequestId"), ("PermitStatusHistories", "PermitId"),
                     ("WorkOrderStatusHistories", "WorkOrderId"), ("StoreRequisitionStatusHistories", "StoreRequisitionId"), ("GasTestStatusHistories", "GasTestId"),
                     ("SimopsConflictStatusHistories", "SimopsConflictId"), ("ShiftHandoverStatusHistories", "ShiftHandoverId") })
            Assert.Null(EntityFlowCutover.HistorySelect(db.Model, new EntityHistoryMap(table, key, "FromStatus", "ToStatus", "ChangedById", "ChangedDate", "Reason")).Problem);

        var noTable = EntityFlowCutover.HistorySelect(db.Model, new EntityHistoryMap("Nope; DROP TABLE x", "Id", null, "ToStatus", null, "ChangedDate", null));
        Assert.Null(noTable.Sql);
        Assert.Contains("is not a table", noTable.Problem);
        var noColumn = EntityFlowCutover.HistorySelect(db.Model, new EntityHistoryMap("IsolationStatusHistories", "IsolationPointId", null, "NewStatus", null, "ChangedDate", null));
        Assert.Null(noColumn.Sql);
        Assert.Contains("'NewStatus'", noColumn.Problem);
    }

    [Fact]
    public void Status_history_times_read_without_a_kind_are_server_local_and_stored_as_utc()
    {
        var legacy = Parse(Isolation);
        var local = new DateTime(2026, 3, 1, 10, 30, 0, DateTimeKind.Unspecified);
        var rows = EntityFlowCutover.HistoryOf(legacy, legacy.Histories[0], [Row(5, "Requested", "Isolated", 7, local, null)], [], User).Rows;
        Assert.Equal(DateTime.SpecifyKind(local, DateTimeKind.Local).ToUniversalTime(), rows[0].At);
        Assert.Equal(DateTimeKind.Utc, rows[0].At.Kind);
    }

    private const string MocFlow = """
        { "slug": "moc", "model": "moc",
          "statuses": [ { "slug": "pending-risk-assessment", "initial": true }, { "slug": "pending-approval" }, { "slug": "pending-senior-approval" }, { "slug": "approved" },
                        { "slug": "implementing" }, { "slug": "pending-closure" }, { "slug": "closed", "final": true }, { "slug": "rejected", "final": true } ],
          "transitions": [
            { "slug": "assess", "from": [ "pending-risk-assessment" ], "to": "pending-approval" },
            { "slug": "approve", "from": [ "pending-approval" ], "to": "approved" },
            { "slug": "escalate", "from": [ "pending-approval" ], "to": "pending-senior-approval" },
            { "slug": "reject", "from": [ "pending-approval", "pending-senior-approval" ], "to": "rejected" },
            { "slug": "reject-late", "from": [ "pending-senior-approval" ], "to": "rejected" } ] }
        """;

    private static ModelFlow Flow() => ModelFlow.Parse("desk.moc", MocFlow)!;

    [Fact]
    public void An_open_stage_carries_its_candidates_over_unchanged()
    {
        var assigned = new DateTime(2026, 2, 1, 9, 0, 0, DateTimeKind.Unspecified);
        FlowCandidate[] first = [new(11, true, "line manager"), new(12, false, "deputy, not selected")];
        FlowCandidate[] second = [new(13, true, null)];
        var task = EntityFlowCutover.Carry([new PendingStage(assigned.AddHours(3), "Resolved", "late", second), new PendingStage(assigned, "Resolved", "first", first)])!;

        Assert.Equal(first.Concat(second), task.Candidates.OrderBy(c => c.Employee));   // every row as it was: the unselected one kept, none resolved again
        Assert.Equal(DateTime.SpecifyKind(assigned, DateTimeKind.Local).ToUniversalTime(), task.EnteredAt);   // the earliest pending assignment, server local to UTC
        Assert.Equal(("Resolved", "first"), (task.State, task.Details));
        Assert.Null(EntityFlowCutover.Carry([]));
    }

    [Fact]
    public void Old_instance_history_maps_its_stages_through_C2s_Map_2_and_only_a_start_row_is_a_start()
    {
        var legacy = Parse(Moc);
        Assert.Equal("Approval", EntityFlowCutover.StageKey(legacy, "Approval", "Manager approval"));   // the business status when it is a key
        Assert.Equal("Closure", EntityFlowCutover.StageKey(legacy, null, "Closure"));                   // else the stage name
        var local = new DateTime(2026, 1, 5, 8, 0, 0, DateTimeKind.Unspecified);
        var utc = DateTime.SpecifyKind(local, DateTimeKind.Local).ToUniversalTime();
        var statuses = new Dictionary<int, string> { [1] = "pending-risk-assessment", [2] = "pending-approval", [3] = "pending-senior-approval" };
        var users = new Dictionary<int, string> { [5] = "desk.agent", [6] = "desk.lead" };
        var owner = new WorkflowInstance { WorkflowInstanceId = 90, BusinessObjectType = "MOC", BusinessObjectId = 41, InitiatedById = 5 };
        EntityHistoryInsert Step(string action, int? from, int? to, int? user, string? comment = null)
            => EntityFlowCutover.InstanceHistory(Flow(), legacy, new WorkflowHistory { WorkflowInstanceId = 90, ActionType = action, FromStageId = from, ToStageId = to, UserId = user, Comment = comment, Role = "MOC.Role", ActionDate = local },
                owner, statuses, users);

        Assert.Equal(new EntityHistoryInsert(41, null, null, "pending-risk-assessment", null, "MOC.Role", "desk.agent", 5, Legacy: false, "Start", utc), Step("Start", null, 1, 9));   // the initiator, not the row's user

        var approve = Step("Approve", 1, 2, 6, "ok");
        Assert.Equal(("assess", true, "Approve", (int?)6, "desk.lead"), (approve.Transition, approve.Legacy, approve.Action, approve.Employee, approve.CreatedBy));

        // an end row (no next stage): an EF block has no ends, so no to and no transition; the old action name stays
        var reject = Step("Reject", 3, null, 8, "no");
        Assert.Null(reject.Transition);
        Assert.Null(reject.To);
        Assert.Null(reject.CreatedBy);   // employee 8 has no user
        Assert.Equal(("pending-senior-approval", "Reject", true), (reject.From, reject.Action, reject.Legacy));

        var skip = Step("AutoSkip", 2, 3, null, "no senior needed");
        Assert.Equal(("auto-skip: no senior needed", (int?)null, true), (skip.Comment, skip.Employee, skip.Legacy));   // an AutoSkip row never changes the initiator
    }

    [Fact]
    public void A_status_history_row_takes_the_one_matching_transition_else_keeps_its_old_value()
    {
        var at = new DateTime(2026, 1, 5, 8, 0, 0, DateTimeKind.Utc);
        var matched = EntityFlowCutover.FromStatusHistory(Flow(), 41, new EntityHistoryRow("41", "pending-approval", "approved", "desk.lead", at, "fine", Legacy: true) { Employee = 6, Action = "Approved" });
        Assert.Equal(new EntityHistoryInsert(41, "approve", "pending-approval", "approved", "fine", null, "desk.lead", 6, Legacy: true, "Approved", at), matched);

        var unmatched = EntityFlowCutover.FromStatusHistory(Flow(), 41, new EntityHistoryRow("41", "approved", "pending-closure", null, at, null, Legacy: true) { Action = "PendingClosure" });
        Assert.Null(unmatched.Transition);
        Assert.Equal(("PendingClosure", true), (unmatched.Action, unmatched.Legacy));

        // two transitions lead from senior approval to rejected: no single match
        Assert.Null(EntityFlowCutover.FromStatusHistory(Flow(), 41, new EntityHistoryRow("41", "pending-senior-approval", "rejected", null, at, null, Legacy: true) { Action = "Rejected" }).Transition);
    }

    [Fact]
    public void businessObjectType_without_entity_is_refused()
    {
        var errors = EntityFlowCutover.Check(JsonNode.Parse("""{ "businessObjectType": "MOC", "values": { "Closed": "closed" } }"""), ["closed"]);
        Assert.Contains(errors, e => e.Pointer == "/legacy/entity" && e.Code == "required");
        var stagesWithoutType = EntityFlowCutover.Check(JsonNode.Parse("""{ "entity": "IsolationPoint", "values": { "Requested": "requested" }, "stages": { "A": "requested" } }"""), ["requested"]);
        Assert.Contains(stagesWithoutType, e => e.Pointer == "/legacy/businessObjectType");
    }
}
