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

public class ContractRevisionConfiguration : IEntityTypeConfiguration<ContractRevision>
{
    public void Configure(EntityTypeBuilder<ContractRevision> builder)
    {
        builder.HasOne(x => x.Contract)
            .WithMany(x => x.Revisions)
            .HasForeignKey(x => x.ContractId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Restrict(x => x.RequestedBy, x => x.ApprovedBy);

        builder.Property(x => x.PreviousValue).HasPrecision(18, 2);
        builder.Property(x => x.NewValue).HasPrecision(18, 2);

        builder.HasIndex(x => new { x.ContractId, x.RevisionNo }).IsUnique();
    }
}

public class ContractDisciplineReviewConfiguration : IEntityTypeConfiguration<ContractDisciplineReview>
{
    public void Configure(EntityTypeBuilder<ContractDisciplineReview> builder)
    {
        builder.HasOne(x => x.Contract)
            .WithMany(x => x.DisciplineReviews)
            .HasForeignKey(x => x.ContractId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Restrict(x => x.Reviewer);

        builder.HasIndex(x => new { x.ContractId, x.DisciplineRole }).IsUnique();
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
