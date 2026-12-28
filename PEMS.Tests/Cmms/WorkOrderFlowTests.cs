using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.DTOs;
using PEMS.Domain.Common;
using PEMS.Domain.Entities;
using PEMS.Persistence.Definitions;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Cmms;

/// <summary>
/// SCRUM-1350: the lifecycle of a work order as the shipped flow work.work-order declares it (the rules the old lifecycle service and its workflow seeders held): who may take each step by right, organization
/// and discipline, the separation of duties, the steps that ask for a reason, the way through the flow and round it, the older lifecycle, and the start of a new order. The rules of a step are evaluated by the
/// engine's own classes; the ways through the flow run the shipped actions. The release, completion and review rules are in <see cref="WorkOrderActionsShippedTests"/>.
/// </summary>
public class WorkOrderFlowTests : WorkOrderGovernanceTestBase
{
    private const string Head = "MNT.DisciplineHead", Senior = "MNT.SeniorExpert", Expert = "MNT.Expert", MaintenanceManager = "MNT.Manager",
        PlanningHead = "MNT.PlanningHead", PlanningExpert = "MNT.PlanningExpert", Issuer = "OPS.IssueAuthority";

    private static readonly string[] AllRoles = [MaintenanceManager, PlanningHead, PlanningExpert, Head, Senior, Expert, Issuer, SystemRoles.DisciplineEngineer, SystemRoles.EngineeringSupervisor,
        SystemRoles.EngineeringManager, SystemRoles.MaintenanceEngineer, "Viewer"];

    private static readonly string[] ExecutionSteps = ["start", "record-completion", "send-verification", "return-execution"];
    private static readonly string[] IssueSteps = ["issue", "decline", "decline-reject"];
    private static readonly string[] VerificationSteps = ["verify", "rework"];
    private static readonly string[] ApprovalSteps = ["close", "return-verification"];

    private static ModelFlow Shipped => InMemoryFlowBook.Flow(OrderModel);
    private static IReadOnlyList<FlowTransition> Steps => Shipped.Transitions.Where(t => !t.Retired).ToList();
    private static FlowTransition Step(string slug) => Steps.Single(t => t.Slug == slug);

    /// <summary>The organization a role belongs to.</summary>
    private static string HomeOf(string role) => role == Issuer ? OrganizationDomains.Operations
        : role.StartsWith("MNT.", StringComparison.Ordinal) || role == SystemRoles.MaintenanceEngineer || role == "Viewer" ? OrganizationDomains.Maintenance : OrganizationDomains.Engineering;

    /// <summary>A planned work order of the mechanical discipline, asked for by the mechanical discipline of <paramref name="origin"/>.</summary>
    private Dictionary<string, object?> Row(string? origin = OrganizationDomains.Maintenance) => new(StringComparer.Ordinal)
    {
        ["responsible-discipline"] = Mech, ["originating-organization"] = origin, ["originating-discipline"] = Mech,
    };

    private FlowUser User(string domain, params string[] roles) => new("someone", roles) { Employee = 1, Discipline = Mech, Domain = domain };

    /// <summary>The organization whose people take the step on an order that Maintenance asked for.</summary>
    private static string DomainOf(string step) => IssueSteps.Contains(step) ? OrganizationDomains.Operations : OrganizationDomains.Maintenance;

    /// <summary>The roles that may take a step: the right its gate names, and the step's own rules for a person of that role in its own organization and the right discipline.</summary>
    private async Task<List<string>> TakersAsync(FlowTransition step, string origin)
    {
        var access = new PermissionDefinitionAccess(new PermissionService(Ctx, AccessControl));
        var permission = (string)ShippedDefinitions.Payload("model", OrderModel)["gates"]![step.Gate!]!["permission"]!;
        var takers = new List<string>();
        foreach (var role in AllRoles)
            if (await access.CanOpenAsync(permission, [role], CancellationToken.None) && step.Denied(Row(origin), User(HomeOf(role), role)) is null) takers.Add(role);
        return takers;
    }

