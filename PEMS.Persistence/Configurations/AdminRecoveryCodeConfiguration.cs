using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class AdminRecoveryCodeConfiguration() : Mapping<AdminRecoveryCode>(builder =>
{
    builder.Property(x => x.CodeHash).HasMaxLength(32).IsRequired();
    builder.Property(x => x.Salt).HasMaxLength(16).IsRequired();

    // a use or a withdrawal is saved only while the old value is still null: of two uses of one code at once, one gets DbUpdateConcurrencyException
    builder.Property(x => x.UsedAtUtc).IsConcurrencyToken();
    builder.Property(x => x.RevokedAtUtc).IsConcurrencyToken();

    builder.HasIndex(x => new { x.UserId, x.UsedAtUtc, x.RevokedAtUtc });
});
