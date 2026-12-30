using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Domain.Entities;
using PEMS.Persistence.Identity;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Rcm;

/// <summary>
/// The life of a strategy on the steps of the shipped definition (in memory): the server's rules, wrong input without an exception, doubles, editing with
/// RowVersion, versions, separation of duties by the workflow engine, and a history that only grows.
/// </summary>
public class RcmStrategyLifecycleTests
{
    private static Task<RcmEnv> Env(string name) => RcmTestFactory.CreateEnvAsync($"Life_{name}");

    private static bool Has(StrategySaved r, string text) => r.Refused(text);
    private static bool Has(string? refused, string text) => refused?.Contains(text, StringComparison.Ordinal) == true;

    // ---------- A: server-side enforcement ----------

    [Fact]
    public async Task Create_ReportedDefect_RunToFailureSafetyWithoutModeOrJustification_IsRejected_AndNothingSaved()
    {
        var env = await Env(nameof(Create_ReportedDefect_RunToFailureSafetyWithoutModeOrJustification_IsRejected_AndNothingSaved));
        var (classId, modeId) = await RcmTestFactory.SeedCatalogAsync(env.Ctx);
        var input = new StrategyPost { StrategyType = "RunToFailure", ConsequenceCategory = "Safety", Frequency = "Daily", EquipmentClassId = classId };

        // the first rule the values break is the answer; each one put right shows the next
        Assert.True(Has(await env.CreateAsync(input, RcmTestFactory.Actor(1)), "A failure mode from the ISO 14224 catalogue is required"));
        input.FailureModeId = modeId;
        Assert.True(Has(await env.CreateAsync(input, RcmTestFactory.Actor(1)), "must be at least 20 characters"));
        input.Justification = RcmTestFactory.GoodJustification;
        Assert.True(Has(await env.CreateAsync(input, RcmTestFactory.Actor(1)), "Run-to-failure is not permitted when the consequence is Safety."));
        Assert.Empty(env.Ctx.Set<MaintenanceStrategy>());
    }

    [Fact]
    public async Task Create_BogusReferences_AreRefused_NotExceptions()
    {
        var env = await Env(nameof(Create_BogusReferences_AreRefused_NotExceptions));
        var (classId, modeId) = await RcmTestFactory.SeedCatalogAsync(env.Ctx);
        async Task Refused(string text, Action<StrategyPost> change)
        {
            var input = RcmTestFactory.ValidInput(classId, modeId);
            change(input);
            var result = await env.CreateAsync(input, RcmTestFactory.Actor(1));
            Assert.True(Has(result, text), result.Error);
        }

        await Refused("The equipment class was not found or is inactive.", i => i.EquipmentClassId = 999);
        await Refused("The failure mode was not found in the catalogue or is inactive.", i => i.FailureModeId = 998);
        await Refused("The discipline was not found or is inactive.", i => i.OwnerDisciplineId = 997);
        await Refused("The failure cause was not found or is inactive.", i => i.FailureCauseId = 996);
        await Refused("The equipment class is required.", i => i.EquipmentClassId = null);
        Assert.Empty(env.Ctx.Set<MaintenanceStrategy>());
    }