    // ==============================================================================================================
    //  who may take each step
    // ==============================================================================================================

    [Fact]
    public async Task Each_step_is_taken_by_its_own_roles_only()
    {
        string[] planners = [PlanningHead, PlanningExpert], executors = [Head, Senior, Expert], editors = [Head, Senior, Expert, SystemRoles.MaintenanceEngineer];
        var expected = new Dictionary<string, string[]>
        {
            ["submit-planning"] = [PlanningHead, PlanningExpert, Head],
            ["complete-planning"] = planners, ["request-issue"] = planners, ["return-planning"] = planners,
            ["issue"] = [Issuer], ["decline"] = [Issuer], ["decline-reject"] = [Issuer],
            ["reject"] = [MaintenanceManager, PlanningHead], ["cancel"] = [MaintenanceManager, PlanningHead], ["cancel-work"] = [MaintenanceManager],
            ["start"] = executors, ["record-completion"] = executors, ["send-verification"] = executors, ["return-execution"] = executors,
            ["hold"] = [Head], ["resume"] = [Head],
            ["verify"] = [Head, Senior], ["rework"] = [Head, Senior],
            ["close"] = [MaintenanceManager, Head], ["return-verification"] = [MaintenanceManager, Head],
            ["reopen"] = [MaintenanceManager],
            ["legacy-assign"] = editors, ["legacy-start"] = editors, ["legacy-hold"] = editors, ["legacy-resume"] = editors, ["legacy-complete"] = editors,
            ["legacy-close"] = [MaintenanceManager], ["legacy-reject"] = [MaintenanceManager], ["legacy-cancel"] = [MaintenanceManager], ["legacy-reopen"] = [MaintenanceManager],
        };
        Assert.Equal(expected.Keys.Order(), Steps.Select(t => t.Slug).Order());
        foreach (var step in Steps)
            Assert.True(expected[step.Slug].Order().SequenceEqual((await TakersAsync(step, OrganizationDomains.Maintenance)).Order()),
                $"{step.Slug}: {string.Join(", ", await TakersAsync(step, OrganizationDomains.Maintenance))}");
    }

    /// <summary>The verification and the final approval belong to the discipline that asked for the work, in its own organization: the mechanical discipline of Maintenance is not that of Engineering.</summary>
    [Fact]
    public async Task The_originating_organization_verifies_and_approves()
    {
        foreach (var slug in VerificationSteps)
        {
            Assert.Equal([SystemRoles.DisciplineEngineer], await TakersAsync(Step(slug), OrganizationDomains.Engineering));
            Assert.Equal([Issuer], await TakersAsync(Step(slug), OrganizationDomains.Operations));
        }
        foreach (var slug in ApprovalSteps)
        {
            Assert.Equal(new[] { SystemRoles.EngineeringSupervisor, SystemRoles.EngineeringManager }.Order(), (await TakersAsync(Step(slug), OrganizationDomains.Engineering)).Order());
            Assert.Equal([Issuer], await TakersAsync(Step(slug), OrganizationDomains.Operations));
        }
    }

