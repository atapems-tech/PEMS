using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;
using PEMS.Tests.TestSupport;
using PEMS.WorkflowPlatform.Entities;

namespace PEMS.Tests.Cmms;

/// <summary>
/// SCRUM-1350: what the shipped actions of a work order do besides taking a step: the release gate, the completion with its failure data and history, the closing totals, the
/// reopening and the review by other disciplines; and the roles of the permission set work-order-access. The steps of the flow are in
/// <see cref="WorkOrderFlowTests"/>. The record steps run over the in-memory stand-in, so the row access of the engine is not part of these tests.
/// </summary>
public class WorkOrderActionsShippedTests : WorkOrderGovernanceTestBase
{
    // ==============================================================================================================
    //  the release: permit, isolation and gas test of the job plan
    // ==============================================================================================================

    /// <summary>A work order that waits for the issue, planned from a job plan with these needs.</summary>
    private async Task<int> WaitingAsync(bool permit, bool isolation)
    {
        var job = new JobPlan { JobPlanNumber = "JP-1", Title = "Overhaul", PermitRequired = permit, LOTORequired = isolation, IsActive = true };
        Ctx.JobPlans.Add(job);
        await Ctx.SaveChangesAsync();
        var plan = new MaintenancePlan { PlanNumber = "MP-1", Title = "PM", EquipmentId = EquipmentId, JobPlanId = job.JobPlanId, IsActive = true };
        Ctx.MaintenancePlans.Add(plan);
        await Ctx.SaveChangesAsync();
        var id = await CreateAsync();
        (await Ctx.WorkOrders.SingleAsync(w => w.WorkOrderId == id)).MaintenancePlanId = plan.MaintenancePlanId;
        await Ctx.SaveChangesAsync();
        await PlanAsync(id);
        Assert.True((await AssignExecutorAsync(id, null, Executor.EmployeeId, DisciplineHead)).Success);
        await Do(id, "request-issue", Planner);
        return id;
    }

    private async Task<Permit> PermitAsync(int order, string status = "Active", string type = "HotWork")
    {
        var permit = new Permit { PermitNumber = "PTW-" + Guid.NewGuid().ToString("N")[..6], PermitType = type, Title = "p", WorkOrderId = order, Status = status, RequestedByEmployeeId = Ops.EmployeeId!.Value, IsActive = true };
        Ctx.Permits.Add(permit);
        await Ctx.SaveChangesAsync();
        return permit;
    }

    private async Task<IsolationPoint> PointAsync(Permit permit, string status, bool active = true)
    {
        var point = new IsolationPoint { PermitId = permit.PermitId, EnergyType = "Electrical", Location = "MCC-1", Status = status, IsActive = active };
        Ctx.IsolationPoints.Add(point);
        await Ctx.SaveChangesAsync();
        return point;
    }

    [Fact]
    public async Task A_needed_permit_must_be_active_before_the_work_is_given_free()
    {
        var id = await WaitingAsync(permit: true, isolation: false);
        const string Needed = "no Active permit is linked";
        Assert.Contains(Needed, await Fail(id, "issue", Ops));
        var permit = await PermitAsync(id, "Draft");
        Assert.Contains(Needed, await Fail(id, "issue", Ops));
        Assert.Equal(("Assigned", "operations-issue"), ((await Wo(id)).Status, StepOf(id)));

        permit.Status = "Active";
        await Ctx.SaveChangesAsync();
        await Do(id, "issue", Ops);
        Assert.Equal("released", StepOf(id));
    }

    [Fact]
    public async Task Every_isolation_point_in_force_must_be_verified()
    {
        var id = await WaitingAsync(permit: false, isolation: true);
        Assert.Contains("no permit is linked", await Fail(id, "issue", Ops));
        var permit = await PermitAsync(id, type: "ColdWork");
        Assert.Contains("no Isolation Point on the linked permit has been Verified", await Fail(id, "issue", Ops));
        await PointAsync(permit, "Verified");
        var second = await PointAsync(permit, "Isolated");
        Assert.Contains("not all Isolation Points are Verified (1/2)", await Fail(id, "issue", Ops));

        // a cancelled point and one no longer in use do not count
        second.Status = "Cancelled";
        await PointAsync(permit, "Requested", active: false);
        await Do(id, "issue", Ops);
    }

