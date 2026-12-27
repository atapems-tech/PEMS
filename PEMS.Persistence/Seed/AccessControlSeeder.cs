using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Seed;

/// <summary>Copies RolePermission, RoleModuleAction and AspNetUserRoles into Permission, RolePermissionGrant and RoleAssignment, which alone decide; the source
/// tables are only read. Each of the three steps can run again by itself: one guard for all ("skip when any row exists") would miss what is added to a source
/// later.</summary>
public static class AccessControlSeeder
{
    /// <summary>What Permission.IsDestructive marks; it blocks nothing.</summary>
    private static readonly HashSet<string> DestructiveActions = new(StringComparer.OrdinalIgnoreCase)
    {
        "Delete", "HardDelete", "Cancel", "Reject", "Approve", "Issue", "Unissue", "Close",
        "Reopen", "Freeze", "Unfreeze", "Override", "EmergencyOverride", "Hold", "ReleaseHold",
        "Revoke", "Isolate", "Deisolate", "Suspend", "Resume"
    };

    /// <summary>The matrix rows, named actions and user roles as grants and role assignments. <paramref name="addOnly"/>: a grant that is stored keeps,
    /// active or not.</summary>
    public static async Task SeedFromLegacyAsync(IServiceProvider services, bool addOnly = false)
    {
        var db = services.GetRequiredService<PEMSDbContext>();
        var cache = new Dictionary<string, Permission>(StringComparer.Ordinal);
        await SyncRowsAsync(db, cache, await db.RolePermissions.ToListAsync(), addOnly);
        foreach (var row in await db.RoleModuleActions.ToListAsync())
            await SyncGrantAsync(db, cache, row.RoleName, row.Module, row.Action, true, addOnly);
        await SeedRoleAssignmentsFromUserRolesAsync(db);
    }

    /// <summary>One role, right after PermissionService.SetPermissionsAsync saved its rows, so a change counts from the next request.</summary>
    public static async Task SyncRoleFromRolePermissionsAsync(PEMSDbContext db, string roleName)
        => await SyncRowsAsync(db, new(StringComparer.Ordinal), await db.RolePermissions.Where(x => x.RoleName == roleName).ToListAsync(), addOnly: false);

    private static async Task SyncRowsAsync(PEMSDbContext db, Dictionary<string, Permission> cache, List<RolePermission> rows, bool addOnly)
    {
        foreach (var row in rows)
            foreach (var (action, granted) in new[]
            {
                ("View", row.CanView), ("Create", row.CanCreate), ("Edit", row.CanEdit), ("Delete", row.CanDelete), ("Approve", row.CanApprove),
                ("ManualNumber", row.CanManualNumber), ("Freeze", row.CanFreeze), ("Unfreeze", row.CanUnfreeze), ("Hold", row.CanHold),
                ("ReleaseHold", row.CanReleaseHold),
            })
                await SyncGrantAsync(db, cache, row.RoleName, row.ModuleName, action, granted, addOnly);
    }

    /// <summary>A box that is cleared switches its grant off and keeps the row, so the matrix takes a right back as well as it gives one.</summary>
    private static async Task SyncGrantAsync(
        PEMSDbContext db, Dictionary<string, Permission> cache, string roleName, string resourceName, string actionName, bool granted, bool addOnly)
    {
        var permission = await GetOrCreatePermissionAsync(db, cache, resourceName, actionName);
        if (await db.Roles.Where(r => r.Name == roleName).Select(r => (int?)r.Id).FirstOrDefaultAsync() is not { } roleId) return;

        var stored = await db.RolePermissionGrants.FirstOrDefaultAsync(g => g.RoleId == roleId && g.PermissionId == permission.PermissionId);
        if (stored is null ? !granted : addOnly || stored.IsActive == granted) return;

        if (stored is null) db.RolePermissionGrants.Add(new RolePermissionGrant { RoleId = roleId, PermissionId = permission.PermissionId, IsActive = true });
        else stored.IsActive = granted;
        await db.SaveChangesAsync();
    }

    private static async Task<Permission> GetOrCreatePermissionAsync(
        PEMSDbContext db, Dictionary<string, Permission> cache, string resourceName, string actionName)
    {
        var name = $"{resourceName}.{actionName}";
        if (cache.TryGetValue(name, out var cached)) return cached;

        var existing = await db.Permissions.FirstOrDefaultAsync(p => p.Name == name);
        if (existing != null)
        {
            cache[name] = existing;
            return existing;
        }

        var permission = new Permission
        {
            Name = name,
            ResourceName = resourceName,
            ActionName = actionName,
            IsDestructive = DestructiveActions.Contains(actionName),
            IsActive = true
        };
        db.Permissions.Add(permission);
        await db.SaveChangesAsync();

        cache[name] = permission;
        return permission;
    }

    private static async Task SeedRoleAssignmentsFromUserRolesAsync(PEMSDbContext db)
    {
        var userRoles = await db.UserRoles.Select(ur => new { ur.UserId, ur.RoleId }).ToListAsync();
        var assigned = (await db.RoleAssignments.Where(a => a.ScopeType == "Global").Select(a => new { a.UserId, a.RoleId }).ToListAsync()).ToHashSet();

        foreach (var ur in userRoles)
        {
            if (assigned.Contains(ur)) continue;

            db.RoleAssignments.Add(new RoleAssignment
            {
                UserId = ur.UserId,
                RoleId = ur.RoleId,
                ScopeType = "Global",
                AssignmentType = "Direct",
                IsActive = true
            });
        }

        await db.SaveChangesAsync();
    }
}
