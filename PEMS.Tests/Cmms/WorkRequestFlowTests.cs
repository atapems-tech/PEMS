using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Domain.Common;
using PEMS.Domain.Entities;
using PEMS.Persistence.Identity;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Cmms;

/// <summary>
/// SCRUM-1350: the lifecycle of a work request is the shipped flow work.work-request and its conversion the shipped steps work-request-convert. These tests run them (they replace the tests of the deleted
/// WorkRequestService): the legal moves, who may take them, the reasons, the separation of duties with its logged override, the history and what reaches the work order.
/// </summary>
public class WorkRequestFlowTests : WorkOrderGovernanceTestBase
{
    private const string CanCreate = "WrRequester", CanApprove = "WrReviewer";
    private readonly WorkOrderActor _requester, _reviewer, _approver, _reader;

    public WorkRequestFlowTests()
    {
        foreach (var (role, actions) in new[] { (CanCreate, new[] { "Create" }), (CanApprove, new[] { "Create", "Approve" }) })
        {
            var row = new ApplicationRole { Name = role, NormalizedName = role.ToUpperInvariant() };
            Ctx.Roles.Add(row); Ctx.SaveChanges();
            foreach (var action in actions)
            {
                var permission = Ctx.Permissions.FirstOrDefault(p => p.Name == "WorkRequest." + action);
                if (permission is null)
                {
                    permission = new Permission { Name = "WorkRequest." + action, ResourceName = "WorkRequest", ActionName = action, IsActive = true, CreatedDate = DateTime.Now };
                    Ctx.Permissions.Add(permission); Ctx.SaveChanges();
                }
                Ctx.RolePermissionGrants.Add(new RolePermissionGrant { RoleId = row.Id, PermissionId = permission.PermissionId, IsActive = true });
            }
            Ctx.SaveChanges();
        }
        _requester = Actor(DeptMaint, Mech, CanCreate);
        _reviewer = Actor(DeptMaint, Mech, CanCreate);
        _approver = Actor(DeptMaint, Mech, CanApprove);
        _reader = Actor(DeptMaint, Mech, "Reader");
    }

    private async Task<int> RequestAsync(string status = "Draft", Action<WorkRequest>? tweak = null)
    {
        var r = new WorkRequest
        {
            RequestNumber = "WR-" + (await Ctx.Set<WorkRequest>().CountAsync() + 1), Title = "Pump vibration", RequestedById = _requester.EmployeeId!.Value, EquipmentId = EquipmentId,
            Priority = "Medium", Status = status, IsActive = true,
        };
        tweak?.Invoke(r);
        Ctx.Set<WorkRequest>().Add(r);
        await Ctx.SaveChangesAsync();
        return r.WorkRequestId;
    }

    private Task<(bool Success, string? Error)> StepAsync(int id, string step, WorkOrderActor who, string? comment = null)
        => ShippedAsync(who, "work-request-workflow-action", ("id", id.ToString()), ("actionType", step), ("comment", comment));

    private async Task MoveAsync(int id, string step, WorkOrderActor who, string? comment = null)
    {
        var (ok, error) = await StepAsync(id, step, who, comment);
        Assert.True(ok, $"{step}: {error}");
    }

    private async Task<string> RefusedAsync(int id, string step, WorkOrderActor who, string? comment = null)
    {
        var before = await Wr(id);
        var (ok, error) = await StepAsync(id, step, who, comment);
        Assert.False(ok, $"{step} unexpectedly succeeded");
        Assert.Equal(before.Status, (await Wr(id)).Status);
        return error ?? "";
    }

    private Task<WorkRequest> Wr(int id) => Ctx.Set<WorkRequest>().AsNoTracking().FirstAsync(x => x.WorkRequestId == id);
    private Task<List<WorkRequestStatusHistory>> HistoryAsync(int id) => Ctx.Set<WorkRequestStatusHistory>().AsNoTracking().Where(h => h.WorkRequestId == id).OrderBy(h => h.WorkRequestStatusHistoryId).ToListAsync();

