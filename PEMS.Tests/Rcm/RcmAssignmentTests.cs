using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Functions.Maintenance;

namespace PEMS.Tests.Rcm;

/// <summary>
/// تخصیص نسخه‌ی استراتژی به تگ‌ها (RCM کلاس‌محور): تکی و دسته‌جمعی، تعارض، قاعده‌ی بحرانی‌بودن، اتمیک‌بودن
/// (Rollback)، Override مستند با تایید مستقل، و نمای دوطرفه‌ی تگ/استراتژی.
/// </summary>
public class RcmAssignmentTests
{
    private static Task<RcmEnv> Env(string name) => RcmTestFactory.CreateEnvAsync($"Assign_{name}");

    private sealed class FailingContext : PEMSDbContext
    {
        public bool FailNextSave { get; set; }
        public FailingContext(DbContextOptions<PEMSDbContext> options) : base(options) { }
        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
            => FailNextSave ? throw new DbUpdateException("simulated failure") : base.SaveChangesAsync(cancellationToken);
    }

    [Fact]
    public async Task OnlyApprovedOrActiveStrategies_CanBeAssigned()
    {
        var env = await Env(nameof(OnlyApprovedOrActiveStrategies_CanBeAssigned));
        var (classId, modeId) = await RcmTestFactory.SeedCatalogAsync(env.Ctx);
        var draft = (await env.CreateAsync(RcmTestFactory.ValidInput(classId, modeId), RcmTestFactory.Actor(1))).Id!.Value;
        var tag = await RcmTestFactory.AddEquipmentAsync(env.Ctx, "T-1", classId);

        var result = await env.AssignAsync(draft, new[] { tag.EquipmentId }, RcmTestFactory.Actor(2));

        Assert.Equal("Only an approved or active strategy can be used.", result.Error);
        Assert.Equal("Select at least one tag.", (await env.AssignAsync(draft, [], RcmTestFactory.Actor(2))).Error);
        Assert.Equal("The strategy was not found.", (await env.AssignAsync(9999, [tag.EquipmentId], RcmTestFactory.Actor(2))).Error);
        Assert.Equal("At most 2000 tags can be assigned in one operation.", (await env.AssignAsync(await RcmTestFactory.CreateActiveStrategyAsync(env, classId, modeId, "Predictive"), Enumerable.Range(1, 2001), RcmTestFactory.Actor(5))).Error);
        Assert.Empty(env.Ctx.MaintenanceStrategyAssignments);
    }

    [Fact]
    public async Task Assign_CreatesActiveAssignments_SkipsInactiveAndMissingTags_AndReportsCounts()
    {
        var env = await Env(nameof(Assign_CreatesActiveAssignments_SkipsInactiveAndMissingTags_AndReportsCounts));
        var (classId, modeId) = await RcmTestFactory.SeedCatalogAsync(env.Ctx);
        var id = await RcmTestFactory.CreateActiveStrategyAsync(env, classId, modeId);
        var a = await RcmTestFactory.AddEquipmentAsync(env.Ctx, "A-1", classId);
        var b = await RcmTestFactory.AddEquipmentAsync(env.Ctx, "A-2", classId);
        var inactive = await RcmTestFactory.AddEquipmentAsync(env.Ctx, "A-3", classId, active: false);

        var result = await env.AssignAsync(id, new[] { a.EquipmentId, b.EquipmentId, inactive.EquipmentId, 9999 }, RcmTestFactory.Actor(5));

        Assert.True(result.Success);
        Assert.Equal(2, result.Assigned);
        Assert.Equal(2, result.SkippedNotFound);
        Assert.All(env.Ctx.MaintenanceStrategyAssignments, x => Assert.Equal("Active", x.Status));
        Assert.All(env.Ctx.MaintenanceStrategyAssignments, x => Assert.Equal(((int?)5, true), (x.AssignedByEmployeeId, x.AssignedDate > DateTime.Now.AddMinutes(-5))));
        Assert.Equal($"2 tag(s) assigned · 2 inactive or not found · #{inactive.EquipmentId} (NotFound), #9999 (NotFound)", result.Message);
        var history = await env.Ctx.MaintenanceStrategyHistories.SingleAsync(h => h.Action == "Assigned");
        Assert.Equal(("2 tag(s): A-1, A-2", (int?)5, 1), (history.ChangesSummary, history.ActorEmployeeId, history.VersionNumber));
    }

