using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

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
    public EntityBuilder<T> Rows(Action<EntityRowScopeBuilder> configure) { var s = new EntityRowScopeBuilder(); configure(s); Scope = s.Build(); return this; }
    public EntityBuilder<T> Rows(EntityRowScope scope) { Scope = scope; return this; }
    /// <summary>
    /// SCRUM-1184: a named row scope for one purpose: a write gate of some actions (<c>"rows": "edit"</c> in an entity.update, entity.toggle or entity.delete) or a narrower read of some data
    /// sources (<c>"rows": "detail"</c> in an entity grid, entity-options, entity-aggregate or the record a form loads). It is applied IN ADDITION to the entity's own row scope and the action's or
    /// read's permission (a row must pass both), with its own bypass, from the same rule kinds; a definition without <c>rows</c> is unchanged. Example (a task's edit gate):
    /// <c>e.RowsFor("edit", s =&gt; s.Owner("OwnerEmployeeId", EntityUserKey.EmployeeId).Member&lt;ExampleSpaceMember&gt;("ExampleSpaceId", "ExampleSpaceId", "EmployeeId", where: lead))</c>.
    /// </summary>
    public EntityBuilder<T> RowsFor(string purpose, Action<EntityRowScopeBuilder> configure)
    {
        var s = new EntityRowScopeBuilder();
        configure(s);
        if (!Purposes.TryAdd(purpose, s.Build())) throw new InvalidOperationException($"{typeof(T).Name}: the row scope '{purpose}' is named twice.");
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
            readable, b.WritableNames.ToHashSet(StringComparer.Ordinal), b.Hook is null ? null : o => b.Hook((T)o), rowScope, grants, b.Purposes.Count == 0 ? null : new Dictionary<string, EntityRowScope>(b.Purposes, StringComparer.Ordinal));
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

/// <summary>The access check shared by every generic provider and handler: the catalog's permission and roles, never the definition's say-so.</summary>
internal static class EntityAccess
{
    /// <remarks>
    /// SCRUM-1182: with a row scope the read roles do not shut the other users out: they bypass the scope (the catalog adds them to its bypass roles), and the other users read the rows the
    /// scope's rules let through ("read role OR a row rule"). Without a row scope the read roles gate the entity exactly as before.
    /// </remarks>
    public static async Task<bool> CanReadAsync(IServiceProvider scope, EntityRegistration e, IReadOnlyCollection<string> roles, CancellationToken ct)
        => (e.ReadRoles is null || e.RowScope is not null || e.ReadRoles.Any(r => roles.Contains(r, StringComparer.OrdinalIgnoreCase))) && await scope.GetRequiredService<IDefinitionAccess>().CanOpenAsync(e.ReadPermission, roles, ct);

    public static async Task<bool> CanWriteAsync(IServiceProvider scope, EntityRegistration e, string? permission, IReadOnlyCollection<string> roles, CancellationToken ct)
        => (e.WriteRoles is null || e.WriteRoles.Any(r => roles.Contains(r, StringComparer.OrdinalIgnoreCase))) && await scope.GetRequiredService<IDefinitionAccess>().CanOpenAsync(permission, roles, ct);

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
            if (grant.Roles is { } grantRoles ? grantRoles.Any(r => roles.Contains(r, StringComparer.OrdinalIgnoreCase)) : await access.CanOpenAsync(grant.Permission, roles, ct))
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

// SCRUM-1154 (Robust DEC B4, OWASP ASVS V4: access control on the server on every path): the rows of a registered entity a user may see, in the shape of RecordRowAccess (SCRUM-1005) for the
// entity layer. A registration may name ONE row scope (rules ORed, bypass permissions); the engine applies it at one query root (EntityRows.Of) that the grid, its counts and lookups, the options, the record loader, the aggregate
// and the writes by id all read from, so no data source or action can go around it. A row the user may not see is "not found", never "forbidden". Without a scope nothing changes.

/// <summary>SCRUM-1154: which id of the signed-in user a rule compares: the ApplicationUser id or the Employee id linked to the user.</summary>
public enum EntityUserKey { UserId, EmployeeId }

/// <summary>SCRUM-1154: the signed-in user as the row rules see it; both ids null for no user or an unknown one.</summary>
public sealed record EntityUser(int? UserId, int? EmployeeId)
{
    public static readonly EntityUser None = new(null, null);

    public int? Of(EntityUserKey key) => key == EntityUserKey.EmployeeId ? EmployeeId : UserId;

    public static async Task<EntityUser> OfAsync(PEMSDbContext db, string? userName, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(userName)) return None;
        var user = await db.Users.AsNoTracking().Where(u => u.UserName == userName).Select(u => new { u.Id, u.EmployeeId }).FirstOrDefaultAsync(ct);
        return user is null ? None : new EntityUser(user.Id, user.EmployeeId);
    }
}

/// <summary>
/// SCRUM-1154: what a rule knows when it builds its condition: the database, the user, and whether the rows are for a write (a shared row is read only). SCRUM-1182: the user's roles and the
/// services (for a permission condition) and the entity (for a field-value condition).
/// </summary>
public sealed record EntityRowContext(PEMSDbContext Db, EntityUser User, bool ForWrite)
{
    public IReadOnlyCollection<string> Roles { get; init; } = [];
    public IServiceProvider? Services { get; init; }
    public EntityRegistration? Entity { get; init; }
    /// <summary>SCRUM-1186: the catalog the entity is registered in, for a path in a field-value condition (the product's when null).</summary>
    public EntityCatalog? Catalog { get; init; }
}

/// <summary>
/// SCRUM-1154: one rule of a row scope: the rows it lets the user see. The rules of a scope are ORed. A new kind of rule (a membership through a related table, the user's department or
/// disciplines) is one more subclass; the engine applies it at the same query root.
/// </summary>
public abstract record EntityRowRule
{
    /// <summary>The condition over <paramref name="x"/>, or null when the rule lets this user see no row (fail closed).</summary>
    public abstract Task<Expression?> ConditionAsync(ParameterExpression x, EntityRowContext context, CancellationToken ct);

    /// <summary>Why the rule does not fit the entity type, or null when it does (checked when the catalog is built).</summary>
    public virtual string? Check(Type type) => null;

    /// <summary>
    /// SCRUM-1182: why the rule does not fit the registration (a field-value condition on a field that is not readable), or null; checked when the catalog is built. SCRUM-1186:
    /// <paramref name="catalog"/> is the catalog being built (the entities registered so far), for a path.
    /// </summary>
    public virtual string? Check(EntityRegistration entity, EntityCatalog? catalog = null) => null;
}

/// <summary>
/// SCRUM-1154: the rows whose <paramref name="Property"/> holds the user's id (<paramref name="Key"/>: the user id or the employee id). <paramref name="Stamp"/>: a new row gets that id, and only
/// the bypass changes it. <paramref name="SharedWhenEmpty"/>: a row without a value is read by everyone and written only with the bypass.
/// </summary>
public sealed record EntityOwnerRule(string Property, EntityUserKey Key = EntityUserKey.UserId, bool Stamp = false, bool SharedWhenEmpty = false) : EntityRowRule
{
    public override Task<Expression?> ConditionAsync(ParameterExpression x, EntityRowContext context, CancellationToken ct)
    {
        var pi = x.Type.GetProperty(Property)!;
        Expression member = Expression.Property(x, pi);
        Expression? own = context.User.Of(Key) is int id ? Expression.Equal(member, Expression.Constant(id, pi.PropertyType)) : null;
        Expression? shared = SharedWhenEmpty && !context.ForWrite ? Expression.Equal(member, Expression.Constant(null, pi.PropertyType)) : null;
        return Task.FromResult<Expression?>(own is null ? shared : shared is null ? own : Expression.OrElse(own, shared));
    }

    public override string? Check(Type type)
    {
        var pi = type.GetProperty(Property);
        if (pi is null) return $"no property '{Property}' for the row scope.";
        if ((Nullable.GetUnderlyingType(pi.PropertyType) ?? pi.PropertyType) != typeof(int)) return $"'{Property}' is not a user or employee id (int).";
        return SharedWhenEmpty && Nullable.GetUnderlyingType(pi.PropertyType) is null ? $"'{Property}' cannot be empty, so no row is shared." : null;
    }
}

/// <summary>
/// SCRUM-1176: a membership through a related table: the rows whose <paramref name="Property"/> is one of the <paramref name="MemberProperty"/> values of the <paramref name="Member"/> rows whose
/// <paramref name="MemberUser"/> holds the user's id (<paramref name="Key"/>), counting only the member rows whose properties hold one of the values of <paramref name="MemberWhere"/> (an active
/// membership, a role). Over <see cref="PEMS.Domain.Entities.Employee"/> by EmployeeId it matches an attribute of the user (DepartmentId, DisciplineId): see <see cref="EntityRowScopeBuilder.Attribute"/>.
/// No user or no member row: no row (fail closed). <paramref name="SharedWhenEmpty"/>: a row without a value is read by everyone and written only with the bypass. Like every rule it returns a
/// plain condition, so it composes with the other rules of a scope.
/// SCRUM-1186: <paramref name="UserAttribute"/> compares <paramref name="MemberUser"/> with that property of the user's employee instead of the user's id (a space owned by my department:
/// <c>ExampleSpace.OwnerDepartmentId</c> = my <c>Employee.DepartmentId</c>); <paramref name="ActiveEmployee"/>: no row unless the user's employee exists and is active.
/// </summary>
public sealed record EntityMemberRule(string Property, Type Member, string MemberProperty, string MemberUser, EntityUserKey Key = EntityUserKey.EmployeeId,
    IReadOnlyDictionary<string, object[]>? MemberWhere = null, bool SharedWhenEmpty = false, string? UserAttribute = null, bool ActiveEmployee = false) : EntityRowRule
{
    public override async Task<Expression?> ConditionAsync(ParameterExpression x, EntityRowContext context, CancellationToken ct)
    {
        Expression? member = null;
        if (await UserValueAsync(context, ct) is { } id)
        {
            var values = typeof(EntityMemberRule).GetMethod(nameof(ValuesAsync), BindingFlags.NonPublic | BindingFlags.Instance)!.MakeGenericMethod(Member, Member.GetProperty(MemberProperty)!.PropertyType);
            member = EntityRows.In(x, Property, await (Task<List<object>>)values.Invoke(this, [context.Db, id, ct])!);
        }
        var pi = x.Type.GetProperty(Property)!;
        Expression? shared = SharedWhenEmpty && !context.ForWrite ? Expression.Equal(Expression.Property(x, pi), Expression.Constant(null, pi.PropertyType)) : null;
        return member is null ? shared : shared is null ? member : Expression.OrElse(member, shared);
    }

    /// <summary>
    /// The value <see cref="MemberUser"/> is compared with: the user's id (<see cref="Key"/>); SCRUM-1186: with <see cref="UserAttribute"/> that property of the user's employee, and with
    /// <see cref="ActiveEmployee"/> only while the employee is active. Null: no row.
    /// </summary>
    private async Task<object?> UserValueAsync(EntityRowContext context, CancellationToken ct)
    {
        if (UserAttribute is null && !ActiveEmployee) return context.User.Of(Key);
        if (context.User.EmployeeId is not int employeeId) return null;
        var active = ActiveEmployee;
        var employees = context.Db.Set<PEMS.Domain.Entities.Employee>().AsNoTracking().Where(w => w.EmployeeId == employeeId && (!active || w.IsActive));
        if (UserAttribute is null) return await employees.AnyAsync(ct) ? context.User.Of(Key) : null;
        var e = Expression.Parameter(typeof(PEMS.Domain.Entities.Employee), "e");
        var value = Expression.Lambda<Func<PEMS.Domain.Entities.Employee, object?>>(Expression.Convert(Expression.Property(e, UserAttribute), typeof(object)), e);
        return (await employees.Select(value).Take(1).ToListAsync(ct)).FirstOrDefault();
    }

    /// <summary>The distinct member values of the user (one small query; the rows are then matched with <see cref="EntityRows.In"/>).</summary>
    private async Task<List<object>> ValuesAsync<TMember, TValue>(PEMSDbContext db, object id, CancellationToken ct) where TMember : class
    {
        var m = Expression.Parameter(typeof(TMember), "m");
        var user = typeof(TMember).GetProperty(MemberUser)!;
        Expression body = Expression.Equal(Expression.Property(m, user), Expression.Constant(id, user.PropertyType));
        foreach (var (name, allowed) in MemberWhere ?? new Dictionary<string, object[]>())
            body = Expression.AndAlso(body, EntityRows.In(m, name, allowed) ?? Expression.Constant(false));
        var value = Expression.Lambda<Func<TMember, TValue>>(Expression.Property(m, MemberProperty), m);
        var rows = await db.Set<TMember>().AsNoTracking().Where(Expression.Lambda<Func<TMember, bool>>(body, m)).Select(value).Distinct().ToListAsync(ct);
        return rows.Where(v => v is not null).Select(v => (object)v!).ToList();
    }

    public override string? Check(Type type)
    {
        static Type Plain(Type t) => Nullable.GetUnderlyingType(t) ?? t;
        var pi = type.GetProperty(Property);
        if (pi is null) return $"no property '{Property}' for the row scope.";
        var value = Member.GetProperty(MemberProperty);
        var user = Member.GetProperty(MemberUser);
        if (value is null || user is null) return $"{Member.Name} has no property '{MemberProperty}' or '{MemberUser}'.";
        if (UserAttribute is not null)   // SCRUM-1186: an attribute of the user's employee, of the member user's type
        {
            var attribute = typeof(PEMS.Domain.Entities.Employee).GetProperty(UserAttribute);
            if (attribute is null) return $"the employee has no property '{UserAttribute}'.";
            if (Plain(attribute.PropertyType) != Plain(user.PropertyType)) return $"'Employee.{UserAttribute}' and '{Member.Name}.{MemberUser}' are not of the same type.";
        }
        else if (Plain(user.PropertyType) != typeof(int)) return $"'{Member.Name}.{MemberUser}' is not a user or employee id (int).";
        if (Plain(value.PropertyType) != Plain(pi.PropertyType)) return $"'{Member.Name}.{MemberProperty}' and '{Property}' are not of the same type.";
        foreach (var (name, allowed) in MemberWhere ?? new Dictionary<string, object[]>())
            if (Member.GetProperty(name) is null || allowed.Length == 0) return $"the member condition '{name}' needs a property of {Member.Name} and at least one value.";
        return SharedWhenEmpty && pi.PropertyType.IsValueType && Nullable.GetUnderlyingType(pi.PropertyType) is null ? $"'{Property}' cannot be empty, so no row is shared." : null;
    }
}

/// <summary>
/// SCRUM-1182: an AND group: the rows that every one of <paramref name="Rules"/> lets through. A part that lets no row through (null) makes the group let none through (fail closed).
/// </summary>
public sealed record EntityAllRule(IReadOnlyList<EntityRowRule> Rules) : EntityRowRule
{
    public override async Task<Expression?> ConditionAsync(ParameterExpression x, EntityRowContext context, CancellationToken ct)
    {
        Expression? body = null;
        foreach (var rule in Rules)
        {
            if (await rule.ConditionAsync(x, context, ct) is not { } part) return null;
            body = body is null ? part : Expression.AndAlso(body, part);
        }
        return body;
    }

    public override string? Check(Type type) => Rules.Count == 0 ? "an AND group needs at least one rule." : Rules.Select(r => r.Check(type)).FirstOrDefault(m => m is not null);
    public override string? Check(EntityRegistration entity, EntityCatalog? catalog = null) => Rules.Select(r => r.Check(entity, catalog)).FirstOrDefault(m => m is not null);
}

/// <summary>SCRUM-1182: an OR group, for a choice inside an AND group: the rows that one of <paramref name="Rules"/> lets through; none when none does.</summary>
public sealed record EntityAnyRule(IReadOnlyList<EntityRowRule> Rules) : EntityRowRule
{
    public override async Task<Expression?> ConditionAsync(ParameterExpression x, EntityRowContext context, CancellationToken ct)
    {
        Expression? body = null;
        foreach (var rule in Rules)
            if (await rule.ConditionAsync(x, context, ct) is { } part) body = body is null ? part : Expression.OrElse(body, part);
        return body;
    }

    public override string? Check(Type type) => Rules.Count == 0 ? "an OR group needs at least one rule." : Rules.Select(r => r.Check(type)).FirstOrDefault(m => m is not null);
    public override string? Check(EntityRegistration entity, EntityCatalog? catalog = null) => Rules.Select(r => r.Check(entity, catalog)).FirstOrDefault(m => m is not null);
}

/// <summary>
/// SCRUM-1182: a field-value condition in the fixed <c>where</c> grammar of the entity layer (<see cref="EntityFilters"/>): <c>{ "Status": { "notIn": ["Draft"] }, "ConfidentialityLevel": { "in":
/// ["Public", "Internal"] } }</c>; a plain value is <c>eq</c>. Over the entity's readable properties only; no related-rows test and no user value (an owner or membership rule is the
/// user's part). SCRUM-1186: a field of a parent row through a reference path, in the grammar of SCRUM-1177 (<c>"ExampleSpace.IsActive": true</c>), where the parent is registered before this
/// entity and its key is readable here. Checked when the catalog is built.
/// </summary>
public sealed record EntityWhereRule(JsonObject Where) : EntityRowRule
{
    /// <summary>The where with every plain value as <c>eq</c> (a computed comparison <c>"$expr"</c> as it is), the form <see cref="EntityFilters.FromWhere"/> turns into filters.</summary>
    private JsonObject Operators()
    {
        var where = new JsonObject();
        foreach (var (name, node) in Where) where[name] = node is JsonObject || name == EntityFilters.ComputedKey ? node!.DeepClone() : new JsonObject { ["eq"] = node?.DeepClone() };   // "$expr" stays a computed comparison
        return where;
    }

    public override Task<Expression?> ConditionAsync(ParameterExpression x, EntityRowContext context, CancellationToken ct)
    {
        if (context.Entity is not { } entity) return Task.FromResult<Expression?>(null);
        var predicate = (LambdaExpression?)typeof(EntityFilters).GetMethod(nameof(EntityFilters.Predicate))!.MakeGenericMethod(x.Type)
            .Invoke(null, [entity, EntityFilters.FromWhere(Operators()), context.Catalog, null]);   // SCRUM-1186: a path resolves in the entity's catalog
        return Task.FromResult<Expression?>(predicate is null ? Expression.Constant(true) : new EntityParameterSwap(predicate.Parameters[0], x).Visit(predicate.Body));
    }

    public override string? Check(Type type) => Where.Count == 0 ? "a field-value condition needs at least one field." : null;

    public override string? Check(EntityRegistration entity, EntityCatalog? catalog = null)
    {
        foreach (var (name, node) in Where)
        {
            if (node is JsonObject ops && ops.ContainsKey(EntityFilters.None)) return $"the field-value condition '{name}' tests related rows; a membership rule does that.";
            if (EntityFilters.IsUserValue(node) || node is JsonObject o && o.Any(op => EntityFilters.IsUserValue(op.Value))) return $"the field-value condition '{name}' names the user; an owner rule does that.";
            if (EntityFilters.HasParam(node)) return $"the field-value condition '{name}' names a page parameter; a row rule has none (SCRUM-1191).";
        }
        return EntityFilters.Validate(entity, Operators(), "/rows", catalog).Select(e => e.Message).FirstOrDefault();   // SCRUM-1186: a path against the entities registered so far
    }
}

/// <summary>SCRUM-1182: the rows whose <paramref name="Property"/> holds no value (a shared row), e.g. inside an AND group with a permission.</summary>
public sealed record EntityEmptyRule(string Property) : EntityRowRule
{
    public override Task<Expression?> ConditionAsync(ParameterExpression x, EntityRowContext context, CancellationToken ct)
    {
        var pi = x.Type.GetProperty(Property)!;
        return Task.FromResult<Expression?>(Expression.Equal(Expression.Property(x, pi), Expression.Constant(null, pi.PropertyType)));
    }

    public override string? Check(Type type)
    {
        var pi = type.GetProperty(Property);
        if (pi is null) return $"no property '{Property}' for the row scope.";
        return pi.PropertyType.IsValueType && Nullable.GetUnderlyingType(pi.PropertyType) is null ? $"'{Property}' cannot be empty." : null;
    }
}

/// <summary>
/// SCRUM-1182: every row for a user who holds <paramref name="Permission"/>, none for the others: a condition on the user, for an AND group (a shared row written only with the permission).
/// Unlike the bypass of the scope it lets through only what the rest of its group lets through.
/// </summary>
public sealed record EntityPermissionRule(string Permission) : EntityRowRule
{
    public override async Task<Expression?> ConditionAsync(ParameterExpression x, EntityRowContext context, CancellationToken ct)
        => context.Services?.GetService<IDefinitionAccess>() is { } access && await access.CanOpenAsync(Permission, context.Roles, ct) ? Expression.Constant(true) : null;

    public override string? Check(Type type) => string.IsNullOrWhiteSpace(Permission) || Permission.LastIndexOf('.') <= 0 ? $"'{Permission}' is not a permission (Module.Action)." : null;
}

/// <summary>
/// SCRUM-1188: a related-row scope: the rows whose <paramref name="Property"/> (a foreign key) points at a row of the registered entity <paramref name="Parent"/> that the user may see under that
/// entity's own row scope, with the same user, roles and read or write context (a tag or a referral of a letter is visible when the letter is). A parent without a row scope, or a user who holds
/// its bypass, sees every row of the parent, so the child rows follow the parent's read permission and roles alone. A user who may not read the parent at all, an unknown parent and a parent scope
/// that lets nothing through let nothing through (fail closed). The parent is registered before the child and its key has the foreign key's type (checked when the catalog is built).
/// </summary>
public sealed record EntityParentRule(string Property, string Parent) : EntityRowRule
{
    private static readonly Lazy<EntityCatalog> ProductCatalog = new(EntityCatalog.Default);

    public override async Task<Expression?> ConditionAsync(ParameterExpression x, EntityRowContext context, CancellationToken ct)
    {
        var parent = (context.Catalog ?? ProductCatalog.Value).Get(Parent);
        if (parent is null || context.Services is not { } services || !await EntityAccess.CanReadAsync(services, parent, context.Roles, ct)) return null;
        var visible = await EntityRows.VisibleAsync(services, context.Db, parent, context.Roles, context.User, context.ForWrite, context.Catalog, ct);
        var pi = x.Type.GetProperty(Property)!;
        Expression member = Expression.Property(x, pi);
        var nullable = Nullable.GetUnderlyingType(pi.PropertyType) is not null || !pi.PropertyType.IsValueType;
        if (visible is null) return nullable ? Expression.NotEqual(member, Expression.Constant(null, pi.PropertyType)) : Expression.Constant(true);
        // the parent keys as a subquery (IN (SELECT key FROM parent WHERE visible)), never a list in memory
        var key = parent.ClrType.GetProperty(parent.KeyProperty)!;
        var keys = (IQueryable)typeof(EntityParentRule).GetMethod(nameof(Keys), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(parent.ClrType, key.PropertyType)
            .Invoke(null, [context.Db, visible, key])!;
        Expression value = pi.PropertyType != key.PropertyType ? Expression.Property(member, "Value") : member;
        Expression contains = Expression.Call(typeof(Queryable), nameof(Queryable.Contains), [key.PropertyType], keys.Expression, value);
        return pi.PropertyType != key.PropertyType ? Expression.AndAlso(Expression.Property(member, "HasValue"), contains) : contains;
    }

    private static IQueryable<TKey> Keys<TParent, TKey>(PEMSDbContext db, LambdaExpression visible, PropertyInfo key) where TParent : class
    {
        var p = Expression.Parameter(typeof(TParent), "p");
        return EntityRows.Of<TParent>(db, visible).Select(Expression.Lambda<Func<TParent, TKey>>(Expression.Property(p, key), p));
    }

    public override string? Check(Type type)
    {
        var pi = type.GetProperty(Property);
        if (pi is null) return $"no property '{Property}' for the row scope.";
        return string.IsNullOrWhiteSpace(Parent) ? "a related-row scope names its parent entity." : null;
    }

    public override string? Check(EntityRegistration entity, EntityCatalog? catalog = null)
    {
        static Type Plain(Type t) => Nullable.GetUnderlyingType(t) ?? t;
        if (catalog?.Get(Parent) is not { } parent || parent.Name == entity.Name) return $"the parent entity '{Parent}' is not registered before {entity.Name}.";
        var key = parent.ClrType.GetProperty(parent.KeyProperty)!.PropertyType;
        var fk = entity.ClrType.GetProperty(Property)!.PropertyType;
        if (Plain(fk) != Plain(key) || key != Plain(key)) return $"'{Property}' and the key of {Parent} are not of the same type.";
        return null;
    }
}

/// <summary>SCRUM-1182: puts the parameter of a where predicate in place of another (the row of the scope).</summary>
internal sealed class EntityParameterSwap(ParameterExpression from, Expression to) : ExpressionVisitor
{
    protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : base.VisitParameter(node);
}

/// <summary>
/// SCRUM-1154: the rows of a registered entity a user may see and write: those that one of the <paramref name="Rules"/> lets through (ORed), or every row for a user who holds one of the
/// <paramref name="Bypass"/> permissions.
/// </summary>
public sealed record EntityRowScope(IReadOnlyList<EntityRowRule> Rules, IReadOnlyList<string> Bypass)
{
    /// <summary>SCRUM-1182: roles that each let the user see and write every row (an entity's read roles join them, see <see cref="EntityAccess.CanReadAsync"/>).</summary>
    public IReadOnlyList<string> BypassRoles { get; init; } = [];

    /// <summary>The owner rules that stamp a new row (top-level ones; a rule inside a group never stamps).</summary>
    public IEnumerable<EntityOwnerRule> Stamped => Rules.OfType<EntityOwnerRule>().Where(r => r.Stamp);

    public string? Check(Type type) => Rules.Count == 0 ? "a row scope needs at least one rule." : Rules.Select(r => r.Check(type)).FirstOrDefault(m => m is not null);

    /// <summary>SCRUM-1182: the checks that need the registration (the readable fields of a field-value condition).</summary>
    public string? Check(EntityRegistration entity, EntityCatalog? catalog = null) => Rules.Select(r => r.Check(entity, catalog)).FirstOrDefault(m => m is not null);
}

/// <summary>SCRUM-1154: builds a row scope: rules (ORed) and the bypass permissions.</summary>
public sealed class EntityRowScopeBuilder
{
    private readonly List<EntityRowRule> _rules = [];
    private readonly List<string> _bypass = [];
    private readonly List<string> _bypassRoles = [];

