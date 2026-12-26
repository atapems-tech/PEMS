using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;
using PEMS.Persistence.Identity;

namespace PEMS.Persistence.Configurations;

public sealed class PasswordHistoryEntryConfiguration() : Mapping<PasswordHistoryEntry>(builder =>
{
    builder.Length(512, x => x.PasswordHash);

    // the history goes with the user
    builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    builder.HasIndex(x => new { x.UserId, x.ReplacedAtUtc });
});