    /// <summary>The rules of the set content over the values of the form, in the order of the old validation.</summary>
    [Theory]
    [InlineData("strategyType", "Nonsense", "The strategy type is not valid.")]
    [InlineData("consequenceCategory", "Nonsense", "The consequence category is not valid.")]
    [InlineData("frequency", "Nonsense", "The frequency is not valid.")]
    [InlineData("recommendedTriggerType", "Nonsense", "The trigger type is not valid.")]
    [InlineData("taskType", "Nonsense", "The task type is not valid.")]
    [InlineData("source", "Nonsense", "The source is not valid.")]
    [InlineData("startDate", "2020-01-01", "The start date cannot be in the past.")]
    [InlineData("defaultIntervalDays", "0", "The interval must be greater than zero.")]
    [InlineData("estimatedDurationHours", "-1", "The value cannot be negative.")]
    [InlineData("pfIntervalDays", "0", "The interval must be greater than zero.")]
    [InlineData("justification", "too short", "must be at least 20 characters")]
    public async Task Create_WithAValueOutsideItsRule_IsRefused(string field, string value, string text)
    {
        var env = await Env(nameof(Create_WithAValueOutsideItsRule_IsRefused) + field);
        var (classId, modeId) = await RcmTestFactory.SeedCatalogAsync(env.Ctx);
        var values = RcmTestFactory.ValidInput(classId, modeId).Values().Where(v => v.Name != field).Append((field, value)).ToArray();

        var refused = await env.RunAsync("strategy-create", RcmTestFactory.Actor(1), values);

        Assert.Contains(text, refused);
        Assert.Empty(env.Ctx.Set<MaintenanceStrategy>());
    }

    /// <summary>JA1011: a consequence that needs a proactive task refuses the reactive types, whatever else the strategy says.</summary>
    [Theory]
    [InlineData("RunToFailure", "Safety", "Run-to-failure is not permitted")]
    [InlineData("RunToFailure", "Environmental", "Run-to-failure is not permitted")]
    [InlineData("RunToFailure", "Hidden", "Run-to-failure is not permitted")]
    [InlineData("Corrective", "Safety", "A corrective-only strategy is not permitted")]
    [InlineData("Corrective", "Hidden", "A corrective-only strategy is not permitted")]
    [InlineData("RunToFailure", "Operational", null)]
    [InlineData("Redesign", "Safety", null)]
    [InlineData("FailureFinding", "Safety", null)]
    public async Task Create_AReactiveTypeForAProactiveConsequence_IsRefused(string type, string consequence, string? text)
    {
        var env = await Env(nameof(Create_AReactiveTypeForAProactiveConsequence_IsRefused) + type + consequence);
        var (classId, modeId) = await RcmTestFactory.SeedCatalogAsync(env.Ctx);

        var error = (await env.CreateAsync(RcmTestFactory.ValidInput(classId, modeId, type, consequence), RcmTestFactory.Actor(1))).Error;

        if (text is null) Assert.Null(error); else Assert.Contains(text, error);
    }

    [Fact]
    public async Task Create_ConditionBasedAndPreventive_NeedTheirParameterAndInterval()
    {
        var env = await Env(nameof(Create_ConditionBasedAndPreventive_NeedTheirParameterAndInterval));
        var (classId, modeId) = await RcmTestFactory.SeedCatalogAsync(env.Ctx);
        async Task<string?> Answer(string type, string consequence, Action<StrategyPost> change)
        {
            var input = RcmTestFactory.ValidInput(classId, modeId, type, consequence);
            change(input);
            return (await env.CreateAsync(input, RcmTestFactory.Actor(1))).Error;
        }

        Assert.Contains("A frequency or a default interval is required", await Answer("Preventive", "Operational", i => i.Frequency = null));
        Assert.Contains("The measured parameter is required", await Answer("CBM", "Operational", i => i.CbmParameter = null));
        Assert.Contains("An inspection interval (or frequency) is required", await Answer("Predictive", "Operational", i => { i.InspectionIntervalDays = null; i.Frequency = null; }));
        Assert.Contains("cannot exceed the P-F interval", await Answer("CBM", "Operational", i => { i.PfIntervalDays = 10; i.InspectionIntervalDays = 20; }));
        Assert.Contains("A corrective-only strategy is not permitted for a Environmental consequence", await Answer("Corrective", "Environmental", _ => { }));
        Assert.Contains("Run-to-failure is not permitted", await Answer("RunToFailure", "Operational", i => i.IsHiddenFailure = true));
        Assert.Null(await Answer("RunToFailure", "NonOperational", i => i.Frequency = null));
        Assert.Null(await Answer("CBM", "Hidden", i => { i.Frequency = null; i.PfIntervalDays = 60; }));
        Assert.True(env.Ctx.Set<MaintenanceStrategy>().AsNoTracking().Single(s => s.StrategyType == "CBM").IsHiddenFailure);   // the category Hidden is a hidden failure
    }

