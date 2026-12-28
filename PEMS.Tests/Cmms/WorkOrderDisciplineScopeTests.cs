using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Cmms;

/// <summary>
/// The discipline of a work order holds for the team as well as for the person who gets it (Phase 6D), and for the actual hours: who records them, whose they are, for which team and when (governance
/// remediation F3). SCRUM-1350: both are the shipped steps of the page, work-order-assign-executor and work-order-add-labor.
/// </summary>
public class WorkOrderDisciplineScopeTests : WorkOrderGovernanceTestBase
{
    [Fact]
    public async Task AssignExecutorAsync_rejects_team_from_a_different_discipline_than_ResponsibleDisciplineId()
    {
        var id = await CreateAsync();
        await Do(id, "submit-planning", Creator);
        var (planned, planErr) = await SetPlanningAsync(id, Mech, Planner);
        Assert.True(planned, planErr);
        await Do(id, "complete-planning", Planner);

        var elecTeamId = AddTeam(Elec, "ElecCrew");
        var (ok, err) = await AssignExecutorAsync(id, elecTeamId, null, DisciplineHead);
        Assert.False(ok);
        Assert.False(string.IsNullOrEmpty(err));

        var wo = await Wo(id);
        Assert.Null(wo.AssignedTeamId);
    }

    [Fact]
    public async Task AssignExecutorAsync_accepts_team_from_the_same_discipline_as_ResponsibleDisciplineId()
    {
        var id = await CreateAsync();
        await Do(id, "submit-planning", Creator);
        var (planned, planErr) = await SetPlanningAsync(id, Mech, Planner);
        Assert.True(planned, planErr);
        await Do(id, "complete-planning", Planner);

        var mechTeamId = AddTeam(Mech, "MechCrew");
        var (ok, err) = await AssignExecutorAsync(id, mechTeamId, null, DisciplineHead);
        Assert.True(ok, err);

        var wo = await Wo(id);
        Assert.Equal(mechTeamId, wo.AssignedTeamId);
    }

    [Fact]
    public async Task Hours_are_recorded_by_the_responsible_discipline_for_its_own_people_and_teams()
    {
        var id = await CreateAsync();
        await RunToInProgressAsync(id);
        await RateAsync(Executor.EmployeeId, 100);
        var emp = Executor.EmployeeId;

        async Task Refused(string because, Task<(bool Success, string? Error)> asked)
        {
            var (done, error) = await asked;
            Assert.False(done);
            Assert.Contains(because, error);
        }
        // whose hours, and for which team
        await Refused("The employee must belong", LaborAsync(id, Executor, ElecExecutor.EmployeeId, 4));
        await Refused("The team must belong", LaborAsync(id, Executor, emp, 4, team: AddTeam(Elec, "ElecCrew2")));
        await Refused("The team must belong", LaborAsync(id, Executor, emp, 4, team: 999999));
        var gone = Actor(DeptMaint, Mech, "MNT.Expert");
        (await Ctx.Employees.SingleAsync(e => e.EmployeeId == gone.EmployeeId)).IsActive = false;
        await Ctx.SaveChangesAsync();
        await Refused("inactive", LaborAsync(id, Executor, gone.EmployeeId, 4));
        await Refused("was not found", LaborAsync(id, Executor, 999999, 4));
        // who records them: a person of the discipline, in the Maintenance organization, with the right to execute (the right to edit is not enough)
        await Refused("You are not a member", LaborAsync(id, ElecExecutor, emp, 4));
        await Refused("Maintenance organization only", LaborAsync(id, WithRoles(EngVerifier, "MNT.Expert"), emp, 4));
        await Refused("execution authority", LaborAsync(id, Actor(DeptMaint, Mech, "MaintenanceEngineer"), 999999, 0));   // SCRUM-1383: the right is asked first
        // how many
        await Refused("cannot be negative", LaborAsync(id, Executor, emp, -1));
        await Refused("greater than zero", LaborAsync(id, Executor, emp, 0));
        Assert.Empty(Ctx.Set<WorkOrderLabor>());

        var team = AddTeam(Mech, "MechCrew2");
        var (ok, err) = await LaborAsync(id, Executor, emp, 4, team: team);
        Assert.True(ok, err);
        var row = await Ctx.Set<WorkOrderLabor>().AsNoTracking().SingleAsync();
        Assert.Equal((id, emp, (int?)team, 4m, 400m), (row.WorkOrderId, (int?)row.EmployeeId, row.TeamId, row.RegularHours, row.LaborCost));
    }

    [Fact]
    public async Task Hours_are_not_recorded_before_the_work_starts_nor_while_it_is_on_hold()
    {
        var id = await CreateAsync();
        await RateAsync(Executor.EmployeeId, 100);
        Assert.False((await LaborAsync(id, Executor, Executor.EmployeeId, 4)).Success);
        await RunToInProgressAsync(id);
        await Do(id, "hold", DisciplineHead);
        Assert.False((await LaborAsync(id, Executor, Executor.EmployeeId, 4)).Success);
        Assert.Empty(Ctx.Set<WorkOrderLabor>());
    }

    /// <summary>The rate is the one in force on the day of the work, the latest of them.</summary>
    [Fact]
    public async Task Hours_cost_the_rate_in_force_on_the_day_of_the_work()
    {
        var id = await CreateAsync();
        await RunToInProgressAsync(id);
        var emp = Executor.EmployeeId!.Value;
        EmployeeLaborRate Rate(decimal rate, int from, int? to, bool active = true) => new()
        {
            EmployeeId = emp, RateType = "Normal", Rate = rate, EffectiveFrom = DateTime.Today.AddDays(from), EffectiveTo = to is { } days ? DateTime.Today.AddDays(days) : null, IsActive = active,
        };
        Ctx.Set<EmployeeLaborRate>().AddRange(Rate(80, -100, -50), Rate(100, -49, null), Rate(120, -10, null), Rate(300, 5, null), Rate(500, -5, null, active: false));
        await Ctx.SaveChangesAsync();

        foreach (var (day, rate) in new[] { (0, 120m), (-20, 100m), (-60, 80m) })
        {
            var (ok, error) = await LaborAsync(id, Executor, emp, 1, on: DateTime.Today.AddDays(day));
            Assert.True(ok, error);
            Assert.Equal(rate, (await Ctx.Set<WorkOrderLabor>().AsNoTracking().OrderByDescending(l => l.WorkOrderLaborId).FirstAsync()).LaborCost);
        }
        Assert.Contains("No normal hourly rate", (await LaborAsync(id, Executor, emp, 1, on: DateTime.Today.AddDays(-200))).Error);
    }
}
