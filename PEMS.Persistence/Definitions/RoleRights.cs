using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Services;

namespace PEMS.Persistence.Definitions;

/// <summary>
/// SCRUM-1387: the permissions and the definition grants of a set of roles, read once. While it is in use (<see cref="Use"/>)
/// <see cref="PermissionDefinitionAccess"/> answers those roles (any of them, or none) from it, so asking about every page of the side menu costs two
/// reads, not a few for each page. The decision stays the one of <see cref="AccessControlService"/>.
/// </summary>
public sealed class RoleRights
{
    private static readonly AsyncLocal<RoleRights?> InUse = new();

    private readonly Dictionary<string, HashSet<string>> _held;
    private readonly ILookup<(string Kind, string Key), DefinitionGrantRecord> _grants;

    private RoleRights(Dictionary<string, HashSet<string>> held, ILookup<(string, string), DefinitionGrantRecord> grants) => (_held, _grants) = (held, grants);

    public static async Task<RoleRights> ReadAsync(PEMSDbContext db, IReadOnlyCollection<string> roles, CancellationToken ct = default)
    {
        var names = roles.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var granted = await (from g in db.RolePermissionGrants.AsNoTracking()
                             join r in db.Roles on g.RoleId equals r.Id
                             join p in db.Permissions on g.PermissionId equals p.PermissionId
                             where g.IsActive && p.IsActive && r.Name != null && names.Contains(r.Name)
                             select new { Role = r.Name!, p.ResourceName, p.ActionName }).ToListAsync(ct);
        var grants = await db.DefinitionGrants.AsNoTracking().Where(g => names.Contains(g.RoleName))
            .Select(g => new DefinitionGrantRecord(g.Kind, g.DefinitionKey, g.RoleName, g.Effect)).ToListAsync(ct);
        var held = names.ToDictionary(n => n, _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);
        foreach (var g in granted) held[g.Role].Add(g.ResourceName + "." + g.ActionName);
        return new(held, grants.ToLookup(g => (g.Kind, g.Key)));
    }

    /// <summary>Answers from these rights until the result is disposed (in this asynchronous flow only).</summary>
    public IDisposable Use()
    {
        var before = InUse.Value;
        InUse.Value = this;
        return new Restore(before);
    }

    /// <summary>The rights in use when they know every one of <paramref name="roles"/>; else null.</summary>
    internal static RoleRights? For(IReadOnlyCollection<string> roles) => InUse.Value is { } rights && roles.All(rights._held.ContainsKey) ? rights : null;

    internal bool Holds(IReadOnlyCollection<string> roles, string resource, string action)
        => !AccessControlService.RequiresExplicitGrant(resource, action) && roles.Contains(SystemRoles.SystemAdmin)
            || roles.Any(r => _held[r].Contains(resource + "." + action));

    internal IEnumerable<DefinitionGrantRecord> GrantsOf(string kind, string key) => _grants[(kind, key)];

    private sealed class Restore(RoleRights? before) : IDisposable
    {
        public void Dispose() => InUse.Value = before;
    }
}
