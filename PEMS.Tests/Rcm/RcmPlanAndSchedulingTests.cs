using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Domain.Entities;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Functions.Work;

namespace PEMS.Tests.Rcm;

/// <summary>
/// ساخت Plan از تخصیص (تجهیز مشتق از سرور، نه کلاینت)، اعتبارسنجی Plan، و تولید WO: اولویت/رشته از استراتژی،
/// سیاست زمان‌بندی Fixed/Floating، عدم «طوفان جبران»، و رد Planهای بدون کار زمان‌بندی‌شده.
/// </summary>
public class RcmPlanAndSchedulingTests
{
    private static Task<RcmEnv> Env(string name) => RcmTestFactory.CreateEnvAsync($"Plan_{name}");

    private sealed record Seed(RcmEnv Env, int ClassId, int ModeId, int StrategyId, Equipment Tag, int AssignmentId, int JobPlanId);

    private static async Task<Seed> SeedAsync(string name, string type = "Preventive", string consequence = "Operational",
        string? criticality = null, int? ownerDisciplineId = null)
    {
        var env = await Env(name);
        var (classId, modeId) = await RcmTestFactory.SeedCatalogAsync(env.Ctx);
        var input = RcmTestFactory.ValidInput(classId, modeId, type, consequence);
        input.OwnerDisciplineId = ownerDisciplineId;
        input.RequiredSkills = "Vibration analyst";
        var created = await env.Commands.CreateAsync(input, RcmTestFactory.Actor(1));
        Assert.True(created.Success, string.Join(",", created.Errors.Select(e => e.Code)));
        await env.Commands.SubmitForReviewAsync(created.Id!.Value, RcmTestFactory.Actor(1));
        await env.Commands.ReviewAsync(created.Id.Value, true, null, RcmTestFactory.Actor(2));
        await env.Commands.ActivateAsync(created.Id.Value, true, RcmTestFactory.Actor(2));

        var tag = await RcmTestFactory.AddEquipmentAsync(env.Ctx, "80-P-101", classId);
        if (criticality != null) await RcmTestFactory.AddCriticalityAsync(env.Ctx, tag.EquipmentId, criticality);
        var assigned = await env.Assignments.AssignAsync(created.Id.Value, new[] { tag.EquipmentId }, RcmTestFactory.Actor(5));
        Assert.True(assigned.Success && assigned.Assigned == 1, string.Join(",", assigned.Errors.Select(e => e.Code)));
        var assignmentId = env.Ctx.MaintenanceStrategyAssignments.Single().MaintenanceStrategyAssignmentId;
        var jp = await RcmTestFactory.AddJobPlanAsync(env.Ctx);
        return new Seed(env, classId, modeId, created.Id.Value, tag, assignmentId, jp.JobPlanId);
    }

    // ---------- D19: scheduling ----------

    private static async Task<MaintenancePlan> OverduePlanAsync(Seed s, string mode = "Fixed", int interval = 30)
    {
        var plan = new MaintenancePlan
        {
            EquipmentId = s.Tag.EquipmentId, MaintenanceStrategyId = s.StrategyId, MaintenanceStrategyAssignmentId = s.AssignmentId,
            PlanNumber = "MP-" + Guid.NewGuid().ToString("N")[..5], Title = "Overdue plan " + Guid.NewGuid().ToString("N")[..4],
            TriggerType = "Calendar", IntervalDays = interval, NextDueDate = new DateTime(2020, 1, 1), ScheduleMode = mode,
            JobPlanId = s.JobPlanId, IsActive = true
        };
        s.Env.Ctx.MaintenancePlans.Add(plan);
        await s.Env.Ctx.SaveChangesAsync();
        return plan;
    }

    private static PMGenerationService Pm(RcmEnv env) => new(env.Ctx, new FakeNumberingService());

    [Fact]
    public async Task FixedSchedule_OverduePlan_GeneratesOneWorkOrder_AndJumpsToTheNextFutureDue_WithoutCatchUp()
    {
        var s = await SeedAsync(nameof(FixedSchedule_OverduePlan_GeneratesOneWorkOrder_AndJumpsToTheNextFutureDue_WithoutCatchUp));
        var plan = await OverduePlanAsync(s);

        var first = await Pm(s.Env).GenerateDueWorkOrdersAsync();
        var second = await Pm(s.Env).GenerateDueWorkOrdersAsync();

        Assert.Equal(1, first.WorkOrdersGenerated);
        Assert.Equal(0, second.WorkOrdersGenerated); // نه طوفان جبران و نه WO تکراری
        Assert.Single(s.Env.Ctx.WorkOrders);
        var refreshed = await s.Env.Ctx.MaintenancePlans.AsNoTracking().SingleAsync(p => p.MaintenancePlanId == plan.MaintenancePlanId);
        Assert.True(refreshed.NextDueDate > DateTime.Now);
        Assert.True(refreshed.NextDueDate <= DateTime.Now.AddDays(31));
        Assert.NotNull(refreshed.LastExecutionDate);
        Assert.Equal(new DateTime(2020, 1, 1), s.Env.Ctx.WorkOrders.Single().DueDate); // سررسید پوشش‌داده‌شده ثبت شد
    }

