using Microsoft.Extensions.Localization;
using PEMS.Application.Common;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Web.Resources;
using PEMS.Web.Security;

namespace PEMS.Web.Functions.Maintenance;

public sealed record FailureModeCatalogRow(int FailureModeId, string Code, string Name, string? NameFa, string? EquipmentClassName, string Causes);
public sealed record FailureModeFormRow(int FailureModeId, string Code, string Name, string? NameFa, string? Description, int? EquipmentClassId, string CauseIds, bool IsActive);

/// <summary>
/// SCRUM-1319 (W1-M, G-NF): the failure mode catalogue of the module maintenance, in the named-function home: the save (SCRUM-695, was FailureModeCatalogOperations) and the reads
/// (SCRUM-698, was FailureModeCatalogPagesOperations) over the catalogue service, with the same operations, permissions, validation and texts. FailureModeCatalogController checked
/// MaintenanceMasterData.View on the list and the same module on the form (Create / Edit, kept by the write operations). Since SCRUM-1074 switching a failure mode active or inactive runs
/// on entity.update (failure-mode-toggle, failure-mode-deactivate), and the class and cause choices read through entity-options.
/// </summary>
public sealed class FailureModeCatalogFunctions(IFailureModeCatalogService catalog, IStringLocalizer<SharedResource> localizer)
{
    [PemsOperation("FailureMode", "Create", "MaintenanceMasterData.Create")]
    public Task<(bool Success, string? Error)> CreateAsync(string code, string name, string? nameFa = null, string? description = null, int? equipmentClassId = null, List<int>? causeIds = null, bool isActive = true)
        => SaveAsync(null, code, name, nameFa, description, equipmentClassId, causeIds, isActive);

    [PemsOperation("FailureMode", "Edit", "MaintenanceMasterData.Edit")]
    public Task<(bool Success, string? Error)> EditAsync(int failureModeId, string code, string name, string? nameFa = null, string? description = null, int? equipmentClassId = null, List<int>? causeIds = null, bool isActive = true)
        => SaveAsync(failureModeId, code, name, nameFa, description, equipmentClassId, causeIds, isActive);

    [PemsOperation("FailureModePage", "List", "MaintenanceMasterData.View")]
    public async Task<List<FailureModeCatalogRow>> ListAsync(int? classId = null, string? q = null)
        => (await catalog.SearchAsync(classId, q, 200)).Select(m => new FailureModeCatalogRow(m.FailureModeId, m.Code, m.Name, m.NameFa, m.EquipmentClassName,
            string.Join(", ", m.Causes.Select(c => string.IsNullOrWhiteSpace(c.NameFa) ? c.Name : c.Name + " / " + c.NameFa)))).ToList();

    [PemsOperation("FailureModePage", "One", "MaintenanceMasterData.Edit")]
    public async Task<List<FailureModeFormRow>> OneAsync(int failureModeId)
    {
        var dto = await catalog.GetAsync(failureModeId);
        return dto is null ? [] : [new FailureModeFormRow(dto.FailureModeId ?? failureModeId, dto.Code, dto.Name, dto.NameFa, dto.Description, dto.EquipmentClassId, string.Join(",", dto.CauseIds), dto.IsActive)];
    }

    private async Task<(bool Success, string? Error)> SaveAsync(int? id, string code, string name, string? nameFa, string? description, int? equipmentClassId, List<int>? causeIds, bool isActive)
    {
        var result = await catalog.SaveAsync(new FailureModeEditDto
        {
            FailureModeId = id, Code = code, Name = name, NameFa = nameFa, Description = description, EquipmentClassId = equipmentClassId, CauseIds = causeIds ?? [], IsActive = isActive
        });
        return result.Success ? (true, null) : (false, string.Join(" ", localizer.TranslateAll(result.Errors)));
    }
}