    [Fact]
    public async Task Create_FailureModeOfAnotherClass_IsRejected_ModeOfAncestorClass_IsAccepted()
    {
        var env = await Env(nameof(Create_FailureModeOfAnotherClass_IsRejected_ModeOfAncestorClass_IsAccepted));
        var (parentClass, parentMode) = await RcmTestFactory.SeedCatalogAsync(env.Ctx, "PARENT");
        var (otherClass, otherMode) = await RcmTestFactory.SeedCatalogAsync(env.Ctx, "OTHER");
        var child = new EquipmentClass { Code = "CHILD", Name = "Child", ParentEquipmentClassId = parentClass, IsActive = true };
        env.Ctx.Set<EquipmentClass>().Add(child);
        await env.Ctx.SaveChangesAsync();

        var mismatch = await env.CreateAsync(RcmTestFactory.ValidInput(child.EquipmentClassId, otherMode), RcmTestFactory.Actor(1));
        var inherited = await env.CreateAsync(RcmTestFactory.ValidInput(child.EquipmentClassId, parentMode), RcmTestFactory.Actor(1));

        Assert.True(Has(mismatch, "does not belong to the selected equipment class"));
        Assert.True(inherited.Success);
        _ = otherClass;
    }

    [Fact]
    public async Task Create_StoresTheIntervalOfTheFrequency_TheCalendarTrigger_AndAFamilyOfItsOwn()
    {
        var env = await Env(nameof(Create_StoresTheIntervalOfTheFrequency_TheCalendarTrigger_AndAFamilyOfItsOwn));
        var (classId, modeId) = await RcmTestFactory.SeedCatalogAsync(env.Ctx);
        var input = RcmTestFactory.ValidInput(classId, modeId);
        input.RecommendedTriggerType = null;
        input.Title = "  Greasing  ";

        Assert.True((await env.CreateAsync(input, RcmTestFactory.Actor(7))).Success);

        var s = env.Ctx.Set<MaintenanceStrategy>().AsNoTracking().Single();
        Assert.Equal((30, "Calendar", "Greasing", "Draft", 1, 7), (s.DefaultIntervalDays, s.RecommendedTriggerType, s.Title, s.Status, s.VersionNumber, s.AuthorEmployeeId));
        Assert.Equal("PUMP_T_LEAK", s.FailureModeCode);
        Assert.False(string.IsNullOrEmpty(Convert.ToString(s.FamilyId)));
    }

    [Fact]
    public async Task Create_Duplicate_IsRejectedWithVisibleError_AndAllowedAgainAfterRetirement()
    {
        var env = await Env(nameof(Create_Duplicate_IsRejectedWithVisibleError_AndAllowedAgainAfterRetirement));
        var (classId, modeId) = await RcmTestFactory.SeedCatalogAsync(env.Ctx);
        var actor = RcmTestFactory.Actor(1);

        var first = await env.CreateAsync(RcmTestFactory.ValidInput(classId, modeId), actor);
        var second = await env.CreateAsync(RcmTestFactory.ValidInput(classId, modeId), actor);
        var differentType = await env.CreateAsync(RcmTestFactory.ValidInput(classId, modeId, "Predictive"), actor);

        Assert.True(first.Success);
        Assert.True(Has(second, "with the same class, failure mode and type already exists"));
        Assert.True(differentType.Success);

        Assert.Null(await env.RetireAsync(first.Id!.Value, "obsolete", actor));
        var again = await env.CreateAsync(RcmTestFactory.ValidInput(classId, modeId), actor);
        Assert.True(again.Success);
    }

    // ---------- C10: edit with change history and concurrency ----------

