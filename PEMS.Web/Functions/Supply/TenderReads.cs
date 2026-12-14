using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Web.Security;

namespace PEMS.Web.Functions.Supply;

/// <summary>
/// SCRUM-817: the reads of the tender details page (formerly TenderController.Details). An unknown tender gives no rows; nothing here changes data. SCRUM-1321 (W1-S): moved unchanged
/// from TenderDetailsOperations into the home of the supply functions; the named queries of SupplyFunctions.cs read through it.
/// </summary>
public sealed class TenderReads(PEMSDbContext context, TenderInvitations invitations, IPermissionService permissions, ICurrentUserService currentUser)
{
    private static string Text(string? s) => s ?? string.Empty;

    public async Task<List<TenderHeadRow>> HeadAsync(int id)
    {
        var t = await context.Tenders.AsNoTracking().Include(x => x.ProcurementPackage).Include(x => x.AwardedBid).ThenInclude(b => b!.Vendor).FirstOrDefaultAsync(x => x.TenderId == id);
        if (t is null) return [];
        var mayEdit = await permissions.HasPermissionAsync(currentUser.Roles, "Tender", "Edit");
        var awarded = t.AwardedBid is null ? "" : $"{t.AwardedBid.Vendor?.Name} — {t.AwardedBid.FinalValue?.ToString("N0", CultureInfo.InvariantCulture)} {t.AwardedBid.Currency}".Trim();
        return [new TenderHeadRow(t.TenderId, t.TenderId, t.TenderNumber, t.Title, t.ProcurementPackage?.PackageNumber ?? "", t.ProcurementPackageId, t.Status, t.ResponseDeadline, t.RequiresVendorQualification, awarded, t.ContractId,
            t.Status == "Draft", t.Status == "Open", t.Status == "Awarded" && t.ContractId == null, mayEdit && invitations.EmailEnabled && t.Status is "Draft" or "Open",
            !invitations.EmailEnabled, mayEdit && t.Status is not ("Draft" or "Open"))];   // SCRUM-940: the baseline invitation hints (email off, status)
    }

    public async Task<List<TenderInvitationRow>> InvitationLogAsync(int id)
    {
        var mayEdit = await permissions.HasPermissionAsync(currentUser.Roles, "Tender", "Edit");
        var status = await context.Tenders.AsNoTracking().Where(t => t.TenderId == id).Select(t => t.Status).FirstOrDefaultAsync();
        var canSend = mayEdit && invitations.EmailEnabled && status is "Draft" or "Open";
        return (await invitations.GetLogAsync(id)).Select(d => new TenderInvitationRow(d.VendorId, d.VendorName, Text(d.ToAddress), d.Status, d.Attempts, Text(d.QueuedBy), d.QueuedAt, d.SentAt, Text(d.LastError),
            canSend && d.Status is "Failed" or "Skipped")).ToList();
    }

    public async Task<List<TenderBidRow>> BidsAsync(int id)
    {
        var t = await context.Tenders.AsNoTracking().Include(x => x.Bids).ThenInclude(b => b.Vendor).Include(x => x.Bids).ThenInclude(b => b.Evaluations).Include(x => x.Bids).ThenInclude(b => b.Negotiations)
            .FirstOrDefaultAsync(x => x.TenderId == id);
        if (t is null) return [];
        return t.Bids.Select(b =>
        {
            var technical = b.Evaluations.Any(e => e.EvaluationType == "Technical" && e.Decision == "Passed");
            var commercial = b.Evaluations.Any(e => e.EvaluationType == "Commercial" && e.Decision == "Passed");
            var pending = b.Negotiations.FirstOrDefault(n => n.Status == "Proposed");
            return new TenderBidRow(b.BidId, id, Text(b.Vendor?.Name), b.BidNumber, b.Status, b.OriginalValue, b.NegotiatedValue, Text(b.Currency), technical ? "Passed" : "Pending", commercial ? "Passed" : "Pending",
                pending?.BidNegotiationId, t.Status is "Open" or "Closed", t.Status == "Closed", t.Status == "Closed" && pending != null, t.Status == "Closed" && technical && commercial);
        }).ToList();
    }

    public async Task<List<TenderClarificationRow>> ClarificationsAsync(int id) =>
        (await context.ProcurementCommunications.AsNoTracking().Include(x => x.Vendor).Include(x => x.Responses).Where(x => x.TenderId == id).OrderByDescending(x => x.RaisedDate).ToListAsync())
            .Select(c => new TenderClarificationRow(c.ProcurementCommunicationId, id, c.ProcurementPackageId, c.Type, c.Subject, Text(c.Vendor?.Name), c.Body, c.ActionStatus,
                string.Join(Environment.NewLine, c.Responses.OrderBy(r => r.ResponseDate).Select(r => $"{r.ResponseDate:yyyy-MM-dd} {r.RespondedByName}: {r.ResponseText}")), c.ActionStatus != "Closed")).ToList();

    public async Task<List<TenderPendingNegotiationRow>> PendingNegotiationAsync(int bidId)
    {
        var bid = await context.Bids.AsNoTracking().Include(b => b.Vendor).Include(b => b.Negotiations).FirstOrDefaultAsync(b => b.BidId == bidId);
        var pending = bid?.Negotiations.FirstOrDefault(n => n.Status == "Proposed");
        return pending is null ? [] : [new TenderPendingNegotiationRow(bidId, bidId, pending.BidNegotiationId, Text(bid!.Vendor?.Name), pending.NegotiatedValue)];
    }
}

/// <summary>The one row of the tender page: the head and what can be done next (the flags drive the row actions).</summary>
public sealed record TenderHeadRow(int Id, int TenderId, string TenderNumber, string Title, string Package, int ProcurementPackageId, string Status, DateTime? ResponseDeadline, bool RequiresVendorQualification, string AwardedTo, int? ContractId,
    bool CanOpen, bool CanClose, bool CanCreateContract, bool CanSendInvitations, bool EmailOff = false, bool InviteClosedHint = false)
{
    // SCRUM-940 (Typed Baseline): the baseline header invited vendors in Draft or Open, took bids while Open, and linked the contract once created.
    public bool CanInvite => Status is "Draft" or "Open";
    public bool CanBid => Status == "Open";
    public bool HasContract => ContractId.HasValue;
}

/// <summary>The negotiation waiting for approval on a bid (the approve form is loaded with it).</summary>
public sealed record TenderPendingNegotiationRow(int Id, int BidId, int BidNegotiationId, string Vendor, decimal? NegotiatedValue);

public sealed record TenderInvitationRow(int Id, string Vendor, string ToAddress, string Status, int Attempts, string QueuedBy, DateTime? QueuedAt, DateTime? SentAt, string LastError, bool CanResend);

public sealed record TenderBidRow(int Id, int TenderId, string Vendor, string BidNumber, string Status, decimal? OriginalValue, decimal? NegotiatedValue, string Currency, string Technical, string Commercial,
    int? PendingNegotiationId, bool CanEvaluate, bool CanNegotiate, bool CanApproveNegotiation, bool CanSelectWinner);

public sealed record TenderClarificationRow(int Id, int TenderId, int PackageId, string Type, string Subject, string Vendor, string Body, string Status, string Responses, bool CanRespond);
