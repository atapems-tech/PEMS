using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Persistence.Definitions;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Services;
using PEMS.Tests.Cmms;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>The rule of the work order as it was before its gates (SCRUM-1501), written as literals and not read from a definition: what each stage lets a user do with each part, and the order in which it refused.
/// H = the part is not there yet, R = read only, E = editable with the permission of the part, C = a correction, which also needs WorkOrder.CorrectActuals and a reason.</summary>
internal static class WorkOrderMatrix
{
    public static readonly IReadOnlyList<string> Phases =
        ["Created", "Planning", "Preparation", "OperationsIssue", "Released", "Execution", "OnHold", "Completion", "Verification", "FinalApproval", "Closed", "Cancelled", "Rejected"];

    /// <summary>The steps of the flow, in the order of <see cref="Phases"/>.</summary>
    public static readonly IReadOnlyList<string> Stages =
        ["created", "planning", "preparation", "operations-issue", "released", "execution", "on-hold", "completion", "verification", "final-approval", "closed", "cancelled", "rejected"];

    private static readonly string[] Final = ["Closed", "Cancelled", "Rejected"];

    //                                         Cre Pln Prp Iss Rel Exe Hld Cmp Ver Fin Cls Can Rej
    public static readonly IReadOnlyDictionary<string, string> Expected = new Dictionary<string, string>
    {
        ["RequiredSkills"]        = "E   E   E   R   R   R   R   R   R   R   R   R   R".Replace(" ", ""),
        ["RequiredMaterials"]     = "E   E   E   R   R   R   R   R   R   R   R   R   R".Replace(" ", ""),
        ["Crew"]                  = "E   E   E   R   R   R   R   R   R   R   R   R   R".Replace(" ", ""),
        ["Labor"]                 = "H   H   H   H   R   E   R   C   C   R   R   R   H".Replace(" ", ""),
        ["SpareParts"]            = "H   H   H   H   R   E   R   C   C   R   R   R   H".Replace(" ", ""),
        ["DisciplineReview"]      = "E   E   E   E   E   E   E   R   R   R   R   R   R".Replace(" ", ""),
        ["ResponsibleDiscipline"] = "H   E   E   R   R   R   R   R   R   R   R   R   R".Replace(" ", ""),
        ["ExecutorAssignment"]    = "H   H   E   R   R   R   R   R   R   R   R   R   R".Replace(" ", ""),
        ["Schedule"]              = "H   H   E   R   R   R   R   R   R   R   R   R   R".Replace(" ", ""),
        ["JobPlanTasks"]          = "R   R   R   R   R   E   R   R   R   R   R   R   R".Replace(" ", ""),
    };

    public static char Level(string part, string phase) => Expected[part][Phases.ToList().IndexOf(phase)];
    public static bool MayChange(string part, string phase) => Level(part, phase) is 'E' or 'C';

    public static string Permission(string part) => part switch { "ResponsibleDiscipline" => "WorkOrder.Plan", "ExecutorAssignment" or "Schedule" => "WorkOrder.Assign", "WorkOrder" => "WorkOrder.Reopen", _ => "WorkOrder.Edit" };

    /// <summary>The gate that says the same now.</summary>
    public static string Gate(string part) => part switch
    {
        "RequiredSkills" or "RequiredMaterials" or "Crew" => "requirements", "Labor" or "SpareParts" => "actuals", "DisciplineReview" => "review", "ResponsibleDiscipline" => "discipline",
        "ExecutorAssignment" or "Schedule" => "assignment", "JobPlanTasks" => "checklist", _ => "reopening",
    };

    /// <summary>The old answer: allowed, or the code of the first refusal; and whether the refusal was a security event. A stage nobody knows was the first phase.</summary>
    public static (string Code, bool Security) Before(string part, string stage, Func<string, bool> has, string? reason)
    {
        var phase = Stages.ToList().IndexOf(stage) is var at and >= 0 ? Phases[at] : Phases[0];
        return Level(part, phase) switch
        {
            'H' => ("SectionNotAvailable", Final.Contains(phase)),
            'R' => (Final.Contains(phase) ? "WorkOrderImmutable" : "SectionReadOnly", Final.Contains(phase)),
            _ when !has(Permission(part)) => ("MissingPermission", true),
            'E' => ("Allowed", false),
            _ when !has("WorkOrder.CorrectActuals") => ("MissingCorrectionPermission", true),
            _ when string.IsNullOrWhiteSpace(reason) => ("ReasonRequired", false),
            _ => ("Allowed", false),
        };
    }
}

/// <summary>SCRUM-1501: the gates of the shipped work order beside the rule they replace, for every part, stage, set of rights and reason: nobody may do more or less than before, and a refusal is kept with the same code.</summary>
public class WorkOrderGatesTableTests
{
    private static readonly RecordModel Order = ModelRecords.Parse("work", "work-order", ShippedDefinitions.Payload("model", "work.work-order").ToJsonString());
    private static readonly RecordModel Change = ModelRecords.Parse("work", "order-change", ShippedDefinitions.Payload("model", "work.order-change").ToJsonString());
    private static readonly string[] Rights = ["WorkOrder.Edit", "WorkOrder.Plan", "WorkOrder.Assign", "WorkOrder.CorrectActuals", "WorkOrder.Reopen"];

    /// <summary>The deny rules of the step every change of a part begins with, as the shipped actions have it.</summary>
    private static readonly JsonNode Deny = Steps("record.read").First(s => (string?)s["parameters"]!["gate"] == "actuals")["parameters"]!["deny"]!;

    /// <summary>The steps of the shipped actions that check a part of the order (record.read) or log its change (record.create).</summary>
    private static List<JsonObject> Steps(string handler)
        => ShippedDefinitions.Containers("model", "flow", "screen", "module").SelectMany(Objects)
            .Where(o => (string?)o["handler"] == handler && o["values"] is JsonObject v && (string?)v["part"] is { } part && part.StartsWith("literal:", StringComparison.Ordinal)).ToList();

    private static IEnumerable<JsonObject> Objects(JsonNode? node) => node switch
    {
        JsonObject o => o.SelectMany(p => Objects(p.Value)).Prepend(o),
        JsonArray list => list.SelectMany(Objects),
        _ => [],
    };

    private static bool Lets(string name, string stage, Func<string, bool> has)
    {
        var gate = Order.Gates!.Gates[name];
        var asked = gate.Where?["stage"];
        var fits = asked switch
        {
            null => true,
            JsonValue only => (string?)only == stage,
            _ when asked["in"] is JsonArray some => some.Any(s => (string?)s == stage),
            _ => asked["notIn"]!.AsArray().All(s => (string?)s != stage),
        };
        return fits && (gate.Permission is null || has(gate.Permission)) && (gate.AnyOf.Count == 0 || gate.AnyOf.Any(way => Lets(way.Gate, stage, has)));
    }

