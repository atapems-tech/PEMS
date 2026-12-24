using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using PEMS.Application.Common;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Web.Definitions;
using PEMS.Web.Resources;
using PEMS.Web.Security;

namespace PEMS.Web.Functions.Work;

public sealed record WorkOrderMaterialRow(int Id, string Material, decimal RequiredQuantity, string SupplyCode, string Sourced, string? Requisitions, bool CanSetSupply, bool CanRemove);
public sealed record WorkOrderIntakeRow(int Id, string State, bool CanRequest, bool IsOpen);

/// <summary>
/// SCRUM-1334 (W4-M): in the named-function home of the module work: the operations of the area WorkOrderDetails, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-831: the read side of the work order details page in sections (see WorkOrderDetailsFunctions); the same rules and the same services as WorkOrderController.Details.
/// Contract: SCRUM-831: the read side of WorkOrderController.Details, in sections (the page is a definition over these rows; the commands are the existing work-order-* actions). WorkOrder.View is the right the controller checked.
/// </summary>
public sealed class WorkOrderDetailsFunctions(PEMSDbContext context, ICurrentUserService currentUser, IPermissionService permissions,
    IRecordPhaseAccess phaseAccess, IWarehouseIntakeService warehouseIntake, IStringLocalizer<SharedResource> localizer)
{
    // the model whose phase access (access.phaseAccess) says what each part of a work order allows
    private const string Model = "work.work-order";

    private string T(string? key) { if (string.IsNullOrEmpty(key)) return ""; var s = localizer[key]; return s.ResourceNotFound ? key : s.Value; }

    private Task<PhasePage?> PageAsync(int id) => phaseAccess.PageAsync(Model, id, currentUser.Roles);

    [PEMS.Application.Common.PemsOperation("WorkOrderDetail", "Materials", "WorkOrder.View")]
    public async Task<List<WorkOrderMaterialRow>> MaterialsAsync(int id)
    {
        var can = (await PageAsync(id))?.Shows("RequiredMaterials") ?? false;
        var intake = await warehouseIntake.GetAsync(id);
        var rows = await context.WorkOrderMaterials.AsNoTracking().Include(x => x.MaterialItem).Where(x => x.WorkOrderId == id).ToListAsync();
        return rows.Select(rm =>
        {
            var il = intake?.Lines.FirstOrDefault(l => l.WorkOrderMaterialId == rm.WorkOrderMaterialId);
            var sourcedAlready = il != null && il.Requisitions.Count > 0;
            var sourced = il != null && rm.SupplyCode == PEMS.Domain.Entities.WorkOrderMaterialSupplyCodes.Stock ? il.SourcedQuantity.ToString("0.###") + " / " + il.RequiredQuantity.ToString("0.###") : "-";
            return new WorkOrderMaterialRow(rm.WorkOrderMaterialId, rm.MaterialItem != null ? rm.MaterialItem.MaterialCode + " - " + rm.MaterialItem.Description : "-", rm.RequiredQuantity, T("Whi_Supply_" + rm.SupplyCode), sourced,
                il == null ? null : string.Join(", ", il.Requisitions.Select(r => r.RequisitionNumber + " (" + r.WarehouseCode + ")")), can && !sourcedAlready, can);
        }).ToList();
    }

    [PEMS.Application.Common.PemsOperation("WorkOrderDetail", "Intake", "WorkOrder.View")]
    public async Task<List<WorkOrderIntakeRow>> IntakeAsync(int id)
    {
        var intake = await warehouseIntake.GetAsync(id);
        if (intake == null || intake.Lines.Count == 0) return [];
        var unsourced = intake.Lines.Where(l => l.UnsourcedQuantity > 0).ToList();
        var hasDirect = intake.Lines.Any(l => l.SupplyCode == PEMS.Domain.Entities.WorkOrderMaterialSupplyCodes.DirectPurchase);
        var canEdit = await permissions.HasPermissionAsync(currentUser.Roles, "WorkOrder", "Edit");
        if (intake.IsOpen) return [new WorkOrderIntakeRow(id, T("Whi_State_Open"), false, true)];
        if (unsourced.Count == 0 && !hasDirect) return [new WorkOrderIntakeRow(id, T("Whi_State_Sourced"), false, false)];
        return [new WorkOrderIntakeRow(id, T("Whi_State_NotRequested"), canEdit, false)];
    }
}