    public EntityRowScopeBuilder Owner(string property, EntityUserKey key = EntityUserKey.UserId, bool stamp = false, bool sharedWhenEmpty = false) => Rule(new EntityOwnerRule(property, key, stamp, sharedWhenEmpty));
    public EntityRowScopeBuilder Rule(EntityRowRule rule) { _rules.Add(rule); return this; }
    /// <summary>
    /// SCRUM-1176: the rows whose <paramref name="property"/> is a <paramref name="memberProperty"/> of the <typeparamref name="TMember"/> rows of the user (<paramref name="memberUser"/> = the user's
    /// id), e.g. <c>Member&lt;ExampleSpaceMember&gt;("ExampleSpaceId", "ExampleSpaceId", "EmployeeId", where: new Dictionary&lt;string, object[]&gt; { ["IsActive"] = [true] })</c>.
    /// </summary>
    /// <remarks>
    /// SCRUM-1186: <paramref name="userAttribute"/> compares <paramref name="memberUser"/> with that property of the user's employee, e.g. the spaces of my department:
    /// <c>Member&lt;ExampleSpace&gt;("ExampleSpaceId", "ExampleSpaceId", "OwnerDepartmentId", where: active, userAttribute: "DepartmentId")</c>; <paramref name="activeEmployee"/>: no row unless the user's
    /// employee is active.
    /// </remarks>
    public EntityRowScopeBuilder Member<TMember>(string property, string memberProperty, string memberUser, EntityUserKey key = EntityUserKey.EmployeeId,
        IReadOnlyDictionary<string, object[]>? where = null, bool sharedWhenEmpty = false, string? userAttribute = null, bool activeEmployee = false) where TMember : class
        => Rule(new EntityMemberRule(property, typeof(TMember), memberProperty, memberUser, key, where, sharedWhenEmpty, userAttribute, activeEmployee));
    /// <summary>
    /// SCRUM-1176: the rows whose <paramref name="property"/> equals the <paramref name="employeeProperty"/> of the user's employee, e.g. <c>Attribute("OwnerDepartmentId", "DepartmentId")</c>.
    /// SCRUM-1186: <paramref name="activeEmployee"/>: only while that employee is active.
    /// </summary>
    public EntityRowScopeBuilder Attribute(string property, string employeeProperty, bool sharedWhenEmpty = false, bool activeEmployee = false)
        => Member<PEMS.Domain.Entities.Employee>(property, employeeProperty, nameof(PEMS.Domain.Entities.Employee.EmployeeId), EntityUserKey.EmployeeId, null, sharedWhenEmpty, activeEmployee: activeEmployee);
    /// <summary>Permissions ("Module.Action") that each let the user see and write every row.</summary>
    public EntityRowScopeBuilder Bypass(params string[] permissions) { _bypass.AddRange(permissions.Where(p => !string.IsNullOrWhiteSpace(p))); return this; }
    /// <summary>SCRUM-1182: roles that each let the user see and write every row.</summary>
    public EntityRowScopeBuilder BypassRoles(params string[] roles) { _bypassRoles.AddRange(roles.Where(r => !string.IsNullOrWhiteSpace(r))); return this; }
    /// <summary>SCRUM-1182: an AND group: <c>s.All(g =&gt; g.Where(...).Any(a =&gt; a.Member&lt;...&gt;(...).Member&lt;...&gt;(...)))</c>.</summary>
    public EntityRowScopeBuilder All(Action<EntityRowScopeBuilder> group) => Rule(new EntityAllRule(Group(group)));
    /// <summary>SCRUM-1182: an OR group (inside an AND group; the rules of the scope itself are ORed already).</summary>
    public EntityRowScopeBuilder Any(Action<EntityRowScopeBuilder> group) => Rule(new EntityAnyRule(Group(group)));
    /// <summary>SCRUM-1182: a field-value condition in the where grammar of the entity layer, e.g. <c>Where("""{ "Status": { "notIn": ["Draft"] } }""")</c>.</summary>
    public EntityRowScopeBuilder Where(string where) => Rule(new EntityWhereRule(JsonNode.Parse(where) as JsonObject ?? throw new InvalidOperationException("A row condition is a JSON object.")));
    /// <summary>
    /// SCRUM-1188: the rows whose <paramref name="property"/> points at a row of <typeparamref name="TParent"/> the user may see under that entity's registered row scope, e.g. the tags of a
    /// letter: <c>.Add&lt;LetterTag&gt;("LetterTagId", e =&gt; e.Read("Correspondence.View").Rows(s =&gt; s.Through&lt;Letter&gt;("LetterId")))</c>, after Letter is registered.
    /// </summary>
    public EntityRowScopeBuilder Through<TParent>(string property) where TParent : class => Rule(new EntityParentRule(property, typeof(TParent).Name.Split('`')[0]));
    /// <summary>SCRUM-1182: the rows whose <paramref name="property"/> holds no value.</summary>
    public EntityRowScopeBuilder Empty(string property) => Rule(new EntityEmptyRule(property));
    /// <summary>SCRUM-1182: a condition on the user: they hold <paramref name="permission"/> (inside an AND group).</summary>
    public EntityRowScopeBuilder Permission(string permission) => Rule(new EntityPermissionRule(permission));
    public EntityRowScope Build() => new(_rules.ToList(), _bypass.ToList()) { BypassRoles = _bypassRoles.ToList() };

    private static List<EntityRowRule> Group(Action<EntityRowScopeBuilder> group)
    {
        var inner = new EntityRowScopeBuilder();
        group(inner);
        if (inner._bypass.Count > 0 || inner._bypassRoles.Count > 0) throw new InvalidOperationException("A bypass belongs to the scope, not to a group.");
        return inner._rules.ToList();
    }
}

/// <summary>SCRUM-1154: the one query root of the entity layer: every read and every write by id starts from <see cref="Of{T}"/> with the condition of <see cref="VisibleAsync"/>.</summary>
public static class EntityRows
{
    /// <summary>The rows of <typeparamref name="T"/> the condition lets through (all of them for null); tracked for a write.</summary>
    public static IQueryable<T> Of<T>(PEMSDbContext db, LambdaExpression? visible, bool tracked = false) where T : class
    {
        IQueryable<T> rows = tracked ? db.Set<T>() : db.Set<T>().AsNoTracking();
        return visible is null ? rows : rows.Where((Expression<Func<T, bool>>)visible);
    }

    /// <summary>Whether the user holds one of the bypass roles (SCRUM-1182) or bypass permissions of the scope.</summary>
    public static async Task<bool> BypassesAsync(IServiceProvider services, EntityRowScope scope, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        if (scope.BypassRoles.Any(r => roles.Contains(r, StringComparer.OrdinalIgnoreCase))) return true;
        var access = services.GetRequiredService<IDefinitionAccess>();
        foreach (var permission in scope.Bypass)
            if (await access.CanOpenAsync(permission, roles, ct)) return true;
        return false;
    }

    /// <summary>
    /// The condition of the rows of <paramref name="entity"/> the user may see (<paramref name="forWrite"/>: may write): the rules ORed, no row when none lets one through; null when there is no
    /// row scope or the user holds a bypass permission.
    /// </summary>
    /// <remarks>
    /// SCRUM-1184: <paramref name="purpose"/> names a row scope of the registration (<see cref="EntityBuilder{T}.RowsFor"/>) that is applied in addition (AND) to the entity's own scope, each with
    /// its own bypass; an unknown name lets no row through (fail closed; the definition is refused at load before that).
    /// </remarks>
    public static async Task<LambdaExpression?> VisibleAsync(IServiceProvider services, PEMSDbContext db, EntityRegistration entity, IReadOnlyCollection<string> roles, string? userName, CancellationToken ct, bool forWrite = false,
        EntityCatalog? catalog = null, string? purpose = null)
    {
        var applied = new List<EntityRowScope>(2);
        if (entity.RowScope is { } scope && !await BypassesAsync(services, scope, roles, ct)) applied.Add(scope);
        if (!string.IsNullOrEmpty(purpose))
        {
            if (entity.PurposeScopes?.GetValueOrDefault(purpose) is not { } named)
                return Expression.Lambda(typeof(Func<,>).MakeGenericType(entity.ClrType, typeof(bool)), Expression.Constant(false), Expression.Parameter(entity.ClrType, "x"));
            if (!await BypassesAsync(services, named, roles, ct)) applied.Add(named);
        }
        if (applied.Count == 0) return null;
        return await ConditionAsync(services, db, entity, applied, roles, await EntityUser.OfAsync(db, userName, ct), forWrite, catalog, ct);
    }

    /// <summary>SCRUM-1184: a row scope name, as <c>rows</c> of a data source or an action names it.</summary>
    public static readonly System.Text.RegularExpressions.Regex PurposeName = new("^[A-Za-z][A-Za-z0-9_-]{0,63}$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>SCRUM-1184: the load check of a <c>rows</c> parameter: a named row scope of <paramref name="entity"/>, or nothing.</summary>
    public static DefinitionFieldError? CheckPurpose(EntityRegistration entity, JsonNode? rows)
    {
        if (rows is null) return null;
        var name = EntityJson.Str(rows);
        if (name is null || entity.PurposeScopes?.ContainsKey(name) != true)
            return new("/rows", "unknown-rows", "Def_Err_Unknown", $"rows names a row scope of {entity.Name}: {(entity.PurposeScopes is { Count: > 0 } named ? string.Join(", ", named.Keys) : "it has none")}.");
        return null;
    }

    /// <summary>SCRUM-1188: the same condition for a user already resolved (the parent's scope inside a related-row rule of a child).</summary>
    public static async Task<LambdaExpression?> VisibleAsync(IServiceProvider services, PEMSDbContext db, EntityRegistration entity, IReadOnlyCollection<string> roles, EntityUser user, bool forWrite,
        EntityCatalog? catalog, CancellationToken ct)
        => entity.RowScope is not { } scope || await BypassesAsync(services, scope, roles, ct) ? null : await ConditionAsync(services, db, entity, [scope], roles, user, forWrite, catalog, ct);

    /// <summary>The rules of each scope ORed (no row when none lets one through); the scopes ANDed (SCRUM-1184: the entity's scope and a named one).</summary>
    private static async Task<LambdaExpression> ConditionAsync(IServiceProvider services, PEMSDbContext db, EntityRegistration entity, IReadOnlyList<EntityRowScope> scopes, IReadOnlyCollection<string> roles, EntityUser user,
        bool forWrite, EntityCatalog? catalog, CancellationToken ct)
    {
        var context = new EntityRowContext(db, user, forWrite) { Roles = roles, Services = services, Entity = entity, Catalog = catalog };
        var x = Expression.Parameter(entity.ClrType, "x");
        Expression? all = null;
        foreach (var scope in scopes)
        {
            Expression? body = null;
            foreach (var rule in scope.Rules)
                if (await rule.ConditionAsync(x, context, ct) is { } condition) body = body is null ? condition : Expression.OrElse(body, condition);
            body ??= Expression.Constant(false);
            all = all is null ? body : Expression.AndAlso(all, body);
        }
        return Expression.Lambda(typeof(Func<,>).MakeGenericType(entity.ClrType, typeof(bool)), all ?? Expression.Constant(false), x);
    }

    /// <summary>For a rule: <c>values.Contains(x.Property)</c> over a list of the user's values (a membership); null for no value (no row).</summary>
    public static Expression? In(ParameterExpression x, string property, IReadOnlyCollection<object> values)
    {
        if (values.Count == 0) return null;
        var pi = x.Type.GetProperty(property)!;
        var valueType = Nullable.GetUnderlyingType(pi.PropertyType) ?? pi.PropertyType;
        var list = (System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(valueType))!;
        foreach (var v in values) list.Add(System.Convert.ChangeType(v, valueType, CultureInfo.InvariantCulture));
        Expression member = Expression.Property(x, pi);
        Expression body = Expression.Call(typeof(Enumerable), nameof(Enumerable.Contains), [valueType], Expression.Constant(list), pi.PropertyType != valueType ? Expression.Property(member, "Value") : member);
        return pi.PropertyType != valueType ? Expression.AndAlso(Expression.Property(member, "HasValue"), body) : body;
    }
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
        var value = await (Task<object?>)typeof(EntityLookups).GetMethod(nameof(Read), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(entity.ClrType)
            .Invoke(null, [db, entity.KeyProperty, id, property, visible, ct])!;
        return value is null || value is string { Length: 0 } ? null : EntityJson.Show(value);
    }

    private static async Task<object?> Read<T>(PEMSDbContext db, string keyProperty, object id, string property, LambdaExpression? visible, CancellationToken ct) where T : class
    {
        var x = Expression.Parameter(typeof(T), "x");
        var select = Expression.Lambda<Func<T, object?>>(Expression.Convert(Expression.Property(x, property), typeof(object)), x);
        return await EntityRows.Of<T>(db, visible).Where(EntityJson.KeyEquals<T>(keyProperty, id)).Select(select).FirstOrDefaultAsync(ct);
    }
}

/// <summary>
/// SCRUM-1146: an entity grid's <c>template</c>: <c>{ "fields": ["Subject", "Body"], "html": ["Body"], "values": { "UserName": { "en": "Sample User", "fa": "کاربر نمونه" }, "Date": "$today",
/// "LetterType": { "field": "LetterType", "default": "Outgoing" } } }</c>. Each <c>{{name}}</c> token (letters only, any case) of the listed text fields is replaced by its value: a text, a fa/en
/// text in the request's language, <c>"$today"</c> (yyyy-MM-dd) or another field of the row (with a default when it is empty). A field in <c>html</c> gets the values HTML-encoded. A token
/// without a value stays as it is. The fields are fields of the data source; nothing else is read.
/// </summary>
public static class TextTemplate
{
    private static readonly System.Text.RegularExpressions.Regex Token = new(@"\{\{\s*([A-Za-z]+)\s*\}\}", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    public const string Today = "$today";

    public static IEnumerable<DefinitionFieldError> Validate(JsonNode node, EntityRegistration entity, IReadOnlyCollection<string> fields)
    {
        if (node is not JsonObject t || t["fields"] is not JsonArray { Count: > 0 } names || t["values"] is not JsonObject values || t["html"] is not (null or JsonArray))
        {
            yield return new("/template", "wrong-type", "Def_Err_Type", "template is { fields: [text fields], values: { name: value }, html: [fields] }.");
            yield break;
        }
        var listed = names.Select(EntityJson.Str).ToList();
        foreach (var f in listed)
            if (f is null || !fields.Contains(f, StringComparer.Ordinal) || entity.ClrType.GetProperty(f)?.PropertyType != typeof(string))
                yield return new("/template/fields", "not-exposed", "Def_Err_NotReadable", $"'{f}' is not a text field of this data source.");
        foreach (var f in (t["html"] as JsonArray ?? []).Select(EntityJson.Str))
            if (f is null || !listed.Contains(f, StringComparer.Ordinal)) yield return new("/template/html", "not-exposed", "Def_Err_NotReadable", $"'{f}' is not one of the template fields.");
        foreach (var (name, value) in values)
        {
            var at = $"/template/values/{name}";
            if (!Token.IsMatch("{{" + name + "}}")) { yield return new(at, "wrong-type", "Def_Err_Type", "A token name is letters only."); continue; }
            if (value is JsonValue v && v.GetValueKind() == JsonValueKind.String) continue;
            if (value is JsonObject o && o.ContainsKey("field"))
            {
                if (EntityJson.Str(o["field"]) is not { } field || !fields.Contains(field, StringComparer.Ordinal)) yield return new($"{at}/field", "not-exposed", "Def_Err_NotReadable", "The field is a field of this data source.");
                if (o["default"] is { } d && !(d is JsonValue dv && dv.GetValueKind() == JsonValueKind.String))
                {
                    var labelErrors = new List<DefinitionFieldError>();
                    DataSourceDefinitionKind.CheckLabel(d, $"{at}/default", labelErrors);
                    foreach (var e in labelErrors) yield return e;
                }
                continue;
            }
            var errors = new List<DefinitionFieldError>();
            if (value is JsonObject) DataSourceDefinitionKind.CheckLabel(value, at, errors);
            else errors.Add(new(at, "wrong-type", "Def_Err_Type", "A value is a text, a fa/en text, \"$today\" or { field, default }."));
            foreach (var e in errors) yield return e;
        }
    }

    /// <summary>Fills the template fields of one row (its keys are the camel-case field names).</summary>
    public static void Fill(JsonObject template, IDictionary<string, object?> row, string? culture)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, node) in template["values"] as JsonObject ?? new JsonObject())
            if (Value(node, row, culture) is { } value) values[name] = value;
        var html = (template["html"] as JsonArray ?? []).Select(EntityJson.Str).OfType<string>().ToHashSet(StringComparer.Ordinal);
        foreach (var field in (template["fields"] as JsonArray ?? []).Select(EntityJson.Str).OfType<string>())
        {
            var key = EntityCatalog.Camel(field);
            if (row.TryGetValue(key, out var text) && text is string s) row[key] = Apply(s, values, html.Contains(field));
        }
    }

    /// <summary>The text with each known token replaced (HTML-encoded when <paramref name="htmlEncode"/>); an unknown token stays as it is.</summary>
    public static string Apply(string text, IReadOnlyDictionary<string, string> values, bool htmlEncode)
        => Token.Replace(text, m => values.TryGetValue(m.Groups[1].Value, out var v) ? (htmlEncode ? System.Net.WebUtility.HtmlEncode(v) : v) : m.Value);

    private static string? Value(JsonNode? node, IDictionary<string, object?> row, string? culture)
    {
        if (node is JsonValue v && v.GetValueKind() == JsonValueKind.String) return (string)v! == Today ? DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : (string)v!;
        if (node is JsonObject o && o.ContainsKey("field"))
        {
            var shown = row.TryGetValue(EntityCatalog.Camel(EntityJson.Str(o["field"]) ?? ""), out var raw) ? EntityJson.Show(raw) : "";
            return shown.Length > 0 ? shown : Value(o["default"], row, culture);
        }
        return node is JsonObject label ? label.Deserialize<TranslatableText>(PemsJson.Options)?.Resolve(CultureInfo.InvariantCulture, culture) : null;
    }
}

/// <summary>
/// SCRUM-1054 (E2): the label of a row, one formatter for entity-options, grid lookups and the grid's <c>labels</c> columns. A label is a property name (<c>"Name"</c>, as before) or a
/// template with <c>{Property}</c> placeholders (<c>"{Code} - {Name}"</c>, <c>"{FirstName} {LastName}"</c>). An empty placeholder drops itself and the literal text that joins it to its
/// neighbour, so <c>"{Code} - {Name}"</c> without a code reads <c>"Name"</c>; the text before the first and after the last placeholder stays only when that placeholder is shown. A label reads only the
/// properties it names (<see cref="Fields"/>), and every one of them must be readable.
/// SCRUM-1177 (B9): in <c>entity-options</c> a placeholder may name a property of a related row, one reference away (<c>"{Name} ({Discipline.Name})"</c>, see <see cref="IsRelated"/>); the grid's
/// lookups and label columns read the row's own properties only.
/// </summary>
public static class EntityLabel
{
    private static readonly System.Text.RegularExpressions.Regex Placeholder = new(@"\{([A-Za-z_][A-Za-z0-9_]*(?:\.[A-Za-z_][A-Za-z0-9_]*)?)\}", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>SCRUM-1177 (B9): true for a placeholder of a related row's property (<c>Discipline.Name</c>: the reference, then the property).</summary>
    public static bool IsRelated(string field) => field.Contains('.');

    /// <summary>True when <paramref name="label"/> is a template (it holds a brace) rather than one property name.</summary>
    public static bool IsTemplate(string? label) => label is not null && (label.Contains('{') || label.Contains('}'));

    /// <summary>The properties a label reads: the placeholders of a template, or the property itself. Empty for a template with no placeholder.</summary>
    public static IReadOnlyList<string> Fields(string? label)
        => label is null ? [] : IsTemplate(label) ? Placeholder.Matches(label).Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal).ToList() : [label];

    /// <summary>True for a property name, or a template with at least one placeholder and no stray brace.</summary>
    public static bool IsWellFormed(string? label)
        => !string.IsNullOrWhiteSpace(label) && (!IsTemplate(label) || (Placeholder.IsMatch(label) && !Placeholder.Replace(label, "").Any(c => c is '{' or '}')));

    /// <summary>
    /// The text of a label; <paramref name="text"/> gives the text of a property of the row. A blank result falls back to <paramref name="fallback"/> (a property), when given.
    /// </summary>
    public static string Format(string label, Func<string, string?> text, string? fallback = null)
    {
        var shown = Compose(label, text);
        return string.IsNullOrWhiteSpace(shown) && !string.IsNullOrEmpty(fallback) ? text(fallback) ?? "" : shown;
    }

    private static string Compose(string label, Func<string, string?> text)
    {
        if (!IsTemplate(label)) return text(label) ?? "";
        var matches = Placeholder.Matches(label);
        if (matches.Count == 0) return "";
        var values = matches.Select(m => text(m.Groups[1].Value)).ToList();
        var body = new System.Text.StringBuilder();
        for (var i = 0; i < matches.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(values[i])) continue;   // dropped with the text that joins it to the part before it
            if (body.Length > 0) body.Append(label, matches[i - 1].Index + matches[i - 1].Length, matches[i].Index - matches[i - 1].Index - matches[i - 1].Length);
            body.Append(values[i]);
        }
        if (body.Length == 0) return "";
        // the text before the first placeholder and after the last one belongs to that placeholder: it stays only when it is shown
        var last = matches[^1];
        return (string.IsNullOrWhiteSpace(values[0]) ? "" : label[..matches[0].Index]) + body + (string.IsNullOrWhiteSpace(values[^1]) ? "" : label[(last.Index + last.Length)..]);
    }
}

public static class EntityJson
{
    public static string? Str(JsonNode? n) => n is JsonValue v && v.GetValueKind() == JsonValueKind.String ? (string?)v : null;

    // SCRUM-1250 (G8): an entry of a field list may be the object form { "name": "x", "hidden": true }
    public static IReadOnlyList<string> Names(JsonNode? n) => n is JsonArray a ? a.Select(x => Str(x) ?? (x is JsonObject o ? Str(o["name"]) : null) ?? "").ToList() : [];

    /// <summary>SCRUM-1250 (G8): the entries of a field list written <c>{ "name": "x", "hidden": true }</c>: read for the source's own columns, never sent to the client.</summary>
    public static IReadOnlyList<string> HiddenNames(JsonNode? n) => n is JsonArray a ? a.OfType<JsonObject>().Where(o => o["hidden"] is JsonValue v && v.TryGetValue<bool>(out var b) && b).Select(o => Str(o["name"]) ?? "").Where(x => x.Length > 0).ToList() : [];

    public static bool Supported(Type t)
    {
        t = Nullable.GetUnderlyingType(t) ?? t;
        return t.IsEnum || t == typeof(TimeSpan) || t == typeof(string) || t == typeof(int) || t == typeof(long) || t == typeof(decimal) || t == typeof(double) || t == typeof(bool) || t == typeof(DateTime);
    }

    public sealed class NotConvertible;

    /// <summary>A form value or a default converted to the type of a property: null for empty, <see cref="NotConvertible"/> when it does not fit.</summary>
    public static object? Convert(Type type, JsonNode? json) => json is null ? null : Convert(type, json is JsonValue v && v.GetValueKind() == JsonValueKind.String ? (string?)v : json.ToJsonString());

    public static object? Convert(Type type, string? text)
    {
        var target = Nullable.GetUnderlyingType(type) ?? type;
        if (target == typeof(string)) return string.IsNullOrWhiteSpace(text) ? (type == typeof(string) && Nullable.GetUnderlyingType(type) is null && !IsNullableReference(type) ? "" : null) : text.Trim();
        if (text is "$now" && target == typeof(DateTime)) return DateTime.Now;
        if (text is "$utcnow" && target == typeof(DateTime)) return DateTime.UtcNow;
        if (string.IsNullOrWhiteSpace(text)) return Nullable.GetUnderlyingType(type) is null && type.IsValueType ? Activator.CreateInstance(type) : null;
        if (target.IsEnum) return Enum.TryParse(target, text.Trim(), ignoreCase: true, out var e) && Enum.IsDefined(target, e!) ? e : new NotConvertible();
        if (target == typeof(TimeSpan)) return TimeSpan.TryParseExact(FormEngine.NormalizeDigits(text.Trim()), ["hh\\:mm", "hh\\:mm\\:ss"], CultureInfo.InvariantCulture, out var ts) ? ts : new NotConvertible();
        if (target == typeof(bool)) return string.Equals(text, "true", StringComparison.OrdinalIgnoreCase) ? true : string.Equals(text, "false", StringComparison.OrdinalIgnoreCase) ? false : new NotConvertible();
        if (target == typeof(DateTime)) return DateTime.TryParse(FormEngine.NormalizeDigits(text), CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt) ? dt : new NotConvertible();
        if (!FormEngine.TryNumber(text, out var n)) return new NotConvertible();
        try { return System.Convert.ChangeType(n, target, CultureInfo.InvariantCulture); } catch (Exception ex) when (ex is OverflowException or InvalidCastException) { return new NotConvertible(); }
    }

    // string? properties are nullable reference types: an empty value is null for them, "" for a required string; the CLR cannot tell, so "required" in the definition decides and an empty string is stored as null
    private static bool IsNullableReference(Type t) => true;

    public static string Show(object? v) => v switch { null => "", DateTime d => d.ToString("s", CultureInfo.InvariantCulture), TimeSpan t => t.ToString("hh\\:mm", CultureInfo.InvariantCulture), bool b => b ? "true" : "false", IFormattable f => f.ToString(null, CultureInfo.InvariantCulture), _ => v.ToString() ?? "" };

    public static Expression<Func<T, bool>> KeyEquals<T>(string keyProperty, object key)
    {
        var x = Expression.Parameter(typeof(T), "x");
        var pi = typeof(T).GetProperty(keyProperty)!;
        return Expression.Lambda<Func<T, bool>>(Expression.Equal(Expression.Property(x, pi), Expression.Constant(System.Convert.ChangeType(key, Nullable.GetUnderlyingType(pi.PropertyType) ?? pi.PropertyType, CultureInfo.InvariantCulture), pi.PropertyType)), x);
    }

    private static readonly NullabilityInfoContext Nullability = new();

    /// <summary>Sets a property; an empty text for a property that is not nullable becomes "" (the framework would refuse null).</summary>
    public static void SetValue(PropertyInfo pi, object row, object? value)
    {
        if (value is null && pi.PropertyType == typeof(string) && Nullability.Create(pi).WriteState == NullabilityState.NotNull) value = "";
        pi.SetValue(row, value);
    }

    public static IReadOnlyDictionary<string, object?> Row(object entity, EntityRegistration e)
        => e.Readable.ToDictionary(n => n, n => entity.GetType().GetProperty(n)!.GetValue(entity), StringComparer.Ordinal);

    public static readonly string[] RuleRoots = ["row", "values", "user"];

    /// <summary>The roots of a rule expression: <c>row</c> (the row's readable values), <c>values</c> (the posted form) and <c>user</c> (name, roles); deny rules and, SCRUM-1083, compute steps read them.</summary>
    public static ExpressionContext RuleContext(IReadOnlyDictionary<string, object?>? row, IReadOnlyDictionary<string, string?> values, string? userName, IReadOnlyCollection<string> roles)
        => RuleContext(row, values, FlowUser.Of(userName, roles));

    /// <summary>SCRUM-1250 (E5): the same roots with the user of <see cref="FlowUser"/> (name, roles, and employee and discipline when they were read).</summary>
    public static ExpressionContext RuleContext(IReadOnlyDictionary<string, object?>? row, IReadOnlyDictionary<string, string?> values, FlowUser user)
        => new(new Dictionary<string, object?>
        {
            ["row"] = row is null ? new Dictionary<string, object?>() : row.ToDictionary(p => p.Key, p => (object?)(p.Value is DateTime d ? d.ToString("s", CultureInfo.InvariantCulture) : p.Value is int i ? (double)i : p.Value is long l ? (double)l : p.Value is decimal m ? (double)m : p.Value)),
            ["values"] = values.ToDictionary(p => p.Key, p => (object?)p.Value),
            ["user"] = user.Root()
        }, DateTime.Today) { Permissions = user.Permissions };   // SCRUM-1080: hasPermission in a deny rule

    /// <summary>The <c>deny</c> rules of an action: <c>{ when: expression over row, values and user, message }</c>; the first that holds refuses.</summary>
    public static IReadOnlyList<DefinitionFieldError> CheckDeny(JsonNode? deny, EntityRegistration e) => CheckDeny(deny, []);

    /// <summary>The same check without an entity (the rules read <c>row</c>, <c>values</c> and <c>user</c> only): used by the record handlers too (SCRUM-34).
    /// SCRUM-1383: <paramref name="textRoots"/> are the roots its text may show (<see cref="RefusalTexts"/>): those of the rule, none for an entity (it does not say who reads which field).</summary>
    public static IReadOnlyList<DefinitionFieldError> CheckDeny(JsonNode? deny, IReadOnlyCollection<string>? textRoots = null)
    {
        var errors = new List<DefinitionFieldError>();
        if (deny is null) return errors;
        if (deny is not JsonArray rules) return [new("/deny", "wrong-type", "Def_Err_Type", "deny is a list of rules.")];
        for (var i = 0; i < rules.Count; i++)
        {
            if (rules[i] is not JsonObject r) { errors.Add(new($"/deny/{i}", "wrong-type", "Def_Err_Type", "A deny rule is an object.")); continue; }
            var when = Str(r["when"]);
            if (string.IsNullOrWhiteSpace(when)) errors.Add(new($"/deny/{i}/when", "required", "Def_Err_Required", "A deny rule needs a condition."));
            else if (!ExpressionCompiler.TryCompile(when, out _, out var ex, RuleRoots)) errors.Add(new($"/deny/{i}/when", ex!.Code, "Def_Err_Expression", ex.Message));
            RefusalTexts.Check(r["message"], $"/deny/{i}/message", textRoots ?? RuleRoots, errors);
        }
        return errors;
    }

    /// <summary>The first deny rule that holds for this row, with its message; null when none does.</summary>
    public static TranslatableText? Denied(JsonNode? deny, EntityRegistration e, object? entity, IReadOnlyDictionary<string, string?> values, string? userName, IReadOnlyCollection<string> roles)
        => Denied(deny, entity is null ? null : Row(entity, e), values, userName, roles);

    /// <summary>The first deny rule that holds for a row given as its values by name (a record row, SCRUM-34, or an entity row); null when none does.</summary>
    public static TranslatableText? Denied(JsonNode? deny, IReadOnlyDictionary<string, object?>? row, IReadOnlyDictionary<string, string?> values, string? userName, IReadOnlyCollection<string> roles)
        => Denied(deny, row, values, FlowUser.Of(userName, roles));

