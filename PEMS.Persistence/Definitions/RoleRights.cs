using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;

namespace PEMS.Persistence.Definitions;

/// <summary>The permissions and the definition grants of a set of roles, read once. While it is in use (<see cref="Use"/>) <see
/// cref="PermissionDefinitionAccess"/> answers those roles (any of them, or none) from it, so asking about every page of the side menu costs three reads, not a
/// few for each page. The decision is the one of <see cref="AccessRule"/>.</summary>
public sealed class RoleRights
{
    private static readonly AsyncLocal<RoleRights?> InUse = new();

    private readonly IReadOnlyDictionary<string, HeldRole> _roles;
    private readonly ILookup<string, int> _holders;
    private readonly ILookup<(string Kind, string Key), DefinitionGrantRecord> _grants;

    private RoleRights(IEnumerable<HeldRole> roles, ILookup<string, int> holders, ILookup<(string, string), DefinitionGrantRecord> grants)
        => (_roles, _holders, _grants) = (roles.ToDictionary(r => r.Name, StringComparer.OrdinalIgnoreCase), holders, grants);

    public static async Task<RoleRights> ReadAsync(PEMSDbContext db, IReadOnlyCollection<string> roles, CancellationToken ct = default)
    {
        var names = roles.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var held = await AccessRule.RolesAsync(db, names, ct);
        var ids = held.Select(r => r.Id).OfType<int>().ToList();
        var granted = await db.RolePermissionGrants.AsNoTracking().Where(g => g.IsActive && g.Permission!.IsActive && ids.Contains(g.RoleId))
            .Select(g => new { g.RoleId, g.Permission!.ResourceName, g.Permission.ActionName }).ToListAsync(ct);
        var grants = await db.DefinitionGrants.AsNoTracking().Where(g => names.Contains(g.RoleName))
            .Select(g => new DefinitionGrantRecord(g.Kind, g.DefinitionKey, g.RoleName, g.Effect)).ToListAsync(ct);
        return new(held, granted.ToLookup(g => g.ResourceName + "." + g.ActionName, g => g.RoleId, StringComparer.OrdinalIgnoreCase),
            grants.ToLookup(g => (g.Kind, g.Key)));
    }

    /// <summary>Answers from these rights until the result is disposed (in this asynchronous flow only).</summary>
    public IDisposable Use()
    {
        var before = InUse.Value;
        InUse.Value = this;
        return new Restore(before);
    }

    /// <summary>The rights in use when they know every one of <paramref name="roles"/>; else null.</summary>
    internal static RoleRights? For(IReadOnlyCollection<string> roles) => InUse.Value is { } rights && roles.All(rights._roles.ContainsKey) ? rights : null;

    internal bool Holds(IReadOnlyCollection<string> roles, string resource, string action)
    {
        var right = resource + "." + action;
        return AccessRule.Decide(resource, action, right, roles.Select(r => _roles[r] with { Name = r }).ToList(), _holders[right]).Allowed;
    }

    internal IEnumerable<DefinitionGrantRecord> GrantsOf(string kind, string key) => _grants[(kind, key)];

    private sealed class Restore(RoleRights? before) : IDisposable
    {
        public void Dispose() => InUse.Value = before;
    }
}
