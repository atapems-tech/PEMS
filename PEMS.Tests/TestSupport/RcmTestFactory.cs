using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Common;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Seed;
using PEMS.Persistence.Services;
using PEMS.Web.Functions.Maintenance;
using PEMS.Web.Controllers;
using PEMS.Web.Services;
using PEMS.Web.Functions.Work;

namespace PEMS.Tests.TestSupport;

/// <summary>
/// ساخت یکجای پشته‌ی RCM کلاس‌محور برای تست‌ها (سرویس‌ها، کنترلرها، کاتالوگ و ورودی معتبر). همه‌ی تست‌ها روی
/// InMemory با نام یکتا اجرا می‌شوند؛ هیچ داده‌ای در دیتابیس مشترک توسعه نوشته نمی‌شود.
/// </summary>
public sealed class RcmEnv
{
    public PEMSDbContext Ctx { get; init; } = null!;
    public PermissionService Permissions { get; init; } = null!;
    public FakeCurrentUserService User { get; init; } = null!;
    public FakeWorkflowRuntime Runtime { get; init; } = new();

    public MaintenanceStrategyCommandService Commands => new(Ctx, Runtime);
    public StrategyAssignmentService Assignments => new(Ctx);
    /// <summary>Runs a shipped action of the strategy page as the actor (its steps over the in-memory rows); the English text of a refusal, or null.</summary>
    public async Task<string?> RunAsync(string action, StrategyActor actor, params (string Name, object? Value)[] values)
    {
        var user = await Ctx.Users.FirstOrDefaultAsync(u => u.UserName == actor.UserName);
        if (user is null) Ctx.Users.Add(user = new ApplicationUser { UserName = actor.UserName });
        user.EmployeeId = actor.EmployeeId;
        await Ctx.SaveChangesAsync();
        var outcome = await ShippedSteps.RunAsync(Ctx, ShippedDefinitions.Payload("action", action), actor.UserName!, actor.Roles, values);
        return outcome.Ok ? null : outcome.FormError?.Resolve(System.Globalization.CultureInfo.GetCultureInfo("en")) ?? "refused";
    }

    public Task<string?> RetireAsync(int id, string? comment, StrategyActor actor) => RunAsync("strategy-retire", actor, ("id", id), ("comment", comment));
    public Task<string?> UnassignAsync(int assignmentId, string? comment, StrategyActor actor) => RunAsync("strategy-unassign", actor, ("assignmentId", assignmentId), ("comment", comment));
    public Task<string?> RequestOverrideAsync(int assignmentId, int? days, string? note, string? why, StrategyActor actor)
        => RunAsync("strategy-override-request", actor, ("assignmentId", assignmentId), ("overrideIntervalDays", days), ("overrideTaskNote", note), ("overrideJustification", why));
    public Task<string?> DecideOverrideAsync(int assignmentId, bool approve, string? comment, StrategyActor actor)
        => RunAsync(approve ? "strategy-override-approve" : "strategy-override-reject", actor, ("assignmentId", assignmentId), ("comment", comment));

    /// <summary>The history rows of the family of a strategy, newest first (what the source strategy-history shows).</summary>
    public async Task<List<MaintenanceStrategyHistory>> HistoryAsync(int strategyId)
    {
        var family = await Ctx.MaintenanceStrategies.AsNoTracking().Where(s => s.MaintenanceStrategyId == strategyId).Select(s => s.FamilyId).SingleAsync();
        return await Ctx.MaintenanceStrategyHistories.AsNoTracking().Where(h => h.MaintenanceStrategy!.FamilyId == family)
            .OrderByDescending(h => h.Timestamp).ThenByDescending(h => h.MaintenanceStrategyHistoryId).ToListAsync();
    }
    /// <summary>A calendar maintenance plan of an assignment, as the create action of the model work.pm-plan writes it (the tag and the strategy come from the assignment).</summary>
    public async Task<MaintenancePlan> AddPlanAsync(int assignmentId, string title, int intervalDays, DateTime nextDue, int jobPlanId)
    {
        var assignment = await Ctx.MaintenanceStrategyAssignments.AsNoTracking().SingleAsync(a => a.MaintenanceStrategyAssignmentId == assignmentId);
        var plan = new MaintenancePlan
        {
            EquipmentId = assignment.EquipmentId, MaintenanceStrategyId = assignment.MaintenanceStrategyId, MaintenanceStrategyAssignmentId = assignmentId,
            PlanNumber = "PM-" + Guid.NewGuid().ToString("N")[..6], Title = title, TriggerType = "Calendar", IntervalDays = intervalDays, NextDueDate = nextDue,
            JobPlanId = jobPlanId, ScheduleMode = "Fixed", IsActive = true
        };
        Ctx.MaintenancePlans.Add(plan);
        await Ctx.SaveChangesAsync();
        return plan;
    }
}

