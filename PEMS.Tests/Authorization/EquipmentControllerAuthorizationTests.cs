using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Seed;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Authorization;

/// <summary>
/// طبق «PEMS Phase 2B»: EquipmentController پیش از این فاز هیچ بررسی مجوزی نداشت. داده‌ی
/// RolePermissions برای ماژول "Equipment" از قبل در PermissionService.SeedDefaultsAsync وجود
/// داشت (فقط MaintenanceEngineer: Create/Edit) ولی هرگز به کنترلر وصل نشده بود. این تست‌ها
/// ثابت می‌کنند گیت جدید (Create + AssignFoundation) کار می‌کند - و طبق تصمیم صریح کاربر،
/// Index/Details دست‌نخورده و برای همه‌ی نقش‌ها در دسترس می‌مانند.
/// </summary>
public class EquipmentControllerAuthorizationTests
{
    // SCRUM-692: the create is the entity action over Equipment with the permission Equipment.Create; the reads are operations without a module permission (signed-in users, as before).
    private static async Task<bool> MayAsync(string dbName, string? role, string module, string action)
    {
        var ctx = PemsDbContextFactory.CreateInMemory($"EquipmentAuth_{dbName}");
        foreach (var roleName in SystemRoles.All)
            ctx.Roles.Add(new ApplicationRole(roleName) { NormalizedName = roleName.ToUpperInvariant() });
        await ctx.SaveChangesAsync();
        var permissionService = new PermissionService(ctx, new AccessControlService(ctx));
        await permissionService.SeedDefaultsAsync();
        await PEMS.Tests.TestSupport.ShippedPermissionSets.ApplyAsync(ctx, "assets-defaults");   // SCRUM-1086: the seeds of the asset modules moved to the module matrix
        var services = new ServiceCollection();
        services.AddSingleton(ctx);
        await AccessControlSeeder.SeedFromLegacyAsync(services.BuildServiceProvider());
        return await permissionService.HasPermissionAsync(role != null ? new List<string> { role } : new List<string>(), module, action);
    }

    [Fact]
    public async Task Create_ViewerRole_IsNotAllowed()
        => Assert.False(await MayAsync(nameof(Create_ViewerRole_IsNotAllowed), SystemRoles.Viewer, "Equipment", "Create"));

    [Fact]
    public async Task Create_MaintenanceEngineer_IsAllowed()
        => Assert.True(await MayAsync(nameof(Create_MaintenanceEngineer_IsAllowed), SystemRoles.MaintenanceEngineer, "Equipment", "Create"));
}
