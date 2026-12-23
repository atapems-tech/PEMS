using System.Globalization;
using Hangfire;
using Microsoft.Extensions.Localization;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Web.Resources;
using PEMS.Web.Security;

namespace PEMS.Web.Functions.Supply;

/// <summary>
/// SCRUM-759, 817; SCRUM-1321 (W1-S); SCRUM-1250 (ERP round 1): what is left of the tender commands: the queued email invitations and the contract from the winning bid with the shared
/// access decision (separation of duties, audited) and the creator-approver separation. The list, the negotiation approval and the award are actions and sources of the model core.tender.
/// </summary>
public sealed class TenderApprovals(TenderInvitations invitations, IBackgroundJobClient jobs, IStringLocalizer<SharedResource> localizer,
    IConfiguration configuration, ICurrentUserService currentUser, TenderLifecycle tenders, IPermissionService permissions, IAccessControlService accessControl)
{
    public async Task<(bool Success, string? Error)> SendInvitationsAsync(string? userName, int tenderId, int? vendorId = null)
    {
        var template = new TenderInvitationTemplate(localizer["Tinv_MailSubject"].Value, localizer["Tinv_MailBody"].Value, CultureInfo.CurrentUICulture, configuration["Letterhead:CompanyName"]);
        var result = await invitations.QueueAsync(tenderId, template, userName, vendorId.HasValue ? [vendorId.Value] : null);
        if (result.Error != null) return (false, localizer[result.Error].Value);
        foreach (var dispatchId in result.QueuedDispatchIds) jobs.Enqueue<TenderInvitations>(s => s.SendAsync(dispatchId));
        return (true, null);
    }

    // ---- SCRUM-817: the guarded commands of TenderController (separation of duties and creator separation), as operations. The permission Tender.Approve is checked by the engine; the shared
    // access decision (role, identity, scope, separation of duties, audit row) and the creator-approver separation run here, as in the controller.

    /// <summary>Null = go on; else the refusal.</summary>
    private async Task<TenderStep?> GuardAsync(int tenderId, string? ip)
    {
        var outcome = await ProtectedActionGuard.EvaluateAsync(null, permissions, accessControl, currentUser, "Tender", "Approve", tenderId.ToString(), ip);
        if (outcome == ProtectedActionOutcome.DeniedBySoD) return new(false, "طبق سیاست تفکیک وظایف، این اقدام برای شما مجاز نیست.");
        return outcome == ProtectedActionOutcome.Allowed ? null : new(false, "You may not do this.");
    }

    private async Task<TenderStep?> SeparationAsync(int? tenderId, int? bidNegotiationId, string? ip)
    {
        var result = await tenders.CheckCreatorApproverSeparationAsync(tenderId, bidNegotiationId, currentUser.UserId, currentUser.UserName,
            currentUser.Roles.Contains(PEMS.Persistence.Identity.SystemRoles.SystemAdmin), ip);
        return result switch
        {
            TenderApprovalSeparation.DeniedCreator => new(false, "طبق سیاست تفکیک وظایف، ایجادکننده‌ی مناقصه نمی‌تواند همان مناقصه را تأیید کند."),
            TenderApprovalSeparation.DeniedUnverifiable => new(false, "You may not do this."),
            _ => null
        };
    }

    public async Task<TenderStep> CreateContractAsync(int tenderId, string contractNo, DateTime? startDate, DateTime? endDate, string? ip)
    {
        // creating the contract is an approval of its own: Tender.Approve (guard) and Contracts.Create
        if (await GuardAsync(tenderId, ip) is { } blocked) return blocked;
        if (!await permissions.HasPermissionAsync(currentUser.Roles, "Contracts", "Create")) return new(false, "You may not do this.");
        if (await SeparationAsync(tenderId, null, ip) is { } refused) return refused;

        var result = await tenders.CreateContractFromWinningBidAsync(tenderId, contractNo, startDate, endDate, currentUser.UserId, ip);
        // the commit was uncertain and the re-read did not settle it: never say "not created"
        if (result.OutcomeUnknown) return new(false, result.Error);
        if (result.Success)
        {
            var problems = new List<string>();
            if (result.GenericAuditFailed) problems.Add("ثبت AuditLog عمومی این عملیات با خطا مواجه شد (در لاگ سیستم ثبت شده است)");
            if (result.CreatorEvent == ContractCreatorEventStatus.NotRecorded) problems.Add("رویداد «ایجادکننده‌ی قرارداد» ثبت نشد؛ برای ترمیم، همین عملیات را دوباره اجرا کنید (قرارداد تکراری ساخته نمی‌شود)");
            if (problems.Count > 0) return new(true, "قرارداد ساخته و ذخیره شد، اما " + string.Join("؛ ", problems) + ".", null, result.ContractId);
            if (result.RecoveredAfterUncertainCommit) return new(true, "Contract draft created from winning bid (the commit result was uncertain and was confirmed by re-reading the database; no duplicate was created)", null, result.ContractId);
            return new(true, null, null, result.ContractId);
        }
        if (result.Committed && result.ContractId.HasValue)
        {
            // the contract exists already; a retry creates no duplicate and only repairs the creator event
            return result.CreatorEvent switch
            {
                ContractCreatorEventStatus.Repaired => new(true, "قرارداد از قبل ساخته شده بود؛ رویداد ناقص «ایجادکننده‌ی قرارداد» برای ایجادکننده‌ی اصلی ترمیم شد. قرارداد تکراری ساخته نشد.", null, result.ContractId),
                ContractCreatorEventStatus.NotRecorded => new(false, "قرارداد از قبل ساخته شده است، اما ترمیم رویداد «ایجادکننده‌ی قرارداد» ناموفق بود؛ دوباره تلاش کنید."),
                ContractCreatorEventStatus.OutcomeUnknown => new(false, "قرارداد از قبل ساخته شده است، اما وضعیت رویداد «ایجادکننده‌ی قرارداد» قابل تأیید نبود؛ گزارش تشخیص را بررسی کنید."),
                ContractCreatorEventStatus.CreatorUnidentified => new(false, "قرارداد از قبل ساخته شده است، اما ایجادکننده‌ی اصلی آن قابل شناسایی نیست؛ رویداد نوشته نشد و نیاز به بررسی دستی دارد."),
                _ => new(false, result.Error)
            };
        }
        return new(false, result.Error);
    }
}

public sealed record TenderStep(bool Success, string? Error, object?[]? Args = null, int? NewId = null);
