using System.Globalization;
using Hangfire;
using Microsoft.Extensions.Localization;
using PEMS.Web.Resources;

namespace PEMS.Web.Functions.Supply;

/// <summary>
/// SCRUM-759; SCRUM-1321 (W1-S); SCRUM-1250 (ERP round 1): what is left of the tender commands: the queued email invitations. The list, the negotiation approval, the award and the
/// contract from the winning bid are actions and sources of the model core.tender.
/// </summary>
public sealed class TenderApprovals(TenderInvitations invitations, IBackgroundJobClient jobs, IStringLocalizer<SharedResource> localizer, IConfiguration configuration)
{
    public async Task<(bool Success, string? Error)> SendInvitationsAsync(string? userName, int tenderId, int? vendorId = null)
    {
        var template = new TenderInvitationTemplate(localizer["Tinv_MailSubject"].Value, localizer["Tinv_MailBody"].Value, CultureInfo.CurrentUICulture, configuration["Letterhead:CompanyName"]);
        var result = await invitations.QueueAsync(tenderId, template, userName, vendorId.HasValue ? [vendorId.Value] : null);
        if (result.Error != null) return (false, localizer[result.Error].Value);
        foreach (var dispatchId in result.QueuedDispatchIds) jobs.Enqueue<TenderInvitations>(s => s.SendAsync(dispatchId));
        return (true, null);
    }
}
