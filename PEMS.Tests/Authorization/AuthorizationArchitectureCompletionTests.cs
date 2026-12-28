using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.DTOs;
using PEMS.Domain.Entities;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Seed;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Authorization;

/// <summary>
/// طبق «PEMS Authorization Architecture Completion» فاز ۳/۴: پوشش تازه برای دقیقاً همان مسیرهایی
/// که ممیزی قبلی نشان داد هیچ تستی نداشتند (RolesController.Create → هیچ Grant خودکاری، و
/// PermissionService.SetAsync → اثر فوری روی RolePermissionGrant بدون Restart، شامل مسیر لغو که
/// تازه اضافه شده). AccessControlParityTests/AccessControlScopeAndSoDTests موجود دست‌نخورده
/// می‌مانند - این فایل مکملشان است، نه جایگزین.
/// </summary>
public class AuthorizationArchitectureCompletionTests
{
    private static readonly string[] Inspection = Permission.Standard.Select(a => "Inspection." + a).ToArray();

    private static async Task<(PEMS.Persistence.Context.PEMSDbContext ctx, AccessControlService access, PermissionService permissionService)> SeedAsync(string dbName)
    {
        var ctx = PemsDbContextFactory.CreateInMemory(dbName);

        foreach (var roleName in BaseRoles.OfPlatform)
            ctx.Roles.Add(new ApplicationRole(roleName) { NormalizedName = roleName.ToUpperInvariant() });
        await ctx.SaveChangesAsync();

        var access = new AccessControlService(ctx);
        var permissionService = new PermissionService(ctx, access);
        await ShippedPermissionSets.ApplyDefaultsAsync(ctx, "documents-defaults");
        await ShippedPermissionSets.ApplyAsync(ctx, ShippedPermissionSets.AccessControlGrants);   // SCRUM-1150: was AccessControlSeeder phase 3

        return (ctx, access, permissionService);
    }

    [Fact]
    public async Task Creating_a_role_grants_nothing_and_it_stays_denied_until_explicitly_configured()
    {
        var (ctx, access, _) = await SeedAsync(nameof(Creating_a_role_grants_nothing_and_it_stays_denied_until_explicitly_configured));

        // دقیقاً همان کاری که RolesController.Create انجام می‌دهد: فقط INSERT روی AspNetRoles
        var role = new ApplicationRole("maintenance planning") { NormalizedName = "MAINTENANCE PLANNING" };
        ctx.Roles.Add(role);
        await ctx.SaveChangesAsync();

        Assert.False(await ctx.RolePermissionGrants.AnyAsync(g => g.RoleId == role.Id));

        var decision = await access.AuthorizeForRolesAsync(new[] { "maintenance planning" }, "WorkOrder", "View");
        Assert.False(decision.Allowed);
        Assert.Equal(AccessDecisionReason.DeniedByRole, decision.Reason);
    }

    /// <summary>What tools/TestAccountProvisioner and tools/LoadTestSeed do: the rights through the service, the roles of a user past the services, then the seeder.</summary>
    [Fact]
    public async Task SCRUM_1397_a_right_and_a_role_of_a_user_written_by_a_tool_count_after_the_seeder()
    {
        var (ctx, access, permissionService) = await SeedAsync(nameof(SCRUM_1397_a_right_and_a_role_of_a_user_written_by_a_tool_count_after_the_seeder));
        var role = new ApplicationRole("TEST.Requester") { NormalizedName = "TEST.REQUESTER" };
        ctx.Roles.Add(role);
        await ctx.SaveChangesAsync();
        ctx.UserRoles.Add(new() { UserId = 4711, RoleId = role.Id });
        await ctx.SaveChangesAsync();
        await permissionService.SetAsync("TEST.Requester", ["PartCatalogue.Create"], new HashSet<string> { "PartCatalogue.Create" });

        await AccessControlSeeder.SeedRoleAssignmentsAsync(new ServiceCollection().AddSingleton(ctx).BuildServiceProvider());
        Assert.True((await access.AuthorizeForRolesAsync(new[] { "TEST.Requester" }, "PartCatalogue", "Create")).Allowed);
        Assert.True(await ctx.RoleAssignments.AnyAsync(a => a.UserId == 4711 && a.RoleId == role.Id && a.IsActive));
    }

