using System.Reflection;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// The entity layer of the definitions. A list, an option list, a create, an edit, a delete and an activate/deactivate toggle of a master-data entity are JSON
// only: the entity is registered once with the permissions and roles that guard it and the properties a definition may read and write, and the generic provider
// and handlers below do the rest. There are no per-entity handlers: what differs between entities is data (the catalog entry and the definition files), not
// code. A definition can only reach what the catalog registers, and the catalog's permissions and roles are checked by the code on every read and write (a
// definition cannot widen access).

/// <summary>A registered entity: its CLR type, who may read and write it, and the properties a definition may use.</summary>
public sealed record EntityRegistration(string Name, Type ClrType, string KeyProperty, string? ReadPermission, string? CreatePermission, string? EditPermission,
    string? DeletePermission,
    IReadOnlyCollection<string>? ReadRoles, IReadOnlyCollection<string>? WriteRoles, IReadOnlySet<string> Readable, IReadOnlySet<string> Writable,
        Action<object>? BeforeCreate,
    IReadOnlyList<EntityReadGrant>? ReadGrants = null);

/// <summary>
/// a narrow read grant: a user who holds <paramref name="Permission"/> (and not the entity's own read) may read only <paramref name="Fields"/> (the key
/// included), on every read path (grid, counts, lookups, options, record loader). Read only: it never opens a write.
/// </summary>
/// <remarks>a grant held through a role names <paramref name="Roles"/> (matched like <see cref="EntityBuilder{T}.Roles"/>) instead of a permission.</remarks>
public sealed record EntityReadGrant(string? Permission, IReadOnlySet<string> Fields, IReadOnlyCollection<string>? Roles = null);

/// <summary>Fluent registration of one entity: <c>.Add&lt;Department&gt;("DepartmentId", e =>
/// e.Create("Module.Create").Roles(["Admin"]).Readable("Code","Name").Writable("Code","Name"))</c>.</summary>
public sealed class EntityBuilder<T> where T : class
{
    internal string? ReadPermission, CreatePermission, EditPermission, DeletePermission;
    internal IReadOnlyCollection<string>? ReadRoles, WriteRoles;
    internal readonly List<string> ReadableNames = [], WritableNames = [];
    internal Action<T>? Hook;
    internal readonly List<(string? Permission, string[]? Roles, string[] Fields)> Grants = [];

    /// <summary>"Module.Action" needed to read; null = any signed-in user.</summary>
    public EntityBuilder<T> Read(string? permission) { ReadPermission = permission; return this; }
    public EntityBuilder<T> Create(string? permission) { CreatePermission = permission; return this; }
    public EntityBuilder<T> Edit(string? permission) { EditPermission = permission; return this; }
    public EntityBuilder<T> Delete(string? permission) { DeletePermission = permission; return this; }
    /// <summary>Roles that may read (all), and roles that may write (create, edit, delete); null = no role restriction beyond the permission.</summary>
    public EntityBuilder<T> Roles(string[]? read, string[]? write) { ReadRoles = read; WriteRoles = write; return this; }
    public EntityBuilder<T> Readable(params string[] names) { ReadableNames.AddRange(names); return this; }
    public EntityBuilder<T> Writable(params string[] names) { WritableNames.AddRange(names); return this; }
    /// <summary>
    /// a user with <paramref name="permission"/> reads only <paramref name="fields"/> (each one of <see cref="Readable"/>; the key is always added), for the
    /// option lists and labels another module shows today under its own permission. Additive: several grants per entity; the readers of the full permission are
    /// unchanged; no write is opened.
    /// </summary>
    public EntityBuilder<T> ReadFields(string permission, params string[] fields) { Grants.Add((permission, null, fields)); return this; }
    /// <summary>The same narrow read for a user in one of <paramref name="roles"/> (for the lists that today check a role, not a permission).</summary>
    public EntityBuilder<T> ReadFieldsForRoles(string[] roles, params string[] fields) { Grants.Add((null, roles, fields)); return this; }
    /// <summary>A technical step for a row before it is saved (a normalized name the framework needs); not a business rule.</summary>
    public EntityBuilder<T> BeforeCreate(Action<T> hook) { Hook = hook; return this; }
}

public sealed class EntityCatalog
{
    private readonly Dictionary<string, EntityRegistration> _entities = new(StringComparer.Ordinal);

    public EntityCatalog Add<T>(string keyProperty, Action<EntityBuilder<T>> configure) where T : class
    {
        var b = new EntityBuilder<T>();
        configure(b);
        var props = typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => !p.IsSecret()).Select(p => p.Name)
            .ToHashSet(StringComparer.Ordinal);
        foreach (var name in b.ReadableNames.Concat(b.WritableNames).Append(keyProperty))
            if (!props.Contains(name)) throw new InvalidOperationException($"{typeof(T).Name} has no property '{name}', or it is a secret.");
        var readable = b.ReadableNames.Append(keyProperty).ToHashSet(StringComparer.Ordinal);
        foreach (var (permission, grantRoles, fields) in b.Grants)   // a grant names a permission (or roles) and readable fields only
        {
            var holder = permission is null ? grantRoles is { Length: > 0 } r && r.All(x => !string.IsNullOrWhiteSpace(x))
                : !string.IsNullOrWhiteSpace(permission);
            if (!holder || fields.Length == 0)
                throw new InvalidOperationException($"{typeof(T).Name}: a read grant needs a permission or roles and at least one field.");
            foreach (var f in fields)
                if (!readable.Contains(f))
                    throw new InvalidOperationException($"{typeof(T).Name}: the read grant of {permission ?? string.Join(",", grantRoles!)} names '{f}', which "
                        + "is not readable.");
        }
        var grants = b.Grants.Select(g => new EntityReadGrant(g.Permission, g.Fields.Append(keyProperty).ToHashSet(StringComparer.Ordinal), g.Roles)).ToList();
        var entityName = typeof(T).Name.Split('`')[0];
        var registration = new EntityRegistration(entityName, typeof(T), keyProperty, b.ReadPermission, b.CreatePermission, b.EditPermission,
            b.DeletePermission, b.ReadRoles, b.WriteRoles,
            readable, b.WritableNames.ToHashSet(StringComparer.Ordinal), b.Hook is null ? null : o => b.Hook((T)o), grants);
        _entities[entityName] = registration;
        return this;
    }

    public EntityRegistration? Get(string? name) => name is not null && _entities.TryGetValue(name, out var e) ? e : null;
    public IReadOnlyCollection<string> Names => _entities.Keys;

    /// <summary>The entities of the product that definitions may use: one registration per entity; the definition files do the rest (see
    /// tools/definitions).</summary>
    public static EntityCatalog Default() => EntityCatalogDefaults.Build();

    internal static string Camel(string name) => char.ToLowerInvariant(name[0]) + name[1..];
}
