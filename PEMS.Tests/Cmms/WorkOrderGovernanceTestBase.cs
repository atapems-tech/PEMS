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
using PEMS.Persistence.Workflow;
using PEMS.Tests.TestSupport;
using PEMS.Web.Controllers;
using PEMS.WorkflowPlatform.Services;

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
    /// <summary>The phase access of the shipped model work.work-order over this database.</summary>
    protected readonly PEMS.Web.Definitions.IRecordPhaseAccess PhaseAccess;
    /// <summary>The shipped permission set that says which role takes which step of a work order.</summary>
    protected const string AccessSet = "work-order-access";
    protected const string OrderModel = ShippedPhaseAccess.WorkOrder;
    protected int Mech, Elec, Instr, Civil, EquipmentId;
    protected int DeptMaint, DeptEng, DeptOps;

    // (employeeId, roles) بازیگران
    protected WorkOrderActor Creator = null!, Planner = null!, DisciplineHead = null!, Executor = null!, Ops = null!, Verifier = null!, Approver = null!, Manager = null!,
        EngVerifier = null!, EngApprover = null!, ElecExecutor = null!, EngManager = null!;

    protected WorkOrderGovernanceTestBase()
    {
        DeptMaint = AddDept("Maintenance"); DeptEng = AddDept("Engineering"); DeptOps = AddDept("Operations");
        Mech = AddDiscipline("Mechanical", "MECH"); Elec = AddDiscipline("Electrical", "ELEC"); Instr = AddDiscipline("Instrumentation", "INST"); Civil = AddDiscipline("Civil", "CIV");
        Ctx.Projects.Add(new Project { ProjectCode = "P", ProjectName = "P" });
        Ctx.SaveChanges();
        Ctx.Equipments.Add(new Equipment { TagNumber = "P-101", Name = "Pump", DisciplineId = Mech, ProjectId = Ctx.Projects.First().ProjectId, IsActive = true });
        Ctx.SaveChanges();
        EquipmentId = Ctx.Equipments.First().EquipmentId;

        // the roles the shipped set grants to: the role catalog makes them at start
        foreach (var r in new[] { "MNT.Manager", "MNT.PlanningHead", "MNT.PlanningExpert", "MNT.DisciplineHead", "MNT.SeniorExpert", "MNT.Expert", "OPS.IssueAuthority",
            SystemRoles.DisciplineEngineer, SystemRoles.EngineeringSupervisor, SystemRoles.EngineeringManager, SystemRoles.MaintenanceEngineer, "Viewer" })
            Ctx.Roles.Add(new ApplicationRole { Name = r, NormalizedName = r.ToUpperInvariant() });
        Ctx.SaveChanges();
        ShippedPermissionSets.ApplyAsync(Ctx, AccessSet).GetAwaiter().GetResult();
        ShippedFlows.ShipAsync(new ServiceCollection().AddSingleton(Ctx).BuildServiceProvider(), ShippedFlows.WorkOrderReview).GetAwaiter().GetResult();

        // سازمان‌ها/بازیگران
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
        PhaseAccess = ShippedPhaseAccess.Over(Ctx, AccessControl, Book);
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
        Ctx.EmployeeLaborRates.Add(new EmployeeLaborRate { EmployeeId = employee!.Value, RateType = type, Rate = rate, EffectiveFrom = DateTime.Today.AddYears(-1), IsActive = true });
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
        var outcome = await RunShippedAsync(who, "work-order-create", [("equipmentId", (equipment ?? EquipmentId).ToString()), ("workOrderType", type), ("priority", priority), ("description", "t")]);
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

    protected async Task<WorkOrder> Wo(int id) => await Ctx.WorkOrders.AsNoTracking().FirstAsync(w => w.WorkOrderId == id);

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

    /// <summary>دیسیپلین/سازمان مبدأ را مستقیماً (Arrange) روی Engineering/Mechanical می‌گذارد؛ مسیر واقعی آن در تست تبدیل Work Request پوشش داده شده است.</summary>
    protected async Task MakeEngineeringOriginAsync(int id)
    {
        var w = await Ctx.WorkOrders.FirstAsync(x => x.WorkOrderId == id);
        w.OriginatingOrganization = OrganizationDomains.Engineering; w.OriginatingDisciplineId = Mech;
        await Ctx.SaveChangesAsync();
    }

    /// <summary>یک Team فعال زیر یک MaintenanceGroup تازه در دیسیپلین داده‌شده می‌سازد (برای تست اسکوپ دیسیپلین در تخصیص مجری و ثبت ساعت کار).</summary>
    protected int AddTeam(int disciplineId, string name = "Team")
    {
        var g = new MaintenanceGroup { Code = "G" + Guid.NewGuid().ToString("N")[..6], Name = name + "-Group", DisciplineId = disciplineId, IsActive = true };
        Ctx.MaintenanceGroups.Add(g);
        Ctx.SaveChanges();
        var t = new Team { Code = "T" + Guid.NewGuid().ToString("N")[..6], Name = name, MaintenanceGroupId = g.MaintenanceGroupId, IsActive = true };
        Ctx.Teams.Add(t);
        Ctx.SaveChanges();
        return t.TeamId;
    }

    /// <summary>
    /// SCRUM-437: the child-section POSTs (SetPlanning, AssignExecutor, SetSchedule) are shipped action definitions (work-order-*.json) run by the generic operation.invoke handler.
    /// This runs the real definition file for <paramref name="who"/> against this test database and mirrors the old controller outcome (a redirect plus a Message/Error toast).
    /// </summary>
    private sealed class NoTransaction : PEMS.Web.Definitions.IActionTransaction
    {
        public Task<PEMS.Web.Definitions.ActionOutcome> RunAsync(Func<Task<PEMS.Web.Definitions.ActionOutcome>> body, CancellationToken ct) => body();
    }

    public async Task<Microsoft.AspNetCore.Mvc.IActionResult> RunSectionActionAsync(Microsoft.AspNetCore.Mvc.Controller toast, WorkOrderActor who, string key, params (string Name, string? Value)[] values)
    {
        var outcome = await RunShippedAsync(who, key, values);
        toast.TempData[outcome.Ok ? "Message" : "Error"] = outcome.Ok ? "ok" : outcome.FormError?.Resolve(new System.Globalization.CultureInfo("en")) ?? "refused";
        return new Microsoft.AspNetCore.Mvc.RedirectToActionResult("Details", "WorkOrder", new { id = values.FirstOrDefault(v => v.Name == "id").Value });
    }

    protected async Task<(bool Success, string? Error)> ShippedAsync(WorkOrderActor who, string key, params (string Name, string? Value)[] values)
        => await RunShippedAsync(who, key, values) is { Ok: false } refused ? (false, (refused.FormError ?? refused.FieldErrors?.Values.FirstOrDefault())?.Resolve(new System.Globalization.CultureInfo("en")) ?? "refused") : (true, null);

    /// <summary>SCRUM-1350: the responsible discipline, the executor and the schedule are the shipped steps of the page, run as <paramref name="who"/>.</summary>
    protected Task<(bool Success, string? Error)> SetPlanningAsync(int id, int discipline, WorkOrderActor who)
        => ShippedAsync(who, "work-order-set-planning", ("id", id.ToString()), ("responsibleDisciplineId", discipline.ToString()));

    protected Task<(bool Success, string? Error)> AssignExecutorAsync(int id, int? team, int? employee, WorkOrderActor who)
        => ShippedAsync(who, "work-order-assign-executor", ("id", id.ToString()), ("teamId", team?.ToString()), ("employeeId", employee?.ToString()));

    protected Task<(bool Success, string? Error)> ScheduleAsync(int id, DateTime start, DateTime finish, WorkOrderActor who)
        => ShippedAsync(who, "work-order-set-schedule", ("id", id.ToString()), ("plannedStart", start.ToString("s")), ("plannedFinish", finish.ToString("s")));

    protected Task<(bool Success, string? Error)> MoveDayAsync(int id, DateTime day, WorkOrderActor who)
        => ShippedAsync(who, "work-order-move-day", ("id", id.ToString()), ("date", day.ToString("yyyy-MM-dd")));

    private async Task<PEMS.Web.Definitions.ActionOutcome> RunShippedAsync(WorkOrderActor who, string key, (string Name, string? Value)[] values)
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

        var services = new ServiceCollection()
            .AddSingleton(Ctx)
            .AddSingleton<IDefinitionAccess>(new PEMS.Persistence.Definitions.PermissionDefinitionAccess(new PermissionService(Ctx, AccessControl)))
            // the discipline review still runs on the workflow platform
            .AddSingleton<PEMS.WorkflowPlatform.Interfaces.IWorkflowRuntime>(new WorkflowRuntimeService(Ctx, actionRegistry: PemsWorkflowContracts.CreateActionRegistry()))
            .AddSingleton<PEMS.WorkflowPlatform.Interfaces.IWorkflowReadModelService>(new WorkflowReadModelService(Ctx, registry: PemsWorkflowContracts.CreateActionRegistry()))
            .AddSingleton(PhaseAccess)
            .AddSingleton(Book)
            // SCRUM-1250: a child write that is steps of the page (the phase steps around the entity handlers) runs on the same database and phase access
            .AddSingleton<IEnumerable<PEMS.Web.Definitions.IActionHandler>>(sp =>
            {
                var scopes = sp.GetRequiredService<IServiceScopeFactory>();
                var catalog = PEMS.Web.Definitions.EntityCatalog.Default();
                return [new PEMS.Web.Definitions.EntityCreateAction(scopes, catalog), new PEMS.Web.Definitions.EntityUpdateAction(scopes, catalog), new PEMS.Web.Definitions.EntityDeleteAction(scopes, catalog),
                    new PEMS.Web.Definitions.EntityReadAction(scopes, catalog), new PEMS.Web.Definitions.PhaseCheckStep(scopes), new PEMS.Web.Definitions.PhaseRecordStep(scopes),
                    new PEMS.Web.Definitions.ValuesComputeStep(null, scopes), new PEMS.Web.Definitions.PersonReadStep(scopes),
                    // the real step on the real runtime, in place of the stand-in of the same key
                    new PEMS.Web.Definitions.WorkflowExecuteAction(scopes), .. PEMS.Tests.TestSupport.InMemoryRecordSteps.All(scopes).Where(h => h.Key != "workflow.execute")];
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

/// <summary>
/// SCRUM-437: the spare-part, required-skill and required-material POSTs are shipped action definitions (work-order-*.json). These extension methods keep the old call shape of the tests
/// (<c>ctl.AddSpareUsage(...)</c>) and run the real definition for the user the controller was built for; the result is the redirect with the toast the controller used to give.
/// </summary>
public static class WorkOrderChildActionShims
{
    private sealed record Registration(WorkOrderGovernanceTestBase Owner, WorkOrderActor Who);

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<WorkOrderController, Registration> Owners = new();

    public static WorkOrderController As(this WorkOrderController ctl, WorkOrderGovernanceTestBase owner, WorkOrderActor who)
    {
        Owners.Remove(ctl); Owners.Add(ctl, new Registration(owner, who));
        return ctl;
    }

    private static Task<Microsoft.AspNetCore.Mvc.IActionResult> Run(WorkOrderController ctl, string key, params (string Name, string? Value)[] values)
    {
        Assert.True(Owners.TryGetValue(ctl, out var owner), "register the controller with .As(this, actor) in the test");
        return owner.Owner.RunSectionActionAsync(ctl, owner.Who, key, values);
    }

    public static Task<Microsoft.AspNetCore.Mvc.IActionResult> AddSpareUsage(this WorkOrderController ctl, int workOrderId, int materialItemId, decimal quantity, decimal? unitCost, string? correctionReason = null)
        => Run(ctl, "work-order-add-spare-usage", ("workOrderId", workOrderId.ToString()), ("materialItemId", materialItemId.ToString()), ("quantity", quantity.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("unitCost", unitCost?.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("correctionReason", correctionReason));

    public static Task<Microsoft.AspNetCore.Mvc.IActionResult> ReturnSpareUsage(this WorkOrderController ctl, int maintenanceSpareUsageId, int workOrderId, decimal returnQuantity, string? reason)
        => Run(ctl, "work-order-return-spare-usage", ("maintenanceSpareUsageId", maintenanceSpareUsageId.ToString()), ("workOrderId", workOrderId.ToString()), ("returnQuantity", returnQuantity.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("reason", reason));

    public static Task<Microsoft.AspNetCore.Mvc.IActionResult> AddRequiredSkill(this WorkOrderController ctl, int workOrderId, int skillId, string? minimumProficiencyLevel, decimal? plannedHours)
        => Run(ctl, "work-order-add-required-skill", ("workOrderId", workOrderId.ToString()), ("skillId", skillId.ToString()), ("minimumProficiencyLevel", minimumProficiencyLevel), ("plannedHours", plannedHours?.ToString(System.Globalization.CultureInfo.InvariantCulture)));

    public static Task<Microsoft.AspNetCore.Mvc.IActionResult> RemoveRequiredSkill(this WorkOrderController ctl, int requiredSkillId, int workOrderId)
        => Run(ctl, "work-order-remove-required-skill", ("requiredSkillId", requiredSkillId.ToString()), ("workOrderId", workOrderId.ToString()));

    public static Task<Microsoft.AspNetCore.Mvc.IActionResult> AddRequiredMaterial(this WorkOrderController ctl, int workOrderId, int materialItemId, decimal requiredQuantity)
        => Run(ctl, "work-order-add-required-material", ("workOrderId", workOrderId.ToString()), ("materialItemId", materialItemId.ToString()), ("requiredQuantity", requiredQuantity.ToString(System.Globalization.CultureInfo.InvariantCulture)));

    public static Task<Microsoft.AspNetCore.Mvc.IActionResult> RemoveRequiredMaterial(this WorkOrderController ctl, int workOrderMaterialId, int workOrderId)
        => Run(ctl, "work-order-remove-required-material", ("workOrderMaterialId", workOrderMaterialId.ToString()), ("workOrderId", workOrderId.ToString()));

    // SCRUM-764: the task check-off and the labor entry are action definitions too (work-order-complete-task, work-order-reopen-task, work-order-add-labor)
    public static Task<Microsoft.AspNetCore.Mvc.IActionResult> CompleteTask(this WorkOrderController ctl, int workOrderTaskId, int workOrderId)
        => Run(ctl, "work-order-complete-task", ("workOrderTaskId", workOrderTaskId.ToString()), ("workOrderId", workOrderId.ToString()));

    public static Task<Microsoft.AspNetCore.Mvc.IActionResult> ReopenTask(this WorkOrderController ctl, int workOrderTaskId, int workOrderId)
        => Run(ctl, "work-order-reopen-task", ("workOrderTaskId", workOrderTaskId.ToString()), ("workOrderId", workOrderId.ToString()));

    public static Task<Microsoft.AspNetCore.Mvc.IActionResult> AddLaborEntry(this WorkOrderController ctl, int workOrderId, int employeeId, int? teamId, DateTime workDate, decimal regularHours, decimal overtimeHours, string? notes, string? correctionReason = null)
        => Run(ctl, "work-order-add-labor", ("workOrderId", workOrderId.ToString()), ("employeeId", employeeId.ToString()), ("teamId", teamId?.ToString()), ("workDate", workDate.ToString("O")),
            ("regularHours", regularHours.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("overtimeHours", overtimeHours.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("notes", notes), ("correctionReason", correctionReason));
}
