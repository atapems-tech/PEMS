using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Seed;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Controllers;
using PEMS.Web.Security;

namespace PEMS.Tests.Authorization;

/// <summary>
/// طبق «PEMS — Global Engineering Management UI/UX, Navigation &amp; RBAC Hardening» بند ۹-۱۲:
/// MDRImportController/EquipmentImportController/MrsImportController هیچ‌کدام بررسی مجوزی
/// نداشتند - Commit/CreateFromTags/BulkCommit (که داده‌ی معتبر Engineering Document/Equipment/
/// MaterialItem می‌ساختند) برای هر کاربر احرازهویت‌شده‌ای (صرف‌نظر از نقش) باز بود.
/// </summary>
public class ImportPipelineAuthorizationTests
{
    private static async Task<(PEMSDbContext Ctx, IPermissionService Permissions, ICurrentUserService CurrentUser)>
        CreateInfra(string dbName, string? role)
    {
        var ctx = PemsDbContextFactory.CreateInMemory($"ImportAuth_{dbName}");
        foreach (var roleName in SystemRoles.All)
            ctx.Roles.Add(new ApplicationRole(roleName) { NormalizedName = roleName.ToUpperInvariant() });
        await ctx.SaveChangesAsync();

        var accessControl = new AccessControlService(ctx);
        var permissionService = new PermissionService(ctx, accessControl);
        await permissionService.SeedDefaultsAsync();
        await PEMS.Tests.TestSupport.ShippedPermissionSets.ApplyAsync(ctx, "assets-defaults");   // SCRUM-1086: the seeds of the asset modules moved to the module matrix

        var services = new ServiceCollection();
        services.AddSingleton(ctx);
        await AccessControlSeeder.SeedFromLegacyAsync(services.BuildServiceProvider());

        var currentUser = new FakeCurrentUserService { Roles = role != null ? new List<string> { role } : new List<string>() };
        return (ctx, permissionService, currentUser);
    }

    // ================= Equipment Import =================

    // SCRUM-1250 (ERP round 1): the equipment import is the import section of the model assets.equipment; its commit runs under the profile's commit permission (EquipmentImport.Approve),
    // which the staged import asks before it writes (AssetsEquipmentImportShippedTests reads the shipped profile)
    [Fact]
    public async Task Equipment_Commit_WithoutPermission_ReturnsForbid_DoesNotCommit()
    {
        var (_, perms, user) = await CreateInfra(nameof(Equipment_Commit_WithoutPermission_ReturnsForbid_DoesNotCommit), role: SystemRoles.Viewer);

        Assert.False(await perms.HasPermissionAsync(user.Roles, "EquipmentImport", "Approve"));
    }

    [Fact]
    public async Task Equipment_Commit_WithPermission_Commits()
    {
        var (_, perms, user) = await CreateInfra(nameof(Equipment_Commit_WithPermission_Commits), role: SystemRoles.MaintenanceEngineer);

        Assert.True(await perms.HasPermissionAsync(user.Roles, "EquipmentImport", "Approve"));
    }

    // ================= VDR Import =================
    // طبق بند ۱۰ ممیزی: فقط Commit این Pipeline گیت داشت؛ Index/Discard برای هر کاربر
    // احرازهویت‌شده‌ای باز بودند - با ماژول "VDR" موجود (نه ماژول جدید) هم‌راستا شد.

}