    /// <summary>The answer now: the gate, then the deny rules of the step; for a refusal, what the engine writes in the log.</summary>
    private static (string Code, bool Security) Now(string part, string stage, IReadOnlyCollection<string> held, string? reason)
    {
        var gate = WorkOrderMatrix.Gate(part);
        var row = new Dictionary<string, object?> { ["id"] = 1, ["stage"] = stage, ["status"] = "InProgress" };
        var posted = new Dictionary<string, string?> { ["part"] = part, ["action"] = "Add", ["row"] = "7", ["reason"] = reason };
        var by = !Lets(gate, stage, held.Contains) ? Lets(gate, stage, _ => true) ? "permission" : "row" : EntityJson.Denied(Deny, row, posted, "sara", []) is not null ? "rule" : null;
        if (by is null) return ("Allowed", false);
        var (kept, problem) = ModelFlows.NewRow(Order, 1, row, Change, ModelFlow.CreateEffect(Order.Gates!.Gates[gate].Refused!), "sara", [], new FlowUser("sara", []) { Permissions = held }, posted,
            new Dictionary<string, object?> { ["by"] = by, ["title"] = "In Execution" });
        Assert.True(kept is not null, problem?.ToString());
        Assert.Equal(("Denied", part, "Add", "7", "sara", "InProgress", "In Execution"),
            ((string?)kept!["outcome"], (string?)kept["section"], (string?)kept["action"], (string?)kept["record-ref"], (string?)kept["changed-by-user-name"], (string?)kept["work-order-status"], (string?)kept["workflow-stage"]));
        return ((string)kept["code"]!, RecordPosting.Text(kept["is-security-event"]) is "true" or "1");
    }

    [Fact]
    public void Nobody_may_do_more_or_less_than_before_and_a_refusal_has_the_same_code()
    {
        var different = new List<string>();
        foreach (var part in WorkOrderMatrix.Expected.Keys)
            foreach (var stage in WorkOrderMatrix.Stages.Append("a-stage-nobody-knows"))
                for (var set = 0; set < 1 << Rights.Length; set++)
                {
                    var held = Rights.Where((_, i) => (set & 1 << i) != 0).ToList();
                    foreach (var reason in new[] { null, "  ", "a typo" })
                        if (WorkOrderMatrix.Before(part, stage, held.Contains, reason) is var before && Now(part, stage, held, reason) is var now && before != now)
                            different.Add($"{part} @ {stage} [{string.Join(", ", held)}] '{reason}': {before} is now {now}");
                }
        Assert.True(different.Count == 0, string.Join(Environment.NewLine, different.Take(20)));
    }

    [Fact]
    public void A_page_shows_the_controls_of_a_part_where_a_change_with_a_reason_is_accepted()
    {
        foreach (var part in WorkOrderMatrix.Expected.Keys)
            foreach (var stage in WorkOrderMatrix.Stages)
                Assert.Equal(WorkOrderMatrix.Before(part, stage, _ => true, "a typo").Code == "Allowed", Lets(WorkOrderMatrix.Gate(part), stage, _ => true));
    }

    [Fact]
    public void The_table_has_every_step_of_the_shipped_flow()
        => Assert.Equal(InMemoryFlowBook.Flow("work.work-order").Statuses.Where(s => !s.Retired).Select(s => s.Slug).Order(), WorkOrderMatrix.Stages.Order());

    [Fact]
    public void The_shipped_models_are_valid_and_every_change_of_a_part_asks_the_gate_of_that_part_and_is_kept()
    {
        foreach (var model in new[] { "work.work-order", "work.order-change", "work.order-skill", "work.order-task", "work.spare-usage", "work.work-order-labor", "work.work-order-material", "organization.crew", "organization.crew-member" })
            Assert.Empty(new ModelDefinitionKind().Validate(ShippedDefinitions.Payload("model", model).ToJsonString(), new DefinitionLimits()));
        var checks = Steps("record.read");
        Assert.True(checks.Count >= 19, $"only {checks.Count} changes are guarded");
        Assert.Equal(checks.Count, Steps("record.create").Count);   // each is logged too
        foreach (var check in checks)
        {
            var gate = (string)check["parameters"]!["gate"]!;
            Assert.Equal(WorkOrderMatrix.Gate(((string)check["values"]!["part"]!)["literal:".Length..]), gate);
            Assert.NotNull(Order.Gates!.Gates[gate].Refused);
            Assert.Empty(new RecordReadAction(null!).ValidateParameters((JsonObject)check["parameters"]!));
        }
    }
}

/// <summary>SCRUM-1501: the shipped actions of a work order over the shipped flow, rights and gates, in every stage: what is changed, what is refused and what the change log keeps.</summary>
public class WorkOrderGatesShippedTests : WorkOrderGovernanceTestBase
{
    private WorkOrderPage Page(WorkOrderActor who) => new(this, who);

    // ---- ساخت Work Order در هر فاز واقعی ----------------------------------------------------------------------------------
    private async Task<(string Phase, int Id)[]> BuildAllPhasesAsync()
    {
        var list = new List<(string, int)>();

        var created = await CreateAsync(); list.Add(("Created", created));

        var planning = await CreateAsync(); await Do(planning, "submit-planning", Creator); list.Add(("Planning", planning));

        var prep = await CreateAsync(); await PlanAsync(prep); list.Add(("Preparation", prep));

        var issue = await CreateAsync(); await PlanAsync(issue);
        Assert.True((await AssignExecutorAsync(issue, null, Executor.EmployeeId, DisciplineHead)).Success);
        await Do(issue, "request-issue", Planner); list.Add(("OperationsIssue", issue));

        var released = await CreateAsync(); await PlanAsync(released);
        Assert.True((await AssignExecutorAsync(released, null, Executor.EmployeeId, DisciplineHead)).Success);
        await Do(released, "request-issue", Planner); await Do(released, "issue", Ops); list.Add(("Released", released));

        var exec = await CreateAsync("Corrective"); await RunToInProgressAsync(exec); list.Add(("Execution", exec));

        var hold = await CreateAsync(); await RunToInProgressAsync(hold); await Do(hold, "hold", DisciplineHead); list.Add(("OnHold", hold));

        var completion = await CreateAsync("Corrective"); await RunToInProgressAsync(completion);
        await Do(completion, "record-completion", Executor, null, Data()); list.Add(("Completion", completion));

        var verification = await CreateAsync("Corrective"); await RunToVerificationAsync(verification); list.Add(("Verification", verification));

        var finalApproval = await CreateAsync("Corrective"); await RunToVerificationAsync(finalApproval); await Do(finalApproval, "verify", Verifier);
        list.Add(("FinalApproval", finalApproval));

        var closed = await CreateAsync("Corrective"); await RunToVerificationAsync(closed); await Do(closed, "verify", Verifier); await Do(closed, "close", Approver);
        list.Add(("Closed", closed));

        var cancelled = await CreateAsync(); await RunToInProgressAsync(cancelled); await Do(cancelled, "cancel-work", Manager); list.Add(("Cancelled", cancelled));

        var rejected = await CreateAsync(); await Do(rejected, "submit-planning", Creator); await Do(rejected, "reject", Planner); list.Add(("Rejected", rejected));

        return list.ToArray();
    }