    [Fact]
    public async Task A_permit_type_that_asks_for_a_gas_test_needs_one_that_passed_and_is_valid()
    {
        var id = await WaitingAsync(permit: true, isolation: false);
        var permit = await PermitAsync(id);
        var rule = new PermitExecutionRequirement { PermitType = "HotWork", RequireValidGasTest = true, IsActive = true };
        Ctx.PermitExecutionRequirements.Add(rule);
        await Ctx.SaveChangesAsync();
        const string Needed = "A valid (Passed, not expired) Gas Test is required";
        Assert.Contains(Needed, await Fail(id, "issue", Ops));

        var test = new GasTest { PermitId = permit.PermitId, Location = "Near the pump", TestedAt = DateTime.Now, TesterEmployeeId = Ops.EmployeeId!.Value, Status = "Failed", ValidUntil = DateTime.Now.AddHours(4), IsActive = true };
        Ctx.GasTests.Add(test);
        await Ctx.SaveChangesAsync();
        Assert.Contains(Needed, await Fail(id, "issue", Ops));
        test.Status = "Passed"; test.ValidUntil = DateTime.Now.AddHours(-1);
        await Ctx.SaveChangesAsync();
        Assert.Contains(Needed, await Fail(id, "issue", Ops));
        test.ValidUntil = DateTime.Now.AddHours(4);
        await Ctx.SaveChangesAsync();
        await Do(id, "issue", Ops);
    }

    [Fact]
    public async Task Work_without_a_need_of_its_job_plan_is_given_free_at_once()
        => await Do(await WaitingAsync(permit: false, isolation: false), "issue", Ops);

    [Fact]
    public async Task The_older_start_passes_the_same_gate()
    {
        var job = new JobPlan { JobPlanNumber = "JP-2", Title = "Overhaul", PermitRequired = true, IsActive = true };
        Ctx.JobPlans.Add(job);
        await Ctx.SaveChangesAsync();
        var plan = new MaintenancePlan { PlanNumber = "MP-2", Title = "PM", EquipmentId = EquipmentId, JobPlanId = job.JobPlanId, IsActive = true };
        Ctx.MaintenancePlans.Add(plan);
        await Ctx.SaveChangesAsync();
        var order = new WorkOrder { EquipmentId = EquipmentId, WorkOrderNumber = "WO-OLD-1", WorkOrderType = "Preventive", Priority = "Medium", Status = "Open", MaintenancePlanId = plan.MaintenancePlanId, IsActive = true };
        Ctx.WorkOrders.Add(order);
        await Ctx.SaveChangesAsync();
        var id = order.WorkOrderId;

        await Do(id, "legacy-assign", Executor);                       // the assignment is not held by the gate
        Assert.Contains("Cannot release:\n• Permit is required", await Fail(id, "legacy-start", Executor));   // SCRUM-1383: each reason on its own line
        Assert.Equal("Permission WorkOrder.Edit is required.", await Fail(id, "legacy-start", Ops));              // without the right only that is told
        Assert.Equal("Assigned", (await Wo(id)).Status);
        await PermitAsync(id);
        await Do(id, "legacy-start", Executor);
        Assert.Equal("InProgress", (await Wo(id)).Status);
    }

    /// <summary>A step with a form of its own is not taken through another one, so its checks are never passed by.</summary>
    [Fact]
    public async Task The_steps_with_checks_are_taken_by_their_own_form_only()
    {
        var id = await WaitingAsync(permit: true, isolation: false);
        (string, string?)[] Asking(string step) => [("id", id.ToString()), ("actionType", step), ("comment", "x")];
        foreach (var step in new[] { "issue", "legacy-start", "legacy-resume", "record-completion", "legacy-complete", "reopen", "legacy-reopen" })
            Assert.Contains("has its own form", (await ShippedAsync(SystemAdminActor, "work-order-workflow-action", Asking(step))).Error);
        Assert.Contains("releases or starts the work only", (await ShippedAsync(SystemAdminActor, "work-order-release", Asking("record-completion"))).Error);
        Assert.Contains("records the completion only", (await ShippedAsync(SystemAdminActor, "work-order-complete", Asking("issue"))).Error);
        Assert.Equal("operations-issue", StepOf(id));
    }

