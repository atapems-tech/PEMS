using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Common;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Seed;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Cmms;

/// <summary>
/// CMMS audit A1-A6 روی سرویس واقعی Work Request (InMemory، گردش‌کار و مجوز واقعی): دلیل الزامی رد/لغو، محل الزامی هنگام ارسال، تفکیک وظایف،
/// انتقال اطلاعات خرابی و دیسیپلین پیشنهادی به Work Order. (SCRUM-1250 wave 3: the rules of creating a request, risk, priority, SLA and the HSE notice are in the model work.work-request, see WorkRequestModelShippedTests.)
/// </summary>
public class WorkRequestAuditFixTests : IDisposable
{
    private sealed class FakeNumbering : INumberingService
    {
        private int _n;
        public Task<string> GetNextNumberAsync(string documentType, string? scopeKey = null) => Task.FromResult($"{documentType}-T{++_n:D4}");
    }

    private readonly PEMSDbContext _ctx = PemsDbContextFactory.CreateInMemory("wr-audit-" + Guid.NewGuid());
    private static readonly string[] Requester = { "WrRequester" };
    private static readonly string[] Reviewer = { "WrReviewer" };
    private static readonly string[] Admin = { SystemRoles.SystemAdmin };
    private static WorkRequestActor Actor(int emp, string[] roles) => new(emp, roles);

    public WorkRequestAuditFixTests()
    {
        _ctx.Departments.AddRange(new Department { DepartmentId = 1, Name = "Maintenance" }, new Department { DepartmentId = 2, Name = "HSE" });
        _ctx.Disciplines.Add(new Discipline { DisciplineId = 5, Name = "Mechanical", Code = "MECH", IsActive = true });
        foreach (var id in new[] { 1, 2, 3, 4 })
            _ctx.Employees.Add(new Employee { EmployeeId = id, FirstName = "E" + id, LastName = "T", DepartmentId = id == 4 ? 2 : 1, DisciplineId = 5, IsActive = true });
        _ctx.Equipments.Add(new Equipment { EquipmentId = 1, TagNumber = "P-101", Name = "Pump", IsActive = true });
        _ctx.FunctionalLocations.Add(new FunctionalLocation { FunctionalLocationId = 7, Code = "FL-7", Name = "Area 7", IsActive = true });
        _ctx.FailureModes.Add(new FailureMode { FailureModeId = 9, Code = "LEAK", Name = "Leakage", IsActive = true });
        _ctx.Users.Add(new ApplicationUser { Id = 40, UserName = "hse", NormalizedUserName = "HSE", EmployeeId = 4, Email = "hse@t.local" });
        var create = new Permission { Name = "WorkRequest.Create", ResourceName = "WorkRequest", ActionName = "Create", IsActive = true };
        var approve = new Permission { Name = "WorkRequest.Approve", ResourceName = "WorkRequest", ActionName = "Approve", IsActive = true };
        _ctx.Permissions.AddRange(create, approve);
        _ctx.SaveChanges();
        void Role(string name, params Permission[] grants)
        {
            var r = new ApplicationRole { Name = name, NormalizedName = name.ToUpperInvariant() };
            _ctx.Roles.Add(r); _ctx.SaveChanges();
            foreach (var g in grants) _ctx.RolePermissionGrants.Add(new RolePermissionGrant { RoleId = r.Id, PermissionId = g.PermissionId, IsActive = true });
            _ctx.SaveChanges();
        }
        Role("WrRequester", create);
        Role("WrReviewer", create, approve);
        Role(SystemRoles.SystemAdmin, create, approve);
        var sp = new ServiceCollection().AddSingleton(_ctx).BuildServiceProvider();
        WorkRequestWorkflowSeeder.SeedAsync(sp).GetAwaiter().GetResult();
    }

    public void Dispose() => _ctx.Dispose();

    private WorkRequestService Svc(bool sod = true) => new(_ctx, new FakeNumbering(), null!, policy: new WorkRequestPolicyOptions { EnforceSegregationOfDuties = sod });

    private async Task<int> SubmittedAsync(WorkRequestService svc, int requester = 1, Action<WorkRequest>? tweak = null)
    {
        var id = await WorkRequestSeed.AddAsync(_ctx, "Pump vibration", requester, 1, tweak: tweak);
        Assert.True((await svc.SubmitAsync(id, Actor(requester, Requester))).Success);
        return id;
    }

    private Task<WorkRequest> Wr(int id) => _ctx.WorkRequests.AsNoTracking().FirstAsync(x => x.WorkRequestId == id);

