using PEMS.Web.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Web.Helpers;
using PEMS.Web.Resources;
using PEMS.WorkflowPlatform.Interfaces;
using PEMS.Web.Services;

namespace PEMS.Web.Functions.Vdr;

/// <summary>
/// SCRUM-1335 (W4-D): in the named-function home of the module vdr: the operations of the area VdrDetails, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-830: the VDR item page as read operations over the services of VDRController.Details.
/// Contract: SCRUM-830: the reads of the VDR item page (VDRController.Details) and the pin of the document viewer as operations over the same services; rights as the controller.
/// </summary>
public sealed class VdrDetailsFunctions(ILetterService letters, PEMSDbContext context, IStringLocalizer<SharedResource> localizer)
{
    private string Loc(string prefix, string? v) => VdrUi.Loc(localizer, prefix, v);


    [PEMS.Application.Common.PemsOperation("VdrDetail", "Letters", "VDR.View")]
    public async Task<List<VdrLetterRow>> LettersAsync(int id)
        => (await letters.GetRelatedToDocumentAsync(id)).Select(l => new VdrLetterRow(l.LetterId, l.LetterType, l.LetterNumber, l.Subject, l.LetterDate, l.Status)).ToList();
}