    [Fact]
    public async Task PlanWithoutInterval_KeepsItsDueDate_ThisWasTheReportedNonAdvancingCase()
    {
        // علت ریشه‌ای مسئله ۱۹: Plan تقویمی بدون IntervalDays هرگز جلو نمی‌رفت؛ اکنون چنین Planی ساخته نمی‌شود (قاعده‌ی ۱۶)،
        // ولی Plan قدیمی موجود نباید خراب شود: WO ساخته می‌شود و سررسید دست‌نخورده می‌ماند.
        var s = await SeedAsync(nameof(PlanWithoutInterval_KeepsItsDueDate_ThisWasTheReportedNonAdvancingCase));
        var plan = await OverduePlanAsync(s);
        plan.IntervalDays = null;
        await s.Env.Ctx.SaveChangesAsync();

        var number = await Pm(s.Env).GenerateForPlanAsync(plan.MaintenancePlanId);

        Assert.NotNull(number);
        Assert.Equal(new DateTime(2020, 1, 1), s.Env.Ctx.MaintenancePlans.AsNoTracking().Single().NextDueDate);
    }

    [Fact]
    public async Task FloatingSchedule_DoesNotAdvanceAtGeneration_AndFollowsActualCompletion()
    {
        var s = await SeedAsync(nameof(FloatingSchedule_DoesNotAdvanceAtGeneration_AndFollowsActualCompletion));
        var plan = await OverduePlanAsync(s, "Floating", 30);

        await Pm(s.Env).GenerateForPlanAsync(plan.MaintenancePlanId);
        Assert.Equal(new DateTime(2020, 1, 1), s.Env.Ctx.MaintenancePlans.AsNoTracking().Single().NextDueDate);
        Assert.Equal(0, await Pm(s.Env).ReconcileFloatingSchedulesAsync()); // WO هنوز تکمیل نشده

        var wo = s.Env.Ctx.WorkOrders.Single();
        wo.Status = "Completed";
        wo.CompletionDate = new DateTime(2026, 10, 1);
        await s.Env.Ctx.SaveChangesAsync();

        Assert.Equal(1, await Pm(s.Env).ReconcileFloatingSchedulesAsync());
        var refreshed = s.Env.Ctx.MaintenancePlans.AsNoTracking().Single();
        Assert.Equal(new DateTime(2026, 10, 31), refreshed.NextDueDate);
        Assert.Equal(new DateTime(2026, 10, 1), refreshed.LastCompletionDate);
        Assert.Equal(0, await Pm(s.Env).ReconcileFloatingSchedulesAsync()); // Idempotent
    }

    [Fact]
    public async Task ApprovedOverrideInterval_IsUsedWhenAdvancingTheSchedule()
    {
        var s = await SeedAsync(nameof(ApprovedOverrideInterval_IsUsedWhenAdvancingTheSchedule));
        Assert.Null(await s.Env.RequestOverrideAsync(s.AssignmentId, 10, null, RcmTestFactory.GoodJustification, RcmTestFactory.Actor(5)));
        Assert.Null(await s.Env.DecideOverrideAsync(s.AssignmentId, true, null, RcmTestFactory.Actor(6)));
        var plan = await OverduePlanAsync(s, interval: 30);
        plan.NextDueDate = DateTime.Now.AddDays(-1);
        await s.Env.Ctx.SaveChangesAsync();

        await Pm(s.Env).GenerateForPlanAsync(plan.MaintenancePlanId);

        var next = s.Env.Ctx.MaintenancePlans.AsNoTracking().Single().NextDueDate!.Value;
        Assert.InRange((next - DateTime.Now).TotalDays, 8.5, 10.1); // ۱۰ روز (Override)، نه ۳۰
    }

    // ---------- D20: WO derivation ----------

