using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Common;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Cmms;

/// <summary>Who runs a step in the work order tests: the employee and the roles.</summary>
public sealed record WorkOrderActor(int? EmployeeId, IReadOnlyList<string> Roles);

/// <summary>
/// The base of the work order tests: organizations (Maintenance, Engineering, Operations), disciplines and people; the roles and their rights are the shipped permission set work-order-access, and every step
/// of a work order runs the shipped action over the shipped flow (<see cref="InMemoryRecordSteps"/> in place of the SQL, <see cref="InMemoryFlowBook"/> in place of the flow tables). No right and no step is mocked.
/// </summary>
public abstract class WorkOrderGovernanceTestBase : IDisposable
{
    protected readonly PEMSDbContext Ctx = PemsDbContextFactory.CreateInMemory("wo-gov-" + Guid.NewGuid());
    protected readonly IAccessControlService AccessControl;
    /// <summary>Where the work orders stand in the shipped flow, and who took which step.</summary>
    protected readonly InMemoryFlowBook Book = new();
    /// <summary>The shipped permission set that says which role takes which step of a work order.</summary>
    protected const string AccessSet = "work-order-access";
    protected const string OrderModel = "work.work-order";
    protected int Mech, Elec, Instr, Civil, EquipmentId;
    protected int DeptMaint, DeptEng, DeptOps;

    // the people (employeeId, roles)
    protected WorkOrderActor Creator = null!, Planner = null!, DisciplineHead = null!, Executor = null!, Ops = null!, Verifier = null!, Approver = null!, Manager = null!,
        EngVerifier = null!, EngApprover = null!, ElecExecutor = null!, EngManager = null!;

    protected WorkOrderGovernanceTestBase()
    {
        DeptMaint = AddDept("Maintenance"); DeptEng = AddDept("Engineering"); DeptOps = AddDept("Operations");
        Mech = AddDiscipline("Mechanical", "MECH"); Elec = AddDiscipline("Electrical", "ELEC"); Instr = AddDiscipline("Instrumentation", "INST"); Civil = AddDiscipline("Civil", "CIV");
        Ctx.Projects.Add(new Project { ProjectCode = "P", ProjectName = "P" });
        Ctx.SaveChanges();
        Ctx.Set<Equipment>().Add(new Equipment { TagNumber = "P-101", Name = "Pump", DisciplineId = Mech, ProjectId = Ctx.Projects.First().ProjectId, IsActive = true });
        Ctx.SaveChanges();
        EquipmentId = Ctx.Set<Equipment>().First().EquipmentId;

        // the roles the shipped set grants to: the role catalog makes them at start
        foreach (var r in new[] { "MNT.Manager", "MNT.PlanningHead", "MNT.PlanningExpert", "MNT.DisciplineHead", "MNT.SeniorExpert", "MNT.Expert", "OPS.IssueAuthority",
            SystemRoles.DisciplineEngineer, SystemRoles.EngineeringSupervisor, SystemRoles.EngineeringManager, SystemRoles.MaintenanceEngineer, "Viewer" })
            Ctx.Roles.Add(new ApplicationRole { Name = r, NormalizedName = r.ToUpperInvariant() });
        Ctx.SaveChanges();
        ShippedPermissionSets.ApplyAsync(Ctx, AccessSet).GetAwaiter().GetResult();

        // departments and people
        Creator = Actor(DeptMaint, Mech, "MNT.PlanningExpert");
        Planner = Actor(DeptMaint, Mech, "MNT.PlanningHead");
        DisciplineHead = Actor(DeptMaint, Mech, "MNT.DisciplineHead");
        Executor = Actor(DeptMaint, Mech, "MNT.Expert");
        Ops = Actor(DeptOps, Mech, "OPS.IssueAuthority");
        Verifier = Actor(DeptMaint, Mech, "MNT.SeniorExpert");
        Approver = Actor(DeptMaint, Mech, "MNT.DisciplineHead");
        Manager = Actor(DeptMaint, Elec, "MNT.Manager");
        EngVerifier = Actor(DeptEng, Mech, SystemRoles.DisciplineEngineer);
        EngApprover = Actor(DeptEng, Mech, SystemRoles.EngineeringSupervisor);
        EngManager = Actor(DeptEng, Mech, SystemRoles.EngineeringManager);
        ElecExecutor = Actor(DeptMaint, Elec, "MNT.Expert");

        AccessControl = new AccessControlService(Ctx);
    }