    [Fact]
    public void A_step_asks_for_the_discipline_it_belongs_to()
    {
        foreach (var slug in ExecutionSteps.Concat(["hold", "resume"]))
        {
            var step = Step(slug);
            var user = User(OrganizationDomains.Maintenance, Head);
            Assert.Null(step.Denied(Row(), user));
            Assert.Contains("responsible mainte", step.Denied(Row(), user with { Discipline = Elec })!.Texts["en"]);
            Assert.NotNull(step.Denied(new Dictionary<string, object?>(Row()) { ["responsible-discipline"] = null }, user));
            Assert.Contains("Maintenance", step.Denied(Row(), user with { Domain = OrganizationDomains.Engineering })!.Texts["en"]);
        }
        foreach (var slug in VerificationSteps.Concat(ApprovalSteps))
        {
            var step = Step(slug);
            var head = User(OrganizationDomains.Maintenance, Head);
            Assert.Contains("originating", step.Denied(Row(), head with { Discipline = Elec })!.Texts["en"]);
            Assert.Contains("originating", step.Denied(Row(OrganizationDomains.Engineering), head)!.Texts["en"]);
            Assert.NotNull(step.Denied(Row(null), head));   // an order without a recorded origin
            // the maintenance manager stands for every discipline of Maintenance, and for no other organization
            var manager = User(OrganizationDomains.Maintenance, MaintenanceManager) with { Discipline = Elec };
            Assert.Null(step.Denied(Row(), manager));
            Assert.NotNull(step.Denied(Row(OrganizationDomains.Engineering), manager));
        }
    }

    [Fact]
    public void No_step_of_the_flow_is_taken_without_an_employee_and_an_organization()
    {
        foreach (var step in Steps.Where(t => t.Lifecycle == "flow" && t.Slug != "reopen"))
        {
            var user = User(DomainOf(step.Slug), Head);
            Assert.Null(step.Denied(Row(), user));
            Assert.Contains("No employee", step.Denied(Row(), user with { Employee = null })!.Texts["en"]);
            Assert.Contains("organization domain", step.Denied(Row(), user with { Domain = null })!.Texts["en"]);
        }
    }

    // ==============================================================================================================
    //  separation of duties
    // ==============================================================================================================

    /// <summary>Every step taken before, against every step wanted: the planner and the issuer do not execute, the executor does not issue, verify or approve, the verifier does not approve.</summary>
    [Fact]
    public void Who_took_one_duty_does_not_take_the_next()
    {
        string[] planning = ["complete-planning", "request-issue", "return-planning"];
        foreach (var wanted in Steps.Where(t => t.Lifecycle == "flow" && t.Slug != "reopen"))
        {
            string[] expected = ExecutionSteps.Contains(wanted.Slug) ? [.. planning, .. IssueSteps]
                : IssueSteps.Contains(wanted.Slug) || VerificationSteps.Contains(wanted.Slug) ? ExecutionSteps
                : ApprovalSteps.Contains(wanted.Slug) ? [.. ExecutionSteps, .. VerificationSteps] : [];
            var user = User(DomainOf(wanted.Slug), Head);
            var refused = Steps.Where(t => wanted.Denied(Row(), user with { Steps = [t.Slug] }) is not null).Select(t => t.Slug);
            Assert.True(expected.Order().SequenceEqual(refused.Order()), $"{wanted.Slug}: {string.Join(", ", refused)}");
        }
        // who made the work order gives no final decision on it; no other step asks who made it
        Assert.Equal(ApprovalSteps.Order(), Steps.Where(t => t.ForbidInitiator).Select(t => t.Slug).Order());
    }

