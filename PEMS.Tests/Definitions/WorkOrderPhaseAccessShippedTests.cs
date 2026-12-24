using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Common;
using PEMS.Application.Definitions;
using PEMS.Application.DTOs;
using PEMS.Application.Grids;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Seed;
using PEMS.Persistence.Services;
using PEMS.Persistence.Workflow;
using PEMS.Tests.Cmms;
using PEMS.Tests.TestSupport;
using PEMS.Web.Controllers;
using PEMS.Web.Definitions;
using PEMS.Web.Functions.Work;
using Xunit.Abstractions;

namespace PEMS.Tests.Definitions;

/// <summary>The documented table of the work order, written as literals (not read from the definition): what each phase lets a user do with each part.</summary>
internal static class WorkOrderMatrix
{
    public static readonly IReadOnlyList<string> Phases =
        ["Created", "Planning", "Preparation", "OperationsIssue", "Released", "Execution", "OnHold", "Completion", "Verification", "FinalApproval", "Closed", "Cancelled", "Rejected"];

    public static readonly IReadOnlyList<string> Parts =
        ["RequiredSkills", "RequiredMaterials", "Crew", "Labor", "SpareParts", "DisciplineReview", "ResponsibleDiscipline", "ExecutorAssignment", "Schedule", "JobPlanTasks"];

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

    public static PhaseLevel Level(string part, string phase)
        => Expected[part][Phases.ToList().IndexOf(phase)] switch { 'H' => PhaseLevel.Hidden, 'R' => PhaseLevel.Read, 'E' => PhaseLevel.Edit, _ => PhaseLevel.Correct };

    public static string Permission(string part) => part switch { "ResponsibleDiscipline" => "WorkOrder.Plan", "ExecutorAssignment" or "Schedule" => "WorkOrder.Assign", _ => "WorkOrder.Edit" };
}

/// <summary>
/// H25/H26: ماتریس واحد «بخش × فاز × مجوز» به‌صورت کد. این تست‌ها جدول مورد انتظار را به‌صورت لیترال (مستقل از پیاده‌سازی) می‌نویسند تا هر تغییر ناخواسته در سیاست
/// فوراً شکست بخورد، و ماتریس نهایی را در خروجی تست چاپ می‌کنند (برای گزارش نهایی).
/// کلیدها: H=Hidden, R=ReadOnly, E=Editable, C=Correctable.
/// </summary>
public class WorkOrderPhaseAccessShippedMatrixTests
{
    private readonly ITestOutputHelper _out;
    public WorkOrderPhaseAccessShippedMatrixTests(ITestOutputHelper output) => _out = output;

    private static readonly RecordPhaseAccess Shipped = ShippedPhaseAccess.Definition();
    private static PhasePart Part(string key) => Shipped.Parts[key];
    private static RecordPhase Phase(string key) => Shipped.Phases.Single(p => p.Key == key);

    private static PhaseLevel Parse(char c) => c switch { 'H' => PhaseLevel.Hidden, 'R' => PhaseLevel.Read, 'E' => PhaseLevel.Edit, _ => PhaseLevel.Correct };

    public static IEnumerable<object[]> Cells()
    {
        foreach (var section in WorkOrderMatrix.Parts)
            for (var i = 0; i < WorkOrderMatrix.Phases.Count; i++)
                yield return new object[] { section, WorkOrderMatrix.Phases[i], WorkOrderMatrix.Expected[section][i] };
    }

    [Theory]
    [MemberData(nameof(Cells))]
    public void Access_matrix_matches_the_documented_table(string section, string phase, char expected)
        => Assert.Equal(Parse(expected), Part(section).In(phase));

    public static IEnumerable<object[]> Decisions()
    {
        foreach (var section in WorkOrderMatrix.Parts)
            foreach (var phase in WorkOrderMatrix.Phases)
                foreach (var action in RecordPhaseAccess.Actions)
                    foreach (var hasPerm in new[] { true, false })
                        foreach (var hasCorrection in new[] { true, false })
                            foreach (var reason in new string?[] { null, "  ", "fix typo" })
                                yield return new object[] { section, action, phase, hasPerm, hasCorrection, reason! };
    }

    /// <summary>ماتریس پارامتریک کامل (بخش × عمل × فاز × مجوز × مجوز اصلاح × دلیل): قواعد ناوردا در هر سلول.</summary>
    [Theory]
    [MemberData(nameof(Decisions))]
    public void Decide_never_allows_what_the_matrix_forbids_and_always_explains_a_denial(string section, string action, string phase, bool hasPerm, bool hasCorrection, string? reason)
    {
        var access = Part(section).In(phase);
        var d = Shipped.Decide(Part(section), Phase(phase), hasPerm, hasCorrection, reason);
        var terminal = phase is "Closed" or "Cancelled" or "Rejected";

        if (d.Allowed)
        {
            Assert.True(access is PhaseLevel.Edit or PhaseLevel.Correct, $"{section}/{phase} allowed although access is {access}");
            Assert.True(hasPerm, $"{action}: allowed without the section permission");
            Assert.False(terminal, "a terminal Work Order must never accept child changes");
            if (access == PhaseLevel.Correct)
            {
                Assert.True(hasCorrection, "correction allowed without the correction permission");
                Assert.False(string.IsNullOrWhiteSpace(reason), "correction allowed without a reason");
            }
            return;
        }

        // هر ردی پیام مشخص فارسی و انگلیسی دارد (هرگز خالی/بی‌صدا)
        Assert.False(string.IsNullOrWhiteSpace(d.Message.Fa));
        Assert.False(string.IsNullOrWhiteSpace(d.Message.En));
        Assert.NotEqual("Allowed", d.Code);

        // و برعکس: هرچه ماتریس + مجوز اجازه می‌دهد باید مجاز باشد (رد بی‌دلیل ممنوع)
        if (access == PhaseLevel.Edit) Assert.False(hasPerm, "denied although editable and permitted");
        if (access == PhaseLevel.Correct) Assert.False(hasPerm && hasCorrection && !string.IsNullOrWhiteSpace(reason), "denied although a valid correction");
        if (terminal) Assert.True(d.Code is "WorkOrderImmutable" or "SectionNotAvailable", $"terminal phase code was {d.Code}");
    }

    [Theory]
    [InlineData("Closed")]
    [InlineData("Cancelled")]
    public void Terminal_work_orders_are_immutable_in_every_section_for_every_user(string phase)
    {
        foreach (var section in WorkOrderMatrix.Parts)
            foreach (var action in RecordPhaseAccess.Actions)
            {
                var d = Shipped.Decide(Part(section), Phase(phase), true, true, "any reason");
                Assert.False(d.Allowed);
                Assert.Equal("WorkOrderImmutable", d.Code);
                Assert.False(Shipped.ShowsControls(Part(section), Phase(phase), true, true));
            }
    }

    [Fact]
    public void Controls_are_shown_only_when_the_server_would_accept_the_post()
    {
        // «هرگز فرمی نشان نده که سرور رد می‌کند»: ShowsControls باید با Decide (بدون الزام دلیل) هم‌ارز باشد
        foreach (var section in WorkOrderMatrix.Parts)
            foreach (var phase in WorkOrderMatrix.Phases)
                foreach (var hasPerm in new[] { true, false })
                    foreach (var hasCorrection in new[] { true, false })
                    {
                        var shown = Shipped.ShowsControls(Part(section), Phase(phase), hasPerm, hasCorrection);
                        var accepted = Shipped.Decide(Part(section), Phase(phase), hasPerm, hasCorrection, "reason").Allowed;
                        Assert.Equal(accepted, shown);
                    }
    }

    [Theory]
    [InlineData("Closed", null, "Closed")]
    [InlineData("Cancelled", null, "Cancelled")]
    [InlineData("Rejected", null, "Rejected")]
    [InlineData("Open", "Created", "Created")]
    [InlineData("Open", "Maintenance Planning", "Planning")]
    [InlineData("Assigned", "Preparation / Assignment", "Preparation")]
    [InlineData("Assigned", "Operations Issue / Release", "OperationsIssue")]
    [InlineData("Assigned", "Released / Execution Authorized", "Released")]
    [InlineData("InProgress", "In Execution", "Execution")]
    [InlineData("OnHold", "On Hold", "OnHold")]
    [InlineData("Completed", "Completion", "Completion")]
    [InlineData("Completed", "Originating-Discipline Verification", "Verification")]
    [InlineData("Completed", "Final Approval", "FinalApproval")]
    [InlineData("Closed", "Final Approval", "Closed")]       // وضعیت پایانی بر نام مرحله مقدم است
    [InlineData("InProgress", null, "Execution")]            // Legacy بدون Instance
    [InlineData("Open", null, "Created")]
    public void Phase_is_resolved_from_status_and_stage(string status, string? stage, string expected)
        => Assert.Equal(expected, Shipped.Resolve(status, stage).Key);

