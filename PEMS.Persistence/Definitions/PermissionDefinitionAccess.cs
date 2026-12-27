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
    public async Task<bool> CanOpenAsync(string kind, IReadOnlyList<string> keys, string? permission, IReadOnlyCollection<string> roles,
        CancellationToken ct = default)
    {
        var byPermission = await CanOpenAsync(permission, roles, ct);
        // SCRUM-1387
        if (RoleRights.For(roles) is { } read) return DefinitionGrantRules.Decide(byPermission, roles, keys.SelectMany(key => read.GrantsOf(kind, key)));
        if (grants is null) return byPermission;
        var given = new List<DefinitionGrantRecord>();
        foreach (var key in keys) given.AddRange(await grants.ForAsync(kind, key, ct));
        return DefinitionGrantRules.Decide(byPermission, roles, given);
    }

    /// <inheritdoc/>
    public async Task<bool> CanOpenAsync((string Kind, string Key) own, (string Kind, string Key)? former, string? permission,
        IReadOnlyCollection<string> roles, CancellationToken ct = default)
        => await CanOpenAsync(own.Kind, own.Key, permission, roles, ct)
            // asked as already open, the grants of the former name can only close
            && (former is not { } before || await CanOpenAsync(before.Kind, before.Key, null, roles, ct));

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