    /// <summary>The same duties through the shipped actions, by people who hold the rights of both sides.</summary>
    [Fact]
    public async Task The_duties_stay_apart_through_the_whole_flow()
    {
        var planner = WithRoles(Planner, Expert);
        var creator = DisciplineHead;                                  // may make, execute and approve
        var id = await CreateAsync("Preventive", creator);
        await Do(id, "submit-planning", creator);
        Assert.True((await SetPlanningAsync(id, Mech, planner)).Success);
        await Do(id, "complete-planning", planner);
        Assert.True((await AssignExecutorAsync(id, null, Executor.EmployeeId, DisciplineHead)).Success);
        await Do(id, "request-issue", planner);
        await Do(id, "issue", Ops);
        Assert.Contains("planner", await Fail(id, "start", planner));
        await Do(id, "start", Executor);
        Assert.Contains("planner", await Fail(id, "record-completion", planner, Data()));

        // the issuer moves to Maintenance and gets the right to execute: still not on this order
        (await Ctx.Employees.SingleAsync(e => e.EmployeeId == Ops.EmployeeId)).DepartmentId = DeptMaint;
        await Ctx.SaveChangesAsync();
        Assert.Contains("issuer", await Fail(id, "record-completion", WithRoles(Ops, Expert), Data()));

        await Do(id, "record-completion", Executor, null, Data(null, null));
        await Do(id, "send-verification", Executor);
        Assert.Contains("executor", await Fail(id, "verify", WithRoles(Executor, Senior)));
        var verifier = WithRoles(Verifier, Head);
        await Do(id, "verify", verifier);
        Assert.Contains("verifier", await Fail(id, "close", verifier));
        Assert.Contains("executor", await Fail(id, "close", WithRoles(Executor, Head)));
        Assert.Contains("initiator", await Fail(id, "close", creator));
        Assert.Equal(("Completed", "final-approval"), ((await Wo(id)).Status, StepOf(id)));
        await Do(id, "close", Approver);
        Assert.Equal("Closed", (await Wo(id)).Status);
    }

    [Fact]
    public async Task Who_made_the_work_order_may_execute_it_and_the_manager_may_approve_what_others_did()
    {
        var maker = WithRoles(Executor, PlanningExpert);
        var id = await CreateAsync("Preventive", maker);
        await Do(id, "submit-planning", maker);
        Assert.True((await SetPlanningAsync(id, Mech, Planner)).Success);
        await Do(id, "complete-planning", Planner);
        await PrepareAndIssueAsync(id, maker);
        await Do(id, "record-completion", maker, null, Data(null, null));
        await Do(id, "send-verification", maker);
        await Do(id, "verify", Verifier);
        await Do(id, "close", Manager);                                // of the electrical discipline
        Assert.Equal("Closed", (await Wo(id)).Status);
    }

    // ==============================================================================================================
    //  the way through the flow
    // ==============================================================================================================

    [Fact]
    public async Task A_new_work_order_starts_in_the_flow_and_keeps_who_asked_for_it()
    {
        var id = await CreateAsync();
        var order = await Wo(id);
        Assert.Equal(("Open", OrganizationDomains.Maintenance, (int?)Mech, Creator.EmployeeId),
            (order.Status, order.OriginatingOrganization, order.OriginatingDisciplineId, order.OriginatingRequestedById));
        Assert.Null(order.ResponsibleDisciplineId);
        Assert.Equal((true, "created", Creator.EmployeeId), (Book.Started(OrderModel, id), StepOf(id), Book.Initiator(OrderModel, id)));
        Assert.Equal("Open", (await Ctx.Set<WorkOrderStatusHistory>().AsNoTracking().SingleAsync(h => h.WorkOrderId == id)).ToStatus);
    }

    [Fact]
    public async Task A_new_work_order_asks_for_the_right_an_organization_and_known_values()
    {
        Assert.False((await TryCreateAsync(EngManager)).Success);
        Assert.False((await TryCreateAsync(Executor)).Success);                                       // a member of the discipline without the right to create
        Assert.False((await TryCreateAsync(Creator, "Shutdown")).Success);
        Assert.Contains("priority", (await TryCreateAsync(Creator, priority: "Urgent")).Error);
        Assert.Contains("equipment", (await TryCreateAsync(Creator, equipment: 999999)).Error);

        // a department inherits the organization of the one above it; without any the order has no owner and is refused
        var child = new Department { Name = "Workshop", Code = "WS", ParentDepartmentId = DeptMaint };
        var orphan = new Department { Name = "Orphan", Code = "OR" };
        Ctx.Departments.AddRange(child, orphan);
        await Ctx.SaveChangesAsync();
        Assert.Contains("not defined", (await TryCreateAsync(Actor(orphan.DepartmentId, Mech, PlanningExpert))).Error);
        Assert.Equal(0, await Ctx.Set<WorkOrder>().CountAsync());
        Assert.Equal(OrganizationDomains.Maintenance, (await Wo(await CreateAsync(creator: Actor(child.DepartmentId, Mech, PlanningExpert)))).OriginatingOrganization);
    }

