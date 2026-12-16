using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Web.Security;
using PEMS.Web.Services;

namespace PEMS.Web.Functions.Reliability;

/// <summary>
/// SCRUM-1323 (W2-M): in the named-function home of the module reliability: the operations of the area ReliabilityRegister, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-692, 693, 745: see <see cref="IReliabilityRegisterOperations"/>; the logic is the one of the controllers, moved without change.
/// Contract: Write commands of the equipment criticality, equipment and relationship controllers as operations (SCRUM-692, 693, 745): the criticality assessment (one active analysis per equipment, the previous one is replaced), the placement of an equipment (functional location, parent, installation date) and the confirmation of a suggested equipment link. The permissions are the ones the controllers checked.
/// </summary>
public sealed class ReliabilityRegisterFunctions(PEMSDbContext context, IEquipmentService equipment, IRelationshipService relationships, ICurrentUserService currentUser)
{
    [PEMS.Application.Common.PemsOperation("EquipmentCriticality", "Assess", "EquipmentCriticality.Create")]
    public async Task<(bool Success, string? Error)> AssessCriticalityAsync(int equipmentId, string criticalityClass, string? riskLevel = null, string? safetyImpact = null, string? productionImpact = null,
        string? environmentImpact = null, string? description = null)
    {
        if (!await context.Equipments.AnyAsync(x => x.EquipmentId == equipmentId && x.IsActive))
            return (false, "تجهیز انتخاب‌شده نامعتبر یا غیرفعال است.");

        // one active analysis per equipment: the previous one is replaced, not repeated
        var existing = await context.EquipmentCriticalities.FirstOrDefaultAsync(x => x.EquipmentId == equipmentId && x.IsActive);
        if (existing != null) existing.IsActive = false;

        await context.EquipmentCriticalities.AddAsync(new EquipmentCriticality
        {
            EquipmentId = equipmentId, CriticalityClass = criticalityClass, RiskLevel = riskLevel, SafetyImpact = safetyImpact, ProductionImpact = productionImpact,
            EnvironmentImpact = environmentImpact, Description = description, IsActive = true, CreatedDate = DateTime.Now
        });

        // the filtered unique index (one active record per equipment) refuses a concurrent second analysis
        try { await context.SaveChangesAsync(); }
        catch (DbUpdateException ex) when (ex.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 })
        {
            return (false, "هم‌زمان یک تحلیل بحرانی‌بودن فعال دیگر برای این تجهیز ثبت شد. لطفاً دوباره تلاش کنید.");
        }
        return (true, null);
    }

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

    [PEMS.Application.Common.PemsOperation("Relationship", "ConfirmSuggestedLink", "Relationship.Approve")]
    public async Task<(bool Success, string? Error)> ConfirmSuggestedLinkAsync(int equipmentId, string targetType, int targetId, bool force = false)
    {
        try
        {
            await relationships.ConfirmSuggestedLinkAsync(equipmentId, targetType, targetId, force);
            return (true, null);
        }
        catch (Exception ex)
        {
            // the message carries the hint to confirm again with force (audit item 1.4)
            return (false, ex.Message);
        }
    }
}