    [Fact]
    public void Planning_and_assignment_sections_require_their_workflow_task_permissions()
    {
        Assert.Equal("WorkOrder.Plan", Part("ResponsibleDiscipline").Permission);
        Assert.Equal("WorkOrder.Assign", Part("ExecutorAssignment").Permission);
        Assert.Equal("WorkOrder.Assign", Part("Schedule").Permission);
        Assert.Equal("WorkOrder.Edit", Part("Labor").Permission);
        Assert.Equal("WorkOrder.Edit", Part("Crew").Permission);
    }

    [Fact]
    public void Print_the_final_policy_matrix()
    {
        var header = "Section".PadRight(24) + string.Join(" ", WorkOrderMatrix.Phases.Select(p => p[..3]));
        _out.WriteLine(header);
        foreach (var section in WorkOrderMatrix.Parts)
            _out.WriteLine(section.PadRight(24) + string.Join("   ", WorkOrderMatrix.Phases.Select(p => Part(section).In(p).ToString()[0])));
    }

    [Fact]
    public void The_model_has_the_phases_and_the_parts_of_the_table_in_their_order()
    {
        Assert.Equal(WorkOrderMatrix.Phases, Shipped.Phases.Select(p => p.Key));
        Assert.Equal(WorkOrderMatrix.Parts, Shipped.Parts.Keys);
        Assert.Equal(["Closed", "Cancelled", "Rejected"], Shipped.Phases.Where(p => p.Final).Select(p => p.Key));
        Assert.All(WorkOrderMatrix.Parts, p => Assert.Equal(WorkOrderMatrix.Permission(p), Part(p).Permission));
        Assert.Equal("WorkOrder.CorrectActuals", Shipped.CorrectPermission);
        var reopen = Assert.Single(Shipped.Flags);
        Assert.Equal(("canReopen", "WorkOrder.Reopen", "Closed"), (reopen.Key, reopen.Value.Permission, Assert.Single(reopen.Value.Phases)));
        Assert.Equal(WorkOrderWorkflow.LifecycleKey(42), Shipped.InstanceKey!.Replace("{id}", "42"));   // the instance the lifecycle service starts
    }

    [Theory]
    [InlineData("Whatever", null, "Created")]                                  // an unknown status, no stage: the first phase
    [InlineData("Whatever", "Some other stage", "Created")]
    [InlineData("InProgress", "Some other stage", "Execution")]                // a stage nobody names: the status decides
    [InlineData("Assigned", "released to the field", "Released")]              // the text a stage starts with, in any case
    [InlineData("Open", "created", "Created")]
    [InlineData("InProgress", "completion", "Execution")]                      // an exact stage is read with its case
    [InlineData(null, "On Hold", "OnHold")]
    [InlineData("Assigned", null, "Preparation")]
    [InlineData("OnHold", null, "OnHold")]
    [InlineData("Completed", "", "Completion")]
    public void The_order_of_the_phase_rules_is_the_old_one(string? status, string? stage, string expected)
        => Assert.Equal(expected, Shipped.Resolve(status, stage).Key);

    // the old texts, letter by letter
    [Theory]
    [InlineData("Labor", "Created", true, true, "r", "SectionNotAvailable", 400, "The \"Labor (actual hours)\" section is not available at this stage (Created).",
        "بخش «ساعت‌کار واقعی» در این مرحله (Work Order ایجاد‌شده) در دسترس نیست.")]
    [InlineData("Crew", "Closed", true, true, "r", "WorkOrderImmutable", 400,
        "The Work Order is Closed and immutable; \"Crew\" is read-only. It must be reopened (with permission and a reason) before it can change.",
        "Work Order بسته‌شده است و تغییرناپذیر است؛ «Crew» فقط‌خواندنی است. برای تغییر باید ابتدا با مجوز و دلیل «بازگشایی» شود.")]
    [InlineData("Schedule", "Execution", true, true, "r", "SectionReadOnly", 400, "\"Planned schedule\" is read-only at the \"In Execution\" stage.",
        "«زمان‌بندی برنامه‌ریزی‌شده» در مرحله‌ی «در حال اجرا» فقط‌خواندنی است.")]
    [InlineData("ResponsibleDiscipline", "Planning", false, true, "r", "MissingPermission", 403, "Permission WorkOrder.Plan is required.", "مجوز WorkOrder.Plan لازم است.")]
    [InlineData("SpareParts", "Verification", true, false, "r", "MissingCorrectionPermission", 403, "Correcting data after execution requires permission WorkOrder.CorrectActuals.",
        "اصلاح پس از اتمام اجرا نیازمند مجوز WorkOrder.CorrectActuals است.")]
    [InlineData("SpareParts", "Completion", true, true, " ", "ReasonRequired", 400, "A reason is required for a correction.", "ثبت دلیل برای اصلاح الزامی است.")]
    public void Each_refusal_has_the_old_code_status_and_texts(string part, string phase, bool permission, bool correction, string reason, string code, int http, string en, string fa)
    {
        var d = Shipped.Decide(Part(part), Phase(phase), permission, correction, reason);
        Assert.Equal((false, code, http, en, fa), (d.Allowed, d.Code, d.HttpStatus, d.Message.En, d.Message.Fa));
    }

    [Theory]
    [InlineData("Created", "Created", "ایجاد‌شده")]
    [InlineData("Planning", "Maintenance Planning", "برنامه‌ریزی نگهداری")]
    [InlineData("Preparation", "Preparation / Assignment", "آماده‌سازی / تخصیص")]
    [InlineData("OperationsIssue", "Operations Issue", "صدور توسط عملیات")]
    [InlineData("Released", "Released", "آزادشده")]
    [InlineData("Execution", "In Execution", "در حال اجرا")]
    [InlineData("OnHold", "On Hold", "متوقف")]
    [InlineData("Completion", "Completion", "تکمیل")]
    [InlineData("Verification", "Verification", "تأیید")]
    [InlineData("FinalApproval", "Final Approval", "تصویب نهایی")]
    [InlineData("Closed", "Closed", "بسته‌شده")]
    [InlineData("Cancelled", "Cancelled", "لغوشده")]
    [InlineData("Rejected", "Rejected", "ردشده")]
    [InlineData("RequiredSkills", "Required Skills", "مهارت‌های موردنیاز")]
    [InlineData("RequiredMaterials", "Required Materials", "متریال موردنیاز")]
    [InlineData("Crew", "Crew", "Crew")]
    [InlineData("Labor", "Labor (actual hours)", "ساعت‌کار واقعی")]
    [InlineData("SpareParts", "Spare Parts Used", "قطعات مصرفی")]
    [InlineData("DisciplineReview", "Multi-discipline review", "بازبینی چند-دیسیپلینه")]
    [InlineData("ResponsibleDiscipline", "Responsible discipline", "دیسیپلین مسئول")]
    [InlineData("ExecutorAssignment", "Executor assignment", "تخصیص مجری")]
    [InlineData("Schedule", "Planned schedule", "زمان‌بندی برنامه‌ریزی‌شده")]
    [InlineData("JobPlanTasks", "Job plan tasks", "چک‌لیست کار")]
    public void Each_part_and_phase_has_the_old_title(string key, string en, string fa)
    {
        var title = Shipped.Parts.TryGetValue(key, out var part) ? part.Title : Phase(key).Title;
        Assert.Equal((en, fa), (title.En, title.Fa));
    }
}

/// <summary>
/// H25-H31 روی گردش‌کار واقعی (Seederهای واقعی، بدون Mock): فاز از مرحله‌ی واقعی گردش‌کار خوانده می‌شود، دروازه‌ی مشترک تصمیم می‌گیرد، و POSTهای مستقیم کنترلر
/// (همان مسیری که یک مهاجم/کاربر بدون UI می‌زند) برای هر عمل × فاز × (مجاز/غیرمجاز) سنجیده می‌شوند. همه چیز InMemory است؛ هیچ دیتایی در دیتابیس مشترک نمی‌ماند.
/// </summary>
public class WorkOrderPhaseAccessShippedTests : WorkOrderGovernanceTestBase
{
    private const string Model = ShippedPhaseAccess.WorkOrder;
    private readonly IRecordPhaseAccess _guard;

    public WorkOrderPhaseAccessShippedTests()
    {
        WorkOrderReopenPermissionSeeder.EnsureAsync(Ctx).GetAwaiter().GetResult();
        _guard = PhaseAccess;
    }

    private static PhaseCaller Caller(WorkOrderActor a) => new(null, "tester", a.EmployeeId, a.Roles, "10.0.0.9");

    // مجاز = داشتن مجوز لازم همان بخش؛ سرگروه دیسیپلین: Edit + Assign + CorrectActuals؛ برنامه‌ریز: Plan
    private WorkOrderActor Authorized(string s) => s == "ResponsibleDiscipline" ? Planner : DisciplineHead;
    // غیرمجاز = نقشی که مجوز لازم آن بخش را ندارد (Creator: Create/Plan/Prepare بدون Edit/Assign؛ Executor: Edit/Execute بدون Plan)
    private WorkOrderActor Unauthorized(string s) => s == "ResponsibleDiscipline" ? Executor : Creator;