    [Fact]
    public async Task EditDraft_UpdatesInPlace_AndRecordsBeforeAfterInHistory()
    {
        var env = await Env(nameof(EditDraft_UpdatesInPlace_AndRecordsBeforeAfterInHistory));
        var (classId, modeId) = await RcmTestFactory.SeedCatalogAsync(env.Ctx);
        var actor = RcmTestFactory.Actor(1, "alice");
        var id = (await env.CreateAsync(RcmTestFactory.ValidInput(classId, modeId), actor)).Id!.Value;

        var edit = RcmTestFactory.ValidInput(classId, modeId);
        edit.Justification = "Updated after reviewing the vendor service bulletin 2026-04.";
        var result = await env.UpdateAsync(id, edit, actor);

        Assert.True(result.Success);
        Assert.Equal(id, result.Id);
        Assert.Equal(1, await env.Ctx.Set<MaintenanceStrategy>().CountAsync()); // in place, no new row
        var history = await env.HistoryAsync(id);
        var edited = history.Single(h => h.Action == "Edited");
        Assert.Equal("alice", edited.ActorName);
        Assert.Contains("Justification:", edited.ChangesSummary);
        Assert.Contains("->", edited.ChangesSummary);
        Assert.Contains(history, h => h.Action == "Created");
    }

    [Fact]
    public async Task EditDraft_WithStaleRowVersion_ReturnsConcurrencyConflict_AndKeepsOtherUsersChange()
    {
        var env = await Env(nameof(EditDraft_WithStaleRowVersion_ReturnsConcurrencyConflict_AndKeepsOtherUsersChange));
        var (classId, modeId) = await RcmTestFactory.SeedCatalogAsync(env.Ctx);
        var actor = RcmTestFactory.Actor(1);
        var id = (await env.CreateAsync(RcmTestFactory.ValidInput(classId, modeId), actor)).Id!.Value;

        var row = env.Ctx.Set<MaintenanceStrategy>().Single();
        row.RowVersion = new byte[] { 0, 0, 0, 0, 0, 0, 0, 7 }; // the version of the row after the second user's change
        await env.Ctx.SaveChangesAsync();

        var stale = RcmTestFactory.ValidInput(classId, modeId);
        stale.Justification = "This edit was prepared from an outdated copy of the form.";
        stale.RowVersion = new byte[] { 0, 0, 0, 0, 0, 0, 0, 3 };
        var result = await env.UpdateAsync(id, stale, actor);

        Assert.True(Has(result, "was changed by another user"));
        Assert.Equal(RcmTestFactory.GoodJustification, env.Ctx.Set<MaintenanceStrategy>().AsNoTracking().Single().Justification);
    }

    [Fact]
    public async Task EditApprovedOrActive_CreatesNewDraftVersion_AndKeepsTheApprovedOneUnchanged()
    {
        var env = await Env(nameof(EditApprovedOrActive_CreatesNewDraftVersion_AndKeepsTheApprovedOneUnchanged));
        var (classId, modeId) = await RcmTestFactory.SeedCatalogAsync(env.Ctx);
        var v1 = await RcmTestFactory.CreateActiveStrategyAsync(env, classId, modeId);

        var edit = RcmTestFactory.ValidInput(classId, modeId);
        edit.Frequency = "Weekly";
        var result = await env.UpdateAsync(v1, edit, RcmTestFactory.Actor(1));

        Assert.True(result.Success);
        Assert.NotEqual(v1, result.Id);
        var old = await env.Ctx.Set<MaintenanceStrategy>().AsNoTracking().SingleAsync(x => x.MaintenanceStrategyId == v1);
        var next = await env.Ctx.Set<MaintenanceStrategy>().AsNoTracking().SingleAsync(x => x.MaintenanceStrategyId == result.Id);
        Assert.Equal(("Active", "Monthly", 1), (old.Status, old.Frequency, old.VersionNumber));
        Assert.Equal(("Draft", "Weekly", 2), (next.Status, next.Frequency, next.VersionNumber));
        Assert.Equal(old.FamilyId, next.FamilyId);
        Assert.Equal(v1, next.SupersedesStrategyId);

        var again = await env.UpdateAsync(v1, edit, RcmTestFactory.Actor(1)); // a second draft of the family
        Assert.True(Has(again, "draft or in-review version of this strategy already exists"));
    }

