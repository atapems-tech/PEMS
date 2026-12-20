using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public class DocumentIdcReferralConfiguration : IEntityTypeConfiguration<DocumentIdcReferral>
{
    public void Configure(EntityTypeBuilder<DocumentIdcReferral> builder)
    {
        builder.ToTable("DocumentIdcReferrals");
        builder.HasKey(x => x.DocumentIdcReferralId);

        builder.HasIndex(x => new { x.DocumentId, x.DisciplineId }).IsUnique();

        // SCRUM-1250 (wave 2d): database defaults, so the link-list field review-disciplines of vdr.item (a join table written by the record engine) needs no value for them
        builder.Property(x => x.Status).HasMaxLength(20).IsRequired().HasDefaultValue("Pending");
        builder.Property(x => x.CreatedDate).HasDefaultValueSql("GETDATE()");
        builder.Property(x => x.Comment).HasMaxLength(2000);

        builder.HasOne(x => x.Discipline)
            .WithMany()
            .HasForeignKey(x => x.DisciplineId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
