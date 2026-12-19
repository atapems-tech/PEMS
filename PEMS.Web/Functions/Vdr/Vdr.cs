using Microsoft.Extensions.Localization;
using PEMS.Application.Interfaces;
using PEMS.Web.Resources;
using PEMS.Web.Services;

namespace PEMS.Web.Functions.Vdr;

/// <summary>
/// SCRUM-1335 (W4-D): in the named-function home of the module vdr: the operations of the area Vdr, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-761: the details edit, hold, release, deactivation and comment action status of VDRController (same services, same texts).
/// Contract: SCRUM-761: the commands of the vendor document register details page that are not already operations of the VDR workflow service (the review steps are): the edit of the details, the hold and its release, the deactivation and the action status of a comment. The module permission of the old controller is the floor of each; the texts are the localized resource texts the controller showed.
/// </summary>
public sealed class VdrFunctions(IDocumentHoldService hold, IDocumentCommentService comments, IStringLocalizer<SharedResource> localizer)
{
    private string T(string key) { var l = localizer[key]; return l.ResourceNotFound ? key : l.Value; }

    private async Task<(bool Success, string? Error)> HoldStepAsync(string? reason, Func<Task> step)
    {
        if (string.IsNullOrWhiteSpace(reason)) return (false, T("Vdr_Err_ReasonRequired"));
        try { await step(); return (true, null); }
        catch (InvalidOperationException ex) { return (false, ex.Message); }      // the hold service's own rule texts (frozen, already on hold, ...)
    }

    [PEMS.Application.Common.PemsOperation("VdrItem", "Hold", "VDR.Hold")]
    public Task<(bool Success, string? Error)> HoldAsync(int vdrItemId, string? reason, int? actorEmployeeId) => HoldStepAsync(reason, () => hold.PlaceHoldAsync(vdrItemId, reason ?? "", null, actorEmployeeId));

    [PEMS.Application.Common.PemsOperation("VdrItem", "ReleaseHold", "VDR.ReleaseHold")]
    public Task<(bool Success, string? Error)> ReleaseHoldAsync(int vdrItemId, string? reason, int? actorEmployeeId) => HoldStepAsync(reason, () => hold.ReleaseHoldAsync(vdrItemId, reason ?? "", actorEmployeeId));

    [PEMS.Application.Common.PemsOperation("VdrItem", "SetCommentAction")]
    public async Task<(bool Success, string? Error)> SetCommentActionAsync(int commentId, string actionStatus)
    {
        await comments.SetActionStatusAsync(commentId, actionStatus);
        return (true, null);
    }
}
