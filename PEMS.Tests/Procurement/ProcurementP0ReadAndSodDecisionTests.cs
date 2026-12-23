using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.DTOs;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Seed;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Controllers;
using PEMS.Web.Functions.Supply;

namespace PEMS.Tests.Procurement;

/// <summary>
/// تصمیم‌های مالک ۲۰۲۶-۱۰-۱۴ برای گیت P0:
///  * P0-09 / D-OPEN-02: صفحات خواندنی خرید/انبار مجوز View می‌خواهند؛ نقش‌هایی که روی همان ماژول مجوز دیگری دارند View می‌گیرند.
///  * P0-10 / D-OPEN-04: ایجادکننده‌ی مناقصه نمی‌تواند آن را تأیید کند؛ SystemAdmin مستثنا با ثبت ممیزی.
/// (P0-10 is on the definitions now: TenderShippedTests.The_one_who_made_the_tender_may_not_approve_it_and_an_administrator_who_does_leaves_an_event.)
/// (D-OPEN-05، ویرایشگر قرارداد ≠ تأییدکننده، در ContractOnDefinitionsShippedTests است.)
/// </summary>
public class ProcurementP0ReadAndSodDecisionTests
{
    private static async Task<(PEMSDbContext Ctx, PermissionService Permissions, AccessControlService Access)> CreateAsync(string name)
    {
        var ctx = PemsDbContextFactory.CreateInMemory($"P0Read_{name}");
        foreach (var roleName in SystemRoles.All)
            ctx.Roles.Add(new ApplicationRole(roleName) { NormalizedName = roleName.ToUpperInvariant() });
        await ctx.SaveChangesAsync();

        var access = new AccessControlService(ctx);
        var permissions = new PermissionService(ctx, access);
        await permissions.SeedDefaultsAsync(); await PEMS.Tests.TestSupport.ShippedPermissionSets.ApplyAsync(ctx, "contracts-governance");   // SCRUM-1250: the contract rows are the matrix of that set

        var services = new ServiceCollection();
        services.AddSingleton(ctx);
        await AccessControlSeeder.SeedFromLegacyAsync(services.BuildServiceProvider());
        return (ctx, permissions, access);
    }

    private static FakeCurrentUserService User(params string[] roles) => new() { Roles = roles.ToList() };

    // ==============================================================================
    // P0-09: هر صفحه‌ی خواندنی بدون View رد می‌شود (قبل از هر دسترسی به داده؛ وابستگی‌های دیگر عمداً null هستند)
    // ==============================================================================