    // ==============================================================================================================
    //  the completion: failure data (ISO 14224), history and totals
    // ==============================================================================================================

    private async Task<int> InExecutionAsync(string type)
    {
        var id = await CreateAsync(type);
        await RunToInProgressAsync(id);
        return id;
    }

    [Theory]
    [InlineData("Corrective")]
    [InlineData("Emergency")]
    public async Task Repair_work_asks_for_a_failure_mode_and_keeps_the_failure(string type)
    {
        var id = await InExecutionAsync(type);
        foreach (var none in new[] { null, "  " }) Assert.Contains("failure mode (ISO 14224) is required", await Fail(id, "record-completion", Executor, Data(none)));
        Assert.Equal("InProgress", (await Wo(id)).Status);

        await Do(id, "record-completion", Executor, null, [.. Data(), ("failureEffect", "pump stopped"), ("correctiveAction", "seal changed")]);
        var order = await Wo(id);
        Assert.Equal(("Leakage", "Wear", "seal", (decimal?)2, "pump stopped"), (order.FailureModeCode, order.FailureCauseCode, order.RootCause, order.DowntimeHours, order.FailureEffect));
        var failure = await Ctx.FailureRecords.AsNoTracking().SingleAsync(f => f.WorkOrderId == id);
        Assert.Equal((EquipmentId, "Leakage", "Wear", "pump stopped", "seal", "seal changed", (decimal?)2),
            (failure.EquipmentId, failure.FailureMode, failure.FailureCause, failure.FailureEffect, failure.RootCause, failure.CorrectiveAction, failure.DowntimeHours));

        // a second completion after a return changes the one failure record
        await Do(id, "return-execution", Executor);
        await Do(id, "record-completion", Executor, null, Data("Vibration"));
        Assert.Equal("Vibration", (await Ctx.FailureRecords.AsNoTracking().SingleAsync(f => f.WorkOrderId == id)).FailureMode);
    }

    [Theory]
    [InlineData("Preventive")]
    [InlineData("Predictive")]
    public async Task Planned_work_is_completed_without_failure_data(string type)
    {
        var id = await InExecutionAsync(type);
        await Do(id, "record-completion", Executor, null, Data());
        Assert.Null((await Wo(id)).FailureModeCode);                   // posted all the same: it is not kept for planned work
        Assert.Empty(Ctx.FailureRecords);
        Assert.Equal(1, await Ctx.MaintenanceHistories.CountAsync(h => h.WorkOrderId == id));
    }

    [Fact]
    public async Task The_failure_mode_and_cause_come_from_the_catalogue_once_there_is_one()
    {
        var id = await InExecutionAsync("Corrective");
        Ctx.FailureModes.AddRange(new FailureMode { Code = "ELP", Name = "External leakage", IsActive = true }, new FailureMode { Code = "OLD", Name = "Old mode", IsActive = false });
        Ctx.FailureCauses.Add(new FailureCause { Code = "WEAR", Name = "Wear and tear", IsActive = true });
        await Ctx.SaveChangesAsync();

        Assert.Contains("Failure mode 'Nonsense' is not in the ISO 14224 catalog", await Fail(id, "record-completion", Executor, Data("Nonsense", null)));
        Assert.Contains("Failure mode 'OLD' is not in the ISO 14224 catalog", await Fail(id, "record-completion", Executor, Data("OLD", null)));
        Assert.Contains("Failure cause 'Nonsense' is not in the ISO 14224 catalog", await Fail(id, "record-completion", Executor, Data("ELP", "Nonsense")));
        await Do(id, "record-completion", Executor, null, Data("External leakage", "WEAR"));   // by its name or its code: the code is kept
        var order = await Wo(id);
        Assert.Equal(("ELP", "WEAR"), (order.FailureModeCode, order.FailureCauseCode));
        Assert.Equal(((int?)(await Ctx.FailureModes.SingleAsync(m => m.Code == "ELP")).FailureModeId, (int?)(await Ctx.FailureCauses.SingleAsync()).FailureCauseId), (order.FailureModeId, order.FailureCauseId));
    }

