using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using PEMS.Application.Common;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Web.Resources;

namespace PEMS.Web.Functions.Work;

/// <summary>
/// SCRUM-1334 (W4-M): in the named-function home of the module work: the labor entry, supply code and warehouse request operations of the work order; SCRUM-1250: the task check-off is steps of the details page (entity.update behind the phase steps). Was moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-764: the task check-off, labor entry, supply code and warehouse request of WorkOrderController (same rules and messages); the phase access of the work order is the phaseGuard of the action definition.
/// Contract: SCRUM-764: the task check-off, the labor entry and the warehouse and supply commands of WorkOrderController as operations. The phase access of the work order (part x phase x permission, with the denial record and the change log) is the <c>phaseGuard</c> of each action definition; the module permission floor (WorkOrder.Edit) is the one of the operation. The details page, the status steps, create and the discipline review stay on the controller.
/// </summary>
public sealed class WorkOrderTaskFunctions(PEMSDbContext context, IWorkOrderLaborService labor, IWarehouseIntakeService warehouseIntake, IStringLocalizer<SharedResource> localizer, IPreProcurementService? preProcurement = null)
{

    [PEMS.Application.Common.PemsOperation("WorkOrderLabor", "AddEntry", "WorkOrder.Edit")]
    public async Task<(bool Success, string? Error)> AddLaborEntryAsync(int workOrderId, int employeeId, int? teamId, DateTime workDate, decimal regularHours, decimal overtimeHours, string? notes, int? actorEmployeeId, List<string> userRoles)
    {
        try
        {
            await labor.AddLaborEntryAsync(workOrderId, employeeId, teamId, workDate, regularHours, overtimeHours, notes, new WorkOrderActor(actorEmployeeId, userRoles), isCorrection: true);
            return (true, null);
        }
        catch (LaborRateMissingException ex) { return (false, ex.Message); }
        catch (Exception ex) { return (false, ex.Message); }
    }

    private string Text(string key) => localizer[key].Value;

    /// <summary>The supply code of a required material (Stock through the warehouse intake, or DirectPurchase to procurement).</summary>
    [PEMS.Application.Common.PemsOperation("WorkOrderWarehouse", "SetSupplyCode", "WorkOrder.Edit")]
    public async Task<(bool Success, string? Error)> SetMaterialSupplyCodeAsync(int workOrderMaterialId, int workOrderId, string supplyCode, int? actorEmployeeId, List<string> userRoles, string? userName)
    {
        if (!await context.WorkOrderMaterials.AnyAsync(x => x.WorkOrderMaterialId == workOrderMaterialId && x.WorkOrderId == workOrderId)) return (false, "NotFound");
        var r = await warehouseIntake.SetSupplyCodeAsync(workOrderMaterialId, supplyCode, new WarehouseIntakeActor(actorEmployeeId, userRoles, userName));
        return r.Success ? (true, null) : (false, Text(r.Error!));
    }

    /// <summary>Sends the unsourced stock lines to the warehouse queue and the direct-purchase lines to the procurement queue.</summary>
    [PEMS.Application.Common.PemsOperation("WorkOrderWarehouse", "RequestMaterials", "WorkOrder.Edit")]
    public async Task<(bool Success, string? Error)> RequestWarehouseMaterialsAsync(int workOrderId, int? actorEmployeeId, List<string> userRoles, string? userName)
    {
        var actor = new WarehouseIntakeActor(actorEmployeeId, userRoles, userName);
        // direct-purchase lines go to the procurement queue; stock lines go to the warehouse queue
        var purchase = preProcurement == null ? null : await preProcurement.RaiseDirectPurchaseLinesAsync(workOrderId, new PreProcurementActor(actor.EmployeeId, actor.Roles, actor.UserName));
        var stock = await warehouseIntake.RequestMaterialsAsync(workOrderId, actor);
        if (stock.Success || purchase is { Success: true, Count: > 0 }) return (true, null);
        return (false, Text(purchase is { Success: false } ? purchase.Error! : stock.Error!));
    }
}
