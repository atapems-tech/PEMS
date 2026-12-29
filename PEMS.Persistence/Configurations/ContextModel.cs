using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;

namespace PEMS.Persistence.Configurations;

/// <summary>The relations, unique indexes and precisions of the entities that have no configuration class of their own, or that several areas share. It runs
/// after the classes, so what stands here wins. A reference refuses the delete of its row (Restrict) unless the row is a part of the one it points at
/// (Cascade).</summary>
internal static class ContextModel
{
    public static void Apply(ModelBuilder model)
    {
        // the old users table, from before Identity: the set is LegacyUsers because Identity has a Users of its own
        model.Entity<User>().ToTable("Users");

        // The authenticator key and the recovery codes of Identity, and the key of a sign-in elsewhere
        model.Entity<IdentityUserToken<int>>().Property(x => x.Value).IsSecret();
        model.Entity<IdentityUserLogin<int>>().Property(x => x.ProviderKey).IsSecret();

        // The row version of the base class is a concurrency token only here: two approvals at the same time, the second is refused.
        model.Entity<Document>().Property(x => x.RowVersion).IsRowVersion();
        model.Entity<DocumentAttachment>().Restrict(x => x.IntakeProject, x => x.UploadedBy).Precision(5, 4, x => x.AIConfidence);

        // The default of the column gives the rows from before it the value the class gives a new one.
        model.Entity<Employee>().Property(x => x.PersonnelType).HasDefaultValue("Internal");

        model.Entity<WebAuthnCredential>().HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
    }
}