    private int _seed;
    private async Task<(int SkillId, int MaterialId)> SeedCatalogAsync()
    {
        var skill = new Skill { Name = "Welding-" + (++_seed), IsActive = true };
        var material = new MaterialItem { MaterialCode = "MM-" + _seed, Description = "Seal", IsStockItem = true, IsActive = true };
        var wh = new Warehouse { Code = "WH-" + _seed, Name = "Main", IsActive = true };
        Ctx.Set<Skill>().Add(skill); Ctx.Set<MaterialItem>().Add(material); Ctx.Set<Warehouse>().Add(wh);
        await Ctx.SaveChangesAsync();
        Ctx.Set<MaterialStock>().Add(new MaterialStock { MaterialItemId = material.MaterialItemId, WarehouseId = wh.WarehouseId, OnHandQuantity = 100, IsActive = true });
        await Ctx.SaveChangesAsync();
        return (skill.SkillId, material.MaterialItemId);
    }

    [Fact]
    public async Task Each_part_is_changed_or_refused_in_every_stage_exactly_as_the_table_says()
    {
        var phases = await BuildAllPhasesAsync();
        var c = await SeedCatalogAsync();
        var changes = new (string Part, Func<WorkOrderPage, int, Task<bool>> Run, Func<int, Task<int>> Count)[]
        {
            ("RequiredSkills", (page, id) => page.AddRequiredSkill(id, c.SkillId, "Basic", 2), id => Ctx.Set<RequiredSkill>().CountAsync(x => x.WorkOrderId == id)),
            ("RequiredMaterials", (page, id) => page.AddRequiredMaterial(id, c.MaterialId, 3), id => Ctx.Set<WorkOrderMaterial>().CountAsync(x => x.WorkOrderId == id)),
            ("SpareParts", (page, id) => page.AddSpareUsage(id, c.MaterialId, 1, 10, "reason"), id => Ctx.Set<MaintenanceSpareUsage>().CountAsync(x => x.WorkOrderId == id)),
        };
        foreach (var (part, run, count) in changes)
            foreach (var (phase, id) in phases)
            {
                var (before, may, page) = (await count(id), WorkOrderMatrix.MayChange(part, phase), Page(DisciplineHead));      // the head may edit and correct
                Assert.True(await run(page, id) == may, $"{part} @ {phase}: {page.Error ?? "accepted"}");
                Assert.Equal(before + (may ? 1 : 0), await count(id));
                if (!may) Assert.False(string.IsNullOrWhiteSpace(page.Error));

                Assert.False(await run(Page(Creator), id), $"{part} @ {phase}: accepted without WorkOrder.Edit");
                Assert.Equal(before + (may ? 1 : 0), await count(id));
            }
    }

    /// <summary>A work order of the old lifecycle has no step in the flow: its stored status alone decides, and its log line has no stage.</summary>
    [Theory]
    [InlineData("Open", true)]
    [InlineData("Assigned", true)]
    [InlineData("InProgress", false)]
    [InlineData("Closed", false)]
    public async Task A_work_order_outside_the_flow_stands_in_the_stage_of_its_stored_status(string status, bool changed)
    {
        var skill = (await SeedCatalogAsync()).SkillId;
        var old = new WorkOrder { EquipmentId = EquipmentId, WorkOrderNumber = "WO-OLD", WorkOrderType = "Preventive", Priority = "Medium", Status = status, IsActive = true };
        Ctx.Set<WorkOrder>().Add(old);
        await Ctx.SaveChangesAsync();

        Assert.Equal(changed, await Page(DisciplineHead).AddRequiredSkill(old.WorkOrderId, skill, null, null));
        var log = await Ctx.Set<WorkOrderChangeLog>().AsNoTracking().SingleAsync();
        Assert.Equal((status, changed ? "Allowed" : "Denied", status == "Closed"), (log.WorkOrderStatus, log.Outcome, log.IsSecurityEvent));
        Assert.Null(log.WorkflowStage);
    }

    [Fact]
    public async Task A_refusal_writes_every_field_of_the_change_log_and_a_finished_work_order_also_writes_the_access_denial()
    {
        var item = (await SeedCatalogAsync()).MaterialId;
        var created = await CreateAsync();
        var userId = await UserForAsync(DisciplineHead);

        Assert.False(await Page(DisciplineHead).AddSpareUsage(created, item, 1, 5, new string('r', 700)));
        var row = await Ctx.Set<WorkOrderChangeLog>().AsNoTracking().SingleAsync();
        Assert.Equal((created, "SpareParts", "Add", item.ToString(), "Denied", "SectionNotAvailable"), (row.WorkOrderId, row.Section, row.Action, row.RecordRef, row.Outcome, row.Code));
        Assert.Equal(("Open", "Created", DisciplineHead.EmployeeId, (int?)userId, "u" + DisciplineHead.EmployeeId, "10.0.0.9"),
            (row.WorkOrderStatus, row.WorkflowStage, row.ChangedByEmployeeId, row.ChangedByUserId, row.ChangedByUserName, row.IpAddress));
        Assert.Equal(new string('r', 500), row.Reason);          // cut to the column
        Assert.Null(row.BeforeValue); Assert.Null(row.AfterValue); Assert.False(row.IsSecurityEvent);
        Assert.InRange(row.ChangedDate, DateTime.Now.AddMinutes(-5), DateTime.Now);
        Assert.DoesNotContain(await Ctx.AuthorizationAuditLogs.AsNoTracking().ToListAsync(), a => a.ActionName.StartsWith("ChildMutation"));

        // without the permission: a security event, but the work order is not finished, so no access denial
        Assert.False(await Page(Creator).AddRequiredMaterial(created, item, 1));
        var unheld = await Ctx.Set<WorkOrderChangeLog>().AsNoTracking().SingleAsync(l => l.Section == "RequiredMaterials");
        Assert.Equal(("MissingPermission", true), (unheld.Code, unheld.IsSecurityEvent));
        Assert.DoesNotContain(await Ctx.AuthorizationAuditLogs.AsNoTracking().ToListAsync(), a => a.ActionName.StartsWith("ChildMutation"));

        var cancelled = await CreateAsync(); await RunToInProgressAsync(cancelled); await Do(cancelled, "cancel-work", Manager);
        Assert.False((await ShippedAsync(DisciplineHead, "work-order-set-schedule", ("id", cancelled.ToString()), ("plannedStart", "2027-01-01T08:00:00"), ("plannedFinish", "2027-01-02T08:00:00"))).Success);
        var denial = (await Ctx.AuthorizationAuditLogs.AsNoTracking().ToListAsync()).Single(a => a.ActionName.StartsWith("ChildMutation"));
        Assert.Equal(("WorkOrder", "ChildMutation:Schedule.Edit", cancelled.ToString()), (denial.ResourceName, denial.ActionName, denial.ResourceId));
        var final = await Ctx.Set<WorkOrderChangeLog>().AsNoTracking().SingleAsync(l => l.WorkOrderId == cancelled && l.Outcome == "Denied");
        Assert.Equal(("WorkOrderImmutable", true), (final.Code, final.IsSecurityEvent));
    }

