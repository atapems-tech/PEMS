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
using PEMS.Web.Controllers;
using PEMS.Web.Services;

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

    /// <summary>Assigns a strategy to tags as the bulk page does: the shipped action strategy-assign with the ids of the chosen rows.</summary>
    public async Task<StrategyAssigned> AssignAsync(int strategyId, IEnumerable<int> equipmentIds, StrategyActor actor)
    {
        var en = System.Globalization.CultureInfo.GetCultureInfo("en");
        var outcome = await StepsAsync("strategy-assign", actor, [("strategyId", strategyId), ("ids", string.Join(",", equipmentIds))]);
        return new(outcome.Ok ? null : outcome.FormError?.Resolve(en) ?? "refused", outcome.Message?.Resolve(en), outcome.Returned);
    }

    /// <summary>The equipment the bulk page offers for its filters, from the shipped source strategy-candidates.</summary>
    public List<Dictionary<string, object?>> Candidates(params (string Name, object? Value)[] filters)
        => InMemoryRecordSteps.Rows(Ctx, "strategy-candidates", filters.ToDictionary(f => f.Name, f => Convert.ToString(f.Value, System.Globalization.CultureInfo.InvariantCulture), StringComparer.OrdinalIgnoreCase));

    /// <summary>Runs a shipped action of the strategy page as the actor (its steps over the in-memory rows); the English text of a refusal, or null.</summary>
    public async Task<string?> RunAsync(string action, StrategyActor actor, params (string Name, object? Value)[] values)
    {
        var outcome = await StepsAsync(action, actor, values);
        return outcome.Ok ? null : outcome.FormError?.Resolve(System.Globalization.CultureInfo.GetCultureInfo("en")) ?? "refused";
    }

    private async Task<PEMS.Web.Definitions.ActionOutcome> StepsAsync(string action, StrategyActor actor, (string Name, object? Value)[] values)
    {
        var user = await Ctx.Users.FirstOrDefaultAsync(u => u.UserName == actor.UserName);
        if (user is null) Ctx.Users.Add(user = new ApplicationUser { UserName = actor.UserName });
        user.EmployeeId = actor.EmployeeId;
        await Ctx.SaveChangesAsync();
        return await ShippedSteps.RunAsync(Ctx, ShippedDefinitions.Payload("action", action), actor.UserName!, actor.Roles, values);
    }

    /// <summary>Runs a shipped action that ends on the page of a strategy: the refusal, or the id its redirect names.</summary>
    private async Task<StrategySaved> SaveAsync(string action, string idOf, StrategyActor actor, (string Name, object? Value)[] values)
    {
        var outcome = await StepsAsync(action, actor, values);
        return outcome.Ok ? new(null, int.Parse(outcome.Returned![idOf]!, System.Globalization.CultureInfo.InvariantCulture))
            : new(outcome.FormError?.Resolve(System.Globalization.CultureInfo.GetCultureInfo("en")) ?? "refused", null);
    }

    public Task<StrategySaved> CreateAsync(StrategyPost post, StrategyActor actor) => SaveAsync("strategy-create", "n.id", actor, post.Values());
    public Task<StrategySaved> UpdateAsync(int id, StrategyPost post, StrategyActor actor) => SaveAsync("strategy-save", "r.id", actor, [("id", id), .. post.Values()]);
    public Task<string?> SubmitAsync(int id, StrategyActor actor) => RunAsync("strategy-submit", actor, ("id", id));
    public Task<string?> ReviewAsync(int id, bool approve, string? comment, StrategyActor actor) => RunAsync(approve ? "strategy-review-approve" : "strategy-review-reject", actor, ("id", id), ("comment", comment));
    public Task<string?> ActivateAsync(int id, bool move, StrategyActor actor) => RunAsync("strategy-activate", actor, ("id", id), ("moveAssignments", move ? "true" : "false"));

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
        var versions = Ctx.MaintenanceStrategies.Where(s => s.FamilyId == family).Select(s => s.MaintenanceStrategyId);
        return await Ctx.Set<MaintenanceStrategyHistory>().AsNoTracking().Where(h => versions.Contains(h.MaintenanceStrategyId))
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

/// <summary>Who acts in a test: the employee, the user name and the roles.</summary>
public sealed record StrategyActor(int? EmployeeId, string? UserName, IReadOnlyList<string> Roles);