    [Fact]
    public async Task A_request_goes_from_draft_to_planned_and_every_step_is_in_its_history()
    {
        var id = await RequestAsync();
        await MoveAsync(id, "submit", _requester);
        await MoveAsync(id, "start-review", _reviewer, "looking");
        await MoveAsync(id, "approve", _approver);
        await MoveAsync(id, "plan", _approver);

        var done = await Wr(id);
        Assert.Equal(("Planned", _reviewer.EmployeeId, _approver.EmployeeId), (done.Status, done.ReviewedById, done.ApprovedById));
        Assert.NotNull(done.ReviewedDate);
        Assert.NotNull(done.ApprovedDate);
        var history = await HistoryAsync(id);
        Assert.Equal([("Draft", "Submitted"), ("Submitted", "UnderReview"), ("UnderReview", "Approved"), ("Approved", "Planned")], history.Select(h => (h.FromStatus, h.ToStatus)));
        Assert.Equal([_requester.EmployeeId, _reviewer.EmployeeId, _approver.EmployeeId, _approver.EmployeeId], history.Select(h => h.ChangedById));
        Assert.Equal("looking", history[1].Reason);
    }

    [Theory]
    [InlineData("Draft", "approve")]
    [InlineData("Submitted", "plan")]
    [InlineData("Submitted", "reject")]
    [InlineData("UnderReview", "submit")]
    [InlineData("Planned", "reject")]
    [InlineData("Converted", "cancel")]
    [InlineData("Rejected", "submit")]
    [InlineData("Cancelled", "start-review")]
    public async Task A_step_that_does_not_leave_the_status_is_refused(string status, string step)
    {
        var id = await RequestAsync(status);
        await RefusedAsync(id, step, _approver, "why");
        Assert.Empty(await HistoryAsync(id));
    }

    [Theory]
    [InlineData("reject", "Rejected")]
    [InlineData("cancel", "Cancelled")]
    public async Task Reject_and_cancel_need_a_reason_and_keep_it(string step, string status)
    {
        var id = await RequestAsync("UnderReview");
        foreach (var blank in new[] { null, "", "   " }) await RefusedAsync(id, step, _approver, blank);

        await MoveAsync(id, step, _approver, "  duplicate of WR-12  ");
        Assert.Equal(status, (await Wr(id)).Status);
        Assert.Equal((status, "duplicate of WR-12"), (await HistoryAsync(id)).Select(h => (h.ToStatus, h.Reason!)).Single());
        Assert.Equal(step == "reject" ? "duplicate of WR-12" : null, (await Wr(id)).RejectionReason);
    }

    [Theory]
    [InlineData("work-request-reject", "Rejected")]
    [InlineData("work-request-cancel", "Cancelled")]
    public async Task The_reject_and_cancel_forms_of_the_page_take_the_same_step(string action, string status)
    {
        var id = await RequestAsync("UnderReview");
        Assert.False((await ShippedAsync(_approver, action, ("id", id.ToString()), ("reason", " "))).Success);
        var (ok, error) = await ShippedAsync(_approver, action, ("id", id.ToString()), ("reason", "not needed"));
        Assert.True(ok, error);
        Assert.Equal((status, "not needed"), (await HistoryAsync(id)).Select(h => (h.ToStatus, h.Reason!)).Single());
    }