    [Fact]
    public async Task A_correction_needs_its_own_permission_beside_the_one_to_edit()
    {
        var id = await CreateAsync("Corrective"); await RunToVerificationAsync(id);
        var item = (await SeedCatalogAsync()).MaterialId;
        var page = Page(Executor);                               // may edit, may not correct

        Assert.False(await page.AddSpareUsage(id, item, 1, 5, "typo"));
        Assert.Contains("WorkOrder.CorrectActuals", page.Error);
        Assert.Equal("MissingCorrectionPermission", (await Ctx.Set<WorkOrderChangeLog>().AsNoTracking().SingleAsync(l => l.Section == "SpareParts")).Code);
        Assert.True(await Page(DisciplineHead).AddSpareUsage(id, item, 1, 5, "typo"));
    }

    [Fact]
    public async Task An_unknown_work_order_is_refused_and_leaves_no_row()
    {
        var page = Page(DisciplineHead);
        Assert.False(await page.AddRequiredSkill(987654, (await SeedCatalogAsync()).SkillId, null, null));
        Assert.Equal("Work Order not found.", page.Error);
        Assert.Empty(Ctx.Set<WorkOrderChangeLog>());
    }

    /// <summary>H27: بقیه‌ی POSTهای فرزند (حذف مهارت/متریال، برگشت قطعه، چک‌لیست، برنامه‌ریزی، تخصیص، زمان‌بندی) روی Created / In Execution / Completion / Verification / Closed.</summary>
    [Fact]
    public async Task Remaining_child_posts_are_rejected_with_a_message_and_change_nothing_in_the_phases_the_matrix_forbids()
    {
        var catalog = await SeedCatalogAsync();
        var created = await CreateAsync();
        var execution = await CreateAsync("Corrective"); await RunToInProgressAsync(execution);
        var completion = await CreateAsync("Corrective"); await RunToInProgressAsync(completion); await Do(completion, "record-completion", Executor, null, Data());
        var verification = await CreateAsync("Corrective"); await RunToVerificationAsync(verification);
        var closed = await CreateAsync("Corrective"); await RunToVerificationAsync(closed); await Do(closed, "verify", Verifier); await Do(closed, "close", Approver);

        var phases = new (string Phase, int Id)[] { ("Created", created), ("Execution", execution), ("Completion", completion), ("Verification", verification), ("Closed", closed) };
        var cells = 0;
        foreach (var (phase, id) in phases)
        {
            // داده‌ی فرزند موجود برای حذف/برگشت/چک‌لیست
            Ctx.Set<RequiredSkill>().Add(new RequiredSkill { WorkOrderId = id, SkillId = catalog.SkillId, CreatedDate = DateTime.Now });
            Ctx.Set<WorkOrderMaterial>().Add(new WorkOrderMaterial { WorkOrderId = id, MaterialItemId = catalog.MaterialId, RequiredQuantity = 1 });
            var task = new WorkOrderTask { WorkOrderId = id, TaskNumber = 1, Title = "T", IsCompleted = false };
            Ctx.Set<WorkOrderTask>().Add(task);
            var usage = new MaintenanceSpareUsage { WorkOrderId = id, MaterialItemId = catalog.MaterialId, Quantity = 2, UnitCost = 10, TotalCost = 20, IsActive = true };
            Ctx.Set<MaintenanceSpareUsage>().Add(usage);
            await Ctx.SaveChangesAsync();
            var skillId = Ctx.Set<RequiredSkill>().Single(x => x.WorkOrderId == id).RequiredSkillId;
            var materialId = Ctx.Set<WorkOrderMaterial>().Single(x => x.WorkOrderId == id).WorkOrderMaterialId;

            var page = Page(DisciplineHead);
            var planner = Page(Planner);

            async Task Rejected(Func<Task<bool>> post, Func<Task<bool>> unchanged, string name)
            {
                Assert.False(await post(), $"{name} @ {phase}: accepted although the matrix forbids it");
                Assert.True(await unchanged(), $"{name} @ {phase}: data changed although the matrix forbids it");
                cells++;
            }

            var skillsOpen = WorkOrderMatrix.Level("RequiredSkills", phase) == 'E';
            if (!skillsOpen)
            {
                await Rejected(() => page.RemoveRequiredSkill(skillId, id), async () => await Ctx.Set<RequiredSkill>().AnyAsync(x => x.RequiredSkillId == skillId), "RemoveRequiredSkill");
                await Rejected(() => page.RemoveRequiredMaterial(materialId, id), async () => await Ctx.Set<WorkOrderMaterial>().AnyAsync(x => x.WorkOrderMaterialId == materialId), "RemoveRequiredMaterial");
                Assert.NotNull(page.Error);
            }
            else
            {
                await page.RemoveRequiredSkill(skillId, id); await page.RemoveRequiredMaterial(materialId, id);          // Created: مجاز
                Assert.False(await Ctx.Set<RequiredSkill>().AnyAsync(x => x.RequiredSkillId == skillId)); Assert.False(await Ctx.Set<WorkOrderMaterial>().AnyAsync(x => x.WorkOrderMaterialId == materialId));
            }

            var tasksOpen = phase == "Execution";
            if (!tasksOpen)
            {
                await Rejected(() => page.CompleteTask(task.WorkOrderTaskId, id), async () => !(await Ctx.Set<WorkOrderTask>().AsNoTracking().SingleAsync(x => x.WorkOrderTaskId == task.WorkOrderTaskId)).IsCompleted, "CompleteTask");
                task.IsCompleted = true; await Ctx.SaveChangesAsync();
                await Rejected(() => page.ReopenTask(task.WorkOrderTaskId, id), async () => (await Ctx.Set<WorkOrderTask>().AsNoTracking().SingleAsync(x => x.WorkOrderTaskId == task.WorkOrderTaskId)).IsCompleted, "ReopenTask");
            }
            else
            {
                await page.CompleteTask(task.WorkOrderTaskId, id);
                Assert.True((await Ctx.Set<WorkOrderTask>().AsNoTracking().SingleAsync(x => x.WorkOrderTaskId == task.WorkOrderTaskId)).IsCompleted);
            }

            // برگشت قطعه: Editable فقط در Execution؛ در Completion/Verification اصلاح (با دلیل و مجوز) و در Closed ممنوع. بدون مبدأ Issue برگشت در سرویس رد می‌شود - فقط ممنوعیت فاز سنجیده می‌شود
            if (phase is "Created" or "Closed")
                await Rejected(() => page.ReturnSpareUsage(usage.MaintenanceSpareUsageId, id, 1, "reason"), async () => (await Ctx.Set<MaintenanceSpareUsage>().AsNoTracking().SingleAsync(x => x.MaintenanceSpareUsageId == usage.MaintenanceSpareUsageId)).ReturnedQuantity is null or 0, "ReturnSpareUsage");

            // برنامه‌ریزی / تخصیص / زمان‌بندی: فقط Planning/Preparation (دیسیپلین) و Preparation (تخصیص/زمان‌بندی)
            var woBefore = await Ctx.Set<WorkOrder>().AsNoTracking().SingleAsync(w => w.WorkOrderId == id);
            await Rejected(() => planner.RunAsync("work-order-set-planning", ("id", id.ToString()), ("responsibleDisciplineId", Elec.ToString())), async () => (await Ctx.Set<WorkOrder>().AsNoTracking().SingleAsync(w => w.WorkOrderId == id)).ResponsibleDisciplineId == woBefore.ResponsibleDisciplineId, "SetPlanning");
            await Rejected(() => page.RunAsync("work-order-assign-executor", ("id", id.ToString()), ("employeeId", Executor.EmployeeId.ToString())), async () => (await Ctx.Set<WorkOrder>().AsNoTracking().SingleAsync(w => w.WorkOrderId == id)).AssignedEmployeeId == woBefore.AssignedEmployeeId, "AssignExecutor");
            await Rejected(() => page.RunAsync("work-order-set-schedule", ("id", id.ToString()), ("plannedStart", DateTime.Today.ToString("O")), ("plannedFinish", DateTime.Today.AddDays(1).ToString("O"))), async () => (await Ctx.Set<WorkOrder>().AsNoTracking().SingleAsync(w => w.WorkOrderId == id)).PlannedStart == woBefore.PlannedStart, "SetSchedule");
            Assert.NotNull(page.Error);          // آخرین رد (SetSchedule) پیام مشخص دارد
        }
        Assert.True(cells >= 25, $"only {cells} rejected cells were exercised");

        // و در Closed هر رویداد امنیتی ثبت شده است
        Assert.True(await Ctx.Set<WorkOrderChangeLog>().CountAsync(l => l.WorkOrderId == closed && l.Outcome == "Denied" && l.IsSecurityEvent) >= 6);
    }