    [Fact]
    public async Task InReviewAndRetiredStrategies_CannotBeEdited()
    {
        var env = await Env(nameof(InReviewAndRetiredStrategies_CannotBeEdited));
        var (classId, modeId) = await RcmTestFactory.SeedCatalogAsync(env.Ctx);
        var actor = RcmTestFactory.Actor(1);
        var id = (await env.CreateAsync(RcmTestFactory.ValidInput(classId, modeId), actor)).Id!.Value;
        await env.SubmitAsync(id, actor);

        Assert.True(Has(await env.UpdateAsync(id, RcmTestFactory.ValidInput(classId, modeId), actor), "is under review and cannot be edited"));

        await env.ReviewAsync(id, false, "needs rework", RcmTestFactory.Actor(2));
        Assert.Null(await env.RetireAsync(id, null, actor));
        Assert.True(Has(await env.UpdateAsync(id, RcmTestFactory.ValidInput(classId, modeId), actor), "A strategy with status Retired cannot be edited."));
    }

    [Fact]
    public async Task Update_OfUnknownStrategy_ReturnsNotFoundCode()
    {
        var env = await Env(nameof(Update_OfUnknownStrategy_ReturnsNotFoundCode));
        var result = await env.UpdateAsync(424242, new StrategyPost(), RcmTestFactory.Actor(1));
        Assert.True(Has(result, "The strategy was not found."));
    }

    // ---------- C11: workflow + separation of duties ----------

    [Fact]
    public async Task Workflow_DraftToActive_WithIndependentReviewer_Succeeds()
    {
        var env = await Env(nameof(Workflow_DraftToActive_WithIndependentReviewer_Succeeds));
        var (classId, modeId) = await RcmTestFactory.SeedCatalogAsync(env.Ctx);

        var id = await RcmTestFactory.CreateActiveStrategyAsync(env, classId, modeId);

        var s = await env.Ctx.Set<MaintenanceStrategy>().AsNoTracking().SingleAsync(x => x.MaintenanceStrategyId == id);
        Assert.Equal("Active", s.Status);
        Assert.Equal(2, s.ApprovedByEmployeeId);
        Assert.NotNull(s.ApprovedAt);
        var actions = (await env.HistoryAsync(id)).Select(h => h.Action).ToList();
        Assert.Equal(new[] { "Created", "Submitted", "Approved", "Activated" }, actions.AsEnumerable().Reverse());
    }

    [Fact]
    public async Task Author_CannotApproveOwnStrategy_AndSubmitterCannotEither()
    {
        var env = await Env(nameof(Author_CannotApproveOwnStrategy_AndSubmitterCannotEither));
        var (classId, modeId) = await RcmTestFactory.SeedCatalogAsync(env.Ctx);
        var author = RcmTestFactory.Actor(1, "author");
        var submitter = RcmTestFactory.Actor(3, "submitter");
        var id = (await env.CreateAsync(RcmTestFactory.ValidInput(classId, modeId), author)).Id!.Value;
        await env.SubmitAsync(id, submitter);

        Assert.True(Has(await env.ReviewAsync(id, true, null, author), "Separation of duties"));
        Assert.True(Has(await env.ReviewAsync(id, true, null, submitter), "Separation of duties"));
        Assert.Equal("InReview", env.Ctx.Set<MaintenanceStrategy>().AsNoTracking().Single().Status);

        Assert.Null(await env.ReviewAsync(id, true, null, RcmTestFactory.Actor(2, "reviewer")));
    }

