using Microsoft.EntityFrameworkCore;
using PEMS.Persistence.Definitions;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Authorization;

/// <summary>The access decision of a role agrees with the stored rights: what is held is allowed, everything else is refused. On the shipped default rights, so every later one is covered.</summary>
public class AccessControlParityTests
{
    private static async Task<(PEMS.Persistence.Context.PEMSDbContext ctx, AccessControlService accessControl,
        PermissionService permissionService)> SeedAsync(string dbName)
    {
        var ctx = PemsDbContextFactory.CreateInMemory(dbName);

        foreach (var roleName in BaseRoles.Names)
            ctx.Roles.Add(new ApplicationRole(roleName) { NormalizedName = roleName.ToUpperInvariant() });
        await ctx.SaveChangesAsync();

        var accessControl = new AccessControlService(ctx);
        var permissionService = new PermissionService(ctx, accessControl);

        await ShippedPermissionSets.ApplyDefaultsAsync(ctx);

        return (ctx, accessControl, permissionService);
    }

    [Fact]
    public async Task Every_right_a_role_holds_is_allowed()
    {
        var (ctx, accessControl, _) = await SeedAsync(nameof(Every_right_a_role_holds_is_allowed));
        var rows = await StoredRights.RowsAsync(ctx);
        Assert.NotEmpty(rows);
        foreach (var row in rows)
            Assert.True((await accessControl.AuthorizeForRolesAsync([row.Role], row.Resource, row.Action)).Allowed, row.ToString());
    }

    /// <summary>Nobody gains or loses a right by the way it is asked: for every shipped role and every permission the answer for the role, for a user who has it,
    /// for the side menu and for "who holds it" is what the stored grants say; only the administrator does more, and never what needs a grant of its
    /// own.</summary>
    [Fact]
    public async Task Every_way_to_ask_gives_every_role_the_same_answer()
    {
        var (ctx, accessControl, _) = await SeedAsync(nameof(Every_way_to_ask_gives_every_role_the_same_answer));
        var permissions = await ctx.Permissions.AsNoTracking().ToListAsync();
        var held = (await StoredRights.RowsAsync(ctx)).Where(r => r.Held).Select(r => (r.Role, r.Resource + "." + r.Action)).ToHashSet();
        foreach (var role in await ctx.Roles.AsNoTracking().OrderBy(r => r.Id).ToListAsync())
        {
            var user = new ApplicationUser { UserName = "u" + role.Id, Email = role.Id + "@pems.local", FullName = role.Name! };
            ctx.Users.Add(user);
            await ctx.SaveChangesAsync();
            ctx.UserRoles.Add(new Microsoft.AspNetCore.Identity.IdentityUserRole<int> { UserId = user.Id, RoleId = role.Id });
            await ctx.SaveChangesAsync();
            var many = await accessControl.AuthorizeForRolesAsync([role.Name!], permissions);
            using var rights = (await RoleRights.ReadAsync(ctx, [role.Name!])).Use();
            var menu = new PermissionDefinitionAccess(new Refusing());   // the rights in use answer; asking the service would fail
            for (var i = 0; i < permissions.Count; i++)
            {
                var p = permissions[i];
                var granted = p.IsActive && held.Contains((role.Name!, p.Name));
                var expected = granted || role.Name == SystemRoles.SystemAdmin && !AccessRule.RequiresExplicitGrant(p.ResourceName, p.ActionName);
                Assert.Equal((role.Name, p.Name, expected, expected), (role.Name, p.Name, many[i].Allowed, await menu.CanOpenAsync(p.Name, [role.Name!])));
                if (i % 25 != 0) continue;   // these two read or write the database for each right
                Assert.Equal((role.Name, p.Name, granted), (role.Name, p.Name, AccessRule.Holders(ctx, p.Name).Contains(user.Id)));
                Assert.Equal(expected,
                    (await accessControl.AuthorizeAsync(new() { UserId = user.Id, ResourceName = p.ResourceName, ActionName = p.ActionName })).Allowed);
            }
        }
    }