    /// <summary>A crew is made and manned under the same gate on the work order page and on the page of the crews. Only the steps up to the check run here: the writes after it are tested with SQL.</summary>
    [Fact]
    public async Task The_crew_of_a_closed_work_order_is_not_changed_by_anybody()
    {
        var closed = await CreateAsync("Corrective"); await RunToClosedAsync(closed);
        var open = await CreateAsync();
        var admin = Executor with { Roles = [SystemRoles.SystemAdmin] };
        Crew[] crews = [.. new int?[] { closed, open, null }.Select((order, i) => new Crew { Code = "CR-" + i, Name = "Crew " + i, WorkOrderId = order })];
        Ctx.Set<Crew>().AddRange(crews);
        await Ctx.SaveChangesAsync();

        foreach (var (at, passes) in new[] { (0, false), (1, true), (2, true) })          // the closed one, the open one, a crew without a work order
            foreach (var action in new[] { "crew-create", "crew-add-member" })
            {
                var (done, error) = await ShippedAsync(admin, action, UntilTheCheck, ("workOrderId", crews[at].WorkOrderId?.ToString()), ("code", "CR-9"), ("name", "New"),
                    ("crewId", crews[at].CrewId.ToString()));
                Assert.True(done == passes, $"{action} on crew {at}: {error ?? "accepted"}");
            }
        Assert.Equal(2, await Ctx.Set<WorkOrderChangeLog>().CountAsync(l => l.WorkOrderId == closed && l.Outcome == "Denied" && l.Section == "Crew" && l.Code == "WorkOrderImmutable"));

        // on the work order page the work order is required: without one the step refuses, it does not pass
        Assert.False((await ShippedAsync(admin, "work-order-create-crew", UntilTheCheck, ("workOrderId", null), ("code", "X"))).Success);
    }

    private static void UntilTheCheck(JsonArray steps)
    {
        var check = steps.ToList().FindIndex(s => (string?)s!["parameters"]?["gate"] == "requirements");
        while (steps.Count > check + 1) steps.RemoveAt(steps.Count - 1);
    }

    [Fact]
    public void Crew_model_refuses_a_work_order_that_does_not_exist()
    {
        var field = PEMS.Tests.TestSupport.ShippedDefinitions.Payload("model", "organization.crew")["fields"]!.AsArray().Single(f => f!["slug"]!.GetValue<string>() == "work-order")!;

        Assert.Equal("work.work-order", field["target"]!.GetValue<string>());
        Assert.NotNull(field["mustExist"]!["message"]!["fa"]);
    }

    private async Task<int> SeedRateAsync(int employeeId, decimal rate = 100, decimal overtime = 150)
    {
        Ctx.Set<EmployeeLaborRate>().AddRange(
            new EmployeeLaborRate { EmployeeId = employeeId, RateType = "Normal", Rate = rate, EffectiveFrom = DateTime.Today.AddYears(-1), IsActive = true },
            new EmployeeLaborRate { EmployeeId = employeeId, RateType = "Overtime", Rate = overtime, EffectiveFrom = DateTime.Today.AddYears(-1), IsActive = true });
        await Ctx.SaveChangesAsync();
        return employeeId;
    }

    private async Task<int> UserForAsync(WorkOrderActor actor)
    {
        // a planning step of the arrangement may have made the user of this employee already; the steps run as that one
        if (await Ctx.Users.FirstOrDefaultAsync(x => x.EmployeeId == actor.EmployeeId) is { } known) return known.Id;
        var u = new ApplicationUser { UserName = "u" + actor.EmployeeId, NormalizedUserName = "U" + actor.EmployeeId, EmployeeId = actor.EmployeeId, Email = "u" + actor.EmployeeId + "@t.local" };
        Ctx.Users.Add(u);
        await Ctx.SaveChangesAsync();
        return u.Id;
    }

