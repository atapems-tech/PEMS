using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Tests.TestSupport;

/// <summary>
/// SCRUM-1250 (ERP round 1): the rows of a tender for the tests of the contract from the winning bid. The tender, its bids, evaluations and the award run on definitions now
/// (model core.tender and its actions), so a test that only needs an awarded tender writes its rows here instead of calling a service.
/// </summary>
public static class TenderSeed
{
    /// <summary>A tender of the package with bidding closed: one invited vendor (qualification confirmed) and its bid with a passed technical and a passed commercial evaluation.</summary>
    public static async Task<(int TenderId, int BidId)> ClosedAsync(PEMSDbContext ctx, int packageId, int vendorId, string title = "Pump Tender", int? evaluator = null)
    {
        var mark = Guid.NewGuid().ToString("N")[..8];
        var tender = new Tender { TenderNumber = "TND-" + mark, ProcurementPackageId = packageId, Title = title, RequiresVendorQualification = false, Status = "Closed" };
        ctx.Tenders.Add(tender);
        await ctx.SaveChangesAsync();
        ctx.TenderInvitedVendors.Add(new TenderInvitedVendor { TenderId = tender.TenderId, VendorId = vendorId, InvitedDate = DateTime.Now, QualificationConfirmed = true });
        var bid = new Bid { BidNumber = "BID-" + mark, TenderId = tender.TenderId, VendorId = vendorId, SubmittedDate = DateTime.Now, OriginalValue = 100000m, Currency = "USD", Status = "UnderCommercialEvaluation" };
        ctx.Bids.Add(bid);
        await ctx.SaveChangesAsync();
        ctx.BidEvaluations.Add(new BidEvaluation { BidId = bid.BidId, EvaluationType = "Technical", EvaluatorId = evaluator, DisciplineRole = "Engineering", Decision = "Passed", EvaluationDate = DateTime.Now });
        ctx.BidEvaluations.Add(new BidEvaluation { BidId = bid.BidId, EvaluationType = "Commercial", EvaluatorId = evaluator, DisciplineRole = "Finance", Decision = "Passed", EvaluationDate = DateTime.Now });
        await ctx.SaveChangesAsync();
        return (tender.TenderId, bid.BidId);
    }

    /// <summary>The award of the bid: the bid wins with its final value and the tender is Awarded.</summary>
    public static async Task AwardAsync(PEMSDbContext ctx, int tenderId, int bidId, int? by = null)
    {
        var tender = await ctx.Tenders.FindAsync(tenderId) ?? throw new InvalidOperationException("The tender is not there.");
        var bid = await ctx.Bids.FindAsync(bidId) ?? throw new InvalidOperationException("The bid is not there.");
        bid.Status = "Won";
        bid.FinalValue = bid.NegotiatedValue ?? bid.OriginalValue;
        tender.Status = "Awarded";
        tender.AwardedBidId = bidId;
        tender.AwardedDate = DateTime.Now;
        tender.AwardedById = by;
        await ctx.SaveChangesAsync();
    }
}
