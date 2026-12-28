using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Authorization;

/// <summary>
/// طبق «PEMS Phase 2B»: ایجاد تجهیز مجوز Equipment.Create می‌خواهد (از نقش‌های پیش‌فرض فقط MaintenanceEngineer)؛ دیدن فهرست و جزئیات برای همه‌ی نقش‌ها باز می‌ماند.
/// </summary>
public class EquipmentControllerAuthorizationTests
{
    // SCRUM-692: the create is the entity action over Equipment with the permission Equipment.Create; the reads are operations without a module permission (signed-in users, as before).
    private static async Task<bool> MayAsync(string dbName, string? role, string module, string action)
    {
        var ctx = PemsDbContextFactory.CreateInMemory($"EquipmentAuth_{dbName}");
        foreach (var roleName in BaseRoles.OfPlatform)
            ctx.Roles.Add(new ApplicationRole(roleName) { NormalizedName = roleName.ToUpperInvariant() });
        await ctx.SaveChangesAsync();
        var permissionService = new PermissionService(ctx, new AccessControlService(ctx));
        await ShippedPermissionSets.ApplyDefaultsAsync(ctx);
        return await permissionService.HasPermissionAsync(role != null ? new List<string> { role } : new List<string>(), module, action);
    }

    [Fact]
    public async Task Create_ViewerRole_IsNotAllowed()
        => Assert.False(await MayAsync(nameof(Create_ViewerRole_IsNotAllowed), SystemRoles.Viewer, "Equipment", "Create"));

    [Fact]
    public async Task Create_MaintenanceEngineer_IsAllowed()
        => Assert.True(await MayAsync(nameof(Create_MaintenanceEngineer_IsAllowed), SystemRoles.MaintenanceEngineer, "Equipment", "Create"));
}
