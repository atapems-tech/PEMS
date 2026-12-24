using System.Linq.Expressions;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using static PEMS.Web.Definitions.EntityExpressions;

namespace PEMS.Web.Definitions;

/// <summary>The access check shared by every generic provider and handler: the catalog's permission and roles, never the definition's say-so.</summary>
internal static class EntityAccess
{
    /// <summary>Whether the user has one of these roles, in any case.</summary>
    public static bool InRole(IEnumerable<string> allowed, IReadOnlyCollection<string> roles) => allowed.Any(r => roles.Contains(r, StringComparer.OrdinalIgnoreCase));

    /// <remarks>
    /// SCRUM-1182: with a row scope the read roles do not shut the other users out: they bypass the scope (the catalog adds them to its bypass roles), and the other users read the rows the
    /// scope's rules let through ("read role OR a row rule"). Without a row scope the read roles gate the entity exactly as before.
    /// </remarks>
    public static async Task<bool> CanReadAsync(IServiceProvider scope, EntityRegistration e, IReadOnlyCollection<string> roles, CancellationToken ct)
        => (e.ReadRoles is null || e.RowScope is not null || InRole(e.ReadRoles, roles)) && await scope.GetRequiredService<IDefinitionAccess>().CanOpenAsync(e.ReadPermission, roles, ct);

    public static async Task<bool> CanWriteAsync(IServiceProvider scope, EntityRegistration e, string? permission, IReadOnlyCollection<string> roles, CancellationToken ct)
        => (e.WriteRoles is null || InRole(e.WriteRoles, roles)) && await scope.GetRequiredService<IDefinitionAccess>().CanOpenAsync(permission, roles, ct);

    /// <summary>
    /// SCRUM-1171: the properties this user may read: every readable one with the entity's read permission and roles (<see cref="EntityRegistration.Readable"/> itself), else the fields of the read
    /// grants whose permission (SCRUM-1181: or one of whose roles) the user holds (the roles of the full read do not apply to a grant), else null (nothing).
    /// </summary>
    public static async Task<IReadOnlySet<string>?> ReadableAsync(IServiceProvider scope, EntityRegistration e, IReadOnlyCollection<string> roles, CancellationToken ct)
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

    /// <summary>
    /// SCRUM-1350: <c>"permission": "Module.Action"</c> in the parameters of an entity grid or aggregate (the twin of <c>permission</c> of entity.read and of the record sources): who holds it reads
    /// the columns this one source names, whatever the entity's own readers are; the row scope of the entity still holds. It opens the source only: what follows a reference (a where path, a
    /// sort through a reference, a lookup) keeps asking the rights of the related entity, as under a read grant. A pipeline does not hand its permission to an entity source, so nothing opens
    /// that the source does not say itself.
    /// </summary>
    public static async Task<IReadOnlySet<string>?> ReadableAsync(IServiceProvider scope, EntityRegistration e, IReadOnlyDictionary<string, string?> parameters, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        var readable = await ReadableAsync(scope, e, roles, ct);
        if (ReferenceEquals(readable, e.Readable) || parameters.GetValueOrDefault(RecordAccess.Permission) is not { Length: > 0 } named) return readable;
        return await scope.GetRequiredService<IDefinitionAccess>().CanOpenAsync(named, roles, ct) ? e.Readable.ToHashSet(StringComparer.Ordinal) : readable;
    }

    /// <summary>SCRUM-1171: whether <paramref name="readable"/> covers every name a read uses; the full read covers all, as before (its names are checked when the definition loads).</summary>
    public static bool Covers(IReadOnlySet<string> readable, EntityRegistration e, IEnumerable<string> names) => ReferenceEquals(readable, e.Readable) || names.All(readable.Contains);
}

/// <summary>
/// SCRUM-1194: reads the values a fixed where names through another entity (<see cref="EntityFilters.IsLookup"/>): the <c>property</c> of the row of <c>entity</c> whose key is <c>key</c>, with
/// that entity's own read right (or a read grant that covers the key and the property) and its row scope. No right, no row or an empty value gives none, and the where then reads no row.
/// </summary>
internal static class EntityLookups
{
    public static Task<JsonObject?> ResolveAsync(JsonObject where, IServiceProvider services, IReadOnlyCollection<string> roles, string? userName, EntityCatalog catalog, CancellationToken ct)
        => EntityFilters.ResolveLookupsAsync(where, (entityName, key, property) => ReadAsync(services, roles, userName, catalog, entityName, key, property, ct));

    /// <summary>
    /// SCRUM-1301: the rights part of <see cref="ResolveAsync"/>, no row read: false when the reader may not read a lookup of the where (<see cref="MayReadAsync"/>, the check the read makes). A lookup
    /// that is not set up (an unknown entity or property) is refused by the read for that reason, not here.
    /// </summary>
    public static async Task<bool> MayResolveAsync(JsonObject where, IServiceProvider services, IReadOnlyCollection<string> roles, EntityCatalog catalog, CancellationToken ct)
    {
        var may = true;
        await EntityFilters.ResolveLookupsAsync(where, async (entityName, _, property) =>
        {
            if (may && catalog.Get(entityName) is { } entity && entity.Readable.Contains(property)) may = await MayReadAsync(services, roles, entity, property, ct);
            return null;
        });
        return may;
    }

    /// <summary>Whether the reader may read the property of a lookup's entity: its full read, or a read grant that covers the key and the property.</summary>
    private static async Task<bool> MayReadAsync(IServiceProvider services, IReadOnlyCollection<string> roles, EntityRegistration entity, string property, CancellationToken ct)
        => await EntityAccess.ReadableAsync(services, entity, roles, ct) is { } readable && EntityAccess.Covers(readable, entity, [entity.KeyProperty, property]);

    private static async Task<string?> ReadAsync(IServiceProvider services, IReadOnlyCollection<string> roles, string? userName, EntityCatalog catalog, string entityName, string key, string property, CancellationToken ct)
    {
        var entity = catalog.Get(entityName);
        if (entity is null || !entity.Readable.Contains(property)) return null;
        if (!await MayReadAsync(services, roles, entity, property, ct)) return null;
        var id = EntityJson.Convert(entity.ClrType.GetProperty(entity.KeyProperty)!.PropertyType, key);
        if (id is null or EntityJson.NotConvertible) return null;
        var db = services.GetRequiredService<PEMSDbContext>();
        var visible = await EntityRows.VisibleAsync(services, db, entity, roles, userName, ct, catalog: catalog);
        var value = await Call<Task<object?>>(typeof(EntityLookups), nameof(Read), [entity.ClrType], db, entity.KeyProperty, id, property, visible, ct);
        return value is null || value is string { Length: 0 } ? null : EntityJson.Show(value);
    }

    private static Task<object?> Read<T>(PEMSDbContext db, string keyProperty, object id, string property, LambdaExpression? visible, CancellationToken ct) where T : class
        => EntityRows.Of<T>(db, visible).Where(EntityJson.KeyEquals<T>(keyProperty, id)).Select(Value<T>(property)).FirstOrDefaultAsync(ct);
}