    // ---- ساخت Work Order در هر فاز واقعی ----------------------------------------------------------------------------------
    private async Task<(string Phase, int Id)[]> BuildAllPhasesAsync()
    {
        var list = new List<(string, int)>();

        var created = await CreateAsync(); list.Add(("Created", created));

        var planning = await CreateAsync(); await Do(planning, "Approve", Creator); list.Add(("Planning", planning));

        var prep = await CreateAsync(); await PlanAsync(prep); list.Add(("Preparation", prep));

        var issue = await CreateAsync(); await PlanAsync(issue);
        Assert.True((await AssignExecutorAsync(issue, null, Executor.EmployeeId, DisciplineHead)).Success);
        await Do(issue, "Approve", Planner); list.Add(("OperationsIssue", issue));

        var released = await CreateAsync(); await PlanAsync(released);
        Assert.True((await AssignExecutorAsync(released, null, Executor.EmployeeId, DisciplineHead)).Success);
        await Do(released, "Approve", Planner); await Do(released, "Approve", Ops); list.Add(("Released", released));

        var exec = await CreateAsync("Corrective"); await RunToInProgressAsync(exec); list.Add(("Execution", exec));

        var hold = await CreateAsync(); await RunToInProgressAsync(hold); await Do(hold, "Hold", DisciplineHead); list.Add(("OnHold", hold));

        var completion = await CreateAsync("Corrective"); await RunToInProgressAsync(completion);
        await Do(completion, "Approve", Executor, null, Data()); list.Add(("Completion", completion));

        var verification = await CreateAsync("Corrective"); await RunToVerificationAsync(verification); list.Add(("Verification", verification));

        var finalApproval = await CreateAsync("Corrective"); await RunToVerificationAsync(finalApproval); await Do(finalApproval, "Approve", Verifier);
        list.Add(("FinalApproval", finalApproval));

        var closed = await CreateAsync("Corrective"); await RunToVerificationAsync(closed); await Do(closed, "Approve", Verifier); await Do(closed, "Approve", Approver);
        list.Add(("Closed", closed));

        var cancelled = await CreateAsync(); await RunToInProgressAsync(cancelled); await Do(cancelled, "Cancel", Manager); list.Add(("Cancelled", cancelled));

        var rejected = await CreateAsync(); await Do(rejected, "Approve", Creator); await Do(rejected, "Reject", Planner); list.Add(("Rejected", rejected));

        return list.ToArray();
    }

    [Fact]
    public async Task Phase_is_read_from_the_real_workflow_stage_for_every_lifecycle_step()
    {
        foreach (var (phase, id) in await BuildAllPhasesAsync())
        {
            var page = await _guard.PageAsync(Model, id, Manager.Roles);
            Assert.NotNull(page);
            Assert.Equal(phase, page!.Phase.Key);
        }
    }

    [Fact]
    public async Task Guard_decisions_for_every_section_and_phase_match_the_matrix_for_authorized_and_unauthorized_users()
    {
        var phases = await BuildAllPhasesAsync();
        var checkedCells = 0;

        foreach (var (phase, id) in phases)
            foreach (var section in WorkOrderMatrix.Parts)
            {
                var access = WorkOrderMatrix.Level(section, phase);

                // مجاز + دلیل
                var ok = await _guard.AuthorizeAsync(Model, id, section, "Add", Caller(Authorized(section)), "documented reason");
                var shouldAllow = access is PhaseLevel.Edit or PhaseLevel.Correct;
                Assert.True(shouldAllow == ok.Allowed, $"{section} @ {phase}: expected allowed={shouldAllow}, got {ok.Allowed} ({ok.Code})");

                if (!shouldAllow)
                {
                    Assert.Contains(ok.Code, new[] { "SectionNotAvailable", "SectionReadOnly", "WorkOrderImmutable" });
                    Assert.Equal(400, ok.HttpStatus);
                    Assert.False(string.IsNullOrWhiteSpace(ok.Message.Fa)); Assert.False(string.IsNullOrWhiteSpace(ok.Message.En));
                }

                // Correctable بدون دلیل → رد با ReasonRequired
                if (access == PhaseLevel.Correct)
                {
                    var noReason = await _guard.AuthorizeAsync(Model, id, section, "Add", Caller(Authorized(section)), null);
                    Assert.False(noReason.Allowed); Assert.Equal("ReasonRequired", noReason.Code); Assert.Equal(400, noReason.HttpStatus);
                }

                // غیرمجاز: هرگز مجاز نیست؛ در بخش‌های قابل‌ویرایش دلیلش «مجوز» و HTTP 403 است
                var denied = await _guard.AuthorizeAsync(Model, id, section, "Add", Caller(Unauthorized(section)), "documented reason");
                Assert.False(denied.Allowed, $"{section} @ {phase}: unauthorized user was allowed");
                if (access is PhaseLevel.Edit or PhaseLevel.Correct)
                {
                    Assert.Equal("MissingPermission", denied.Code); Assert.Equal(403, denied.HttpStatus);
                    Assert.Contains(WorkOrderMatrix.Permission(section), denied.Message.En);
                }
                checkedCells++;
            }

        Assert.Equal(phases.Length * WorkOrderMatrix.Parts.Count, checkedCells);
    }

    [Fact]
    public async Task Correction_after_execution_needs_the_correction_permission_in_addition_to_edit()
    {
        var id = await CreateAsync("Corrective"); await RunToVerificationAsync(id);
        // Executor دارای Edit است ولی CorrectActuals ندارد
        var denied = await _guard.AuthorizeAsync(Model, id, "Labor", "Add", Caller(Executor), "typo");
        Assert.False(denied.Allowed); Assert.Equal("MissingCorrectionPermission", denied.Code); Assert.Equal(403, denied.HttpStatus);
        Assert.Contains("WorkOrder.CorrectActuals", denied.Message.En);

        var allowed = await _guard.AuthorizeAsync(Model, id, "Labor", "Add", Caller(DisciplineHead), "typo");
        Assert.True(allowed.Allowed);
    }

    [Fact]
    public async Task Denied_attempts_are_logged_and_attempts_on_finished_work_orders_become_security_events()
    {
        var phases = await BuildAllPhasesAsync();
        var closed = phases.Single(p => p.Phase == "Closed").Id;
        var created = phases.Single(p => p.Phase == "Created").Id;

        await _guard.AuthorizeAsync(Model, closed, "Crew", "Add", Caller(DisciplineHead), null, "CR-1");
        await _guard.AuthorizeAsync(Model, created, "Labor", "Add", Caller(DisciplineHead), null);       // بخش در دسترس نیست (غیر پایانی)
        await _guard.AuthorizeAsync(Model, created, "Crew", "Add", Caller(Creator), null);               // مجوز ندارد

        var logs = await Ctx.WorkOrderChangeLogs.AsNoTracking().Where(l => l.Outcome != "Allowed").OrderBy(l => l.WorkOrderChangeLogId).ToListAsync();   // the planning steps that built the phases log their own changes
        Assert.Equal(3, logs.Count);
        Assert.All(logs, l => { Assert.Equal("Denied", l.Outcome); Assert.NotNull(l.ChangedByEmployeeId); Assert.Equal("10.0.0.9", l.IpAddress); });

        var onClosed = logs[0];
        Assert.Equal(closed, onClosed.WorkOrderId); Assert.Equal("WorkOrderImmutable", onClosed.Code); Assert.True(onClosed.IsSecurityEvent);
        Assert.Equal("Closed", onClosed.WorkOrderStatus); Assert.Equal("CR-1", onClosed.RecordRef);

        Assert.False(logs[1].IsSecurityEvent);                 // ردِ قاعده‌ی فاز روی Work Order فعال: رویداد عملیاتی، نه امنیتی
        Assert.True(logs[2].IsSecurityEvent);                  // تلاش بدون مجوز: رویداد امنیتی
        Assert.Equal("MissingPermission", logs[2].Code);

        // و برای Work Order پایان‌یافته، ردی هم در AuthorizationAuditLog (منبع حقیقت رویدادهای امنیتی) ثبت می‌شود
        Assert.Contains(await Ctx.AuthorizationAuditLogs.AsNoTracking().ToListAsync(),
            a => a.ResourceName == "WorkOrder" && a.ActionName == "ChildMutation:Crew.Add" && a.ResourceId == closed.ToString());
    }

    [Fact]
    public async Task Unknown_work_order_is_404_and_never_throws()
    {
        var r = await _guard.AuthorizeAsync(Model, 987654, "Labor", "Add", Caller(DisciplineHead), "x");
        Assert.False(r.Allowed); Assert.Equal(404, r.HttpStatus);
        Assert.Null(await _guard.PageAsync(Model, 987654, DisciplineHead.Roles));
    }

