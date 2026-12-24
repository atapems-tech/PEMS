using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.ActorResolution;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Workflow;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using PEMS.WorkflowPlatform.Interfaces;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1304 (E1-B2 of SCRUM-1250): responsible statuses of a model flow, ported from the old engine (WorkflowRuntimeService.cs:359-366, 505-551; PartCatalogueWorkflow.cs:91-120). The names follow
/// WorkflowActorResolutionRuntimeTests: the owner is resolved once on entry and stored as a candidate snapshot; only a selected candidate acts (no role, no admin bypass); the initiator and an actor
/// with no employee are refused; Skipped takes the skip step (chained), Failed refuses the move and writes nothing. Pure parts, fakes, and EF InMemory for the responsibility rows. Synthetic slugs only.
/// </summary>
public sealed class ModelFlowActorsTests
{
    private const string Workflow = """
        { "slug": "request", "model": "request",
          "statuses": [
            { "slug": "draft", "title": { "en": "Draft", "fa": "پیش‌نویس" }, "initial": true },
            { "slug": "manager-approval", "title": { "en": "Manager approval", "fa": "تأیید مدیر" }, "responsible": { "kind": "requester-manager", "level": 1, "skip": "approve" } },
            { "slug": "receipt", "title": { "en": "Receipt", "fa": "تحویل" }, "responsible": { "kind": "record-field", "field": "receiver", "skip": "receive" } },
            { "slug": "done", "title": { "en": "Done", "fa": "انجام‌شده" }, "final": true } ],
          "transitions": [
            { "slug": "submit", "title": { "en": "Submit", "fa": "ارسال" }, "from": [ "draft" ], "to": "manager-approval", "roles": [ "Desk.Requester" ] },
            { "slug": "approve", "title": { "en": "Approve", "fa": "تأیید" }, "from": [ "manager-approval" ], "to": "receipt" },
            { "slug": "send-back", "title": { "en": "Send back", "fa": "برگشت" }, "from": [ "manager-approval" ], "to": "draft" },
            { "slug": "receive", "title": { "en": "Receive", "fa": "دریافت" }, "from": [ "receipt" ], "to": "done" } ] }
        """;

    private const string ModelPayload = """
        { "fields": [
            { "slug": "title", "type": "text", "maxLength": 120, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "stage", "type": "status", "title": { "fa": "مرحله", "en": "Stage" } },
            { "slug": "receiver", "type": "user", "title": { "fa": "گیرنده", "en": "Receiver" } },
            { "slug": "note", "type": "text", "maxLength": 200, "title": { "fa": "یادداشت", "en": "Note" } } ] }
        """;

    private static ModelFlow Flow(string json = Workflow) => ModelFlow.Parse("desk.request", json)!;
    private static RecordType Type() => ModelRecords.Parse("desk", "request", ModelPayload);
    private static IReadOnlyList<DefinitionFieldError> Validate(string json) => SlugWorkflowShape.Validate(JsonNode.Parse(json)!.AsObject());

