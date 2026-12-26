using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public class LetterContactGroupConfiguration : IEntityTypeConfiguration<LetterContactGroup>
{
    public void Configure(EntityTypeBuilder<LetterContactGroup> builder)
    {
        builder.HasIndex(x => new { x.OwnerUserId, x.IsActive });
        builder.HasMany(x => x.Members).WithOne(x => x.Group).HasForeignKey(x => x.LetterContactGroupId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class LetterContactGroupMemberConfiguration : IEntityTypeConfiguration<LetterContactGroupMember>
{
    public void Configure(EntityTypeBuilder<LetterContactGroupMember> builder)
    {
        builder.Restrict(x => x.Employee, x => x.CorrespondentParty);
        builder.HasIndex(x => new { x.LetterContactGroupId, x.EmployeeId, x.CorrespondentPartyId }).IsUnique();
    }
}

public class TagTreeConfiguration : IEntityTypeConfiguration<Tag>
{
    public void Configure(EntityTypeBuilder<Tag> builder)
    {
        builder.Restrict(x => x.ParentTag);
        builder.HasIndex(x => new { x.OwnerUserId, x.ParentTagId });
    }
}
