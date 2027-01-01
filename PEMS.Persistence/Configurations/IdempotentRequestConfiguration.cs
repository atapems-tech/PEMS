using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class IdempotentRequestConfiguration() : Mapping<IdempotentRequest>(builder =>
{
    builder.HasIndex(x => new { x.UserName, x.IdempotencyKey }).IsUnique().HasDatabaseName("UX_IdempotentRequests_UserName_IdempotencyKey");
    builder.HasIndex(x => x.ExpiresAtUtc).HasDatabaseName("IX_IdempotentRequests_ExpiresAtUtc");
});