    [Theory]
    [InlineData("Preventive")]
    [InlineData("Corrective")]
    [InlineData("Predictive")]
    [InlineData("Emergency")]
    public async Task Every_type_goes_through_all_the_steps(string type)
    {
        var id = await CreateAsync(type);
        async Task Take(string step, WorkOrderActor who, string at, string status, (string Name, string? Value)[]? data = null)
        {
            await Do(id, step, who, null, data);
            Assert.Equal((at, status), (StepOf(id), (await Wo(id)).Status));
        }
        await Take("submit-planning", Creator, "planning", "Open");
        Assert.Contains("responsible maintenance discipline", await Fail(id, "complete-planning", Planner));
        Assert.True((await SetPlanningAsync(id, Mech, Planner)).Success);
        await Take("complete-planning", Planner, "preparation", "Assigned");
        Assert.Contains("team or executor", await Fail(id, "request-issue", Planner));
        Assert.True((await AssignExecutorAsync(id, null, Executor.EmployeeId, DisciplineHead)).Success);
        await Take("request-issue", Planner, "operations-issue", "Assigned");
        await Fail(id, "start", Executor);                                                             // no work before Operations gives it free, an emergency neither
        await Take("issue", Ops, "released", "Assigned");
        Assert.Null((await Wo(id)).StartDate);                                                         // given free is not started
        await Fail(id, "record-completion", Executor, Data());
        await Take("start", Executor, "execution", "InProgress");
        Assert.NotNull((await Wo(id)).StartDate);
        await Take("record-completion", Executor, "completion", "Completed", Data());
        await Take("send-verification", Executor, "verification", "Completed");
        await Take("verify", Verifier, "final-approval", "Completed");
        await Take("close", Approver, "closed", "Closed");

        var order = await Wo(id);
        Assert.NotNull(order.CompletionDate);
        Assert.Equal((OrganizationDomains.Maintenance, (int?)Mech), (order.ResponsibleOrganization, order.ResponsibleDisciplineId));
        // one row for each change of the status, none for a step within one status
        Assert.Equal(["Open", "Assigned", "InProgress", "Completed", "Closed"],
            await Ctx.Set<WorkOrderStatusHistory>().AsNoTracking().Where(h => h.WorkOrderId == id).OrderBy(h => h.WorkOrderStatusHistoryId).Select(h => h.ToStatus).ToListAsync());
        Assert.Equal(1, await Ctx.Set<MaintenanceHistory>().CountAsync(h => h.WorkOrderId == id));
    }