    [Fact]
    public async Task A_draft_without_a_location_cannot_be_submitted()
    {
        var id = await RequestAsync(tweak: r => r.EquipmentId = null);
        Assert.Contains("location", await RefusedAsync(id, "submit", _requester), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task The_steps_ask_the_permission_of_the_old_service()
    {
        var id = await RequestAsync();
        await RefusedAsync(id, "submit", _reader);
        await RefusedAsync(id, "cancel", _reader, "why");
        var reviewed = await RequestAsync("UnderReview");
        foreach (var step in new[] { "approve", "reject" }) await RefusedAsync(reviewed, step, _reviewer, "why");   // Create alone is not enough
        await RefusedAsync(await RequestAsync("Approved"), "plan", _reviewer);
        Assert.False((await ConvertAsync(await RequestAsync("Planned"), _reviewer)).Success);
        Assert.Empty(Ctx.Set<WorkOrder>());
    }

    [Theory]
    [InlineData("Submitted", "start-review")]
    [InlineData("UnderReview", "approve")]
    [InlineData("UnderReview", "reject")]
    [InlineData("Approved", "plan")]
    public async Task The_requester_does_not_decide_on_the_own_request(string status, string step)
    {
        var id = await RequestAsync(status);
        Assert.Contains("requester", await RefusedAsync(id, step, _requester with { Roles = [CanApprove] }, "mine"), StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Ctx.AuthorizationAuditLogs.Where(a => a.Decision == FlowStepOverride.Decision));
    }

    [Fact]
    public async Task The_reviewer_is_not_the_approver()
    {
        var id = await RequestAsync("Submitted");
        await MoveAsync(id, "start-review", _approver);
        Assert.Contains("reviewer", await RefusedAsync(id, "approve", _approver), StringComparison.OrdinalIgnoreCase);
        await MoveAsync(id, "approve", Actor(DeptMaint, Mech, CanApprove));
    }

    [Fact]
    public async Task An_administrator_passes_the_separation_and_the_override_is_logged()
    {
        var id = await RequestAsync("Submitted");
        await MoveAsync(id, "start-review", _requester with { Roles = [SystemRoles.SystemAdmin] }, "urgent");
        var log = await Ctx.AuthorizationAuditLogs.SingleAsync(a => a.Decision == FlowStepOverride.Decision);
        Assert.Equal((id.ToString(), "work.work-request", "start-review"), (log.ResourceId, log.ResourceName, log.ActionName));
        Assert.Contains("urgent", log.Reason);

        await MoveAsync(await RequestAsync("Submitted"), "start-review", SystemAdminActor);   // no rule against this administrator: nothing to log
        Assert.Single(Ctx.AuthorizationAuditLogs.Where(a => a.Decision == FlowStepOverride.Decision));
    }

    [Fact]
    public async Task A_conversion_carries_the_failure_the_hse_flag_and_the_suggested_discipline_and_links_both_records()
    {
        Ctx.Set<FailureMode>().Add(new FailureMode { Code = "LEAK", Name = "Leakage", IsActive = true });
        await Ctx.SaveChangesAsync();
        var mode = Ctx.Set<FailureMode>().Single().FailureModeId;
        var id = await RequestAsync("Planned", r =>
        {
            r.FailureModeId = mode; r.FailureEffect = "loss of seal flush"; r.ReportedDowntimeHours = 6.5m; r.IsHseRelated = true; r.SuggestedDisciplineId = Mech; r.Priority = "High"; r.Description = "since Monday";
        });
        var (ok, error) = await ConvertAsync(id, _approver);
        Assert.True(ok, error);

        var order = await Ctx.Set<WorkOrder>().AsNoTracking().SingleAsync();
        Assert.Equal(((int?)id, "Corrective", "High", "Open", EquipmentId), (order.SourceWorkRequestId, order.WorkOrderType, order.Priority, order.Status, order.EquipmentId));
        Assert.Equal(((int?)mode, "LEAK", "loss of seal flush", (decimal?)6.5m, true), (order.FailureModeId, order.FailureModeCode, order.FailureEffect, order.DowntimeHours, order.IsHseRelated));
        Assert.Equal(((int?)Mech, OrganizationDomains.Maintenance), (order.ResponsibleDisciplineId, order.ResponsibleOrganization));
        Assert.Equal("Pump vibration - since Monday", order.Description);
        Assert.Equal((true, "created"), (Book.Started(OrderModel, order.WorkOrderId), StepOf(order.WorkOrderId)));   // the new order started in its flow

        var request = await Wr(id);
        Assert.Equal(("Converted", (int?)order.WorkOrderId), (request.Status, request.LinkedWorkOrderId));
        var last = (await HistoryAsync(id)).Single();
        Assert.Equal(("Planned", "Converted", _approver.EmployeeId), (last.FromStatus, last.ToStatus, last.ChangedById));
        Assert.Contains(order.WorkOrderNumber, last.Reason);
    }

    [Fact]
    public async Task Without_a_suggestion_the_responsible_discipline_is_left_to_planning()
    {
        var (ok, error) = await ConvertAsync(await RequestAsync("Planned"), _approver);
        Assert.True(ok, error);
        Assert.Null((await Ctx.Set<WorkOrder>().AsNoTracking().SingleAsync()).ResponsibleDisciplineId);
    }

    [Fact]
    public async Task A_request_on_a_location_only_converts_with_the_equipment_chosen_in_the_form()
    {
        var place = new FunctionalLocation { Code = "FL-7", Name = "Area 7", IsActive = true };
        Ctx.Set<FunctionalLocation>().Add(place);
        await Ctx.SaveChangesAsync();
        var id = await RequestAsync("Planned", r => { r.EquipmentId = null; r.FunctionalLocationId = place.FunctionalLocationId; });

        var (ok, error) = await ConvertAsync(id, _approver);
        Assert.False(ok);
        Assert.Contains("equipment", error!, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Ctx.Set<WorkOrder>());
        Assert.Equal("Planned", (await Wr(id)).Status);

        (ok, error) = await ShippedAsync(_approver, "work-request-convert", ("id", id.ToString()), ("workOrderType", "Corrective"), ("equipmentId", EquipmentId.ToString()));
        Assert.True(ok, error);
        Assert.Equal(EquipmentId, (await Ctx.Set<WorkOrder>().AsNoTracking().SingleAsync()).EquipmentId);
        Assert.Equal(EquipmentId, (await Wr(id)).EquipmentId);
    }

    [Theory]
    [InlineData("Draft")]
    [InlineData("Submitted")]
    [InlineData("Approved")]
    [InlineData("Converted")]
    public async Task Only_a_planned_request_converts(string status)
    {
        var id = await RequestAsync(status);
        Assert.False((await ConvertAsync(id, _approver)).Success);
        Assert.Empty(Ctx.Set<WorkOrder>());
        Assert.Equal(status, (await Wr(id)).Status);
    }

    [Fact]
    public async Task A_linked_request_and_an_unknown_type_do_not_convert()
    {
        Assert.False((await ConvertAsync(await RequestAsync("Planned", r => r.LinkedWorkOrderId = 77), _approver)).Success);
        Assert.False((await ConvertAsync(await RequestAsync("Planned"), _approver, "Nonsense")).Success);
        Assert.Empty(Ctx.Set<WorkOrder>());
    }

    [Fact]
    public async Task The_step_form_does_not_convert()
        => Assert.Contains("Convert to Work Order", await RefusedAsync(await RequestAsync("Planned"), "convert", _approver));

    /// <summary>The stored words are the old ones, so the lists, the counters and the old rows go on.</summary>
    [Fact]
    public void Every_status_of_the_flow_has_its_stored_word_and_the_old_rows_are_mapped()
    {
        var flow = ModelFlow.Parse("work.work-request", ShippedDefinitions.Payload("workflow", "work.work-request").ToJsonString())!;
        var words = (JsonObject)ShippedDefinitions.Payload("model", "work.work-request")["adopt"]!["columns"]!["status"]!["values"]!;
        Assert.Equal(flow.Statuses.Select(s => s.Slug).Order(), words.Select(w => w.Key).Order());
        Assert.Equal(["Approved", "Cancelled", "Converted", "Draft", "Planned", "Rejected", "Submitted", "UnderReview"], words.Select(w => (string)w.Value!).Order());
        Assert.Equal("draft", flow.Initial?.Slug);
        Assert.Equal("WorkRequest", (string?)ShippedDefinitions.Payload("workflow", "work.work-request")["legacy"]!["businessObjectType"]);
    }
}
