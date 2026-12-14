using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Common;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Web.Functions.Maintenance;

/// <summary>One master data line of any list of the maintenance master data page: code, name, the details in one text, active.</summary>
public sealed record MasterDataRow(int Id, string Code, string Name, string Detail, bool IsActive);

/// <summary>
/// SCRUM-1319 (W1-M, G-NF): the maintenance master data of the module maintenance (SCRUM-723, was MaintenanceMasterDataOperations), in the named-function home. The lists of the old page are
/// read operations (one row shape), and the create, move and add commands of MaintenanceMasterDataController are operations with the same validation and messages
/// (MaintenanceMasterData.Create for the new rows, MaintenanceMasterData.Edit for the moves and additions); the permission is the floor of the operation. The success texts are in the
/// action definitions; the simple creates and toggles run on the generic entity handlers since SCRUM-1144.
/// </summary>
public sealed class MaintenanceMasterDataFunctions(PEMSDbContext _context, IOrganizationStructureService _organizationService)
{
    private static string S(int id) => id.ToString(CultureInfo.InvariantCulture);

    [PemsOperation("MaintenanceMasterDataPage", "Groups", "MaintenanceMasterData.View")]
    public async Task<List<MasterDataRow>> GroupsAsync() => (await _context.MaintenanceGroups.AsNoTracking().Include(x => x.Discipline).Where(x => x.IsActive).OrderBy(x => x.Name).ThenBy(x => x.MaintenanceGroupId).ToListAsync()).Select(x => new MasterDataRow(x.MaintenanceGroupId, x.Code, x.Name, x.Discipline?.Name ?? "", x.IsActive)).ToList();
    [PemsOperation("MaintenanceMasterDataPage", "Skills", "MaintenanceMasterData.View")]
    public async Task<List<MasterDataRow>> SkillsAsync() => (await _context.Skills.AsNoTracking().Include(x => x.Discipline).Where(x => x.IsActive).OrderBy(x => x.Name).ThenBy(x => x.SkillId).ToListAsync()).Select(x => new MasterDataRow(x.SkillId, "", x.Name, x.Discipline?.Name ?? "", x.IsActive)).ToList();
    [PemsOperation("MaintenanceMasterDataPage", "Qualifications", "MaintenanceMasterData.View")]
    public async Task<List<MasterDataRow>> QualificationsAsync() => (await _context.Qualifications.AsNoTracking().Include(x => x.Discipline).Where(x => x.IsActive).OrderBy(x => x.Name).ThenBy(x => x.QualificationId).ToListAsync()).Select(x => new MasterDataRow(x.QualificationId, "", x.Name, x.Discipline?.Name ?? "", x.IsActive)).ToList();
    [PemsOperation("MaintenanceMasterDataPage", "Certifications", "MaintenanceMasterData.View")]
    public async Task<List<MasterDataRow>> CertificationsAsync() => (await _context.Certifications.AsNoTracking().Include(x => x.Discipline).Where(x => x.IsActive).OrderBy(x => x.Name).ThenBy(x => x.CertificationId).ToListAsync()).Select(x => new MasterDataRow(x.CertificationId, "", x.Name, x.Discipline?.Name ?? "", x.IsActive)).ToList();
    [PemsOperation("MaintenanceMasterDataPage", "FailureModes", "MaintenanceMasterData.View")]
    public async Task<List<MasterDataRow>> FailureModesAsync() => (await _context.FailureModes.AsNoTracking().Include(x => x.EquipmentClass).Include(x => x.FailureEffect).Include(x => x.FailureConsequence).Where(x => x.IsActive).OrderBy(x => x.EquipmentClass!.Name).ThenBy(x => x.DisplayOrder).ThenBy(x => x.Name).ToListAsync())
        .Select(x => new MasterDataRow(x.FailureModeId, x.Code, x.Name, (x.EquipmentClass?.Name + " / " + x.FailureEffect?.Name + " / " + x.FailureConsequence?.Name).Trim(' ', '/'), x.IsActive)).ToList();
    [PemsOperation("MaintenanceMasterDataPage", "DisciplinesChoices", "MaintenanceMasterData.View")]
    public async Task<List<ReportChoiceRow>> DisciplinesChoicesAsync() => (await _context.Disciplines.AsNoTracking().Where(x => x.IsActive).Select(x => new { x.DisciplineId, x.Name }).ToListAsync()).Select(x => new ReportChoiceRow(S(x.DisciplineId), x.Name)).ToList();
    [PemsOperation("MaintenanceMasterData", "CreateSubGroup", "MaintenanceMasterData.Create")]
    public async Task<(bool Success, string? Error)> CreateSubGroupAsync(string code, string name, int disciplineId, int parentMaintenanceGroupId, string? description)
    {

        try
        {
            await _organizationService.CreateGroupAsync(code, name, disciplineId, parentMaintenanceGroupId, description);
            return (true, null);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    [PemsOperation("MaintenanceMasterData", "MoveGroup", "MaintenanceMasterData.Edit")]
    public async Task<(bool Success, string? Error)> MoveGroupAsync(int maintenanceGroupId, int? newParentMaintenanceGroupId)
    {

        try
        {
            await _organizationService.MoveGroupAsync(maintenanceGroupId, newParentMaintenanceGroupId);
            return (true, null);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    [PemsOperation("MaintenanceMasterData", "CreateMaintenanceActivity", "MaintenanceMasterData.Create")]
    public async Task<(bool Success, string? Error)> CreateMaintenanceActivityAsync(string code, string name, string? nameFa, int maintenanceGroupId, int? maintenanceTypeId, string? description)
    {

        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(code))
        {
            return (false, "Mmd_Err_ActivityCodeNameRequired");
        }

        // طبق بند ۱۹: «orphan Maintenance Activities are prohibited» - Group باید معتبر و فعال باشد
        var groupExists = await _context.MaintenanceGroups.AnyAsync(x => x.MaintenanceGroupId == maintenanceGroupId && x.IsActive);
        if (!groupExists)
        {
            return (false, "Mmd_Err_GroupNotActive");
        }

        if (await _context.MaintenanceActivities.AnyAsync(x => x.Code == code.Trim()))
        {
            return (false, "Mmd_Err_ActivityCodeDuplicate");
        }

        await _context.MaintenanceActivities.AddAsync(new MaintenanceActivity
        {
            Code = code.Trim(),
            Name = name.Trim(),
            NameFa = nameFa,
            MaintenanceGroupId = maintenanceGroupId,
            MaintenanceTypeId = maintenanceTypeId,
            Description = description,
            IsSystemDefault = false,
            IsActive = true,
            CreatedDate = DateTime.Now
        });

        await _context.SaveChangesAsync();
        return (true, null);
    }

    [PemsOperation("MaintenanceMasterData", "CreateEvaluationProfile", "MaintenanceMasterData.Create")]
    public async Task<(bool Success, string? Error)> CreateEvaluationProfileAsync(string code, string name, string? nameFa, string variableType, int? standardReferenceId, int? equipmentClassId, string? operatingCondition, DateTime? effectiveFrom)
    {

        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(variableType))
        {
            return (false, "Mmd_Err_ProfileRequired");
        }

        if (await _context.EvaluationProfiles.AnyAsync(x => x.Code == code.Trim()))
        {
            return (false, "Mmd_Err_ProfileCodeDuplicate");
        }

        await _context.EvaluationProfiles.AddAsync(new EvaluationProfile
        {
            Code = code.Trim(),
            Name = name.Trim(),
            NameFa = nameFa,
            VariableType = variableType.Trim(),
            StandardReferenceId = standardReferenceId,
            EquipmentClassId = equipmentClassId,
            OperatingCondition = operatingCondition,
            Version = 1,
            EffectiveFrom = effectiveFrom ?? DateTime.Now,
            IsActive = true,
            CreatedDate = DateTime.Now
        });

        await _context.SaveChangesAsync();
        return (true, null);
    }

    [PemsOperation("MaintenanceMasterData", "AddEvaluationLimit", "MaintenanceMasterData.Edit")]
    public async Task<(bool Success, string? Error)> AddEvaluationLimitAsync(int evaluationProfileId, string status, decimal? lowValue, decimal? highValue, bool lowInclusive, bool highInclusive)
    {

        if (string.IsNullOrWhiteSpace(status))
        {
            return (false, "Mmd_Err_LimitStatusRequired");
        }

        if (lowValue == null && highValue == null)
        {
            return (false, "Mmd_Err_LimitValueRequired");
        }

        var profileExists = await _context.EvaluationProfiles.AnyAsync(x => x.EvaluationProfileId == evaluationProfileId);
        if (!profileExists)
        {
            return (false, "Mmd_Err_ProfileNotFound");
        }

        await _context.EvaluationLimits.AddAsync(new EvaluationLimit
        {
            EvaluationProfileId = evaluationProfileId,
            Status = status.Trim(),
            LowValue = lowValue,
            HighValue = highValue,
            LowInclusive = lowInclusive,
            HighInclusive = highInclusive,
            IsActive = true,
            CreatedDate = DateTime.Now
        });

        await _context.SaveChangesAsync();
        return (true, null);
    }
}
