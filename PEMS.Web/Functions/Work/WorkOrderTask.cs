using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using PEMS.Application.Common;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Workflow;
using PEMS.Web.Definitions;
using PEMS.Web.Resources;
using PEMS.WorkflowPlatform.Interfaces;

namespace PEMS.Web.Functions.Work;

/// <summary>
/// SCRUM-1334 (W4-M): in the named-function home of the module work: the operations of the area WorkOrderTask, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-764: the task check-off, labor entry, supply code and warehouse request of WorkOrderController (same rules and messages); the section guard is the sectionGuard of the action definition.
/// Contract: SCRUM-764: the task check-off, the labor entry and the warehouse and supply commands of WorkOrderController as operations. The work order section guard (section x phase x permission, with the denial record and the change log) is the <c>sectionGuard</c> of each action definition; the module permission floor (WorkOrder.Edit) is the one of the operation. The details page, the status steps, create and the discipline review stay on the controller.
/// </summary>
public sealed class WorkOrderTaskFunctions(PEMSDbContext context, IWorkOrderLaborService labor, IDefinedReads reads, IWorkflowRuntime runtime, IStringLocalizer<SharedResource> localizer, IPreProcurementService? preProcurement = null)
{

    // both ids are queried together, so a task of another work order is never even read
    private Task<WorkOrderTask?> OwnedTaskAsync(int workOrderTaskId, int workOrderId)
        => context.WorkOrderTasks.FirstOrDefaultAsync(x => x.WorkOrderTaskId == workOrderTaskId && x.WorkOrderId == workOrderId);

    /// <summary>Marks a task of the work order done (both ids must belong together: a task of another work order is never touched).</summary>
    [PemsOperation("WorkOrderTask", "Complete", "WorkOrder.Edit")]
    public async Task<(bool Success, string? Error)> CompleteTaskAsync(int workOrderTaskId, int workOrderId, string? userName)
    {
        var task = await OwnedTaskAsync(workOrderTaskId, workOrderId);
        if (task == null) return (false, "NotFound");
        task.IsCompleted = true;
        task.CompletedBy = userName;
        task.CompletedDate = DateTime.Now;
        await context.SaveChangesAsync();
        return (true, null);
    }

    [PemsOperation("WorkOrderTask", "Reopen", "WorkOrder.Edit")]
    public async Task<(bool Success, string? Error)> ReopenTaskAsync(int workOrderTaskId, int workOrderId)
    {
        var task = await OwnedTaskAsync(workOrderTaskId, workOrderId);
        if (task == null) return (false, "NotFound");
        task.IsCompleted = false;
        task.CompletedBy = null;
        task.CompletedDate = null;
        await context.SaveChangesAsync();
        return (true, null);
    }

    [PemsOperation("WorkOrderLabor", "AddEntry", "WorkOrder.Edit")]
    public async Task<(bool Success, string? Error)> AddLaborEntryAsync(int workOrderId, int employeeId, int? teamId, DateTime workDate, decimal regularHours, decimal overtimeHours, string? notes, int? actorEmployeeId, List<string> userRoles)
    {
        try
        {
            await labor.AddLaborEntryAsync(workOrderId, employeeId, teamId, workDate, regularHours, overtimeHours, notes, new WorkOrderActor(actorEmployeeId, userRoles), isCorrection: true);
            return (true, null);
        }
        catch (Exception ex) { return (false, ex.Message); }
    }

    /// <summary>The supply code of a required material (Stock through the warehouse intake, or DirectPurchase to procurement).</summary>
    [PemsOperation("WorkOrderWarehouse", "SetSupplyCode", "WorkOrder.Edit")]
    public async Task<(bool Success, string? Error)> SetMaterialSupplyCodeAsync(int workOrderMaterialId, int workOrderId, string supplyCode)
    {
        var refusal = await context.WorkOrderMaterials.AnyAsync(x => x.WorkOrderMaterialId == workOrderMaterialId && x.WorkOrderId == workOrderId && x.WorkOrder!.IsActive)
            ? await reads.RunAsync("work-order-material-supply", new { id = workOrderMaterialId, supplyCode }) : "NotFound";
        return (refusal is null, refusal);
    }

    /// <summary>Sends the unsourced stock lines to the warehouse queue and the direct-purchase lines to the procurement queue.</summary>
    [PemsOperation("WorkOrderWarehouse", "RequestMaterials", "WorkOrder.Edit")]
    public async Task<(bool Success, string? Error)> RequestWarehouseMaterialsAsync(int workOrderId, int? actorEmployeeId, List<string> userRoles, string? userName)
    {
        // direct-purchase lines go to the procurement queue; stock lines go to the warehouse queue
        var purchase = preProcurement == null ? null : await preProcurement.RaiseDirectPurchaseLinesAsync(workOrderId, new PreProcurementActor(actorEmployeeId, userRoles, userName));
        // the shipped source says why the intake cannot start (a text key), or an empty text
        var stock = (await reads.RowsAsync<WorkOrderIntakeLine>("work-order-intake-lines", new { id = workOrderId })).FirstOrDefault()?.Refusal ?? "Whi_Err_NothingToRequest";
        if (stock == "") await runtime.StartInstanceAsync(WarehouseIntakeFlow.Module, WarehouseIntakeFlow.BusinessObjectType, workOrderId, WarehouseIntakeFlow.Category, null, actorEmployeeId);
        if (stock == "" || purchase is { Success: true, Count: > 0 }) return (true, null);
        return (false, localizer[purchase is { Success: false } ? purchase.Error! : stock].Value);
    }
}
