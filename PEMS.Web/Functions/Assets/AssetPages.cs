using PEMS.Application.Interfaces;

namespace PEMS.Web.Functions.Assets;

public sealed record AssetListRow(int Id, string AssetNumber, string EquipmentTag, string EquipmentName, string MaintenanceClass, string Status, DateTime? CommissioningDate, string CriticalityClass, int OpenWorkOrderCount, string FunctionalLocation);
public sealed record AssetHeadRow(int Id, string AssetNumber, string EquipmentTag, string EquipmentName, string ManufacturerModel, string FunctionalLocation, string FunctionalLocationText, string MaintenanceClass, DateTime? CommissioningDate,
    string Status, string CriticalityClass, string RiskLevel, bool IsActive, string Description, int OpenWorkOrders, decimal TotalCost, DateTime? LatestMaintenanceDate, string LatestAction, string LatestTechnician, string LatestDuration);
public sealed record AssetWorkOrderRow(int Id, string WorkOrderNo, string Description, string Status, DateTime? CreatedDate);
public sealed record AssetInspectionRow(int Id, string InspectionType, DateTime? InspectionDate, string Inspector, string Result);
public sealed record AssetFailureRow(int Id, DateTime FailureDate, string FailureMode, string FailureCause, string DowntimeHours);

/// <summary>
/// SCRUM-1323 (W2-M): in the named-function home of the module assets: the operations of the area AssetPages, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-670: the asset list, the passport head and its work orders, inspections and failures over the asset service (reads, signed-in users, as the controller checked).
/// SCRUM-1250 (ERP round 1): the functional location list, its choices and its write rules are the model assets.functional-location and the rules of the entity writes.
/// </summary>
public sealed class AssetPagesFunctions(IAssetService assets)
{
    private const int RowLimit = 5000;

    [PEMS.Application.Common.PemsOperation("Asset", "List")]
    public async Task<List<AssetListRow>> AssetListAsync()
        => (await assets.GetListAsync(1, RowLimit, null, null)).Items
            .Select(a => new AssetListRow(a.AssetId, a.AssetNumber, a.EquipmentTagNumber, a.EquipmentName, a.MaintenanceClass ?? "", a.Status, a.CommissioningDate, a.CriticalityClass ?? "", a.OpenWorkOrderCount, a.FunctionalLocationBreadcrumb ?? "")).ToList();

    [PEMS.Application.Common.PemsOperation("Asset", "Head")]
    public async Task<List<AssetHeadRow>> AssetHeadAsync(int id)
    {
        var a = await assets.GetDetailsAsync(id);
        if (a == null) return [];
        var m = a.LatestMaintenance;
        return [new(a.AssetId, a.AssetNumber, a.EquipmentTagNumber, a.EquipmentName, $"{a.Manufacturer} / {a.Model}", a.FunctionalLocationBreadcrumb ?? "", a.FunctionalLocation ?? "", a.MaintenanceClass ?? "", a.CommissioningDate, a.Status,
            a.CriticalityClass ?? "", a.RiskLevel ?? "", a.IsActive, a.Description ?? "", a.WorkOrders.Count(w => w.Status != "Completed" && w.Status != "Closed"), a.TotalCost, m?.ExecutionDate, m?.ActionTaken ?? "", m?.Technician ?? "",
            m?.DurationHours?.ToString("N1") ?? "")];
    }

    [PEMS.Application.Common.PemsOperation("Asset", "WorkOrders")]
    public async Task<List<AssetWorkOrderRow>> AssetWorkOrdersAsync(int id)
        => (await assets.GetDetailsAsync(id))?.WorkOrders.Select(w => new AssetWorkOrderRow(w.WorkOrderId, w.WorkOrderNo ?? "", w.Description ?? "", w.Status, w.CreatedDate)).ToList() ?? [];

    [PEMS.Application.Common.PemsOperation("Asset", "Inspections")]
    public async Task<List<AssetInspectionRow>> AssetInspectionsAsync(int id)
        => (await assets.GetDetailsAsync(id))?.Inspections.Select(i => new AssetInspectionRow(i.InspectionRecordId, i.InspectionType ?? "", i.InspectionDate, i.Inspector ?? "", i.Result ?? "")).ToList() ?? [];

    [PEMS.Application.Common.PemsOperation("Asset", "Failures")]
    public async Task<List<AssetFailureRow>> AssetFailuresAsync(int id)
        => (await assets.GetDetailsAsync(id))?.Failures.Select(f => new AssetFailureRow(f.FailureRecordId, f.FailureDate, f.FailureMode, f.FailureCause ?? "", f.DowntimeHours?.ToString("N1") ?? "")).ToList() ?? [];
}