    [Fact]
    public async Task Granting_a_permission_through_the_matrix_takes_effect_immediately_without_a_restart()
    {
        var (ctx, access, permissionService) = await SeedAsync(nameof(Granting_a_permission_through_the_matrix_takes_effect_immediately_without_a_restart));

        var role = new ApplicationRole("QualityInspector") { NormalizedName = "QUALITYINSPECTOR" };
        ctx.Roles.Add(role);
        await ctx.SaveChangesAsync();

        Assert.False((await access.AuthorizeForRolesAsync(new[] { "QualityInspector" }, "Inspection", "View")).Allowed);

        // دقیقاً همان مسیری که Admin/PermissionMatrix هنگام ذخیره صدا می‌زند
        await permissionService.SetAsync("QualityInspector", Inspection, new HashSet<string> { "Inspection.View", "Inspection.Create" });

        // بدون هیچ فراخوان دیگری (بدون شبیه‌سازی Restart/AccessControlSeeder دوباره) - باید همین الان منعکس شود
        var decision = await access.AuthorizeForRolesAsync(new[] { "QualityInspector" }, "Inspection", "View");
        Assert.True(decision.Allowed, decision.Detail);
        Assert.True((await access.AuthorizeForRolesAsync(new[] { "QualityInspector" }, "Inspection", "Create")).Allowed);
        Assert.False((await access.AuthorizeForRolesAsync(new[] { "QualityInspector" }, "Inspection", "Approve")).Allowed);
    }

    [Fact]
    public async Task Revoking_a_permission_through_the_matrix_denies_immediately_without_a_restart()
    {
        var (ctx, access, permissionService) = await SeedAsync(nameof(Revoking_a_permission_through_the_matrix_denies_immediately_without_a_restart));

        var role = new ApplicationRole("QualityInspector2") { NormalizedName = "QUALITYINSPECTOR2" };
        ctx.Roles.Add(role);
        await ctx.SaveChangesAsync();

        await permissionService.SetAsync("QualityInspector2", Inspection, new HashSet<string> { "Inspection.View", "Inspection.Create" });
        Assert.True((await access.AuthorizeForRolesAsync(new[] { "QualityInspector2" }, "Inspection", "Create")).Allowed);

        // مدیر Checkbox «Create» را برمی‌دارد - این دقیقاً نقطه‌ای است که پیش از این تغییر، Grant
        // قدیمی برای همیشه فعال می‌ماند (فقط GrantIfTrueAsync، بدون مسیر لغو)
        await permissionService.SetAsync("QualityInspector2", Inspection, new HashSet<string> { "Inspection.View" });

        var decision = await access.AuthorizeForRolesAsync(new[] { "QualityInspector2" }, "Inspection", "Create");
        Assert.False(decision.Allowed, "Revoking a checkbox must actually deny the runtime decision, not just leave a stale grant active.");
        Assert.True((await access.AuthorizeForRolesAsync(new[] { "QualityInspector2" }, "Inspection", "View")).Allowed, "Revoking Create must not accidentally also revoke View.");
    }

    [Fact]
    public async Task EngineeringManager_can_approve_any_discipline_but_EngineeringSupervisor_cannot()
    {
        var (_, access, _) = await SeedAsync(nameof(EngineeringManager_can_approve_any_discipline_but_EngineeringSupervisor_cannot));

        Assert.True((await access.AuthorizeForRolesAsync(new[] { SystemRoles.EngineeringManager }, "EngineeringDocuments", "Approve")).Allowed);
        Assert.True((await access.AuthorizeForRolesAsync(new[] { SystemRoles.EngineeringManager }, "EngineeringDocuments", "ApproveAllDisciplines")).Allowed);

        Assert.True((await access.AuthorizeForRolesAsync(new[] { SystemRoles.EngineeringSupervisor }, "EngineeringDocuments", "Approve")).Allowed);
        Assert.False((await access.AuthorizeForRolesAsync(new[] { SystemRoles.EngineeringSupervisor }, "EngineeringDocuments", "ApproveAllDisciplines")).Allowed);

        Assert.False((await access.AuthorizeForRolesAsync(new[] { SystemRoles.DisciplineEngineer }, "EngineeringDocuments", "Approve")).Allowed);
    }
}