    /// <summary>SCRUM-1250 (E5): the same with the user of <see cref="FlowUser"/>, so a rule may read <c>user.employee</c> and <c>user.discipline</c> (<see cref="FlowUser.DeniedAsync"/> reads them).</summary>
    public static TranslatableText? Denied(JsonNode? deny, IReadOnlyDictionary<string, object?>? row, IReadOnlyDictionary<string, string?> values, FlowUser user)
    {
        if (deny is not JsonArray rules) return null;
        var ctx = RuleContext(row, values, user);
        foreach (var r in rules.OfType<JsonObject>())
            if (ExpressionCompiler.Compile(Str(r["when"])!, RuleRoots).EvaluateCondition(ctx))
                return r["message"]?.Deserialize<TranslatableText>(PemsJson.Options) ?? TranslatableText.Of(("en", "This is not allowed."), ("fa", "این کار مجاز نیست."));
        return null;
    }
}

/// <summary>
/// Grid rows of a registered entity: <c>{ "kind": "grid", "provider": "entity", "parameters": { "entity": "Department", "fields": ["Code", "Name"], "search": ["Code", "Name"], "sort": ["-Name"],
/// "counts": [{ "name": "employees", "entity": "Employee", "foreignKey": "DepartmentId", "where": { "IsActive": true } }] } }</c>. <c>counts</c> adds a column with the number of related rows
/// (the related entity is registered too and read with its own rules). The foreign key matches the key of the row; SCRUM-932: <c>"parentKey": "Name"</c> matches another field of the row
/// instead (one of the data source's <c>fields</c>), for a relation kept by name (the module rows of a role by role name).
/// SCRUM-1054 (E2): a lookup's <c>label</c> may be an <see cref="EntityLabel"/> template (<c>"{Code} - {Name}"</c>) with an optional <c>labelFallback</c> property, and
/// <c>"labels": [{ "name": "fullName", "template": "{FirstName} {LastName}" }]</c> adds a text column composed from the row's own <c>fields</c>.
/// SCRUM-1177 (B9): <c>"computed": [{ "name": "available", "expression": "OnHandQuantity - ReservedQuantity", "sortable": true }]</c> adds a column worked out per row by the expression engine
/// over the data source's <c>fields</c> (any case; any function of the language). A <c>sortable</c> one must be one the database can run (<see cref="CompiledExpression.ToLinq"/>): it is then a
/// column of the grid like a field, so the grid sorts and filters it, and the default <c>sort</c> may name it.
/// SCRUM-1076 (B2): <c>"limit": 20</c> caps the rows the grid can reach (1 to 5000, as the <c>entity-options</c> limit): the first rows under the fixed <c>where</c> and the default <c>sort</c>;
/// the user's filters, sort and paging then work within them, so the total and the page count never pass the cap (a "newest 20" list).
/// SCRUM-1250 (ERP round 1): <c>phase</c>: the phase access of the record a row belongs to, as columns (<see cref="PhaseColumns"/>).
/// </summary>
public sealed class EntityGridProvider(IServiceScopeFactory scopes, EntityCatalog catalog) : IGridDataProvider, IAccessGate<GridDataRequest>
{
    public string Key => "entity";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    /// <summary>
    /// SCRUM-1283: the rights checks of the query before a row is read: the properties the user may read (SCRUM-1171: the full read or a read grant), which must cover what the definition reads,
    /// and the related entity of a default sort through a reference (SCRUM-1190). Null when the user may not read; a sort through a reference under a read grant throws
    /// <see cref="GridQueryException"/>, the answer the query gives for it.
    /// </summary>
    private async Task<IReadOnlySet<string>?> GateAsync(IServiceProvider services, EntityRegistration entity, GridDataRequest request, CancellationToken ct)
    {
        var readable = await EntityAccess.ReadableAsync(services, entity, request.Parameters, request.Roles, ct);
        if (readable is null) return null;
        string[] Names(string key) => (JsonNode.Parse(request.Parameters.GetValueOrDefault(key) ?? "[]") as JsonArray ?? []).Select(x => EntityJson.Str(x) ?? "").ToArray();
        if (!EntityAccess.Covers(readable, entity, Used(request.Parameters, Names("fields"), Names("search"), Names("apply")))) return null;
        // SCRUM-1190: a default sort through a reference (Crew.Name), under the same rules as a where path: never under a read grant, and the related entity must be readable
        foreach (var s in Names("sort").Where(s => s.Contains('.')))
        {
            if (!ReferenceEquals(readable, entity.Readable)) throw new GridQueryException($"The sort '{s}' is not readable under this permission.");
            if (SortPath(entity, s, catalog) is not { } sortTarget || !await EntityAccess.CanReadAsync(services, sortTarget.Related, request.Roles, ct)) return null;
        }
        return readable;
    }

