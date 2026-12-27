using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class LetterContactGroupConfiguration() : Mapping<LetterContactGroup>(builder =>
{
    builder.HasIndex(x => new { x.OwnerUserId, x.IsActive });
    builder.HasMany(x => x.Members).WithOne(x => x.Group).HasForeignKey(x => x.LetterContactGroupId).OnDelete(DeleteBehavior.Cascade);
});

public sealed class LetterContactGroupMemberConfiguration() : Mapping<LetterContactGroupMember>(builder =>
{
    builder.Restrict(x => x.Employee, x => x.CorrespondentParty);
    builder.HasIndex(x => new { x.LetterContactGroupId, x.EmployeeId, x.CorrespondentPartyId }).IsUnique();
});

public sealed class TagTreeConfiguration() : Mapping<Tag>(builder =>
{
    builder.Restrict(x => x.ParentTag);
    builder.HasIndex(x => new { x.OwnerUserId, x.ParentTagId });
});
