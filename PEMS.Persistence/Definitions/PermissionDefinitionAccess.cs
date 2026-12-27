using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;

namespace PEMS.Persistence.Definitions;

/// <summary>Stage 2 of the pipeline with the product's permission service: a definition names its permission as "Module.Action" (or several with | between
/// them: any one is enough); none named means no extra right is needed.</summary>
public sealed class PermissionDefinitionAccess(IPermissionService permissions, IDefinitionGrantStore? grants = null) : IDefinitionAccess
{
    /// <summary>SCRUM-591: the permission's answer, then the grants of the definition for the user's roles (a deny wins, an allow adds).</summary>
    public Task<bool> CanOpenAsync(string kind, string key, string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default)
        => CanOpenAsync(kind, [key], permission, roles, ct);

    /// <inheritdoc/>
    public Task<bool> CanOpenAsync(string kind, IReadOnlyList<string> keys, string? permission, IReadOnlyCollection<string> roles,
        CancellationToken ct = default)
        => CanOpenAsync(keys.Select(key => (kind, key)).ToList(), permission, roles, ct);

    /// <inheritdoc/>
    public async Task<bool> CanOpenAsync(IReadOnlyList<(string Kind, string Key)> names, string? permission, IReadOnlyCollection<string> roles,
        CancellationToken ct = default)
    {
        var byPermission = await CanOpenAsync(permission, roles, ct);
        // SCRUM-1387
        if (RoleRights.For(roles) is { } read)
            return DefinitionGrantRules.Decide(byPermission, roles, names.SelectMany(n => read.GrantsOf(n.Kind, n.Key)));
        if (grants is null) return byPermission;
        var given = new List<DefinitionGrantRecord>();
        foreach (var (kind, key) in names) given.AddRange(await grants.ForAsync(kind, key, ct));
        return DefinitionGrantRules.Decide(byPermission, roles, given);
    }

    public async Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(permission)) return true;
        // SCRUM-1069: "A.View|A.Review" opens for a user who holds any of the rights, as a menu rule does; a malformed part opens nothing
        if (permission.Contains('|'))
        {
            foreach (var one in permission.Split('|', StringSplitOptions.TrimEntries))
                if (one.Length > 0 && await CanOpenAsync(one, roles, ct)) return true;
            return false;
        }
        var dot = permission.LastIndexOf('.');
        if (dot <= 0 || dot == permission.Length - 1) return false;   // a malformed permission never opens the page
        var (resource, action) = (permission[..dot], permission[(dot + 1)..]);
        return RoleRights.For(roles)?.Holds(roles, resource, action) ?? await permissions.HasPermissionAsync(roles, resource, action);
    }
}