    [Fact]
    public async Task Page_model_hides_controls_the_user_cannot_use_and_offers_reopen_only_with_permission()
    {
        var phases = await BuildAllPhasesAsync();
        var exec = phases.Single(p => p.Phase == "Execution").Id;
        var closed = phases.Single(p => p.Phase == "Closed").Id;

        var asExecutor = await _guard.PageAsync(Model, exec, Executor.Roles);
        Assert.True(asExecutor!.Shows("Labor")); Assert.True(asExecutor.Shows("SpareParts")); Assert.True(asExecutor.Shows("JobPlanTasks"));
        Assert.False(asExecutor.Shows("Crew"));                       // اجرا: Crew فقط‌خواندنی
        Assert.False(asExecutor.Shows("ExecutorAssignment"));        // و تخصیص/زمان‌بندی فقط در Preparation

        var asCreator = await _guard.PageAsync(Model, exec, Creator.Roles);       // بدون Edit
        Assert.False(asCreator!.Shows("Labor")); Assert.False(asCreator.Shows("SpareParts"));

        var closedAsManager = await _guard.PageAsync(Model, closed, Manager.Roles);
        Assert.True(closedAsManager!.Flag("canReopen"));
        Assert.All(WorkOrderMatrix.Parts, s => Assert.False(closedAsManager.Shows(s)));

        var closedAsExecutor = await _guard.PageAsync(Model, closed, Executor.Roles);
        Assert.False(closedAsExecutor!.Flag("canReopen"));
        Assert.False((await _guard.PageAsync(Model, exec, Manager.Roles))!.Flag("canReopen"));         // Reopen فقط برای Closed
    }

    // ==============================================================================================================
    //  POST مستقیم کنترلر: عمل × فاز × (مجاز / غیرمجاز) - هر عمل جهشی فرزند
    // ==============================================================================================================
    private WorkOrderController BuildController(WorkOrderActor who, bool ajax = false, int? userId = null)
    {
        var accessControl = AccessControl;
        var permissionService = new PermissionService(Ctx, accessControl);
        var currentUser = new FakeCurrentUserService { UserId = userId, UserName = "tester", Roles = who.Roles.ToList() };
        var controller = new WorkOrderController(Ctx, new WorkOrderReviewService(Ctx, new PEMS.WorkflowPlatform.Services.WorkflowRuntimeService(Ctx)), currentUser, permissionService,
            new WorkOrderLaborService(Ctx, accessControl), Svc, null!, null!, _guard).WithTempData();
        controller.ControllerContext.HttpContext.Connection.RemoteIpAddress = System.Net.IPAddress.Parse("10.0.0.9");
        if (ajax) controller.ControllerContext.HttpContext.Request.Headers["X-Requested-With"] = "XMLHttpRequest";
        return controller.As(this, who);
    }

    private int _seed;
    private async Task<(int SkillId, int MaterialId)> SeedCatalogAsync()
    {
        var skill = new Skill { Name = "Welding-" + (++_seed), IsActive = true };
        var material = new MaterialItem { MaterialCode = "MM-" + _seed, Description = "Seal", IsStockItem = true, IsActive = true };
        var wh = new Warehouse { Code = "WH-" + _seed, Name = "Main", IsActive = true };
        Ctx.Skills.Add(skill); Ctx.MaterialItems.Add(material); Ctx.Warehouses.Add(wh);
        await Ctx.SaveChangesAsync();
        Ctx.MaterialStocks.Add(new MaterialStock { MaterialItemId = material.MaterialItemId, WarehouseId = wh.WarehouseId, OnHandQuantity = 100, IsActive = true });
        await Ctx.SaveChangesAsync();
        return (skill.SkillId, material.MaterialItemId);
    }

    private sealed record Post(string Name, string Section, Func<WorkOrderController, int, Task<IActionResult>> Run, Func<int, Task<int>> Count, bool Converted = false);

    private List<Post> Posts((int SkillId, int MaterialId) c) => new()
    {
        new("AddRequiredSkill", "RequiredSkills", (ctl, id) => ctl.AddRequiredSkill(id, c.SkillId, "Basic", 2), id => Ctx.RequiredSkills.CountAsync(x => x.WorkOrderId == id), Converted: true),
        new("AddRequiredMaterial", "RequiredMaterials", (ctl, id) => ctl.AddRequiredMaterial(id, c.MaterialId, 3), id => Ctx.WorkOrderMaterials.CountAsync(x => x.WorkOrderId == id), Converted: true),
        new("AddSpareUsage", "SpareParts", (ctl, id) => ctl.AddSpareUsage(id, c.MaterialId, 1, 10, "reason"), id => Ctx.MaintenanceSpareUsages.CountAsync(x => x.WorkOrderId == id), Converted: true),
    };

    [Fact]
    public async Task Direct_posts_are_accepted_or_rejected_exactly_as_the_matrix_says_for_every_phase_and_never_500()
    {
        var phases = await BuildAllPhasesAsync();
        var catalog = await SeedCatalogAsync();
        var cells = 0;

        foreach (var post in Posts(catalog))
            foreach (var (phase, id) in phases)
            {
                var access = WorkOrderMatrix.Level(post.Section, phase);
                var mayChange = access is PhaseLevel.Edit or PhaseLevel.Correct;
                var before = await post.Count(id);

                // --- کاربر مجاز (Edit + CorrectActuals): فقط وقتی ماتریس اجازه می‌دهد داده تغییر می‌کند
                var result = await post.Run(BuildController(DisciplineHead), id);
                var after = await post.Count(id);
                if (mayChange)
                {
                    Assert.True(after == before + 1, $"{post.Name} @ {phase}: expected one new row, before={before} after={after}");
                    Assert.IsType<RedirectToActionResult>(result);
                }
                else
                {
                    Assert.True(after == before, $"{post.Name} @ {phase}: row was created although the section is {access}");
                    var redirect = Assert.IsType<RedirectToActionResult>(result);        // PRG + Toast، نه 500 و نه سکوت
                    Assert.Equal("Details", redirect.ActionName);
                }

                // --- همان POST به‌صورت AJAX: وضعیت واقعی HTTP 400 با بدنه‌ی JSON (در موارد رد)
                if (!mayChange && !post.Converted)      // converted posts are definitions: the JSON answer of the action host is covered by its own tests
                {
                    var ajax = await post.Run(BuildController(DisciplineHead, ajax: true), id);
                    var obj = Assert.IsType<ObjectResult>(ajax);
                    Assert.Equal(400, obj.StatusCode);
                    Assert.Equal(before, await post.Count(id));
                }

                // --- کاربر بدون مجوز: هرگز تغییری ایجاد نمی‌کند (Forbid یا 403)
                var unauthorized = BuildController(Creator);                      // Create/Plan/Prepare، بدون WorkOrder.Edit
                var denied = await post.Run(unauthorized, id);
                if (post.Converted) Assert.NotNull(unauthorized.TempData["Error"]);          // a definition refuses with a message (the operation permission), not a Forbid
                else Assert.IsType<ForbidResult>(denied);
                Assert.Equal(after, await post.Count(id));
                cells++;
            }

        Assert.Equal(Posts(catalog).Count * phases.Length, cells);
    }

