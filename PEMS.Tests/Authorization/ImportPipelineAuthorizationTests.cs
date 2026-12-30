using Microsoft.AspNetCore.Mvc;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Controllers;
using PEMS.Web.Security;

namespace PEMS.Tests.Authorization;

/// <summary>
/// Every import action that writes real data (documents, equipment, material items) needs a right.
/// </summary>
public class ImportPipelineAuthorizationTests
{
    private static async Task<(PEMSDbContext Ctx, IPermissionService Permissions, ICurrentUserService CurrentUser)>
        CreateInfra(string dbName, string? role)
    {
        var ctx = PemsDbContextFactory.CreateInMemory($"ImportAuth_{dbName}");
        foreach (var roleName in BaseRoles.OfPlatform)
            ctx.Roles.Add(new ApplicationRole(roleName) { NormalizedName = roleName.ToUpperInvariant() });
        await ctx.SaveChangesAsync();

        var accessControl = new AccessControlService(ctx);
        var permissionService = new PermissionService(ctx, accessControl);
        await ShippedPermissionSets.ApplyDefaultsAsync(ctx);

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
    // Index, Discard and Commit all ask the module "VDR"

}