    [Fact]
    public async Task The_history_holds_the_hours_and_the_cost_at_completion_and_again_at_the_close()
    {
        var id = await InExecutionAsync("Corrective");
        var item = new MaterialItem { MaterialCode = "SEAL-1", Description = "Mechanical seal", IsActive = true };
        Ctx.MaterialItems.Add(item);
        await Ctx.SaveChangesAsync();
        void Labour(decimal hours, decimal overtime, decimal cost, bool active = true)
            => Ctx.WorkOrderLabors.Add(new WorkOrderLabor { WorkOrderId = id, EmployeeId = Executor.EmployeeId!.Value, WorkDate = DateTime.Today, RegularHours = hours, OvertimeHours = overtime, LaborCost = cost, IsActive = active });
        Labour(4, 1, 550); Labour(9, 0, 900, active: false);
        Ctx.MaintenanceSpareUsages.Add(new MaintenanceSpareUsage { WorkOrderId = id, MaterialItemId = item.MaterialItemId, Quantity = 2, TotalCost = 100.254m, IsActive = true });
        Ctx.MaintenanceSpareUsages.Add(new MaintenanceSpareUsage { WorkOrderId = id, MaterialItemId = item.MaterialItemId, Quantity = 1, TotalCost = null, IsActive = true });
        await Ctx.SaveChangesAsync();

        await Do(id, "record-completion", Executor, null, [.. Data(), ("contractorName", "Seal Co"), ("contractorCost", "50.5")]);
        var order = await Wo(id);
        Assert.Equal(("Seal Co", (decimal?)50.5m), (order.ContractorName, order.ContractorCost));
        var history = await Ctx.MaintenanceHistories.AsNoTracking().SingleAsync(h => h.WorkOrderId == id);
        var person = await Ctx.Employees.SingleAsync(e => e.EmployeeId == Executor.EmployeeId);
        Assert.Equal((EquipmentId, person.FirstName + " " + person.LastName, "t", (decimal?)5), (history.EquipmentId, history.Technician, history.ActionTaken, history.DurationHours));
        Assert.Equal(700.75m, history.Cost);                           // 550 + 100.254 + 50.5, to two places

        // a correction before the final approval is in the totals of the closed order, in the same row
        Labour(2, 0, 200);
        await Ctx.SaveChangesAsync();
        await Do(id, "send-verification", Executor);
        await Do(id, "verify", Verifier);
        await Do(id, "close", Approver);
        var closed = await Ctx.MaintenanceHistories.AsNoTracking().SingleAsync(h => h.WorkOrderId == id);
        Assert.Equal((history.MaintenanceHistoryId, (decimal?)7, history.Cost + 200), (closed.MaintenanceHistoryId, closed.DurationHours, closed.Cost));
    }

    [Fact]
    public async Task A_team_stands_in_the_history_when_no_person_was_assigned()
    {
        var id = await CreateAsync();
        await PlanAsync(id);
        Assert.True((await AssignExecutorAsync(id, AddTeam(Mech, "Pump crew"), null, DisciplineHead)).Success);
        await Do(id, "request-issue", Planner);
        await Do(id, "issue", Ops);
        await Do(id, "start", Executor);
        await Do(id, "record-completion", Executor, null, Data(null, null));
        var history = await Ctx.MaintenanceHistories.AsNoTracking().SingleAsync(h => h.WorkOrderId == id);
        Assert.Equal(("Pump crew", (decimal?)null, (decimal?)0), (history.Technician, history.DurationHours, history.Cost));
    }

    // ==============================================================================================================
    //  the reopening
    // ==============================================================================================================

    /// <summary>The reopened order is verified and approved again; the rest of the reopening (right, reason, log) is in WorkOrderPhaseAccessShippedTests.</summary>
    [Fact]
    public async Task A_closed_order_is_reopened_for_a_new_verification()
    {
        var id = await CreateAsync();
        await RunToClosedAsync(id);
        Assert.Contains("reopens the work order only",
            (await ShippedAsync(Manager, "work-order-reopen", ("id", id.ToString()), ("actionType", "close"), ("comment", "x"))).Error);
        await Do(id, "reopen", Manager, "wrong hours");
        Assert.Equal(("Completed", "verification"), ((await Wo(id)).Status, StepOf(id)));
        await Do(id, "verify", Verifier);
        await Do(id, "close", Approver);
        Assert.Equal(1, await Ctx.MaintenanceHistories.CountAsync(h => h.WorkOrderId == id));
    }

    // ==============================================================================================================
    //  the review by other disciplines
    // ==============================================================================================================