    [Fact]
    public async Task Reject_RequiresComment_AndReturnsStrategyToDraft()
    {
        var env = await Env(nameof(Reject_RequiresComment_AndReturnsStrategyToDraft));
        var (classId, modeId) = await RcmTestFactory.SeedCatalogAsync(env.Ctx);
        var author = RcmTestFactory.Actor(1);
        var id = (await env.CreateAsync(RcmTestFactory.ValidInput(classId, modeId), author)).Id!.Value;
        await env.SubmitAsync(id, author);

        Assert.True(Has(await env.ReviewAsync(id, false, "  ", RcmTestFactory.Actor(2)), "A comment is required when rejecting."));
        var rejected = await env.ReviewAsync(id, false, "Justification is not convincing.", RcmTestFactory.Actor(2));

        Assert.Null(rejected);
        Assert.Equal("Draft", env.Ctx.Set<MaintenanceStrategy>().AsNoTracking().Single().Status);
        Assert.Contains((await env.HistoryAsync(id)), h => h.Action == "Rejected" && h.Comment == "Justification is not convincing.");
    }

    [Fact]
    public async Task WorkflowEngineRefusal_IsReportedAsError_AndStatusDoesNotAdvance()
    {
        var env = await Env(nameof(WorkflowEngineRefusal_IsReportedAsError_AndStatusDoesNotAdvance));
        var (classId, modeId) = await RcmTestFactory.SeedCatalogAsync(env.Ctx);
        var author = RcmTestFactory.Actor(1);
        var id = (await env.CreateAsync(RcmTestFactory.ValidInput(classId, modeId), author)).Id!.Value;

        var book = InMemoryFlowBook.For(env.Ctx);
        book.Start(ShippedFlows.MaintenanceStrategy, id, "strategyreview", 1);   // a review that still runs
        Assert.True(Has(await env.SubmitAsync(id, author), "already running"));
        Assert.Equal("Draft", env.Ctx.Set<MaintenanceStrategy>().AsNoTracking().Single().Status);

        book.Take(ShippedFlows.MaintenanceStrategy, id, "reject", "strategyreview", "rejected", 2, "Not yet.");
        Assert.Null(await env.SubmitAsync(id, author));
        Assert.NotNull(await env.ReviewAsync(id, true, null, RcmTestFactory.Actor(2, "viewer", "Viewer")));   // a role the step does not name
        Assert.Equal("InReview", env.Ctx.Set<MaintenanceStrategy>().AsNoTracking().Single().Status);
    }

    [Fact]
    public async Task InvalidTransitions_AreRejected()
    {
        var env = await Env(nameof(InvalidTransitions_AreRejected));
        var (classId, modeId) = await RcmTestFactory.SeedCatalogAsync(env.Ctx);
        var author = RcmTestFactory.Actor(1);
        var id = (await env.CreateAsync(RcmTestFactory.ValidInput(classId, modeId), author)).Id!.Value;

        Assert.True(Has(await env.ReviewAsync(id, true, null, RcmTestFactory.Actor(2)), "The transition from Draft to Approved is not allowed."));
        Assert.True(Has(await env.ActivateAsync(id, true, RcmTestFactory.Actor(2)), "The transition from Draft to Active is not allowed."));
    }

    // ---------- C12: versioning ----------