    [Fact]
    public async Task Assign_SameTagTwice_IsSkipped_NotDuplicated()
    {
        var env = await Env(nameof(Assign_SameTagTwice_IsSkipped_NotDuplicated));
        var (classId, modeId) = await RcmTestFactory.SeedCatalogAsync(env.Ctx);
        var id = await RcmTestFactory.CreateActiveStrategyAsync(env, classId, modeId);
        var tag = await RcmTestFactory.AddEquipmentAsync(env.Ctx, "S-1", classId);

        await env.AssignAsync(id, new[] { tag.EquipmentId, tag.EquipmentId }, RcmTestFactory.Actor(5));
        var second = await env.AssignAsync(id, new[] { tag.EquipmentId }, RcmTestFactory.Actor(5));

        Assert.Equal(0, second.Assigned);
        Assert.Equal(1, second.SkippedAlreadyAssigned);
        Assert.Single(env.Ctx.MaintenanceStrategyAssignments);
    }

    [Fact]
    public async Task Assign_TagOutsideTheStrategyClassTree_IsRejected_AllOrNothing()
    {
        var env = await Env(nameof(Assign_TagOutsideTheStrategyClassTree_IsRejected_AllOrNothing));
        var (classId, modeId) = await RcmTestFactory.SeedCatalogAsync(env.Ctx);
        var (otherClass, _) = await RcmTestFactory.SeedCatalogAsync(env.Ctx, "VALVE_T");
        var id = await RcmTestFactory.CreateActiveStrategyAsync(env, classId, modeId);
        var ok = await RcmTestFactory.AddEquipmentAsync(env.Ctx, "OK-1", classId);
        var wrong = await RcmTestFactory.AddEquipmentAsync(env.Ctx, "BAD-1", otherClass);
        var unclassified = await RcmTestFactory.AddEquipmentAsync(env.Ctx, "BAD-2");

        var result = await env.AssignAsync(id, new[] { ok.EquipmentId, wrong.EquipmentId, unclassified.EquipmentId }, RcmTestFactory.Actor(5));

        Assert.Equal("Tag BAD-1 is outside the equipment class of this strategy. | Tag BAD-2 is outside the equipment class of this strategy.", result.Error);
        Assert.Equal(0, result.Assigned);
        Assert.Empty(env.Ctx.MaintenanceStrategyAssignments); // حتی تگ سالم هم ثبت نشد
    }

    [Fact]
    public async Task Assign_SubclassTags_AreAcceptedForParentClassStrategy()
    {
        var env = await Env(nameof(Assign_SubclassTags_AreAcceptedForParentClassStrategy));
        var (parentClass, modeId) = await RcmTestFactory.SeedCatalogAsync(env.Ctx, "PUMP_PARENT");
        var child = new EquipmentClass { Code = "PUMP_CENT_T", Name = "Centrifugal", ParentEquipmentClassId = parentClass, IsActive = true };
        env.Ctx.EquipmentClasses.Add(child);
        await env.Ctx.SaveChangesAsync();
        var id = await RcmTestFactory.CreateActiveStrategyAsync(env, parentClass, modeId);
        var tag = await RcmTestFactory.AddEquipmentAsync(env.Ctx, "C-1", child.EquipmentClassId);

        var result = await env.AssignAsync(id, new[] { tag.EquipmentId }, RcmTestFactory.Actor(5));

        Assert.True(result.Success);
        Assert.Equal(1, result.Assigned);
    }

    [Fact]
    public async Task Conflict_AnotherStrategyForTheSameFailureMode_IsSkippedAndPreviewed()
    {
        var env = await Env(nameof(Conflict_AnotherStrategyForTheSameFailureMode_IsSkippedAndPreviewed));
        var (classId, modeId) = await RcmTestFactory.SeedCatalogAsync(env.Ctx);
        var first = await RcmTestFactory.CreateActiveStrategyAsync(env, classId, modeId);
        var second = await RcmTestFactory.CreateActiveStrategyAsync(env, classId, modeId, "Predictive");
        var taken = await RcmTestFactory.AddEquipmentAsync(env.Ctx, "X-1", classId);
        var free = await RcmTestFactory.AddEquipmentAsync(env.Ctx, "X-2", classId);
        await env.AssignAsync(first, new[] { taken.EquipmentId }, RcmTestFactory.Actor(5));

        var offered = env.Candidates(("strategyId", second), ("classId", classId)).ToDictionary(r => (string)r["tag"]!, r => (r["conflict"], r["willReceive"]));
        var result = await env.AssignAsync(second, new[] { taken.EquipmentId, free.EquipmentId }, RcmTestFactory.Actor(5));

        Assert.Equal(2, offered.Count);
        Assert.Equal((("ConflictingStrategy", false), ("None", true)), (((string?)offered["X-1"].Item1, (bool)offered["X-1"].Item2!), ((string?)offered["X-2"].Item1, (bool)offered["X-2"].Item2!)));
        Assert.Equal((1, 1), (result.Assigned, result.SkippedConflict));
    }