    /// <summary>H27: بقیه‌ی POSTهای فرزند (حذف مهارت/متریال، برگشت قطعه، چک‌لیست، برنامه‌ریزی، تخصیص، زمان‌بندی) روی Created / In Execution / Completion / Verification / Closed.</summary>
    [Fact]
    public async Task Remaining_child_posts_are_rejected_with_a_message_and_change_nothing_in_the_phases_the_matrix_forbids()
    {
        var catalog = await SeedCatalogAsync();
        var created = await CreateAsync();
        var execution = await CreateAsync("Corrective"); await RunToInProgressAsync(execution);
        var completion = await CreateAsync("Corrective"); await RunToInProgressAsync(completion); await Do(completion, "Approve", Executor, null, Data());
        var verification = await CreateAsync("Corrective"); await RunToVerificationAsync(verification);
        var closed = await CreateAsync("Corrective"); await RunToVerificationAsync(closed); await Do(closed, "Approve", Verifier); await Do(closed, "Approve", Approver);

        var phases = new (string Phase, int Id)[] { ("Created", created), ("Execution", execution), ("Completion", completion), ("Verification", verification), ("Closed", closed) };
        var cells = 0;
        foreach (var (phase, id) in phases)
        {
            // داده‌ی فرزند موجود برای حذف/برگشت/چک‌لیست
            Ctx.RequiredSkills.Add(new RequiredSkill { WorkOrderId = id, SkillId = catalog.SkillId, CreatedDate = DateTime.Now });
            Ctx.WorkOrderMaterials.Add(new WorkOrderMaterial { WorkOrderId = id, MaterialItemId = catalog.MaterialId, RequiredQuantity = 1 });
            var task = new WorkOrderTask { WorkOrderId = id, TaskNumber = 1, Title = "T", IsCompleted = false };
            Ctx.WorkOrderTasks.Add(task);
            var usage = new MaintenanceSpareUsage { WorkOrderId = id, MaterialItemId = catalog.MaterialId, Quantity = 2, UnitCost = 10, TotalCost = 20, IsActive = true };
            Ctx.MaintenanceSpareUsages.Add(usage);
            await Ctx.SaveChangesAsync();
            var skillId = Ctx.RequiredSkills.Single(x => x.WorkOrderId == id).RequiredSkillId;
            var materialId = Ctx.WorkOrderMaterials.Single(x => x.WorkOrderId == id).WorkOrderMaterialId;

            var ctl = BuildController(DisciplineHead);
            var planner = BuildController(Planner);

            async Task Rejected(Func<Task<IActionResult>> post, Func<Task<bool>> unchanged, string name)
            {
                ctl.TempData.Clear(); planner.TempData.Clear();
                var r = await post();
                Assert.True(r is RedirectToActionResult, $"{name} @ {phase}: expected redirect, got {r.GetType().Name}");
                Assert.True(await unchanged(), $"{name} @ {phase}: data changed although the matrix forbids it");
                cells++;
            }

            var skillsOpen = WorkOrderMatrix.Level("RequiredSkills", phase) == PhaseLevel.Edit;
            if (!skillsOpen)
            {
                await Rejected(() => ctl.RemoveRequiredSkill(skillId, id), async () => await Ctx.RequiredSkills.AnyAsync(x => x.RequiredSkillId == skillId), "RemoveRequiredSkill");
                await Rejected(() => ctl.RemoveRequiredMaterial(materialId, id), async () => await Ctx.WorkOrderMaterials.AnyAsync(x => x.WorkOrderMaterialId == materialId), "RemoveRequiredMaterial");
                Assert.NotNull(ctl.TempData["Error"]);
            }
            else
            {
                await ctl.RemoveRequiredSkill(skillId, id); await ctl.RemoveRequiredMaterial(materialId, id);          // Created: مجاز
                Assert.False(await Ctx.RequiredSkills.AnyAsync(x => x.RequiredSkillId == skillId)); Assert.False(await Ctx.WorkOrderMaterials.AnyAsync(x => x.WorkOrderMaterialId == materialId));
            }

            var tasksOpen = phase == "Execution";
            if (!tasksOpen)
            {
                await Rejected(() => ctl.CompleteTask(task.WorkOrderTaskId, id), async () => !(await Ctx.WorkOrderTasks.AsNoTracking().SingleAsync(x => x.WorkOrderTaskId == task.WorkOrderTaskId)).IsCompleted, "CompleteTask");
                task.IsCompleted = true; await Ctx.SaveChangesAsync();
                await Rejected(() => ctl.ReopenTask(task.WorkOrderTaskId, id), async () => (await Ctx.WorkOrderTasks.AsNoTracking().SingleAsync(x => x.WorkOrderTaskId == task.WorkOrderTaskId)).IsCompleted, "ReopenTask");
            }
            else
            {
                await ctl.CompleteTask(task.WorkOrderTaskId, id);
                Assert.True((await Ctx.WorkOrderTasks.AsNoTracking().SingleAsync(x => x.WorkOrderTaskId == task.WorkOrderTaskId)).IsCompleted);
            }

            // برگشت قطعه: Editable فقط در Execution؛ در Completion/Verification اصلاح (با دلیل و مجوز) و در Closed ممنوع. بدون مبدأ Issue برگشت در سرویس رد می‌شود - فقط ممنوعیت فاز سنجیده می‌شود
            if (phase is "Created" or "Closed")
                await Rejected(() => ctl.ReturnSpareUsage(usage.MaintenanceSpareUsageId, id, 1, "reason"), async () => (await Ctx.MaintenanceSpareUsages.AsNoTracking().SingleAsync(x => x.MaintenanceSpareUsageId == usage.MaintenanceSpareUsageId)).ReturnedQuantity is null or 0, "ReturnSpareUsage");

            // برنامه‌ریزی / تخصیص / زمان‌بندی: فقط Planning/Preparation (دیسیپلین) و Preparation (تخصیص/زمان‌بندی)
            var woBefore = await Ctx.WorkOrders.AsNoTracking().SingleAsync(w => w.WorkOrderId == id);
            await Rejected(() => RunSectionActionAsync(planner, Planner, "work-order-set-planning", ("id", id.ToString()), ("responsibleDisciplineId", Elec.ToString())), async () => (await Ctx.WorkOrders.AsNoTracking().SingleAsync(w => w.WorkOrderId == id)).ResponsibleDisciplineId == woBefore.ResponsibleDisciplineId, "SetPlanning");
            await Rejected(() => RunSectionActionAsync(ctl, DisciplineHead, "work-order-assign-executor", ("id", id.ToString()), ("employeeId", Executor.EmployeeId.ToString())), async () => (await Ctx.WorkOrders.AsNoTracking().SingleAsync(w => w.WorkOrderId == id)).AssignedEmployeeId == woBefore.AssignedEmployeeId, "AssignExecutor");
            await Rejected(() => RunSectionActionAsync(ctl, DisciplineHead, "work-order-set-schedule", ("id", id.ToString()), ("plannedStart", DateTime.Today.ToString("O")), ("plannedFinish", DateTime.Today.AddDays(1).ToString("O"))), async () => (await Ctx.WorkOrders.AsNoTracking().SingleAsync(w => w.WorkOrderId == id)).PlannedStart == woBefore.PlannedStart, "SetSchedule");
            Assert.NotNull(ctl.TempData["Error"]);          // آخرین رد (SetSchedule) پیام مشخص دارد
        }
        Assert.True(cells >= 25, $"only {cells} rejected cells were exercised");

        // و در Closed هر رویداد امنیتی ثبت شده است
        Assert.True(await Ctx.WorkOrderChangeLogs.CountAsync(l => l.WorkOrderId == closed && l.Outcome == "Denied" && l.IsSecurityEvent) >= 6);
    }

    // SCRUM-1250: the crew writes are steps over the models organization.crew and organization.crew-member; the phase access is asked by the step phase.check and the change line is
    // written by phase.record. The steps of the shipped actions run here against the real guard; the record steps between them need SQL Server (converted, not verified here).
    private async Task<PEMS.Web.Definitions.ActionOutcome> RunGuardStepAsync(WorkOrderActor who, string action, int step, params (string Name, string? Value)[] values)
    {
        var userName = "section-" + who.EmployeeId;
        if (!await Ctx.Users.AnyAsync(u => u.UserName == userName))
        {
            Ctx.Users.Add(new ApplicationUser { UserName = userName, NormalizedUserName = userName.ToUpperInvariant(), EmployeeId = who.EmployeeId });
            await Ctx.SaveChangesAsync();
        }
        var node = PEMS.Tests.TestSupport.ShippedDefinitions.Payload("action", action)["parameters"]!["steps"]![step]!.AsObject();
        var scopes = new Microsoft.Extensions.DependencyInjection.ServiceCollection().AddSingleton(Ctx).AddSingleton<IRecordPhaseAccess>(_guard)
            .BuildServiceProvider().GetRequiredService<Microsoft.Extensions.DependencyInjection.IServiceScopeFactory>();
        PEMS.Web.Definitions.IActionHandler handler = node["handler"]!.GetValue<string>() == PEMS.Web.Definitions.PhaseCheckStep.HandlerKey
            ? new PEMS.Web.Definitions.PhaseCheckStep(scopes) : new PEMS.Web.Definitions.PhaseRecordStep(scopes);
        Assert.Equal(handler.Key, node["handler"]!.GetValue<string>());
        Assert.Empty(handler.ValidateParameters(node["parameters"] as System.Text.Json.Nodes.JsonObject));
        return await handler.ExecuteAsync(new PEMS.Web.Definitions.ActionInvocation(values.ToDictionary(v => v.Name, v => v.Value), "en", who.Roles.ToList(), userName,
            node["parameters"] as System.Text.Json.Nodes.JsonObject, "10.0.0.9", null), CancellationToken.None);
    }

    [Fact]
    public async Task Crew_action_is_refused_on_a_closed_work_order_with_the_policy_message_and_recorded_on_an_open_one()
    {
        var closed = await CreateAsync("Corrective"); await RunToVerificationAsync(closed); await Do(closed, "Approve", Verifier); await Do(closed, "Approve", Approver);

        var refused = await RunGuardStepAsync(DisciplineHead, "work-order-create-crew", 0, ("recordId", closed.ToString()), ("recordRef", "AUDITCREW"));

        Assert.False(refused.Ok);
        Assert.Contains("immutable", refused.FormError!.Resolve(new System.Globalization.CultureInfo("en")), StringComparison.OrdinalIgnoreCase);

        var open = await CreateAsync();
        Assert.True((await RunGuardStepAsync(DisciplineHead, "work-order-create-crew", 0, ("recordId", open.ToString()), ("recordRef", "OPENCREW"))).Ok);
        Assert.True((await RunGuardStepAsync(DisciplineHead, "work-order-create-crew", 2, ("recordId", open.ToString()), ("recordRef", "4711"), ("code", "OPENCREW"), ("name", "Open crew"))).Ok);
        var line = await Ctx.WorkOrderChangeLogs.SingleAsync(l => l.WorkOrderId == open && l.Outcome != "Denied" && l.RecordRef == "4711");      // the change line carries the id of the created crew
        Assert.Equal("Code=OPENCREW; Name=Open crew", line.AfterValue);

        // on the work order page the work order is required: without one the step refuses, it does not pass
        Assert.False((await RunGuardStepAsync(DisciplineHead, "work-order-create-crew", 0, ("recordId", null), ("recordRef", "X"))).Ok);
    }

