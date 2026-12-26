using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class TenderConfiguration() : Mapping<Tender>(builder =>
{
    builder.Restrict(x => x.ProcurementPackage, x => x.AwardedBid, x => x.AwardedBy, x => x.Contract);

    builder.HasIndex(x => x.TenderNumber).IsUnique();
});

public sealed class TenderInvitedVendorConfiguration() : Mapping<TenderInvitedVendor>(builder =>
{
    builder.PartOf(x => x.Tender, x => x.InvitedVendors);

    builder.Restrict(x => x.Vendor);

    builder.HasIndex(x => new { x.TenderId, x.VendorId }).IsUnique();
});

public sealed class BidConfiguration() : Mapping<Bid>(builder =>
{
    builder.RowOf(x => x.Tender, x => x.Bids);

    builder.Restrict(x => x.Vendor);

    builder.Property(x => x.OriginalValue).HasPrecision(18, 2);
    builder.Property(x => x.NegotiatedValue).HasPrecision(18, 2);
    builder.Property(x => x.FinalValue).HasPrecision(18, 2);

    builder.HasIndex(x => new { x.TenderId, x.VendorId }).IsUnique();
    builder.HasIndex(x => x.BidNumber).IsUnique();
});

public sealed class BidEvaluationConfiguration() : Mapping<BidEvaluation>(builder =>
{
    builder.PartOf(x => x.Bid, x => x.Evaluations);

    builder.Restrict(x => x.Evaluator);
});

public sealed class ContractNTPConfiguration() : Mapping<ContractNTP>(builder =>
{
    builder.Restrict(x => x.Contract, x => x.IssuedBy, x => x.Attachment);

    builder.HasIndex(x => x.NTPNumber).IsUnique();
});
