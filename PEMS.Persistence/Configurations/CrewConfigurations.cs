using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public class CrewConfiguration : IEntityTypeConfiguration<Crew>
{
    public void Configure(EntityTypeBuilder<Crew> builder)
    {
        builder.ToTable("Crews");
        builder.HasKey(x => x.CrewId);

        builder.Property(x => x.Code).HasMaxLength(30).IsRequired();
        builder.Property(x => x.Name).HasMaxLength(150).IsRequired();

        builder.HasIndex(x => x.Code).IsUnique();

        builder.Restrict(x => x.WorkOrder);

        builder.HasMany(x => x.Members)
            .WithOne(x => x.Crew)
            .HasForeignKey(x => x.CrewId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

// طبق بخش ۷/۱۴ سند: همون منطق Unique-فقط-روی-فعال TeamMember، برای اجازه‌ی Reactivate
public class CrewMemberConfiguration : IEntityTypeConfiguration<CrewMember>
{
    public void Configure(EntityTypeBuilder<CrewMember> builder)
    {
        builder.ToTable("CrewMembers");
        builder.HasKey(x => x.CrewMemberId);

        builder.HasIndex(x => new { x.CrewId, x.EmployeeId, x.IsActive })
            .IsUnique()
            .HasFilter("[IsActive] = 1");

        builder.Restrict(x => x.Employee, x => x.Role);
    }
}