public static class RcmTestFactory
{
    public static async Task<RcmEnv> CreateEnvAsync(string dbName, string? role = SystemRoles.EngineeringSupervisor)
    {
        var ctx = PemsDbContextFactory.CreateInMemory($"Rcm_{dbName}");
        foreach (var roleName in SystemRoles.All)
            ctx.Roles.Add(new ApplicationRole(roleName) { NormalizedName = roleName.ToUpperInvariant() });
        await ctx.SaveChangesAsync();

        var accessControl = new AccessControlService(ctx);
        var permissions = new PermissionService(ctx, accessControl);
        await permissions.SeedDefaultsAsync();

        var services = new ServiceCollection();
        services.AddSingleton(ctx);
        await AccessControlSeeder.SeedFromLegacyAsync(services.BuildServiceProvider());

        return new RcmEnv
        {
            Ctx = ctx,
            Permissions = permissions,
            User = new FakeCurrentUserService { Roles = role != null ? new List<string> { role } : new List<string>(), UserName = "tester" }
        };
    }

    public static async Task<(int ClassId, int ModeId)> SeedCatalogAsync(PEMSDbContext ctx, string code = "PUMP_T")
    {
        var cls = new EquipmentClass { Code = code, Name = "Test " + code, IsActive = true };
        ctx.EquipmentClasses.Add(cls);
        await ctx.SaveChangesAsync();
        var mode = new FailureMode { Code = code + "_LEAK", Name = "Leakage " + code, EquipmentClassId = cls.EquipmentClassId, IsActive = true };
        ctx.FailureModes.Add(mode);
        await ctx.SaveChangesAsync();
        return (cls.EquipmentClassId, mode.FailureModeId);
    }

    public static async Task<FailureMode> AddModeAsync(PEMSDbContext ctx, int classId, string code)
    {
        var mode = new FailureMode { Code = code, Name = code, EquipmentClassId = classId, IsActive = true };
        ctx.FailureModes.Add(mode);
        await ctx.SaveChangesAsync();
        return mode;
    }

    public static async Task<Equipment> AddEquipmentAsync(PEMSDbContext ctx, string tag, int? classId = null, bool active = true)
    {
        var e = new Equipment { TagNumber = tag, Name = tag, EquipmentType = "Pump", EquipmentClassId = classId, IsActive = active };
        ctx.Equipments.Add(e);
        await ctx.SaveChangesAsync();
        return e;
    }

    public static async Task AddCriticalityAsync(PEMSDbContext ctx, int equipmentId, string cls)
    {
        ctx.EquipmentCriticalities.Add(new EquipmentCriticality { EquipmentId = equipmentId, CriticalityClass = cls, IsActive = true });
        await ctx.SaveChangesAsync();
    }

    public const string GoodJustification = "OEM manual section 7 requires periodic inspection of this component.";

    public static StrategyInputDto ValidInput(int classId, int modeId, string type = "Preventive", string consequence = "Operational") => new()
    {
        StrategyType = type,
        ConsequenceCategory = consequence,
        EquipmentClassId = classId,
        FailureModeId = modeId,
        Justification = GoodJustification,
        Frequency = "Monthly",
        RecommendedTriggerType = "Calendar",
        CbmParameter = type is "CBM" or "Predictive" ? "Vibration" : null,
        InspectionIntervalDays = type is "CBM" or "Predictive" ? 30 : null
    };

    public static StrategyActor Actor(int? employeeId, string name = "tester", params string[] roles)
        => new(employeeId, name, roles.Length > 0 ? roles : new[] { SystemRoles.EngineeringManager });

    /// <summary>ساخت استراتژی معتبر و عبور کامل از Draft → InReview → Approved → Active با دو بازیگر مستقل.</summary>
    public static async Task<int> CreateActiveStrategyAsync(RcmEnv env, int classId, int modeId, string type = "Preventive",
        string consequence = "Operational", bool activate = true)
    {
        var author = Actor(1, "author");
        var reviewer = Actor(2, "reviewer");
        var created = await env.Commands.CreateAsync(ValidInput(classId, modeId, type, consequence), author);
        if (!created.Success) throw new InvalidOperationException(string.Join(",", created.Errors.Select(e => e.Code)));
        await env.Commands.SubmitForReviewAsync(created.Id!.Value, author);
        await env.Commands.ReviewAsync(created.Id.Value, true, null, reviewer);
        if (activate) await env.Commands.ActivateAsync(created.Id.Value, true, reviewer);
        return created.Id.Value;
    }

    public static async Task<JobPlan> AddJobPlanAsync(PEMSDbContext ctx)
    {
        var jp = new JobPlan { JobPlanNumber = "JP-" + Guid.NewGuid().ToString("N")[..6], Title = "Test job plan", IsActive = true };
        ctx.JobPlans.Add(jp);
        await ctx.SaveChangesAsync();
        return jp;
    }
}
