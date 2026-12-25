using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1303 (redesign C2): the cut-over of a record workflow to its model flow. The maps are pure (<see cref="ModelFlowCutover.StoredMap"/>, <see cref="ModelFlowCutover.StatusOf"/>,
/// <see cref="ModelFlowCutover.HistoryRow"/>); the run reads and closes the old workflow tables on EF InMemory and writes the model side through a recording <see cref="ICutoverTarget"/>
/// (the SQL target runs in ModelFlowCutoverSqlTests). Synthetic slugs only (desk.request, old workflow desk-request-approval).
/// </summary>
public sealed class ModelFlowCutoverTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 9, 20, 9, 0, 0);
    private readonly PEMSDbContext Ctx = PemsDbContextFactory.CreateInMemory("cut-over-" + Guid.NewGuid());

    public void Dispose() => Ctx.Dispose();

    private const string Legacy = """
        "legacy": { "module": "Desk", "context": "Request", "recordType": "desk-request", "stages": { "review": "review", "head-approval": "head-approval" },
                    "completed": "approved", "rejected": "rejected", "returned": "draft", "cancelled": "cancelled" }
        """;

    private const string FlowJson = """
        { "slug": "request", "model": "request",
        """ + Legacy + """
        ,
          "statuses": [
            { "slug": "draft", "title": { "en": "Draft", "fa": "پیش‌نویس" }, "initial": true },
            { "slug": "review", "title": { "en": "Review", "fa": "بررسی" } },
            { "slug": "head-approval", "title": { "en": "Head approval", "fa": "تأیید رئیس" }, "responsible": { "kind": "requester-manager", "level": 1, "skip": "approve" } },
            { "slug": "approved", "title": { "en": "Approved", "fa": "تأییدشده" }, "final": true },
            { "slug": "rejected", "title": { "en": "Rejected", "fa": "ردشده" }, "final": true },
            { "slug": "cancelled", "title": { "en": "Cancelled", "fa": "لغوشده" }, "final": true } ],
          "transitions": [
            { "slug": "submit", "title": { "en": "Submit", "fa": "ارسال" }, "from": [ "draft" ], "to": "review", "start": true },
            { "slug": "approve-review", "title": { "en": "Approve", "fa": "تأیید" }, "from": [ "review" ], "to": "head-approval" },
            { "slug": "approve", "title": { "en": "Approve", "fa": "تأیید" }, "from": [ "head-approval" ], "to": "approved" },
            { "slug": "reject", "title": { "en": "Reject", "fa": "رد" }, "from": [ "review" ], "to": "rejected" },
            { "slug": "cancel", "title": { "en": "Cancel", "fa": "لغو" }, "from": [ "draft" ], "to": "cancelled" } ] }
        """;

    // ruling 1: a flow whose initial status is responsible (the old workflow started on create)
    private const string ResponsibleFirstJson = """
        { "slug": "request", "model": "request",
        """ + Legacy + """
        ,
          "statuses": [
            { "slug": "head-approval", "title": { "en": "Head approval", "fa": "تأیید رئیس" }, "initial": true, "responsible": { "kind": "requester-manager", "level": 1, "skip": "approve" } },
            { "slug": "review", "title": { "en": "Review", "fa": "بررسی" } },
            { "slug": "draft", "title": { "en": "Draft", "fa": "پیش‌نویس" } },
            { "slug": "approved", "title": { "en": "Approved", "fa": "تأییدشده" }, "final": true },
            { "slug": "rejected", "title": { "en": "Rejected", "fa": "ردشده" }, "final": true },
            { "slug": "cancelled", "title": { "en": "Cancelled", "fa": "لغوشده" }, "final": true } ],
          "transitions": [ { "slug": "approve", "title": { "en": "Approve", "fa": "تأیید" }, "from": [ "head-approval" ], "to": "approved" } ] }
        """;

    private const string ModelPayload = """
        { "fields": [
            { "slug": "title", "type": "text", "maxLength": 120, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "stage", "type": "status", "title": { "fa": "مرحله", "en": "Stage" } } ] }
        """;

    private static readonly ModelFlow Flow = ModelFlow.Parse("desk.request", FlowJson)!;
    private static readonly CutoverLegacy Map = CutoverLegacy.Of(JsonNode.Parse(FlowJson))!;
    private static readonly RecordType Type = ModelRecords.Parse("desk", "request", ModelPayload);

    private readonly WorkflowVersion _v1, _v2;
    private readonly WorkflowStage _review, _head, _oldReview, _oldHead, _added;

    public ModelFlowCutoverTests()
    {
        var def = new WorkflowDefinition { Name = "Desk request approval", Category = "Request", Module = "Desk" };
        Ctx.WorkflowDefinitions.Add(def);
        Ctx.SaveChanges();
        _v1 = new WorkflowVersion { WorkflowDefinitionId = def.WorkflowDefinitionId, VersionNumber = 1, Status = "Retired" };
        _v2 = new WorkflowVersion { WorkflowDefinitionId = def.WorkflowDefinitionId, VersionNumber = 2, Status = "Published" };
        Ctx.WorkflowVersions.AddRange(_v1, _v2);
        Ctx.SaveChanges();
        _review = new WorkflowStage { WorkflowVersionId = _v2.WorkflowVersionId, Name = "Review", StageOrder = 1, ResponsibleRole = "RoleA", BusinessStatus = "in-review" };
        _head = new WorkflowStage { WorkflowVersionId = _v2.WorkflowVersionId, Name = "Head approval", StageOrder = 2 };   // no business status: the record stored its name
        _oldReview = new WorkflowStage { WorkflowVersionId = _v1.WorkflowVersionId, Name = "Review", StageOrder = 1, ResponsibleRole = "RoleA" };
        _oldHead = new WorkflowStage { WorkflowVersionId = _v1.WorkflowVersionId, Name = "Head of unit approval", StageOrder = 2, BusinessStatus = "head-approval" };
        _added = new WorkflowStage { WorkflowVersionId = _v2.WorkflowVersionId, Name = "Legal check", StageOrder = 3 };   // SCRUM-1386: added on the administration page
        Ctx.WorkflowStages.AddRange(_review, _head, _oldReview, _oldHead, _added);
        Ctx.SaveChanges();
        Ctx.Users.AddRange(
            new ApplicationUser { Id = 501, UserName = "desk.requester", NormalizedUserName = "DESK.REQUESTER", EmployeeId = 7, FullName = "Desk Requester" },
            new ApplicationUser { Id = 502, UserName = "desk.reviewer", NormalizedUserName = "DESK.REVIEWER", EmployeeId = 21, FullName = "Desk Reviewer" });
        Ctx.SaveChanges();
    }

    private sealed class Target(params Dictionary<string, object?>[] rows) : ICutoverTarget
    {
        public bool Done;
        public ActionOutcome? StartRefusal;
        public List<(int Id, string Status)> Statuses { get; } = [];
        public List<(int Id, CutoverHistoryRow Row)> History { get; } = [];
        public List<(int Id, string Status, DateTime At, string? State)> Tasks { get; } = [];
        public List<(int Task, FlowCandidate Candidate)> Candidates { get; } = [];
        public List<(int Id, string User)> Starts { get; } = [];
        public CutoverReport? Ledger;

        public Task<bool> DoneAsync(CancellationToken ct) => Task.FromResult(Done);
        public Task<IReadOnlyList<Dictionary<string, object?>>> RecordsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<Dictionary<string, object?>>>(rows);
        public Task SetStatusAsync(int id, string status, CancellationToken ct) { Statuses.Add((id, status)); return Task.CompletedTask; }
        public Task AddHistoryAsync(int id, CutoverHistoryRow row, CancellationToken ct) { History.Add((id, row)); return Task.CompletedTask; }
        public Task<int> OpenTaskAsync(int id, string status, DateTime enteredAtUtc, string? state, string? details, CancellationToken ct) { Tasks.Add((id, status, enteredAtUtc, state)); return Task.FromResult(Tasks.Count); }
        public List<(int Task, CarriedVote Vote)> Votes { get; } = [];
        public Task AddVoteAsync(int task, int id, string status, CarriedVote vote, CancellationToken ct) { Votes.Add((task, vote)); return Task.CompletedTask; }
        public Dictionary<int, Dictionary<string, object?>[]> Reviews { get; } = [];
        public Task<IReadOnlyList<Dictionary<string, object?>>> ReviewsAsync(string recordType, string match, int id, CancellationToken ct)
            => Task.FromResult<IReadOnlyList<Dictionary<string, object?>>>(Reviews.GetValueOrDefault(id) ?? []);
        public HashSet<int> WithTask { get; } = [];
        public Task<bool> HasTaskAsync(int id, CancellationToken ct) => Task.FromResult(WithTask.Contains(id));
        public Task AddCandidateAsync(int task, FlowCandidate candidate, CancellationToken ct) { Candidates.Add((task, candidate)); return Task.CompletedTask; }
        public Task<ActionOutcome?> StartAsync(Dictionary<string, object?> row, string userName, CancellationToken ct) { Starts.Add((Convert.ToInt32(row["id"], CultureInfo.InvariantCulture), userName)); return Task.FromResult(StartRefusal); }
        public List<(int Id, string Status, int? Initiator)> Entered { get; } = [];
        public Task<ActionOutcome?> EnterAsync(Dictionary<string, object?> row, string status, int? initiator, CancellationToken ct) { Entered.Add((Convert.ToInt32(row["id"], CultureInfo.InvariantCulture), status, initiator)); return Task.FromResult<ActionOutcome?>(null); }
        public Task LedgerAsync(CutoverReport report, CancellationToken ct) { Ledger = report; Done = true; return Task.CompletedTask; }
    }

    private static Dictionary<string, object?> Record(int id, string? stored, string? creator = "desk.requester")
        => new() { ["id"] = id, ["title"] = "Request " + id, ["stage"] = stored, ["created-by"] = creator };

    private WorkflowInstance Instance(int record, string status, WorkflowStage? current, string recordType = "desk-request", int? initiator = 7)
    {
        var instance = new WorkflowInstance
        {
            WorkflowVersionId = _v2.WorkflowVersionId, Module = "Desk", BusinessObjectType = recordType, BusinessObjectId = record, Status = status, CurrentStageId = current?.WorkflowStageId,
            InitiatedById = initiator, StartDate = Now,
        };
        Ctx.WorkflowInstances.Add(instance);
        Ctx.SaveChanges();
        return instance;
    }

    private WorkflowHistory History(WorkflowInstance instance, WorkflowStage? from, WorkflowStage? to, string action, int? user, DateTime? at = null, string? comment = null)
    {
        var h = new WorkflowHistory { WorkflowInstanceId = instance.WorkflowInstanceId, FromStageId = from?.WorkflowStageId, ToStageId = to?.WorkflowStageId, ActionType = action, UserId = user, ActionDate = at ?? Now, Comment = comment };
        Ctx.WorkflowHistories.Add(h);
        Ctx.SaveChanges();
        return h;
    }

    private IReadOnlyDictionary<int, string> Statuses => ModelFlowCutover.Statuses(Flow, Map, [_review, _head, _oldReview, _oldHead]);

    private static IReadOnlyDictionary<string, string> Stored(params WorkflowStage[] rows) => ModelFlowCutover.StoredMap(ModelFlowCutover.Statuses(Flow, Map, rows), rows, Map);

    private Task<CutoverReport> RunAsync(Target target, string flowJson = FlowJson)
        => new ModelFlowCutoverRun(Ctx, Type, ModelFlow.Parse("desk.request", flowJson)!, Map, target).RunAsync(default);

    // ---- Map 1

    [Fact]
    public void A_value_stored_as_the_business_status_maps_to_its_slug()
        => Assert.Equal("review", Stored(_review, _head)["in-review"]);

    [Fact]
    public void A_value_stored_as_the_stage_name_maps_to_the_same_slug()
    {
        var map = Stored(_review, _head);
        Assert.Equal("head-approval", map["Head approval"]);   // the 25 old workflows without a business status, and a seeder-made install
        Assert.Equal("review", map["Review"]);
        Assert.Equal("head-approval", map["head-approval"]);
    }

    [Fact]
    public void A_name_longer_than_100_is_matched_on_its_cut_value()
    {
        var name = new string('n', 120);
        var flow = ModelFlow.Parse("desk.request", FlowJson.Replace("\"Head approval\"", "\"" + name + "\"", StringComparison.Ordinal))!;
        var row = new WorkflowStage { WorkflowStageId = 900, Name = name };

        var map = ModelFlowCutover.StoredMap(ModelFlowCutover.Statuses(flow, Map, [row]), [row], Map);

        Assert.Equal("head-approval", map[name[..100]]);
        Assert.False(map.ContainsKey(name));
    }

    [Fact]
    public void Stages_of_an_old_version_map_too()
        => Assert.Equal("head-approval", Stored(_review, _head, _oldReview, _oldHead)["Head of unit approval"]);

    [Fact]
    public void Completed_and_rejected_map_to_the_flows_end_statuses()
    {
        var map = Stored();
        Assert.Equal(("approved", "rejected"), (map["completed"], map["rejected"]));
    }

    // ---- the record's new status

    [Fact]
    public void A_returned_or_cancelled_instance_maps_by_its_state_not_its_stored_value()
    {
        var map = Stored(_review, _head);
        Assert.Equal("draft", ModelFlowCutover.StatusOf(new WorkflowInstance { Status = "Returned" }, Statuses, "in-review", map, Map, Flow));
        Assert.Equal("cancelled", ModelFlowCutover.StatusOf(new WorkflowInstance { Status = "Cancelled" }, Statuses, "in-review", map, Map, Flow));
        Assert.Equal("head-approval", ModelFlowCutover.StatusOf(new WorkflowInstance { Status = "Running", CurrentStageId = _head.WorkflowStageId }, Statuses, "in-review", map, Map, Flow));
    }

    [Fact]
    public async Task A_never_started_record_gets_the_initial_status()
    {
        var target = new Target(Record(1, null));

        await RunAsync(target);

        Assert.Equal(new[] { (1, "draft") }, target.Statuses);
        Assert.Empty(target.Starts);   // a role status: written, not started
    }

    [Fact]
    public async Task A_never_started_record_on_a_responsible_initial_status_is_started_by_its_creator()
    {
        var target = new Target(Record(1, null));

        var report = await RunAsync(target, ResponsibleFirstJson);

        Assert.Equal(new[] { (1, "desk.requester") }, target.Starts);   // ruling 1: as the old workflow started on create, with the creator's employee as the initiator
        Assert.Equal(new[] { (1, "head-approval") }, target.Statuses);
        Assert.True(report.Complete);
    }

    [Fact]
    public async Task A_never_started_record_whose_creator_has_no_employee_is_reported_and_left_unchanged()
    {
        var target = new Target(Record(1, null, creator: "nobody"));

        var report = await RunAsync(target, ResponsibleFirstJson);

        Assert.Empty(target.Starts);
        Assert.Empty(target.Statuses);
        Assert.Contains("record 1", Assert.Single(report.Unknown));
    }

    [Fact]
    public async Task A_value_no_map_knows_is_reported_and_left_unchanged()
    {
        var target = new Target(Record(1, "Archived"), Record(2, "in-review"));

        var report = await RunAsync(target);

        Assert.Equal(new[] { (2, "review") }, target.Statuses);
        Assert.Equal("record 1: the stored status 'Archived'", Assert.Single(report.Unknown));
        Assert.False(target.Ledger!.Complete);   // the cut-over is marked incomplete
    }

    // ---- Map 2

    [Fact]
    public void History_stage_ids_map_to_from_and_to_slugs()
    {
        var instance = Instance(1, "Running", _head);
        var row = ModelFlowCutover.HistoryRow(History(instance, _review, _head, "Approve", 21), instance, Statuses, Map, Flow, new Dictionary<int, string> { [21] = "desk.reviewer" });

        Assert.Equal(("review", "head-approval", "approve-review"), (row.From, row.To, row.Transition));
        Assert.Equal((true, "Approve"), (row.Legacy, row.Action));   // ruling 2: not a start row
    }

    /// <summary>SCRUM-1350: a row of an instance is a step of a started record: the transition of the legacy lifecycle between the same statuses does not hide the flow's own.</summary>
    [Fact]
    public void A_history_row_takes_the_transition_of_the_started_lifecycle()
    {
        var instance = Instance(1, "Running", _head);
        var own = Flow.Transitions.Single(t => t.Slug == "approve-review");
        var both = Flow with { Transitions = [.. Flow.Transitions.Where(t => t != own), own with { Lifecycle = ModelFlowActors.FlowLifecycle }, own with { Slug = "old-approve", Lifecycle = ModelFlowActors.LegacyLifecycle }] };

        Assert.Equal("approve-review", ModelFlowCutover.HistoryRow(History(instance, _review, _head, "Approve", 21), instance, Statuses, Map, both, new Dictionary<int, string>()).Transition);
    }

    [Fact]
    public void A_history_row_that_ends_the_instance_maps_its_to_status_by_its_action()
    {
        var instance = Instance(1, "Completed", null);
        CutoverHistoryRow Of(string action) => ModelFlowCutover.HistoryRow(History(instance, _review, null, action, 21), instance, Statuses, Map, Flow, new Dictionary<int, string>());

        Assert.Equal(("rejected", "reject"), (Of("Reject").To, Of("Reject").Transition));
        var returned = Of("Return");
        Assert.Null(returned.Transition);   // no review > draft step: the old action, legacy
        Assert.Equal(("draft", true, "Return"), (returned.To, returned.Legacy, returned.Action));
        Assert.Equal("cancelled", Of("Cancel").To);
        Assert.Equal("approved", Of("Approve").To);
        Assert.Equal("auto-skip: no manager", ModelFlowCutover.HistoryRow(History(instance, _review, null, "AutoSkip", null, comment: "no manager"), instance, Statuses, Map, Flow, new Dictionary<int, string>()).Comment);
    }

    [Fact]
    public async Task The_employee_of_a_history_row_becomes_the_user_name_and_an_unknown_one_is_counted()
    {
        var instance = Instance(1, "Completed", null);
        History(instance, null, _review, "Start", 7, Now.AddHours(-3));
        History(instance, _review, _head, "Approve", 21, Now.AddHours(-2));
        History(instance, _head, null, "Approve", 99, Now.AddHours(-1));
        var target = new Target(Record(1, "completed"));

        var report = await RunAsync(target);

        Assert.Equal(new[] { "desk.requester", "desk.reviewer", null }, target.History.Select(h => h.Row.CreatedBy));
        Assert.Equal(new int?[] { 7, 21, 99 }, target.History.Select(h => h.Row.Employee));
        Assert.Equal((3, 1), (report.History, report.HistoryWithoutUser));
    }

    [Fact]
    public void Action_dates_are_stored_as_utc()
    {
        var instance = Instance(1, "Running", _review);
        var local = new DateTime(2026, 6, 1, 10, 30, 0, DateTimeKind.Local);

        var row = ModelFlowCutover.HistoryRow(History(instance, null, _review, "Start", 7, local), instance, Statuses, Map, Flow, new Dictionary<int, string>());

        Assert.Equal(local.ToUniversalTime(), row.CreatedAtUtc);
        Assert.Equal(DateTimeKind.Utc, row.CreatedAtUtc.Kind);
    }

    [Fact]
    public void The_initiator_employee_is_kept_on_the_start_row()
    {
        var instance = Instance(1, "Running", _review, initiator: 7);
        var start = ModelFlowCutover.HistoryRow(History(instance, null, _review, "Start", 30), instance, Statuses, Map, Flow, new Dictionary<int, string>());
        var skip = ModelFlowCutover.HistoryRow(History(instance, _review, _head, "AutoSkip", null), instance, Statuses, Map, Flow, new Dictionary<int, string>());

        Assert.Null(start.Transition);
        Assert.Equal(7, start.Employee);
        Assert.False(start.Legacy);
        // ruling 2: B1 reads the initiator from start rows only, so a later AutoSkip row with no employee does not change it
        IReadOnlyDictionary<string, object?> Stored(CutoverHistoryRow r) => new Dictionary<string, object?> { ["transition"] = r.Transition, ["employee"] = r.Employee, ["legacy"] = r.Legacy };
        Assert.Equal(7, ModelFlowActors.Initiator(Flow, [Stored(skip), Stored(start)]));
    }

    // ---- open work carried over, then closed

    [Fact]
    public async Task A_running_responsibility_stage_carries_its_candidate_snapshot_over_unchanged()
    {
        var instance = Instance(1, "Running", _head);
        var assigned = new DateTime(2026, 6, 1, 8, 0, 0, DateTimeKind.Local);
        var stage = new WorkflowInstanceStage
        {
            WorkflowInstanceId = instance.WorkflowInstanceId, WorkflowStageId = _head.WorkflowStageId, Status = "Pending", AssignedDate = assigned, ResolutionState = "Resolved",
            Candidates =
            [
                new WorkflowInstanceStageCandidate { EmployeeId = 21, IsSelected = true, Reason = "RequesterManager" },
                new WorkflowInstanceStageCandidate { EmployeeId = 22, IsSelected = false, Reason = "RequesterManager" },
            ],
        };
        Ctx.WorkflowInstanceStages.Add(stage);
        Ctx.SaveChanges();
        var target = new Target(Record(1, "Head approval"));

        await RunAsync(target);

        Assert.Equal(new[] { (1, "head-approval", assigned.ToUniversalTime(), (string?)"Resolved") }, target.Tasks);
        Assert.Equal(new[] { (1, new FlowCandidate(21, true, "RequesterManager")), (1, new FlowCandidate(22, false, "RequesterManager")) }, target.Candidates);
        Assert.Equal(new[] { (1, "head-approval") }, target.Statuses);   // the stored stage name is rewritten as the flow's slug
    }

    [Fact]
    public async Task A_running_instance_and_its_pending_stages_are_closed()
    {
        var instance = Instance(1, "Running", _review);
        Ctx.WorkflowInstanceStages.Add(new WorkflowInstanceStage { WorkflowInstanceId = instance.WorkflowInstanceId, WorkflowStageId = _review.WorkflowStageId, Status = "Pending", AssignedToRole = "RoleA", AssignedDate = Now });
        Ctx.SaveChanges();
        var report = await RunAsync(new Target(Record(1, "in-review")));

        Assert.Equal("Migrated", Ctx.WorkflowInstances.Single(i => i.WorkflowInstanceId == instance.WorkflowInstanceId).Status);
        Assert.All(Ctx.WorkflowInstanceStages.Where(s => s.WorkflowInstanceId == instance.WorkflowInstanceId), s => Assert.Equal("Migrated", s.Status));
        Assert.Single(Ctx.WorkflowHistories, h => h.WorkflowInstanceId == instance.WorkflowInstanceId && h.ActionType == "Migrate");
        Assert.Equal((1, 1), (report.Tasks, report.Closed));
    }

    [Fact]
    public async Task A_record_on_a_stage_an_administrator_added_goes_on_from_the_step_before_it()   // SCRUM-1386
    {
        var instance = Instance(1, "Running", _added);
        History(instance, null, _review, "Start", 7);
        History(instance, _review, _added, "Approve", 21);
        Ctx.WorkflowInstanceStages.Add(new WorkflowInstanceStage { WorkflowInstanceId = instance.WorkflowInstanceId, WorkflowStageId = _added.WorkflowStageId, Status = "Pending", AssignedToRole = "Legal", AssignedDate = Now });
        Ctx.SaveChanges();
        var target = new Target(Record(1, "Legal check"));

        var report = await RunAsync(target);
        Assert.True((await RunAsync(target)).AlreadyDone);

        Assert.True(report.Complete);
        Assert.Contains("Legal check", Assert.Single(report.Added));
        Assert.Equal(new[] { (1, "review") }, target.Statuses);
        Assert.Equal(new[] { (1, "review", (int?)7) }, target.Entered);   // its people by the rule of the step, not those of the added stage
        Assert.Empty(target.Tasks);
        Assert.Equal("Migrated", Ctx.WorkflowInstances.Single(i => i.WorkflowInstanceId == instance.WorkflowInstanceId).Status);
    }

    [Fact]
    public async Task A_second_run_changes_nothing()
    {
        var instance = Instance(1, "Completed", null);
        History(instance, null, _review, "Start", 7);
        var target = new Target(Record(1, "in-review"));

        await RunAsync(target);
        var second = await RunAsync(target);

        Assert.True(second.AlreadyDone);
        Assert.Single(target.History);
        Assert.Single(target.Statuses);
    }

    [Fact]
    public async Task Instances_of_other_record_types_are_left_alone()
    {
        var other = Instance(1, "Running", _review, recordType: "other-request");
        History(other, null, _review, "Start", 7);
        var target = new Target(Record(1, "in-review"));

        await RunAsync(target);

        Assert.Equal("Running", Ctx.WorkflowInstances.Single(i => i.WorkflowInstanceId == other.WorkflowInstanceId).Status);
        Assert.Empty(target.History);
        Assert.Empty(target.Tasks);
        Assert.Equal(new[] { (1, "review") }, target.Statuses);   // by its stored value, as it has no instance of its own
    }

    // ---- SCRUM-1399: a flow beside the record

    [Fact]
    public async Task A_flow_beside_the_record_carries_its_votes_and_the_end_of_its_run_and_writes_no_status()
    {
        const string json = """
            { "slug": "request-check", "of": "desk.request",
              "legacy": { "module": "Desk", "context": "Request", "objectTypes": ["DeskCheck"], "stages": { "in-review": "check" }, "completed": "done", "rejected": "refused" },
              "statuses": [ { "slug": "check", "initial": true, "vote": { "participants": { "given": true }, "strategy": "all", "approve": "yes", "reject": "no" } }, { "slug": "done", "final": true }, { "slug": "refused", "final": true } ],
              "transitions": [ { "slug": "yes", "from": ["check"], "to": "done", "action": "Approve" }, { "slug": "no", "from": ["check"], "to": "refused", "action": "Reject" } ] }
            """;
        var running = Instance(1, "Running", _review, "DeskCheck");
        var ended = Instance(2, "Completed", null, "DeskCheck");
        ended.CompletionDate = Now.AddHours(4);
        History(running, null, _review, "Start", 7);
        WorkflowInstanceStage Line(string role, string status, string? decision) => new()
        {
            WorkflowInstanceId = running.WorkflowInstanceId, WorkflowStageId = _review.WorkflowStageId, AssignedToRole = role, Status = status, Decision = decision, AssignedDate = Now, ActionDate = decision is null ? null : Now,
        };
        Ctx.WorkflowInstanceStages.AddRange(Line("Unit:3", "Completed", "Approve"), Line("Unit:4", "Pending", null));
        Ctx.SaveChanges();
        var target = new Target(Record(1, "in-review"), Record(2, "in-review"), Record(3, "in-review"));

        var report = await new ModelFlowCutoverRun(Ctx, Type with { Beside = "desk.request-check" }, ModelFlow.Parse("desk.request-check", json)!, CutoverLegacy.Of(JsonNode.Parse(json))!, target).RunAsync(default);

        Assert.True(report.Complete);
        Assert.Empty(target.Statuses);
        Assert.Equal(new[] { (1, "check"), (2, "done") }, target.Tasks.Select(t => (t.Id, t.Status)));   // the third never ran
        Assert.Equal(new[] { ("role:Unit:3", "Approve"), ("role:Unit:4", "Pending") }, target.Votes.Select(v => (v.Vote.Participant, v.Vote.Decision)));
        Assert.Equal("Migrated", Ctx.WorkflowInstances.Single(i => i.WorkflowInstanceId == running.WorkflowInstanceId).Status);
        Assert.Equal("Completed", Ctx.WorkflowInstances.Single(i => i.WorkflowInstanceId == ended.WorkflowInstanceId).Status);
    }

    /// <summary>SCRUM-1399: the disposition approval of a goods receipt ran beside the receipt, which carries the same decision in its own status.</summary>
    [Fact]
    public async Task An_approval_the_record_carries_itself_moves_its_history_only_and_goes_on_in_the_record()
    {
        var root = JsonNode.Parse(ShippedFlows.Head("warehouse.irn").PayloadJson)!.AsObject();
        var (flow, legacy) = (ModelFlow.Parse("warehouse.irn", root.ToJsonString())!, CutoverLegacy.Of(root)!);
        Assert.Empty(ModelFlowCutover.Problems(root, flow));
        var definition = new WorkflowDefinition { Name = "IRN disposition", Category = "DispositionApproval", Module = "IRN" };
        var version = new WorkflowVersion { Definition = definition, VersionNumber = 1, Status = "Published" };
        Ctx.WorkflowVersions.Add(version);
        Ctx.SaveChanges();
        var qa = new WorkflowStage { WorkflowVersionId = version.WorkflowVersionId, Name = "QADispositionApproval", StageOrder = 1, ResponsibleRole = "SystemAdmin,QAManager" };
        Ctx.WorkflowStages.Add(qa);
        Ctx.SaveChanges();
        WorkflowInstance Run(int record, string status)
        {
            var run = Instance(record, status, status == "Running" ? qa : null, "IrnReceiptDisposition");
            run.WorkflowVersionId = version.WorkflowVersionId;
            History(run, null, qa, "Start", 7);
            return run;
        }
        var open = Run(1, "Running");
        Ctx.WorkflowInstanceStages.Add(new WorkflowInstanceStage { WorkflowInstanceId = open.WorkflowInstanceId, WorkflowStageId = qa.WorkflowStageId, AssignedToRole = "QAManager", Status = "Pending", AssignedDate = Now });
        var ended = Run(2, "Completed");
        History(ended, qa, null, "Approve", 21, Now.AddHours(1));
        var listed = Run(3, "Running");
        Dictionary<string, object?> Receipt(int id, string state) => new() { ["id"] = id, ["state"] = state };
        var target = new Target(Receipt(1, "pending-approval"), Receipt(2, "closed"), Receipt(3, "pending-approval"), Receipt(4, "draft")) { WithTask = { 3 } };

        var report = await new ModelFlowCutoverRun(Ctx, ModelRecords.Parse("warehouse", "irn", ShippedDefinitions.Payload("model", "warehouse.irn").ToJsonString()), flow, legacy, target).RunAsync(default);

        Assert.True(report.Complete);
        Assert.Equal(3, report.Records);   // the fourth never ran
        Assert.Empty(target.Statuses);
        Assert.Empty(target.Votes);
        Assert.Empty(target.Candidates);
        Assert.Equal((1, "pending-approval"), Assert.Single(target.Tasks.Select(t => (t.Id, t.Status))));   // the receipt's own step, which My Work lists it by; the third has it
        Assert.Equal(new[] { "Start", "Migrate" }, target.History.Where(h => h.Id == 1).Select(h => h.Row.Action));
        Assert.Equal(new[] { null, "approve" }, target.History.Where(h => h.Id == 2).Select(h => h.Row.Transition));
        Assert.Equal("Goes on in the record", PEMS.Web.Models.WorkflowComponents.Taken("Migrate", false).Title);
        Assert.All(new[] { open, listed }, r => Assert.Equal("Migrated", Ctx.WorkflowInstances.Single(i => i.WorkflowInstanceId == r.WorkflowInstanceId).Status));
        Assert.Equal("Completed", Ctx.WorkflowInstances.Single(i => i.WorkflowInstanceId == ended.WorkflowInstanceId).Status);
        Assert.All(flow.Leaving("pending-approval"), t => Assert.Equal("SystemAdmin|QAManager", string.Join("|", t.Roles)));   // the same people decide
    }

    private static readonly string[] Disciplines = ["Engineering", "TechnicalInspection", "Legal", "Finance", "Procurement", "HSE"];

    private static Dictionary<string, object?>[] ReviewsWith(params string[] approved)
        => Disciplines.Select(d => new Dictionary<string, object?> { ["discipline"] = d, ["decision"] = approved.Contains(d) ? "Approved" : "Pending", ["review-date"] = approved.Contains(d) ? Now : null }).ToArray();

    /// <summary>
    /// SCRUM-1399: a contract sent for review while nothing started its approval gets one with the reviews that are there, and an old run that went on without its contract follows the contract.
    /// </summary>
    [Fact]
    public async Task The_approval_of_a_contract_stands_where_the_contract_and_its_reviews_say()
    {
        const string key = "supply.contract-finalization";
        var root = JsonNode.Parse(ShippedFlows.Head(key).PayloadJson)!.AsObject();
        var (flow, legacy) = (ModelFlow.Parse(key, root.ToJsonString())!, CutoverLegacy.Of(root)!);
        Assert.Empty(ModelFlowCutover.Problems(root, flow));
        var version = new WorkflowVersion { Definition = new WorkflowDefinition { Name = "Contract", Category = "Finalization", Module = "Contract" }, VersionNumber = 1, Status = "Published" };
        Ctx.WorkflowVersions.Add(version);
        Ctx.SaveChanges();
        var review = new WorkflowStage { WorkflowVersionId = version.WorkflowVersionId, Name = "discipline-review", StageOrder = 1 };
        var final = new WorkflowStage { WorkflowVersionId = version.WorkflowVersionId, Name = "final-approval", StageOrder = 2 };
        Ctx.WorkflowStages.AddRange(review, final);
        Ctx.SaveChanges();
        WorkflowInstance Run(int record, WorkflowStage at)
        {
            var run = Instance(record, "Running", at, "Contract");
            run.WorkflowVersionId = version.WorkflowVersionId;
            History(run, null, review, "Start", 7);
            return run;
        }
        var behind = Run(3, review);   // two reviews were recorded on the contract only
        var left = Run(4, final);      // approved without the run
        var again = Run(5, final);     // sent back and sent again: the reviews are open
        var agreed = Run(6, final);    // the run and the contract say the same
        Ctx.WorkflowInstanceStages.Add(new WorkflowInstanceStage { WorkflowInstanceId = agreed.WorkflowInstanceId, WorkflowStageId = final.WorkflowStageId, AssignedToRole = "ContractManager", Status = "Pending", AssignedDate = Now });
        Ctx.SaveChanges();
        Dictionary<string, object?> Contract(int id, string state) => new() { ["id"] = id, ["state"] = state };
        var target = new Target(Contract(1, "under-review"), Contract(2, "under-review"), Contract(3, "under-review"), Contract(4, "approved"), Contract(5, "under-review"), Contract(6, "under-review"), Contract(7, "draft"))
        {
            Reviews = { [1] = ReviewsWith("Legal"), [2] = ReviewsWith(Disciplines), [3] = ReviewsWith("Legal", "HSE"), [5] = ReviewsWith(), [6] = ReviewsWith(Disciplines) },
        };
        var type = ModelRecords.Parse("supply", "contract", ShippedDefinitions.Payload("model", "supply.contract").ToJsonString()) with { Beside = key };

        var report = await new ModelFlowCutoverRun(Ctx, type, flow, legacy, target).RunAsync(default);

        Assert.True(report.Complete);
        Assert.Empty(target.Statuses);   // the contract keeps its own status
        Assert.Equal(new[] { (1, "discipline-review"), (2, "final-approval"), (3, "discipline-review"), (4, "cancelled"), (5, "discipline-review"), (6, "final-approval") }, target.Tasks.Select(t => (t.Id, t.Status)));
        string[] Voted(int contract) => target.Votes.Where(v => target.Tasks[v.Task - 1].Id == contract && v.Vote.Decision == "Approve").Select(v => v.Vote.Participant).ToArray();
        Assert.Equal(new[] { "role:Legal" }, Voted(1));
        Assert.Equal(new[] { "role:Legal", "role:HSE" }, Voted(3));
        Assert.Empty(Voted(5));
        Assert.Equal(18, target.Votes.Count);   // six people each for the first, the third and the fifth
        Assert.Equal(new[] { "Start", "Approve" }, target.History.Where(h => h.Id == 2).Select(h => h.Row.Action));
        Assert.Equal(new[] { "Start", "Cancel" }, target.History.Where(h => h.Id == 4).Select(h => h.Row.Action));
        Assert.Equal(2, report.Started);
        Assert.All(new[] { behind, left, again, agreed }, r => Assert.Equal("Migrated", Ctx.WorkflowInstances.Single(i => i.WorkflowInstanceId == r.WorkflowInstanceId).Status));
    }

    // ---- the keyed check

    [Fact]
    public void legacy_maps_its_stages_and_ends_to_statuses_of_the_flow_and_names_its_object_types()
    {
        var root = JsonNode.Parse(FlowJson)!.AsObject();
        Assert.Empty(ModelFlowCutover.Problems(root, Flow));

        root["legacy"]!["stages"]!["head-approval"] = "gone";
        root["legacy"]!.AsObject().Remove("cancelled");   // an end the old workflow could not reach is left out
        root["legacy"]!.AsObject().Remove("completed");
        root["legacy"]!["returned"] = "nowhere";
        root["legacy"]!.AsObject().Remove("recordType");

        Assert.Equal(new[] { "/legacy/recordType", "/legacy/stages/head-approval", "/legacy/completed", "/legacy/returned" }, ModelFlowCutover.Problems(root, Flow).Select(e => e.Pointer));
    }

    [Fact]
    public async Task A_legacy_block_with_an_entity_is_left_to_the_entity_cut_over()
    {
        var json = FlowJson.Replace(Legacy, """ "legacy": { "entity": "Permit", "values": { "Draft": "draft" } } """, StringComparison.Ordinal);
        var root = JsonNode.Parse(json)!.AsObject();

        Assert.Null(CutoverLegacy.Of(root));   // the start step skips it
        Assert.Empty(ModelFlowCutover.Problems(root, Flow));
        Assert.Empty(await new ModelFlowCutoverCheck(new StubDefinitionStore()).CheckAsync("core", "desk.request", json));
    }
}