    // ---------------------------------------------------------------- A1
    [Theory]
    [InlineData("Reject")]
    [InlineData("Cancel")]
    public async Task A1_reject_and_cancel_require_a_reason_and_store_it_in_both_histories(string action)
    {
        var svc = Svc();
        var id = await SubmittedAsync(svc);
        await svc.ExecuteWorkflowActionAsync(id, "Approve", null, Actor(3, Requester));       // → Under Review

        foreach (var blank in new string?[] { null, "", "   " })
        {
            var (ok, err) = await svc.ExecuteWorkflowActionAsync(id, action, blank, Actor(2, Reviewer));
            Assert.False(ok); Assert.Contains("reason", err!, StringComparison.OrdinalIgnoreCase);
        }
        Assert.Equal("UnderReview", (await Wr(id)).Status);

        var done = await svc.ExecuteWorkflowActionAsync(id, action, "  duplicate of WR-12  ", Actor(2, Reviewer));
        Assert.True(done.Success, done.Error);
        var target = action == "Reject" ? "Rejected" : "Cancelled";
        Assert.Equal(target, (await Wr(id)).Status);
        Assert.Contains(await _ctx.WorkRequestStatusHistories.Where(h => h.WorkRequestId == id).ToListAsync(), h => h.ToStatus == target && h.Reason == "duplicate of WR-12");
        Assert.Contains(await _ctx.WorkflowHistories.ToListAsync(), h => h.ActionType == action && h.Comment == "duplicate of WR-12");
        if (action == "Reject") Assert.Equal("duplicate of WR-12", (await Wr(id)).RejectionReason);
    }

    [Fact]
    public async Task A1_legacy_status_path_also_requires_a_reason_for_cancel_and_reject()
    {
        _ctx.WorkflowBindings.RemoveRange(_ctx.WorkflowBindings); await _ctx.SaveChangesAsync();      // رکورد Legacy: بدون Binding
        var svc = Svc();
        var id = await WorkRequestSeed.AddAsync(_ctx, "legacy");
        var (ok, err) = await svc.AdvanceStatusAsync(id, "Cancelled", " ", 1);
        Assert.False(ok); Assert.Contains("reason", err!, StringComparison.OrdinalIgnoreCase);
        Assert.True((await svc.AdvanceStatusAsync(id, "Cancelled", "no longer needed", 1)).Success);
    }

    // ---------------------------------------------------------------- A2
    [Fact]
    public async Task A2_a_legacy_draft_without_location_cannot_be_submitted()
    {
        _ctx.WorkRequests.Add(new WorkRequest { RequestNumber = "WR-OLD", Title = "old", RequestedById = 1, Status = "Draft", IsActive = true });
        await _ctx.SaveChangesAsync();
        var (ok, err) = await Svc().SubmitAsync(_ctx.WorkRequests.Single().WorkRequestId, Actor(1, Requester));
        Assert.False(ok); Assert.Contains("location", err!, StringComparison.OrdinalIgnoreCase);
    }

