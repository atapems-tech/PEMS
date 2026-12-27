using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class TagTreeConfiguration() : Mapping<Tag>(builder =>
{
    builder.Restrict(x => x.ParentTag);
    builder.HasIndex(x => new { x.OwnerUserId, x.ParentTagId });
});
