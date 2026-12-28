using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;

namespace PEMS.Tests.TestSupport;

/// <summary>SCRUM-1491: the rights of the roles as they stand in a test database, in the one store that decides (RolePermissionGrants).</summary>
public static class StoredRights
{
    /// <summary>One stored right of a role; <c>Held</c> is false when it is switched off.</summary>
    public sealed record Row(string Role, string Resource, string Action, bool Held);

    /// <summary>The stored rights, of the given resources or of all.</summary>
    public static async Task<List<Row>> RowsAsync(PEMSDbContext db, params string[] resources)
        => (await (from g in db.RolePermissionGrants.AsNoTracking()
                   join r in db.Roles on g.RoleId equals r.Id
                   join p in db.Permissions on g.PermissionId equals p.PermissionId
                   select new { r.Name, p.ResourceName, p.ActionName, g.IsActive }).ToListAsync())
            .Where(r => resources.Length == 0 || resources.Contains(r.ResourceName)).Select(r => new Row(r.Name!, r.ResourceName, r.ActionName, r.IsActive)).ToList();

    /// <summary>The actions a role holds on a resource, sorted.</summary>
    public static async Task<string[]> HeldAsync(PEMSDbContext db, string role, string resource)
        => (await RowsAsync(db, resource)).Where(r => r.Role == role && r.Held).Select(r => r.Action).Order(StringComparer.Ordinal).ToArray();

    /// <summary>Gives the rights (<c>WorkOrder.View</c>) to a role or switches them off, as an administrator does; a missing role or right is made.</summary>
    public static async Task SetAsync(PEMSDbContext db, string role, bool held, params string[] rights)
    {
        var id = await db.Roles.Where(r => r.Name == role).Select(r => (int?)r.Id).FirstOrDefaultAsync();
        if (id is null)
        {
            var made = new ApplicationRole(role) { NormalizedName = role.ToUpperInvariant() };
            db.Roles.Add(made);
            await db.SaveChangesAsync();
            id = made.Id;
        }
        foreach (var right in rights)
        {
            var permission = await db.Permissions.FirstOrDefaultAsync(p => p.Name == right) ?? db.Permissions.Add(Permission.Of(right)).Entity;
            await db.SaveChangesAsync();
            var grant = await db.RolePermissionGrants.FirstOrDefaultAsync(g => g.RoleId == id && g.PermissionId == permission.PermissionId)
                ?? db.RolePermissionGrants.Add(new RolePermissionGrant { RoleId = id.Value, PermissionId = permission.PermissionId, CreatedDate = DateTime.Now }).Entity;
            grant.IsActive = held;
        }
        await db.SaveChangesAsync();
    }
}
