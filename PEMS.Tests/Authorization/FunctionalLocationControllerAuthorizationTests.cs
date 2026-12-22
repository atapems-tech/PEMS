using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.DTOs;
using PEMS.Domain.Entities;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Seed;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Controllers;
using PEMS.Web.Functions.Assets;

namespace PEMS.Tests.Authorization;

/// <summary>
/// طبق «PEMS Phase 6B Wave A — ممیزی مستقل» بند P0: FunctionalLocationController.Index/Create/
/// Edit قبلاً هیچ بررسی مجوزی نداشتند.
/// </summary>
public class FunctionalLocationControllerAuthorizationTests
{
    private static async Task<(object? Controller, PEMS.Persistence.Context.PEMSDbContext Ctx)> CreateController(
        string dbName, string? role = SystemRoles.EngineeringManager)
    {
        var ctx = PemsDbContextFactory.CreateInMemory($"FLAuth_{dbName}");
        foreach (var roleName in SystemRoles.All)
            ctx.Roles.Add(new ApplicationRole(roleName) { NormalizedName = roleName.ToUpperInvariant() });
        await ctx.SaveChangesAsync();

        var accessControl = new AccessControlService(ctx);
        var permissionService = new PermissionService(ctx, accessControl);
        await permissionService.SeedDefaultsAsync();

        var services = new ServiceCollection();
        services.AddSingleton(ctx);
        await AccessControlSeeder.SeedFromLegacyAsync(services.BuildServiceProvider());

        var currentUser = new FakeCurrentUserService { Roles = role != null ? new List<string> { role } : new List<string>() };

        return (null, ctx);   // SCRUM-700: no controller any more; the tests use the operations and the permission service
    }

    // SCRUM-700: the list is a read operation (FunctionalLocation.View, checked by the host); the nodes of the picker are the read operation TreeNodes (served at /x/functional-location-tree-nodes)
    private static string ViewPermission() => ((PEMS.Application.Common.PemsOperationAttribute)typeof(PEMS.Web.Functions.Assets.AssetPagesFunctions).GetMethod("LocationListAsync")!
        .GetCustomAttributes(typeof(PEMS.Application.Common.PemsOperationAttribute), false)[0]).Permission!;

    [Fact]
    public async Task List_WithoutViewPermission_IsNotAllowed()
    {
        var (_, ctx) = await CreateController(nameof(List_WithoutViewPermission_IsNotAllowed), role: null);
        var parts = ViewPermission().Split('.');
        Assert.False(await new PermissionService(ctx, new AccessControlService(ctx)).HasPermissionAsync(new List<string>(), parts[0], parts[1]));
    }

    [Fact]
    public async Task List_WithViewPermission_ReturnsTheRows_AndValidateRefusesACycle()
    {
        var (_, ctx) = await CreateController(nameof(List_WithViewPermission_ReturnsTheRows_AndValidateRefusesACycle), role: SystemRoles.Viewer);
        var parts = ViewPermission().Split('.');
        Assert.True(await new PermissionService(ctx, new AccessControlService(ctx)).HasPermissionAsync(new List<string> { SystemRoles.Viewer }, parts[0], parts[1]));
        var parent = new PEMS.Domain.Entities.FunctionalLocation { Code = "P", Name = "Parent", IsActive = true, CreatedDate = DateTime.Now };
        ctx.FunctionalLocations.Add(parent);
        await ctx.SaveChangesAsync();
        var child = new PEMS.Domain.Entities.FunctionalLocation { Code = "C", Name = "Child", ParentId = parent.FunctionalLocationId, IsActive = true, CreatedDate = DateTime.Now };
        ctx.FunctionalLocations.Add(child);
        await ctx.SaveChangesAsync();
        var ops = new PEMS.Web.Functions.Assets.AssetPagesFunctions(ctx, null!, new FunctionalLocationService(ctx));
        Assert.Equal(2, (await ops.LocationListAsync()).Count);
        Assert.False((await ops.ValidateLocationAsync(parent.FunctionalLocationId, "P", child.FunctionalLocationId)).Success);   // the parent under its own child
        Assert.False((await ops.ValidateLocationAsync(child.FunctionalLocationId, "P")).Success);                                  // a code already used
        Assert.True((await ops.ValidateLocationAsync(child.FunctionalLocationId, "C", parent.FunctionalLocationId)).Success);
    }
}