    private static FlowTask OpenTask(string status, params (int Employee, bool Selected)[] candidates)
        => new(11, status, new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc), candidates.Select(c => new FlowCandidate(c.Employee, c.Selected, "RequesterManager")).ToList());

    // ---- validation

    [Fact]
    public void A_status_may_name_its_owner_in_the_old_stage_shape()
    {
        Assert.Empty(Validate(Workflow));
        var flow = Flow();
        var manager = flow.Status("manager-approval")!;
        Assert.True(manager.Responsible);
        Assert.Equal(("requester-manager", (int?)1, (string?)"approve", "requester-manager-1"), (manager.Actors[0].Kind, manager.Actors[0].Level, manager.Actors[0].Skip, manager.Actors[0].Key));
        Assert.Equal("record-field.receiver", flow.Status("receipt")!.Actors[0].Key);   // the same key the old applier gives the shape
        Assert.False(flow.Status("draft")!.Responsible);
        Assert.Empty(flow.Status("draft")!.Actors);
        Assert.Empty(Validate(Workflow.Replace("\"to\": \"receipt\" }", "\"to\": \"receipt\", \"requirePermission\": true }")));
    }

    [Theory]
    [InlineData("\"kind\": \"requester-manager\", \"level\": 1, \"skip\": \"approve\"", "\"kind\": \"anyone\", \"skip\": \"approve\"", "/statuses/1/responsible/kind")]
    [InlineData("\"kind\": \"requester-manager\", \"level\": 1, \"skip\": \"approve\"", "\"kind\": \"requester-manager\", \"level\": 4, \"skip\": \"approve\"", "/statuses/1/responsible/level")]
    [InlineData("\"kind\": \"requester-manager\", \"level\": 1, \"skip\": \"approve\"", "\"kind\": \"requester-manager\", \"level\": 1", "/statuses/1/responsible/skip")]
    [InlineData("\"kind\": \"requester-manager\", \"level\": 1, \"skip\": \"approve\"", "\"kind\": \"requester-manager\", \"level\": 1, \"skip\": \"receive\"", "/statuses/1/responsible/skip")]
    [InlineData("\"kind\": \"requester-manager\", \"level\": 1, \"skip\": \"approve\"", "\"kind\": \"requester-manager\", \"level\": 1, \"skip\": \"nowhere\"", "/statuses/1/responsible/skip")]
    [InlineData("\"kind\": \"record-field\", \"field\": \"receiver\", \"skip\": \"receive\"", "\"kind\": \"record-field\", \"field\": \"Bad Name\", \"skip\": \"receive\"", "/statuses/2/responsible/field")]
    public void A_wrong_owner_is_refused(string good, string bad, string pointer)
    {
        var errors = Validate(Workflow.Replace(good, bad, StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Pointer == pointer);
    }

    [Fact]
    public void A_step_leaving_a_responsible_status_names_no_roles()
    {
        var errors = Validate(Workflow.Replace("\"to\": \"receipt\" }", "\"to\": \"receipt\", \"roles\": [ \"Desk.Manager\" ] }"));
        Assert.Equal("/transitions/1/roles", Assert.Single(errors).Pointer);
    }

    [Fact]
    public void A_step_may_not_leave_a_responsible_and_a_role_status_at_once()
    {
        // ruling 8: the converter splits such a step into one per kind, with the same slug and a suffix
        var errors = Validate(Workflow.Replace("\"from\": [ \"manager-approval\" ], \"to\": \"draft\"", "\"from\": [ \"manager-approval\", \"draft\" ], \"to\": \"draft\""));
        Assert.Equal("/transitions/2/from", Assert.Single(errors).Pointer);
        var split = Workflow.Replace("""{ "slug": "send-back", "title": { "en": "Send back", "fa": "برگشت" }, "from": [ "manager-approval" ], "to": "draft" },""",
            """{ "slug": "send-back", "title": { "en": "Send back", "fa": "برگشت" }, "from": [ "manager-approval" ], "to": "draft" }, { "slug": "send-back-draft", "title": { "en": "Send back", "fa": "برگشت" }, "from": [ "draft" ], "to": "draft", "roles": [ "Desk.Requester" ] },""");
        Assert.Empty(Validate(split));
    }

    [Fact]
    public void A_record_field_owner_names_a_user_field_of_the_model()
    {
        var root = JsonNode.Parse(Workflow)!.AsObject();
        Assert.Empty(SlugWorkflowShape.AgainstModel(root, Type()));
        foreach (var field in new[] { "note", "missing" })
        {
            var errors = SlugWorkflowShape.AgainstModel(JsonNode.Parse(Workflow.Replace("\"field\": \"receiver\"", $"\"field\": \"{field}\""))!.AsObject(), Type());
            Assert.Equal("/statuses/2/responsible/field", Assert.Single(errors).Pointer);
        }
    }

    // ---- who may act

    private static IServiceProvider Services(PEMSDbContext db, IWorkflowActorResolutionHook? hook = null)
    {
        var services = new ServiceCollection()
            .AddSingleton(db)
            .AddSingleton<IDefinitionStore>(new StubDefinitionStore(new PublishedDefinition("workflow", "desk.request", "core", 1, Workflow, "w1")))
            .AddSingleton<IDefinitionAccess>(new OpenDefinitionAccess());
        if (hook is not null) services.AddSingleton(hook);
        return services.BuildServiceProvider();
    }

    private static Task<FlowCheck> CheckAsync(IServiceProvider services, string step, FlowParties parties, params string[] roles)
        => ModelFlows.CheckAsync(services, Type(), Flow().Transitions.Single(t => t.Slug == step),
            new Dictionary<string, object?> { ["id"] = 3, ["title"] = "Taxi", ["stage"] = "manager-approval" }, roles, "any.login", default, parties);

    private static string? Reason(FlowCheck check) => check.Reason?.Resolve(CultureInfo.GetCultureInfo("en"));

    [Fact]
    public async Task Only_a_selected_candidate_may_act_role_and_admin_have_no_bypass()
    {
        await using var db = PemsDbContextFactory.CreateInMemory("flow-actors-" + Guid.NewGuid().ToString("N"));
        var services = Services(db);
        var task = OpenTask("manager-approval", (7, true));
        Assert.True((await CheckAsync(services, "approve", new FlowParties(7, 5) { Task = task })).Allowed);   // the candidate, with no role at all
        foreach (var roles in new[] { new[] { "SystemAdmin" }, new[] { "Desk.Requester", "Desk.Manager" } })
        {
            var refused = await CheckAsync(services, "approve", new FlowParties(8, 5) { Task = task }, roles);
            Assert.Equal((false, false), (refused.Allowed, refused.Offered));   // not offered
            Assert.Equal("You do not have the role needed to act on the current stage of this workflow, or you have already acted.", Reason(refused));
        }
        Assert.False((await CheckAsync(services, "approve", new FlowParties(7, 5) { Task = null })).Allowed);                   // no open task: nobody
        Assert.False((await CheckAsync(services, "approve", new FlowParties(7, 5) { Task = OpenTask("receipt", (7, true)) })).Allowed);   // the task of another status
    }

    [Fact]
    public void An_unselected_candidate_is_kept_but_may_not_act()
    {
        var task = OpenTask("manager-approval", (7, true), (9, false));
        Assert.Equal(2, task.Candidates.Count);
        var approve = Flow().Transitions.Single(t => t.Slug == "approve");
        Assert.Null(ModelFlowActors.MayAct(approve, task, 7, 5));
        Assert.Equal((false, false), (ModelFlowActors.MayAct(approve, task, 9, 5)!.Allowed, ModelFlowActors.MayAct(approve, task, 9, 5)!.Offered));
    }

    [Fact]
    public async Task The_initiator_may_not_act_even_when_in_the_snapshot()
    {
        await using var db = PemsDbContextFactory.CreateInMemory("flow-actors-" + Guid.NewGuid().ToString("N"));
        var refused = await CheckAsync(Services(db), "approve", new FlowParties(5, 5) { Task = OpenTask("manager-approval", (5, true)) });
        Assert.Equal((false, true), (refused.Allowed, refused.Offered));
        Assert.Equal("Separation of duties: the workflow initiator cannot act on its approval stages.", Reason(refused));
        Assert.Equal("تفکیک وظایف: آغازکننده‌ی گردش‌کار نمی‌تواند روی مراحل تأیید آن اقدام کند.", refused.Reason!.Resolve(CultureInfo.GetCultureInfo("fa")));
    }

    [Fact]
    public async Task An_actor_without_an_employee_is_refused()
    {
        await using var db = PemsDbContextFactory.CreateInMemory("flow-actors-" + Guid.NewGuid().ToString("N"));
        var refused = await CheckAsync(Services(db), "approve", new FlowParties(null, 5) { Task = OpenTask("manager-approval", (7, true)) }, "SystemAdmin");
        Assert.False(refused.Allowed);
        Assert.Equal("You must be a known employee to act on this stage.", Reason(refused));
        Assert.Equal("برای اقدام روی این مرحله باید کارمند شناخته‌شده باشید.", refused.Reason!.Resolve(CultureInfo.GetCultureInfo("fa")));
    }

    [Fact]
    public async Task A_role_status_keeps_its_roles_and_permission()
    {
        await using var db = PemsDbContextFactory.CreateInMemory("flow-actors-" + Guid.NewGuid().ToString("N"));
        var services = Services(db);
        var submit = Flow().Transitions.Single(t => t.Slug == "submit");
        Assert.False(submit.FromResponsible);
        Assert.NotNull(await ModelFlows.RefusalAsync(services, Type(), submit, ["SystemAdmin"], default));     // no role of the step: refused as before
        Assert.Null(await ModelFlows.RefusalAsync(services, Type(), submit, ["Desk.Requester"], default));
        Assert.Null(await ModelFlows.RefusalAsync(services, Type(), Flow().Transitions.Single(t => t.Slug == "approve"), [], default));   // a responsible status: the candidates decide
    }

    // ---- the entry into a status

    private sealed class FakeEntry(Func<FlowStatus, FlowResolution> resolve) : IFlowEntry
    {
        public List<string> Calls { get; } = [];
        public List<FlowResolution?> Opened { get; } = [];
        public Func<FlowStatus, FlowResolution> Resolve { get; set; } = resolve;

        public Task<FlowResolution> ResolveAsync(FlowStatus status, CancellationToken ct) { Calls.Add("resolve:" + status.Slug); return System.Threading.Tasks.Task.FromResult(Resolve(status)); }
        public Task CloseAsync(string left, CancellationToken ct) { Calls.Add("close:" + left); return System.Threading.Tasks.Task.CompletedTask; }
        public Task OpenAsync(FlowStatus status, FlowResolution? resolution, CancellationToken ct) { Calls.Add("open:" + status.Slug); Opened.Add(resolution); return System.Threading.Tasks.Task.CompletedTask; }

        public Task<ActionOutcome?> SkipAsync(FlowStatus status, FlowTransition skip, string reason, CancellationToken ct)
        {
            Calls.Add($"skip:{status.Slug}:{skip.Slug}:{reason}");
            return System.Threading.Tasks.Task.FromResult<ActionOutcome?>(null);
        }
    }

    private static FlowResolution Resolved(params (int Employee, bool Selected)[] c)
        => new(FlowResolutionKind.Resolved, ActorResolutionStates.Resolved, c.Select(x => new FlowCandidate(x.Employee, x.Selected, "RequesterManager")).ToList());

    [Fact]
    public async Task Candidates_are_resolved_once_on_entry_and_a_later_resolver_change_does_not_move_them()
    {
        var entry = new FakeEntry(_ => Resolved((7, true), (9, false)));
        Assert.Null(await ModelFlowActors.EnterAsync(Flow(), "draft", "manager-approval", entry, default));
        Assert.Equal(["close:draft", "resolve:manager-approval", "open:manager-approval"], entry.Calls);
        var stored = entry.Opened.Single()!;
        var task = new FlowTask(11, "manager-approval", DateTime.UtcNow, stored.Candidates);

        entry.Resolve = _ => Resolved((8, true));   // the organization changes afterwards: the open task is not resolved again
        var approve = Flow().Transitions.Single(t => t.Slug == "approve");
        Assert.Null(ModelFlowActors.MayAct(approve, task, 7, 5));
        Assert.NotNull(ModelFlowActors.MayAct(approve, task, 8, 5));
        Assert.Single(entry.Calls, c => c.StartsWith("resolve:", StringComparison.Ordinal));
    }

    [Fact]
    public void The_person_a_carried_step_was_assigned_to_may_take_it_beside_or_instead_of_the_rule()   // SCRUM-1386
    {
        Assert.Equal(new[] { (4, true), (9, true) }, Resolved((4, true)).With(9).Candidates.Select(c => (c.Employee, c.Selected)));
        Assert.Equal(new[] { (4, true) }, Resolved((4, false)).With(4).Candidates.Select(c => (c.Employee, c.Selected)));
        var nobody = new FlowResolution(FlowResolutionKind.Failed, ActorResolutionStates.NoEligibleActor, []);
        Assert.Equal((FlowResolutionKind.Resolved, 9), (nobody.With(9).Kind, nobody.With(9).Candidates.Single().Employee));
        Assert.Same(nobody, nobody.With(null));
    }

    [Fact]
    public async Task A_skipped_resolution_takes_the_skip_step_and_records_the_reason()
    {
        var entry = new FakeEntry(s => s.Slug == "manager-approval"
            ? new FlowResolution(FlowResolutionKind.Skipped, ActorResolutionStates.NotApplicable, [], "RequesterIsCEO", null, "approve")
            : Resolved((4, true)));
        Assert.Null(await ModelFlowActors.EnterAsync(Flow(), "draft", "manager-approval", entry, default));
        Assert.Equal(["close:draft", "resolve:manager-approval", "skip:manager-approval:approve:RequesterIsCEO", "resolve:receipt", "open:receipt"], entry.Calls);
    }

    [Fact]
    public async Task Skips_chain_to_the_next_status()
    {
        var entry = new FakeEntry(s => new FlowResolution(FlowResolutionKind.Skipped, ActorResolutionStates.NotApplicable, [], null, null, s.Actors[0].Skip));
        Assert.Null(await ModelFlowActors.EnterAsync(Flow(), null, "manager-approval", entry, default));
        Assert.Equal(["resolve:manager-approval", "skip:manager-approval:approve:NotApplicable", "resolve:receipt", "skip:receipt:receive:NotApplicable", "open:done"], entry.Calls);
    }

    [Fact]
    public async Task A_skip_loop_stops_at_the_old_limit()
    {
        var loop = Workflow.Replace("\"from\": [ \"manager-approval\" ], \"to\": \"receipt\"", "\"from\": [ \"manager-approval\" ], \"to\": \"manager-approval\"");
        var entry = new FakeEntry(s => new FlowResolution(FlowResolutionKind.Skipped, ActorResolutionStates.NotApplicable, [], null, null, "approve"));
        var refused = await ModelFlowActors.EnterAsync(Flow(loop), null, "manager-approval", entry, default);
        Assert.Equal("The automatic stage-skip loop exceeded its limit.", refused!.FormError!.Resolve(CultureInfo.GetCultureInfo("en")));
        Assert.Equal(ModelFlowActors.MaxSkips, entry.Calls.Count(c => c.StartsWith("skip:", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task A_failed_resolution_refuses_the_move_and_writes_nothing()
    {
        var entry = new FakeEntry(_ => new FlowResolution(FlowResolutionKind.Failed, ActorResolutionStates.NoEligibleActor, []));
        var refused = await ModelFlowActors.EnterAsync(Flow(), null, "manager-approval", entry, default);
        Assert.False(refused!.Ok);
        Assert.Equal("No one can take this step: NO_ELIGIBLE_ACTOR.", refused.FormError!.Resolve(CultureInfo.GetCultureInfo("en")));
        Assert.Equal("کسی نمی‌تواند این گام را بردارد: NO_ELIGIBLE_ACTOR.", refused.FormError!.Resolve(CultureInfo.GetCultureInfo("fa")));
        Assert.Equal(["resolve:manager-approval"], entry.Calls);   // no task, no skip
    }

    [Fact]
    public async Task Leaving_a_status_closes_its_task()
    {
        var entry = new FakeEntry(_ => Resolved((7, true)));
        Assert.Null(await ModelFlowActors.EnterAsync(Flow(), "manager-approval", "draft", entry, default));
        Assert.Equal(["close:manager-approval", "open:draft"], entry.Calls);   // a role status gets its task too, with no candidates
        Assert.Null(entry.Opened.Single());
    }

    // ---- the resolver, through the old hook

    private sealed class FakeResolver(Func<ActorResolutionRequest, ActorResolutionResult> answer) : IEnterpriseActorResolver
    {
        public List<ActorResolutionRequest> Requests { get; } = [];
        public Task<ActorResolutionResult> ResolveAsync(ActorResolutionRequest request, CancellationToken ct = default) { Requests.Add(request); return System.Threading.Tasks.Task.FromResult(answer(request)); }
        public Task<IReadOnlyList<ActorDataQualityFinding>> GetDataQualityAsync(CancellationToken ct = default) => System.Threading.Tasks.Task.FromResult<IReadOnlyList<ActorDataQualityFinding>>([]);
    }

    private static ActionInvocation As(string userName) => new(new Dictionary<string, string?>(), "en", ["Desk.Requester"], userName);

    [Fact]
    public async Task The_requester_is_the_initiators_employee()
    {
        await using var db = PemsDbContextFactory.CreateInMemory("flow-actors-" + Guid.NewGuid().ToString("N"));
        var resolver = new FakeResolver(r => new ActorResolutionResult { ResponsibilityKey = r.ResponsibilityKey, State = ActorResolutionStates.NoEligibleActor });
        var services = Services(db, new ActorResolutionWorkflowHook(resolver));
        var row = new Dictionary<string, object?> { ["id"] = 3, ["title"] = "Taxi", ["stage"] = "manager-approval", ["receiver"] = "receiver.login" };
        // the record was created by another user than the initiator: the initiator's employee (5) is the requester, not created-by
        var refused = await ModelFlows.EnterAsync(services, db, Flow(), Type(), row, null, "manager-approval", 5, As("clerk.login"), default);
        Assert.False(refused!.Ok);   // NO_ELIGIBLE_ACTOR: Failed, nothing written (the InMemory context has no record table)
        var request = Assert.Single(resolver.Requests);
        Assert.Equal(("requester-manager-1", 5), (request.ResponsibilityKey, request.RequesterEmployeeId));
    }

    [Fact]
    public async Task A_record_field_responsible_passes_the_fields_user_as_a_fact()
    {
        await using var db = PemsDbContextFactory.CreateInMemory("flow-actors-" + Guid.NewGuid().ToString("N"));
        var resolver = new FakeResolver(r => new ActorResolutionResult { ResponsibilityKey = r.ResponsibilityKey, State = ActorResolutionStates.NoEligibleActor });
        var services = Services(db, new ActorResolutionWorkflowHook(resolver));
        var row = new Dictionary<string, object?> { ["id"] = 3, ["title"] = "Taxi", ["stage"] = "receipt", ["receiver"] = "receiver.login" };
        await ModelFlows.EnterAsync(services, db, Flow(), Type(), row, null, "receipt", 5, As("clerk.login"), default);
        var request = Assert.Single(resolver.Requests);
        Assert.Equal("record-field.receiver", request.ResponsibilityKey);
        Assert.Equal("receiver.login", request.Context["record.receiver"]);
        Assert.Equal("Taxi", request.Context["record.title"]);
    }

    [Fact]
    public async Task The_old_hook_maps_not_applicable_to_skipped_and_every_other_unusable_state_to_failed()
    {
        static async Task<FlowResolution> Through(ActorResolutionResult result)
        {
            var hook = new ActorResolutionWorkflowHook(new FakeResolver(_ => result));
            var outcome = await hook.ResolveAsync(new WorkflowActorResolutionContext(new PEMS.WorkflowPlatform.Entities.WorkflowInstance(),
                new PEMS.WorkflowPlatform.Entities.WorkflowStage { Name = "manager-approval", ResponsibilityKey = "requester-manager-1" }, new Dictionary<string, string?>(), 5));
            return ModelFlowActors.From(outcome, "approve");
        }
        var skipped = await Through(new ActorResolutionResult { State = ActorResolutionStates.NotApplicable, SkipReason = "RequesterIsCEO" });
        Assert.Equal((FlowResolutionKind.Skipped, "RequesterIsCEO", "approve"), (skipped.Kind, skipped.SkipReason, skipped.Skip));
        Assert.Equal(FlowResolutionKind.Failed, (await Through(new ActorResolutionResult { State = ActorResolutionStates.NoEligibleActor })).Kind);
        Assert.Equal(FlowResolutionKind.Failed, (await Through(new ActorResolutionResult { State = ActorResolutionStates.OrganizationResolutionRequired })).Kind);
        var ok = new ActorResolutionResult { State = ActorResolutionStates.Resolved };
        ok.Candidates.Add(new ActorCandidate(7, "Manager", "RequesterManager"));
        ok.Candidates.Add(new ActorCandidate(9, "Deputy", "RequesterManager"));
        ok.SelectedEmployeeIds.Add(7);
        var resolved = await Through(ok);
        Assert.Equal(FlowResolutionKind.Resolved, resolved.Kind);
        Assert.Equal([(7, true), (9, false)], resolved.Candidates.Select(c => (c.Employee, c.Selected)).ToList());
        Assert.NotNull(resolved.Details);   // the old snapshot details (JSON) are kept on the task
    }

    [Fact]
    public async Task No_resolver_fails_closed()
    {
        await using var db = PemsDbContextFactory.CreateInMemory("flow-actors-" + Guid.NewGuid().ToString("N"));
        var row = new Dictionary<string, object?> { ["id"] = 3, ["title"] = "Taxi", ["stage"] = "manager-approval" };
        var refused = await ModelFlows.EnterAsync(Services(db), db, Flow(), Type(), row, null, "manager-approval", 5, As("clerk.login"), default);
        Assert.Equal("No one can take this step: NO_CONFIGURATION.", refused!.FormError!.Resolve(CultureInfo.GetCultureInfo("en")));
    }

    // ---- the responsibility rows

    [Fact]
    public async Task Responsibility_rows_are_created_once_and_a_customer_row_is_kept()
    {
        await using var db = PemsDbContextFactory.CreateInMemory("flow-actors-" + Guid.NewGuid().ToString("N"));
        db.WorkflowActorResponsibilities.Add(new WorkflowActorResponsibility
        {
            ResponsibilityKey = "record-field.receiver", DisplayName = "Customer's receiver", Kind = ActorResponsibilityKinds.RecordField, SelectionStrategy = ActorSelectionStrategies.SingleActor,
        });
        await db.SaveChangesAsync();
        var owners = ResponsibilityRows.OfModelFlow(Workflow);
        Assert.Equal(["requester-manager-1", "record-field.receiver"], owners.Select(o => o.Key).ToList());

        Assert.Equal(1, await ResponsibilityRows.EnsureAsync(db, owners, default));
        Assert.Equal(0, await ResponsibilityRows.EnsureAsync(db, owners, default));   // once
        var manager = await db.WorkflowActorResponsibilities.SingleAsync(r => r.ResponsibilityKey == "requester-manager-1");
        Assert.Equal((ActorResponsibilityKinds.RequesterManager, (int?)1, "Requester's manager (level 1)"), (manager.Kind, manager.ManagerLevel, manager.DisplayName));
        Assert.Equal("Customer's receiver", (await db.WorkflowActorResponsibilities.SingleAsync(r => r.ResponsibilityKey == "record-field.receiver")).DisplayName);
        Assert.Empty(ResponsibilityRows.OfModelFlow("not json"));
    }

    [Fact]
    public void Old_workflows_still_get_their_responsibility_rows()
    {
        // the old shape keeps its keys and checks; a slug field (requested-by) is accepted too now, so a model field can be named
        Assert.Null(new ShippedResponsible { Kind = ShippedResponsible.RecordField, Field = "receiver" }.Problem());
        Assert.Null(new ShippedResponsible { Kind = ShippedResponsible.RecordField, Field = "requestedBy" }.Problem());
        Assert.Null(new ShippedResponsible { Kind = ShippedResponsible.RecordField, Field = "requested-by" }.Problem());
        Assert.NotNull(new ShippedResponsible { Kind = ShippedResponsible.RecordField, Field = "Bad Name" }.Problem());
        Assert.Equal("record-field.requested-by", new ShippedResponsible { Kind = ShippedResponsible.RecordField, Field = "requested-by" }.Key);
    }

    [Fact]
    public void A_flow_without_responsible_statuses_is_unchanged()
    {
        // record type unchanged: no responsible status, so no candidate check and the role and permission checks as before
        var plain = Flow(Workflow.Replace(", \"responsible\": { \"kind\": \"requester-manager\", \"level\": 1, \"skip\": \"approve\" }", "")
            .Replace(", \"responsible\": { \"kind\": \"record-field\", \"field\": \"receiver\", \"skip\": \"receive\" }", ""));
        Assert.All(plain.Statuses, s => Assert.False(s.Responsible));
        Assert.All(plain.Transitions, t => Assert.False(t.FromResponsible || t.RequirePermission));
        Assert.Empty(ResponsibilityRows.OfModelFlow(Workflow.Replace("\"kind\": \"requester-manager\", \"level\": 1,", "\"kind\": \"requester-manager\", \"level\": 9,")
            .Replace("\"field\": \"receiver\"", "\"field\": \"Bad Name\"")));   // only valid owners ship rows
    }
}
