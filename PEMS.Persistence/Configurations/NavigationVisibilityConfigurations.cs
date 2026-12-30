using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;
using PEMS.Persistence.Identity;

namespace PEMS.Persistence.Configurations;

/// <summary>Apart from AccessControlConfigurations.cs on purpose: what is seen in the menu is no part of authorization. The key to ApplicationRole has no
/// navigation property, as in RolePermissionGrant.</summary>
public sealed class NavigationVisibilityOverrideConfiguration() : Mapping<NavigationVisibilityOverride>(builder =>
{
    builder.HasIndex(x => new { x.RoleId, x.ModuleKey, x.ItemKey }).IsUnique();

    builder.Length(100, x => x.ModuleKey);
    builder.Length(150, x => x.ItemKey);
    builder.Length(500, x => x.Reason);
    builder.Length(200, x => x.CreatedBy, x => x.ModifiedBy);

    builder.HasOne<ApplicationRole>()
        .WithMany()
        .HasForeignKey(x => x.RoleId)
        .OnDelete(DeleteBehavior.Cascade);
});
