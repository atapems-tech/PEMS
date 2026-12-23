using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;

namespace PEMS.Web.Functions.Assets;

/// <summary>
/// SCRUM-1339 (W5-M): in the named-function home of the module assets: the operations of the area EquipmentPages, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-692: the equipment list and the passport over the same services the controller called.
/// Contract: The equipment list and the digital equipment passport as operations (SCRUM-692): the list (the service page of all equipment, the grid pages it in the browser), the passport (the service answer; the data sources reach its parts with their <c>path</c>: Equipment, Documents, VDRItems, RelatedMRs, WorkOrders, WorkRequests, Strategies, Plans, NonConformanceReports, MOCs, TechnicalQueries, SuggestedLinks, Instrument, Asset, MechanicalEquipment, ConditionMonitoring), the inspections, the pending classification suggestion and its explanation, the maintenance intelligence and the choices of the create form. EquipmentController checked no permission on its reads, so the operations carry none (signed-in users only, as before); the create is an entity action with the permission the controller checked (Equipment.Create).
/// </summary>
public sealed class EquipmentPagesFunctions(IEquipmentService equipment, IMaintenanceIntelligenceService intelligence)
{
    private const int RowLimit = 5000;

    [PEMS.Application.Common.PemsOperation("EquipmentPage", "List")]
    public async Task<List<EquipmentDto>> ListAsync() => (await equipment.GetPagedAsync(1, RowLimit)).Items.ToList();

    [PEMS.Application.Common.PemsOperation("EquipmentPage", "Passport")]
    public Task<EquipmentPassportDto?> PassportAsync(int id) => equipment.GetPassportAsync(id);

    [PEMS.Application.Common.PemsOperation("EquipmentPage", "MaintenanceIntelligence")]
    public Task<EquipmentMaintenanceIntelligenceDto?> MaintenanceIntelligenceAsync(int id) => intelligence.GetForEquipmentAsync(id);
}
