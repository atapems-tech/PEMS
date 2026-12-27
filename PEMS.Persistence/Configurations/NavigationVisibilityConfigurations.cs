using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;
using PEMS.Persistence.Identity;

namespace PEMS.Persistence.Configurations;

/// <summary>
/// طبق سند «PEMS Phase 6»: عمداً در فایلی جدا از AccessControlConfigurations.cs - این جدول
/// بخشی از موتور Authorization نیست (Visibility یک نگرانی Presentation/Navigation است)، فقط از
/// همان الگوی FK-بدون-Navigation-Property به ApplicationRole پیروی می‌کند (هم‌الگو با
/// RolePermissionGrant).
/// </summary>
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