    [Fact]
    public async Task ActivatingNewVersion_SupersedesOld_MovesAssignments_AndFlagsPlansOnTheOldVersion()
    {
        var env = await Env(nameof(ActivatingNewVersion_SupersedesOld_MovesAssignments_AndFlagsPlansOnTheOldVersion));
        var (classId, modeId) = await RcmTestFactory.SeedCatalogAsync(env.Ctx);
        var v1 = await RcmTestFactory.CreateActiveStrategyAsync(env, classId, modeId);
        var tag = await RcmTestFactory.AddEquipmentAsync(env.Ctx, "P-1", classId);
        await env.AssignAsync(v1, new[] { tag.EquipmentId }, RcmTestFactory.Actor(5));
        var assignmentId = env.Ctx.Set<MaintenanceStrategyAssignment>().Single().MaintenanceStrategyAssignmentId;
        var jp = await RcmTestFactory.AddJobPlanAsync(env.Ctx);
        var plan = await env.AddPlanAsync(assignmentId, "Monthly lubrication P-1", 30, DateTime.Today.AddDays(5), jp.JobPlanId);

        var edit = RcmTestFactory.ValidInput(classId, modeId);
        edit.Frequency = "Weekly";
        var v2 = (await env.UpdateAsync(v1, edit, RcmTestFactory.Actor(1))).Id!.Value;
        await env.SubmitAsync(v2, RcmTestFactory.Actor(1));
        await env.ReviewAsync(v2, true, null, RcmTestFactory.Actor(2));
        var activated = await env.ActivateAsync(v2, move: true, RcmTestFactory.Actor(2));

        Assert.Null(activated);
        var moved = env.Ctx.Set<MaintenanceStrategyHistory>().AsNoTracking().Single(h => h.MaintenanceStrategyId == v2 && h.Action == "Assigned");
        Assert.Equal(("P-1 (moved from v1)", (int?)assignmentId, 2), (moved.Comment, moved.MaintenanceStrategyAssignmentId, moved.VersionNumber));
        Assert.Equal("-> v2", env.Ctx.Set<MaintenanceStrategyHistory>().AsNoTracking().Single(h => h.MaintenanceStrategyId == v1 && h.Action == "Superseded").Comment);
        Assert.Equal("Superseded", env.Ctx.Set<MaintenanceStrategy>().AsNoTracking().Single(x => x.MaintenanceStrategyId == v1).Status);
        Assert.Equal(v2, env.Ctx.Set<MaintenanceStrategyAssignment>().AsNoTracking().Single().MaintenanceStrategyId);

        var family = env.Ctx.Set<MaintenanceStrategy>().AsNoTracking().Single(x => x.MaintenanceStrategyId == v2).FamilyId;
        Assert.Equal(new[] { 1, 2 }, env.Ctx.Set<MaintenanceStrategy>().AsNoTracking().Where(x => x.FamilyId == family).Select(x => x.VersionNumber).OrderBy(x => x).ToArray());
        var usage = env.Ctx.Set<MaintenancePlan>().AsNoTracking().Single(p => p.MaintenancePlanId == plan.MaintenancePlanId);
        Assert.Equal(v1, usage.MaintenanceStrategyId); // the plan stays on version 1 while its assignment is on version 2: the source strategy-plans shows it as out of sync
        Assert.Equal(assignmentId, usage.MaintenanceStrategyAssignmentId);
    }

    [Fact]
    public async Task Activation_IsBlocked_WhenNewVersionTypeIsForbiddenForACriticalTagAlreadyAssigned()
    {
        var env = await Env(nameof(Activation_IsBlocked_WhenNewVersionTypeIsForbiddenForACriticalTagAlreadyAssigned));
        var (classId, modeId) = await RcmTestFactory.SeedCatalogAsync(env.Ctx);
        var v1 = await RcmTestFactory.CreateActiveStrategyAsync(env, classId, modeId);
        var tag = await RcmTestFactory.AddEquipmentAsync(env.Ctx, "P-A", classId);
        await RcmTestFactory.AddCriticalityAsync(env.Ctx, tag.EquipmentId, "A");
        await env.AssignAsync(v1, new[] { tag.EquipmentId }, RcmTestFactory.Actor(5));

        var edit = RcmTestFactory.ValidInput(classId, modeId, "RunToFailure");
        edit.Frequency = null;
        var v2 = (await env.UpdateAsync(v1, edit, RcmTestFactory.Actor(1))).Id!.Value;
        await env.SubmitAsync(v2, RcmTestFactory.Actor(1));
        await env.ReviewAsync(v2, true, null, RcmTestFactory.Actor(2));

        var activation = await env.ActivateAsync(v2, true, RcmTestFactory.Actor(2));

        Assert.True(Has(activation, "Class A (critical) equipment cannot use a RunToFailure strategy."));
        Assert.Equal("Active", env.Ctx.Set<MaintenanceStrategy>().AsNoTracking().Single(x => x.MaintenanceStrategyId == v1).Status);
    }