    public async Task<bool> MayAsync(GridDataRequest request, CancellationToken ct)
    {
        if (catalog.Get(request.Parameters.GetValueOrDefault("entity")) is not { } entity) return true;
        using var scope = scopes.CreateScope();
        try { return await GateAsync(scope.ServiceProvider, entity, request, ct) is not null; }
        catch (GridQueryException) { return false; }   // SCRUM-1301: the gate throws it only for a sort the reader's rights refuse (the full read would serve it), and the query then refuses
    }

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        var entity = catalog.Get(EntityJson.Str(parameters?["entity"]));
        if (entity is null) return [new("/entity", "unknown-entity", "Def_Err_UnknownEntity", $"parameters.entity must be one of: {string.Join(", ", catalog.Names)}.")];
        var fields = EntityJson.Names(parameters!["fields"]);
        if (fields.Count == 0) errors.Add(new("/fields", "required", "Def_Err_Required", "A grid needs the list of fields it exposes."));
        foreach (var f in fields.Concat(EntityJson.Names(parameters["search"])).Distinct())
            if (!entity.Readable.Contains(f)) errors.Add(new("/fields", "not-readable", "Def_Err_NotReadable", $"'{f}' is not a readable property of {entity.Name}."));
        foreach (var s in EntityJson.Names(parameters["search"]))
            if (entity.ClrType.GetProperty(s)?.PropertyType != typeof(string)) errors.Add(new("/search", "not-text", "Def_Err_Type", $"'{s}' is not a text property; only text properties are searched."));
        RecordAccess.CheckPermission(parameters[RecordAccess.Permission], "/permission", errors);   // SCRUM-1350
        PhaseColumns.Validate(parameters[PhaseColumns.Property], entity, fields, errors);   // SCRUM-1250 (ERP round 1): the phase access of the record a row belongs to
        // SCRUM-1177 (B9): computed columns, an expression over the fields of this data source; a sortable one must be one the database can run
        var sortableComputed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (parameters["computed"] is JsonNode computedNode)
        {
            if (computedNode is not JsonArray computed) errors.Add(new("/computed", "wrong-type", "Def_Err_Type", "computed is a list of { name, expression, sortable }."));
            else
                for (var i = 0; i < computed.Count; i++)
                {
                    if (computed[i] is not JsonObject c) { errors.Add(new($"/computed/{i}", "wrong-type", "Def_Err_Type", "A computed column is an object { name, expression, sortable }.")); continue; }
                    var name = EntityJson.Str(c["name"]);
                    if (string.IsNullOrWhiteSpace(name)) errors.Add(new($"/computed/{i}/name", "required", "Def_Err_Required", "A computed column needs a name (the column key)."));
                    else if (fields.Append(entity.KeyProperty).Any(f => string.Equals(EntityCatalog.Camel(f), name, StringComparison.OrdinalIgnoreCase)))
                        errors.Add(new($"/computed/{i}/name", "duplicate", "Def_Err_Type", $"'{name}' is the key of a field; a computed column has a name of its own."));
                    var expression = EntityJson.Str(c["expression"]);
                    if (string.IsNullOrWhiteSpace(expression)) { errors.Add(new($"/computed/{i}/expression", "required", "Def_Err_Required", "A computed column needs an expression over the fields.")); continue; }
                    var sortable = c["sortable"] is JsonValue sv && sv.TryGetValue<bool>(out var isSortable) && isSortable;
                    try
                    {
                        if (sortable) ComputedSelector(entity.ClrType, expression, fields);
                        else ExpressionCompiler.Compile(expression, ColumnRoots(entity.ClrType, fields, EntityGridColumns.Names(parameters).Concat(PhaseColumns.Names(parameters[PhaseColumns.Property]))));   // SCRUM-1250 (ERP round 1): and the read-time columns
                        if (sortable && !string.IsNullOrWhiteSpace(name)) sortableComputed.Add(name);
                    }
                    catch (ExpressionException e) { errors.Add(new($"/computed/{i}/expression", e.Code, "Def_Err_Expression", e.Message)); }
                }
        }
        foreach (var s in EntityJson.Names(parameters["sort"]))
            if (!fields.Contains(s.TrimStart('-')) && !sortableComputed.Contains(s.TrimStart('-')) && SortPath(entity, s, catalog) is null)
                errors.Add(new("/sort", "not-exposed", "Def_Err_NotReadable", $"The default sort '{s}' must be one of the fields, a sortable computed column or a path Reference.Field to a readable field of a registered entity (Crew.Name)."));
        // SCRUM-1177 (3c): the fixed where speaks the shared EntityFilters grammar (operators, a path through a reference, the signed-in user's values, a computed comparison)
        if (parameters["where"] is JsonObject fixedWhere) errors.AddRange(EntityFilters.Validate(entity, fixedWhere, "/where", catalog, allowParams: true));   // SCRUM-1191: param:<name> from the url filter
        errors.AddRange(EntityWhereUnless.Validate(entity, parameters, catalog));   // SCRUM-1250 (ERP round 1): the conditions that hold while the request gives no value for a parameter
        if (EntityRows.CheckPurpose(entity, parameters["rows"]) is { } wrongRows) errors.Add(wrongRows);   // SCRUM-1184
        var presetNames = new HashSet<string>(StringComparer.Ordinal);
        if (parameters["presets"] is JsonObject presets)
            foreach (var (pname, pv) in presets)
            {
                presetNames.Add(pname);
                if (pv is not JsonObject preset) { errors.Add(new($"/presets/{pname}", "wrong-type", "Def_Err_Type", "A preset is an object { left, op, right }.")); continue; }
                foreach (var side in new[] { "left", "right" })
                {
                    var prop = entity.ClrType.GetProperty(EntityJson.Str(preset[side]) ?? "");
                    var type = prop is null ? null : Nullable.GetUnderlyingType(prop.PropertyType) ?? prop.PropertyType;
                    if (prop is null || !entity.Readable.Contains(prop.Name) || type is null || !(type == typeof(int) || type == typeof(long) || type == typeof(decimal) || type == typeof(double) || type == typeof(DateTime)))
                        errors.Add(new($"/presets/{pname}/{side}", "not-readable", "Def_Err_NotReadable", $"preset {side} must be a readable number or date property of {entity.Name}."));
                }
                if (!(EntityJson.Str(preset["op"]) is "lt" or "lte" or "gt" or "gte" or "eq" or "ne")) errors.Add(new($"/presets/{pname}/op", "wrong-op", "Def_Err_Type", "op is lt, lte, gt, gte, eq or ne."));
            }
        // SCRUM-1076 (B2): a cap on the rows, the same range as the entity-options limit
        if (parameters["limit"] is { } gridLimit && !(gridLimit is JsonValue glv && glv.TryGetValue<int>(out var gridMax) && gridMax is >= 1 and <= EntityOptionsProvider.MaxRows))
            errors.Add(new("/limit", "wrong-type", "Def_Err_Type", $"parameters.limit is a whole number from 1 to {EntityOptionsProvider.MaxRows}."));
        foreach (var a in EntityJson.Names(parameters["apply"]))
            if (!presetNames.Contains(a)) errors.Add(new("/apply", "unknown-preset", "Def_Err_Unknown", $"'{a}' is not a preset of this data source."));
        if (parameters["counts"] is JsonArray counts)
            for (var i = 0; i < counts.Count; i++)
            {
                if (counts[i] is not JsonObject c) { errors.Add(new($"/counts/{i}", "wrong-type", "Def_Err_Type", "A count is an object.")); continue; }
                var related = catalog.Get(EntityJson.Str(c["entity"]));
                var fk = EntityJson.Str(c["foreignKey"]);
                if (string.IsNullOrWhiteSpace(EntityJson.Str(c["name"]))) errors.Add(new($"/counts/{i}/name", "required", "Def_Err_Required", "A count needs a name (the column key)."));
                // SCRUM-1250 (wave 2g): "model": the count is over the rows of a model (its field "foreignKey", a record where), not of an entity; the read permission of this source is its access
                if (c["model"] is { } modelNode)
                {
                    if (c["entity"] is not null || !RecordSql.IsModelKey(EntityJson.Str(modelNode) ?? "", out _, out _)) errors.Add(new($"/counts/{i}/model", "wrong-type", "Def_Err_Type", "A count names an entity or a model (module.model), not both."));
                    if (fk is null || !RecordSql.IsName(fk)) errors.Add(new($"/counts/{i}/foreignKey", "invalid-name", "Def_Err_Key", "foreignKey is the name of a field of the model."));
                    if (c["where"] is not null && !RecordFilter.IsWhere(c["where"])) errors.Add(new($"/counts/{i}/where", "wrong-type", "Def_Err_Type", RecordFilter.WhereShape));
                    continue;
                }
                if (related is null) { errors.Add(new($"/counts/{i}/entity", "unknown-entity", "Def_Err_UnknownEntity", "The related entity is not registered.")); continue; }
                if (fk is null || !related.Readable.Contains(fk)) errors.Add(new($"/counts/{i}/foreignKey", "not-readable", "Def_Err_NotReadable", $"'{fk}' is not a readable property of {related.Name}."));
                if (c["parentKey"] is JsonNode pk && (EntityJson.Str(pk) is not { } pkName || !EntityJson.Names(parameters["fields"]).Contains(pkName, StringComparer.Ordinal)))
                    errors.Add(new($"/counts/{i}/parentKey", "not-readable", "Def_Err_NotReadable", "The parent key is one of the fields of this data source."));
                // SCRUM-1051 (B10): the where of a count has the grammar of the grid where (operators, "none", "$now", "$user.*", a path, "$expr"); no "param:" (a count has no request to bind it from)
                if (c["where"] is JsonObject where) errors.AddRange(EntityFilters.Validate(related, where, $"/counts/{i}/where", catalog));
            }
        // SCRUM-1153: a column that joins the related child rows of each row into one text
        if (parameters["joins"] is { } joinsNode)
        {
            if (joinsNode is not JsonArray joins) errors.Add(new("/joins", "wrong-type", "Def_Err_Type", "joins is a list of { name, entity, foreignKey, where, sort, text, lookups, separator, limit }."));
            else for (var i = 0; i < joins.Count; i++) errors.AddRange(ValidateJoin(joins[i], $"/joins/{i}"));
        }
        if (parameters["lookups"] is JsonArray lookups)
            for (var i = 0; i < lookups.Count; i++)
            {
                if (lookups[i] is not JsonObject l) { errors.Add(new($"/lookups/{i}", "wrong-type", "Def_Err_Type", "A lookup is an object.")); continue; }
                var target = catalog.Get(EntityJson.Str(l["entity"]));
                var fk = EntityJson.Str(l["foreignKey"]);
                if (string.IsNullOrWhiteSpace(EntityJson.Str(l["name"]))) errors.Add(new($"/lookups/{i}/name", "required", "Def_Err_Required", "A lookup needs a name (the column key)."));
                if (target is null) { errors.Add(new($"/lookups/{i}/entity", "unknown-entity", "Def_Err_UnknownEntity", "The looked-up entity is not registered.")); continue; }
                // SCRUM-1250 (ERP round 1): "from" in place of foreignKey: the key is the text an earlier lookup of this list gave (a key the looked-up row holds), so a label is two rows away
                if (l["from"] is { } fromNode)
                {
                    if (fk is not null || EntityJson.Str(fromNode) is not { } from || !lookups.Take(i).OfType<JsonObject>().Any(e => EntityJson.Str(e["name"]) == from))
                        errors.Add(new($"/lookups/{i}/from", "unknown-field", "Def_Err_UnknownField", "from names an earlier lookup of this list (its text is the key of the row to label); it is given in place of foreignKey."));
                }
                else if (fk is null || !entity.Readable.Contains(fk)) errors.Add(new($"/lookups/{i}/foreignKey", "not-readable", "Def_Err_NotReadable", $"'{fk}' is not a readable property of {entity.Name}."));
                var label = EntityJson.Str(l["label"]);
                if (!EntityLabel.IsWellFormed(label) || EntityLabel.Fields(label).Any(f => !target.Readable.Contains(f)))
                    errors.Add(new($"/lookups/{i}/label", "not-readable", "Def_Err_NotReadable", $"'{label}' is not a readable property of {target.Name} or a template of readable properties ({{Code}} - {{Name}})."));
                if (l["labelAccess"] is { } access && EntityJson.Str(access) != "grid")   // SCRUM-1155
                    errors.Add(new($"/lookups/{i}/labelAccess", "wrong-type", "Def_Err_Type", "labelAccess is \"grid\": the label is read under the grid's permission."));
                if (l["labelFallback"] is JsonNode lf && (EntityJson.Str(lf) is not { } fallback || !target.Readable.Contains(fallback)))
                    errors.Add(new($"/lookups/{i}/labelFallback", "not-readable", "Def_Err_NotReadable", $"labelFallback must be a readable property of {target.Name}."));
            }
        // SCRUM-1054 (E2): a composed text column, from the fields of the row only
        if (parameters["labels"] is JsonArray labels)
            for (var i = 0; i < labels.Count; i++)
            {
                if (labels[i] is not JsonObject lb) { errors.Add(new($"/labels/{i}", "wrong-type", "Def_Err_Type", "A label column is an object { name, template }.")); continue; }
                if (string.IsNullOrWhiteSpace(EntityJson.Str(lb["name"]))) errors.Add(new($"/labels/{i}/name", "required", "Def_Err_Required", "A label column needs a name (the column key)."));
                var template = EntityJson.Str(lb["template"]);
                if (!EntityLabel.IsWellFormed(template) || EntityLabel.Fields(template).Any(f => !fields.Contains(f, StringComparer.Ordinal)))
                    errors.Add(new($"/labels/{i}/template", "not-exposed", "Def_Err_NotReadable", "The template names only fields of this data source ({FirstName} {LastName})."));
            }
        errors.AddRange(EntityGridColumns.Validate(parameters, fields, entity.KeyProperty));   // SCRUM-1250 (ERP round 1): overlaps
        // SCRUM-1146: text fields whose {{name}} tokens are filled from the definition's values (a template preview with sample values)
        if (parameters["template"] is { } templateNode) errors.AddRange(TextTemplate.Validate(templateNode, entity, fields));
        return errors;
    }

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        var entity = catalog.Get(request.Parameters.GetValueOrDefault("entity")) ?? throw new GridQueryException("unknown entity");
        using var scope = scopes.CreateScope();
        var readable = await GateAsync(scope.ServiceProvider, entity, request, ct) ?? throw new UnauthorizedAccessException();   // SCRUM-1283: the gate MayAsync asks
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var visible = await EntityRows.VisibleAsync(scope.ServiceProvider, db, entity, request.Roles, request.UserName, ct, catalog: catalog, purpose: request.Parameters.GetValueOrDefault("rows"));   // SCRUM-1154, SCRUM-1184
        string[] Names(string key) => (JsonNode.Parse(request.Parameters.GetValueOrDefault(key) ?? "[]") as JsonArray ?? []).Select(x => EntityJson.Str(x) ?? "").ToArray();
        var fields = Names("fields");
        var grid = request.Grid.Sort.Count == 0 && Names("sort").Length > 0
            ? request.Grid with { Sort = Names("sort").Select(s => new GridSort(EntityCatalog.Camel(s.TrimStart('-')), s.StartsWith('-'))).ToList() } : request.Grid;
        // SCRUM-1191 (E1): a parameter of the fixed where comes from the url equality filter of the same name ("f.documentId=eq:7" or "f.documentId=7"), which it consumes; a missing one reads no row
        var whereJson = request.Parameters.GetValueOrDefault("where");
        if (JsonNode.Parse(whereJson ?? "{}") is JsonObject paramWhere && EntityFilters.HasParam(paramWhere))
        {
            var consumed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var given = grid.Filters;
            var bound = EntityFilters.BindParams(paramWhere, name => { consumed.Add(name); return given.FirstOrDefault(f => f.Op is "eq" or "" && string.Equals(f.Field, name, StringComparison.OrdinalIgnoreCase))?.Value; });
            if (bound is null) return (Array.Empty<object>(), 0);
            whereJson = bound.ToJsonString();
            grid = grid with { Filters = given.Where(f => !(f.Op is "eq" or "" && consumed.Contains(f.Field))).ToList() };
        }
        // SCRUM-1250 (ERP round 1): whereUnless, after the parameters are bound (an optional parameter the request did not give has left its entry)
        whereJson = EntityWhereUnless.Apply(whereJson, request.Parameters.GetValueOrDefault(EntityWhereUnless.Key),
            name => request.Grid.Filters.FirstOrDefault(f => f.Op is "eq" or "" && string.Equals(f.Field, name, StringComparison.OrdinalIgnoreCase))?.Value);
        // SCRUM-1194: a value read through another entity (after the parameters, so its key is bound); none reads no row
        if (JsonNode.Parse(whereJson ?? "{}") is JsonObject lookupWhere && EntityFilters.HasLookup(lookupWhere))
        {
            var resolved = await EntityLookups.ResolveAsync(lookupWhere, scope.ServiceProvider, request.Roles, request.UserName, catalog, ct);
            if (resolved is null) return (Array.Empty<object>(), 0);
            whereJson = resolved.ToJsonString();
        }
        var method = typeof(EntityGridProvider).GetMethod(nameof(Query), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(entity.ClrType);
        var computed = (JsonNode.Parse(request.Parameters.GetValueOrDefault("computed") ?? "[]") as JsonArray ?? []).OfType<JsonObject>()
            .Select(c => (Name: EntityJson.Str(c["name"]) ?? "", Expression: EntityJson.Str(c["expression"]) ?? "", Sortable: c["sortable"] is JsonValue sv && sv.TryGetValue<bool>(out var sb) && sb))
            .Where(c => c.Name.Length > 0 && c.Expression.Length > 0).ToList();
        // SCRUM-1076 (B2): the cap and the order it is taken in (the definition's sort, then the key)
        var limit = int.TryParse(request.Parameters.GetValueOrDefault("limit"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var capRows) && capRows is >= 1 and <= EntityOptionsProvider.MaxRows ? capRows : (int?)null;
        var capSort = Names("sort").Select(s => new GridSort(EntityCatalog.Camel(s.TrimStart('-')), s.StartsWith('-'))).ToList();
        Task<(List<Dictionary<string, object?>> Items, int Total)> ReadAsync(GridRequest asked) => (Task<(List<Dictionary<string, object?>>, int)>)method.Invoke(null, [db, asked, fields, Names("search").ToHashSet(StringComparer.Ordinal), entity, whereJson, request.Parameters.GetValueOrDefault("presets"), Names("apply"), visible,
            catalog, readable, SignedInUser.From(scope.ServiceProvider, request.UserName), computed.Where(c => c.Sortable).Select(c => (c.Name, c.Expression)).ToList(), limit, capSort, ct])!;
        var (items, total) = await ReadAsync(grid);

        // related counts: one grouped query per count for the rows of this page only
        SignedInUser? countUser = null;
        if (JsonNode.Parse(request.Parameters.GetValueOrDefault("counts") ?? "[]") is JsonArray counts && counts.Count > 0 && items.Count > 0)
            foreach (var c in counts.OfType<JsonObject>())
            {
                if (EntityJson.Str(c["model"]) is { } countModel)
                {
                    // SCRUM-1250 (wave 2g): a count over the rows of a model, one grouped query for this page; the read permission of this source is its access (the rows are not scoped again)
                    var modelKey = EntityCatalog.Camel(EntityJson.Str(c["parentKey"]) ?? entity.KeyProperty);
                    var ids = items.Select(r => int.TryParse(EntityJson.Show(r[modelKey]), NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : (int?)null).Where(v => v.HasValue).Select(v => v!.Value).ToList();
                    var perKey = await scope.ServiceProvider.GetRequiredService<PEMS.Application.Interfaces.IRecordRows>().CountByAsync(countModel, EntityJson.Str(c["foreignKey"])!, ids, c["where"] as JsonObject, ct);
                    foreach (var row in items) row[EntityJson.Str(c["name"])!] = int.TryParse(EntityJson.Show(row[modelKey]), NumberStyles.None, CultureInfo.InvariantCulture, out var rowId) ? perKey.GetValueOrDefault(rowId) : null;
                    continue;
                }
                var related = catalog.Get(EntityJson.Str(c["entity"]))!;
                var relatedReadable = await EntityAccess.ReadableAsync(scope.ServiceProvider, related, request.Roles, ct);   // SCRUM-1171: the count reads its foreign key and where under the related entity's rights
                var countWhere = c["where"] as JsonObject;
                // SCRUM-1051 (B10): like the grid where, a path, a "none" test and "$expr" are not names of the entity ("$expr" reads only the readable fields); under a read grant a path or a
                // "none" test counts only when the reader may read what it goes through (CountNavigationsReadableAsync), else the column is empty
                if (relatedReadable is null
                    || !EntityAccess.Covers(relatedReadable, related, (countWhere?.Where(w => w.Key != EntityFilters.ComputedKey && !IsNavigation(w.Key, w.Value)).Select(w => w.Key) ?? []).Append(EntityJson.Str(c["foreignKey"])!))
                    || !ReferenceEquals(relatedReadable, related.Readable) && countWhere is not null && !await CountNavigationsReadableAsync(scope.ServiceProvider, related, relatedReadable, countWhere, request.Roles, ct))
                { foreach (var row in items) row[EntityJson.Str(c["name"])!] = null; continue; }
                var keyName = EntityCatalog.Camel(EntityJson.Str(c["parentKey"]) ?? entity.KeyProperty);   // SCRUM-932: a relation kept by another field (a name)
                var keys = items.Select(r => r[keyName]!).ToList();
                var cm = typeof(EntityGridProvider).GetMethod(nameof(Counts), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(related.ClrType);
                var relatedVisible = await EntityRows.VisibleAsync(scope.ServiceProvider, db, related, request.Roles, request.UserName, ct, catalog: catalog);
                var map = await (Task<Dictionary<string, int>>)cm.Invoke(null, [db, keys, EntityJson.Str(c["foreignKey"])!, countWhere, relatedVisible, related, catalog, relatedReadable, countUser ??= SignedInUser.From(scope.ServiceProvider, request.UserName), ct])!;
                foreach (var row in items) row[EntityJson.Str(c["name"])!] = map.GetValueOrDefault(EntityJson.Show(row[keyName]));
            }
        await Joins(scope.ServiceProvider, db, entity, request, items, ct);   // SCRUM-1153
        // lookups: the label of a related row (a department name for a department id), one query per lookup for the ids of this page
        if (JsonNode.Parse(request.Parameters.GetValueOrDefault("lookups") ?? "[]") is JsonArray lookups && lookups.Count > 0 && items.Count > 0)
            foreach (var l in lookups.OfType<JsonObject>())
            {
                var target = catalog.Get(EntityJson.Str(l["entity"]))!;
                var column = EntityJson.Str(l["name"])!;
                // SCRUM-1155: "labelAccess": "grid" reads only the label of the referenced rows under the grid's permission (the reader may read this list, not the related entity)
                var underGrid = EntityJson.Str(l["labelAccess"]) == "grid";
                var targetReadable = underGrid ? target.Readable : await EntityAccess.ReadableAsync(scope.ServiceProvider, target, request.Roles, ct);   // SCRUM-1171: the label under the target's rights (a grant may cover it)
                var label = EntityJson.Str(l["label"]) ?? ""; var fallback = EntityJson.Str(l["labelFallback"]);
                // SCRUM-1054: every property the label reads (a template's placeholders and the fallback) under the target's rights
                if (targetReadable is null || !EntityAccess.Covers(targetReadable, target, EntityLabel.Fields(label).Append(fallback ?? "").Where(f => f.Length > 0).DefaultIfEmpty(""))) { foreach (var row in items) row[column] = null; continue; }
                var chained = EntityJson.Str(l["from"]);   // SCRUM-1250 (ERP round 1): the key is the text of an earlier lookup column
                var fkName = chained ?? EntityCatalog.Camel(EntityJson.Str(l["foreignKey"])!);
                var ids = items.Select(r => r.GetValueOrDefault(fkName)).Where(v => v is not null && (chained is null || FitsKey(target, v))).Distinct().ToList();
                var lm = typeof(EntityGridProvider).GetMethod(nameof(LabelsOf), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(target.ClrType);
                var targetVisible = underGrid ? null : await EntityRows.VisibleAsync(scope.ServiceProvider, db, target, request.Roles, request.UserName, ct, catalog: catalog);
                var labels = await (Task<Dictionary<string, string>>)lm.Invoke(null, [db, ids!, target.KeyProperty, label, fallback, targetVisible, ct])!;
                foreach (var row in items) row[column] = row.GetValueOrDefault(fkName) is { } v ? labels.GetValueOrDefault(EntityJson.Show(v)) : null;
            }
        // SCRUM-1054 (E2): composed text columns from the row's own fields (already read and covered above)
        if (JsonNode.Parse(request.Parameters.GetValueOrDefault("labels") ?? "[]") is JsonArray labelColumns)
            foreach (var lb in labelColumns.OfType<JsonObject>())
            {
                var template = EntityJson.Str(lb["template"]) ?? "";
                foreach (var row in items) row[EntityJson.Str(lb["name"])!] = EntityLabel.Format(template, f => EntityJson.Show(row.GetValueOrDefault(EntityCatalog.Camel(f))));
            }
        // SCRUM-1146: the {{name}} tokens of the template fields, filled from the definition's values (fields already read and covered above)
        if (JsonNode.Parse(request.Parameters.GetValueOrDefault("template") ?? "null") is JsonObject textTemplate)
            foreach (var row in items) TextTemplate.Fill(textTemplate, row, request.Culture);
        // SCRUM-1250 (ERP round 1); SCRUM-1350: a rule that says "over": "all" also compares the rows of the list that are not on this page
        var overlaps = request.Parameters.GetValueOrDefault("overlaps");
        EntityGridColumns.Overlaps(overlaps, items, await EntityGridOverlaps.OthersAsync(overlaps, items, total, grid, EntityCatalog.Camel(entity.KeyProperty), async asked => (await ReadAsync(asked)).Items));
        // SCRUM-1250 (ERP round 1): the phase columns of the record each row belongs to; a computed column may read them
        var phase = JsonNode.Parse(request.Parameters.GetValueOrDefault(PhaseColumns.Property) ?? "null");
        await PhaseColumns.FillAsync(scope.ServiceProvider, phase, entity, items, request.Roles, request.Culture);
        var phaseColumns = PhaseColumns.Names(phase);
        // SCRUM-1177 (B9): computed columns, worked out per row of this page by the expression engine over the row's fields (already read and covered above), the values the rule
        // expressions see (numbers as numbers, dates as text); an expression that fails on a row leaves that cell empty
        // SCRUM-1250 (ERP round 1): a column that is not sortable reads the read-time columns of the row too (a lookup text, a count, an overlap), by the name the definition gave them
        var columnNames = EntityGridColumns.Names(request.Parameters).Concat(phaseColumns).ToList();
        foreach (var (name, expression, sortable) in computed)
        {
            CompiledExpression compiled;
            try { compiled = ExpressionCompiler.Compile(expression, sortable ? FieldRoots(entity.ClrType, fields) : ColumnRoots(entity.ClrType, fields, columnNames)); }
            catch (ExpressionException) { foreach (var row in items) row[name] = null; continue; }   // the catalog no longer has a field the definition was checked with
            var roots = compiled.Roots.Select(r => (Root: r, Key: fields.FirstOrDefault(f => string.Equals(f, r, StringComparison.OrdinalIgnoreCase)) is { } field
                ? EntityCatalog.Camel(field) : columnNames.First(c => string.Equals(c, r, StringComparison.OrdinalIgnoreCase)))).ToList();
            foreach (var row in items)
            {
                try
                {
                    var value = compiled.Evaluate(new ExpressionContext(roots.ToDictionary(r => r.Root, r => row.GetValueOrDefault(r.Key), StringComparer.Ordinal), DateTime.Today));
                    row[name] = value is System.Collections.IEnumerable and not string ? null : value;
                }
                catch (ExpressionException) { row[name] = null; }
            }
        }
        return (items.Cast<object>().ToList(), total);
    }

    /// <summary>SCRUM-1190: the related entity of a sort path <c>Reference.Field</c> (one hop, its key readable here, the field readable there); null when it is not one.</summary>
    internal static (EntityRegistration Related, string Field)? SortPath(EntityRegistration entity, string sort, EntityCatalog catalog)
    {
        var path = sort.TrimStart('-');
        var dot = path.IndexOf('.');
        if (dot <= 0 || dot == path.Length - 1 || path.IndexOf('.', dot + 1) >= 0) return null;
        var field = path[(dot + 1)..];
        return EntityFilters.Reference(entity, path[..dot], catalog, out _, out _) is { } related && related.Readable.Contains(field) && related.ClrType.GetProperty(field) is not null
            ? (related, field) : null;
    }

    /// <summary>SCRUM-1177 (B9): the names a computed column may read: the data source's fields, in any case.</summary>
    private static HashSet<string> FieldRoots(Type type, IEnumerable<string> fields, IEnumerable<string>? more = null) => new(fields.Where(f => type.GetProperty(f) is not null).Concat(more ?? []), StringComparer.OrdinalIgnoreCase);

    /// <summary>SCRUM-1250 (ERP round 1): the names a computed column that is not sortable may read: the fields and the read-time columns of the data source (<see cref="EntityGridColumns"/>).</summary>
    private static HashSet<string> ColumnRoots(Type type, IEnumerable<string> fields, IEnumerable<string> columns) => new(fields.Where(f => type.GetProperty(f) is not null).Concat(columns), StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// SCRUM-1177 (B9): a sortable computed column as a selector the database runs (<c>x =&gt; x.OnHandQuantity - x.ReservedQuantity</c>, see <see cref="CompiledExpression.ToLinq"/>); it gives what
    /// the expression engine gives over the same row. A part the database cannot run throws <see cref="ExpressionException"/> (<c>not-translatable</c>), as does an expression that gives nothing.
    /// </summary>
    private static LambdaExpression ComputedSelector(Type type, string expression, IEnumerable<string> fields)
    {
        var x = Expression.Parameter(type, "x");
        var map = new Dictionary<string, PropertyInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in fields) if (type.GetProperty(f) is { } pi) map.TryAdd(f, pi);
        var body = ExpressionCompiler.Compile(expression, new HashSet<string>(map.Keys, StringComparer.OrdinalIgnoreCase))
            .ToLinq(n => map.TryGetValue(n, out var pi) ? Expression.Property(x, pi) : null);
        if (body is ConstantExpression { Value: null }) throw new ExpressionException("type", "A sortable computed column gives a number, a text, true/false or a date.");
        return Expression.Lambda(body, x);
    }

    /// <summary>
    /// SCRUM-1171: the properties a grid request reads: its fields, search, fixed where and both sides of the presets it applies (a read grant must cover them all). SCRUM-1177: a path
    /// (<c>Crew.IsActive</c>) and a computed comparison (<c>$expr</c>) are not names of this entity; <see cref="EntityFilters.Apply{T}"/> holds them to the same readable set (a path is refused
    /// under a read grant, and the comparison reads only the granted fields).
    /// </summary>
    private static IEnumerable<string> Used(IReadOnlyDictionary<string, string?> parameters, string[] fields, string[] search, string[] apply)
    {
        var names = fields.Concat(search).ToList();
        if (JsonNode.Parse(parameters.GetValueOrDefault("where") ?? "{}") is JsonObject where)
            names.AddRange(EntityFilters.EntryNames(where).Where(k => k != EntityFilters.ComputedKey && !k.Contains('.')));   // SCRUM-1194: an OR group's entries
        names.AddRange(EntityWhereUnless.Names(parameters.GetValueOrDefault(EntityWhereUnless.Key)).Where(k => k != EntityFilters.ComputedKey && !k.Contains('.')));   // SCRUM-1250 (ERP round 1)
        if (apply.Length > 0 && JsonNode.Parse(parameters.GetValueOrDefault("presets") ?? "{}") is JsonObject presets)
            foreach (var name in apply)
                if (presets[name] is JsonObject preset) names.AddRange([EntityJson.Str(preset["left"]) ?? "", EntityJson.Str(preset["right"]) ?? ""]);
        return names;
    }

    /// <summary>SCRUM-1250 (ERP round 1): whether a text an earlier lookup gave reads as a key of <paramref name="target"/> (an empty or foreign text labels nothing).</summary>
    public static bool FitsKey(EntityRegistration target, object value)
    {
        var key = target.ClrType.GetProperty(target.KeyProperty)!.PropertyType;
        try { return value is not string { Length: 0 } && System.Convert.ChangeType(value, Nullable.GetUnderlyingType(key) ?? key, CultureInfo.InvariantCulture) is not null; }
        catch (Exception e) when (e is FormatException or InvalidCastException or OverflowException) { return false; }
    }

    internal static Task<Dictionary<string, string>> Labels<T>(PEMSDbContext db, List<object> ids, string keyProperty, string labelProperty, LambdaExpression? visible, CancellationToken ct) where T : class
        => LabelsOf<T>(db, ids, keyProperty, labelProperty, null, visible, ct);

    /// <summary>SCRUM-1054 (E2): the labels of the rows with these keys; <paramref name="label"/> is a property or an <see cref="EntityLabel"/> template, with an optional fallback property.</summary>
    internal static async Task<Dictionary<string, string>> LabelsOf<T>(PEMSDbContext db, List<object> ids, string keyProperty, string label, string? fallback, LambdaExpression? visible, CancellationToken ct) where T : class
    {
        var x = Expression.Parameter(typeof(T), "x");
        var key = typeof(T).GetProperty(keyProperty)!;
        var keyType = Nullable.GetUnderlyingType(key.PropertyType) ?? key.PropertyType;
        var list = (System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(keyType))!;
        foreach (var id in ids) list.Add(System.Convert.ChangeType(id, keyType, CultureInfo.InvariantCulture));
        Expression member = Expression.Property(x, key);
        if (key.PropertyType != keyType) member = Expression.Property(member, "Value");
        var predicate = Expression.Call(typeof(Enumerable), nameof(Enumerable.Contains), [keyType], Expression.Constant(list), member);
        var rows = await EntityRows.Of<T>(db, visible).Where(Expression.Lambda<Func<T, bool>>(predicate, x)).ToListAsync(ct);
        return rows.ToDictionary(r => EntityJson.Show(key.GetValue(r)), r => EntityLabel.Format(label, f => EntityJson.Show(typeof(T).GetProperty(f)!.GetValue(r)), fallback));
    }

    private static async Task<(List<Dictionary<string, object?>> Items, int Total)> Query<T>(PEMSDbContext db, GridRequest request, string[] fields, HashSet<string> search, EntityRegistration entity, string? whereJson, string? presetsJson, string[] apply, LambdaExpression? visible,
        EntityCatalog entities, IReadOnlySet<string> readable, SignedInUser user, IReadOnlyList<(string Name, string Expression)> sortableComputed, int? limit, IReadOnlyList<GridSort> capSort, CancellationToken ct) where T : class
    {
        var gridFields = new GridFields<T>();
        var add = typeof(GridFields<T>).GetMethod("Add")!;
        foreach (var name in fields.Append(entity.KeyProperty).Distinct())
        {
            var pi = typeof(T).GetProperty(name)!;
            var p = Expression.Parameter(typeof(T), "x");
            add.MakeGenericMethod(pi.PropertyType).Invoke(gridFields, [EntityCatalog.Camel(name), Expression.Lambda(Expression.Property(p, pi), p), search.Contains(name)]);
        }
        // SCRUM-1177 (B9): a sortable computed column is a column of the grid like a field (sort and filter run in the database)
        foreach (var (name, expression) in sortableComputed)
        {
            LambdaExpression selector;
            try { selector = ComputedSelector(typeof(T), expression, fields); }
            catch (ExpressionException e) { throw new GridQueryException($"The computed column \"{name}\" is refused ({e.Code}): {e.Message}"); }
            add.MakeGenericMethod(selector.ReturnType).Invoke(gridFields, [name, selector, false]);
        }
        // SCRUM-1190: a default sort through a reference is a sort-only column, x => x.Crew == null ? null : x.Crew.Name (checked in QueryAsync)
        foreach (var path in capSort.Select(c => c.Field).Where(f => f.Contains('.')).Distinct())
        {
            var dot = path.IndexOf('.');
            var nav = typeof(T).GetProperty(path[..dot], BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase)!;
            var field = nav.PropertyType.GetProperty(path[(dot + 1)..], BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase)!;
            var type = field.PropertyType.IsValueType && Nullable.GetUnderlyingType(field.PropertyType) is null ? typeof(Nullable<>).MakeGenericType(field.PropertyType) : field.PropertyType;
            var p = Expression.Parameter(typeof(T), "x");
            var parent = Expression.Property(p, nav);
            var body = Expression.Condition(Expression.Equal(parent, Expression.Constant(null, nav.PropertyType)), Expression.Constant(null, type), Expression.Convert(Expression.Property(parent, field), type));
            add.MakeGenericMethod(type).Invoke(gridFields, [path, Expression.Lambda(body, p), false]);
        }
        gridFields.TieBreak(EntityCatalog.Camel(entity.KeyProperty));
        IQueryable<T> query = EntityRows.Of<T>(db, visible);
        // fixed filters of the data source (where) and the presets it always applies (apply): both are definition data
        var x = Expression.Parameter(typeof(T), "x");
        Expression? fixedPredicate = null;
        var where = JsonNode.Parse(whereJson ?? "{}") as JsonObject;
        if (where is not null)
            foreach (var (name, v) in where.Where(w => !EntityFilters.IsFilterForm(w.Key, w.Value)))   // a plain value stays equality; the other forms go through EntityFilters below
            {
                var pi = typeof(T).GetProperty(name)!;
                var eq = Expression.Equal(Expression.Property(x, pi), Expression.Constant(EntityJson.Convert(pi.PropertyType, v), pi.PropertyType));
                fixedPredicate = fixedPredicate is null ? eq : Expression.AndAlso(fixedPredicate, eq);
            }
        if (apply.Length > 0 && JsonNode.Parse(presetsJson ?? "{}") is JsonObject presets)
            foreach (var name in apply)
            {
                var p = (JsonObject)presets[name]!;
                var left = typeof(T).GetProperty(EntityJson.Str(p["left"])!)!; var right = typeof(T).GetProperty(EntityJson.Str(p["right"])!)!;
                var common = typeof(Nullable<>).MakeGenericType(Nullable.GetUnderlyingType(left.PropertyType) ?? left.PropertyType);
                Expression l = Expression.Convert(Expression.Property(x, left), common), r = Expression.Convert(Expression.Property(x, right), common);
                Expression cmp = EntityJson.Str(p["op"]) switch { "lt" => Expression.LessThan(l, r), "lte" => Expression.LessThanOrEqual(l, r), "gt" => Expression.GreaterThan(l, r), "gte" => Expression.GreaterThanOrEqual(l, r), "eq" => Expression.Equal(l, r), _ => Expression.NotEqual(l, r) };
                // a missing value on either side never matches (SQL comparison semantics, made explicit)
                cmp = Expression.AndAlso(Expression.AndAlso(Expression.Property(l, "HasValue"), Expression.Property(r, "HasValue")), cmp);
                fixedPredicate = fixedPredicate is null ? cmp : Expression.AndAlso(fixedPredicate, cmp);
            }
        if (fixedPredicate is not null) query = query.Where(Expression.Lambda<Func<T, bool>>(fixedPredicate, x));
        // SCRUM-1177 (3c): operators, a path, the signed-in user's values and a computed comparison, over the user's readable set
        query = EntityFilters.Apply(query, entity, EntityFilters.FromWhere(where, user), entities, readable);
        // SCRUM-1076 (B2): limit keeps the first rows under the fixed where and the default sort; the user's filters, sort and paging work within them
        if (limit is int cap) query = query.ApplyGridSort(request with { Sort = capSort, Filters = [], Search = null }, gridFields).Take(cap);
        var total = await query.ApplyGridFilters(request, gridFields).CountAsync(ct);
        var rows = await query.ApplyGridFilters(request, gridFields).ApplyGridSort(request, gridFields).Paged(request).ToListAsync(ct);
        var props = fields.Append(entity.KeyProperty).Distinct().Select(f => (Name: EntityCatalog.Camel(f), Prop: typeof(T).GetProperty(f)!)).ToList();
        var items = rows.Select(r =>
        {
            var d = new Dictionary<string, object?>();
            foreach (var (name, prop) in props) d[name] = prop.GetValue(r) switch { DateTime dt => dt.ToString("s", CultureInfo.InvariantCulture), TimeSpan ts => ts.ToString("hh\\:mm", CultureInfo.InvariantCulture), Enum en => en.ToString(), var v => v };
            d.TryAdd("id", d[EntityCatalog.Camel(entity.KeyProperty)]);   // SCRUM-1350: the key under the name a record source gives it, so a pipeline joins both alike
            return d;
        }).ToList();
        return (items, total);
    }

    // a where entry that goes through a navigation: a path to a parent (Crew.IsActive) or a "none" test on a list (Submissions: { none: ... })
    private static bool IsNavigation(string name, JsonNode? node) => name.Contains('.') || node is JsonObject test && test.ContainsKey(EntityFilters.None);

    /// <summary>
    /// SCRUM-1051 (B10): B9's rule for a related label (SCRUM-1177), applied to the paths and "none" tests of a count's where under a read grant: the reader may use one when the key it goes
    /// through is in the grant and every related field it reads is covered by the related entity's own rights (its full read or its grant), and the related entity has no row scope. A path
    /// is one step (<c>Crew.IsActive</c>); the conditions of a "none" test are plain values or operators (no path, "none" or "$expr" inside), and the related rows' key back to this entity
    /// (<c>Review.OrderId</c>) is one of the fields it reads. Anything else is refused, as before.
    /// </summary>
    private async Task<bool> CountNavigationsReadableAsync(IServiceProvider services, EntityRegistration entity, IReadOnlySet<string> readable, JsonObject where, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        foreach (var (name, node) in where.Where(w => IsNavigation(w.Key, w.Value)))
        {
            EntityRegistration? target;
            IEnumerable<string> reads;
            if (name.Contains('.'))
            {
                var dot = name.IndexOf('.');
                var property = name[(dot + 1)..];
                target = EntityFilters.Reference(entity, name[..dot], catalog, out _, out var key);
                if (target is null || key is null || property.Contains('.') || property == EntityFilters.ComputedKey || node is JsonObject inner && inner.ContainsKey(EntityFilters.None) || !readable.Contains(key)) return false;
                reads = [property];
            }
            else
            {
                target = EntityFilters.ListOf(entity.ClrType, name, catalog);
                var back = target?.ClrType.GetProperties().Where(p => p.PropertyType == entity.ClrType).ToList();
                if (target is null || back is not { Count: 1 } || EntityFilters.Reference(target, back[0].Name, catalog, out _, out var key) is null || key is null) return false;
                var conditions = ((JsonObject)node!)[EntityFilters.None] as JsonObject;
                if (conditions is not null && conditions.Any(w => w.Key == EntityFilters.ComputedKey || IsNavigation(w.Key, w.Value))) return false;
                reads = (conditions?.Select(w => w.Key) ?? []).Append(key);
            }
            if (target.RowScope is not null) return false;   // a count never reads through related rows its reader may not see
            if (await EntityAccess.ReadableAsync(services, target, roles, ct) is not { } targetReadable || !EntityAccess.Covers(targetReadable, target, reads)) return false;
        }
        return true;
    }

    /// <summary>
    /// The number of related rows per key of the page, under the count's fixed <paramref name="where"/>: a plain value is equality, as before; SCRUM-1051 (B10) the other forms (operators, "none",
    /// "$now", "$user.*", a path, "$expr") go through <see cref="EntityFilters.Predicate{T}"/> over the user's readable set of the related entity, exactly as the grid where does.
    /// </summary>
    /// <summary>
    /// SCRUM-1153: one entry of <c>joins</c>: <c>{ "name": "members", "entity": "CrewMember", "foreignKey": "CrewId", "where": { "IsActive": true }, "sort": "-EmployeeId",
    /// "text": "{employee} ({role})", "lookups": [{ "name": "employee", "entity": "Employee", "foreignKey": "EmployeeId", "label": "{FirstName} {LastName}" }], "separator": ", ", "limit": 20 }</c>.
    /// The text is a readable property of the child or a template over its readable properties and the names of its own lookups.
    /// </summary>
    private IEnumerable<DefinitionFieldError> ValidateJoin(JsonNode? node, string at)
    {
        if (node is not JsonObject j) { yield return new(at, "wrong-type", "Def_Err_Type", "A join is an object."); yield break; }
        if (string.IsNullOrWhiteSpace(EntityJson.Str(j["name"]))) yield return new($"{at}/name", "required", "Def_Err_Required", "A join needs a name (the column key).");
        var child = catalog.Get(EntityJson.Str(j["entity"]));
        if (child is null) { yield return new($"{at}/entity", "unknown-entity", "Def_Err_UnknownEntity", "The child entity is not registered."); yield break; }
        var fk = EntityJson.Str(j["foreignKey"]);
        if (fk is null || !child.Readable.Contains(fk)) yield return new($"{at}/foreignKey", "not-readable", "Def_Err_NotReadable", $"'{fk}' is not a readable property of {child.Name}.");
        if (j["where"] is JsonObject where) foreach (var e in EntityFilters.Validate(child, where, $"{at}/where", catalog)) yield return e;
        if (j["sort"] is { } sort && (EntityJson.Str(sort) is not { Length: > 0 } sortText || !child.Readable.Contains(sortText.TrimStart('-')) || child.ClrType.GetProperty(sortText.TrimStart('-')) is null))
            yield return new($"{at}/sort", "not-readable", "Def_Err_NotReadable", $"sort is a readable property of {child.Name}, with - for descending.");
        if (j["separator"] is { } separator && EntityJson.Str(separator) is null) yield return new($"{at}/separator", "wrong-type", "Def_Err_Type", "separator is a text.");
        if (j["limit"] is { } limit && !(limit is JsonValue lv && lv.TryGetValue<int>(out var cap) && cap is >= 1 and <= MaxJoined))
            yield return new($"{at}/limit", "out-of-range", "Def_Err_Range", $"limit is a whole number from 1 to {MaxJoined}.");
        var names = new HashSet<string>(StringComparer.Ordinal);
        if (j["lookups"] is { } lookupsNode)
        {
            if (lookupsNode is not JsonArray lookups) { yield return new($"{at}/lookups", "wrong-type", "Def_Err_Type", "lookups is a list."); yield break; }
            for (var k = 0; k < lookups.Count; k++)
            {
                var la = $"{at}/lookups/{k}";
                if (lookups[k] is not JsonObject l) { yield return new(la, "wrong-type", "Def_Err_Type", "A lookup is an object."); continue; }
                if (EntityJson.Str(l["name"]) is not { Length: > 0 } name) yield return new($"{la}/name", "required", "Def_Err_Required", "A lookup needs a name (its token in the text).");
                else names.Add(name);
                var target = catalog.Get(EntityJson.Str(l["entity"]));
                if (target is null) { yield return new($"{la}/entity", "unknown-entity", "Def_Err_UnknownEntity", "The looked-up entity is not registered."); continue; }
                if (EntityJson.Str(l["foreignKey"]) is not { } lfk || !child.Readable.Contains(lfk)) yield return new($"{la}/foreignKey", "not-readable", "Def_Err_NotReadable", $"The foreign key is a readable property of {child.Name}.");
                var label = EntityJson.Str(l["label"]);
                if (!EntityLabel.IsWellFormed(label) || EntityLabel.Fields(label).Any(f => !target.Readable.Contains(f)))
                    yield return new($"{la}/label", "not-readable", "Def_Err_NotReadable", $"'{label}' is not a readable property of {target.Name} or a template of readable properties.");
            }
        }
        var text = EntityJson.Str(j["text"]);
        if (!EntityLabel.IsWellFormed(text) || EntityLabel.Fields(text).Any(f => !names.Contains(f) && !child.Readable.Contains(f)))
            yield return new($"{at}/text", "not-readable", "Def_Err_NotReadable", $"text is a readable property of {child.Name} or a template of its readable properties and lookup names.");
    }

    /// <summary>SCRUM-1153: the most child rows one joined cell lists.</summary>
    public const int MaxJoined = 100;

    /// <summary>SCRUM-1153: fills the joins of this page, one query per join (and one per lookup of a join) for all the page's rows; a join the reader may not read is null.</summary>
    private async Task Joins(IServiceProvider services, PEMSDbContext db, EntityRegistration entity, GridDataRequest request, List<Dictionary<string, object?>> items, CancellationToken ct)
    {
        if (JsonNode.Parse(request.Parameters.GetValueOrDefault("joins") ?? "[]") is not JsonArray joins || joins.Count == 0 || items.Count == 0) return;
        SignedInUser? user = null;
        foreach (var j in joins.OfType<JsonObject>())
        {
            var column = EntityJson.Str(j["name"])!;
            var child = catalog.Get(EntityJson.Str(j["entity"]))!;
            var fk = EntityJson.Str(j["foreignKey"])!;
            var where = j["where"] as JsonObject;
            var sort = EntityJson.Str(j["sort"]);
            var text = EntityJson.Str(j["text"])!;
            var lookups = (j["lookups"] as JsonArray ?? new JsonArray()).OfType<JsonObject>()
                .Select(l => (Name: EntityJson.Str(l["name"])!, Target: catalog.Get(EntityJson.Str(l["entity"]))!, ForeignKey: EntityJson.Str(l["foreignKey"])!, Label: EntityJson.Str(l["label"])!)).ToList();
            var childFields = EntityLabel.Fields(text).Where(f => lookups.All(l => l.Name != f)).ToList();
            var used = childFields.Concat(lookups.Select(l => l.ForeignKey)).Append(fk).Concat(sort is null ? Array.Empty<string>() : new[] { sort.TrimStart('-') })
                .Concat(where?.Where(w => w.Key != EntityFilters.ComputedKey && !IsNavigation(w.Key, w.Value)).Select(w => w.Key) ?? []).Distinct().ToList();
            var childReadable = await EntityAccess.ReadableAsync(services, child, request.Roles, ct);   // as counts: under the child's rights, a grant included
            var allowed = childReadable is not null && EntityAccess.Covers(childReadable, child, used)
                && (ReferenceEquals(childReadable, child.Readable) || where is null || await CountNavigationsReadableAsync(services, child, childReadable, where, request.Roles, ct));
            var labels = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
            List<Dictionary<string, object?>> rows = [];
            if (allowed)
            {
                var keyName = EntityCatalog.Camel(entity.KeyProperty);
                var visible = await EntityRows.VisibleAsync(services, db, child, request.Roles, request.UserName, ct, catalog: catalog);
                var cm = typeof(EntityGridProvider).GetMethod(nameof(Children), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(child.ClrType);
                rows = await (Task<List<Dictionary<string, object?>>>)cm.Invoke(null, [db, items.Select(r => r[keyName]!).ToList(), fk, where, visible, child, catalog, childReadable!,
                    user ??= SignedInUser.From(services, request.UserName), sort, used, ct])!;
                foreach (var l in lookups)
                {
                    var targetReadable = await EntityAccess.ReadableAsync(services, l.Target, request.Roles, ct);
                    if (targetReadable is null || !EntityAccess.Covers(targetReadable, l.Target, EntityLabel.Fields(l.Label))) { allowed = false; break; }
                    var ids = rows.Select(r => r.GetValueOrDefault(l.ForeignKey)).Where(v => v is not null).Distinct().ToList();
                    var lm = typeof(EntityGridProvider).GetMethod(nameof(LabelsOf), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(l.Target.ClrType);
                    var targetVisible = await EntityRows.VisibleAsync(services, db, l.Target, request.Roles, request.UserName, ct, catalog: catalog);
                    labels[l.Name] = await (Task<Dictionary<string, string>>)lm.Invoke(null, [db, ids!, l.Target.KeyProperty, l.Label, null, targetVisible, ct])!;
                }
            }
            if (!allowed) { foreach (var row in items) row[column] = null; continue; }
            var separator = EntityJson.Str(j["separator"]) ?? ", ";
            var limit = j["limit"] is JsonValue lv && lv.TryGetValue<int>(out var cap) ? cap : MaxJoined;
            var byParent = rows.GroupBy(r => EntityJson.Show(r[fk])).ToDictionary(g => g.Key, g => g.Take(limit).Select(r => EntityLabel.Format(text, f =>
                lookups.Any(l => l.Name == f) ? (r.GetValueOrDefault(lookups.First(l => l.Name == f).ForeignKey) is { } id ? labels[f].GetValueOrDefault(EntityJson.Show(id)) : null)
                : r.GetValueOrDefault(f) is { } v ? EntityJson.Show(v) : null)).Where(t => t.Length > 0).ToList());
            var parentKey = EntityCatalog.Camel(entity.KeyProperty);
            foreach (var row in items)
                row[column] = byParent.TryGetValue(EntityJson.Show(row[parentKey]), out var texts) && texts.Count > 0 ? string.Join(separator, texts) : null;
        }
    }

    /// <summary>SCRUM-1153: the child rows of the given parents that pass the join's where, in its sort (then the child key), as the named properties.</summary>
    private static async Task<List<Dictionary<string, object?>>> Children<T>(PEMSDbContext db, List<object> keys, string foreignKey, JsonObject? where, LambdaExpression? visible,
        EntityRegistration related, EntityCatalog catalog, IReadOnlySet<string> readable, SignedInUser user, string? sort, IReadOnlyList<string> properties, CancellationToken ct) where T : class
    {
        var (filter, _) = ChildFilter<T>(keys, foreignKey, where, related, catalog, readable, user);
        IQueryable<T> query = EntityRows.Of<T>(db, visible).Where(filter);
        var x = Expression.Parameter(typeof(T), "x");
        var first = Expression.Lambda(Expression.Property(x, string.IsNullOrEmpty(sort) ? related.KeyProperty : sort.TrimStart('-')), x);
        query = query.Provider.CreateQuery<T>(Expression.Call(typeof(Queryable), sort?.StartsWith('-') == true ? nameof(Queryable.OrderByDescending) : nameof(Queryable.OrderBy), [typeof(T), first.ReturnType], query.Expression, Expression.Quote(first)));
        var then = Expression.Lambda(Expression.Property(x, related.KeyProperty), x);
        query = query.Provider.CreateQuery<T>(Expression.Call(typeof(Queryable), nameof(Queryable.ThenBy), [typeof(T), then.ReturnType], query.Expression, Expression.Quote(then)));
        var props = properties.Select(p => typeof(T).GetProperty(p)!).ToList();
        return (await query.ToListAsync(ct)).Select(r => props.ToDictionary(p => p.Name, p => p.GetValue(r), StringComparer.Ordinal)).ToList();
    }

    /// <summary>
    /// The rows of <typeparamref name="T"/> whose <paramref name="foreignKey"/> is one of <paramref name="keys"/> and that pass the where (shared by counts and joins); <c>Member</c> is the foreign key.
    /// </summary>
    private static (Expression<Func<T, bool>> Filter, Expression<Func<T, object>> Member) ChildFilter<T>(List<object> keys, string foreignKey, JsonObject? where,
        EntityRegistration related, EntityCatalog catalog, IReadOnlySet<string> readable, SignedInUser user) where T : class
    {
        var x = Expression.Parameter(typeof(T), "x");
        var fk = typeof(T).GetProperty(foreignKey)!;
        var fkType = Nullable.GetUnderlyingType(fk.PropertyType) ?? fk.PropertyType;
        var list = (System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(fkType))!;
        foreach (var k in keys) list.Add(System.Convert.ChangeType(k, fkType, CultureInfo.InvariantCulture));
        Expression member = Expression.Property(x, fk);
        if (fk.PropertyType != fkType) member = Expression.Property(member, "Value");
        Expression predicate = Expression.Call(typeof(Enumerable), nameof(Enumerable.Contains), [fkType], Expression.Constant(list), member);
        if (fk.PropertyType != fkType) predicate = Expression.AndAlso(Expression.Property(Expression.Property(x, fk), "HasValue"), predicate);
        if (where is not null)
        {
            foreach (var (name, v) in where.Where(w => !EntityFilters.IsFilterForm(w.Key, w.Value)))
            {
                var pi = typeof(T).GetProperty(name)!;
                predicate = Expression.AndAlso(predicate, Expression.Equal(Expression.Property(x, pi), Expression.Constant(EntityJson.Convert(pi.PropertyType, v), pi.PropertyType)));
            }
            // a path and a "none" test were checked against the reader's rights by the caller (CountNavigationsReadableAsync), so they read under the registrations; the rest under the reader's set
            var filters = EntityFilters.FromWhere(where, user);
            var navigations = filters.Where(f => f.Op == EntityFilters.None || f.Field.Contains('.')).ToList();
            if (EntityFilters.Predicate<T>(related, navigations, catalog) is { } through)
                predicate = Expression.AndAlso(predicate, EntityFilters.Inline(through, x));
            if (EntityFilters.Predicate<T>(related, filters.Except(navigations).ToList(), catalog, readable) is { } filtered)
                predicate = Expression.AndAlso(predicate, EntityFilters.Inline(filtered, x));
        }
        return (Expression.Lambda<Func<T, bool>>(predicate, x), Expression.Lambda<Func<T, object>>(Expression.Convert(member, typeof(object)), x));
    }

    private static async Task<Dictionary<string, int>> Counts<T>(PEMSDbContext db, List<object> keys, string foreignKey, JsonObject? where, LambdaExpression? visible,
        EntityRegistration related, EntityCatalog catalog, IReadOnlySet<string> readable, SignedInUser user, CancellationToken ct) where T : class
    {
        var (filter, member) = ChildFilter<T>(keys, foreignKey, where, related, catalog, readable, user);   // SCRUM-1153: shared with joins
        var rows = await EntityRows.Of<T>(db, visible).Where(filter).Select(member).ToListAsync(ct);
        return rows.GroupBy(r => EntityJson.Show(r)).ToDictionary(g => g.Key, g => g.Count());
    }
}

/// <summary>
/// The options of a field from a registered entity: <c>{ "kind": "provider", "provider": "entity-options", "parameters": { "entity": "MaterialCategory", "value": "MaterialCategoryId", "label": "Name", "active": "IsActive" } }</c>.
/// SCRUM-1054: <c>label</c> may be an <see cref="EntityLabel"/> template (<c>"{Code} - {Name}"</c>) with an optional <c>labelFallback</c> property (E2); <c>where</c> is the entity grid's fixed
/// where (plain values are equality, the other forms go through <see cref="EntityFilters"/>), <c>orderBy</c> lists properties (<c>"-"</c> for descending; without it the options are ordered by
/// label) and <c>limit</c> caps the rows (1 to 5000; 2000 when not set) (E4). Every property named must be readable, and a read grant must cover it.
/// </summary>
public sealed class EntityOptionsProvider(IServiceScopeFactory scopes, EntityCatalog catalog) : IDataSourceProvider, IAccessGate<DataSourceRequest>
{
    /// <summary>
    /// SCRUM-1283: the rights part of the load that needs no row: a full read or a read grant that covers every property read (SCRUM-1054): the value, the plain placeholders of the label, the keys of
    /// its related placeholders, the fallback, active, a plain <paramref name="where"/> (its parameters bound) and the order; a path and a computed where are held by <see cref="EntityFilters"/>.
    /// SCRUM-1301: and the read of every lookup of the where (<see cref="EntityLookups.MayResolveAsync"/>). The load and <see cref="MayAsync"/> ask this one check.
    /// </summary>
    private async Task<bool> GateAsync(IServiceProvider services, IReadOnlySet<string> readable, EntityRegistration entity, DataSourceRequest request, JsonObject? where, CancellationToken ct)
    {
        var p = request.Parameters;
        var label = p.GetValueOrDefault("label") ?? "";
        var related = EntityLabel.Fields(label).Where(EntityLabel.IsRelated).Select(f => Related(entity, f, catalog)).ToList();
        if (related.Any(r => r is null)) return true;   // not set up: refused for the definition, not for the user
        IEnumerable<string?> used = [p.GetValueOrDefault("value"), .. EntityLabel.Fields(label).Where(f => !EntityLabel.IsRelated(f)), .. related.Select(r => r!.Value.Key), p.GetValueOrDefault("labelFallback"),
            p.GetValueOrDefault("active"), .. EntityFilters.EntryNames(where).Where(k => k != EntityFilters.ComputedKey && !k.Contains('.')), .. OrderBy(p.GetValueOrDefault("orderBy")).Select(o => o.TrimStart('-'))];
        if (!EntityAccess.Covers(readable, entity, used.OfType<string>().Where(u => u.Length > 0))) return false;
        return where is null || !EntityFilters.HasLookup(where) || await EntityLookups.MayResolveAsync(where, services, request.Roles, catalog, ct);
    }

    private static JsonObject? WhereOf(DataSourceRequest request) => JsonNode.Parse(request.Parameters.GetValueOrDefault("where") ?? "{}") as JsonObject;

    /// <summary>SCRUM-1250 (E6b): the parameters that name the model and its lookup field whose choices these are (<c>"labelWith": "model"</c>, <see cref="ModelLabelWith"/>).</summary>
    public const string ModelParameter = "model", FieldParameter = "field";

    /// <summary>
    /// SCRUM-1250 (E6b): what a reader may read through the model the parameters name: the entity's key, the field's targetLabel and the active property, when the model's lookup field asks
    /// for <c>"labelWith": "model"</c>, points to this entity, the request's value is the key and its label the targetLabel, and the reader may read the model. Null otherwise (the entity's
    /// own rights decide). Nothing else of the entity is covered, so a where, an order or a fallback on another property is refused by the gate as before.
    /// </summary>
    private static async Task<IReadOnlySet<string>?> ThroughModelAsync(IServiceProvider services, EntityRegistration entity, DataSourceRequest request, CancellationToken ct)
    {
        var p = request.Parameters;
        if (p.GetValueOrDefault(ModelParameter) is not { Length: > 0 } modelKey || p.GetValueOrDefault(FieldParameter) is not { Length: > 0 } fieldName) return null;
        if (await services.GetRequiredService<RecordTypeRegistry>().GetAsync(modelKey, ct) is not { IsModel: true } model) return null;
        var label = p.GetValueOrDefault("label") ?? "";
        if (!ModelLabelWith.Covers(model.Field(fieldName), entity.Name, label) || p.GetValueOrDefault("value") != entity.KeyProperty) return null;
        if (!await RecordAccess.CanReadAsync(services, model, request.Roles, ct)) return null;
        return ThroughModel(entity.KeyProperty, label, p.GetValueOrDefault("active"));
    }

    /// <summary>What a reader of the model reads of the entity: its key, the label (SCRUM-1250, wave 2, Tasks: and each plain property of a label template such as
    /// <c>"{FirstName} {LastName}"</c>, which the gate asks one by one) and the active property.</summary>
    public static IReadOnlySet<string> ThroughModel(string keyProperty, string label, string? active)
    {
        var through = new HashSet<string>(StringComparer.Ordinal) { keyProperty, label };
        through.UnionWith(EntityLabel.Fields(label).Where(f => !EntityLabel.IsRelated(f)));
        if (active is { Length: > 0 }) through.Add(active);
        return through;
    }

    /// <summary>SCRUM-1250 (E6b): the properties the reader may read: through the model when the parameters ask for it and it applies, else the entity's own rights (SCRUM-1171).</summary>
    private static async Task<IReadOnlySet<string>?> ReadableAsync(IServiceProvider services, EntityRegistration entity, DataSourceRequest request, CancellationToken ct)
        => await ThroughModelAsync(services, entity, request, ct) ?? await EntityAccess.ReadableAsync(services, entity, request.Roles, ct);

    public async Task<bool> MayAsync(DataSourceRequest request, CancellationToken ct)
    {
        if (catalog.Get(request.Parameters.GetValueOrDefault("entity")) is not { } entity) return true;
        using var scope = scopes.CreateScope();
        if (await ReadableAsync(scope.ServiceProvider, entity, request, ct) is not { } readable) return false;
        try { return await GateAsync(scope.ServiceProvider, readable, entity, request, EntityFilters.BindForRights(WhereOf(request), name => request.Query?.GetValueOrDefault(name)), ct); }
        catch (System.Text.Json.JsonException) { return true; }   // a malformed definition: refused for that, not for the user
    }

    public string Key => "entity-options";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var entity = catalog.Get(EntityJson.Str(parameters?["entity"]));
        if (entity is null) return [new("/entity", "unknown-entity", "Def_Err_UnknownEntity", $"parameters.entity must be one of: {string.Join(", ", catalog.Names)}.")];
        var errors = new List<DefinitionFieldError>();
        if (EntityRows.CheckPurpose(entity, parameters!["rows"]) is { } wrongRows) errors.Add(wrongRows);   // SCRUM-1184
        if (!entity.Readable.Contains(EntityJson.Str(parameters!["value"]) ?? "")) errors.Add(new("/value", "not-readable", "Def_Err_NotReadable", $"parameters.value must be a readable property of {entity.Name}."));
        var label = EntityJson.Str(parameters["label"]);
        if (!EntityLabel.IsWellFormed(label) || EntityLabel.Fields(label).Any(f => EntityLabel.IsRelated(f) ? Related(entity, f, catalog) is null : !entity.Readable.Contains(f)))
            errors.Add(new("/label", "not-readable", "Def_Err_NotReadable", $"parameters.label must be a readable property of {entity.Name} or a template of readable properties ({{Code}} - {{Name}}); a placeholder may name a readable property of a related row, one reference away, whose entity has no row scope ({{Discipline.Name}})."));
        if (parameters["labelFallback"] is JsonNode lf && (EntityJson.Str(lf) is not { } fallback || !entity.Readable.Contains(fallback)))
            errors.Add(new("/labelFallback", "not-readable", "Def_Err_NotReadable", $"parameters.labelFallback must be a readable property of {entity.Name}."));
        if (parameters["active"] is not null && entity.ClrType.GetProperty(EntityJson.Str(parameters["active"]) ?? "")?.PropertyType != typeof(bool)) errors.Add(new("/active", "not-bool", "Def_Err_Type", "parameters.active must be a bool property."));
        // SCRUM-1054 (E4): the grid's fixed where, an order and a cap
        if (parameters["where"] is { } where)
        {
            if (where is JsonObject w) errors.AddRange(EntityFilters.Validate(entity, w, "/where", catalog, allowParams: true));   // SCRUM-1191: param:<name> from the field's optionsArgs
            else errors.Add(new("/where", "wrong-type", "Def_Err_Type", "parameters.where is an object (the entity grid's where)."));
        }
        if (parameters["orderBy"] is { } orderBy)
        {
            IReadOnlyList<string> names = orderBy is JsonArray ? EntityJson.Names(orderBy) : EntityJson.Str(orderBy) is { } one ? [one] : [];
            if (names.Count == 0) errors.Add(new("/orderBy", "wrong-type", "Def_Err_Type", "parameters.orderBy is a property or a list of properties (\"-\" for descending)."));
            foreach (var n in names)
                if (!entity.Readable.Contains(n.TrimStart('-')) || !EntityJson.Supported(entity.ClrType.GetProperty(n.TrimStart('-'))?.PropertyType ?? typeof(object)))
                    errors.Add(new("/orderBy", "not-readable", "Def_Err_NotReadable", $"'{n}' is not a readable property of {entity.Name}."));
        }
        if (parameters["limit"] is { } limit && !(limit is JsonValue lv && lv.TryGetValue<int>(out var max) && max is >= 1 and <= MaxRows))
            errors.Add(new("/limit", "wrong-type", "Def_Err_Type", $"parameters.limit is a whole number from 1 to {MaxRows}."));
        // SCRUM-1250 (E6b): model and field come together: the model (module.model) and its lookup field that reads its label with the model's right
        if ((parameters[ModelParameter] is null) != (parameters[FieldParameter] is null)
            || parameters[ModelParameter] is { } throughModel && (!RecordSql.IsModelKey(EntityJson.Str(throughModel) ?? "", out _, out _) || !Slug.IsValid(EntityJson.Str(parameters[FieldParameter]))))
            errors.Add(new("/" + ModelParameter, "wrong-type", "Def_Err_Type", "parameters.model (module.model) and parameters.field (its lookup field with labelWith model) come together."));
        // SCRUM-1250 (wave 2, P7): fixed options before the rows, and the rows that have a row of another model (or entity) left out; the match is to the value of the options
        OptionInputs.CheckFirst(parameters, errors);
        OptionInputs.CheckExclude(parameters, errors, single: true, ownValue: EntityJson.Str(parameters["value"]));
        OptionInputs.CheckOnly(parameters, errors, n => entity.ClrType.GetProperty(n) is { } pi && EntityJson.Supported(pi.PropertyType));   // SCRUM-1250 (wave 2d)
        OptionInputs.CheckKeepCurrent(parameters, errors);
        return errors;
    }

    /// <summary>
    /// SCRUM-1250 (wave 2, P7): the option values <c>exclude</c> leaves out: the values of its member field over the member rows that hold its where (<c>param:name</c> from the request).
    /// Empty without an exclude; null when a required parameter is missing or the exclude is not set up (no option is offered then, fail closed).
    /// </summary>
    internal static async Task<IReadOnlySet<string>?> ExcludedAsync(PEMSDbContext db, DataSourceRequest request, CancellationToken ct)
    {
        if (request.Parameters.GetValueOrDefault("exclude") is not { } json) return new HashSet<string>(StringComparer.Ordinal);
        return JsonNode.Parse(json) is JsonObject exclude ? await MemberValuesAsync(db, request, exclude, ct) : null;
    }

    /// <summary>The distinct member values of one set (<c>exclude</c>, or a set of <c>only</c>) with its where bound from the request; null when a parameter is missing or the set is not set up.</summary>
    private static async Task<IReadOnlySet<string>?> MemberValuesAsync(PEMSDbContext db, DataSourceRequest request, JsonObject set, CancellationToken ct)
    {
        if (set["where"] is JsonObject where && EntityFilters.HasParam(where))
        {
            if (EntityFilters.BindParams(where, name => request.Query?.GetValueOrDefault(name)) is not { } bound) return null;
            set = new JsonObject(set.Where(p => p.Key != "where").Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone()))) { ["where"] = bound };
        }
        var parameters = new List<object?>();
        if (RecordWhere.MemberValuesSql(set, v => { parameters.Add(v); return "@p" + (parameters.Count - 1).ToString(CultureInfo.InvariantCulture); }) is not { } sql) return null;
        return (await RecordDb.RowsAsync(db, sql, parameters, ["v"], ct)).Select(r => EntityJson.Show(r["v"])).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// SCRUM-1250 (wave 2d): the where with the <c>only</c> restriction put in (see <see cref="OptionInputs"/>) and the properties its sets match (the engine adds them, so they need no read right of
    /// the reader: they only filter). Without <c>only</c>, or while its <c>when</c> parameter is not given, the where as it was; null when no row can pass.
    /// </summary>
    internal static async Task<(JsonObject? Where, IReadOnlySet<string> Owns, bool Open)> OnlyAsync(PEMSDbContext db, DataSourceRequest request, JsonObject? where, CancellationToken ct)
    {
        var none = new HashSet<string>(StringComparer.Ordinal);
        if (request.Parameters.GetValueOrDefault("only") is not { } json || JsonNode.Parse(json) is not JsonObject only || only["any"] is not JsonArray any) return (where, none, true);
        if (EntityJson.Str(only["when"]) is { } when && string.IsNullOrWhiteSpace(request.Query?.GetValueOrDefault(when))) return (where, none, true);
        var branches = new List<JsonObject>();
        var owns = new HashSet<string>(StringComparer.Ordinal);
        foreach (var set in any.OfType<JsonObject>())
        {
            if (set["match"] is not JsonObject { Count: 1 } match || EntityJson.Str(match.First().Value) is not { } own) return (null, none, false);
            owns.Add(own);
            if (await MemberValuesAsync(db, request, set, ct) is not { } values) return (null, none, false);
            if (values.Count > 0) branches.Add(OptionInputs.InBranch(own, values));
        }
        return (OptionInputs.WithBranches(where, branches), owns, false);
    }

    /// <summary>
    /// SCRUM-1250 (wave 2d): the option of <c>keepCurrent</c>: the value the stored row (the model's field, the row of the request's id) holds, when the options left it out, read with its label (the
    /// name with the suffix); the options as they were when there is no such row, no value or the value is among them.
    /// </summary>
    private static async Task<IReadOnlyList<FieldOption>> KeepCurrentAsync(PEMSDbContext db, DataSourceRequest request, IReadOnlyList<FieldOption> options, Func<JsonObject, Task<IReadOnlyList<FieldOption>>> read, CancellationToken ct)
    {
        if (request.Parameters.GetValueOrDefault("keepCurrent") is not { } json || JsonNode.Parse(json) is not JsonObject keep) return options;
        var id = EntityJson.Str(keep["id"]) is { } named && named.StartsWith("param:", StringComparison.Ordinal) ? request.Query?.GetValueOrDefault(named[6..]) : null;
        if (!int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var rowId)
            || ModelAdoptions.TableOf(request.Parameters.GetValueOrDefault(ModelParameter)) is not { } table
            || request.Parameters.GetValueOrDefault(FieldParameter) is not { } field || !table.Columns.TryGetValue(field, out var column) || !table.Columns.TryGetValue("id", out var key)) return options;
        var rows = await RecordDb.RowsAsync(db, $"SELECT {column} FROM {table.Table} WHERE {key} = @p0;", new List<object?> { rowId }, ["v"], ct);
        if (rows.Count != 1 || rows[0]["v"] is null or DBNull || EntityJson.Show(rows[0]["v"]) is not { Length: > 0 } current || options.Any(o => o.Value == current)) return options;
        var found = await read(new JsonObject { [request.Parameters.GetValueOrDefault("value")!] = current });
        if (found.Count == 0) return options;
        var suffix = keep["suffix"]?.Deserialize<TranslatableText>(PemsJson.Options) ?? TranslatableText.Empty;
        return [.. options, new FieldOption { Value = current, Label = OptionInputs.Marked(found[0].Label.ToString(), suffix) }];
    }

    public async Task<IReadOnlyList<FieldOption>> LoadAsync(DataSourceRequest request, CancellationToken ct)
    {
        var entity = catalog.Get(request.Parameters.GetValueOrDefault("entity")) ?? throw new InvalidOperationException("unknown entity");
        using var scope = scopes.CreateScope();
        var readable = await ReadableAsync(scope.ServiceProvider, entity, request, ct);   // SCRUM-1171: the full read or a read grant that covers value, label and active; SCRUM-1250 (E6b): or the model's
        if (readable is null) return [];
        var p = request.Parameters;
        var label = p.GetValueOrDefault("label") ?? "";
        // SCRUM-1177 (B9): a related placeholder ({Discipline.Name}) reads the reference's key here (a read grant must hold it, like any other property) and the related property under the
        // related entity's own rights (its full read or a grant); a part the reader may not see is left empty and drops with the text that joins it
        var related = EntityLabel.Fields(label).Where(EntityLabel.IsRelated).Select(f => (Field: f, Reference: Related(entity, f, catalog))).ToList();
        if (related.Any(r => r.Reference is null)) return [];   // the catalog no longer has the reference the definition was checked with
        var where = WhereOf(request);
        // SCRUM-1191 (E1): a parameter of the where comes from the request's query (the form field's optionsArgs, as operation-options reads param:); a missing one gives no option
        if (EntityFilters.HasParam(where) && (where = EntityFilters.BindParams(where, name => request.Query?.GetValueOrDefault(name))) is null) return [];
        if (!await GateAsync(scope.ServiceProvider, readable, entity, request, where, ct)) return [];   // SCRUM-1054, SCRUM-1283: the gate MayAsync asks, with the where this request binds
        if (EntityFilters.HasLookup(where) && (where = await EntityLookups.ResolveAsync(where!, scope.ServiceProvider, request.Roles, request.UserName, catalog, ct)) is null) return [];   // SCRUM-1194
        var orderBy = OrderBy(p.GetValueOrDefault("orderBy"));
        var limit = int.TryParse(p.GetValueOrDefault("limit"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var cap) && cap is >= 1 and <= MaxRows ? cap : DefaultRows;
        var shown = new Dictionary<string, (PropertyInfo Navigation, PropertyInfo Property)>(StringComparer.Ordinal);
        foreach (var (field, reference) in related)
        {
            var (target, navigation, _, property) = reference!.Value;
            var targetReadable = await EntityAccess.ReadableAsync(scope.ServiceProvider, target, request.Roles, ct);
            if (targetReadable is not null && EntityAccess.Covers(targetReadable, target, [property])) shown[field] = (navigation, target.ClrType.GetProperty(property)!);
        }
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var visible = await EntityRows.VisibleAsync(scope.ServiceProvider, db, entity, request.Roles, request.UserName, ct, catalog: catalog, purpose: p.GetValueOrDefault("rows"));   // SCRUM-1154, SCRUM-1184
        var method = typeof(EntityOptionsProvider).GetMethod(nameof(Load), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(entity.ClrType);
        try
        {
            // SCRUM-1250 (wave 2d): only puts the sets' branches into the where; their properties only filter, so the reader's read set is widened by them for this read
            var (restricted, owns, _) = await OnlyAsync(db, request, where, ct);
            if (request.Parameters.GetValueOrDefault("only") is not null && restricted is null) return [];
            var read = owns.Count == 0 ? readable : new HashSet<string>(readable.Concat(owns), StringComparer.Ordinal);
            Task<IReadOnlyList<FieldOption>> Read(JsonObject? whereOf, string? active, IReadOnlySet<string> allowed, int take)
                => (Task<IReadOnlyList<FieldOption>>)method.Invoke(null, [db, entity, p.GetValueOrDefault("value")!, label, p.GetValueOrDefault("labelFallback"), active, whereOf, orderBy, take,
                    visible, catalog, allowed, SignedInUser.From(scope.ServiceProvider, request.UserName), shown, ct])!;
            var options = await Read(restricted, p.GetValueOrDefault("active"), read, limit);
            // SCRUM-1250 (wave 2, P7): without the inputs the options are returned as they were read
            if (p.GetValueOrDefault("exclude") is null && p.GetValueOrDefault("first") is null && p.GetValueOrDefault("keepCurrent") is null) return options;
            if (await ExcludedAsync(db, request, ct) is not { } excluded) return [];
            if (excluded.Count > 0) options = options.Where(o => !excluded.Contains(o.Value)).ToList();
            options = await KeepCurrentAsync(db, request, options, one => Read(one, null, new HashSet<string>(readable.Append(p.GetValueOrDefault("value")!), StringComparer.Ordinal), 1), ct);
            return OptionInputs.WithFirst(p.GetValueOrDefault("first"), options);
        }
        catch (GridQueryException) { return []; }   // a where the reader's rights refuse (a path under a read grant): no options, as for an uncovered field
    }

    /// <summary>The highest <c>limit</c> a definition may set, for options and for the entity grid (SCRUM-1076: 5000, so a list that had a cap of 3000 keeps it).</summary>
    public const int MaxRows = 5000;

    /// <summary>The most options one list returns when the definition sets no <c>limit</c>.</summary>
    public const int DefaultRows = 2000;

    private static string[] OrderBy(string? orderBy)
        => string.IsNullOrWhiteSpace(orderBy) ? [] : orderBy.TrimStart().StartsWith('[') ? EntityJson.Names(JsonNode.Parse(orderBy)).Where(n => n.Length > 0).ToArray() : [orderBy];

    /// <summary>
    /// SCRUM-1177 (B9): what a related placeholder (<c>Discipline.Name</c>) reads: the related entity, the reference, the key it goes through and the property; null when the first part is not a
    /// reference to a registered entity whose key is readable here (<see cref="EntityFilters.Reference"/>), the property is not readable there, or the related entity has a row scope (a label
    /// never shows a related row its reader may not see).
    /// </summary>
    private static (EntityRegistration Target, PropertyInfo Navigation, string Key, string Property)? Related(EntityRegistration entity, string field, EntityCatalog catalog)
    {
        var dot = field.IndexOf('.');
        var target = EntityFilters.Reference(entity, field[..dot], catalog, out var navigation, out var key);
        var property = field[(dot + 1)..];
        return target is null || navigation is null || key is null || target.RowScope is not null || !target.Readable.Contains(property) ? null : (target, navigation, key, property);
    }

    private static async Task<IReadOnlyList<FieldOption>> Load<T>(PEMSDbContext db, EntityRegistration entity, string value, string label, string? fallback, string? active, JsonObject? where, string[] orderBy, int limit,
        LambdaExpression? visible, EntityCatalog entities, IReadOnlySet<string> readable, SignedInUser user, IReadOnlyDictionary<string, (PropertyInfo Navigation, PropertyInfo Property)> shown,
        CancellationToken ct) where T : class
    {
        IQueryable<T> query = EntityRows.Of<T>(db, visible);
        foreach (var navigation in shown.Values.Select(s => s.Navigation.Name).Distinct(StringComparer.Ordinal)) query = query.Include(navigation);   // SCRUM-1177 (B9): the related rows a label reads
        var x = Expression.Parameter(typeof(T), "x");
        if (!string.IsNullOrEmpty(active))
            query = query.Where(Expression.Lambda<Func<T, bool>>(Expression.Property(x, active), x));
        // SCRUM-1054 (E4): the grid's fixed where: a plain value is equality, the other forms (operators, a path, the signed-in user's values, a computed comparison) go through EntityFilters
        if (where is not null)
        {
            foreach (var (name, v) in where.Where(w => !EntityFilters.IsFilterForm(w.Key, w.Value)))
            {
                var pi = typeof(T).GetProperty(name)!;
                query = query.Where(Expression.Lambda<Func<T, bool>>(Expression.Equal(Expression.Property(x, pi), Expression.Constant(EntityJson.Convert(pi.PropertyType, v), pi.PropertyType)), x));
            }
            query = EntityFilters.Apply(query, entity, EntityFilters.FromWhere(where, user), entities, readable);
        }
        IOrderedQueryable<T>? ordered = null;
        foreach (var o in orderBy)
        {
            var pi = typeof(T).GetProperty(o.TrimStart('-'))!;
            var key = Expression.Lambda(Expression.Property(x, pi), x);
            var name = (ordered is null ? nameof(Queryable.OrderBy) : nameof(Queryable.ThenBy)) + (o.StartsWith('-') ? "Descending" : "");
            ordered = (IOrderedQueryable<T>)typeof(Queryable).GetMethods().Single(m => m.Name == name && m.GetParameters().Length == 2).MakeGenericMethod(typeof(T), pi.PropertyType).Invoke(null, [ordered ?? query, key])!;
        }
        var vp = typeof(T).GetProperty(value)!;
        var rows = await (ordered ?? query).Take(limit).ToListAsync(ct);
        string? Text(T r, string f) => !EntityLabel.IsRelated(f) ? System.Convert.ToString(typeof(T).GetProperty(f)!.GetValue(r), CultureInfo.InvariantCulture)
            : shown.TryGetValue(f, out var s) && s.Navigation.GetValue(r) is { } parent ? System.Convert.ToString(s.Property.GetValue(parent), CultureInfo.InvariantCulture) : null;
        var options = rows.Select(r => new FieldOption { Value = System.Convert.ToString(vp.GetValue(r), CultureInfo.InvariantCulture) ?? "", Label = TranslatableText.Literal(EntityLabel.Format(label, f => Text(r, f), fallback)) });
        // without an order of the definition the options read by label, as before
        return ordered is null ? options.OrderBy(o => o.Label.ToString(), StringComparer.CurrentCultureIgnoreCase).ToList() : options.ToList();
    }
}

/// <summary>Loads the current values of one row for an edit form: the form's action names the entity and maps form fields to properties; the values come back by form field name.</summary>
public sealed class EntityRecordLoader(IServiceScopeFactory scopes, EntityCatalog catalog, OperationReader? operations = null, RecordFormLoader? recordForms = null)
{
    /// <summary>Null when the row does not exist or the user may not read it (SCRUM-1154: also a row outside the entity's row scope for <paramref name="userName"/>).</summary>
    public async Task<IReadOnlyDictionary<string, string?>?> LoadAsync(JsonObject? actionParameters, string id, IReadOnlyCollection<string> roles, CancellationToken ct, string? userName = null)
    {
        // an operation-backed action (operation.invoke) names its source in "load": { entity, map, defaults } (SCRUM-645); an entity action names it at the top
        var source = actionParameters?["load"] as JsonObject ?? actionParameters;
        if (source?["operation"] is JsonObject loadOp && operations is not null)
        {
            // SCRUM-782: the values of the form come from a read operation of a service (its first row); the form id is the parameter param:id
            var read = new Dictionary<string, string?> { ["model"] = EntityJson.Str(loadOp["model"]), ["action"] = EntityJson.Str(loadOp["action"]), ["args"] = (loadOp["args"] as JsonObject)?.ToJsonString() };
            var rows = await operations.ReadAsync(read, "en", roles, null, ct, new Dictionary<string, string?> { ["id"] = id });
            if (rows is null || rows.Count == 0) return null;
            return rows[0].ToDictionary(kv => kv.Key, kv => kv.Value is bool flag ? (flag ? "true" : "false") : (string?)System.Convert.ToString(kv.Value, System.Globalization.CultureInfo.InvariantCulture), StringComparer.Ordinal);
        }
        // SCRUM-34: a record type of a module (ADR-0017) is loaded by the record engine with the same map
        if (EntityJson.Str(source?["recordType"]) is not null) return recordForms is null ? null : await recordForms.LoadAsync(source!, id, roles, ct);
        var entity = catalog.Get(EntityJson.Str(source?["entity"]));
        if (entity is null || source!["map"] is not JsonObject map) return null;
        using var scope = scopes.CreateScope();
        var readable = await EntityAccess.ReadableAsync(scope.ServiceProvider, entity, roles, ct);   // SCRUM-1171: a read grant loads only the fields it covers
        if (readable is null || !EntityAccess.Covers(readable, entity, map.Select(m => EntityJson.Str(m.Value) ?? ""))) return null;
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var visible = await EntityRows.VisibleAsync(scope.ServiceProvider, db, entity, roles, userName, ct, catalog: catalog, purpose: EntityJson.Str(source["rows"]));   // SCRUM-1154; SCRUM-1184: the form loads only a row its action may write
        var method = typeof(EntityRecordLoader).GetMethod(nameof(Find), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(entity.ClrType);
        var row = await (Task<object?>)method.Invoke(null, [db, entity.KeyProperty, id, visible, ct])!;
        // a settings row that does not exist yet (created on first save) shows the defaults of the definition
        if (row is null && source["defaults"] is JsonObject defaults) return map.ToDictionary(m => m.Key, m => defaults[m.Key] is { } d && !EntityFilters.IsUserValue(d) ? EntityJson.Show(EntityJson.Convert(typeof(string), d)) : null, StringComparer.Ordinal);   // SCRUM-1064: a user value is resolved on the write, never shown
        if (row is null) return null;
        return map.ToDictionary(m => m.Key, m => (string?)EntityJson.Show(entity.ClrType.GetProperty(EntityJson.Str(m.Value)!)!.GetValue(row)), StringComparer.Ordinal);
    }

    private static async Task<object?> Find<T>(PEMSDbContext db, string keyProperty, string id, LambdaExpression? visible, CancellationToken ct) where T : class
    {
        if (!EntityJson.Supported(typeof(T).GetProperty(keyProperty)!.PropertyType) || EntityJson.Convert(typeof(T).GetProperty(keyProperty)!.PropertyType, id) is EntityJson.NotConvertible) return null;
        return await EntityRows.Of<T>(db, visible).FirstOrDefaultAsync(EntityJson.KeyEquals<T>(keyProperty, id), ct);
    }
}

/// <summary>
/// The write handlers of the entity layer: <c>entity.create</c>, <c>entity.update</c>, <c>entity.delete</c> and <c>entity.toggle</c> share one parameter vocabulary:
/// <c>entity</c>; <c>map</c> (form field to property, create and update); <c>required</c>; <c>defaults</c> (create; a literal, <c>"$now"</c>, <c>"$utcnow"</c> or a signed-in user value, <c>"$user.employeeId"</c>, <c>"$user.id"</c> or <c>"$user.name"</c>);
/// <c>transform</c> (create and update, SCRUM-1064: property to an ordered list of steps that run after <c>map</c> and before <c>required</c> and every rule; the kind <c>default</c> sets <c>value</c>, a literal or
/// one of the values <c>defaults</c> takes, when the property is blank, with <c>blankBelow</c> a number below it is blank too; a transformed property is required on its value after the steps; SCRUM-1083: <c>compute</c> sets the value of an <c>expression</c> over <c>row</c>, <c>values</c> and
/// <c>user</c>, and <c>copyFrom</c> copies <c>property</c> of a related registered <c>entity</c> picked by the id in the form field <c>key</c> (or by the id a nested source gives), read with that entity's own rights;
/// with <c>whenBlank</c> either sets only a blank property); <c>unique</c> (<c>{ fields, message, ignoreEmpty, symmetric, where }</c>: no other row
/// may have the same values, text compared without case, an empty value skipped when <c>ignoreEmpty</c>; <c>symmetric</c> with two fields makes (A, B) and (B, A) the same pair; <c>where</c> limits the rows compared, e.g. only active ones); <c>deny</c> (<c>{ when, message }</c>: an expression over <c>row</c> (the current row), <c>values</c> and
/// <c>user</c>; the first that holds refuses); <c>property</c> (toggle: the bool property); <c>deactivate</c> (delete: a bool property set to false instead of removing the row); <c>redirect</c> (create: a path with
/// <c>{Property}</c> placeholders of the new row); <c>validate</c> (create and update, SCRUM-774: <c>{ model, action, args }</c>, a <c>[PemsOperation]</c> that runs before the write with the form values, usually
/// the validation of the service that owns the rule; a refusal shows the service message and nothing is written). The values of the form carry <c>id</c> for update, delete and toggle.
/// </summary>
public abstract class EntityWriteAction(IServiceScopeFactory scopes, EntityCatalog catalog, string key) : IActionHandler, IAccessGate<ActionInvocation>
{
    public string Key => key;
    public IReadOnlyCollection<string>? AllowedRoles => null;
    protected IServiceScopeFactory Scopes => scopes;
    protected EntityCatalog Catalog => catalog;

    protected abstract string? PermissionOf(EntityRegistration e);
    protected virtual bool NeedsMap => true;

    protected static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    public virtual IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var entity = catalog.Get(EntityJson.Str(parameters?["entity"]));
        if (entity is null) return [new("/entity", "unknown-entity", "Def_Err_UnknownEntity", $"parameters.entity must be one of: {string.Join(", ", catalog.Names)}.")];
        var errors = new List<DefinitionFieldError>();
        if (EntityRows.CheckPurpose(entity, parameters!["rows"]) is { } wrongRows) errors.Add(wrongRows);   // SCRUM-1184: a named write gate of the entity
        if (parameters["permission"] is { } named && !(EntityJson.Str(named) is { Length: > 0 and <= 100 } permissionName && System.Text.RegularExpressions.Regex.IsMatch(permissionName, @"^[A-Za-z][A-Za-z0-9]*(\.[A-Za-z][A-Za-z0-9]*)+$")))
            errors.Add(new("/permission", "invalid-name", "Def_Err_Key", "permission is the name of a permission, such as Module.Edit: the right that stands for the entity's own write right in this step."));
        if (NeedsMap)
        {
            if (parameters!["map"] is not JsonObject map || map.Count == 0) errors.Add(new("/map", "required", "Def_Err_Required", "map is required: form field to property."));
            else foreach (var (field, prop) in map)
            {
                var name = EntityJson.Str(prop) ?? "";
                var pi = entity.ClrType.GetProperty(name);
                if (!entity.Writable.Contains(name) || pi is null || !EntityJson.Supported(pi.PropertyType)) errors.Add(new("/map/" + field, "not-writable", "Def_Err_NotWritable", $"'{name}' is not a writable property of {entity.Name}."));
            }
        }
        foreach (var r in EntityJson.Names(parameters!["required"])) if (!entity.Writable.Contains(r)) errors.Add(new("/required", "not-writable", "Def_Err_NotWritable", $"'{r}' is not a writable property."));
        if (parameters["defaults"] is JsonObject defaults)
            foreach (var (name, v) in defaults)
            {
                var pi = entity.ClrType.GetProperty(name);
                if (pi is null || !EntityJson.Supported(pi.PropertyType)) errors.Add(new("/defaults/" + name, "not-writable", "Def_Err_NotWritable", $"'{name}' is not a settable property of {entity.Name}."));
                else if (!FitsValue(pi, v)) errors.Add(new("/defaults/" + name, "wrong-type", "Def_Err_Type", $"The default of '{name}' does not fit its type."));
            }
        errors.AddRange(CheckTransform(parameters["transform"], entity, catalog));
        if (parameters["unique"] is JsonArray unique)
            for (var i = 0; i < unique.Count; i++)
            {
                if (unique[i] is not JsonObject u) { errors.Add(new($"/unique/{i}", "wrong-type", "Def_Err_Type", "A unique rule is an object.")); continue; }
                foreach (var f in EntityJson.Names(u["fields"])) if (entity.ClrType.GetProperty(f) is null) errors.Add(new($"/unique/{i}/fields", "unknown-field", "Def_Err_UnknownField", $"'{f}' is not a property of {entity.Name}."));
                if (u["symmetric"] is not null && EntityJson.Names(u["fields"]).Count != 2) errors.Add(new($"/unique/{i}/symmetric", "wrong-fields", "Def_Err_Type", "symmetric needs exactly two fields."));
                if (u["separator"] is { } separator)
                {
                    // SCRUM-1093 (B5): a separated list: each item of the one field is compared with the against properties of the other rows
                    if (EntityJson.Str(separator) is not { Length: > 0 } || EntityJson.Names(u["fields"]).Count != 1 || entity.ClrType.GetProperty(EntityJson.Names(u["fields"])[0])?.PropertyType != typeof(string))
                        errors.Add(new($"/unique/{i}/separator", "wrong-fields", "Def_Err_Type", "separator is text, with exactly one text field (the list)."));
                    var against = EntityJson.Names(u["against"]);
                    if (against.Count == 0 || against.Any(a => entity.ClrType.GetProperty(a)?.PropertyType != typeof(string)))
                        errors.Add(new($"/unique/{i}/against", "unknown-field", "Def_Err_UnknownField", $"against lists text properties of {entity.Name}."));
                }
                else if (u["against"] is not null) errors.Add(new($"/unique/{i}/against", "wrong-fields", "Def_Err_Type", "against needs a separator."));
                if (u["where"] is JsonObject uw)
                    foreach (var (wn, wv) in uw)
                    {
                        var wp = entity.ClrType.GetProperty(wn);
                        if (wp is null || !EntityJson.Supported(wp.PropertyType) || EntityJson.Convert(wp.PropertyType, wv is JsonValue wj && wj.TryGetValue<string>(out var wt) ? wt : wv!.ToJsonString()) is EntityJson.NotConvertible)
                            errors.Add(new($"/unique/{i}/where/{wn}", "wrong-type", "Def_Err_Type", $"The value of '{wn}' does not fit its type."));
                    }
                DataSourceDefinitionKind.CheckLabel(u["message"], $"/unique/{i}/message", errors);
            }
        errors.AddRange(EntityJson.CheckDeny(parameters["deny"], entity));
        errors.AddRange(CheckWriteRules(parameters, entity, catalog));   // SCRUM-1155: exists, fallbacks, tree
        if (parameters["validate"] is { } validate)
        {
            // SCRUM-1320: or { function, args } without a model: a named function of the home, called as function.call calls it (train 7: one action handler)
            if (validate is not JsonObject v
                || (v["model"] is null ? string.IsNullOrWhiteSpace(EntityJson.Str(v["function"])) : string.IsNullOrWhiteSpace(EntityJson.Str(v["model"])) || string.IsNullOrWhiteSpace(EntityJson.Str(v["action"]))))
                errors.Add(new("/validate", "wrong-validate", "Def_Err_Type", "validate is an object { model, action, args }: a service operation that runs before the write (or { function, args }: a named function)."));
        }
        return errors;
    }

    /// <summary>
    /// SCRUM-1155: the write rules of <c>entity.create</c> and <c>entity.update</c>:
    /// <c>"exists": [{ "field": "MaintenanceGroupId", "entity": "MaintenanceGroup", "active": "IsActive", "message": { "en": ..., "fa": ... } }]</c> (the referenced row must exist, and be active);
    /// <c>"fallbacks": { "EffectiveFrom": "$today", "Description": "-" }</c> (set only when the value is empty after the form; also <c>"$now"</c> and the user values of <c>defaults</c>);
    /// <c>"tree": { "parent": "ParentMaintenanceGroupId" }</c> (the parent exists, is not the row itself and not one of its descendants).
    /// </summary>
    private static IEnumerable<DefinitionFieldError> CheckWriteRules(JsonObject parameters, EntityRegistration entity, EntityCatalog catalog)
    {
        if (parameters["exists"] is { } existsNode)
        {
            if (existsNode is not JsonArray exists) yield return new("/exists", "wrong-type", "Def_Err_Type", "exists is a list of { field, entity, active, message }.");
            else for (var i = 0; i < exists.Count; i++)
            {
                if (exists[i] is not JsonObject e) { yield return new($"/exists/{i}", "wrong-type", "Def_Err_Type", "An exists rule is an object { field, entity, active, message }."); continue; }
                var target = catalog.Get(EntityJson.Str(e["entity"]));
                if (target is null) { yield return new($"/exists/{i}/entity", "unknown-entity", "Def_Err_UnknownEntity", "The referenced entity is not registered."); continue; }
                var key = target.ClrType.GetProperty(target.KeyProperty)!;
                if (EntityJson.Str(e["field"]) is not { } field || entity.ClrType.GetProperty(field) is not { } fp || (Nullable.GetUnderlyingType(fp.PropertyType) ?? fp.PropertyType) != (Nullable.GetUnderlyingType(key.PropertyType) ?? key.PropertyType))
                    yield return new($"/exists/{i}/field", "unknown-field", "Def_Err_UnknownField", $"field is a property of {entity.Name} of the type of {target.Name}'s key.");
                if (e["active"] is { } active && (EntityJson.Str(active) is not { } activeName || target.ClrType.GetProperty(activeName)?.PropertyType != typeof(bool)))
                    yield return new($"/exists/{i}/active", "unknown-field", "Def_Err_UnknownField", $"active is a yes/no property of {target.Name}.");
                var labelErrors = new List<DefinitionFieldError>();
                if (e["message"] is { } message) DataSourceDefinitionKind.CheckLabel(message, $"/exists/{i}/message", labelErrors);   // optional: a default fa/en message otherwise
                foreach (var le in labelErrors) yield return le;
            }
        }
        if (parameters["fallbacks"] is { } fallbacksNode)
        {
            if (fallbacksNode is not JsonObject fallbacks) yield return new("/fallbacks", "wrong-type", "Def_Err_Type", "fallbacks is an object { property: value }.");
            else foreach (var (name, v) in fallbacks)
            {
                var pi = entity.ClrType.GetProperty(name);
                if (pi is null || !entity.Writable.Contains(name) || !EntityJson.Supported(pi.PropertyType)) yield return new("/fallbacks/" + name, "not-writable", "Def_Err_NotWritable", $"'{name}' is not a writable property of {entity.Name}.");
                else if (!(IsClock(v) && (Nullable.GetUnderlyingType(pi.PropertyType) ?? pi.PropertyType) == typeof(DateTime)) && !FitsValue(pi, v))
                    yield return new("/fallbacks/" + name, "wrong-type", "Def_Err_Type", $"The fallback of '{name}' does not fit its type.");
            }
        }
        if (parameters["tree"] is { } treeNode)
        {
            var key = entity.ClrType.GetProperty(entity.KeyProperty)!;
            if (treeNode is not JsonObject tree || EntityJson.Str(tree["parent"]) is not { } parent || entity.ClrType.GetProperty(parent) is not { } pp
                || Nullable.GetUnderlyingType(pp.PropertyType) != (Nullable.GetUnderlyingType(key.PropertyType) ?? key.PropertyType))
                yield return new("/tree/parent", "unknown-field", "Def_Err_UnknownField", $"tree is {{ parent }}: a nullable property of {entity.Name} holding the key of its parent row.");
        }
    }

    private static bool IsClock(JsonNode? v) => EntityJson.Str(v) is "$now" or "$today";

    /// <summary>SCRUM-1155: sets each fallback whose property is empty (null or blank text) after the form.</summary>
    protected static void ApplyFallbacks(EntityRegistration entity, JsonObject p, object row, SignedInUser? user)
    {
        if (p["fallbacks"] is not JsonObject fallbacks) return;
        foreach (var (name, v) in fallbacks)
        {
            var pi = entity.ClrType.GetProperty(name)!;
            if (pi.GetValue(row) is not (null or "") && !(pi.GetValue(row) is string text && string.IsNullOrWhiteSpace(text))) continue;
            if (IsClock(v)) pi.SetValue(row, EntityJson.Str(v) == "$now" ? DateTime.Now : DateTime.Today);
            else SetDefault(pi, row, v, user);
        }
    }

    /// <summary>SCRUM-1155: the exists and tree rules over the row about to be written; null = they pass.</summary>
    protected static async Task<ActionOutcome?> CheckReferencesAsync(PEMSDbContext db, EntityRegistration entity, JsonObject p, object row, EntityCatalog catalog, CancellationToken ct)
    {
        var map = p["map"] as JsonObject ?? new JsonObject();
        string FieldOf(string property) => map.FirstOrDefault(m => EntityJson.Str(m.Value) == property).Key ?? property;
        foreach (var e in (p["exists"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
        {
            var property = EntityJson.Str(e["field"])!;
            if (entity.ClrType.GetProperty(property)!.GetValue(row) is not { } value) continue;   // empty: for required to refuse
            var target = catalog.Get(EntityJson.Str(e["entity"]))!;
            var found = await (Task<bool>)typeof(EntityWriteAction).GetMethod(nameof(KeyExistsAsync), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(target.ClrType)
                .Invoke(null, [db, target.KeyProperty, value, EntityJson.Str(e["active"]), ct])!;
            if (!found) return ActionOutcome.Refused(FieldOf(property), e["message"]?.Deserialize<TranslatableText>(PemsJson.Options)
                ?? Msg("The selected item does not exist or is inactive.", "مورد انتخاب‌شده وجود ندارد یا غیرفعال است."));
        }
        if (p["tree"] is JsonObject tree)
        {
            var parentProperty = EntityJson.Str(tree["parent"])!;
            var parent = entity.ClrType.GetProperty(parentProperty)!.GetValue(row);
            if (parent is null) return null;
            var self = entity.ClrType.GetProperty(entity.KeyProperty)!.GetValue(row);
            var isNew = self is null || EntityJson.Show(self) == "0";
            var field = FieldOf(parentProperty);
            if (!isNew && EntityJson.Show(parent) == EntityJson.Show(self)) return ActionOutcome.Refused(field, Msg("A row cannot be its own parent.", "یک ردیف نمی‌تواند والد خودش باشد."));
            var walk = typeof(EntityWriteAction).GetMethod(nameof(ParentOfAsync), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(entity.ClrType);
            var current = parent;
            for (var depth = 0; current is not null && depth < 100; depth++)
            {
                var (found, next) = await (Task<(bool, object?)>)walk.Invoke(null, [db, entity.KeyProperty, parentProperty, current, ct])!;
                if (!found) return depth == 0 ? ActionOutcome.Refused(field, Msg("The parent does not exist.", "والد وجود ندارد.")) : null;
                if (!isNew && next is not null && EntityJson.Show(next) == EntityJson.Show(self))
                    return ActionOutcome.Refused(field, Msg("A row cannot move under its own descendant.", "یک ردیف نمی‌تواند زیر یکی از زیرمجموعه‌های خودش برود."));
                current = next;
            }
        }
        return null;
    }

    private static async Task<bool> KeyExistsAsync<T>(PEMSDbContext db, string keyProperty, object value, string? active, CancellationToken ct) where T : class
    {
        var x = Expression.Parameter(typeof(T), "x");
        var key = typeof(T).GetProperty(keyProperty)!;
        Expression body = Expression.Equal(Expression.Property(x, key), Expression.Constant(System.Convert.ChangeType(value, Nullable.GetUnderlyingType(key.PropertyType) ?? key.PropertyType, CultureInfo.InvariantCulture), key.PropertyType));
        if (active is not null) body = Expression.AndAlso(body, Expression.Equal(Expression.Property(x, active), Expression.Constant(true)));
        return await db.Set<T>().AnyAsync(Expression.Lambda<Func<T, bool>>(body, x), ct);   // over every row, as unique: existence is a fact for everyone
    }

    /// <summary>SCRUM-1155: whether the row with this key exists, and its parent key.</summary>
    private static async Task<(bool, object?)> ParentOfAsync<T>(PEMSDbContext db, string keyProperty, string parentProperty, object key, CancellationToken ct) where T : class
    {
        var x = Expression.Parameter(typeof(T), "x");
        var kp = typeof(T).GetProperty(keyProperty)!;
        var match = Expression.Lambda<Func<T, bool>>(Expression.Equal(Expression.Property(x, kp),
            Expression.Constant(System.Convert.ChangeType(key, Nullable.GetUnderlyingType(kp.PropertyType) ?? kp.PropertyType, CultureInfo.InvariantCulture), kp.PropertyType)), x);
        var parents = await db.Set<T>().AsNoTracking().Where(match).Select(Expression.Lambda<Func<T, object?>>(Expression.Convert(Expression.Property(x, parentProperty), typeof(object)), x)).Take(1).ToListAsync(ct);
        return parents.Count == 0 ? (false, null) : (true, parents[0]);
    }

    /// <summary>SCRUM-774: runs the named operation with the values of the form before the row is written; null = it passed (or none is named).</summary>
    protected async Task<ActionOutcome?> ValidateWithOperationAsync(JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        if (p["validate"] is not JsonObject validate) return null;
        using var scope = ActionScope.Open(scopes);
        if (validate["model"] is null) return await ValidateWithFunctionAsync(scope.ServiceProvider, validate, invocation, ct);   // SCRUM-1320
        var operations = scope.ServiceProvider.GetService<OperationCatalog>();
        if (operations is null || operations.Get(EntityJson.Str(validate["model"]), EntityJson.Str(validate["action"])) is null) return ActionOutcome.Refused(Msg("The action is not set up.", "کنش درست تنظیم نشده است."));
        var outcome = await new OperationInvokeAction(scopes, operations).ExecuteAsync(invocation with { Parameters = validate }, ct);
        return outcome.Ok ? null : outcome;
    }

    /// <summary>SCRUM-1320: the validate of a named function (<c>{ function, args }</c>), run by the function.call handler with the function's own permission; null = it passed.</summary>
    private static async Task<ActionOutcome?> ValidateWithFunctionAsync(IServiceProvider services, JsonObject validate, ActionInvocation invocation, CancellationToken ct)
    {
        if (services.GetServices<IActionHandler>().OfType<FunctionCallAction>().FirstOrDefault() is not { } named) return ActionOutcome.Refused(Msg("The action is not set up.", "کنش درست تنظیم نشده است."));
        var outcome = await named.ExecuteAsync(invocation with { Parameters = validate }, ct);
        return outcome.Ok ? null : outcome;
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var (entity, gate) = await GateAsync(scope.ServiceProvider, invocation, ct);
        if (gate.Refusal is { } refused) return refused;
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        return await RunAsync(db, entity!, invocation.Parameters!, invocation, ct);
    }

    /// <summary>SCRUM-1283: the gate of the run (<see cref="IAccessGate{TRequest}"/>): the same decision <see cref="ExecuteAsync"/> takes before it writes.</summary>
    public async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        return !(await GateAsync(scope.ServiceProvider, invocation, ct)).Gate.Denied;
    }

    /// <summary>SCRUM-1283: the checks before the run, no row read: the entity of the parameters (else not set up), its write roles and the permission of the verb (else denied), then <see cref="GateMoreAsync"/>.</summary>
    private async Task<(EntityRegistration? Entity, GateResult Gate)> GateAsync(IServiceProvider services, ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters;
        var entity = catalog.Get(EntityJson.Str(p?["entity"]));
        if (entity is null) return (null, GateResult.Stop(ActionOutcome.Refused(Msg("The action is not set up.", "کنش درست تنظیم نشده است."))));
        // SCRUM-1250 (wave 2c): "permission": the write right of a step that belongs to another module's form is that module's permission (the form's own right), not the entity's write roles and permission
        var named = EntityJson.Str(p?["permission"]);
        var mayWrite = named is { Length: > 0 } ? await services.GetRequiredService<IDefinitionAccess>().CanOpenAsync(named, invocation.Roles, ct) : await EntityAccess.CanWriteAsync(services, entity, PermissionOf(entity), invocation.Roles, ct);
        if (!mayWrite) return (null, GateResult.Deny(ActionOutcome.Refused(Msg("You may not do this.", "اجازه‌ی انجام این کار را ندارید."))));
        return (entity, await GateMoreAsync(services, entity, p!, invocation, ct));
    }

    /// <summary>SCRUM-1283: a verb's own rights checks before its run, no row read (the source entities of createMany); <see cref="GateResult.Pass"/> by default.</summary>
    protected virtual Task<GateResult> GateMoreAsync(IServiceProvider services, EntityRegistration entity, JsonObject p, ActionInvocation invocation, CancellationToken ct) => Task.FromResult(GateResult.Pass);

    protected abstract Task<ActionOutcome> RunAsync(PEMSDbContext db, EntityRegistration entity, JsonObject p, ActionInvocation invocation, CancellationToken ct);

    /// <summary>SCRUM-1064: whether a value of <c>defaults</c> or of a transform step fits the property: a literal of its type, or a signed-in user value of its type (<see cref="EntityFilters.FitsUserValue"/>).</summary>
    private static bool FitsValue(PropertyInfo pi, JsonNode? value)
        => EntityFilters.IsUserValue(value)
            ? EntityFilters.FitsUserValue(Nullable.GetUnderlyingType(pi.PropertyType) ?? pi.PropertyType, (string)value!)
            : EntityJson.Convert(pi.PropertyType, value) is not EntityJson.NotConvertible;

    /// <summary>
    /// SCRUM-1064: the kinds of a <c>transform</c> step. SCRUM-1093 (B5): <c>upper</c>, <c>lower</c> and <c>list</c> normalize a text property. SCRUM-1083 (B8): <c>compute</c> sets the value of an
    /// expression (W2) and <c>copyFrom</c> copies a property of a related row (W1).
    /// </summary>
    private static readonly string[] TransformKinds = ["default", "upper", "lower", "list", "compute", "copyFrom"];

    /// <summary>SCRUM-1083: how many nested sources a copyFrom key may go through (a reading's point gives the equipment: one hop).</summary>
    private const int MaxSourceHops = 3;

    /// <summary>SCRUM-1064: checks <c>transform</c>: an object of settable properties, each with a list of steps of a known kind.</summary>
    private static IEnumerable<DefinitionFieldError> CheckTransform(JsonNode? transform, EntityRegistration entity, EntityCatalog catalog)
    {
        if (transform is null) yield break;
        if (transform is not JsonObject properties) { yield return new DefinitionFieldError("/transform", "wrong-type", "Def_Err_Type", "transform is an object: property to a list of steps."); yield break; }
        foreach (var (name, list) in properties)
        {
            var at = "/transform/" + name;
            var pi = entity.ClrType.GetProperty(name);
            if (pi is null || !EntityJson.Supported(pi.PropertyType)) { yield return new DefinitionFieldError(at, "not-writable", "Def_Err_NotWritable", $"'{name}' is not a settable property of {entity.Name}."); continue; }
            if (list is not JsonArray steps) { yield return new DefinitionFieldError(at, "wrong-type", "Def_Err_Type", "The steps of a property are a list."); continue; }
            for (var i = 0; i < steps.Count; i++)
            {
                if (steps[i] is not JsonObject step) { yield return new DefinitionFieldError($"{at}/{i}", "wrong-type", "Def_Err_Type", "A step is an object { kind, ... }."); continue; }
                var kind = EntityJson.Str(step["kind"]);
                if (kind is null || !TransformKinds.Contains(kind)) { yield return new DefinitionFieldError($"{at}/{i}/kind", "unknown-kind", "Def_Err_Type", $"kind is one of: {string.Join(", ", TransformKinds)}."); continue; }
                if (kind == "compute")
                {
                    // SCRUM-1083 (B8, W2): an expression of the existing engine over the roots of a deny rule, checked here so the error comes before any request does
                    var expression = EntityJson.Str(step["expression"]);
                    if (string.IsNullOrWhiteSpace(expression)) yield return new DefinitionFieldError($"{at}/{i}/expression", "required", "Def_Err_Required", "A compute step needs an expression.");
                    else if (!ExpressionCompiler.TryCompile(expression, out _, out var compileError, EntityJson.RuleRoots)) yield return new DefinitionFieldError($"{at}/{i}/expression", compileError!.Code, "Def_Err_Expression", compileError.Message);
                    if (CheckWhenBlank(step, $"{at}/{i}") is { } computeBlank) yield return computeBlank;
                    continue;
                }
                if (kind == "copyFrom")
                {
                    // SCRUM-1083 (B8, W1): a registered entity, a readable property of it, and the key that picks its row
                    foreach (var sourceError in CheckSource(step, $"{at}/{i}", catalog, 0)) yield return sourceError;
                    if (CheckWhenBlank(step, $"{at}/{i}") is { } copyBlank) yield return copyBlank;
                    continue;
                }
                if (kind != "default")
                {
                    // SCRUM-1093 (B5): upper, lower and list read and write text; a list names its separator (and may name the text that joins its items)
                    if (pi.PropertyType != typeof(string)) yield return new DefinitionFieldError($"{at}/{i}/kind", "wrong-type", "Def_Err_Type", $"A {kind} step is for a text property.");
                    if (kind == "list" && EntityJson.Str(step["separator"]) is not { Length: > 0 }) yield return new DefinitionFieldError($"{at}/{i}/separator", "required", "Def_Err_Required", "A list step needs a separator.");
                    if (kind == "list" && step["join"] is { } join && EntityJson.Str(join) is not { Length: > 0 }) yield return new DefinitionFieldError($"{at}/{i}/join", "wrong-type", "Def_Err_Type", "join is text.");
                    continue;
                }
                if (step["value"] is not { } value) yield return new DefinitionFieldError($"{at}/{i}/value", "required", "Def_Err_Required", "A default step needs a value.");
                else if (!FitsValue(pi, value)) yield return new DefinitionFieldError($"{at}/{i}/value", "wrong-type", "Def_Err_Type", $"The value of '{name}' does not fit its type.");
                if (step["blankBelow"] is { } below && (!IsNumber(pi.PropertyType) || below is not JsonValue bv || bv.GetValueKind() != JsonValueKind.Number))
                    yield return new DefinitionFieldError($"{at}/{i}/blankBelow", "wrong-type", "Def_Err_Type", "blankBelow is a number, on a number property.");
            }
        }
    }

    /// <summary>SCRUM-1083: <c>whenBlank</c> of a compute or copyFrom step is true or false.</summary>
    private static DefinitionFieldError? CheckWhenBlank(JsonObject step, string at)
        => step["whenBlank"] is { } flag && (flag is not JsonValue fv || !fv.TryGetValue<bool>(out _)) ? new DefinitionFieldError(at + "/whenBlank", "wrong-type", "Def_Err_Type", "whenBlank is true or false.") : null;

    /// <summary>
    /// SCRUM-1083 (B8, W1): checks the source of a copyFrom step: <c>entity</c> is registered, <c>property</c> is a readable property of it, and <c>key</c> is the form field with the id of its row or a
    /// nested source <c>{ entity, key, property }</c> whose property gives that id (at most <see cref="MaxSourceHops"/> deep).
    /// </summary>
    private static IEnumerable<DefinitionFieldError> CheckSource(JsonObject source, string at, EntityCatalog catalog, int depth)
    {
        var related = catalog.Get(EntityJson.Str(source["entity"]));
        if (related is null) { yield return new DefinitionFieldError(at + "/entity", "unknown-entity", "Def_Err_UnknownEntity", $"entity must be one of: {string.Join(", ", catalog.Names)}."); yield break; }
        var property = EntityJson.Str(source["property"]);
        if (property is null || !related.Readable.Contains(property) || related.ClrType.GetProperty(property)?.PropertyType is not { } propertyType || !EntityJson.Supported(propertyType))
            yield return new DefinitionFieldError(at + "/property", "not-readable", "Def_Err_NotReadable", $"'{property}' is not a readable property of {related.Name}.");
        if (source["key"] is JsonObject hop && depth < MaxSourceHops)
        {
            foreach (var hopError in CheckSource(hop, at + "/key", catalog, depth + 1)) yield return hopError;
        }
        else if (source["key"] is not JsonValue || EntityJson.Str(source["key"]) is not { Length: > 0 })
            yield return new DefinitionFieldError(at + "/key", "required", "Def_Err_Required", $"key is the form field with the id of the {related.Name}, or a source {{ entity, key, property }} that gives it (at most {MaxSourceHops} deep).");
    }

    /// <summary>
    /// SCRUM-1083 (B8, W1): reads what the copyFrom steps copy, before the transform runs (it is synchronous): each source row by the id in its key field, or by the id a nested source gives, with
    /// the related entity's own read rights (SCRUM-1086: or a field grant covering the copied property) and row scope. A blank id copies nothing (the step is skipped); a row that does not exist, or that the user may not read, refuses the write.
    /// </summary>
    protected async Task<(Dictionary<JsonObject, object?> Copied, ActionOutcome? Refused)> CopiedAsync(PEMSDbContext db, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        var copied = new Dictionary<JsonObject, object?>();
        if (p["transform"] is not JsonObject properties) return (copied, null);
        foreach (var step in properties.Select(t => t.Value).OfType<JsonArray>().SelectMany(list => list.OfType<JsonObject>()).Where(s => EntityJson.Str(s["kind"]) == "copyFrom"))
        {
            var (found, value) = await ReadSourceAsync(db, step, invocation, ct);
            if (found == false) return (copied, ActionOutcome.Refused(Msg("The related record was not found.", "رکورد مرتبط پیدا نشد.")));
            if (found == true) copied[step] = value;
        }
        return (copied, null);
    }

    /// <summary>SCRUM-1083: the value of one source: found (true) with the property's value, blank id (null), or not found / not readable (false).</summary>
    private async Task<(bool? Found, object? Value)> ReadSourceAsync(PEMSDbContext db, JsonObject source, ActionInvocation invocation, CancellationToken ct)
    {
        string? id;
        if (source["key"] is JsonObject hop)
        {
            var (hopFound, hopValue) = await ReadSourceAsync(db, hop, invocation, ct);
            if (hopFound != true) return (hopFound, null);
            id = hopValue is null ? null : EntityJson.Show(hopValue);
        }
        else id = invocation.Values.GetValueOrDefault(EntityJson.Str(source["key"]) ?? "");
        if (string.IsNullOrWhiteSpace(id)) return (null, null);
        var related = catalog.Get(EntityJson.Str(source["entity"]))!;
        using var scope = ActionScope.Open(scopes);
        // SCRUM-1086 (B8): the entity's read, or field grants that cover the property this step copies (a finding creator copies an inspection's date without reading the whole record)
        var property = EntityJson.Str(source["property"])!;
        if (await EntityAccess.ReadableAsync(scope.ServiceProvider, related, invocation.Roles, ct) is not { } readable || !EntityAccess.Covers(readable, related, [property])) return (false, null);
        var visible = related.RowScope is null ? null : await EntityRows.VisibleAsync(scope.ServiceProvider, db, related, invocation.Roles, invocation.UserName, ct, catalog: catalog);
        var row = await (Task<object?>)typeof(EntityWriteAction).GetMethod(nameof(ReadRow), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(related.ClrType).Invoke(null, [db, related.KeyProperty, id, visible, ct])!;
        return row is null ? (false, null) : (true, related.ClrType.GetProperty(property)!.GetValue(row));
    }

    private static async Task<object?> ReadRow<T>(PEMSDbContext db, string keyProperty, string id, LambdaExpression? visible, CancellationToken ct) where T : class
        => EntityJson.Convert(typeof(T).GetProperty(keyProperty)!.PropertyType, id) is EntityJson.NotConvertible or null ? null : await EntityRows.Of<T>(db, visible).FirstOrDefaultAsync(EntityJson.KeyEquals<T>(keyProperty, id), ct);

    private static bool IsNumber(Type type)
        => (Nullable.GetUnderlyingType(type) ?? type) is var t && (t == typeof(int) || t == typeof(long) || t == typeof(short) || t == typeof(decimal) || t == typeof(double) || t == typeof(float));

    /// <summary>SCRUM-1064: whether the definition names a signed-in user value in <c>defaults</c> or <c>transform</c>, so the user is resolved only when needed.</summary>
    protected static bool NamesUserValue(JsonObject p)
        => (p["defaults"] as JsonObject)?.Any(d => EntityFilters.IsUserValue(d.Value)) == true
           || (p["transform"] as JsonObject)?.Any(t => (t.Value as JsonArray)?.OfType<JsonObject>().Any(step => EntityFilters.IsUserValue(step["value"])) == true) == true;

    /// <summary>SCRUM-1064: the signed-in user of the invocation, by the one resolver of the user values (<see cref="SignedInUser"/>); null when the definition names no user value.</summary>
    protected SignedInUser? UserOf(JsonObject p, ActionInvocation invocation)
    {
        if (!NamesUserValue(p)) return null;
        using var scope = ActionScope.Open(scopes);
        return SignedInUser.From(scope.ServiceProvider, invocation.UserName);
    }

    /// <summary>
    /// SCRUM-1064: sets a value of <c>defaults</c> or of a transform step. A user value is resolved on the server; a user without it (no linked employee) gives null, and a property that cannot be
    /// null is then left as it is (a required one is refused by <c>required</c>).
    /// </summary>
    protected static void SetDefault(PropertyInfo pi, object row, JsonNode? value, SignedInUser? user)
    {
        if (!EntityFilters.IsUserValue(value)) { EntityJson.SetValue(pi, row, EntityJson.Convert(pi.PropertyType, value)); return; }
        var text = user?.Value((string)value!);
        if (text is null && pi.PropertyType.IsValueType && Nullable.GetUnderlyingType(pi.PropertyType) is null) return;
        var converted = EntityJson.Convert(pi.PropertyType, text);
        if (converted is not EntityJson.NotConvertible) EntityJson.SetValue(pi, row, converted);
    }

    /// <summary>
    /// SCRUM-1064: runs the <c>transform</c> steps on the row after the map; returns the properties it ran on. A property is blank when its form field was posted empty (or not posted), or, unmapped, when its
    /// value is null or empty text; <c>blankBelow</c> makes a number below it blank too.
    /// </summary>
    private static (HashSet<string> Ran, ActionOutcome? Refused) Transform(EntityRegistration entity, JsonObject p, ActionInvocation invocation, object row, SignedInUser? user,
        IReadOnlyDictionary<JsonObject, object?>? copied)
    {
        var ran = new HashSet<string>(StringComparer.Ordinal);
        if (p["transform"] is not JsonObject properties) return (ran, null);
        var map = p["map"] as JsonObject ?? [];
        foreach (var (name, list) in properties)
        {
            var pi = entity.ClrType.GetProperty(name)!;
            var field = map.FirstOrDefault(m => EntityJson.Str(m.Value) == name).Key;
            // an empty post counts as blank until a step has set the property
            var postedBlank = field is not null && string.IsNullOrWhiteSpace(invocation.Values.GetValueOrDefault(field));
            foreach (var step in (list as JsonArray ?? []).OfType<JsonObject>())
            {
                var kind = EntityJson.Str(step["kind"]);
                if (kind is "upper" or "lower" or "list")
                {
                    // SCRUM-1093 (B5): normalizes the text the map or an earlier step set; a blank value stays as it is
                    if (pi.GetValue(row) is string value && !string.IsNullOrWhiteSpace(value)) EntityJson.SetValue(pi, row, Normalize(kind, value, step, pi.PropertyType));
                    continue;
                }
                if (kind is "compute" or "copyFrom")
                {
                    // SCRUM-1083 (B8): with whenBlank the step sets only a blank property (so steps can fall back one after the other); without it the step always sets the property
                    var held = pi.GetValue(row);
                    if (step["whenBlank"] is JsonValue whenBlank && whenBlank.TryGetValue<bool>(out var onlyBlank) && onlyBlank && !(postedBlank || held is null || held is string heldText && string.IsNullOrWhiteSpace(heldText))) continue;
                    object? result;
                    if (kind == "copyFrom")
                    {
                        if (copied is null || !copied.TryGetValue(step, out result)) continue;   // a blank id copies nothing
                    }
                    else
                    {
                        try { result = ExpressionCompiler.Compile(EntityJson.Str(step["expression"])!, EntityJson.RuleRoots).Evaluate(EntityJson.RuleContext(EntityJson.Row(row, entity), invocation.Values, invocation.UserName, invocation.Roles)); }
                        catch (ExpressionException) { return (ran, ActionOutcome.Refused(Msg("The value could not be worked out.", "مقدار محاسبه نشد."))); }
                    }
                    var converted = result is System.Collections.IEnumerable and not string ? new EntityJson.NotConvertible() : EntityJson.Convert(pi.PropertyType, result is null ? null : EntityJson.Show(result));
                    if (converted is EntityJson.NotConvertible) return (ran, ActionOutcome.Refused(Msg("The value could not be worked out.", "مقدار محاسبه نشد.")));
                    EntityJson.SetValue(pi, row, converted);
                    postedBlank = false;
                    continue;
                }
                if (kind != "default") continue;
                var current = pi.GetValue(row);
                var blank = postedBlank || current is null || current is string text && string.IsNullOrWhiteSpace(text);
                if (!blank && step["blankBelow"] is JsonValue below && below.TryGetValue<decimal>(out var limit) && current is IConvertible number)
                    blank = System.Convert.ToDecimal(number, CultureInfo.InvariantCulture) < limit;
                if (!blank) continue;
                SetDefault(pi, row, step["value"], user);
                postedBlank = false;
            }
            ran.Add(name);
        }
        return (ran, null);
    }

    /// <summary>
    /// SCRUM-1093 (B5): the text of an <c>upper</c>, <c>lower</c> or <c>list</c> step. A list is split on its <c>separator</c>, each item trimmed, empty and repeated items (case ignored) dropped,
    /// and joined with <c>join</c> (default: the separator); with no item left the property is blank (null when it may be null).
    /// </summary>
    private static string? Normalize(string kind, string value, JsonObject step, Type type)
    {
        if (kind == "upper") return value.ToUpperInvariant();
        if (kind == "lower") return value.ToLowerInvariant();
        var separator = EntityJson.Str(step["separator"])!;
        var items = Items(value, separator);
        return items.Count > 0 ? string.Join(EntityJson.Str(step["join"]) ?? separator, items) : EntityJson.Convert(type, (string?)null) as string;
    }

    /// <summary>SCRUM-1093 (B5): the items of a separated list: trimmed, without empty ones, each once (case ignored), in their order.</summary>
    private static List<string> Items(string? value, string separator)
        => (value ?? "").Split(separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>
    /// Applies the mapped form values to a row; the first value that does not fit refuses on its field. SCRUM-1064: then the <c>transform</c> steps run, before <c>required</c>; the signed-in
    /// <paramref name="user"/> gives the user values they name, and SCRUM-1083 <paramref name="copied"/> what the copyFrom steps copy (<see cref="CopiedAsync"/>).
    /// </summary>
    protected static ActionOutcome? Apply(EntityRegistration entity, JsonObject p, ActionInvocation invocation, object row, SignedInUser? user = null, IReadOnlyDictionary<JsonObject, object?>? copied = null)
    {
        var map = (JsonObject)p["map"]!;
        foreach (var (field, prop) in map)
        {
            var pi = entity.ClrType.GetProperty(EntityJson.Str(prop)!)!;
            var value = EntityJson.Convert(pi.PropertyType, invocation.Values.GetValueOrDefault(field));
            if (value is EntityJson.NotConvertible) return ActionOutcome.Refused(field, Msg("The value is not valid.", "مقدار معتبر نیست."));
            if (EntityConstraints.Check(pi, field, invocation.Values.GetValueOrDefault(field)) is { } invalid) return invalid;   // SCRUM-373: the declared length and range, checked by the one validator
            EntityJson.SetValue(pi, row, value);
        }
        var (transformed, refused) = Transform(entity, p, invocation, row, user, copied);
        if (refused is not null) return refused;
        foreach (var name in EntityJson.Names(p["required"]))
        {
            var field = map.FirstOrDefault(m => EntityJson.Str(m.Value) == name).Key;
            var v = entity.ClrType.GetProperty(name)!.GetValue(row);
            // a required value type (an int key) is missing when nothing was posted, not when it is 0; a transformed property is required on its value after the steps
            var missing = field is not null && !transformed.Contains(name) ? string.IsNullOrWhiteSpace(invocation.Values.GetValueOrDefault(field)) : v is null || v is string s && string.IsNullOrWhiteSpace(s);
            if (missing) return ActionOutcome.Refused(field ?? name, Msg("This field is required.", "این فیلد الزامی است."));
        }
        return null;
    }

    protected static async Task<ActionOutcome?> CheckUniqueAsync(PEMSDbContext db, EntityRegistration entity, JsonObject p, object row, CancellationToken ct)
    {
        if (p["unique"] is not JsonArray unique) return null;
        var map = p["map"] as JsonObject ?? [];
        foreach (var u in unique.OfType<JsonObject>())
        {
            var fields = EntityJson.Names(u["fields"]);
            if (u["ignoreEmpty"] is JsonValue ie && ie.TryGetValue<bool>(out var skip) && skip
                && fields.Any(f => entity.ClrType.GetProperty(f)!.GetValue(row) is null or "")) continue;
            var symmetric = u["symmetric"] is JsonValue sy && sy.TryGetValue<bool>(out var pair) && pair && fields.Count == 2;
            var scope = (u["where"] as JsonObject)?.Select(w => (w.Key, entity.ClrType.GetProperty(w.Key)!.PropertyType, w.Value is JsonValue jv && jv.TryGetValue<string>(out var text) ? text : w.Value!.ToJsonString())).ToList() ?? [];
            var exists = EntityJson.Str(u["separator"]) is { Length: > 0 } separator   // SCRUM-1093 (B5): a separated list against other properties
                ? await (Task<bool>)typeof(EntityWriteAction).GetMethod(nameof(ListTaken), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(entity.ClrType).Invoke(null, [db, row, fields[0], separator, EntityJson.Names(u["against"]), entity.KeyProperty, scope, ct])!
                : await (Task<bool>)typeof(EntityWriteAction).GetMethod(nameof(Exists), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(entity.ClrType).Invoke(null, [db, row, fields, entity.KeyProperty, symmetric, scope, ct])!;
            if (!exists) continue;
            var message = u["message"]?.Deserialize<TranslatableText>(PemsJson.Options) ?? Msg("This already exists.", "این مورد از قبل وجود دارد.");
            var field = map.FirstOrDefault(m => fields.Contains(EntityJson.Str(m.Value) ?? "")).Key;
            return field is null ? ActionOutcome.Refused(message) : ActionOutcome.Refused(field, message);
        }
        return null;
    }

    private static async Task<bool> Exists<T>(PEMSDbContext db, object row, IReadOnlyList<string> fields, string keyProperty, bool symmetric, List<(string Name, Type Type, string Raw)> scope, CancellationToken ct) where T : class
    {
        var x = Expression.Parameter(typeof(T), "x");
        Expression Same(string column, string valueOf)
        {
            var pi = typeof(T).GetProperty(column)!;
            var left = Expression.Property(x, pi);
            var value = typeof(T).GetProperty(valueOf)!.GetValue(row);
            return pi.PropertyType == typeof(string)
                ? Expression.Equal(Expression.Call(Expression.Coalesce(left, Expression.Constant("")), typeof(string).GetMethod(nameof(string.ToLower), Type.EmptyTypes)!), Expression.Constant((value as string ?? "").Trim().ToLowerInvariant()))
                : Expression.Equal(left, Expression.Constant(value, pi.PropertyType));
        }
        Expression? all = null;
        foreach (var name in fields)
        {
            var eq = Same(name, name);
            all = all is null ? eq : Expression.AndAlso(all, eq);
        }
        if (all is null) return false;
        // a pair is the same pair in either order: (A, B) and (B, A)
        if (symmetric) all = Expression.OrElse(all, Expression.AndAlso(Same(fields[0], fields[1]), Same(fields[1], fields[0])));
        // only the rows the rule names (for example the active ones) are compared
        foreach (var (name, type, raw) in scope)
        {
            var pi = typeof(T).GetProperty(name)!;
            all = Expression.AndAlso(all, Expression.Equal(Expression.Property(x, pi), Expression.Constant(EntityJson.Convert(type, raw), pi.PropertyType)));
        }
        // an edit must not collide with itself
        var key = typeof(T).GetProperty(keyProperty)!;
        var self = key.GetValue(row);
        var isNew = self is null || System.Convert.ToDouble(self, CultureInfo.InvariantCulture) == 0;
        if (!isNew) all = Expression.AndAlso(all, Expression.NotEqual(Expression.Property(x, key), Expression.Constant(self, key.PropertyType)));
        // SCRUM-1154: compared over every row, not the user's row scope: a unique value is unique for everyone (a rule that is per owner names the owner property in its fields)
        return await db.Set<T>().AnyAsync(Expression.Lambda<Func<T, bool>>(all, x), ct);
    }

    /// <summary>
    /// SCRUM-1093 (B5): whether an item of the separated list in <paramref name="field"/> is taken by another row: equal (case ignored) to one of its <paramref name="against"/> properties, or to
    /// an item of it when that property is the list itself. The database narrows the rows with a contains test; the items are then compared whole. Over every row, as <see cref="Exists{T}"/>.
    /// </summary>
    private static async Task<bool> ListTaken<T>(PEMSDbContext db, object row, string field, string separator, IReadOnlyList<string> against, string keyProperty,
        List<(string Name, Type Type, string Raw)> scope, CancellationToken ct) where T : class
    {
        var items = Items(typeof(T).GetProperty(field)!.GetValue(row) as string, separator).Select(i => i.ToLowerInvariant()).Distinct(StringComparer.Ordinal).ToList();
        if (items.Count == 0 || against.Count == 0) return false;
        var x = Expression.Parameter(typeof(T), "x");
        var toLower = typeof(string).GetMethod(nameof(string.ToLower), Type.EmptyTypes)!;
        var contains = typeof(string).GetMethod(nameof(string.Contains), [typeof(string)])!;
        Expression? any = null;
        foreach (var name in against)
        {
            var text = Expression.Call(Expression.Coalesce(Expression.Property(x, typeof(T).GetProperty(name)!), Expression.Constant("")), toLower);
            foreach (var item in items)
            {
                Expression test = Expression.Call(text, contains, Expression.Constant(item));
                any = any is null ? test : Expression.OrElse(any, test);
            }
        }
        var all = any!;
        foreach (var (name, type, raw) in scope)
        {
            var pi = typeof(T).GetProperty(name)!;
            all = Expression.AndAlso(all, Expression.Equal(Expression.Property(x, pi), Expression.Constant(EntityJson.Convert(type, raw), pi.PropertyType)));
        }
        var key = typeof(T).GetProperty(keyProperty)!;
        var self = key.GetValue(row);
        var isNew = self is null || System.Convert.ToDouble(self, CultureInfo.InvariantCulture) == 0;
        if (!isNew) all = Expression.AndAlso(all, Expression.NotEqual(Expression.Property(x, key), Expression.Constant(self, key.PropertyType)));
        var candidates = await db.Set<T>().AsNoTracking().Where(Expression.Lambda<Func<T, bool>>(all, x)).ToListAsync(ct);
        var taken = candidates.SelectMany(c => against.SelectMany(name => typeof(T).GetProperty(name)!.GetValue(c) is string v
                ? (name == field ? Items(v, separator) : new List<string> { v.Trim() })
                : new List<string>()))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return items.Any(taken.Contains);
    }

    /// <summary>The row of the form's <c>id</c>, tracked; null when there is none or (SCRUM-1154) it is outside the rows the user may write.</summary>
    protected async Task<object?> FindAsync(PEMSDbContext db, EntityRegistration entity, ActionInvocation invocation, CancellationToken ct)
    {
        var id = invocation.Values.GetValueOrDefault("id");
        if (string.IsNullOrWhiteSpace(id)) return null;
        LambdaExpression? visible = null;
        var purpose = EntityJson.Str(invocation.Parameters?["rows"]);   // SCRUM-1184: the named write gate of this action, in addition to the entity's scope
        if (entity.RowScope is not null || purpose is not null)
        {
            using var scope = ActionScope.Open(scopes);
            visible = await EntityRows.VisibleAsync(scope.ServiceProvider, db, entity, invocation.Roles, invocation.UserName, ct, forWrite: true, catalog: catalog, purpose: purpose);
        }
        return await (Task<object?>)typeof(EntityWriteAction).GetMethod(nameof(Find), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(entity.ClrType).Invoke(null, [db, entity.KeyProperty, id, visible, ct])!;
    }

    private static async Task<object?> Find<T>(PEMSDbContext db, string keyProperty, string id, LambdaExpression? visible, CancellationToken ct) where T : class
    {
        var type = typeof(T).GetProperty(keyProperty)!.PropertyType;
        return EntityJson.Convert(type, id) is EntityJson.NotConvertible or null ? null : await EntityRows.Of<T>(db, visible, tracked: true).FirstOrDefaultAsync(EntityJson.KeyEquals<T>(keyProperty, id), ct);
    }

    /// <summary>SCRUM-1154: whether the user holds a bypass permission of the entity's row scope (false without a scope).</summary>
    protected async Task<bool> BypassesAsync(EntityRegistration entity, ActionInvocation invocation, CancellationToken ct)
    {
        if (entity.RowScope is not { } rowScope) return false;
        using var scope = ActionScope.Open(scopes);
        return await EntityRows.BypassesAsync(scope.ServiceProvider, rowScope, invocation.Roles, ct);
    }

    private static bool Empty(object? value) => value is null or 0 or "";

    /// <summary>
    /// SCRUM-1154: the owners of a new row (the stamped owner rules). A user without the bypass permission always gets the user's own id; the bypass keeps the value the form or the defaults gave
    /// (none: a shared row when the rule shares empty rows, else the user's id). Null = it may be written, else the refusal (no id for the user: nothing is written).
    /// </summary>
    protected async Task<ActionOutcome?> StampAsync(PEMSDbContext db, EntityRegistration entity, object row, ActionInvocation invocation, CancellationToken ct)
    {
        if (entity.RowScope is not { } scope || !scope.Stamped.Any()) return null;
        var bypass = await BypassesAsync(entity, invocation, ct);
        var user = await EntityUser.OfAsync(db, invocation.UserName, ct);
        foreach (var rule in scope.Stamped)
        {
            var pi = entity.ClrType.GetProperty(rule.Property)!;
            if (bypass && (!Empty(pi.GetValue(row)) || rule.SharedWhenEmpty)) continue;
            if (user.Of(rule.Key) is not int id) return ActionOutcome.Refused(Msg("You may not do this.", "اجازه‌ی انجام این کار را ندارید."));
            pi.SetValue(row, id);
        }
        return null;
    }

    protected static ActionOutcome NotFound() => ActionOutcome.Refused(Msg("The record no longer exists.", "رکورد دیگر وجود ندارد."));

    /// <summary>SCRUM-1164: the readable values of a row as text, taken before a change is applied.</summary>
    protected static Dictionary<string, string?> Snapshot(EntityRegistration entity, object row)
        => entity.Readable.ToDictionary(name => name, name => (string?)EntityJson.Show(entity.ClrType.GetProperty(name)!.GetValue(row)), StringComparer.Ordinal);

    /// <summary>
    /// SCRUM-1164: what an update or a toggle returns to a later step of <c>action.steps</c>: <c>before.X</c> (the row as it was) and <c>after.X</c> (as it was saved) for every readable property X,
    /// so a step can write a history row with the old and the new status (<c>step:upd.before.Status</c>) without trusting a posted value. Nothing else of the row is exposed.
    /// </summary>
    protected static Dictionary<string, string?> BeforeAndAfter(EntityRegistration entity, Dictionary<string, string?> before, object row)
    {
        var returned = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (name, value) in before) returned["before." + name] = value;
        foreach (var (name, value) in Snapshot(entity, row)) returned["after." + name] = value;
        return returned;
    }

    /// <summary>SCRUM-1164: the keys <see cref="BeforeAndAfter"/> can return for an entity (null when the entity is unknown: the parameter check reports that).</summary>
    protected static IReadOnlyCollection<string>? BeforeAndAfterKeys(EntityRegistration? entity)
        => entity is null ? null : entity.Readable.SelectMany(name => new[] { "before." + name, "after." + name }).ToHashSet(StringComparer.Ordinal);
}

public sealed class EntityCreateAction(IServiceScopeFactory scopes, EntityCatalog catalog) : EntityWriteAction(scopes, catalog, "entity.create")
{
    protected override string? PermissionOf(EntityRegistration e) => e.CreatePermission;

    public override IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = base.ValidateParameters(parameters).ToList();
        if (parameters?["redirect"] is { } r && (EntityJson.Str(r) is not { } s || !s.StartsWith('/') || s.StartsWith("//"))) errors.Add(new("/redirect", "invalid-redirect", "Def_Err_Redirect", "redirect is a path of this site."));
        return errors;
    }

    protected override async Task<ActionOutcome> RunAsync(PEMSDbContext db, EntityRegistration entity, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        var row = Activator.CreateInstance(entity.ClrType)!;
        var user = UserOf(p, invocation);
        var (copied, missing) = await CopiedAsync(db, p, invocation, ct);   // SCRUM-1083: the copyFrom sources, read before the transform
        if (missing is not null) return missing;
        var applied = Apply(entity, p, invocation, row, user, copied);
        if (applied is not null) return applied;
        if (p["defaults"] is JsonObject defaults)
            foreach (var (name, v) in defaults) SetDefault(entity.ClrType.GetProperty(name)!, row, v, user);
        ApplyFallbacks(entity, p, row, user);   // SCRUM-1155
        if (await StampAsync(db, entity, row, invocation, ct) is { } unowned) return unowned;
        var denied = EntityJson.Denied(p["deny"], entity, null, invocation.Values, invocation.UserName, invocation.Roles);
        if (denied is not null) return ActionOutcome.Refused(denied);
        if (await CheckReferencesAsync(db, entity, p, row, Catalog, ct) is { } badReference) return badReference;   // SCRUM-1155
        var unique = await CheckUniqueAsync(db, entity, p, row, ct);
        if (unique is not null) return unique;
        var validated = await ValidateWithOperationAsync(p, invocation, ct);
        if (validated is not null) return validated;
        entity.BeforeCreate?.Invoke(row);
        db.Add(row);
        await db.SaveChangesAsync(ct);
        var redirect = EntityJson.Str(p["redirect"]);
        if (redirect is not null)
            foreach (var name in entity.Readable)
                redirect = redirect.Replace("{" + name + "}", Uri.EscapeDataString(EntityJson.Show(entity.ClrType.GetProperty(name)!.GetValue(row))), StringComparison.Ordinal);
        // SCRUM-594: what the row has now (the new key included) is returned, so a following step or the redirect of the action can use it as {Id}
        var returned = entity.Readable.ToDictionary(name => name, name => (string?)EntityJson.Show(entity.ClrType.GetProperty(name)!.GetValue(row)), StringComparer.Ordinal);
        return ActionOutcome.Done(null, redirect, returned);
    }
}

/// <summary>
/// SCRUM-1152: <c>entity.createMany</c> inserts one row of <c>entity</c> per matching row of one or more source entities, in one save (inside the transaction of <c>action.steps</c>, so a later
/// step such as the parent's status change commits or rolls back with it):
/// <c>{ "entity": "HandoverItem", "sources": [ { "entity": "WorkPermit", "where": { "Status": "Open" }, "sort": "-PermitNumber", "limit": 50, "map": { "HandoverId": { "input": "id" },
/// "ItemType": { "value": "Permit" }, "ReferenceId": { "from": "WorkPermitId" }, "Description": { "template": "{PermitNumber} - {Title}" } } } ], "defaults": { ... }, "limit": 500 }</c>.
/// A map value is a readable property of the source row (<c>from</c>), a constant (<c>value</c>), a value of the invocation (<c>input</c>: a posted value or one an earlier step passed in,
/// such as the parent's id) or a template over the source row's readable fields (<c>template</c>). The where is the grammar of the entity grid (<see cref="EntityFilters"/>). The caller needs
/// Create on the entity and the full read of every source; only the source rows the caller may see under its row scope are copied. More rows than <c>limit</c> (default and at most 5000)
/// refuse the whole step; with <c>batch</c> any number is written, batch by batch in one transaction (SCRUM-1350, <see cref="EntityCreateManyBatches"/>). Returns <c>count</c>. SCRUM-1250 (ERP round 1): the map kind <c>text</c>, a source of text lines and the named <c>permission</c> for the reads are in <see cref="EntityCreateManyInputs"/>.
/// </summary>
public sealed class EntityCreateManyAction(IServiceScopeFactory scopes, EntityCatalog catalog) : EntityWriteAction(scopes, catalog, "entity.createMany"), IStepResultKeys
{
    public const int MaxRows = 5000, MaxSources = 10;   // SCRUM-1250 (ERP round 1): 5000 (was 1000), the cap of the option lists: a snapshot of the open rows of a plant is one step
    private static readonly string[] NotHere = ["map", "required", "transform", "unique", "deny", "validate", "copyFrom", "rows", "redirect"];
    private static readonly string[] Kinds = ["from", "value", "input", "template", "text"];

    protected override string? PermissionOf(EntityRegistration e) => e.CreatePermission;
    protected override bool NeedsMap => false;

    public IReadOnlyCollection<string>? ReturnedKeys(JsonObject? parameters) => ["count"];

    public override IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = base.ValidateParameters(parameters).ToList();
        var child = Catalog.Get(EntityJson.Str(parameters?["entity"]));
        if (child is null) return errors;
        foreach (var name in NotHere)
            if (parameters![name] is not null) errors.Add(new("/" + name, "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not a parameter of entity.createMany (each source has its own map)."));
        if (parameters!["limit"] is { } limit && !(limit is JsonValue lv && lv.TryGetValue<int>(out var cap) && cap is >= 1 and <= MaxRows))
            errors.Add(new("/limit", "out-of-range", "Def_Err_Range", $"limit is a whole number from 1 to {MaxRows}."));
        EntityCreateManyBatches.Check(parameters, errors);   // SCRUM-1350
        if (parameters["sources"] is not JsonArray { Count: >= 1 and <= MaxSources } sources)
        {
            errors.Add(new("/sources", "required", "Def_Err_Required", $"sources lists 1 to {MaxSources} sources {{ entity, where, sort, limit, map }}."));
            return errors;
        }
        for (var i = 0; i < sources.Count; i++)
        {
            var at = $"/sources/{i}";
            if (sources[i] is not JsonObject source) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "A source is an object { entity, where, sort, limit, map }.")); continue; }
            if (EntityCreateManyInputs.IsLines(source)) { errors.AddRange(EntityCreateManyInputs.CheckLines(source, child, at)); continue; }   // SCRUM-1250 (ERP round 1): the lines of a text as a source
            if (EntityCreateManyModels.Is(source)) { errors.AddRange(EntityCreateManyModels.Check(source, child, at, MaxRows)); continue; }   // SCRUM-1350: the rows of a model as a source
            var from = Catalog.Get(EntityJson.Str(source["entity"]));
            if (from is null) { errors.Add(new($"{at}/entity", "unknown-entity", "Def_Err_UnknownEntity", "The source entity is not registered.")); continue; }
            foreach (var p in source) if (!CatalogInputs.Of("action:entity.createMany.source").Contains(p.Key)) errors.Add(new($"{at}/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of a source."));
            if (source["where"] is { } where)
            {
                if (where is JsonObject w) errors.AddRange(EntityFilters.Validate(from, w, $"{at}/where", Catalog, allowParams: true));   // SCRUM-1350: param:name is a value of the step
                else errors.Add(new($"{at}/where", "wrong-type", "Def_Err_Type", "where is an object, as in the entity grid."));
                if (EntityFilters.HasLookup(where)) errors.Add(new($"{at}/where", "wrong-type", "Def_Err_Type", "A value read through another entity is allowed only in the where of an entity grid or options list."));
            }
            if (source["sort"] is { } sort && (EntityJson.Str(sort) is not { Length: > 0 } sortText || !from.Readable.Contains(sortText.TrimStart('-')) || from.ClrType.GetProperty(sortText.TrimStart('-')) is null))
                errors.Add(new($"{at}/sort", "not-readable", "Def_Err_NotReadable", $"sort is a readable property of {from.Name}, with - for descending."));
            if (source["limit"] is { } sl && !(sl is JsonValue slv && slv.TryGetValue<int>(out var sourceCap) && sourceCap is >= 1 and <= MaxRows))
                errors.Add(new($"{at}/limit", "out-of-range", "Def_Err_Range", $"limit is a whole number from 1 to {MaxRows}."));
            if (source["map"] is not JsonObject { Count: > 0 } map) { errors.Add(new($"{at}/map", "required", "Def_Err_Required", "map is required: property of the new row to its value.")); continue; }
            foreach (var (prop, spec) in map)
            {
                var pi = child.ClrType.GetProperty(prop);
                if (!child.Writable.Contains(prop) || pi is null || !EntityJson.Supported(pi.PropertyType))
                    errors.Add(new($"{at}/map/{prop}", "not-writable", "Def_Err_NotWritable", $"'{prop}' is not a writable property of {child.Name}."));
                if (spec is not JsonObject s || s.Count != 1 || !Kinds.Contains(s.First().Key))
                {
                    errors.Add(new($"{at}/map/{prop}", "wrong-type", "Def_Err_Type", "A map value is one of { from }, { value }, { input }, { template } or { text }."));
                    continue;
                }
                var (kind, node) = s.First();
                var text = EntityJson.Str(node);
                var bad = kind switch
                {
                    "from" => text is null || !from.Readable.Contains(text) || from.ClrType.GetProperty(text) is not { } fp || !EntityJson.Supported(fp.PropertyType),
                    "value" => node is not (null or JsonValue),
                    "input" => string.IsNullOrWhiteSpace(text),
                    "text" => !EntityCreateManyInputs.Fits(text, from, Catalog),   // SCRUM-1250 (ERP round 1): a text with pointed-to and formatted places, nothing dropped
                    _ => !EntityLabel.IsWellFormed(text) || EntityLabel.Fields(text).Any(f => !from.Readable.Contains(f)),
                };
                if (bad) errors.Add(new($"{at}/map/{prop}/{kind}", "not-readable", "Def_Err_NotReadable", kind switch
                {
                    "from" => $"from is a readable property of {from.Name}.",
                    "value" => "value is a text, a number, true, false or null.",
                    "input" => "input is the name of a value of the action (a posted value or one an earlier step passed in).",
                    "text" => $"text names readable properties of {from.Name} or of a row it points to ({{Number}} - {{Parent.Name}} - {{Date:yyyy-MM-dd}}).",
                    _ => $"template names readable properties of {from.Name} ({{Code}} - {{Name}}).",
                }));
            }
        }
        return errors;
    }

    /// <summary>SCRUM-1283: every source entity must be readable (the check the run makes before it reads each one, asked for all of them first).</summary>
    protected override async Task<GateResult> GateMoreAsync(IServiceProvider services, EntityRegistration entity, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        foreach (var source in (p["sources"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
        {
            if (EntityCreateManyInputs.IsLines(source)) continue;
            if (EntityCreateManyModels.Is(source))   // SCRUM-1350
            {
                var gate = await EntityCreateManyModels.GateAsync(services, source, EntityJson.Str(p["permission"]), invocation.Roles, ct);
                if (gate.Refusal is not null) return gate;
                continue;
            }
            var from = Catalog.Get(EntityJson.Str(source["entity"]));
            if (from is null || source["map"] is not JsonObject sourceMap) return GateResult.Stop(ActionOutcome.Refused(Msg("The action is not set up.", "کنش درست تنظیم نشده است.")));
            if (!await MayReadSourceAsync(services, from, sourceMap, p, invocation, ct)) return GateResult.Deny(ActionOutcome.Refused(Msg("You may not do this.", "اجازه‌ی انجام این کار را ندارید.")));
        }
        return GateResult.Pass;
    }

    /// <summary>
    /// SCRUM-1250 (ERP round 1): the read of a source and of the entities its templates point to: the step's named <c>permission</c> stands for it (the gate has asked it), else each one's own read right.
    /// </summary>
    private async Task<bool> MayReadSourceAsync(IServiceProvider services, EntityRegistration from, JsonObject map, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        if (EntityJson.Str(p["permission"]) is { Length: > 0 }) return true;
        if (!await EntityAccess.CanReadAsync(services, from, invocation.Roles, ct)) return false;
        foreach (var reference in EntityCreateManyInputs.References(map))
            if (EntityCreateManyInputs.Target(from, reference, Catalog) is not { } target || !await EntityAccess.CanReadAsync(services, target, invocation.Roles, ct)) return false;
        return true;
    }

    protected override async Task<ActionOutcome> RunAsync(PEMSDbContext db, EntityRegistration entity, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(Scopes);
        var services = scope.ServiceProvider;
        var user = SignedInUser.From(services, invocation.UserName);
        var cap = EntityCreateManyBatches.Cap(p, MaxRows);
        var created = new List<object>();
        // one new row: its map, the defaults and the stamps; the refusal when it does not fit or is one too many
        async Task<ActionOutcome?> AddAsync(JsonObject rowMap, Func<JsonObject, string?> valueOf)
        {
            if (created.Count == cap) return ActionOutcome.Refused(Msg($"More than {cap} rows would be created.", $"بیش از {cap} ردیف ساخته می‌شود."));
            var row = Activator.CreateInstance(entity.ClrType)!;
            foreach (var (prop, spec) in rowMap)
            {
                var pi = entity.ClrType.GetProperty(prop)!;
                var value = EntityJson.Convert(pi.PropertyType, valueOf((JsonObject)spec!));
                if (value is EntityJson.NotConvertible) return ActionOutcome.Refused(Msg("The value is not valid.", "مقدار معتبر نیست."));
                EntityJson.SetValue(pi, row, value);
            }
            if (p["defaults"] is JsonObject defaults)
                foreach (var (name, v) in defaults) SetDefault(entity.ClrType.GetProperty(name)!, row, v, user);
            if (await StampAsync(db, entity, row, invocation, ct) is { } unowned) return unowned;
            entity.BeforeCreate?.Invoke(row);
            created.Add(row);
            return null;
        }
        // one more than the room left tells "too many"
        int Take(JsonObject source) => Math.Min(source["limit"] is JsonValue slv && slv.TryGetValue<int>(out var sl) ? sl : int.MaxValue, cap == int.MaxValue ? cap : cap - created.Count + 1);
        foreach (var source in (p["sources"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
        {
            if (EntityCreateManyInputs.IsLines(source))
            {
                // SCRUM-1250 (ERP round 1): one row per non-empty line of the named value
                if (source["map"] is not JsonObject lineMap) return ActionOutcome.Refused(Msg("The action is not set up.", "کنش درست تنظیم نشده است."));
                foreach (var line in EntityCreateManyInputs.Lines(invocation.Values.GetValueOrDefault(EntityJson.Str(source["lines"]) ?? "")))
                    if (await AddAsync(lineMap, spec => spec.ContainsKey("from") ? line : Value(spec, entity, line, invocation, null)) is { } lineRefused) return lineRefused;
                continue;
            }
            if (EntityCreateManyModels.Is(source))
            {
                // SCRUM-1350: one row per row of a model
                if (source["map"] is not JsonObject modelMap) return ActionOutcome.Refused(Msg("The action is not set up.", "کنش درست تنظیم نشده است."));
                EntityCreateManyModels.Read? read;
                try
                {
                    (read, var refused) = await EntityCreateManyModels.ReadAsync(services, db, source, EntityJson.Str(p["permission"]), invocation, Take(source), ct);
                    if (refused is not null) return refused;
                }
                catch (GridQueryException) { return ActionOutcome.Refused(Msg("The action is not set up.", "کنش درست تنظیم نشده است.")); }
                foreach (var modelRow in read!.Rows)
                    if (await AddAsync(modelMap, spec => EntityCreateManyModels.Value(spec, modelRow, read, invocation.Values)) is { } modelRefused) return modelRefused;
                continue;
            }
            var from = Catalog.Get(EntityJson.Str(source["entity"]));
            if (from is null || source["map"] is not JsonObject map) return ActionOutcome.Refused(Msg("The action is not set up.", "کنش درست تنظیم نشده است."));
            if (!await MayReadSourceAsync(services, from, map, p, invocation, ct)) return ActionOutcome.Refused(Msg("You may not do this.", "اجازه‌ی انجام این کار را ندارید."));
            var sourceWhere = EntityFilters.BindParams(source["where"] as JsonObject, name => invocation.Values.GetValueOrDefault(name));
            if (sourceWhere is null && source["where"] is JsonObject) continue;   // SCRUM-1350: a required param:name without a value copies nothing (never every row)
            var references = EntityCreateManyInputs.References(map);
            var visible = await EntityRows.VisibleAsync(services, db, from, invocation.Roles, invocation.UserName, ct, catalog: Catalog);
            List<object> rows;
            try
            {
                rows = await (Task<List<object>>)typeof(EntityCreateManyAction).GetMethod(nameof(ReadAsync), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(from.ClrType)
                    .Invoke(null, [db, from, visible, SourceFilters(sourceWhere, user), EntityJson.Str(source["sort"]), Take(source), Catalog, ct])!;
            }
            catch (GridQueryException) { return ActionOutcome.Refused(Msg("The action is not set up.", "کنش درست تنظیم نشده است.")); }
            foreach (var sourceRow in rows)
            {
                var pointed = references.Count == 0 ? null : await EntityCreateManyInputs.PointedAsync(db, from, sourceRow, references, ct);
                if (await AddAsync(map, spec => Value(spec, from, sourceRow, invocation, pointed)) is { } rowRefused) return rowRefused;
            }
        }
        await EntityCreateManyBatches.SaveAsync(db, created, EntityCreateManyBatches.Size(p), ct);
        return ActionOutcome.Done(null, null, new Dictionary<string, string?> { ["count"] = created.Count.ToString(CultureInfo.InvariantCulture) });
    }

    /// <summary>The text of one map value for one source row; null stays null.</summary>
    private static string? Value(JsonObject spec, EntityRegistration from, object sourceRow, ActionInvocation invocation, IReadOnlyDictionary<string, object?>? pointed)
    {
        var (kind, node) = spec.First();
        string? Field(string name) => from.ClrType.GetProperty(name)?.GetValue(sourceRow) is { } v ? EntityJson.Show(v) : null;
        return kind switch
        {
            "from" => Field(EntityJson.Str(node)!),
            "value" => node is null ? null : node is JsonValue jv && jv.GetValueKind() == JsonValueKind.String ? (string?)jv : node.ToJsonString(),
            "input" => invocation.Values.GetValueOrDefault(EntityJson.Str(node)!),
            "text" => EntityCreateManyInputs.Compose(EntityJson.Str(node)!, sourceRow, pointed ?? new Dictionary<string, object?>()),   // SCRUM-1250 (ERP round 1)
            _ => EntityLabel.Format(EntityJson.Str(node)!, Field),
        };
    }

    /// <summary>The filters of a source's where: the forms EntityFilters reads, and a plain value as equality (as the grid and the aggregate do).</summary>
    private static List<GridFilter> SourceFilters(JsonObject? where, SignedInUser? user)
        => where is null ? [] : EntityFilters.FromWhere(where, user).Concat(where.Where(w => !EntityFilters.IsFilterForm(w.Key, w.Value))
            .Select(w => new GridFilter(w.Key, "eq", w.Value is JsonValue jv && jv.TryGetValue<string>(out var t) ? t : w.Value?.ToJsonString() ?? ""))).ToList();

    /// <summary>The source rows the caller may see that pass the where, in the given order (the key when none), at most <paramref name="take"/>.</summary>
    private static async Task<List<object>> ReadAsync<T>(PEMSDbContext db, EntityRegistration entity, LambdaExpression? visible, IReadOnlyList<GridFilter> filters, string? sort, int take,
        EntityCatalog catalog, CancellationToken ct) where T : class
    {
        var query = EntityFilters.Apply(EntityRows.Of<T>(db, visible), entity, filters, catalog);
        var x = Expression.Parameter(typeof(T), "x");
        var by = Expression.Lambda(Expression.Property(x, string.IsNullOrEmpty(sort) ? entity.KeyProperty : sort.TrimStart('-')), x);
        var method = sort?.StartsWith('-') == true ? nameof(Queryable.OrderByDescending) : nameof(Queryable.OrderBy);
        query = query.Provider.CreateQuery<T>(Expression.Call(typeof(Queryable), method, [typeof(T), by.ReturnType], query.Expression, Expression.Quote(by)));
        return (await query.Take(take).ToListAsync(ct)).Cast<object>().ToList();
    }
}

public sealed class EntityUpdateAction(IServiceScopeFactory scopes, EntityCatalog catalog) : EntityWriteAction(scopes, catalog, "entity.update"), IStepResultKeys
{
    protected override string? PermissionOf(EntityRegistration e) => e.EditPermission;

    protected override async Task<ActionOutcome> RunAsync(PEMSDbContext db, EntityRegistration entity, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        var row = await FindAsync(db, entity, invocation, ct);
        if (row is null) return NotFound();
        var denied = EntityJson.Denied(p["deny"], entity, row, invocation.Values, invocation.UserName, invocation.Roles);
        if (denied is not null) return ActionOutcome.Refused(denied);
        var before = Snapshot(entity, row);   // SCRUM-1164: the row as it was, for a later step (a history row's FromStatus)
        var owners = entity.RowScope?.Stamped.Select(r => entity.ClrType.GetProperty(r.Property)!).Select(pi => (Property: pi, Value: pi.GetValue(row))).ToList() ?? [];
        var (copied, missing) = await CopiedAsync(db, p, invocation, ct);   // SCRUM-1083: the copyFrom sources, read before the transform
        if (missing is not null) return missing;
        var applied = Apply(entity, p, invocation, row, UserOf(p, invocation), copied);
        if (applied is not null) { db.Entry(row).State = EntityState.Unchanged; return applied; }
        // SCRUM-1154: a stamped owner stays unless the user holds the bypass permission
        if (owners.Any(o => !Equals(o.Value, o.Property.GetValue(row))) && !await BypassesAsync(entity, invocation, ct)) { db.Entry(row).Reload(); return ActionOutcome.Refused(Msg("You may not do this.", "اجازه‌ی انجام این کار را ندارید.")); }
        ApplyFallbacks(entity, p, row, UserOf(p, invocation));   // SCRUM-1155
        if (await CheckReferencesAsync(db, entity, p, row, Catalog, ct) is { } badReference) { db.Entry(row).Reload(); return badReference; }
        var unique = await CheckUniqueAsync(db, entity, p, row, ct);
        if (unique is not null) { db.Entry(row).Reload(); return unique; }
        var validated = await ValidateWithOperationAsync(p, invocation, ct);
        if (validated is not null) { db.Entry(row).Reload(); return validated; }
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return ActionOutcome.Refused(Msg("Someone else changed this record at the same time; reload and try again.", "رکورد هم‌زمان توسط کاربر دیگری تغییر کرد؛ دوباره بارگذاری کنید.")); }
        return ActionOutcome.Done(null, null, BeforeAndAfter(entity, before, row));
    }

    public IReadOnlyCollection<string>? ReturnedKeys(JsonObject? parameters) => BeforeAndAfterKeys(Catalog.Get(EntityJson.Str(parameters?["entity"])));
}

public sealed class EntityDeleteAction(IServiceScopeFactory scopes, EntityCatalog catalog) : EntityWriteAction(scopes, catalog, "entity.delete")
{
    protected override string? PermissionOf(EntityRegistration e) => e.DeletePermission;
    protected override bool NeedsMap => false;

    public override IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = base.ValidateParameters(parameters).ToList();
        var entity = Catalog.Get(EntityJson.Str(parameters?["entity"]));
        if (entity is not null && parameters!["deactivate"] is { } d && (!entity.Writable.Contains(EntityJson.Str(d) ?? "") || entity.ClrType.GetProperty(EntityJson.Str(d)!)?.PropertyType != typeof(bool)))
            errors.Add(new("/deactivate", "not-writable", "Def_Err_NotWritable", "deactivate must be a writable bool property."));
        return errors;
    }

    protected override async Task<ActionOutcome> RunAsync(PEMSDbContext db, EntityRegistration entity, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        var row = await FindAsync(db, entity, invocation, ct);
        if (row is null) return NotFound();
        var denied = EntityJson.Denied(p["deny"], entity, row, invocation.Values, invocation.UserName, invocation.Roles);
        if (denied is not null) return ActionOutcome.Refused(denied);
        if (EntityJson.Str(p["deactivate"]) is { } flag) entity.ClrType.GetProperty(flag)!.SetValue(row, false);
        else db.Remove(row);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { db.ChangeTracker.Clear(); return ActionOutcome.Refused(Msg("This record is in use and cannot be deleted.", "این رکورد در حال استفاده است و حذف نمی‌شود.")); }
        return ActionOutcome.Done();
    }
}

public sealed class EntityToggleAction(IServiceScopeFactory scopes, EntityCatalog catalog) : EntityWriteAction(scopes, catalog, "entity.toggle"), IStepResultKeys
{
    protected override string? PermissionOf(EntityRegistration e) => e.EditPermission;
    protected override bool NeedsMap => false;

    public override IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = base.ValidateParameters(parameters).ToList();
        var entity = Catalog.Get(EntityJson.Str(parameters?["entity"]));
        if (entity is not null && (!entity.Writable.Contains(EntityJson.Str(parameters!["property"]) ?? "") || entity.ClrType.GetProperty(EntityJson.Str(parameters["property"]) ?? "")?.PropertyType != typeof(bool)))
            errors.Add(new("/property", "not-writable", "Def_Err_NotWritable", "property must be a writable bool property."));
        return errors;
    }

    protected override async Task<ActionOutcome> RunAsync(PEMSDbContext db, EntityRegistration entity, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        var row = await FindAsync(db, entity, invocation, ct);
        if (row is null) return NotFound();
        var denied = EntityJson.Denied(p["deny"], entity, row, invocation.Values, invocation.UserName, invocation.Roles);
        if (denied is not null) return ActionOutcome.Refused(denied);
        var before = Snapshot(entity, row);   // SCRUM-1164
        var pi = entity.ClrType.GetProperty(EntityJson.Str(p["property"])!)!;
        pi.SetValue(row, !(bool)pi.GetValue(row)!);
        await db.SaveChangesAsync(ct);
        return ActionOutcome.Done(null, null, BeforeAndAfter(entity, before, row));
    }

    public IReadOnlyCollection<string>? ReturnedKeys(JsonObject? parameters) => BeforeAndAfterKeys(Catalog.Get(EntityJson.Str(parameters?["entity"])));
}