    [Fact]
    public async Task Crew_on_a_closed_work_order_fails_through_the_crew_actions_too()
    {
        var closed = await CreateAsync("Corrective"); await RunToVerificationAsync(closed); await Do(closed, "Approve", Verifier); await Do(closed, "Approve", Approver);
        var open = await CreateAsync();
        var admin = Executor with { Roles = [SystemRoles.SystemAdmin] };   // SystemAdmin passes the crew permissions; the work order matrix (phase) holds for him too: the point of this test

        // a new crew, a new member and a member leaving, each on the closed work order: refused; on the open one: allowed; with no work order: not guarded
        foreach (var (action, step) in new[] { ("crew-create", 0), ("crew-add-member", 1), ("crew-remove-member", 2) })
        {
            Assert.False((await RunGuardStepAsync(admin, action, step, ("recordId", closed.ToString()), ("recordRef", "1"))).Ok);
            Assert.True((await RunGuardStepAsync(admin, action, step, ("recordId", open.ToString()), ("recordRef", "1"))).Ok);
            Assert.True((await RunGuardStepAsync(admin, action, step, ("recordId", null), ("recordRef", "1"))).Ok);
        }
        Assert.Equal(3, await Ctx.WorkOrderChangeLogs.CountAsync(l => l.WorkOrderId == closed && l.Outcome == "Denied" && l.Section == "Crew"));
    }

    [Fact]
    public void Crew_model_refuses_a_work_order_that_does_not_exist()
    {
        var field = PEMS.Tests.TestSupport.ShippedDefinitions.Payload("model", "organization.crew")["fields"]!.AsArray().Single(f => f!["slug"]!.GetValue<string>() == "work-order")!;

        Assert.Equal("entity:WorkOrder", field["target"]!.GetValue<string>());
        Assert.NotNull(field["mustExist"]!["message"]!["fa"]);
    }