    private Task<(bool Success, string? Error)> AskAsync(int id, WorkOrderActor who, params int[] disciplines)
        => ShippedAsync(who, "work-order-request-review", ("workOrderId", id.ToString()), ("disciplineIds", string.Join(",", disciplines)));

    private Task<(bool Success, string? Error)> AnswerAsync(int id, WorkOrderActor who, string decision, string? findings = null)
        => ShippedAsync(who, "work-order-respond-discipline-review", ("workOrderId", id.ToString()), ("decision", decision), ("findings", findings), ("failureModeCode", "ELP"), ("failureCauseCode", null));

    private Task<List<WorkflowInstance>> ReviewsAsync(int id)
        => Ctx.WorkflowInstances.AsNoTracking().Where(i => i.BusinessObjectType == "WorkOrderMultiDisciplineReview" && i.BusinessObjectId == id).OrderBy(i => i.WorkflowInstanceId).ToListAsync();

    [Fact]
    public async Task The_completion_waits_until_every_asked_discipline_has_answered()
    {
        var id = await InExecutionAsync("Preventive");
        var instrument = Actor(DeptMaint, Instr, "MNT.Expert");
        Assert.Contains("at least one discipline", (await AskAsync(id, DisciplineHead)).Error);
        Assert.False((await AskAsync(id, Planner, Elec)).Success);      // without the right to edit
        Assert.Empty(Ctx.WorkOrderDisciplineReferrals);

        var (asked, error) = await AskAsync(id, DisciplineHead, Elec, Instr);
        Assert.True(asked, error);
        Assert.Equal(new[] { Elec, Instr }.Order(), (await Ctx.WorkOrderDisciplineReferrals.AsNoTracking().Where(r => r.WorkOrderId == id).Select(r => r.DisciplineId).ToListAsync()).Order());
        Assert.Contains("already has an active", (await AskAsync(id, DisciplineHead, Civil)).Error);
        const string Open = "An open multi-discipline review exists";
        Assert.Contains(Open, await Fail(id, "record-completion", Executor, Data()));

        // who answers, and with what
        Assert.Contains("was not asked", (await AnswerAsync(id, Executor, "Approve")).Error);
        Assert.Contains("decision is not valid", (await AnswerAsync(id, ElecExecutor, "Maybe")).Error);
        Assert.False((await AnswerAsync(id, ElecExecutor, "Reject")).Success);   // a refusal asks for the findings
        Assert.Empty(Ctx.WorkOrderDisciplineFindings);

        var (first, firstError) = await AnswerAsync(id, ElecExecutor, "Comment", "check the cable");
        Assert.True(first, firstError);
        Assert.False((await AnswerAsync(id, ElecExecutor, "Approve")).Success);  // one answer for each discipline
        Assert.Contains(Open, await Fail(id, "record-completion", Executor, Data()));
        var (second, secondError) = await AnswerAsync(id, instrument, "Approve");
        Assert.True(second, secondError);
        var finding = await Ctx.WorkOrderDisciplineFindings.AsNoTracking().SingleAsync(f => f.DisciplineId == Elec);
        Assert.Equal((id, "Comment", "check the cable", "ELP", ElecExecutor.EmployeeId), (finding.WorkOrderId, finding.Decision, finding.Findings, finding.FailureModeCode, finding.RespondedById));
        Assert.Equal("Completed", Assert.Single(await ReviewsAsync(id)).Status);
        Assert.Contains("no active", (await AnswerAsync(id, ElecExecutor, "Approve")).Error);

        await Do(id, "record-completion", Executor, null, Data());
        Assert.Equal("Completed", (await Wo(id)).Status);
    }

    [Fact]
    public async Task A_new_review_starts_from_nothing()
    {
        var id = await InExecutionAsync("Preventive");
        Assert.True((await AskAsync(id, DisciplineHead, Elec)).Success);
        var (answered, error) = await AnswerAsync(id, ElecExecutor, "Reject", "not safe");
        Assert.True(answered, error);
        Assert.Equal("Rejected", Assert.Single(await ReviewsAsync(id)).Status);

        Assert.True((await AskAsync(id, DisciplineHead, Civil)).Success);        // an answered review, a refusal too, lets the next one begin
        Assert.Empty(Ctx.WorkOrderDisciplineFindings);
        Assert.Equal(Civil, (await Ctx.WorkOrderDisciplineReferrals.AsNoTracking().SingleAsync()).DisciplineId);
        Assert.Equal(new[] { "Rejected", "Running" }, (await ReviewsAsync(id)).Select(r => r.Status));
    }