    [Fact]
    public async Task ClassA_Equipment_CannotReceiveRunToFailure_ButUnratedAndBCan()
    {
        var env = await Env(nameof(ClassA_Equipment_CannotReceiveRunToFailure_ButUnratedAndBCan));
        var (classId, modeId) = await RcmTestFactory.SeedCatalogAsync(env.Ctx);
        var rtf = await RcmTestFactory.CreateActiveStrategyAsync(env, classId, modeId, "RunToFailure");
        var a = await RcmTestFactory.AddEquipmentAsync(env.Ctx, "CR-A", classId);
        var b = await RcmTestFactory.AddEquipmentAsync(env.Ctx, "CR-B", classId);
        var unrated = await RcmTestFactory.AddEquipmentAsync(env.Ctx, "CR-U", classId);
        await RcmTestFactory.AddCriticalityAsync(env.Ctx, a.EquipmentId, "A");
        await RcmTestFactory.AddCriticalityAsync(env.Ctx, b.EquipmentId, "B");

        var result = await env.AssignAsync(rtf, new[] { a.EquipmentId, b.EquipmentId, unrated.EquipmentId }, RcmTestFactory.Actor(5));

        Assert.Equal((2, 1), (result.Assigned, result.SkippedCriticality));
        Assert.DoesNotContain(env.Ctx.MaintenanceStrategyAssignments, x => x.EquipmentId == a.EquipmentId);
    }

    [Fact]
    public async Task BulkAssign_RollsBackEverything_WhenSavingFails()
    {
        var name = "Rcm_Assign_Rollback";
        var options = new DbContextOptionsBuilder<PEMSDbContext>().UseInMemoryDatabase(name).Options;
        using var ctx = new FailingContext(options);
        var (classId, modeId) = await RcmTestFactory.SeedCatalogAsync(ctx);
        var strategy = new MaintenanceStrategy
        {
            EquipmentClassId = classId, FailureModeId = modeId, FailureModeCode = "PUMP_T_LEAK", StrategyType = "Preventive",
            ConsequenceCategory = "Operational", Status = "Active", IsActive = true
        };
        ctx.MaintenanceStrategies.Add(strategy);
        var t1 = await RcmTestFactory.AddEquipmentAsync(ctx, "RB-1", classId);
        var t2 = await RcmTestFactory.AddEquipmentAsync(ctx, "RB-2", classId);
        await ctx.SaveChangesAsync();

        ctx.FailNextSave = true;
        var result = await new StrategyAssignmentService(ctx).AssignAsync(strategy.MaintenanceStrategyId, new[] { t1.EquipmentId, t2.EquipmentId }, RcmTestFactory.Actor(5));

        Assert.True(result.RolledBack);
        Assert.Equal(0, result.Assigned);
        Assert.Contains(result.Errors, e => e.Code == "Rcm_Err_AssignRolledBack");
        ctx.FailNextSave = false;
        using var fresh = new PEMSDbContext(options);
        Assert.Empty(fresh.MaintenanceStrategyAssignments);
        Assert.Empty(fresh.MaintenanceStrategyHistories);
    }

