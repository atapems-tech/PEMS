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
public sealed record WorkOrderCrewRow(int Id, string Code, string Name, string Members);
public sealed record WorkOrderChoiceRow(string Value, string Label);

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

    private async Task<PEMS.Domain.Entities.WorkOrder?> OrderAsync(int id) => await context.WorkOrders.AsNoTracking().Include(x => x.Equipment).FirstOrDefaultAsync(x => x.WorkOrderId == id);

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

    [PEMS.Application.Common.PemsOperation("WorkOrderDetail", "Crews", "WorkOrder.View")]
    public async Task<List<WorkOrderCrewRow>> CrewsAsync(int id)
        => (await context.Crews.AsNoTracking().Include(x => x.Members).ThenInclude(m => m.Employee).Where(x => x.WorkOrderId == id && x.IsActive).ToListAsync())
            .Select(c => new WorkOrderCrewRow(c.CrewId, c.Code, c.Name, string.Join(", ", c.Members.Where(m => m.IsActive).Select(m => m.Employee != null ? m.Employee.FirstName + " " + m.Employee.LastName : "#" + m.EmployeeId)))).ToList();

    // the choices of the forms: the same lists the old page offered (teams and employees of the responsible discipline when it is set)
    [PEMS.Application.Common.PemsOperation("WorkOrderDetail", "TeamOptions", "WorkOrder.View")]
    public async Task<List<WorkOrderChoiceRow>> TeamOptionsAsync(int id)
    {
        var wo = await OrderAsync(id);
        var q = context.Teams.AsNoTracking().Where(x => x.IsActive);
        if (wo?.ResponsibleDisciplineId is { } d) q = q.Where(x => x.MaintenanceGroup!.DisciplineId == d);
        return await q.OrderBy(x => x.Name).Select(x => new WorkOrderChoiceRow(x.TeamId.ToString(), x.Name)).ToListAsync();
    }

    [PEMS.Application.Common.PemsOperation("WorkOrderDetail", "EmployeeOptions", "WorkOrder.View")]
    public async Task<List<WorkOrderChoiceRow>> EmployeeOptionsAsync(int id)
    {
        var wo = await OrderAsync(id);
        var q = context.Employees.AsNoTracking().Where(x => x.IsActive);
        if (wo?.ResponsibleDisciplineId is { } d) q = q.Where(x => x.DisciplineId == d);
        return await q.OrderBy(x => x.FirstName).ThenBy(x => x.LastName).Select(x => new WorkOrderChoiceRow(x.EmployeeId.ToString(), x.FirstName + " " + x.LastName)).ToListAsync();
    }

    // the failure catalogue of the class of the equipment and its parents (and the general modes), the same rule as the completion form
    [PEMS.Application.Common.PemsOperation("WorkOrderDetail", "FailureModeOptions", "WorkOrder.View")]
    public async Task<List<WorkOrderChoiceRow>> FailureModeOptionsAsync(int id)
    {
        var wo = await OrderAsync(id);
        var classChain = new HashSet<int>();
        for (int? cid = wo?.Equipment?.EquipmentClassId; cid.HasValue && classChain.Add(cid.Value);)
            cid = await context.EquipmentClasses.Where(c => c.EquipmentClassId == cid.Value).Select(c => c.ParentEquipmentClassId).FirstOrDefaultAsync();
        var q = context.FailureModes.AsNoTracking().Where(x => x.IsActive);
        if (classChain.Count > 0) q = q.Where(x => x.EquipmentClassId == null || classChain.Contains(x.EquipmentClassId.Value));
        return await q.OrderBy(x => x.DisplayOrder).ThenBy(x => x.Name).Select(x => new WorkOrderChoiceRow(x.Code, x.Code + " - " + x.Name)).ToListAsync();
    }
}