    [Fact]
    public async Task A_cancelled_order_cancels_its_open_review()
    {
        var id = await InExecutionAsync("Preventive");
        Assert.True((await AskAsync(id, DisciplineHead, Elec)).Success);
        await Do(id, "cancel-work", Manager, "not needed");
        var review = Assert.Single(await ReviewsAsync(id));
        Assert.Equal("Cancelled", review.Status);
        Assert.Contains(await Ctx.WorkflowHistories.AsNoTracking().Where(h => h.WorkflowInstanceId == review.WorkflowInstanceId).ToListAsync(), h => h.ActionType == "Cancel");
    }

    // ==============================================================================================================
    //  the rights
    // ==============================================================================================================

    /// <summary>The permission set, applied to a database, gives each role exactly these rights on work orders.</summary>
    [Fact]
    public async Task Each_role_has_the_rights_of_the_role_table()
    {
        string[] viewers = ["MNT.Manager", "MNT.PlanningHead", "MNT.PlanningExpert", "MNT.DisciplineHead", "MNT.SeniorExpert", "MNT.Expert", "OPS.IssueAuthority",
            "DisciplineEngineer", "EngineeringSupervisor", "EngineeringManager", "MaintenanceEngineer", "Viewer"];
        var table = new Dictionary<string, string[]>
        {
            ["View"] = viewers,
            ["Create"] = ["MNT.PlanningHead", "MNT.PlanningExpert", "MNT.DisciplineHead"],
            ["Edit"] = ["MNT.DisciplineHead", "MNT.SeniorExpert", "MNT.Expert", "MaintenanceEngineer"],
            ["Delete"] = [],
            ["Approve"] = ["MNT.Manager"],
            ["Plan"] = ["MNT.PlanningHead", "MNT.PlanningExpert"],
            ["Prepare"] = ["MNT.PlanningHead", "MNT.PlanningExpert"],
            ["Assign"] = ["MNT.DisciplineHead"],
            ["Issue"] = ["OPS.IssueAuthority"],
            ["Start"] = ["MNT.DisciplineHead", "MNT.SeniorExpert", "MNT.Expert"],
            ["Execute"] = ["MNT.DisciplineHead", "MNT.SeniorExpert", "MNT.Expert"],
            ["Hold"] = ["MNT.DisciplineHead"],
            ["Verify"] = ["MNT.DisciplineHead", "MNT.SeniorExpert", "OPS.IssueAuthority", "DisciplineEngineer"],
            ["FinalApprove"] = ["MNT.Manager", "MNT.DisciplineHead", "OPS.IssueAuthority", "EngineeringSupervisor", "EngineeringManager"],
            ["Reject"] = ["MNT.Manager", "MNT.PlanningHead"],
            ["CancelPreIssue"] = ["MNT.Manager", "MNT.PlanningHead"],
            ["CancelExecution"] = ["MNT.Manager"],
            ["Reopen"] = ["MNT.Manager"],
            ["CorrectActuals"] = ["MNT.DisciplineHead"],
        };
        foreach (var (right, roles) in table)
        {
            var having = new List<string>();
            foreach (var role in viewers)
                if ((await AccessControl.AuthorizeForRolesAsync([role], "WorkOrder", right)).Allowed) having.Add(role);
            Assert.True(roles.Order().SequenceEqual(having.Order()), $"{right}: {string.Join(", ", having)}");
        }
        // every right a step, a part or an action of the work order asks for is a permission the set creates
        var known = await Ctx.Permissions.Select(p => p.Name).ToListAsync();
        Assert.All(table.Keys, right => Assert.Contains("WorkOrder." + right, known));
        var asked = ((System.Text.Json.Nodes.JsonObject)ShippedDefinitions.Payload("model", OrderModel)["gates"]!).Select(gate => (string)gate.Value!["permission"]!);
        Assert.All(asked.Where(p => p.StartsWith("WorkOrder.", StringComparison.Ordinal)), p => Assert.Contains(p, known));
    }
}
