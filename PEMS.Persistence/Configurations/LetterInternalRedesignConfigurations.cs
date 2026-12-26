using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public class LetterApprovalStepConfiguration : IEntityTypeConfiguration<LetterApprovalStep>
{
    public void Configure(EntityTypeBuilder<LetterApprovalStep> builder)
    {
        builder.HasOne(x => x.Letter).WithMany().HasForeignKey(x => x.LetterId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(x => new { x.LetterId, x.StepOrder }).IsUnique();
        builder.HasIndex(x => new { x.ApproverUserId, x.Status });
    }
}

public class LetterViewLogConfiguration : IEntityTypeConfiguration<LetterViewLog>
{
    public void Configure(EntityTypeBuilder<LetterViewLog> builder)
    {
        builder.HasOne(x => x.Letter).WithMany().HasForeignKey(x => x.LetterId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(x => new { x.LetterId, x.UserId }).IsUnique();
    }
}

