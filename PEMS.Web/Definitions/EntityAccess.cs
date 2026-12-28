using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>The access check of every handler that writes a registered table: the catalog's permission and roles, never the definition's say-so.</summary>
internal static class EntityAccess
{
    public static async Task<bool> CanWriteAsync(IServiceProvider scope, EntityRegistration e, string? permission, IReadOnlyCollection<string> roles,
        CancellationToken ct)
        => (e.WriteRoles is null || e.WriteRoles.Any(r => roles.Contains(r, StringComparer.OrdinalIgnoreCase)))
            && await scope.GetRequiredService<IDefinitionAccess>().CanOpenAsync(permission, roles, ct);
}
