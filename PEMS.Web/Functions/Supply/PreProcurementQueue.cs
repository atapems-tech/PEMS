using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;

namespace PEMS.Web.Functions.Supply;

/// <summary>One demand of the procurement queue.</summary>
public sealed record PreProcurementQueueRow(int ProcurementDemandId, string Source, string SourceNumber, string Item, decimal Quantity, string Unit, string Warehouse, string Status, DateTime RaisedAt, string RaisedBy, string Requisition);

/// <summary>One demand with what the buyer needs to decide it (one row). IsMaterialRequisition is true for an engineering MR sent to procurement (accept or return) and false for a material demand (convert or dismiss).</summary>
public sealed record PreProcurementDetailRow(int ProcurementDemandId, string Source, string SourceNumber, string Item, decimal Quantity, string Unit, string Warehouse, string Status, DateTime RaisedAt, string RaisedBy,
    string Requisition, bool InCatalogue, string DecisionReason, DateTime? DecidedAt, string DecidedBy, bool IsMaterialRequisition, bool IsOpen,
    string SourceHref = "", int? MaterialRequisitionId = null, bool CanDecide = false)
{
    // SCRUM-940 (Typed Baseline): the baseline details page offered each decision only to a user with PreProcurement.Edit, on an open item, by its source.
    public bool CanConvert => CanDecide && IsOpen && !IsMaterialRequisition;
    public bool CanAccept => CanDecide && IsOpen && IsMaterialRequisition;
    public bool CanDismiss => CanDecide && IsOpen;
}


// The procurement cartable (SCRUM-735) as read operations over IPreProcurementService; the decisions (convert to a requisition, accept, dismiss or return, send a replenishment recommendation) are the
// operations marked on the service itself.
/// <summary>SCRUM-735: what PreProcurementController read, as operations over IPreProcurementService and the lookups of the decision form.</summary>
public sealed class PreProcurementQueue(IPreProcurementService service, PEMSDbContext context, IPermissionService permissions)
{
    private static string Number(decimal value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    [PEMS.Application.Common.PemsOperation("PreProcurement", "Queue", "PreProcurement.View")]
    public async Task<List<PreProcurementQueueRow>> QueueAsync(string? status = null, string? source = null)
        => (await service.GetQueueAsync(string.IsNullOrWhiteSpace(status) ? null : status, string.IsNullOrWhiteSpace(source) ? null : source))
            .Select(d => new PreProcurementQueueRow(d.ProcurementDemandId, d.SourceType, d.SourceNumber ?? "", (d.MaterialCode is null ? "" : d.MaterialCode + " - ") + d.Description, d.Quantity, d.UnitName ?? "", d.WarehouseCode ?? "",
                d.Status, d.RaisedAt, d.RaisedBy ?? "", d.MaterialRequisitionNumber ?? "")).ToList();

    [PEMS.Application.Common.PemsOperation("PreProcurement", "Detail", "PreProcurement.View")]
    public async Task<List<PreProcurementDetailRow>> DetailAsync(int id, List<string>? userRoles = null)
    {
        var details = await service.GetAsync(id);
        if (details is null) return [];
        var d = details.Row;
        var isMr = d.SourceType == "MaterialRequisition";
        // SCRUM-940: the source number links to its record, as in the baseline (replenishment, work order direct purchase, engineering MR)
        var sourceHref = d.SourceType switch
        {
            "Replenishment" => "/p/replenishment-details?id=" + d.SourceId.ToString(CultureInfo.InvariantCulture),
            "WorkOrderDirectPurchase" when details.WorkOrderId.HasValue => "/p/work-order-details?id=" + details.WorkOrderId.Value.ToString(CultureInfo.InvariantCulture),
            "MaterialRequisition" => "/p/mr-details?id=" + d.SourceId.ToString(CultureInfo.InvariantCulture),
            _ => ""
        };
        var canDecide = userRoles is not null && await permissions.HasPermissionAsync(userRoles, "PreProcurement", "Edit");
        return [new PreProcurementDetailRow(d.ProcurementDemandId, d.SourceType, d.SourceNumber ?? "", (d.MaterialCode is null ? "" : d.MaterialCode + " - ") + d.Description, d.Quantity, d.UnitName ?? "", d.WarehouseCode ?? "",
            d.Status, d.RaisedAt, d.RaisedBy ?? "", d.MaterialRequisitionNumber ?? "", details.MaterialItemId.HasValue, details.DecisionReason ?? "", details.DecidedAt, details.DecidedBy ?? "", isMr, d.Status == "Open",
            sourceHref, d.MaterialRequisitionId, canDecide)];
    }

    /// <summary>The Draft requisitions the line can be added to (choices).</summary>
    [PEMS.Application.Common.PemsOperation("PreProcurement", "DraftRequisitions", "PreProcurement.View")]
    public async Task<List<ReportChoiceRow>> DraftRequisitionsAsync()
        => (await context.MaterialRequisitions.AsNoTracking().Where(m => m.Status == "Draft" && m.IsActive).OrderByDescending(m => m.MRId).Take(200).Select(m => new { m.MRId, m.MRNumber, m.Description }).ToListAsync())
            .Select(m => new ReportChoiceRow(m.MRId.ToString(CultureInfo.InvariantCulture), $"{m.MRNumber} - {m.Description}")).ToList();

    [PEMS.Application.Common.PemsOperation("PreProcurement", "Projects", "PreProcurement.View")]
    public async Task<List<ReportChoiceRow>> ProjectsAsync()
        => (await context.Projects.AsNoTracking().Where(p => p.IsActive).OrderBy(p => p.ProjectCode).Select(p => new { p.ProjectId, p.ProjectCode, p.ProjectName }).ToListAsync())
            .Select(p => new ReportChoiceRow(p.ProjectId.ToString(CultureInfo.InvariantCulture), $"{p.ProjectCode} - {p.ProjectName}")).ToList();

    [PEMS.Application.Common.PemsOperation("PreProcurement", "Disciplines", "PreProcurement.View")]
    public async Task<List<ReportChoiceRow>> DisciplinesAsync()
        => (await context.Disciplines.AsNoTracking().Where(d => d.IsActive).OrderBy(d => d.Code).Select(d => new { d.DisciplineId, d.Code, d.Name }).ToListAsync())
            .Select(d => new ReportChoiceRow(d.DisciplineId.ToString(CultureInfo.InvariantCulture), $"{d.Code} - {d.Name}")).ToList();
}
