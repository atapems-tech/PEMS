using PEMS.Application.Interfaces;
using PEMS.Web.Security;
using PEMS.Web.Services;

namespace PEMS.Web.Functions.Assets;

/// <summary>
/// SCRUM-1323 (W2-M): in the named-function home of the module assets: the operations of the area AssetRegister, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-670, 691, 700: the write commands of the asset, functional location and classification controllers (see <see cref="IAssetRegisterOperations"/>).
/// Contract: The write commands of AssetController, FunctionalLocationController and EquipmentClassificationController as operations (SCRUM-670, 691, 700): the same services, the same permissions the controllers checked (now the operation permission), the current user as the actor. Reads and details stay with their pages; the asset active switch is the entity.toggle definition (SCRUM-1170).
/// </summary>
public sealed class AssetRegisterFunctions(IEquipmentClassificationService classification, ICurrentUserService currentUser)
{
    [PEMS.Application.Common.PemsOperation("EquipmentClassification", "Accept", "MaintenanceMasterData.Edit")]
    public async Task<(bool Success, string? Error)> AcceptSuggestionAsync(int id, string? comment = null)
        => await classification.AcceptSuggestionAsync(id, currentUser.UserName ?? "Unknown", comment) ? (true, null) : (false, "این پیشنهاد یافت نشد یا قبلاً بررسی شده.");

    [PEMS.Application.Common.PemsOperation("EquipmentClassification", "Reject", "MaintenanceMasterData.Edit")]
    public async Task<(bool Success, string? Error)> RejectSuggestionAsync(int id, string? comment = null)
        => await classification.RejectSuggestionAsync(id, currentUser.UserName ?? "Unknown", comment) ? (true, null) : (false, "این پیشنهاد یافت نشد یا قبلاً بررسی شده.");
}
