using System.Reflection;

namespace PEMS.Web.Definitions;

// The entity layer of the definitions (SCRUM-437, SCRUM-342, the waves). A list, an option list, a create, an edit, a delete and an activate/deactivate toggle of a master-data entity are JSON only: the
// entity is registered once with the permissions and roles that guard it and the properties a definition may read and write, and the generic provider and handlers below do the rest. There are no
// per-entity handlers: what differs between entities is data (the catalog entry and the definition files), not code. A definition can only reach what the catalog registers, and the catalog's permissions
// and roles are checked by the code on every read and write (a definition cannot widen access).

/// <summary>A registered entity: its CLR type, who may read and write it, and the properties a definition may use.</summary>
public sealed record EntityRegistration(string Name, Type ClrType, string KeyProperty, string? ReadPermission, string? CreatePermission, string? EditPermission, string? DeletePermission,
    IReadOnlyCollection<string>? ReadRoles, IReadOnlyCollection<string>? WriteRoles, IReadOnlySet<string> Readable, IReadOnlySet<string> Writable, Action<object>? BeforeCreate, EntityRowScope? RowScope = null,
    IReadOnlyList<EntityReadGrant>? ReadGrants = null, IReadOnlyDictionary<string, EntityRowScope>? PurposeScopes = null);

/// <summary>
/// SCRUM-1171: a narrow read grant: a user who holds <paramref name="Permission"/> (and not the entity's own read) may read only <paramref name="Fields"/> (the key included), on every
/// read path (grid, counts, lookups, options, record loader, aggregate, filters), within the entity's row scope. Read only: it never opens a write.
/// </summary>
/// <remarks>SCRUM-1181: a grant held through a role names <paramref name="Roles"/> (matched like <see cref="EntityBuilder{T}.Roles"/>) instead of a permission.</remarks>
public sealed record EntityReadGrant(string? Permission, IReadOnlySet<string> Fields, IReadOnlyCollection<string>? Roles = null);

/// <summary>Fluent registration of one entity: <c>.Add&lt;Department&gt;("DepartmentId", e => e.Create("Module.Create").Roles(["Admin"]).Readable("Code","Name").Writable("Code","Name"))</c>.</summary>
public sealed class EntityBuilder<T> where T : class
{
    internal string? ReadPermission, CreatePermission, EditPermission, DeletePermission;
    internal IReadOnlyCollection<string>? ReadRoles, WriteRoles;
    internal readonly List<string> ReadableNames = [], WritableNames = [];
    internal Action<T>? Hook;
    internal EntityRowScope? Scope;
    internal readonly List<(string? Permission, string[]? Roles, string[] Fields)> Grants = [];
    internal readonly Dictionary<string, EntityRowScope> Purposes = new(StringComparer.Ordinal);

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
    /// SCRUM-1171: a user with <paramref name="permission"/> reads only <paramref name="fields"/> (each one of <see cref="Readable"/>; the key is always added), for the option lists and labels another
    /// module shows today under its own permission. Additive: several grants per entity; the readers of the full permission are unchanged; no write is opened.
    /// </summary>
    public EntityBuilder<T> ReadFields(string permission, params string[] fields) { Grants.Add((permission, null, fields)); return this; }
    /// <summary>SCRUM-1181: the same narrow read for a user in one of <paramref name="roles"/> (for the lists that today check a role, not a permission).</summary>
    public EntityBuilder<T> ReadFieldsForRoles(string[] roles, params string[] fields) { Grants.Add((null, roles, fields)); return this; }
    /// <summary>A technical step for a row before it is saved (a normalized name the framework needs); not a business rule.</summary>
    public EntityBuilder<T> BeforeCreate(Action<T> hook) { Hook = hook; return this; }
    /// <summary>
    /// SCRUM-1154: the rows belong to a user. A user reads and writes only the rows whose <paramref name="property"/> holds the user's id (ApplicationUser.Id), unless the user holds
    /// <paramref name="bypassPermission"/>; a new row gets the user's id. <paramref name="sharedWhenEmpty"/>: a row without an owner (null) is shared, everyone reads it, and only the bypass writes it.
    /// </summary>
    public EntityBuilder<T> Owner(string property, string? bypassPermission = null, bool sharedWhenEmpty = false)
        => Rows(s => { s.Owner(property, stamp: true, sharedWhenEmpty: sharedWhenEmpty); if (bypassPermission is not null) s.Bypass(bypassPermission); });
    /// <summary>
    /// SCRUM-1154: a row scope of several rules, ORed: <c>e.Rows(s =&gt; s.Owner("OwnerEmployeeId", EntityUserKey.EmployeeId).Owner("AssignedByApplicationUserId", stamp: true)
    /// .Bypass("Tasks.ViewAll", "Tasks.Admin"))</c>. One scope per entity.
    /// </summary>
    public EntityBuilder<T> Rows(Action<EntityRowScopeBuilder> configure) => Rows(EntityRowScopeBuilder.Build(configure));
    public EntityBuilder<T> Rows(EntityRowScope scope) { Scope = scope; return this; }
    /// <summary>
    /// SCRUM-1184: a named row scope for one purpose: a write gate of some actions (<c>"rows": "edit"</c> in an entity.update, entity.toggle or entity.delete) or a narrower read of some data
    /// sources (<c>"rows": "detail"</c> in an entity grid, entity-options, entity-aggregate or the record a form loads). It is applied IN ADDITION to the entity's own row scope and the action's or
    /// read's permission (a row must pass both), with its own bypass, from the same rule kinds; a definition without <c>rows</c> is unchanged. Example (a task's edit gate):
    /// <c>e.RowsFor("edit", s =&gt; s.Owner("OwnerEmployeeId", EntityUserKey.EmployeeId).Member&lt;ExampleSpaceMember&gt;("ExampleSpaceId", "ExampleSpaceId", "EmployeeId", where: lead))</c>.
    /// </summary>
    public EntityBuilder<T> RowsFor(string purpose, Action<EntityRowScopeBuilder> configure)
    {
        if (!Purposes.TryAdd(purpose, EntityRowScopeBuilder.Build(configure))) throw new InvalidOperationException($"{typeof(T).Name}: the row scope '{purpose}' is named twice.");
        return this;
    }
}

