using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>The access check shared by every generic provider and handler: the catalog's permission and roles, never the definition's say-so.</summary>
internal static class EntityAccess
{
    /// <summary>Whether the user has one of these roles, in any case.</summary>
    public static bool InRole(IEnumerable<string> allowed, IReadOnlyCollection<string> roles)
        => allowed.Any(r => roles.Contains(r, StringComparer.OrdinalIgnoreCase));

    public static async Task<bool> CanReadAsync(IServiceProvider scope, EntityRegistration e, IReadOnlyCollection<string> roles, CancellationToken ct)
        => (e.ReadRoles is null || InRole(e.ReadRoles, roles)) && await scope.GetRequiredService<IDefinitionAccess>().CanOpenAsync(e.ReadPermission, roles, ct);

    public static async Task<bool> CanWriteAsync(IServiceProvider scope, EntityRegistration e, string? permission, IReadOnlyCollection<string> roles,
        CancellationToken ct)
        => (e.WriteRoles is null || InRole(e.WriteRoles, roles)) && await scope.GetRequiredService<IDefinitionAccess>().CanOpenAsync(permission, roles, ct);

    /// <summary>
    /// the properties this user may read: every readable one with the entity's read permission and roles (<see cref="EntityRegistration.Readable"/> itself),
    /// else the fields of the read grants whose permission (or one of whose roles) the user holds (the roles of the full read do not apply to a grant), else
    /// null (nothing).
    /// </summary>
    public static async Task<IReadOnlySet<string>?> ReadableAsync(IServiceProvider scope, EntityRegistration e, IReadOnlyCollection<string> roles,
        CancellationToken ct)
    {
        if (await CanReadAsync(scope, e, roles, ct)) return e.Readable;
        if (e.ReadGrants is not { Count: > 0 } grants) return null;
        var access = scope.GetRequiredService<IDefinitionAccess>();
        HashSet<string>? granted = null;
        foreach (var grant in grants)
            if (grant.Roles is { } grantRoles ? InRole(grantRoles, roles) : await access.CanOpenAsync(grant.Permission, roles, ct))
                (granted ??= new HashSet<string>(StringComparer.Ordinal)).UnionWith(grant.Fields);
        return granted;
    }

    /// <summary>Whether <paramref name="readable"/> covers every name a read uses; the full read covers all, as before (its names are checked when the
    /// definition loads).</summary>
    public static bool Covers(IReadOnlySet<string> readable, EntityRegistration e, IEnumerable<string> names) => ReferenceEquals(readable, e.Readable)
        || names.All(readable.Contains);
}