    // ---------- C13: retirement / audit ----------

    [Fact]
    public async Task Retire_ClosesAssignments_HidesStrategy_AndKeepsHistory()
    {
        var env = await Env(nameof(Retire_ClosesAssignments_HidesStrategy_AndKeepsHistory));
        var (classId, modeId) = await RcmTestFactory.SeedCatalogAsync(env.Ctx);
        var id = await RcmTestFactory.CreateActiveStrategyAsync(env, classId, modeId);
        var tag = await RcmTestFactory.AddEquipmentAsync(env.Ctx, "P-R", classId);
        await env.AssignAsync(id, new[] { tag.EquipmentId }, RcmTestFactory.Actor(5));

        var refused = await env.RetireAsync(id, "plant decommissioned", RcmTestFactory.Actor(2, "manager"));

        Assert.Null(refused);
        var s = env.Ctx.Set<MaintenanceStrategy>().AsNoTracking().Single();
        Assert.Equal(("Retired", false), (s.Status, s.IsActive));
        var a = env.Ctx.Set<MaintenanceStrategyAssignment>().AsNoTracking().Single();
        Assert.Equal(("Retired", false), (a.Status, a.IsActive));
        var retired = (await env.HistoryAsync(id)).First();
        Assert.Equal(("Retired", "manager", "plant decommissioned"), (retired.Action, retired.ActorName, retired.Comment));
        Assert.Equal("The strategy is already retired.", await env.RetireAsync(id, null, RcmTestFactory.Actor(2)));
        Assert.Equal(("Active", "Retired", (int?)2), (retired.FromStatus, retired.ToStatus, retired.ActorEmployeeId));
    }

    [Fact]
    public async Task EveryLifecycleStep_IsWrittenToHistory_WithActorAndTimestamp()
    {
        var env = await Env(nameof(EveryLifecycleStep_IsWrittenToHistory_WithActorAndTimestamp));
        var (classId, modeId) = await RcmTestFactory.SeedCatalogAsync(env.Ctx);
        var id = await RcmTestFactory.CreateActiveStrategyAsync(env, classId, modeId);

        var history = await env.HistoryAsync(id);

        Assert.Equal(4, history.Count);
        Assert.All(history, h => { Assert.False(string.IsNullOrEmpty(h.ActorName)); Assert.True(h.Timestamp > DateTime.Now.AddMinutes(-5)); });
    }

    [Fact]
    public async Task GlobalAuditLog_RecordsCreateEditApproveAndRetire_WithBeforeAfterAndUser()
    {
        var env = await Env(nameof(GlobalAuditLog_RecordsCreateEditApproveAndRetire_WithBeforeAfterAndUser));
        env.Ctx.CurrentUserName = "auditor";
        var (classId, modeId) = await RcmTestFactory.SeedCatalogAsync(env.Ctx);
        var id = await RcmTestFactory.CreateActiveStrategyAsync(env, classId, modeId);
        Assert.Null(await env.RetireAsync(id, null, RcmTestFactory.Actor(2)));

        var audit = await env.Ctx.AuditLogs.Where(a => a.EntityName == "MaintenanceStrategy").OrderBy(a => a.AuditLogId).ToListAsync();

        Assert.Contains(audit, a => a.Action == "Insert");
        var updates = audit.Where(a => a.Action == "Update").Select(a => a.ChangedFieldsSummary ?? "").ToList();
        Assert.Contains(updates, s => s.Contains("Status: Draft -> InReview"));
        Assert.Contains(updates, s => s.Contains("Status: InReview -> Approved"));
        Assert.Contains(updates, s => s.Contains("Status: Approved -> Active"));
        Assert.Contains(updates, s => s.Contains("Status: Active -> Retired") && s.Contains("IsActive: True -> False"));
        Assert.All(audit, a => Assert.Equal("auditor", a.UserName));
    }
}