    [Fact]
    public async Task Labor_and_spare_changes_in_execution_are_accepted_and_audited_with_who_when_state_and_values()
    {
        var id = await CreateAsync("Corrective"); await RunToInProgressAsync(id);
        var catalog = await SeedCatalogAsync();
        await SeedRateAsync(Executor.EmployeeId!.Value);
        var userId = await UserForAsync(Executor);
        var page = Page(Executor);

        await page.AddLaborEntry(id, Executor.EmployeeId!.Value, null, DateTime.Today, 4, 1, "weld", null);
        await page.AddSpareUsage(id, catalog.MaterialId, 2, 10, null);

        Assert.Single(Ctx.Set<WorkOrderLabor>().Where(l => l.WorkOrderId == id));
        var labor = Ctx.Set<WorkOrderLabor>().Single(l => l.WorkOrderId == id);
        Assert.Equal(100, labor.Rate); Assert.Equal(150, labor.OvertimeRate); Assert.Equal(4 * 100 + 1 * 150, labor.LaborCost);   // Snapshot نرخ
        Assert.Single(Ctx.Set<MaintenanceSpareUsage>().Where(s => s.WorkOrderId == id));

        var logs = await Ctx.Set<WorkOrderChangeLog>().AsNoTracking().Where(l => l.WorkOrderId == id && l.Outcome == "Allowed" && l.Section != "ResponsibleDiscipline" && l.Section != "ExecutorAssignment").ToListAsync();   // without the planning of the arrangement
        Assert.Equal(2, logs.Count);
        var l1 = logs.Single(l => l.Section == "Labor");
        Assert.Equal("Add", l1.Action); Assert.Equal(userId, l1.ChangedByUserId); Assert.Equal(Executor.EmployeeId, l1.ChangedByEmployeeId);
        Assert.Equal("InProgress", l1.WorkOrderStatus); Assert.Equal("In Execution", l1.WorkflowStage);
        Assert.Contains("RegularHours=4", l1.AfterValue); Assert.Contains("OvertimeHours=1", l1.AfterValue);
        Assert.True(l1.ChangedDate > DateTime.Now.AddMinutes(-5));
        Assert.Contains("MaterialItemId=" + catalog.MaterialId, logs.Single(l => l.Section == "SpareParts").AfterValue);
    }

    [Fact]
    public async Task Correction_before_final_approval_keeps_the_rate_snapshot_requires_a_reason_and_is_audited()
    {
        var id = await CreateAsync("Corrective"); await RunToInProgressAsync(id);
        var emp = Executor.EmployeeId!.Value;
        await SeedRateAsync(emp, 100, 150);
        var userId = await UserForAsync(DisciplineHead);
        var executor = Page(Executor);
        await executor.AddLaborEntry(id, emp, null, DateTime.Today, 2, 0, null, null);
        var originalRate = Ctx.Set<WorkOrderLabor>().Single().Rate;

        // نرخ بعداً تغییر می‌کند؛ رکورد قبلی نباید عوض شود
        foreach (var r in Ctx.Set<EmployeeLaborRate>().ToList()) r.IsActive = false;
        Ctx.Set<EmployeeLaborRate>().Add(new EmployeeLaborRate { EmployeeId = emp, RateType = "Normal", Rate = 999, EffectiveFrom = DateTime.Today.AddDays(-1), IsActive = true });
        await Ctx.SaveChangesAsync();

        await Do(id, "record-completion", Executor, null, Data()); await Do(id, "send-verification", Executor);     // → Verification (وضعیت Completed)
        var corrector = Page(DisciplineHead);

        // بدون دلیل → رد؛ با دلیل → ثبت
        await corrector.AddLaborEntry(id, emp, null, DateTime.Today, 1, 0, "missed hour", null);
        Assert.Single(Ctx.Set<WorkOrderLabor>());
        Assert.Contains("reason", corrector.Error!, StringComparison.OrdinalIgnoreCase);

        await corrector.AddLaborEntry(id, emp, null, DateTime.Today, 1, 0, "missed hour", "forgot to log the second shift");
        Assert.Equal(2, Ctx.Set<WorkOrderLabor>().Count());
        Assert.Equal(originalRate, Ctx.Set<WorkOrderLabor>().OrderBy(l => l.WorkOrderLaborId).First().Rate);          // رکورد قبلی دست‌نخورده
        Assert.Equal(999, Ctx.Set<WorkOrderLabor>().OrderBy(l => l.WorkOrderLaborId).Last().Rate);                    // نرخ جدید فقط برای ثبت جدید

        var log = await Ctx.Set<WorkOrderChangeLog>().AsNoTracking().SingleAsync(l => l.Outcome == "Allowed" && l.Section == "Labor" && l.Reason != null);
        Assert.Equal("forgot to log the second shift", log.Reason); Assert.Equal("Completed", log.WorkOrderStatus);
        Assert.Equal("Originating-Discipline Verification", log.WorkflowStage); Assert.Equal(userId, log.ChangedByUserId);
    }

    [Fact]
    public async Task Cost_totals_are_frozen_after_close_and_all_closed_attempts_are_rejected_without_changing_money()
    {
        var id = await CreateAsync("Corrective"); await RunToInProgressAsync(id);
        var emp = Executor.EmployeeId!.Value; await SeedRateAsync(emp);
        var catalog = await SeedCatalogAsync();
        var executor = Page(Executor);
        await executor.AddLaborEntry(id, emp, null, DateTime.Today, 3, 0, null, null);
        await executor.AddSpareUsage(id, catalog.MaterialId, 2, 25, null);
        await Do(id, "record-completion", Executor, null, Data()); await Do(id, "send-verification", Executor);
        await Do(id, "verify", Verifier); await Do(id, "close", Approver);
        Assert.Equal("Closed", (await Wo(id)).Status);

        decimal Labor() => Ctx.Set<WorkOrderLabor>().AsNoTracking().Where(l => l.WorkOrderId == id).Sum(l => l.LaborCost);
        decimal Spares() => Ctx.Set<MaintenanceSpareUsage>().AsNoTracking().Where(s => s.WorkOrderId == id).Sum(s => s.TotalCost ?? 0);
        var history = await Ctx.Set<MaintenanceHistory>().AsNoTracking().SingleAsync(m => m.WorkOrderId == id);
        Assert.Equal(300 + 50, Labor() + Spares());
        Assert.Equal(Labor() + Spares(), history.Cost);                                                   // MaintenanceHistory = مجموع نهایی منجمد
        var frozenLabor = Labor(); var frozenSpares = Spares(); var frozenStock = Ctx.Set<MaterialStock>().AsNoTracking().Sum(s => s.OnHandQuantity);

        // تلاش‌های متعدد روی WO بسته (کاربر مجاز و حتی دارای مجوز اصلاح)
        foreach (var who in new[] { DisciplineHead, Executor, Manager })
        {
            var page = Page(who);
            await page.AddLaborEntry(id, emp, null, DateTime.Today, 5, 5, "late", "please");
            await page.AddSpareUsage(id, catalog.MaterialId, 1, 99, "please");
            await page.AddRequiredSkill(id, catalog.SkillId, null, null);
            await page.AddRequiredMaterial(id, catalog.MaterialId, 1);
        }

        Assert.Equal(frozenLabor, Labor()); Assert.Equal(frozenSpares, Spares()); Assert.Equal(frozenStock, Ctx.Set<MaterialStock>().AsNoTracking().Sum(s => s.OnHandQuantity));
        Assert.Equal(history.Cost, (await Ctx.Set<MaintenanceHistory>().AsNoTracking().SingleAsync(m => m.WorkOrderId == id)).Cost);
        Assert.Empty(Ctx.Set<RequiredSkill>().Where(x => x.WorkOrderId == id));
        Assert.True(await Ctx.Set<WorkOrderChangeLog>().CountAsync(l => l.WorkOrderId == id && l.Outcome == "Denied" && l.IsSecurityEvent && l.WorkOrderStatus == "Closed") >= 8);   // Executor و DisciplineHead × ۴ عمل؛ Manager پیش از دروازه به‌خاطر نبود WorkOrder.Edit Forbid می‌شود
    }

