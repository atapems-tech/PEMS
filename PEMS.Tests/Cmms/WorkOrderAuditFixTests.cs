using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Common;
using PEMS.Domain.Entities;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Controllers;
using PEMS.Web.Functions.Work;

namespace PEMS.Tests.Cmms;

/// <summary>CMMS audit B8, B11 and B15 on the shipped steps of the work order (in memory); B9 (the failure catalogue), B13 (the open review) and B14 (the reasons) are held by <see cref="WorkOrderActionsShippedTests"/> and <see cref="WorkOrderFlowTests"/>.</summary>
public class WorkOrderAuditFixTests : WorkOrderGovernanceTestBase
{
    // ---------------------------------------------------------------- B8
    [Fact]
    public async Task B8_labor_without_an_effective_rate_is_refused_instead_of_silently_costing_zero()
    {
        var id = await CreateAsync(); await RunToInProgressAsync(id);
        var emp = Executor.EmployeeId;

        Assert.Contains("No normal hourly rate is defined for employee " + emp, (await LaborAsync(id, Executor, emp, 4)).Error);
        await RateAsync(emp, 100);
        Assert.Contains("No overtime hourly rate is defined for employee " + emp, (await LaborAsync(id, Executor, emp, 4, 2)).Error);
        Assert.Empty(Ctx.WorkOrderLabors);

        var (ok, error) = await LaborAsync(id, Executor, emp, 4);                                    // normal hours only: the normal rate is enough
        Assert.True(ok, error);
        var row = await Ctx.WorkOrderLabors.AsNoTracking().SingleAsync();
        Assert.Equal((100m, 400m), (row.Rate, row.LaborCost));                                       // the rate is kept as it was
    }

    // ---------------------------------------------------------------- B11
    [Fact]
    public async Task B11_assign_executor_posts_always_end_in_a_toast_for_every_input_combination()
    {
        var id = await CreateAsync(); await PlanAsync(id);
        var teamId = AddTeam(Mech);
        var ctl = new WorkOrderController(Ctx, new FakeCurrentUserService { Roles = DisciplineHead.Roles.ToList() }, new PermissionService(Ctx, AccessControl),
            null!, null!, PhaseAccess).WithTempData();

        foreach (var (team, emp) in new (int?, int?)[] { (null, null), (teamId, null), (null, Executor.EmployeeId), (teamId, Executor.EmployeeId), (999999, null), (null, 999999) })
        {
            ctl.TempData.Clear();
            var result = await RunSectionActionAsync(ctl, DisciplineHead, "work-order-assign-executor", ("id", id.ToString()), ("teamId", team?.ToString()), ("employeeId", emp?.ToString()));
            Assert.IsType<RedirectToActionResult>(result);                                         // هرگز استثنا/صفحه‌ی خطا
            Assert.True(ctl.TempData.ContainsKey("Message") || ctl.TempData.ContainsKey("Error"), $"no toast for team={team} emp={emp}");
        }
    }

    // ---------------------------------------------------------------- B15 (single rule source)
    [Fact]
    public void B15_the_actions_and_the_statuses_that_need_a_reason()
    {
        foreach (var a in new[] { "Reject", "Cancel", "Hold", "Return" }) Assert.True(WorkflowActionRules.ActionRequiresReason(a));
        foreach (var a in new[] { "Approve", "Complete", "Resume", "Start" }) Assert.False(WorkflowActionRules.ActionRequiresReason(a));
        foreach (var s in new[] { "Rejected", "Cancelled", "OnHold" }) Assert.NotNull(WorkflowActionRules.ValidateStatus(s, " "));
        Assert.Null(WorkflowActionRules.ValidateStatus("Completed", null));
    }
}
