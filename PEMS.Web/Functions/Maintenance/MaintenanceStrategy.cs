using Microsoft.Extensions.Localization;
using PEMS.Application.Common;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Web.Resources;
using PEMS.Web.Security;
using PEMS.Web.Services;

namespace PEMS.Web.Functions.Maintenance;

/// <summary>
/// SCRUM-1319 (W1-M, G-NF): the strategy lifecycle and assignment commands of the module maintenance in the named-function home (same operations, permissions, actor and texts).
/// Was: SCRUM-725: the lifecycle and assignment commands of MaintenanceStrategyController, as operations (same services, same messages).
/// Contract: SCRUM-725: the lifecycle and assignment commands of MaintenanceStrategyController as operations (assign a tag; every other step is an action over the models). The actor (employee, user name, roles) is the current user; the rule errors are translated to the user's language. The list, details, create, edit, bulk assign and reports stay on the controller. The permission of each operation is the floor the controller had (Edit or Approve).
/// </summary>
public sealed class MaintenanceStrategyFunctions(PEMSDbContext context, IStrategyAssignmentService assignments, ICurrentUserService currentUser,
    IStringLocalizer<SharedResource> localizer)
{

    private Task<StrategyActor> ActorAsync() => context.ResolveStrategyActorAsync(currentUser);

    /// <summary>Assigns one tag; success only when it was assigned, otherwise the skip reason is the message.</summary>
    [PemsOperation("MaintenanceStrategy", "Assign", "MaintenanceStrategy.Approve")]
    public async Task<(bool Success, string? Error)> AssignAsync(int id, int equipmentId)
    {
        var result = await assignments.AssignAsync(id, new List<int> { equipmentId }, await ActorAsync());
        if (result.Errors.Count > 0) return (false, string.Join(" | ", localizer.TranslateAll(result.Errors)));
        if (result.Assigned > 0) return (true, null);
        var parts = new List<string>();
        if (result.SkippedAlreadyAssigned > 0) parts.Add(localizer["Rcm_Info_SkippedAlready", result.SkippedAlreadyAssigned].Value);
        if (result.SkippedConflict > 0) parts.Add(localizer["Rcm_Info_SkippedConflict", result.SkippedConflict].Value);
        if (result.SkippedCriticality > 0) parts.Add(localizer["Rcm_Info_SkippedCriticality", result.SkippedCriticality].Value);
        if (result.SkippedNotFound > 0) parts.Add(localizer["Rcm_Info_SkippedNotFound", result.SkippedNotFound].Value);
        return (false, parts.Count == 0 ? localizer["Rcm_Info_AssignedCount", 0].Value : string.Join(" · ", parts));
    }
}