public sealed class EntityCatalog
{
    private readonly Dictionary<string, EntityRegistration> _entities = new(StringComparer.Ordinal);

    public EntityCatalog Add<T>(string keyProperty, Action<EntityBuilder<T>> configure) where T : class
    {
        var b = new EntityBuilder<T>();
        configure(b);
        var props = typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var name in b.ReadableNames.Concat(b.WritableNames).Append(keyProperty))
            if (!props.Contains(name)) throw new InvalidOperationException($"{typeof(T).Name} has no property '{name}'.");
        if (b.Scope is not null && b.Scope.Check(typeof(T)) is { } wrong) throw new InvalidOperationException($"{typeof(T).Name}: {wrong}");
        var readable = b.ReadableNames.Append(keyProperty).ToHashSet(StringComparer.Ordinal);
        foreach (var (permission, grantRoles, fields) in b.Grants)   // SCRUM-1171: a grant names a permission (SCRUM-1181: or roles) and readable fields only
        {
            var holder = permission is null ? grantRoles is { Length: > 0 } r && r.All(x => !string.IsNullOrWhiteSpace(x)) : !string.IsNullOrWhiteSpace(permission);
            if (!holder || fields.Length == 0) throw new InvalidOperationException($"{typeof(T).Name}: a read grant needs a permission or roles and at least one field.");
            foreach (var f in fields)
                if (!readable.Contains(f)) throw new InvalidOperationException($"{typeof(T).Name}: the read grant of {permission ?? string.Join(",", grantRoles!)} names '{f}', which is not readable.");
        }
        var grants = b.Grants.Select(g => new EntityReadGrant(g.Permission, g.Fields.Append(keyProperty).ToHashSet(StringComparer.Ordinal), g.Roles)).ToList();
        var entityName = typeof(T).Name.Split('`')[0];
        // SCRUM-1182: with a row scope the read roles are a bypass of the scope ("read role OR a row rule"), see EntityAccess.CanReadAsync
        var rowScope = b.Scope is not null && b.ReadRoles is { Count: > 0 } readRoles ? b.Scope with { BypassRoles = b.Scope.BypassRoles.Concat(readRoles).Distinct(StringComparer.OrdinalIgnoreCase).ToList() } : b.Scope;
        foreach (var (purpose, purposeScope) in b.Purposes)   // SCRUM-1184: a named scope is a name and a scope like the entity's own
        {
            if (!EntityRows.PurposeName.IsMatch(purpose)) throw new InvalidOperationException($"{typeof(T).Name}: '{purpose}' is not a row scope name (letters, digits, - and _, starting with a letter).");
            if (purposeScope.Check(typeof(T)) is { } wrongPurpose) throw new InvalidOperationException($"{typeof(T).Name} ({purpose}): {wrongPurpose}");
        }
        var registration = new EntityRegistration(entityName, typeof(T), keyProperty, b.ReadPermission, b.CreatePermission, b.EditPermission, b.DeletePermission, b.ReadRoles, b.WriteRoles,
            readable, b.WritableNames.ToHashSet(StringComparer.Ordinal), b.Hook is null ? null : o => b.Hook((T)o), rowScope, grants, b.Purposes.Count == 0 ? null : b.Purposes);
        if (rowScope?.Check(registration, this) is { } wrongRule) throw new InvalidOperationException($"{typeof(T).Name}: {wrongRule}");
        foreach (var (purpose, purposeScope) in b.Purposes)
            if (purposeScope.Check(registration, this) is { } wrongPurposeRule) throw new InvalidOperationException($"{typeof(T).Name} ({purpose}): {wrongPurposeRule}");
        _entities[entityName] = registration;
        return this;
    }

    public EntityRegistration? Get(string? name) => name is not null && _entities.TryGetValue(name, out var e) ? e : null;
    public IReadOnlyCollection<string> Names => _entities.Keys;

    /// <summary>The entities of the product that definitions may use: one registration per entity; the definition files do the rest (see tools/definitions).</summary>
    public static EntityCatalog Default() => EntityCatalogDefaults.Build();

    internal static string Camel(string name) => char.ToLowerInvariant(name[0]) + name[1..];
}