    [Fact]
    public async Task The_ways_back_and_out_of_the_flow()
    {
        var id = await CreateAsync();
        async Task Take(string step, WorkOrderActor who, string at, string status, (string Name, string? Value)[]? data = null)
        {
            await Do(id, step, who, null, data);
            Assert.Equal((at, status), (StepOf(id), (await Wo(id)).Status));
        }
        await PlanAsync(id);
        Assert.True((await AssignExecutorAsync(id, null, Executor.EmployeeId, DisciplineHead)).Success);
        await Take("return-planning", Planner, "planning", "Open");
        await Do(id, "complete-planning", Planner);
        await Do(id, "request-issue", Planner);
        await Take("decline", Ops, "planning", "Open");
        await Do(id, "complete-planning", Planner);
        await Do(id, "request-issue", Planner);
        await Do(id, "issue", Ops);
        await Do(id, "start", Executor);
        await Take("hold", DisciplineHead, "on-hold", "OnHold");
        await Fail(id, "record-completion", Executor, Data());
        await Take("resume", DisciplineHead, "execution", "InProgress");
        await Do(id, "record-completion", Executor, null, Data());
        await Take("return-execution", Executor, "execution", "InProgress");
        await Do(id, "record-completion", Executor, null, Data());
        await Do(id, "send-verification", Executor);
        await Take("rework", Verifier, "execution", "InProgress");
        await Do(id, "record-completion", Executor, null, Data());
        await Do(id, "send-verification", Executor);
        await Do(id, "verify", Actor(DeptMaint, Mech, Senior));
        await Take("return-verification", Approver, "verification", "Completed");
        await Fail(id, "cancel-work", Manager);                                                        // completed work is not cancelled any more

        var rejected = await CreateAsync(); await Do(rejected, "submit-planning", Creator); await Do(rejected, "reject", Planner);
        var declined = await CreateAsync(); await PlanAsync(declined);
        Assert.True((await AssignExecutorAsync(declined, null, Executor.EmployeeId, DisciplineHead)).Success);
        await Do(declined, "request-issue", Planner); await Do(declined, "decline-reject", Ops);
        Assert.Equal(("Rejected", "Rejected"), ((await Wo(rejected)).Status, (await Wo(declined)).Status));

        // before the work is given free the head of planning cancels as well; after that only the manager, with the step for work under way
        var early = await CreateAsync(); await Do(early, "cancel", Planner);
        var late = await CreateAsync(); await RunToInProgressAsync(late);
        await Fail(late, "cancel", Manager); await Fail(late, "cancel-work", Planner);
        await Do(late, "cancel-work", Manager);
        Assert.Equal(("Cancelled", "Cancelled"), ((await Wo(early)).Status, (await Wo(late)).Status));

        // a rejected or cancelled order has no step left, a closed one only the reopening
        Assert.DoesNotContain(Steps, t => t.From.Contains("rejected") || t.From.Contains("cancelled"));
        Assert.Equal(["legacy-reopen", "reopen"], Steps.Where(t => t.From.Contains("closed")).Select(t => t.Slug).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task The_steps_against_the_flow_ask_for_a_reason()
    {
        string[] asking = ["return-planning", "decline", "decline-reject", "reject", "cancel", "cancel-work", "hold", "return-execution", "rework", "return-verification", "reopen",
            "legacy-hold", "legacy-reject", "legacy-cancel", "legacy-reopen"];
        Assert.Equal(asking.Order(), Steps.Where(t => t.CommentRequired).Select(t => t.Slug).Order());

        var id = await CreateAsync(); await RunToInProgressAsync(id);
        var (ok, error) = await StepAsync(id, "hold", DisciplineHead, "  ");
        Assert.False(ok);
        Assert.Contains("comment is required", error);
        await Do(id, "hold", DisciplineHead, "waiting for the seal");
        var last = await Ctx.Set<WorkOrderStatusHistory>().AsNoTracking().Where(h => h.WorkOrderId == id).OrderByDescending(h => h.WorkOrderStatusHistoryId).FirstAsync();
        Assert.Equal(("InProgress", "OnHold", "waiting for the seal", DisciplineHead.EmployeeId), (last.FromStatus, last.ToStatus, last.Reason, last.ChangedById));
    }

    [Fact]
    public async Task A_refused_step_changes_nothing()
    {
        var id = await CreateAsync();
        var rows = await Ctx.Set<WorkOrderStatusHistory>().CountAsync();
        await Fail(id, "submit-planning", Executor);
        await Fail(id, "submit-planning", new WorkOrderActor(999999, [PlanningExpert]));               // an employee who does not exist
        await Fail(id, "submit-planning", new WorkOrderActor(Creator.EmployeeId, ["SomethingForged"]));
        await Fail(id, "complete-planning", Planner);                                                  // not at this step yet
        await Fail(id, "drop-database", Creator);
        Assert.Equal(("Open", "created", rows, 1), ((await Wo(id)).Status, StepOf(id), await Ctx.Set<WorkOrderStatusHistory>().CountAsync(), Book.Of(OrderModel, id).Count));
    }

    [Fact]
    public async Task The_responsible_discipline_assigns_its_own_executor()
    {
        var id = await CreateAsync();
        await PlanAsync(id);
        Assert.False((await AssignExecutorAsync(id, null, Executor.EmployeeId, Actor(DeptMaint, Elec, Head))).Success);   // the head of another discipline
        Assert.False((await AssignExecutorAsync(id, null, Executor.EmployeeId, Planner)).Success);
        Assert.False((await AssignExecutorAsync(id, null, ElecExecutor.EmployeeId, DisciplineHead)).Success);
        Assert.False((await AssignExecutorAsync(id, null, EngVerifier.EmployeeId, DisciplineHead)).Success);
        Assert.False((await SetPlanningAsync(id, Mech, EngManager)).Success);
        Assert.True((await AssignExecutorAsync(id, null, Executor.EmployeeId, DisciplineHead)).Success);
    }

    // ==============================================================================================================
    //  a work order made from a request
    // ==============================================================================================================

    private async Task<int> RequestAsync(WorkOrderActor requester)
    {
        var request = new WorkRequest { RequestNumber = "WR-1", Title = "leak", RequestedById = requester.EmployeeId!.Value, EquipmentId = EquipmentId, Priority = "High", Status = "Planned", IsActive = true };
        Ctx.Set<WorkRequest>().Add(request);
        await Ctx.SaveChangesAsync();
        return request.WorkRequestId;
    }

    [Fact]
    public async Task A_converted_request_gives_the_order_the_origin_of_its_requester()
    {
        var requester = Actor(DeptEng, Mech, SystemRoles.DisciplineEngineer);
        var request = await RequestAsync(requester);
        var (ok, error) = await ConvertAsync(request, SystemAdminActor);
        Assert.True(ok, error);

        var id = (await Ctx.Set<WorkOrder>().AsNoTracking().SingleAsync()).WorkOrderId;
        Assert.Equal((true, "created"), (Book.Started(OrderModel, id), StepOf(id)));
        Assert.Equal("Converted", (await Ctx.Set<WorkRequest>().AsNoTracking().SingleAsync()).Status);
        await Do(id, "submit-planning", Creator);
        Assert.True((await SetPlanningAsync(id, Elec, Planner)).Success);
        // who asked and who does the work are two things: the planning leaves the origin as it is
        var order = await Wo(id);
        Assert.Equal(((int?)request, OrganizationDomains.Engineering, (int?)Mech, requester.EmployeeId),
            (order.SourceWorkRequestId, order.OriginatingOrganization, order.OriginatingDisciplineId, order.OriginatingRequestedById));
        Assert.Equal((OrganizationDomains.Maintenance, (int?)Elec), (order.ResponsibleOrganization, order.ResponsibleDisciplineId));
    }

    [Fact]
    public async Task A_request_whose_requester_has_no_organization_is_not_converted()
    {
        var nowhere = new Department { Name = "NoDomain", Code = "ND" };
        Ctx.Departments.Add(nowhere);
        await Ctx.SaveChangesAsync();
        var (ok, error) = await ConvertAsync(await RequestAsync(Actor(nowhere.DepartmentId, Mech)), SystemAdminActor);
        Assert.False(ok);
        Assert.Contains("requester's organization domain", error);
        Assert.Equal((0, "Planned"), (await Ctx.Set<WorkOrder>().CountAsync(), (await Ctx.Set<WorkRequest>().AsNoTracking().SingleAsync()).Status));
    }

    // ==============================================================================================================
    //  the older lifecycle, for the orders made before the flow
    // ==============================================================================================================

    /// <summary>A work order that never started in the flow, made at <paramref name="made"/>.</summary>
    private async Task<int> OldOrderAsync(string status, DateTime made, string type = "Preventive")
    {
        var order = new WorkOrder { EquipmentId = EquipmentId, WorkOrderNumber = "WO-OLD-" + Guid.NewGuid().ToString("N")[..6], WorkOrderType = type, Priority = "Medium", Status = status, IsActive = true };
        Ctx.Set<WorkOrder>().Add(order);
        await Ctx.SaveChangesAsync();
        order.CreatedDate = made;                                       // the first save writes the date of today
        await Ctx.SaveChangesAsync();
        return order.WorkOrderId;
    }

    [Fact]
    public async Task An_old_order_goes_the_old_way_to_the_end()
    {
        var id = await OldOrderAsync("Open", DateTime.Now.AddDays(-30));
        await Fail(id, "submit-planning", Creator);                    // the steps of the flow are not for it
        await Fail(id, "legacy-start", Executor);
        await Do(id, "legacy-assign", Executor);
        await Do(id, "legacy-start", Executor);
        Assert.NotNull((await Wo(id)).StartDate);
        await Do(id, "legacy-hold", Executor);
        await Do(id, "legacy-resume", Executor);
        await Do(id, "legacy-complete", Executor, null, Data(null, null));
        await Fail(id, "legacy-close", Executor);
        await Do(id, "legacy-close", Manager);
        await Do(id, "legacy-reopen", Manager, "wrong hours");
        Assert.Equal(["Assigned", "InProgress", "OnHold", "InProgress", "Completed", "Closed", "Completed"],
            await Ctx.Set<WorkOrderStatusHistory>().AsNoTracking().Where(h => h.WorkOrderId == id).OrderBy(h => h.WorkOrderStatusHistoryId).Select(h => h.ToStatus).ToListAsync());
        Assert.Null((await Wo(id)).OriginatingOrganization);            // nothing of the flow is filled in afterwards

        var rejected = await OldOrderAsync("Open", DateTime.Now.AddDays(-30)); await Do(rejected, "legacy-reject", Manager);
        var cancelled = await OldOrderAsync("Assigned", DateTime.Now.AddDays(-30)); await Do(cancelled, "legacy-cancel", Manager);
        Assert.Equal(("Rejected", "Cancelled"), ((await Wo(rejected)).Status, (await Wo(cancelled)).Status));
    }

    [Fact]
    public async Task An_order_in_the_flow_does_not_take_the_old_way()
    {
        var id = await CreateAsync();
        await Fail(id, "legacy-assign", Executor);
        await Fail(id, "legacy-cancel", Manager);
        Assert.Equal(("Open", "created"), ((await Wo(id)).Status, StepOf(id)));
    }

    /// <summary>From the day the central workflow was in force, an order that did not start in it is an error: neither lifecycle takes it further.</summary>
    [Fact]
    public async Task An_order_made_after_the_flow_came_into_force_does_not_take_the_old_way_either()
    {
        var since = DateTime.Now.AddDays(-10);
        var binding = new WorkflowBinding { Module = "WorkOrder", EntityType = "WorkOrderLifecycle", Context = "Standard", WorkflowDefinitionId = 1, IsActive = true };
        Ctx.WorkflowBindings.Add(binding);
        await Ctx.SaveChangesAsync();
        binding.CreatedDate = since;
        await Ctx.SaveChangesAsync();

        var before = await OldOrderAsync("Open", since.AddDays(-1));
        await Do(before, "legacy-assign", Executor);
        var after = await OldOrderAsync("Open", since.AddDays(1));
        Assert.Contains("must be governed by the central workflow", await Fail(after, "legacy-assign", Executor));
        Assert.Equal("Open", (await Wo(after)).Status);
        var ready = await OldOrderAsync("Assigned", since.AddDays(1));
        Assert.Contains("must be governed by the central workflow", await Fail(ready, "legacy-start", Executor));
        var running = await OldOrderAsync("InProgress", since.AddDays(1));
        Assert.Contains("must be governed by the central workflow", await Fail(running, "legacy-complete", Executor, Data()));
    }
}
