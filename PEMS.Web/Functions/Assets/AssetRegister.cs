using PEMS.Application.Interfaces;
using PEMS.Web.Security;
using PEMS.Web.Services;

namespace PEMS.Web.Functions.Assets;

/// <summary>
/// SCRUM-1323 (W2-M): in the named-function home of the module assets: the operations of the area AssetRegister, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-670, 691, 700: the write commands of the asset, functional location and classification controllers (see <see cref="IAssetRegisterOperations"/>).
/// Contract: The write commands of AssetController, FunctionalLocationController and EquipmentClassificationController as operations (SCRUM-670, 691, 700): the same services, the same permissions the controllers checked (now the operation permission), the current user as the actor. Reads and details stay with their pages; the asset active switch is the entity.toggle definition (SCRUM-1170).
/// </summary>
public sealed class AssetRegisterFunctions(IAssetService assets, IFunctionalLocationService locations, IEquipmentClassificationService classification, ICurrentUserService currentUser)
{
    [PEMS.Application.Common.PemsOperation("FunctionalLocation", "Create", "FunctionalLocation.Create")]
    public async Task<(bool Success, string? Error)> CreateLocationAsync(string code, string name, int? parentId = null, string? plant = null, string? area = null, string? unit = null, string? description = null)
    {
        var (success, error, _) = await locations.CreateAsync(code, name, parentId, plant, area, unit, description, currentUser.UserName);
        return (success, error);
    }

    [PEMS.Application.Common.PemsOperation("FunctionalLocation", "Edit", "FunctionalLocation.Edit")]
    public Task<(bool Success, string? Error)> EditLocationAsync(int id, string code, string name, int? parentId = null, string? plant = null, string? area = null, string? unit = null, string? description = null)
        => locations.UpdateAsync(id, code, name, parentId, plant, area, unit, description, currentUser.UserName);

    [PEMS.Application.Common.PemsOperation("Asset", "Create")]
    public async Task<(bool Success, string? Error)> CreateAssetAsync(int equipmentId, string assetNumber, string status, string? functionalLocation = null, string? maintenanceClass = null,
        DateTime? commissioningDate = null, string? description = null, int? functionalLocationId = null)
    {
        var (success, error, _) = await assets.CreateAsync(equipmentId, assetNumber, functionalLocation, maintenanceClass, commissioningDate, status, description, currentUser.UserName, functionalLocationId);
        return (success, error);
    }

    [PEMS.Application.Common.PemsOperation("Asset", "Edit")]
    public Task<(bool Success, string? Error)> EditAssetAsync(int assetId, string assetNumber, string status, string? functionalLocation = null, string? maintenanceClass = null,
        DateTime? commissioningDate = null, string? description = null, int? functionalLocationId = null)
        => assets.UpdateAsync(assetId, assetNumber, functionalLocation, maintenanceClass, commissioningDate, status, description, currentUser.UserName, functionalLocationId);

    [PEMS.Application.Common.PemsOperation("EquipmentClassification", "Accept", "MaintenanceMasterData.Edit")]
    public async Task<(bool Success, string? Error)> AcceptSuggestionAsync(int id, string? comment = null)
        => await classification.AcceptSuggestionAsync(id, currentUser.UserName ?? "Unknown", comment) ? (true, null) : (false, "این پیشنهاد یافت نشد یا قبلاً بررسی شده.");

    [PEMS.Application.Common.PemsOperation("EquipmentClassification", "Reject", "MaintenanceMasterData.Edit")]
    public async Task<(bool Success, string? Error)> RejectSuggestionAsync(int id, string? comment = null)
        => await classification.RejectSuggestionAsync(id, currentUser.UserName ?? "Unknown", comment) ? (true, null) : (false, "این پیشنهاد یافت نشد یا قبلاً بررسی شده.");
}
