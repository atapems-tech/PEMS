using Microsoft.Extensions.Localization;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Web.Resources;
using System.Globalization;

namespace PEMS.Web.Functions.Work;

/// <summary>A name and a count (a status, a maintenance type); the name is in the language of the user.</summary>
public sealed record CmmsCountRow(string Name, int Count);

/// <summary>The four numbers on top of the CMMS operations dashboard (one row, Id 1).</summary>
public sealed record CmmsTotalsRow(int Id, int WorkRequestTotal, int WorkRequestPendingAction, int WorkOrderTotal, int WorkOrderOverdue);

/// <summary>PM compliance as the dashboard shows it (one row, Id 1); the percent is text ("87.5%" or "N/A").</summary>
public sealed record CmmsPmComplianceRow(int Id, string DataStatus, string CompliancePercent, int CompliantCount, int CompletedLateCount, int OverdueCount, int NotYetDueCount);

/// <summary>The status and the emergency ratio of the maintenance type breakdown (one row, Id 1).</summary>
public sealed record CmmsTypeSummaryRow(int Id, string DataStatus, string EmergencyWorkRatio);

/// <summary>
/// SCRUM-1334 (W4-M): in the named-function home of the module work: the operations of the area CmmsOperationsReads, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-673: the CMMS operations dashboard and the backlog as rows; the numbers come from ICmmsOperationsService, the labels use the shared resources in the language of the user.
/// Contract: The CMMS operations dashboard and the maintenance backlog as read operations (SCRUM-673); the numbers come from <see cref="ICmmsOperationsService"/> unchanged.
/// </summary>
public sealed class CmmsOperationsReads(ICmmsOperationsService operations, IStringLocalizer<SharedResource> localizer)
{

    [PEMS.Application.Common.PemsOperation("CmmsOperations", "Totals", "WorkOrder.View")]
    public async Task<CmmsTotalsRow> TotalsAsync()
    {
        var d = await operations.GetDashboardAsync();
        return new CmmsTotalsRow(1, d.WorkRequestTotal, d.WorkRequestPendingAction, d.WorkOrderTotal, d.WorkOrderOverdue);
    }

    [PEMS.Application.Common.PemsOperation("CmmsOperations", "WorkRequestsByStatus", "WorkOrder.View")]
    public async Task<List<CmmsCountRow>> WorkRequestsByStatusAsync(string? culture = null)
    {
        var d = await operations.GetDashboardAsync();
        return
        [
            new(Label("Draft", culture), d.WorkRequestDraft), new(Label("Submitted", culture), d.WorkRequestSubmitted), new(Label("Under Review", culture), d.WorkRequestUnderReview),
            new(Label("Approved", culture), d.WorkRequestApproved), new(Label("Planned", culture), d.WorkRequestPlanned), new(Label("Converted", culture), d.WorkRequestConverted),
            new(Label("Rejected", culture), d.WorkRequestRejected), new(Label("Cancelled", culture), d.WorkRequestCancelled),
        ];
    }

    [PEMS.Application.Common.PemsOperation("CmmsOperations", "WorkOrdersByStatus", "WorkOrder.View")]
    public async Task<List<CmmsCountRow>> WorkOrdersByStatusAsync(string? culture = null)
    {
        var d = await operations.GetDashboardAsync();
        return
        [
            new(Label("Open", culture), d.WorkOrderOpen), new(Label("Assigned", culture), d.WorkOrderAssigned), new(Label("In Progress", culture), d.WorkOrderInProgress),
            new(Label("On Hold", culture), d.WorkOrderOnHold), new(Label("Completed", culture), d.WorkOrderCompleted), new(Label("Closed", culture), d.WorkOrderClosed),
            new(Label("Cancelled", culture), d.WorkOrderCancelled), new(Label("Rejected", culture), d.WorkOrderRejected), new(Label("Critical & Open", culture), d.WorkOrderCriticalOpen),
        ];
    }

    [PEMS.Application.Common.PemsOperation("CmmsOperations", "PmCompliance", "WorkOrder.View")]
    public async Task<CmmsPmComplianceRow> PmComplianceAsync()
    {
        var pm = (await operations.GetDashboardAsync()).PmCompliance;
        return pm is null ? new CmmsPmComplianceRow(1, "NOT_READY", "N/A", 0, 0, 0, 0)
            : new CmmsPmComplianceRow(1, pm.DataStatus, pm.CompliancePercent.HasValue ? pm.CompliancePercent.Value.ToString("N1", CultureInfo.InvariantCulture) + "%" : "N/A", pm.CompliantCount, pm.CompletedLateCount, pm.OverdueCount, pm.NotYetDueCount);
    }

    [PEMS.Application.Common.PemsOperation("CmmsOperations", "TypeBreakdown", "WorkOrder.View")]
    public async Task<List<CmmsCountRow>> TypeBreakdownAsync()
        => (await operations.GetDashboardAsync()).MaintenanceTypeBreakdown?.Items.Select(i => new CmmsCountRow(i.TypeName, i.Count)).ToList() ?? [];

    [PEMS.Application.Common.PemsOperation("CmmsOperations", "TypeSummary", "WorkOrder.View")]
    public async Task<CmmsTypeSummaryRow> TypeSummaryAsync()
    {
        var tb = (await operations.GetDashboardAsync()).MaintenanceTypeBreakdown;
        return tb is null ? new CmmsTypeSummaryRow(1, "NOT_READY", "N/A")
            : new CmmsTypeSummaryRow(1, tb.DataStatus, tb.EmergencyWorkRatioPercent.HasValue ? tb.EmergencyWorkRatioPercent.Value.ToString("N1", CultureInfo.InvariantCulture) + "%" : "N/A");
    }

    [PEMS.Application.Common.PemsOperation("CmmsOperations", "Backlog", "WorkOrder.View")]
    public async Task<List<MaintenanceBacklogItemDto>> BacklogAsync(string? status = null, string? priority = null)
    {
        var all = new List<MaintenanceBacklogItemDto>();
        for (var page = 1; page <= 50; page++)
        {
            var result = await operations.GetBacklogAsync(status, priority, null, false, page, 100);
            all.AddRange(result.Items);
            if (result.Items.Count == 0 || all.Count >= result.TotalCount) break;
        }
        return all;
    }

    private string Label(string key, string? culture)
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            if (!string.IsNullOrWhiteSpace(culture)) CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
            var s = localizer[key];
            return s.ResourceNotFound ? key : s.Value;
        }
        finally { CultureInfo.CurrentUICulture = previous; }
    }
}