    [Fact]
    public async Task Candidates_WaitForAFilter_NarrowByEveryFilter_AndShowCriticality()
    {
        var env = await Env(nameof(Candidates_WaitForAFilter_NarrowByEveryFilter_AndShowCriticality));
        var (classId, modeId) = await RcmTestFactory.SeedCatalogAsync(env.Ctx);
        var (otherClass, _) = await RcmTestFactory.SeedCatalogAsync(env.Ctx, "VALVE_T");
        var id = await RcmTestFactory.CreateActiveStrategyAsync(env, classId, modeId);
        var child = new EquipmentClass { Code = "PUMP_SUB", Name = "Sub pump", ParentEquipmentClassId = classId, IsActive = true };
        var place = new FunctionalLocation { Code = "FL-N", Name = "North", Plant = "P1", Area = "North", Unit = "U1", IsActive = true };
        Discipline Named(string code, string name, bool active = true) => new() { Code = code, Name = name, IsActive = active };
        var mechanical = Named("ME", "Mechanical"); var twin = Named("ME2", "mechanical "); var electrical = Named("EL", "Electrical");
        env.Ctx.AddRange(child, place, mechanical, twin, electrical);
        await env.Ctx.SaveChangesAsync();
        Equipment Tag(string tag, string type, int? cls, Discipline of, FunctionalLocation? at = null, bool active = true)
            => new() { TagNumber = tag, Name = tag, EquipmentType = type, EquipmentClassId = cls, DisciplineId = of.DisciplineId, FunctionalLocationId = at?.FunctionalLocationId, IsActive = active };
        env.Ctx.Equipments.AddRange(Tag("N-100", "Pump", classId, mechanical, place), Tag("N-200", "Pump", child.EquipmentClassId, twin), Tag("S-100", "Valve", otherClass, electrical), Tag("S-200", "Valve", null, electrical, place, active: false));
        await env.Ctx.SaveChangesAsync();
        await RcmTestFactory.AddCriticalityAsync(env.Ctx, env.Ctx.Equipments.Single(e => e.TagNumber == "N-100").EquipmentId, "B");

        string Tags(params (string Name, object? Value)[] filters) => string.Join(",", env.Candidates(filters).Select(r => r["tag"]));
        Assert.Equal("", Tags());
        Assert.Equal("", Tags(("strategyId", id)));   // the strategy alone narrows nothing
        Assert.Equal("N-100,N-200", Tags(("classId", classId)));   // the class with the ones under it
        Assert.Equal("N-100,N-200", Tags(("disciplineId", mechanical.DisciplineId)));   // the disciplines of the same name
        Assert.Equal("S-100", Tags(("equipmentType", "valve")));
        Assert.Equal(("N-100", "N-100", "N-100"), (Tags(("plant", "P1")), Tags(("area", "north")), Tags(("unit", "U1"))));
        Assert.Equal("N-200", Tags(("tagSearch", " n-2 ")));
        Assert.Equal("N-200,S-100", Tags(("tagList", "s-100 ; N-200,S-200, X-9")));   // the listed active tags
        Assert.Equal("N-100,S-100", Tags(("area", "North"), ("tagList", "S-100")));   // the filters, and the listed tags as well

        var row = Assert.Single(env.Candidates(("strategyId", id), ("tagSearch", "N-100")));
        Assert.Equal(("N-100", "Test PUMP_T", "B", "None", true), ((string?)row["tag"], (string?)row["class"], (string?)row["criticality"], (string?)row["conflict"], (bool)row["willReceive"]!));
        var without = Assert.Single(env.Candidates(("tagSearch", "N-100")));
        Assert.Equal(("", true), ((string?)without["conflict"], (bool)without["willReceive"]!));
    }

    // ---------- Override ----------

    [Fact]
    public async Task Override_RequiresJustification_AndIndependentApproval_ThenDrivesThePlanInterval()
    {
        var env = await Env(nameof(Override_RequiresJustification_AndIndependentApproval_ThenDrivesThePlanInterval));
        var (classId, modeId) = await RcmTestFactory.SeedCatalogAsync(env.Ctx);
        var id = await RcmTestFactory.CreateActiveStrategyAsync(env, classId, modeId);
        var tag = await RcmTestFactory.AddEquipmentAsync(env.Ctx, "OV-1", classId);
        await env.AssignAsync(id, new[] { tag.EquipmentId }, RcmTestFactory.Actor(5));
        var assignmentId = env.Ctx.MaintenanceStrategyAssignments.Single().MaintenanceStrategyAssignmentId;

        Assert.StartsWith("The justification is mandatory", await env.RequestOverrideAsync(assignmentId, 14, null, "too short", RcmTestFactory.Actor(5)));
        Assert.StartsWith("Provide an interval", await env.RequestOverrideAsync(assignmentId, null, null, RcmTestFactory.GoodJustification, RcmTestFactory.Actor(5)));
        Assert.Equal("The interval must be greater than zero.", await env.RequestOverrideAsync(assignmentId, 0, null, RcmTestFactory.GoodJustification, RcmTestFactory.Actor(5)));
        Assert.Equal("There is no pending override.", await env.DecideOverrideAsync(assignmentId, true, null, RcmTestFactory.Actor(6)));

        Assert.Null(await env.RequestOverrideAsync(assignmentId, 14, "Severe dust: inspect fortnightly", RcmTestFactory.GoodJustification, RcmTestFactory.Actor(5)));
        var asked = (await env.HistoryAsync(id)).First();
        Assert.Equal(("OverrideRequested", "OV-1: interval=14", (int?)5, (int?)assignmentId), (asked.Action, asked.ChangesSummary, asked.ActorEmployeeId, asked.MaintenanceStrategyAssignmentId));

        // درخواست‌دهنده نمی‌تواند تاییدکننده‌ی خودش باشد
        Assert.StartsWith("Separation of duties", await env.DecideOverrideAsync(assignmentId, true, null, RcmTestFactory.Actor(5)));

        // پیش از تایید، Plan از Override استفاده نمی‌کند
        // (the plan form takes the override interval only when it is approved: PmPlanCreateShippedTests)
        Assert.Equal("Pending", env.Ctx.MaintenanceStrategyAssignments.AsNoTracking().Single().OverrideStatus);

        Assert.Null(await env.DecideOverrideAsync(assignmentId, true, null, RcmTestFactory.Actor(6)));
        var after = env.Ctx.MaintenanceStrategyAssignments.AsNoTracking().Single();
        Assert.Equal(("Approved", (int?)14, (int?)5, (int?)6, true), (after.OverrideStatus, after.OverrideIntervalDays, after.OverrideRequestedByEmployeeId, after.OverrideApprovedByEmployeeId, after.OverrideApprovedAt.HasValue));
        Assert.Contains(await env.HistoryAsync(id), h => h.Action == "OverrideApproved");
    }