    // SCRUM-554: an unknown or inactive material id is a message, not a foreign-key 500
    [Fact]
    public async Task Adding_an_unknown_or_inactive_material_gives_a_message_and_adds_nothing()
    {
        var id = await CreateAsync();
        var catalog = await SeedCatalogAsync();
        var inactive = new MaterialItem { MaterialCode = "MM-OFF-" + (++_seed), Description = "Old seal", IsStockItem = true, IsActive = false };
        Ctx.Set<MaterialItem>().Add(inactive);
        await Ctx.SaveChangesAsync();
        var page = Page(DisciplineHead);

        foreach (var bad in new[] { 999_999, inactive.MaterialItemId })
        {
            Assert.False(await page.AddRequiredMaterial(id, bad, 1));
            Assert.Equal("The material item was not found or is inactive.", page.Error);      // the service answers in the request language (a definition shows it as is)
        }
        Assert.Empty(Ctx.Set<WorkOrderMaterial>().Where(x => x.WorkOrderId == id));

        await page.AddRequiredMaterial(id, catalog.MaterialId, 1);   // a real item is still added
        Assert.Single(Ctx.Set<WorkOrderMaterial>().Where(x => x.WorkOrderId == id));
    }

    [Fact]
    public async Task Labor_and_spare_on_a_created_work_order_fail_with_a_specific_message()
    {
        var id = await CreateAsync();
        var catalog = await SeedCatalogAsync();
        var page = Page(DisciplineHead);

        await page.AddLaborEntry(id, Executor.EmployeeId!.Value, null, DateTime.Today, 2, 0, null, null);
        Assert.Contains("during the execution", page.Error);
        await page.AddSpareUsage(id, catalog.MaterialId, 1, 5, null);
        Assert.Contains("during the execution", page.Error);
        Assert.Empty(Ctx.Set<WorkOrderLabor>()); Assert.Empty(Ctx.Set<MaintenanceSpareUsage>()); Assert.Empty(Ctx.Set<InventoryTransaction>());
        Assert.Equal(100, Ctx.Set<MaterialStock>().Single().OnHandQuantity);
    }

    [Fact]
    public async Task Removing_a_record_of_another_work_order_is_not_possible_by_changing_the_work_order_id_in_the_form()
    {
        var a = await CreateAsync(); var b = await CreateAsync();
        var catalog = await SeedCatalogAsync();
        Ctx.Set<RequiredSkill>().Add(new RequiredSkill { WorkOrderId = b, SkillId = catalog.SkillId, CreatedDate = DateTime.Now });
        Ctx.Set<WorkOrderMaterial>().Add(new WorkOrderMaterial { WorkOrderId = b, MaterialItemId = catalog.MaterialId, RequiredQuantity = 1 });
        await Ctx.SaveChangesAsync();
        var page = Page(DisciplineHead);

        await page.RemoveRequiredSkill(Ctx.Set<RequiredSkill>().Single().RequiredSkillId, a);                   // رکورد WO دیگر، با workOrderId خودِ من
        await page.RemoveRequiredMaterial(Ctx.Set<WorkOrderMaterial>().Single().WorkOrderMaterialId, a);

        Assert.Single(Ctx.Set<RequiredSkill>()); Assert.Single(Ctx.Set<WorkOrderMaterial>());
    }

    [Fact]
    public async Task Removing_required_skill_and_material_is_audited_with_before_values_when_allowed()
    {
        var id = await CreateAsync(); var catalog = await SeedCatalogAsync();
        Ctx.Set<RequiredSkill>().Add(new RequiredSkill { WorkOrderId = id, SkillId = catalog.SkillId, MinimumProficiencyLevel = "Basic", PlannedHours = 3, CreatedDate = DateTime.Now });
        Ctx.Set<WorkOrderMaterial>().Add(new WorkOrderMaterial { WorkOrderId = id, MaterialItemId = catalog.MaterialId, RequiredQuantity = 4 });
        await Ctx.SaveChangesAsync();
        var page = Page(DisciplineHead);

        await page.RemoveRequiredSkill(Ctx.Set<RequiredSkill>().Single().RequiredSkillId, id);
        await page.RemoveRequiredMaterial(Ctx.Set<WorkOrderMaterial>().Single().WorkOrderMaterialId, id);

        Assert.Empty(Ctx.Set<RequiredSkill>()); Assert.Empty(Ctx.Set<WorkOrderMaterial>());
        var logs = await Ctx.Set<WorkOrderChangeLog>().AsNoTracking().Where(l => l.Action == "Remove" && l.Outcome == "Allowed").ToListAsync();
        Assert.Contains(logs, l => l.Section == "RequiredSkills" && l.BeforeValue!.Contains("Level=Basic") && l.BeforeValue.Contains("PlannedHours=3"));
        Assert.Contains(logs, l => l.Section == "RequiredMaterials" && l.BeforeValue!.Contains("RequiredQuantity=4"));
    }