    [Fact]
    public async Task Contract_CreateForm_WithoutPermission_IsForbidden()
    {
        // the create form is /f/contract-create (form permission Contracts.Create) of the model supply.contract; its action asks the access decision and creates under the gate of that permission
        var model = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(PEMS.Tests.TestSupport.ShippedDefinitions.Folder, "model", "core", "supply.contract.json")))!["payload"]!;   // the sectioned container
        Assert.Equal("Contracts.Create", model["forms"]!["contract-create"]!["payload"]!["permission"]!.GetValue<string>());
        Assert.Equal("Contracts.Create", model["access"]!["gates"]!["create"]!["permission"]!.GetValue<string>());
        var (ctx, permissions, access) = await CreateAsync(nameof(Contract_CreateForm_WithoutPermission_IsForbidden));
        Assert.False(await permissions.HasPermissionAsync(new[] { SystemRoles.Viewer }, "Contracts", "Create"));
    }

    [Theory]
    [InlineData("Contracts", SystemRoles.Legal)]
    [InlineData("Contracts", SystemRoles.QAManager)]
    [InlineData("Contracts", SystemRoles.EngineeringManager)]
    [InlineData("Vendors", SystemRoles.ContractManager)]
    [InlineData("IRN", SystemRoles.QAManager)]
    [InlineData("MaterialItem", SystemRoles.MaintenanceEngineer)]
    public async Task EverySeededRoleWithAnotherPermission_OnTheModule_HasView(string module, string role)
    {
        var (_, permissions, _) = await CreateAsync($"seeded_{module}_{role}");

        Assert.True(await permissions.HasPermissionAsync(new[] { role }, module, "View"));
    }

    // ==============================================================================
    // P0-09: ProcurementReadViewSeeder - فقط افزایشی، Idempotent، و پایدار در برابر همگام‌سازی Legacy
    // ==============================================================================

    [Fact]
    public async Task Seeder_GivesViewToRowsThatHoldAnotherPermission_AndTheGrantSurvivesTheLegacySync()
    {
        var (ctx, permissions, _) = await CreateAsync(nameof(Seeder_GivesViewToRowsThatHoldAnotherPermission_AndTheGrantSurvivesTheLegacySync));
        var row = ctx.RolePermissions.Single(r => r.RoleName == SystemRoles.QAManager && r.ModuleName == "IRN");
        row.CanView = false;                                   // ردیفی که مدیر View آن را برداشته ولی Edit/Approve دارد
        await ctx.SaveChangesAsync();
        var services = new ServiceCollection(); services.AddSingleton(ctx);
        await AccessControlSeeder.SeedFromLegacyAsync(services.BuildServiceProvider());
        Assert.False(await permissions.HasPermissionAsync(new[] { SystemRoles.QAManager }, "IRN", "View"));

        var changed = await ProcurementReadViewSeeder.EnsureAsync(ctx);
        await AccessControlSeeder.SeedFromLegacyAsync(services.BuildServiceProvider());

        Assert.Equal(1, changed);
        Assert.True(row.CanView);
        Assert.True(await permissions.HasPermissionAsync(new[] { SystemRoles.QAManager }, "IRN", "View"));
        Assert.Equal(0, await ProcurementReadViewSeeder.EnsureAsync(ctx));   // Idempotent
    }

    [Fact]
    public async Task Seeder_DoesNotTouchRowsWithoutPermissions_OrModulesOutsideTheDecision()
    {
        var (ctx, _, _) = await CreateAsync(nameof(Seeder_DoesNotTouchRowsWithoutPermissions_OrModulesOutsideTheDecision));
        // CanView پیش‌فرض موجودیت true است؛ این‌جا صراحتاً false
        ctx.RolePermissions.Add(new RolePermission { RoleName = SystemRoles.HSE, ModuleName = "IRN", CanView = false, CreatedDate = DateTime.Now });                       // هیچ مجوزی
        ctx.RolePermissions.Add(new RolePermission { RoleName = SystemRoles.HSE, ModuleName = "WorkRequest", CanView = false, CanEdit = true, CreatedDate = DateTime.Now }); // خارج از محدوده
        await ctx.SaveChangesAsync();

        await ProcurementReadViewSeeder.EnsureAsync(ctx);

        Assert.False(ctx.RolePermissions.Single(r => r.RoleName == SystemRoles.HSE && r.ModuleName == "IRN").CanView);
        Assert.False(ctx.RolePermissions.Single(r => r.RoleName == SystemRoles.HSE && r.ModuleName == "WorkRequest").CanView);
    }

    [Fact]
    public async Task Seeder_AddsViewForRolesThatOnlyHoldARoleModuleAction_OnceOnly()
    {
        var (ctx, _, _) = await CreateAsync(nameof(Seeder_AddsViewForRolesThatOnlyHoldARoleModuleAction_OnceOnly));
        ctx.RoleModuleActions.Add(new RoleModuleAction { RoleName = SystemRoles.Finance, Module = "StoreRequisition", Action = "Approve" });
        await ctx.SaveChangesAsync();

        await ProcurementReadViewSeeder.EnsureAsync(ctx);
        await ProcurementReadViewSeeder.EnsureAsync(ctx);

        Assert.Single(ctx.RoleModuleActions.Where(a => a.RoleName == SystemRoles.Finance && a.Module == "StoreRequisition" && a.Action == "View"));
    }
}
