namespace PEMS.Application.Interfaces;

/// <summary>
/// The spare part usage and return of a Work Order as service operations (SCRUM-437; SCRUM-1250: the required skills and materials are steps of the details page). The logic used to sit in the controller; it lives
/// here so an action definition can run it (operation.invoke, with the section guard as a setting of the definition) and every rule is kept: the row must belong to the work order,
/// stock is checked and issued in one save.
/// The section x phase x permission decision is NOT here: it is the sectionGuard of the action definition. The floor permission of each operation is "WorkOrder.Edit".
/// </summary>
public interface IWorkOrderChildService
{
    [PEMS.Application.Common.PemsOperation("WorkOrderSpare", "AddUsage", "WorkOrder.Edit")]
    Task<(bool Success, string? Error)> AddSpareUsageAsync(int workOrderId, int materialItemId, decimal quantity, decimal? unitCost, int? actorEmployeeId);

    [PEMS.Application.Common.PemsOperation("WorkOrderSpare", "ReturnUsage", "WorkOrder.Edit")]
    Task<(bool Success, string? Error)> ReturnSpareUsageAsync(int maintenanceSpareUsageId, int workOrderId, decimal returnQuantity, string? reason, int? actorEmployeeId);
}
