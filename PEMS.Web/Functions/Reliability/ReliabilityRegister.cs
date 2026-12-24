using PEMS.Application.Interfaces;
using PEMS.Web.Security;
using PEMS.Web.Services;

namespace PEMS.Web.Functions.Reliability;

/// <summary>
/// SCRUM-1323 (W2-M): in the named-function home of the module reliability: the operations of the area ReliabilityRegister, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-692, 693, 745: see <see cref="IReliabilityRegisterOperations"/>; the logic is the one of the controllers, moved without change.
/// Contract: Write commands of the equipment controller as operations (SCRUM-692): the placement of an equipment (functional location, parent, installation date) and its details. The permissions are the ones the controllers checked.
/// </summary>
public sealed class ReliabilityRegisterFunctions(IEquipmentService equipment, ICurrentUserService currentUser)
{
    [PEMS.Application.Common.PemsOperation("Equipment", "AssignFoundation", "Equipment.Edit")]
    public Task<(bool Success, string? Error)> AssignFoundationAsync(int equipmentId, int? functionalLocationId = null, int? parentEquipmentId = null, DateTime? installationDate = null)
        => equipment.AssignFoundationAsync(equipmentId, functionalLocationId, parentEquipmentId, installationDate, currentUser.UserName);

    [PEMS.Application.Common.PemsOperation("Equipment", "UpdateDetails", "Equipment.Edit")]
    public Task<(bool Success, string? Error)> UpdateDetailsAsync(
        int equipmentId, string tagNumber, string name, string equipmentType, int projectId, int disciplineId,
        string? manufacturer = null, string? model = null, string? status = null, string? area = null, string? pidNumber = null,
        int? functionalLocationId = null, int? parentEquipmentId = null, DateTime? installationDate = null, string? description = null)
        => equipment.UpdateDetailsAsync(
            equipmentId, tagNumber, name, equipmentType, projectId, disciplineId,
            manufacturer, model, status, area, pidNumber,
            functionalLocationId, parentEquipmentId, installationDate, description, currentUser.UserName);
}
