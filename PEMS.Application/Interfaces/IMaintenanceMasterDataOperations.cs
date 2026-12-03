using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

/// <summary>One master data line of any list of the maintenance master data page: code, name, the details in one text, active.</summary>
public sealed record MasterDataRow(int Id, string Code, string Name, string Detail, bool IsActive);

/// <summary>
/// The maintenance master data (SCRUM-723) as operations. The lists of the old page are read operations (one row shape), and every create, toggle, move and update command of MaintenanceMasterDataController is an operation with the
/// same validation and messages (MaintenanceMasterData.Create for the new rows, MaintenanceMasterData.Edit for the toggles and updates). Each message of the old page is the answer text; the success texts are in the action definitions.
/// </summary>
public interface IMaintenanceMasterDataOperations
{
    [PEMS.Application.Common.PemsOperation("MaintenanceMasterDataPage", "Groups", "MaintenanceMasterData.View")]
    Task<List<MasterDataRow>> GroupsAsync();

    [PEMS.Application.Common.PemsOperation("MaintenanceMasterDataPage", "Skills", "MaintenanceMasterData.View")]
    Task<List<MasterDataRow>> SkillsAsync();

    [PEMS.Application.Common.PemsOperation("MaintenanceMasterDataPage", "Qualifications", "MaintenanceMasterData.View")]
    Task<List<MasterDataRow>> QualificationsAsync();

    [PEMS.Application.Common.PemsOperation("MaintenanceMasterDataPage", "Certifications", "MaintenanceMasterData.View")]
    Task<List<MasterDataRow>> CertificationsAsync();

    [PEMS.Application.Common.PemsOperation("MaintenanceMasterDataPage", "FailureModes", "MaintenanceMasterData.View")]
    Task<List<MasterDataRow>> FailureModesAsync();

    [PEMS.Application.Common.PemsOperation("MaintenanceMasterDataPage", "DisciplinesChoices", "MaintenanceMasterData.View")]
    Task<List<ReportChoiceRow>> DisciplinesChoicesAsync();

    [PEMS.Application.Common.PemsOperation("MaintenanceMasterData", "CreateSubGroup", "MaintenanceMasterData.Create")]
    Task<(bool Success, string? Error)> CreateSubGroupAsync(string code, string name, int disciplineId, int parentMaintenanceGroupId, string? description);

    [PEMS.Application.Common.PemsOperation("MaintenanceMasterData", "MoveGroup", "MaintenanceMasterData.Edit")]
    Task<(bool Success, string? Error)> MoveGroupAsync(int maintenanceGroupId, int? newParentMaintenanceGroupId);

    [PEMS.Application.Common.PemsOperation("MaintenanceMasterData", "CreateMaintenanceActivity", "MaintenanceMasterData.Create")]
    Task<(bool Success, string? Error)> CreateMaintenanceActivityAsync(string code, string name, string? nameFa, int maintenanceGroupId, int? maintenanceTypeId, string? description);

    [PEMS.Application.Common.PemsOperation("MaintenanceMasterData", "CreateEvaluationProfile", "MaintenanceMasterData.Create")]
    Task<(bool Success, string? Error)> CreateEvaluationProfileAsync(string code, string name, string? nameFa, string variableType, int? standardReferenceId, int? equipmentClassId, string? operatingCondition, DateTime? effectiveFrom);

    [PEMS.Application.Common.PemsOperation("MaintenanceMasterData", "AddEvaluationLimit", "MaintenanceMasterData.Edit")]
    Task<(bool Success, string? Error)> AddEvaluationLimitAsync(int evaluationProfileId, string status, decimal? lowValue, decimal? highValue, bool lowInclusive, bool highInclusive);
}
