using System.Globalization;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;

namespace PEMS.Web.Functions.Warehouse;

/// <summary>The head of a warehouse intake (one row): the work order, its status and the state of the intake (Open, Sourced, NotRequested).</summary>
public sealed record WarehouseIntakeHeaderRow(int WorkOrderId, string WorkOrderNumber, string WorkOrderStatus, string State, DateTime? RequestedDate, int OpenLines, bool CanSource = false)
{
    /// <summary>SCRUM-947: the baseline state pill (Waiting for the warehouse, All stock lines sourced, Not requested) and the notes under the lines (no permission, nothing left).</summary>
    public bool IsOpen => State == "Open";
    public bool IsSourced => State == "Sourced";
    public bool IsNotRequested => State == "NotRequested";
    public bool NoPermission => !CanSource;
    public bool NothingLeft => CanSource && OpenLines == 0;
}

/// <summary>One material line of the work order as the storekeeper sees it.</summary>
public sealed record WarehouseIntakeLineRow(int WorkOrderMaterialId, string Material, string Supply, string Required, string Sourced, decimal Unsourced, string Requisitions);

/// <summary>
/// SCRUM-1341 (W5-S): in the named-function home of the module warehouse: the operations of the area WarehouseIntake, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-665: what WarehouseIntakeController showed and did, as operations over IWarehouseIntakeService (the service keeps the rules and the error keys).
/// Contract: The warehouse intake of work-order materials as operations (SCRUM-665). The reads are the same GetAsync of IWarehouseIntakeService; the writes call SourceAsync with the same actor (employee, roles, user name from the context). The per-line quantities of the old form became two commands: everything open from one warehouse, or one line with its quantity.
/// </summary>
public sealed class WarehouseIntakeFunctions(IWarehouseIntakeService service, IPermissionService permissions)
{
    private static string Number(decimal value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    [PEMS.Application.Common.PemsOperation("WarehouseIntake", "Header", "StoreRequisition.View")]
    public async Task<List<WarehouseIntakeHeaderRow>> HeaderAsync(int workOrderId, List<string>? userRoles = null)
    {
        var intake = await service.GetAsync(workOrderId);
        if (intake is null) return [];
        var open = intake.Lines.Count(l => l.SupplyCode == WorkOrderMaterialSupplyCodes.Stock && l.UnsourcedQuantity > 0);
        var state = intake.IsOpen ? "Open" : open == 0 ? "Sourced" : "NotRequested";
        // the baseline controller: sourcing needs StoreRequisition.Create
        var canSource = userRoles is not null && await permissions.HasPermissionAsync(userRoles, "StoreRequisition", "Create");
        return [new WarehouseIntakeHeaderRow(intake.WorkOrderId, intake.WorkOrderNumber, intake.WorkOrderStatus, state, intake.RequestedDate, open, canSource)];
    }

    [PEMS.Application.Common.PemsOperation("WarehouseIntake", "Lines", "StoreRequisition.View")]
    public async Task<List<WarehouseIntakeLineRow>> LinesAsync(int workOrderId)
    {
        var intake = await service.GetAsync(workOrderId);
        if (intake is null) return [];
        return intake.Lines.Select(l => new WarehouseIntakeLineRow(l.WorkOrderMaterialId, $"{l.MaterialCode} - {l.MaterialDescription}", l.SupplyCode,
            $"{Number(l.RequiredQuantity)} {l.UnitName}".Trim(), l.SupplyCode == WorkOrderMaterialSupplyCodes.Stock ? Number(l.SourcedQuantity) : "-",
            l.SupplyCode == WorkOrderMaterialSupplyCodes.Stock ? l.UnsourcedQuantity : 0m,
            string.Join("; ", l.Requisitions.Select(r => $"{r.RequisitionNumber} · {r.WarehouseCode} · {r.Status} · {Number(r.Quantity)}")))).ToList();
    }

    /// <summary>Raises the Draft store requisition for every open stock line, each at its full unsourced quantity, from the chosen warehouse.</summary>
    [PEMS.Application.Common.PemsOperation("WarehouseIntake", "SourceAll", "StoreRequisition.Create")]
    public async Task<WarehouseIntakeResult> SourceAllAsync(int workOrderId, int warehouseId, WarehouseIntakeActor actor)
    {
        var intake = await service.GetAsync(workOrderId);
        if (intake is null) return WarehouseIntakeResult.Fail("Whi_Err_NotFound");
        var quantities = intake.Lines.Where(l => l.SupplyCode == WorkOrderMaterialSupplyCodes.Stock && l.UnsourcedQuantity > 0).ToDictionary(l => l.WorkOrderMaterialId, l => l.UnsourcedQuantity);
        return await service.SourceAsync(workOrderId, warehouseId, quantities, actor);
    }

    /// <summary>Raises the Draft store requisition for one line and the quantity the storekeeper types (never more than the unsourced quantity; the service checks).</summary>
    [PEMS.Application.Common.PemsOperation("WarehouseIntake", "SourceLine", "StoreRequisition.Create")]
    public Task<WarehouseIntakeResult> SourceLineAsync(int workOrderId, int workOrderMaterialId, int warehouseId, decimal quantity, WarehouseIntakeActor actor)
        => service.SourceAsync(workOrderId, warehouseId, new Dictionary<int, decimal> { [workOrderMaterialId] = quantity }, actor);
}