    [Fact]
    public async Task RejectedOverride_RequiresComment_AndDoesNotAffectPlanning()
    {
        var env = await Env(nameof(RejectedOverride_RequiresComment_AndDoesNotAffectPlanning));
        var (classId, modeId) = await RcmTestFactory.SeedCatalogAsync(env.Ctx);
        var id = await RcmTestFactory.CreateActiveStrategyAsync(env, classId, modeId);
        var tag = await RcmTestFactory.AddEquipmentAsync(env.Ctx, "OV-2", classId);
        await env.AssignAsync(id, new[] { tag.EquipmentId }, RcmTestFactory.Actor(5));
        var assignmentId = env.Ctx.MaintenanceStrategyAssignments.Single().MaintenanceStrategyAssignmentId;
        Assert.Null(await env.RequestOverrideAsync(assignmentId, 7, null, RcmTestFactory.GoodJustification, RcmTestFactory.Actor(5)));

        Assert.Equal("A comment is required when rejecting.", await env.DecideOverrideAsync(assignmentId, false, "", RcmTestFactory.Actor(6)));
        Assert.Null(await env.DecideOverrideAsync(assignmentId, false, "Not justified by history.", RcmTestFactory.Actor(6)));

        Assert.Equal("Rejected", env.Ctx.MaintenanceStrategyAssignments.AsNoTracking().Single().OverrideStatus);
    }

    // ---------- Unassign / tag view ----------

    [Fact]
    public async Task Unassign_ClosesAssignment_AndAllowsTheTagToBeAssignedAgain()
    {
        var env = await Env(nameof(Unassign_ClosesAssignment_AndAllowsTheTagToBeAssignedAgain));
        var (classId, modeId) = await RcmTestFactory.SeedCatalogAsync(env.Ctx);
        var id = await RcmTestFactory.CreateActiveStrategyAsync(env, classId, modeId);
        var tag = await RcmTestFactory.AddEquipmentAsync(env.Ctx, "U-1", classId);
        await env.AssignAsync(id, new[] { tag.EquipmentId }, RcmTestFactory.Actor(5));
        var assignmentId = env.Ctx.MaintenanceStrategyAssignments.Single().MaintenanceStrategyAssignmentId;

        Assert.Null(await env.UnassignAsync(assignmentId, "moved", RcmTestFactory.Actor(5)));
        Assert.Equal("The assignment is not active.", await env.UnassignAsync(assignmentId, null, RcmTestFactory.Actor(5)));
        var removed = (await env.HistoryAsync(id)).First();
        Assert.Equal(("Unassigned", "U-1", "moved", 1), (removed.Action, removed.ChangesSummary, removed.Comment, removed.VersionNumber));
        Assert.Equal(1, (await env.AssignAsync(id, new[] { tag.EquipmentId }, RcmTestFactory.Actor(5))).Assigned);
    }

    [Fact]
    public async Task TagIdentity_ShowsClassAndCriticality()
    {
        var env = await Env(nameof(TagIdentity_ShowsClassAndCriticality));
        var (classId, _) = await RcmTestFactory.SeedCatalogAsync(env.Ctx);
        var tag = await RcmTestFactory.AddEquipmentAsync(env.Ctx, "BI-1", classId);
        await RcmTestFactory.AddCriticalityAsync(env.Ctx, tag.EquipmentId, "B");

        var identity = await env.Assignments.GetEquipmentIdentityAsync(tag.EquipmentId);

        Assert.Equal(("BI-1", "B", "Test PUMP_T"), (identity!.Tag, identity.CriticalityClass, identity.EquipmentClassName));
    }
}