    // ---------------------------------------------------------------- A3
    [Fact]
    public async Task A3_requester_cannot_review_approve_or_reject_their_own_request()
    {
        var svc = Svc();
        var id = await SubmittedAsync(svc, requester: 1);
        var (ok, err) = await svc.ExecuteWorkflowActionAsync(id, "Approve", null, Actor(1, Requester));       // Start Review by the requester
        Assert.False(ok); Assert.Contains("requester", err!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Submitted", (await Wr(id)).Status);

        Assert.True((await svc.ExecuteWorkflowActionAsync(id, "Approve", null, Actor(3, Requester))).Success);  // another employee reviews
        Assert.False((await svc.ExecuteWorkflowActionAsync(id, "Reject", "mine", Actor(1, Reviewer))).Success);  // requester with approve rights still blocked
        Assert.Equal("UnderReview", (await Wr(id)).Status);
    }

    [Fact]
    public async Task A3_approver_cannot_be_the_reviewer()
    {
        var svc = Svc();
        var id = await SubmittedAsync(svc, requester: 1);
        Assert.True((await svc.ExecuteWorkflowActionAsync(id, "Approve", null, Actor(2, Reviewer))).Success);   // employee 2 reviews
        var (ok, err) = await svc.ExecuteWorkflowActionAsync(id, "Approve", null, Actor(2, Reviewer));          // and tries to approve
        Assert.False(ok); Assert.Contains("reviewer", err!, StringComparison.OrdinalIgnoreCase);
        Assert.True((await svc.ExecuteWorkflowActionAsync(id, "Approve", null, Actor(3, Reviewer))).Success);
    }

    [Fact]
    public async Task A3_system_admin_may_override_only_with_an_audit_record_and_the_policy_can_be_switched_off()
    {
        var svc = Svc();
        var id = await SubmittedAsync(svc, requester: 1);
        var r = await svc.ExecuteWorkflowActionAsync(id, "Approve", "urgent", Actor(1, Admin));
        Assert.True(r.Success, r.Error);
        var audit = await _ctx.AuthorizationAuditLogs.SingleAsync(a => a.Decision == "SoDOverride");
        Assert.Equal(id.ToString(), audit.ResourceId); Assert.Contains("urgent", audit.Reason);

        var relaxed = Svc(sod: false);
        var id2 = await SubmittedAsync(relaxed, requester: 1);
        Assert.True((await relaxed.ExecuteWorkflowActionAsync(id2, "Approve", null, Actor(1, Requester))).Success);       // پیکربندی خاموش → مجاز
        Assert.Single(_ctx.AuthorizationAuditLogs.Where(a => a.Decision == "SoDOverride"));
    }

    // ---------------------------------------------------------------- A5 / A6 (+ FL-only conversion)
    private async Task<int> PlannedAsync(WorkRequestService svc, Action<WorkRequest>? tweak = null)
    {
        var id = await SubmittedAsync(svc, 1, tweak);
        await svc.ExecuteWorkflowActionAsync(id, "Approve", null, Actor(3, Requester));
        await svc.ExecuteWorkflowActionAsync(id, "Approve", null, Actor(2, Reviewer));
        await svc.ExecuteWorkflowActionAsync(id, "Approve", null, Actor(2, Reviewer));
        Assert.Equal("Planned", (await Wr(id)).Status);
        return id;
    }

    [Fact]
    public async Task A5_A6_failure_information_hse_flag_and_suggested_discipline_reach_the_work_order()
    {
        var svc = Svc();
        var id = await PlannedAsync(svc, r => { r.FailureModeId = 9; r.FailureEffect = "loss of seal flush"; r.ReportedDowntimeHours = 6.5m; r.IsHseRelated = true; r.SuggestedDisciplineId = 5; r.Priority = "High"; });
        var (ok, err, woId) = await svc.ConvertToWorkOrderAsync(id, "Corrective", "tester", Actor(2, Reviewer));
        Assert.True(ok, err);
        var wo = await _ctx.WorkOrders.AsNoTracking().SingleAsync(w => w.WorkOrderId == woId);
        Assert.Equal("LEAK", wo.FailureModeCode); Assert.Equal(9, wo.FailureModeId);
        Assert.Equal("loss of seal flush", wo.FailureEffect); Assert.Equal(6.5m, wo.DowntimeHours); Assert.True(wo.IsHseRelated);
        Assert.Equal(5, wo.ResponsibleDisciplineId);                    // A6: پیشنهادی → مسئول (قابل تغییر در Planning)
        Assert.Equal(OrganizationDomainsMaintenance, wo.ResponsibleOrganization);
        Assert.Equal("High", wo.Priority);                              // HSE → حداقل High
    }

    private const string OrganizationDomainsMaintenance = PEMS.Domain.Common.OrganizationDomains.Maintenance;

    [Fact]
    public async Task A6_without_a_suggestion_the_responsible_discipline_stays_for_planning_to_decide()
    {
        var svc = Svc();
        var id = await PlannedAsync(svc);
        var (ok, err, woId) = await svc.ConvertToWorkOrderAsync(id, "Corrective", "tester", Actor(2, Reviewer));
        Assert.True(ok, err);
        Assert.Null((await _ctx.WorkOrders.AsNoTracking().SingleAsync(w => w.WorkOrderId == woId)).ResponsibleDisciplineId);
    }

    [Fact]
    public async Task A2_functional_location_only_request_converts_once_the_equipment_is_chosen_at_conversion_and_a_failed_conversion_burns_no_work_order_number()
    {
        var svc = Svc();
        var id = await PlannedAsync(svc, r => { r.EquipmentId = null; r.FunctionalLocationId = 7; });

        var (ok, err, _) = await svc.ConvertToWorkOrderAsync(id, "Corrective", "t", Actor(2, Reviewer));
        Assert.False(ok); Assert.Contains("equipment", err!, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(_ctx.WorkOrders);

        (ok, err, var woId) = await svc.ConvertToWorkOrderAsync(id, "Corrective", "t", Actor(2, Reviewer), equipmentId: 1);
        Assert.True(ok, err);
        Assert.Equal(1, (await _ctx.WorkOrders.AsNoTracking().SingleAsync(w => w.WorkOrderId == woId)).EquipmentId);
        Assert.Equal("WorkOrder-T0001", (await _ctx.WorkOrders.AsNoTracking().SingleAsync(w => w.WorkOrderId == woId)).WorkOrderNumber);   // the refused attempt took no numberره نسوزاند
    }
}
