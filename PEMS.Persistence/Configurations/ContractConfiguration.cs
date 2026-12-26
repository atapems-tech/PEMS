using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public class ContractConfiguration : IEntityTypeConfiguration<Contract>
{
    public void Configure(EntityTypeBuilder<Contract> builder)
    {
        builder.Restrict(x => x.Project);

        builder.HasOne(x => x.Vendor)
            .WithMany(x => x.Contracts)
            .HasForeignKey(x => x.VendorId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Restrict(x => x.ApprovedBy, x => x.SignedBy);

        builder.Property(x => x.ContractValue)
            .HasPrecision(18, 2);

        builder.Property(x => x.CurrentValue)
            .HasPrecision(18, 2);
    }
}

public class ContractApprovalAuthorityRuleConfiguration : IEntityTypeConfiguration<ContractApprovalAuthorityRule>
{
    public void Configure(EntityTypeBuilder<ContractApprovalAuthorityRule> builder)
    {
        builder.Property(x => x.MinValue).HasPrecision(18, 2);
        builder.Property(x => x.MaxValue).HasPrecision(18, 2);
    }
}

public class VendorQualificationHistoryConfiguration : IEntityTypeConfiguration<VendorQualificationHistory>
{
    public void Configure(EntityTypeBuilder<VendorQualificationHistory> builder)
    {
        builder.HasOne(x => x.Vendor)
            .WithMany(x => x.QualificationHistory)
            .HasForeignKey(x => x.VendorId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Restrict(x => x.ChangedBy);
    }
}