/// <summary>What a save of the strategy form answers: the English text of the refusal, or the id of the strategy it leads to.</summary>
public sealed record StrategySaved(string? Error, int? Id)
{
    public bool Success => Error is null;
    public bool Refused(string text) => Error?.Contains(text, StringComparison.Ordinal) == true;
}

/// <summary>What the assignment of a strategy answers: the English text of the refusal or of the success, and how many tags were taken or left out, for each reason.</summary>
public sealed record StrategyAssigned(string? Error, string? Message, IReadOnlyDictionary<string, string?>? Returned)
{
    public bool Success => Error is null;
    private int Count(string name) => Success && Returned?.GetValueOrDefault("r." + name) is { } n ? int.Parse(n, System.Globalization.CultureInfo.InvariantCulture) : 0;
    public int Assigned => Count("receive");
    public int SkippedAlreadyAssigned => Count("already");
    public int SkippedConflict => Count("conflict");
    public int SkippedCriticality => Count("critical");
    public int SkippedNotFound => Count("missing");
}

/// <summary>The fields of the strategy form a test posts.</summary>
public sealed class StrategyPost
{
    public string? StrategyType { get; set; }
    public string? ConsequenceCategory { get; set; }
    public bool IsHiddenFailure { get; set; }
    public int? EquipmentClassId { get; set; }
    public int? FailureModeId { get; set; }
    public int? FailureCauseId { get; set; }
    public string? Title { get; set; }
    public string? Justification { get; set; }
    public string? Frequency { get; set; }
    public int? DefaultIntervalDays { get; set; }
    public string? RecommendedTriggerType { get; set; }
    public DateTime? StartDate { get; set; }
    public string? CbmParameter { get; set; }
    public int? PfIntervalDays { get; set; }
    public int? InspectionIntervalDays { get; set; }
    public int? OwnerDisciplineId { get; set; }
    public string? RequiredSkills { get; set; }
    public byte[]? RowVersion { get; set; }

    public (string Name, object? Value)[] Values() =>
    [
        ("strategyType", StrategyType), ("consequenceCategory", ConsequenceCategory), ("isHiddenFailure", IsHiddenFailure ? "true" : null), ("equipmentClassId", EquipmentClassId), ("failureModeId", FailureModeId), ("failureCauseId", FailureCauseId),
        ("title", Title), ("justification", Justification), ("frequency", Frequency), ("defaultIntervalDays", DefaultIntervalDays), ("recommendedTriggerType", RecommendedTriggerType),
        ("startDate", StartDate?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)), ("cbmParameter", CbmParameter), ("pfIntervalDays", PfIntervalDays),
        ("inspectionIntervalDays", InspectionIntervalDays), ("ownerDisciplineId", OwnerDisciplineId), ("requiredSkills", RequiredSkills), ("rowVersion", RowVersion is null ? null : Convert.ToHexString(RowVersion)),
    ];
}

public static class RcmTestFactory
{
    public static async Task<RcmEnv> CreateEnvAsync(string dbName, string? role = SystemRoles.EngineeringSupervisor)
    {
        var ctx = PemsDbContextFactory.CreateInMemory($"Rcm_{dbName}");
        foreach (var roleName in BaseRoles.OfPlatform)
            ctx.Roles.Add(new ApplicationRole(roleName) { NormalizedName = roleName.ToUpperInvariant() });
        await ctx.SaveChangesAsync();

        var accessControl = new AccessControlService(ctx);
        var permissions = new PermissionService(ctx, accessControl);
        await PEMS.Tests.TestSupport.ShippedPermissionSets.ApplyDefaultsAsync(ctx);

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

    public static StrategyPost ValidInput(int classId, int modeId, string type = "Preventive", string consequence = "Operational") => new()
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
        var created = await env.CreateAsync(ValidInput(classId, modeId, type, consequence), author);
        if (!created.Success) throw new InvalidOperationException(created.Error);
        var id = created.Id!.Value;
        foreach (var refused in new[] { await env.SubmitAsync(id, author), await env.ReviewAsync(id, true, null, reviewer), activate ? await env.ActivateAsync(id, true, reviewer) : null })
            if (refused is not null) throw new InvalidOperationException(refused);
        return id;
    }

    public static async Task<JobPlan> AddJobPlanAsync(PEMSDbContext ctx)
    {
        var jp = new JobPlan { JobPlanNumber = "JP-" + Guid.NewGuid().ToString("N")[..6], Title = "Test job plan", IsActive = true };
        ctx.JobPlans.Add(jp);
        await ctx.SaveChangesAsync();
        return jp;
    }
}