    public void Dispose() => Ctx.Dispose();

    private int AddDept(string name) { var d = new Department { Name = name, Code = name[..3].ToUpper(), OrganizationDomain = name }; Ctx.Departments.Add(d); Ctx.SaveChanges(); return d.DepartmentId; }
    private int AddDiscipline(string name, string code) { var d = new Discipline { Name = name, Code = code, IsActive = true }; Ctx.Disciplines.Add(d); Ctx.SaveChanges(); return d.DisciplineId; }

    protected WorkOrderActor Actor(int dept, int discipline, params string[] roles)
    {
        var e = new Employee { FirstName = "E" + Guid.NewGuid().ToString("N")[..4], LastName = "T", DepartmentId = dept, DisciplineId = discipline, IsActive = true };
        Ctx.Employees.Add(e);
        Ctx.SaveChanges();
        return new WorkOrderActor(e.EmployeeId, roles);
    }

    /// <summary>The actual hours of a person through the shipped steps of the page (work-order-add-labor), run as <paramref name="who"/>.</summary>
    protected Task<(bool Success, string? Error)> LaborAsync(int id, WorkOrderActor who, int? employee, decimal regular, decimal overtime = 0, int? team = null, string? correction = null, DateTime? on = null)
        => ShippedAsync(who, "work-order-add-labor", ("workOrderId", id.ToString()), ("employeeId", employee?.ToString()), ("teamId", team?.ToString()),
            ("workDate", (on ?? DateTime.Today).ToString("s")), ("regularHours", regular.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            ("overtimeHours", overtime.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("correctionReason", correction));

    /// <summary>An hourly rate of a person, in force from a year ago.</summary>
    protected async Task RateAsync(int? employee, decimal rate, string type = "Normal")
    {
        Ctx.Set<EmployeeLaborRate>().Add(new EmployeeLaborRate { EmployeeId = employee!.Value, RateType = type, Rate = rate, EffectiveFrom = DateTime.Today.AddYears(-1), IsActive = true });
        await Ctx.SaveChangesAsync();
    }

    protected static WorkOrderActor WithRoles(WorkOrderActor a, params string[] extra) => new(a.EmployeeId, a.Roles.Concat(extra).ToArray());

    protected async Task<int> CreateAsync(string type = "Preventive", WorkOrderActor? creator = null)
    {
        var (ok, err, id) = await TryCreateAsync(creator ?? Creator, type);
        Assert.True(ok, err);
        return id;
    }

    /// <summary>SCRUM-1350: a new work order through the shipped steps of the form (work-order-create), run as <paramref name="who"/>.</summary>
    protected async Task<(bool Success, string? Error, int Id)> TryCreateAsync(WorkOrderActor who, string type = "Preventive", string priority = "Medium", int? equipment = null)
    {
        var outcome = await RunShippedAsync(who, "work-order-create", null, [("equipmentId", (equipment ?? EquipmentId).ToString()), ("workOrderType", type), ("priority", priority), ("description", "t")]);
        return outcome.Ok ? (true, null, int.Parse(outcome.Returned!["order.id"]!)) : (false, outcome.FormError?.Resolve(new System.Globalization.CultureInfo("en")) ?? "refused", 0);
    }

    /// <summary>An administrator (every permission) who is an employee as well.</summary>
    protected WorkOrderActor SystemAdminActor => new(Manager.EmployeeId, [SystemRoles.SystemAdmin]);

    /// <summary>SCRUM-1350: a planned work request through the shipped steps of its page (work-request-convert).</summary>
    protected Task<(bool Success, string? Error)> ConvertAsync(int request, WorkOrderActor who, string type = "Corrective")
        => ShippedAsync(who, "work-request-convert", ("id", request.ToString()), ("workOrderType", type));

    /// <summary>The shipped action that takes a step of the flow: the release, the completion and the reopening have a form of their own.</summary>
    private static string ActionOf(string step) => step switch
    {
        "issue" or "legacy-start" or "legacy-resume" => "work-order-release",
        "record-completion" or "legacy-complete" => "work-order-complete",
        "reopen" or "legacy-reopen" => "work-order-reopen",
        _ => "work-order-workflow-action",
    };

    /// <summary>One step of the flow (the slug of its transition) through the shipped action that takes it, run as <paramref name="who"/>.</summary>
    protected Task<(bool Success, string? Error)> StepAsync(int id, string step, WorkOrderActor who, string? comment = null, (string Name, string? Value)[]? completion = null)
        => ShippedAsync(who, ActionOf(step), [("id", id.ToString()), ("actionType", step), ("comment", comment), .. completion ?? []]);

    /// <summary>A reason for the steps that ask for one, for the tests whose subject is not the reason.</summary>
    private static string? ReasonFor(string step) => InMemoryFlowBook.Flow(OrderModel).Transitions.Any(t => t.Slug == step && t.CommentRequired) ? "test reason" : null;

    protected async Task Do(int id, string step, WorkOrderActor who, string? comment = null, (string Name, string? Value)[]? completion = null)
    {
        var (ok, err) = await StepAsync(id, step, who, comment ?? ReasonFor(step), completion);
        Assert.True(ok, $"{step} by {who.Roles.FirstOrDefault()}: {err}");
    }

    protected async Task<string> Fail(int id, string step, WorkOrderActor who, (string Name, string? Value)[]? completion = null)
    {
        var (ok, err) = await StepAsync(id, step, who, ReasonFor(step), completion);
        Assert.False(ok, $"{step} by {who.Roles.FirstOrDefault()} unexpectedly succeeded");
        return err ?? "";
    }

    /// <summary>The step of the flow the work order is in.</summary>
    protected string? StepOf(int id) => Book.Status(OrderModel, id);

    protected async Task<WorkOrder> Wo(int id) => await Ctx.Set<WorkOrder>().AsNoTracking().FirstAsync(w => w.WorkOrderId == id);

    protected async Task PlanAsync(int id, int? discipline = null)
    {
        await Do(id, "submit-planning", Creator);
        var (ok, err) = await SetPlanningAsync(id, discipline ?? Mech, Planner); Assert.True(ok, err);
        await Do(id, "complete-planning", Planner);
    }

    protected async Task PrepareAndIssueAsync(int id, WorkOrderActor? exec = null)
    {
        var (ok, err) = await AssignExecutorAsync(id, null, (exec ?? Executor).EmployeeId, DisciplineHead); Assert.True(ok, err);
        await Do(id, "request-issue", Planner);
        await Do(id, "issue", Ops);
        await Do(id, "start", exec ?? Executor);
    }

    /// <summary>Planned, prepared, issued and started: the work order is in execution.</summary>
    protected async Task RunToInProgressAsync(int id, WorkOrderActor? exec = null)
    {
        await PlanAsync(id);
        await PrepareAndIssueAsync(id, exec);
    }

    /// <summary>What the completion form posts.</summary>
    protected static (string Name, string? Value)[] Data(string? mode = "Leakage", string? cause = "Wear")
        => [("failureModeCode", mode), ("failureCauseCode", cause), ("rootCause", "seal"), ("downtimeHours", "2")];

    protected async Task RunToVerificationAsync(int id)
    {
        await RunToInProgressAsync(id);
        await Do(id, "record-completion", Executor, null, Data());
        await Do(id, "send-verification", Executor);
    }

    protected async Task RunToClosedAsync(int id)
    {
        await RunToVerificationAsync(id);
        await Do(id, "verify", Verifier);
        await Do(id, "close", Approver);
    }

    /// <summary>Sets the discipline and the department of origin to Engineering/Mechanical directly; the real way is in the test that turns a work request into an order.</summary>
    protected async Task MakeEngineeringOriginAsync(int id)
    {
        var w = await Ctx.Set<WorkOrder>().FirstAsync(x => x.WorkOrderId == id);
        w.OriginatingOrganization = OrganizationDomains.Engineering; w.OriginatingDisciplineId = Mech;
        await Ctx.SaveChangesAsync();
    }

    /// <summary>Makes an active team under a new maintenance group of the discipline (for the discipline scope of the executor and of the labour hours).</summary>
    protected int AddTeam(int disciplineId, string name = "Team")
    {
        var g = new MaintenanceGroup { Code = "G" + Guid.NewGuid().ToString("N")[..6], Name = name + "-Group", DisciplineId = disciplineId, IsActive = true };
        Ctx.Set<MaintenanceGroup>().Add(g);
        Ctx.SaveChanges();
        var t = new Team { Code = "T" + Guid.NewGuid().ToString("N")[..6], Name = name, MaintenanceGroupId = g.MaintenanceGroupId, IsActive = true };
        Ctx.Set<Team>().Add(t);
        Ctx.SaveChanges();
        return t.TeamId;
    }

    private sealed class NoTransaction : PEMS.Web.Definitions.IActionTransaction
    {
        public Task<PEMS.Web.Definitions.ActionOutcome> RunAsync(Func<Task<PEMS.Web.Definitions.ActionOutcome>> body, CancellationToken ct) => body();
    }

    /// <summary>Runs a shipped action of the page as <paramref name="who"/>; its message when it is refused.</summary>
    public Task<(bool Success, string? Error)> ShippedAsync(WorkOrderActor who, string key, params (string Name, string? Value)[] values) => ShippedAsync(who, key, null, values);

    /// <summary>The same with the steps of the action cut by <paramref name="cut"/>, where the writes after them need SQL.</summary>
    protected async Task<(bool Success, string? Error)> ShippedAsync(WorkOrderActor who, string key, Action<System.Text.Json.Nodes.JsonArray>? cut, params (string Name, string? Value)[] values)
        => await RunShippedAsync(who, key, cut, values) is { Ok: false } refused ? (false, (refused.FormError ?? refused.FieldErrors?.Values.FirstOrDefault())?.Resolve(new System.Globalization.CultureInfo("en")) ?? "refused") : (true, null);

    /// <summary>SCRUM-1350: the responsible discipline, the executor and the schedule are the shipped steps of the page, run as <paramref name="who"/>.</summary>
    protected Task<(bool Success, string? Error)> SetPlanningAsync(int id, int discipline, WorkOrderActor who)
        => ShippedAsync(who, "work-order-set-planning", ("id", id.ToString()), ("responsibleDisciplineId", discipline.ToString()));

    protected Task<(bool Success, string? Error)> AssignExecutorAsync(int id, int? team, int? employee, WorkOrderActor who)
        => ShippedAsync(who, "work-order-assign-executor", ("id", id.ToString()), ("teamId", team?.ToString()), ("employeeId", employee?.ToString()));

    protected Task<(bool Success, string? Error)> ScheduleAsync(int id, DateTime start, DateTime finish, WorkOrderActor who)
        => ShippedAsync(who, "work-order-set-schedule", ("id", id.ToString()), ("plannedStart", start.ToString("s")), ("plannedFinish", finish.ToString("s")));

    protected Task<(bool Success, string? Error)> MoveDayAsync(int id, DateTime day, WorkOrderActor who)
        => ShippedAsync(who, "work-order-move-day", ("id", id.ToString()), ("date", day.ToString("yyyy-MM-dd")));

    private async Task<PEMS.Web.Definitions.ActionOutcome> RunShippedAsync(WorkOrderActor who, string key, Action<System.Text.Json.Nodes.JsonArray>? cut, (string Name, string? Value)[] values)
    {
        // the user the test created for this employee (so the change log names the same user as before); else a user of its own
        var userName = await Ctx.Users.Where(u => u.EmployeeId == who.EmployeeId && u.UserName != null).Select(u => u.UserName!).FirstOrDefaultAsync() ?? "section-" + who.EmployeeId;
        if (!await Ctx.Users.AnyAsync(u => u.UserName == userName))
        {
            Ctx.Users.Add(new ApplicationUser { UserName = userName, NormalizedUserName = userName.ToUpperInvariant(), EmployeeId = who.EmployeeId });
            await Ctx.SaveChangesAsync();
        }
        var payload = PEMS.Tests.TestSupport.ShippedDefinitions.Payload("action", key);   // SCRUM-1313: its own file or its container
        var parameters = payload["parameters"]!.AsObject();
        cut?.Invoke(parameters["steps"]!.AsArray());

        var services = new ServiceCollection()
            .AddSingleton(Ctx)
            .AddSingleton<IDefinitionAccess>(new PEMS.Persistence.Definitions.PermissionDefinitionAccess(new PermissionService(Ctx, AccessControl)))
            .AddSingleton(AccessControl)   // the denials a refused gate keeps
            .AddSingleton(Book)
            .AddSingleton<IEnumerable<PEMS.Web.Definitions.IActionHandler>>(sp =>
            {
                var scopes = sp.GetRequiredService<IServiceScopeFactory>();
                return [new PEMS.Web.Definitions.ValuesComputeStep(null, scopes), new PEMS.Web.Definitions.PersonReadStep(scopes),
                    new PEMS.Web.Definitions.AccessCheckAction(scopes), new PEMS.Web.Definitions.AccessRecordAction(scopes),
                    .. PEMS.Tests.TestSupport.InMemoryRecordSteps.All(scopes)];
            })
            .BuildServiceProvider();
        PEMS.Web.Definitions.IActionHandler handler = (string?)payload["handler"] == "action.steps"
            ? new PEMS.Web.Definitions.StepsAction(services, new NoTransaction())
            : services.GetRequiredService<IEnumerable<PEMS.Web.Definitions.IActionHandler>>().FirstOrDefault(h => h.Key == (string?)payload["handler"])   // an action that is one step
            ?? new PEMS.Web.Definitions.OperationInvokeAction(services.GetRequiredService<IServiceScopeFactory>(),
                PEMS.Web.Definitions.OperationCatalog.Scan(typeof(PEMS.Application.Common.PemsOperationAttribute).Assembly));
        return await handler.ExecuteAsync(new PEMS.Web.Definitions.ActionInvocation(
            values.ToDictionary(v => v.Name, v => v.Value), "en", who.Roles.ToList(), userName, parameters, "10.0.0.9", null), CancellationToken.None);
    }
}

/// <summary>The rows of a work order as one person changes them: each method runs the shipped action of the page and says whether it was done.</summary>
public sealed class WorkOrderPage(WorkOrderGovernanceTestBase tests, WorkOrderActor who)
{
    /// <summary>The message of the last action, when it was refused.</summary>
    public string? Error { get; private set; }

    public async Task<bool> RunAsync(string action, params (string Name, object? Value)[] values)
    {
        (var done, Error) = await tests.ShippedAsync(who, action, values.Select(v => (v.Name, v.Value is IFormattable f ? f.ToString(null, System.Globalization.CultureInfo.InvariantCulture) : (string?)v.Value)).ToArray());
        return done;
    }

    public Task<bool> AddSpareUsage(int workOrder, int item, decimal quantity, decimal? unitCost, string? reason = null)
        => RunAsync("work-order-add-spare-usage", ("workOrderId", workOrder), ("materialItemId", item), ("quantity", quantity), ("unitCost", unitCost), ("correctionReason", reason));

    public Task<bool> ReturnSpareUsage(int usage, int workOrder, decimal quantity, string? reason)
        => RunAsync("work-order-return-spare-usage", ("maintenanceSpareUsageId", usage), ("workOrderId", workOrder), ("returnQuantity", quantity), ("reason", reason));

    public Task<bool> AddRequiredSkill(int workOrder, int skill, string? level, decimal? hours)
        => RunAsync("work-order-add-required-skill", ("workOrderId", workOrder), ("skillId", skill), ("minimumProficiencyLevel", level), ("plannedHours", hours));

    public Task<bool> RemoveRequiredSkill(int row, int workOrder) => RunAsync("work-order-remove-required-skill", ("requiredSkillId", row), ("workOrderId", workOrder));

    public Task<bool> AddRequiredMaterial(int workOrder, int item, decimal quantity)
        => RunAsync("work-order-add-required-material", ("workOrderId", workOrder), ("materialItemId", item), ("requiredQuantity", quantity));

    public Task<bool> RemoveRequiredMaterial(int row, int workOrder) => RunAsync("work-order-remove-required-material", ("workOrderMaterialId", row), ("workOrderId", workOrder));

    public Task<bool> CompleteTask(int task, int workOrder) => RunAsync("work-order-complete-task", ("workOrderTaskId", task), ("workOrderId", workOrder));

    public Task<bool> ReopenTask(int task, int workOrder) => RunAsync("work-order-reopen-task", ("workOrderTaskId", task), ("workOrderId", workOrder));

    public Task<bool> AddLaborEntry(int workOrder, int employee, int? team, DateTime day, decimal regular, decimal overtime, string? notes, string? reason = null)
        => RunAsync("work-order-add-labor", ("workOrderId", workOrder), ("employeeId", employee), ("teamId", team), ("workDate", day.ToString("O")), ("regularHours", regular), ("overtimeHours", overtime),
            ("notes", notes), ("correctionReason", reason));
}
