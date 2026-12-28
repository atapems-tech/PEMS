using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Services;

/// <summary>The rights of a role are its grants. What a role may do is one question to <see cref="IAccessControlService"/>.</summary>
public class PermissionService(PEMSDbContext context, IAccessControlService access) : IPermissionService
{
    public async Task<bool> HasPermissionAsync(IEnumerable<string> userRoles, string moduleName, string action)
        => (await access.AuthorizeForRolesAsync(userRoles, moduleName, action)).Allowed;

    public async Task<IReadOnlyList<string>> HeldAsync(string roleName, IReadOnlyCollection<string> rights)
        => await context.RolePermissionGrants
            .Where(g => g.IsActive && rights.Contains(g.Permission!.Name) && context.Roles.Any(r => r.Id == g.RoleId && r.Name == roleName))
            .Select(g => g.Permission!.Name).ToListAsync();

    /// <summary>A right that is taken back keeps its row, switched off, so no install gives it again.</summary>
    public async Task<bool> SetAsync(string roleName, IReadOnlyCollection<string> rights, IReadOnlySet<string> held)
    {
        if (await context.Roles.Where(r => r.Name == roleName).Select(r => (int?)r.Id).FirstOrDefaultAsync() is not { } roleId) return false;
        var permissions = await context.Permissions.Where(p => rights.Contains(p.Name)).ToDictionaryAsync(p => p.Name, StringComparer.OrdinalIgnoreCase);
        var stored = await context.RolePermissionGrants.Where(g => g.RoleId == roleId && rights.Contains(g.Permission!.Name))
            .ToDictionaryAsync(g => g.PermissionId);
        foreach (var name in rights)
        {
            var permission = permissions.GetValueOrDefault(name);
            if (permission is not null && stored.TryGetValue(permission.PermissionId, out var grant)) grant.IsActive = held.Contains(name);
            else if (held.Contains(name))
                context.RolePermissionGrants.Add(new RolePermissionGrant { RoleId = roleId, Permission = permission ?? Permission.Of(name) });
        }
        await context.SaveChangesAsync();
        return true;
    }
}