    private async Task<int> SeedRateAsync(int employeeId, decimal rate = 100, decimal overtime = 150)
    {
        Ctx.EmployeeLaborRates.AddRange(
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
        var ctl = BuildController(Executor, userId: userId);

        await ctl.AddLaborEntry(id, Executor.EmployeeId!.Value, null, DateTime.Today, 4, 1, "weld", null);
        await ctl.AddSpareUsage(id, catalog.MaterialId, 2, 10, null);

        Assert.Single(Ctx.WorkOrderLabors.Where(l => l.WorkOrderId == id));
        var labor = Ctx.WorkOrderLabors.Single(l => l.WorkOrderId == id);
        Assert.Equal(100, labor.Rate); Assert.Equal(150, labor.OvertimeRate); Assert.Equal(4 * 100 + 1 * 150, labor.LaborCost);   // Snapshot نرخ
        Assert.Single(Ctx.MaintenanceSpareUsages.Where(s => s.WorkOrderId == id));

        var logs = await Ctx.WorkOrderChangeLogs.AsNoTracking().Where(l => l.WorkOrderId == id && l.Outcome == "Allowed" && l.Section != "ResponsibleDiscipline" && l.Section != "ExecutorAssignment").ToListAsync();   // without the planning of the arrangement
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
        var execCtl = BuildController(Executor, userId: await UserForAsync(Executor));
        await execCtl.AddLaborEntry(id, emp, null, DateTime.Today, 2, 0, null, null);
        var originalRate = Ctx.WorkOrderLabors.Single().Rate;

        // نرخ بعداً تغییر می‌کند؛ رکورد قبلی نباید عوض شود
        foreach (var r in Ctx.EmployeeLaborRates.ToList()) r.IsActive = false;
        Ctx.EmployeeLaborRates.Add(new EmployeeLaborRate { EmployeeId = emp, RateType = "Normal", Rate = 999, EffectiveFrom = DateTime.Today.AddDays(-1), IsActive = true });
        await Ctx.SaveChangesAsync();

        await Do(id, "Approve", Executor, null, Data()); await Do(id, "Approve", Executor);     // → Verification (وضعیت Completed)
        var corrector = BuildController(DisciplineHead, userId: userId);

        // بدون دلیل → رد؛ با دلیل → ثبت
        await corrector.AddLaborEntry(id, emp, null, DateTime.Today, 1, 0, "missed hour", null);
        Assert.Single(Ctx.WorkOrderLabors);
        Assert.Contains("reason", (string)corrector.TempData["Error"]!, StringComparison.OrdinalIgnoreCase);

        await corrector.AddLaborEntry(id, emp, null, DateTime.Today, 1, 0, "missed hour", "forgot to log the second shift");
        Assert.Equal(2, Ctx.WorkOrderLabors.Count());
        Assert.Equal(originalRate, Ctx.WorkOrderLabors.OrderBy(l => l.WorkOrderLaborId).First().Rate);          // رکورد قبلی دست‌نخورده
        Assert.Equal(999, Ctx.WorkOrderLabors.OrderBy(l => l.WorkOrderLaborId).Last().Rate);                    // نرخ جدید فقط برای ثبت جدید

        var log = await Ctx.WorkOrderChangeLogs.AsNoTracking().SingleAsync(l => l.Outcome == "Allowed" && l.Section == "Labor" && l.Reason != null);
        Assert.Equal("forgot to log the second shift", log.Reason); Assert.Equal("Completed", log.WorkOrderStatus);
        Assert.Equal("Originating-Discipline Verification", log.WorkflowStage); Assert.Equal(userId, log.ChangedByUserId);
    }

    [Fact]
    public async Task Cost_totals_are_frozen_after_close_and_all_closed_attempts_are_rejected_without_changing_money()
    {
        var id = await CreateAsync("Corrective"); await RunToInProgressAsync(id);
        var emp = Executor.EmployeeId!.Value; await SeedRateAsync(emp);
        var catalog = await SeedCatalogAsync();
        var execCtl = BuildController(Executor, userId: await UserForAsync(Executor));
        await execCtl.AddLaborEntry(id, emp, null, DateTime.Today, 3, 0, null, null);
        await execCtl.AddSpareUsage(id, catalog.MaterialId, 2, 25, null);
        await Do(id, "Approve", Executor, null, Data()); await Do(id, "Approve", Executor);
        await Do(id, "Approve", Verifier); await Do(id, "Approve", Approver);
        Assert.Equal("Closed", (await Wo(id)).Status);

        decimal Labor() => Ctx.WorkOrderLabors.AsNoTracking().Where(l => l.WorkOrderId == id).Sum(l => l.LaborCost);
        decimal Spares() => Ctx.MaintenanceSpareUsages.AsNoTracking().Where(s => s.WorkOrderId == id).Sum(s => s.TotalCost ?? 0);
        var history = await Ctx.MaintenanceHistories.AsNoTracking().SingleAsync(m => m.WorkOrderId == id);
        Assert.Equal(300 + 50, Labor() + Spares());
        Assert.Equal(Labor() + Spares(), history.Cost);                                                   // MaintenanceHistory = مجموع نهایی منجمد
        var frozenLabor = Labor(); var frozenSpares = Spares(); var frozenStock = Ctx.MaterialStocks.AsNoTracking().Sum(s => s.OnHandQuantity);

        // تلاش‌های متعدد روی WO بسته (کاربر مجاز و حتی دارای مجوز اصلاح)
        foreach (var who in new[] { DisciplineHead, Executor, Manager })
        {
            var ctl = BuildController(who, userId: await UserForAsync(who));
            await ctl.AddLaborEntry(id, emp, null, DateTime.Today, 5, 5, "late", "please");
            await ctl.AddSpareUsage(id, catalog.MaterialId, 1, 99, "please");
            await ctl.AddRequiredSkill(id, catalog.SkillId, null, null);
            await ctl.AddRequiredMaterial(id, catalog.MaterialId, 1);
        }
        await Assert.ThrowsAsync<Exception>(() => new WorkOrderLaborService(Ctx, AccessControl).AddLaborEntryAsync(id, emp, null, DateTime.Today, 1, 0, null, Executor, isCorrection: true));

        Assert.Equal(frozenLabor, Labor()); Assert.Equal(frozenSpares, Spares()); Assert.Equal(frozenStock, Ctx.MaterialStocks.AsNoTracking().Sum(s => s.OnHandQuantity));
        Assert.Equal(history.Cost, (await Ctx.MaintenanceHistories.AsNoTracking().SingleAsync(m => m.WorkOrderId == id)).Cost);
        Assert.Empty(Ctx.RequiredSkills.Where(x => x.WorkOrderId == id));
        Assert.True(await Ctx.WorkOrderChangeLogs.CountAsync(l => l.WorkOrderId == id && l.Outcome == "Denied" && l.IsSecurityEvent && l.WorkOrderStatus == "Closed") >= 8);   // Executor و DisciplineHead × ۴ عمل؛ Manager پیش از دروازه به‌خاطر نبود WorkOrder.Edit Forbid می‌شود
    }

    // SCRUM-554: an unknown or inactive material id is a message, not a foreign-key 500
    [Fact]
    public async Task Adding_an_unknown_or_inactive_material_gives_a_message_and_adds_nothing()
    {
        var id = await CreateAsync();
        var catalog = await SeedCatalogAsync();
        var inactive = new MaterialItem { MaterialCode = "MM-OFF-" + (++_seed), Description = "Old seal", IsStockItem = true, IsActive = false };
        Ctx.MaterialItems.Add(inactive);
        await Ctx.SaveChangesAsync();
        var ctl = BuildController(DisciplineHead);

        foreach (var bad in new[] { 999_999, inactive.MaterialItemId })
        {
            ctl.TempData.Clear();
            var result = Assert.IsType<RedirectToActionResult>(await ctl.AddRequiredMaterial(id, bad, 1));
            Assert.Equal("Details", result.ActionName);
            Assert.Equal("The material item was not found or is inactive.", ctl.TempData["Error"]);      // the service answers in the request language (a definition shows it as is)
        }
        Assert.Empty(Ctx.WorkOrderMaterials.Where(x => x.WorkOrderId == id));

        await ctl.AddRequiredMaterial(id, catalog.MaterialId, 1);   // a real item is still added
        Assert.Single(Ctx.WorkOrderMaterials.Where(x => x.WorkOrderId == id));
    }

    [Fact]
    public async Task Labor_and_spare_on_a_created_work_order_fail_with_a_specific_message()
    {
        var id = await CreateAsync();
        var catalog = await SeedCatalogAsync();
        var ctl = BuildController(DisciplineHead);

        await ctl.AddLaborEntry(id, Executor.EmployeeId!.Value, null, DateTime.Today, 2, 0, null, null);
        Assert.Contains("not available", (string)ctl.TempData["Error"]!, StringComparison.OrdinalIgnoreCase);
        ctl.TempData.Clear();
        await ctl.AddSpareUsage(id, catalog.MaterialId, 1, 5, null);
        Assert.Contains("not available", (string)ctl.TempData["Error"]!, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Ctx.WorkOrderLabors); Assert.Empty(Ctx.MaintenanceSpareUsages); Assert.Empty(Ctx.InventoryTransactions);
        Assert.Equal(100, Ctx.MaterialStocks.Single().OnHandQuantity);
    }

    [Fact]
    public async Task Removing_a_record_of_another_work_order_is_not_possible_by_changing_the_work_order_id_in_the_form()
    {
        var a = await CreateAsync(); var b = await CreateAsync();
        var catalog = await SeedCatalogAsync();
        Ctx.RequiredSkills.Add(new RequiredSkill { WorkOrderId = b, SkillId = catalog.SkillId, CreatedDate = DateTime.Now });
        Ctx.WorkOrderMaterials.Add(new WorkOrderMaterial { WorkOrderId = b, MaterialItemId = catalog.MaterialId, RequiredQuantity = 1 });
        await Ctx.SaveChangesAsync();
        var ctl = BuildController(DisciplineHead);

        await ctl.RemoveRequiredSkill(Ctx.RequiredSkills.Single().RequiredSkillId, a);                   // رکورد WO دیگر، با workOrderId خودِ من
        await ctl.RemoveRequiredMaterial(Ctx.WorkOrderMaterials.Single().WorkOrderMaterialId, a);

        Assert.Single(Ctx.RequiredSkills); Assert.Single(Ctx.WorkOrderMaterials);
    }

    [Fact]
    public async Task Removing_required_skill_and_material_is_audited_with_before_values_when_allowed()
    {
        var id = await CreateAsync(); var catalog = await SeedCatalogAsync();
        Ctx.RequiredSkills.Add(new RequiredSkill { WorkOrderId = id, SkillId = catalog.SkillId, MinimumProficiencyLevel = "Basic", PlannedHours = 3, CreatedDate = DateTime.Now });
        Ctx.WorkOrderMaterials.Add(new WorkOrderMaterial { WorkOrderId = id, MaterialItemId = catalog.MaterialId, RequiredQuantity = 4 });
        await Ctx.SaveChangesAsync();
        var ctl = BuildController(DisciplineHead);

        await ctl.RemoveRequiredSkill(Ctx.RequiredSkills.Single().RequiredSkillId, id);
        await ctl.RemoveRequiredMaterial(Ctx.WorkOrderMaterials.Single().WorkOrderMaterialId, id);

        Assert.Empty(Ctx.RequiredSkills); Assert.Empty(Ctx.WorkOrderMaterials);
        var logs = await Ctx.WorkOrderChangeLogs.AsNoTracking().Where(l => l.Action == "Remove" && l.Outcome == "Allowed").ToListAsync();
        Assert.Contains(logs, l => l.Section == "RequiredSkills" && l.BeforeValue!.Contains("Level=Basic") && l.BeforeValue.Contains("PlannedHours=3"));
        Assert.Contains(logs, l => l.Section == "RequiredMaterials" && l.BeforeValue!.Contains("RequiredQuantity=4"));
    }

    // ---- Reopen (H28) ------------------------------------------------------------------------------------------------
    [Fact]
    public async Task Reopen_requires_permission_and_reason_returns_to_verification_and_is_audited_everywhere()
    {
        var id = await CreateAsync("Corrective"); await RunToVerificationAsync(id); await Do(id, "Approve", Verifier); await Do(id, "Approve", Approver);
        Assert.Equal("Closed", (await Wo(id)).Status);

        // بدون مجوز (Executor) → رد + رویداد امنیتی
        var noPerm = await Svc.ReopenAsync(id, "need to fix", Executor, "tester", null, "10.0.0.9");
        Assert.False(noPerm.Success); Assert.Contains("WorkOrder.Reopen", noPerm.Error);
        Assert.Equal("Closed", (await Wo(id)).Status);
        Assert.Contains(await Ctx.WorkOrderChangeLogs.AsNoTracking().ToListAsync(), l => l.Action == "Reopen" && l.Outcome == "Denied" && l.IsSecurityEvent);

        // مجوز دارد ولی دلیل ندارد → رد (حتی فاصله)
        foreach (var blank in new string?[] { null, "", "   " })
        {
            var noReason = await Svc.ReopenAsync(id, blank, Manager);
            Assert.False(noReason.Success);
        }
        Assert.Equal("Closed", (await Wo(id)).Status);

        // مجاز + دلیل
        var ok = await Svc.ReopenAsync(id, "wrong spare part quantity", Manager, "manager", null, "10.0.0.9");
        Assert.True(ok.Success, ok.Error);
        Assert.Equal("Completed", (await Wo(id)).Status);
        var inst = await Ctx.WorkflowInstances.Include(i => i.CurrentStage).SingleAsync(i => i.EntityKey == WorkOrderWorkflow.LifecycleKey(id));
        Assert.Equal("Running", inst.Status); Assert.Equal("Originating-Discipline Verification", inst.CurrentStage!.Name);
        Assert.Contains(await Ctx.WorkflowHistories.AsNoTracking().Where(h => h.WorkflowInstanceId == inst.WorkflowInstanceId).ToListAsync(),
            h => h.ActionType == "Reopen" && h.Comment == "wrong spare part quantity");
        Assert.Contains(await Ctx.WorkOrderStatusHistories.AsNoTracking().Where(h => h.WorkOrderId == id).ToListAsync(),
            h => h.FromStatus == "Closed" && h.ToStatus == "Completed" && h.Reason!.StartsWith("Reopened:"));
        var log = await Ctx.WorkOrderChangeLogs.AsNoTracking().SingleAsync(l => l.Action == "Reopen" && l.Outcome == "Allowed");
        Assert.Equal("Closed", log.BeforeValue); Assert.Contains("Completed", log.AfterValue); Assert.Equal("wrong spare part quantity", log.Reason);
        Assert.Equal(Manager.EmployeeId, log.ChangedByEmployeeId);

        // یک بار بازگشایی‌شده دوباره قابل‌بازگشایی نیست تا دوباره بسته شود
        Assert.False((await Svc.ReopenAsync(id, "again", Manager)).Success);

        // و گردش‌کار دوباره تا Closed قابل‌ادامه است؛ ردیف MaintenanceHistory تکراری نمی‌شود
        await Do(id, "Approve", Verifier); await Do(id, "Approve", Approver);
        Assert.Equal("Closed", (await Wo(id)).Status);
        Assert.Equal(1, await Ctx.MaintenanceHistories.CountAsync(m => m.WorkOrderId == id));
    }

    [Fact]
    public async Task Only_closed_work_orders_can_be_reopened()
    {
        var id = await CreateAsync(); await RunToInProgressAsync(id);
        var r = await Svc.ReopenAsync(id, "why not", Manager);
        Assert.False(r.Success); Assert.Contains("closed", r.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("InProgress", (await Wo(id)).Status);
    }

    [Fact]
    public async Task Reopen_needs_a_reason_and_then_returns_the_work_order_to_verification()
    {
        // SCRUM-437: the POST endpoint is the action definition work-order-reopen over WorkOrder.Reopen (the permission is checked by the operation catalog, see OperationTests);
        // the rules stay in the service.
        var id = await CreateAsync("Corrective"); await RunToVerificationAsync(id); await Do(id, "Approve", Verifier); await Do(id, "Approve", Approver);

        var noReason = await Svc.ReopenAsync(id, " ", Manager);
        Assert.False(noReason.Success); Assert.Contains("reason", noReason.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Closed", (await Wo(id)).Status);

        Assert.True((await Svc.ReopenAsync(id, "inspection found an error", Manager)).Success);
        Assert.Equal("Completed", (await Wo(id)).Status);
    }

    // ==============================================================================================================
    //  the rows of the log, the denial and the page sources, field by field
    // ==============================================================================================================

    [Fact]
    public async Task A_refusal_writes_every_field_of_the_change_log_and_a_final_phase_also_writes_the_access_denial()
    {
        var created = await CreateAsync();
        var userId = await UserForAsync(DisciplineHead);
        var caller = new PhaseCaller(userId, "tester", DisciplineHead.EmployeeId, DisciplineHead.Roles, "10.0.0.9");

        var refused = await _guard.AuthorizeAsync(Model, created, "Labor", "Add", caller, new string('r', 700), "L-1");
        Assert.Equal(("SectionNotAvailable", "Created", 400), (refused.Code, refused.Phase, refused.HttpStatus));
        var row = await Ctx.WorkOrderChangeLogs.AsNoTracking().SingleAsync();
        Assert.Equal((created, "Labor", "Add", "L-1", "Denied", "SectionNotAvailable"), (row.WorkOrderId, row.Section, row.Action, row.RecordRef, row.Outcome, row.Code));
        Assert.Equal(("Open", "Created", DisciplineHead.EmployeeId, (int?)userId, "tester", "10.0.0.9"), (row.WorkOrderStatus, row.WorkflowStage, row.ChangedByEmployeeId, row.ChangedByUserId, row.ChangedByUserName, row.IpAddress));
        Assert.Equal(new string('r', 500), row.Reason);          // cut to the column
        Assert.Null(row.BeforeValue); Assert.Null(row.AfterValue); Assert.False(row.IsSecurityEvent);
        Assert.InRange(row.ChangedDate, DateTime.Now.AddMinutes(-5), DateTime.Now);
        Assert.DoesNotContain(await Ctx.AuthorizationAuditLogs.AsNoTracking().ToListAsync(), a => a.ActionName.StartsWith("ChildMutation"));   // not a final phase

        var cancelled = await CreateAsync(); await RunToInProgressAsync(cancelled); await Do(cancelled, "Cancel", Manager);
        await _guard.AuthorizeAsync(Model, cancelled, "Schedule", "Edit", caller);
        var denial = (await Ctx.AuthorizationAuditLogs.AsNoTracking().ToListAsync()).Single(a => a.ActionName.StartsWith("ChildMutation"));
        Assert.Equal(("WorkOrder", "ChildMutation:Schedule.Edit", cancelled.ToString()), (denial.ResourceName, denial.ActionName, denial.ResourceId));
        Assert.True((await Ctx.WorkOrderChangeLogs.AsNoTracking().SingleAsync(l => l.WorkOrderId == cancelled && l.Outcome == "Denied")).IsSecurityEvent);
    }

    [Fact]
    public async Task A_change_that_is_recorded_writes_every_field_of_the_change_log()
    {
        var id = await CreateAsync(); await RunToInProgressAsync(id);
        await _guard.RecordChangeAsync(Model, id, "Labor", "Remove", Caller(Executor), "77", new string('x', 501), "Hours=4", "Hours=0");
        var row = await Ctx.WorkOrderChangeLogs.AsNoTracking().SingleAsync(l => l.Section == "Labor");
        Assert.Equal((id, "Labor", "Remove", "77", "Allowed", "Allowed"), (row.WorkOrderId, row.Section, row.Action, row.RecordRef, row.Outcome, row.Code));
        Assert.Equal(("InProgress", "In Execution", Executor.EmployeeId, "tester", "10.0.0.9"), (row.WorkOrderStatus, row.WorkflowStage, row.ChangedByEmployeeId, row.ChangedByUserName, row.IpAddress));
        Assert.Null(row.ChangedByUserId);
        Assert.Equal(("Hours=4", "Hours=0", 500), (row.BeforeValue, row.AfterValue, row.Reason!.Length));
        Assert.False(row.IsSecurityEvent);
    }

    [Fact]
    public async Task An_unknown_or_missing_work_order_is_refused_in_the_old_words_and_leaves_no_row()
    {
        var unknown = await _guard.AuthorizeAsync(Model, 987654, "Labor", "Add", Caller(DisciplineHead));
        Assert.Equal(("WorkOrderNotFound", 404, "Work Order not found.", "Work Order یافت نشد."), (unknown.Code, unknown.HttpStatus, unknown.Message.En, unknown.Message.Fa));
        var missing = await _guard.AuthorizeAsync(Model, null, "Labor", "Add", Caller(DisciplineHead));
        Assert.False(missing.Allowed);
        Assert.Equal(("The work order is missing.", "Work Order مشخص نیست."), (missing.Message.En, missing.Message.Fa));
        Assert.Empty(Ctx.WorkOrderChangeLogs);
    }

    private async Task<List<Dictionary<string, object?>>> RowsAsync(string source, int id, WorkOrderActor who)
    {
        var payload = ShippedDefinitions.Payload("data-source", source);
        Assert.Equal("entity", (string?)payload["provider"]);
        var parameters = payload["parameters"]!.AsObject();
        Assert.Empty(new EntityGridProvider(null!, EntityCatalog.Default()).ValidateParameters(parameters));
        var scopes = new ServiceCollection().AddSingleton(Ctx).AddSingleton(PhaseAccess).AddSingleton<IDefinitionAccess>(new OpenDefinitionAccess()).BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        var request = new GridDataRequest(GridRequest.FromQuery([new KeyValuePair<string, string?>("f.workOrderId", "eq:" + id)]), "en", who.Roles.ToList(), "tester",
            parameters.ToDictionary(x => x.Key, x => (string?)(x.Value is JsonValue v && v.TryGetValue<string>(out var s) ? s : x.Value!.ToJsonString())));
        return (await new EntityGridProvider(scopes, EntityCatalog.Default()).QueryAsync(request, CancellationToken.None)).Items.Cast<Dictionary<string, object?>>().ToList();
    }

    [Fact]
    public async Task The_page_tables_of_the_skills_the_tasks_and_the_spare_parts_show_a_control_only_where_the_phase_and_the_permission_allow_it()
    {
        var catalog = await SeedCatalogAsync();
        var created = await CreateAsync();
        var exec = await CreateAsync("Corrective"); await RunToInProgressAsync(exec);
        foreach (var id in new[] { created, exec })
        {
            Ctx.RequiredSkills.Add(new RequiredSkill { WorkOrderId = id, SkillId = catalog.SkillId, MinimumProficiencyLevel = "Basic", PlannedHours = 2 });
            Ctx.WorkOrderTasks.AddRange(new WorkOrderTask { WorkOrderId = id, TaskNumber = 2, Title = "Second", IsCompleted = true }, new WorkOrderTask { WorkOrderId = id, TaskNumber = 1, Title = "First" });
            Ctx.MaintenanceSpareUsages.AddRange(new MaintenanceSpareUsage { WorkOrderId = id, MaterialItemId = catalog.MaterialId, Quantity = 2, IsActive = true },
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

    [Fact]
    public void The_shipped_model_is_valid_and_every_use_of_its_phase_access_names_a_part_of_it()
    {
        Assert.Empty(new ModelDefinitionKind().Validate(ShippedPhaseAccess.Payload().ToJsonString(), new DefinitionLimits()));
        var parts = ShippedPhaseAccess.Definition().Parts.Keys.ToHashSet();
        var uses = 0;
        void Use(JsonObject o)
        {
            uses++;
            Assert.Equal(Model, (string?)o["recordType"]);
            Assert.Contains((string)o["part"]!, parts);
        }
        void Walk(JsonNode? node)
        {
            if (node is JsonArray list) { foreach (var x in list) Walk(x); return; }
            if (node is not JsonObject o) return;
            if (o["phaseGuard"] is JsonObject guard) Use(guard);
            if (o["handler"] is JsonValue h && (string?)h is PhaseCheckStep.HandlerKey or PhaseRecordStep.HandlerKey) Use(o["parameters"]!.AsObject());
            if (o["phase"] is JsonObject columns && columns["columns"] is JsonObject named)
                foreach (var (_, spec) in named)
                    if (((string)spec!).Split(':') is ["controls" or "access", var part]) { uses++; Assert.Contains(part, parts); }
            foreach (var (_, value) in o) Walk(value);
        }
        foreach (var file in Directory.EnumerateFiles(ShippedDefinitions.Folder, "*.json", SearchOption.AllDirectories)) Walk(JsonNode.Parse(File.ReadAllText(file)));
        Assert.Equal(10 + 12 + 3, uses);   // the settings, the steps and the page tables
    }
}