    // ---- Reopen (H28) ------------------------------------------------------------------------------------------------
    [Fact]
    public async Task Reopen_requires_permission_and_reason_returns_to_verification_and_is_audited_everywhere()
    {
        var id = await CreateAsync("Corrective"); await RunToVerificationAsync(id); await Do(id, "verify", Verifier); await Do(id, "close", Approver);
        Assert.Equal("Closed", (await Wo(id)).Status);

        // without the right: refused, and a security event
        var noPerm = await StepAsync(id, "reopen", Executor, "need to fix");
        Assert.False(noPerm.Success); Assert.Contains("WorkOrder.Reopen", noPerm.Error);
        Assert.Equal("Closed", (await Wo(id)).Status);
        Assert.Contains(await Ctx.Set<WorkOrderChangeLog>().AsNoTracking().ToListAsync(), l => l.WorkOrderId == id && l.Section == "WorkOrder" && l.Action == "Reopen" && l.Outcome == "Denied" && l.IsSecurityEvent);

        // with the right but without a reason (blanks are none): refused
        foreach (var blank in new string?[] { null, "", "   " })
        {
            var noReason = await StepAsync(id, "reopen", Manager, blank);
            Assert.False(noReason.Success); Assert.Contains("comment is required", noReason.Error);
        }
        Assert.Equal("Closed", (await Wo(id)).Status);

        var ok = await StepAsync(id, "reopen", Manager, "wrong spare part quantity");
        Assert.True(ok.Success, ok.Error);
        Assert.Equal(("Completed", "verification"), ((await Wo(id)).Status, StepOf(id)));
        Assert.Contains(Book.Of(OrderModel, id), e => e.Step == "reopen" && e.Employee == Manager.EmployeeId && e.Comment == "wrong spare part quantity");
        Assert.Contains(await Ctx.Set<WorkOrderStatusHistory>().AsNoTracking().Where(h => h.WorkOrderId == id).ToListAsync(),
            h => h.FromStatus == "Closed" && h.ToStatus == "Completed" && h.Reason == "Reopened: wrong spare part quantity");
        var log = await Ctx.Set<WorkOrderChangeLog>().AsNoTracking().SingleAsync(l => l.Section == "WorkOrder" && l.Outcome == "Allowed");
        Assert.Equal("Closed", log.BeforeValue); Assert.Contains("Completed", log.AfterValue); Assert.Equal("wrong spare part quantity", log.Reason);
        Assert.Equal(("Reopen", "Closed"), (log.Action, log.WorkOrderStatus)); Assert.Contains(" @ ", log.AfterValue);   // SCRUM-1385: its own word, the status it left and the stage it went to
        Assert.Equal(Manager.EmployeeId, log.ChangedByEmployeeId);

        // not again before it is closed again
        Assert.False((await StepAsync(id, "reopen", Manager, "again")).Success);

        // and the flow goes on to the end; the maintenance history keeps its one row
        await Do(id, "verify", Verifier); await Do(id, "close", Approver);
        Assert.Equal("Closed", (await Wo(id)).Status);
        Assert.Equal(1, await Ctx.Set<MaintenanceHistory>().CountAsync(m => m.WorkOrderId == id));
    }

    [Fact]
    public async Task Only_closed_work_orders_can_be_reopened()
    {
        var id = await CreateAsync(); await RunToInProgressAsync(id);
        var r = await StepAsync(id, "reopen", Manager, "why not");
        Assert.False(r.Success); Assert.Contains("Only a closed work order", r.Error);
        Assert.Equal(("InProgress", "execution"), ((await Wo(id)).Status, StepOf(id)));
    }

    private async Task<List<Dictionary<string, object?>>> RowsAsync(string source, int id, WorkOrderActor who)
    {
        var payload = ShippedDefinitions.Payload("data-source", source);
        Assert.Equal("record", (string?)payload["provider"]);
        var services = new ServiceCollection().AddSingleton(Ctx).AddSingleton(Book).AddSingleton<IDefinitionAccess>(new PermissionDefinitionAccess(new PermissionService(Ctx, AccessControl))).BuildServiceProvider();
        return await InMemoryRecordSteps.GatedRowsAsync(services, Ctx, payload["parameters"]!.AsObject(), new Dictionary<string, string?> { ["workOrderId"] = id.ToString() }, who.Roles.ToList());
    }

    [Fact]
    public async Task The_page_tables_of_the_skills_the_tasks_and_the_spare_parts_show_a_control_only_where_the_phase_and_the_permission_allow_it()
    {
        var catalog = await SeedCatalogAsync();
        var created = await CreateAsync();
        var exec = await CreateAsync("Corrective"); await RunToInProgressAsync(exec);
        foreach (var id in new[] { created, exec })
        {
            Ctx.Set<RequiredSkill>().Add(new RequiredSkill { WorkOrderId = id, SkillId = catalog.SkillId, MinimumProficiencyLevel = "Basic", PlannedHours = 2 });
            Ctx.Set<WorkOrderTask>().AddRange(new WorkOrderTask { WorkOrderId = id, TaskNumber = 2, Title = "Second", IsCompleted = true }, new WorkOrderTask { WorkOrderId = id, TaskNumber = 1, Title = "First" });
            Ctx.Set<MaintenanceSpareUsage>().AddRange(new MaintenanceSpareUsage { WorkOrderId = id, MaterialItemId = catalog.MaterialId, Quantity = 2, IsActive = true },
                new MaintenanceSpareUsage { WorkOrderId = id, MaterialItemId = catalog.MaterialId, Quantity = 3, ReturnedQuantity = 3, IsActive = true },
                new MaintenanceSpareUsage { WorkOrderId = id, MaterialItemId = catalog.MaterialId, Quantity = 9, IsActive = false });
        }
        await Ctx.SaveChangesAsync();

        // the skills: before the issue only, for a holder of WorkOrder.Edit
        var skill = Assert.Single(await RowsAsync("work-order-skills", created, DisciplineHead));
        Assert.Equal((object?)true, skill["canRemove"]); Assert.StartsWith("Welding", (string?)skill["skill"]); Assert.Equal("Basic", skill["minimumProficiencyLevel"]);
        Assert.Equal((object?)false, Assert.Single(await RowsAsync("work-order-skills", created, Creator))["canRemove"]);
        Assert.Equal((object?)false, Assert.Single(await RowsAsync("work-order-skills", exec, DisciplineHead))["canRemove"]);

        // the tasks: in execution only, in the order of their number
        string Line(Dictionary<string, object?> r) => $"{r["title"]} {r["canComplete"]} {r["canReopen"]}";
        Assert.Equal(["First True False", "Second False True"], (await RowsAsync("work-order-tasks", exec, Executor)).Select(Line));
        Assert.Equal(["First False False", "Second False False"], (await RowsAsync("work-order-tasks", exec, Creator)).Select(Line));
        Assert.Equal(["First False False", "Second False False"], (await RowsAsync("work-order-tasks", created, Executor)).Select(Line));

        // the spare parts: in execution, while something is left to return; a removed line is not listed
        var spares = (await RowsAsync("work-order-spares", exec, Executor)).OrderBy(r => Convert.ToDecimal(r["quantity"])).ToList();
        Assert.Equal(["True 0", "False 3"], spares.Select(r => $"{r["canReturn"]} {Convert.ToDecimal(r["returned"]):0}"));
        Assert.All(spares, r => Assert.EndsWith(" - Seal", (string?)r["material"]));
        Assert.All(await RowsAsync("work-order-spares", created, Executor), r => Assert.Equal((object?)false, r["canReturn"]));
    }
}
