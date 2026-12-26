using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class ContractConfiguration() : Mapping<Contract>(builder =>
{
    builder.Restrict(x => x.Project);

    builder.RowOf(x => x.Vendor, x => x.Contracts);

    builder.Restrict(x => x.ApprovedBy, x => x.SignedBy);

    builder.Property(x => x.ContractValue)
        .HasPrecision(18, 2);

    builder.Property(x => x.CurrentValue)
        .HasPrecision(18, 2);
});

public sealed class ContractApprovalAuthorityRuleConfiguration() : Mapping<ContractApprovalAuthorityRule>(builder =>
{
    builder.Property(x => x.MinValue).HasPrecision(18, 2);
    builder.Property(x => x.MaxValue).HasPrecision(18, 2);
});

public sealed class VendorQualificationHistoryConfiguration() : Mapping<VendorQualificationHistory>(builder =>
{
    builder.PartOf(x => x.Vendor, x => x.QualificationHistory);

    builder.Restrict(x => x.ChangedBy);
});