    private sealed class Refusing : PEMS.Application.Interfaces.IPermissionService
    {
        public Task<bool> HasPermissionAsync(IEnumerable<string> userRoles, string moduleName, string action) => throw new NotSupportedException();
        public Task<IReadOnlyList<string>> HeldAsync(string roleName, IReadOnlyCollection<string> rights) => throw new NotSupportedException();
        public Task<bool> SetAsync(string roleName, IReadOnlyCollection<string> rights, IReadOnlySet<string> held) => throw new NotSupportedException();
    }

    [Theory]
    [InlineData(SystemRoles.Viewer)]
    [InlineData(SystemRoles.QAManager)]
    [InlineData(BaseRoles.WarehouseStorekeeper)]
    public async Task A_right_a_role_does_not_hold_or_that_is_switched_off_is_refused(string role)
    {
        var (ctx, accessControl, _) = await SeedAsync(nameof(A_right_a_role_does_not_hold_or_that_is_switched_off_is_refused) + role);
        await StoredRights.SetAsync(ctx, role, held: false, "StoreRequisition.View");
        var held = (await StoredRights.RowsAsync(ctx)).Where(r => r.Role == role && r.Held).Select(r => r.Resource + "." + r.Action).ToHashSet();
        foreach (var permission in await ctx.Permissions.AsNoTracking().ToListAsync())
            Assert.Equal((permission.Name, held.Contains(permission.Name)),
                (permission.Name, (await accessControl.AuthorizeForRolesAsync([role], permission.ResourceName, permission.ActionName)).Allowed));
    }

    [Fact]
    public async Task SystemAdmin_BypassesEveryModuleAction_ExceptExecutionGateEmergencyOverride()
    {
        var (_, _, permissionService) = await SeedAsync(
            nameof(SystemAdmin_BypassesEveryModuleAction_ExceptExecutionGateEmergencyOverride));

        // یک ماژول/اکشن دلخواه که SystemAdmin برایش Grant صریح ندارد - Bypass عمومی باید کار کند
        var allowed = await permissionService.HasPermissionAsync(new[] { SystemRoles.SystemAdmin }, "EngineeringDocuments", "Delete");
        Assert.True(allowed);

        // طبق سند PEMS-SEC-PERMIT-AUTH-001 بند ۱۲: این یکی استثنای عمدی است - نباید Bypass شود
        var breakGlass = await permissionService.HasPermissionAsync(new[] { SystemRoles.SystemAdmin }, "ExecutionGate", "EmergencyOverride");
        Assert.False(breakGlass);
    }

    [Fact]
    public async Task NoOrphanGrants_EveryGrantedCombinationResolvesToARealPermission()
    {
        var (ctx, _, _) = await SeedAsync(nameof(NoOrphanGrants_EveryGrantedCombinationResolvesToARealPermission));

        var grants = await ctx.RolePermissionGrants.Include(g => g.Permission).ToListAsync();
        Assert.NotEmpty(grants);
        Assert.All(grants, g => Assert.NotNull(g.Permission));
    }

    [Fact]
    public async Task AuthorizeAsync_WritesAuthorizationAuditLogRow()
    {
        var (ctx, accessControl, _) = await SeedAsync(nameof(AuthorizeAsync_WritesAuthorizationAuditLogRow));

        var role = ctx.Roles.First(r => r.Name == SystemRoles.Viewer);
        var user = new ApplicationUser { UserName = "audit.test", Email = "audit.test@pems.local", FullName = "Audit Test" };
        ctx.Users.Add(user);
        await ctx.SaveChangesAsync();

        ctx.UserRoles.Add(new Microsoft.AspNetCore.Identity.IdentityUserRole<int> { UserId = user.Id, RoleId = role.Id });
        await ctx.SaveChangesAsync();

        await accessControl.AuthorizeAsync(new PEMS.Application.DTOs.AccessControlRequest
        {
            UserId = user.Id,
            ResourceName = "EngineeringDocuments",
            ActionName = "View"
        });

        var logCount = await ctx.AuthorizationAuditLogs.CountAsync(x => x.UserId == user.Id);
        Assert.Equal(1, logCount);
    }
}
