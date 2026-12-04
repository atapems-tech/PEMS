namespace PEMS.Application.Interfaces;

public sealed record FailureModeCatalogRow(int FailureModeId, string Code, string Name, string? NameFa, string? EquipmentClassName, string Causes);
public sealed record FailureModeFormRow(int FailureModeId, string Code, string Name, string? NameFa, string? Description, int? EquipmentClassId, string CauseIds, bool IsActive);

/// <summary>
/// The failure mode catalogue list, the saved values of its edit form and the choices of the form as operations (SCRUM-698). FailureModeCatalogController checked MaintenanceMasterData.View on the list and
/// the same module on the form (Create / Edit, kept by the write operations), so every read carries MaintenanceMasterData.View.
/// Since SCRUM-1074 the equipment class choices and filter read EquipmentClass through entity-options and the entity grid ("{Name} ({Code})", active ones, by name), and the cause choices read FailureCause through entity-options under a MaintenanceMasterData.View read grant.
/// </summary>
public interface IFailureModeCatalogPagesOperations
{
    [PEMS.Application.Common.PemsOperation("FailureModePage", "List", "MaintenanceMasterData.View")]
    Task<List<FailureModeCatalogRow>> ListAsync(int? classId = null, string? q = null);

    [PEMS.Application.Common.PemsOperation("FailureModePage", "One", "MaintenanceMasterData.Edit")]
    Task<List<FailureModeFormRow>> OneAsync(int failureModeId);
}
