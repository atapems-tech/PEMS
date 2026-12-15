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
public sealed class VdrFunctions(IVDRService vdr, IDocumentHoldService hold, IDocumentCommentService comments, IStringLocalizer<SharedResource> localizer)
{
    private string T(string key) { var l = localizer[key]; return l.ResourceNotFound ? key : l.Value; }

    [PEMS.Application.Common.PemsOperation("VdrItem", "UpdateDetails", "VDR.Edit")]
    public async Task<(bool Success, string? Error)> UpdateDetailsAsync(int vdrItemId, string? documentDescription, int? documentClass, DateTime? plannedFirstIssueDate, string? equipmentTag, string? disciplineCodeRaw, string? vendorFormatDocumentNumber, string? userName)
    {
        var r = await vdr.UpdateDetailsAsync(vdrItemId, new VdrItemEditInput(documentDescription, documentClass, plannedFirstIssueDate, equipmentTag, disciplineCodeRaw, vendorFormatDocumentNumber), userName);
        return r.Success ? (true, null) : (false, T(r.Error ?? "Vdr_Saved"));
    }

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

    [PEMS.Application.Common.PemsOperation("VdrItem", "Deactivate", "VDR.Delete")]
    public async Task<(bool Success, string? Error)> DeactivateAsync(int vdrItemId, string? reason, string? userName)
    {
        var r = await vdr.DeactivateAsync(vdrItemId, reason, userName);
        return r.Success ? (true, null) : (false, T(r.Error!));
    }

    /// <summary>Registers a VDR item by hand (the manual entry form); answers the id of the new item.</summary>
    [PEMS.Application.Common.PemsOperation("VdrItem", "Create", "VDR.Create")]
    public Task<int> CreateAsync(int? sequenceNo, int projectId, int vendorId, string? disciplineCodeRaw, int? equipmentId, string documentTypeCode, string documentNumber, string? mrNumber, string? materialCode, string? typologyCode,
        string? documentDescription, string? responsiblePartyCode, int? documentClass, DateTime? plannedFirstIssueDate)
        => vdr.CreateManualAsync(new PEMS.Application.DTOs.VDRItemDto
        {
            SequenceNo = sequenceNo ?? 1, ProjectId = projectId, VendorId = vendorId, DisciplineCodeRaw = disciplineCodeRaw, EquipmentId = equipmentId, DocumentTypeCode = documentTypeCode, DocumentNumber = documentNumber,
            MRNumber = mrNumber, MaterialCode = materialCode, TypologyCode = typologyCode, DocumentDescription = documentDescription, ResponsiblePartyCode = responsiblePartyCode, DocumentClass = documentClass, PlannedFirstIssueDate = plannedFirstIssueDate
        });

    [PEMS.Application.Common.PemsOperation("VdrItem", "SetCommentAction")]
    public async Task<(bool Success, string? Error)> SetCommentActionAsync(int commentId, string actionStatus)
    {
        await comments.SetActionStatusAsync(commentId, actionStatus);
        return (true, null);
    }
}