    [Fact]
    public async Task GeneratedWorkOrder_DerivesPriorityFromConsequenceAndCriticality_AndCopiesDiscipline()
    {
        var env = await Env(nameof(GeneratedWorkOrder_DerivesPriorityFromConsequenceAndCriticality_AndCopiesDiscipline));
        var discipline = new Discipline { Code = "MECH", Name = "Mechanical", IsActive = true };
        env.Ctx.Disciplines.Add(discipline);
        await env.Ctx.SaveChangesAsync();
        var (classId, modeId) = await RcmTestFactory.SeedCatalogAsync(env.Ctx);
        var input = RcmTestFactory.ValidInput(classId, modeId, "Preventive", "Safety");
        input.OwnerDisciplineId = discipline.DisciplineId;
        input.RequiredSkills = "Rotating equipment technician";
        var id = (await env.Commands.CreateAsync(input, RcmTestFactory.Actor(1))).Id!.Value;
        await env.Commands.SubmitForReviewAsync(id, RcmTestFactory.Actor(1));
        await env.Commands.ReviewAsync(id, true, null, RcmTestFactory.Actor(2));
        await env.Commands.ActivateAsync(id, true, RcmTestFactory.Actor(2));
        var tag = await RcmTestFactory.AddEquipmentAsync(env.Ctx, "SAFE-1", classId);
        await RcmTestFactory.AddCriticalityAsync(env.Ctx, tag.EquipmentId, "A");
        await env.Assignments.AssignAsync(id, new[] { tag.EquipmentId }, RcmTestFactory.Actor(5));
        var assignmentId = env.Ctx.MaintenanceStrategyAssignments.Single().MaintenanceStrategyAssignmentId;
        var jp = await RcmTestFactory.AddJobPlanAsync(env.Ctx);
        await env.AddPlanAsync(assignmentId, "Safety valve proof test", 30, DateTime.Today.AddDays(1), jp.JobPlanId);
        var planId = env.Ctx.MaintenancePlans.Single().MaintenancePlanId;

        var number = await Pm(env).GenerateForPlanAsync(planId);

        Assert.NotNull(number);
        var wo = env.Ctx.WorkOrders.Single();
        Assert.Equal("Critical", wo.Priority); // Safety + کلاس A (نه Medium ثابت)
        Assert.Equal(discipline.DisciplineId, wo.ResponsibleDisciplineId);
        Assert.Equal("Maintenance", wo.ResponsibleOrganization);
        Assert.Contains("Rotating equipment technician", wo.Description);
        Assert.Equal("Preventive", wo.WorkOrderType);
    }

    [Fact]
    public async Task GeneratedWorkOrder_PriorityFollowsConsequence_WhenEquipmentIsUnrated()
    {
        var s = await SeedAsync(nameof(GeneratedWorkOrder_PriorityFollowsConsequence_WhenEquipmentIsUnrated), consequence: "Environmental");
        var plan = await OverduePlanAsync(s);
        await Pm(s.Env).GenerateForPlanAsync(plan.MaintenancePlanId);
        Assert.Equal("High", s.Env.Ctx.WorkOrders.Single().Priority);
    }

    [Fact]
    public async Task Generation_SkipsPlansOfRunToFailureStrategies_AndRetiredAssignments()
    {
        var s = await SeedAsync(nameof(Generation_SkipsPlansOfRunToFailureStrategies_AndRetiredAssignments));
        var plan = await OverduePlanAsync(s);

        // نوع استراتژی تغییر می‌کند (داده‌ی قدیمی نامعتبر مثل Plan شماره ۵ دیتابیس)
        var strategy = await s.Env.Ctx.MaintenanceStrategies.SingleAsync();
        strategy.StrategyType = "RunToFailure";
        await s.Env.Ctx.SaveChangesAsync();
        Assert.Null(await Pm(s.Env).GenerateForPlanAsync(plan.MaintenancePlanId));

        strategy.StrategyType = "Preventive";
        var assignment = await s.Env.Ctx.MaintenanceStrategyAssignments.SingleAsync();
        assignment.IsActive = false;
        assignment.Status = "Retired";
        await s.Env.Ctx.SaveChangesAsync();
        Assert.Null(await Pm(s.Env).GenerateForPlanAsync(plan.MaintenancePlanId));

        Assert.Empty(s.Env.Ctx.WorkOrders);
    }

    [Fact]
    public async Task DuplicateGuard_StillBlocksASecondOpenWorkOrderForTheSamePlan()
    {
        var s = await SeedAsync(nameof(DuplicateGuard_StillBlocksASecondOpenWorkOrderForTheSamePlan));
        var plan = await OverduePlanAsync(s);

        var first = await Pm(s.Env).GenerateForPlanAsync(plan.MaintenancePlanId);
        var second = await Pm(s.Env).GenerateForPlanAsync(plan.MaintenancePlanId);

        Assert.NotNull(first);
        Assert.Null(second);
        Assert.Single(s.Env.Ctx.WorkOrders);
    }
}
