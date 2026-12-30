using Microsoft.AspNetCore.Mvc;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Controllers;
using PEMS.Web.Security;

namespace PEMS.Tests.Authorization;

/// <summary>
/// The right to the quick setup (Setup/View) is a layer of its own and never gives the right to an import (MDR, VDR, equipment, MRS).
/// </summary>
public class QuickSetupAuthorizationTests
{
    private static async Task<(PEMSDbContext Ctx, IPermissionService Permissions, ICurrentUserService CurrentUser)>
        CreateInfra(string dbName, string? role)
    {
        var ctx = PemsDbContextFactory.CreateInMemory($"QuickSetupAuth_{dbName}");
        foreach (var roleName in BaseRoles.OfPlatform)
            ctx.Roles.Add(new ApplicationRole(roleName) { NormalizedName = roleName.ToUpperInvariant() });
        await ctx.SaveChangesAsync();

        var accessControl = new AccessControlService(ctx);
        var permissionService = new PermissionService(ctx, accessControl);
        await ShippedPermissionSets.ApplyDefaultsAsync(ctx);

        var currentUser = new FakeCurrentUserService { Roles = role != null ? new List<string> { role } : new List<string>() };
        return (ctx, permissionService, currentUser);
    }

    // ================= Regression: Quick Setup does not bypass domain import authorization =================

    [Fact]
    public async Task SetupPermission_DoesNotGrantEquipmentImportController_DirectAccessStillForbidden()
    {
        // who has Setup/View but not EquipmentImport is refused, also when the address of the import is called directly
        var (ctx, perms, user) = await CreateInfra(nameof(SetupPermission_DoesNotGrantEquipmentImportController_DirectAccessStillForbidden), role: SystemRoles.QAManager);
        await StoredRights.SetAsync(ctx, SystemRoles.QAManager, held: true, "Setup.View");

        // SCRUM-1250 (ERP round 1): the batches page and its rows are read under the read permission of the import profile of the model assets.equipment (EquipmentImport.View)
        Assert.False(await perms.HasPermissionAsync(user.Roles, "EquipmentImport", "View"));
    }
}
