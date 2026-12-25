using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using static PEMS.Web.Definitions.EntityExpressions;

namespace PEMS.Web.Definitions;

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

    /// <summary>The rows of the rule, or (<paramref name="shared"/>) the rows whose property holds no value.</summary>
    protected static Expression? OrEmpty(Expression? own, ParameterExpression x, string property, bool shared)
        => shared ? Or(own, Same(x, x.Type.GetProperty(property)!, null)) : own;

    /// <summary>What is wrong with a property of the row that may hold no value, or null; <paramref name="so"/> ends the text.</summary>
    protected static string? NeverEmpty(PropertyInfo property, string so) => CanBeEmpty(property.PropertyType) ? null : $"'{property.Name}' cannot be empty{so}.";
}

/// <summary>
/// SCRUM-1154: the rows whose <paramref name="Property"/> holds the user's id (<paramref name="Key"/>: the user id or the employee id). <paramref name="Stamp"/>: a new row gets that id, and only
/// the bypass changes it. <paramref name="SharedWhenEmpty"/>: a row without a value is read by everyone and written only with the bypass.
/// </summary>
public sealed record EntityOwnerRule(string Property, EntityUserKey Key = EntityUserKey.UserId, bool Stamp = false, bool SharedWhenEmpty = false) : EntityRowRule
{
    public override Task<Expression?> ConditionAsync(ParameterExpression x, EntityRowContext context, CancellationToken ct)
    {
        var own = context.User.Of(Key) is int id ? Same(x, x.Type.GetProperty(Property)!, id) : null;
        return Task.FromResult(OrEmpty(own, x, Property, SharedWhenEmpty && !context.ForWrite));
    }

    public override string? Check(Type type)
    {
        var pi = type.GetProperty(Property);
        if (pi is null) return $"no property '{Property}' for the row scope.";
        if (Plain(pi.PropertyType) != typeof(int)) return $"'{Property}' is not a user or employee id (int).";
        return SharedWhenEmpty ? NeverEmpty(pi, ", so no row is shared") : null;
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
            var values = await Call<Task<List<object>>>(typeof(EntityMemberRule), nameof(ValuesAsync), [Member, Member.GetProperty(MemberProperty)!.PropertyType], this, context.Db, id, ct);
            if (values.Count > 0) member = In(x, x.Type.GetProperty(Property)!, values);
        }
        return OrEmpty(member, x, Property, SharedWhenEmpty && !context.ForWrite);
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
        return (await employees.Select(Value<PEMS.Domain.Entities.Employee>(UserAttribute)).Take(1).ToListAsync(ct)).FirstOrDefault();
    }

    /// <summary>The distinct member values of the user (one small query; the rows are then matched with a list).</summary>
    private static async Task<List<object>> ValuesAsync<TMember, TValue>(EntityMemberRule rule, PEMSDbContext db, object id, CancellationToken ct) where TMember : class
    {
        var m = Expression.Parameter(typeof(TMember), "m");
        var body = Same(m, typeof(TMember).GetProperty(rule.MemberUser)!, id);
        foreach (var (name, allowed) in rule.MemberWhere ?? new Dictionary<string, object[]>())
            body = And(body, In(m, typeof(TMember).GetProperty(name)!, allowed));
        var value = Expression.Lambda<Func<TMember, TValue>>(Expression.Property(m, rule.MemberProperty), m);
        var rows = await db.Set<TMember>().AsNoTracking().Where(Where<TMember>(body, m)).Select(value).Distinct().ToListAsync(ct);
        return rows.Where(v => v is not null).Select(v => (object)v!).ToList();
    }

    public override string? Check(Type type)
    {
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
        return SharedWhenEmpty ? NeverEmpty(pi, ", so no row is shared") : null;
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
            body = And(body, part);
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
            if (await rule.ConditionAsync(x, context, ct) is { } part) body = Or(body, part);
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
        var predicate = EntityFilters.PredicateOf(entity, EntityFilters.FromWhere(Operators()), context.Catalog);   // SCRUM-1186: a path resolves in the entity's catalog
        return Task.FromResult<Expression?>(predicate is null ? Expression.Constant(true) : EntityFilters.Inline(predicate, x));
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
        => Task.FromResult(OrEmpty(null, x, Property, shared: true));

    public override string? Check(Type type)
    {
        var pi = type.GetProperty(Property);
        if (pi is null) return $"no property '{Property}' for the row scope.";
        return NeverEmpty(pi, "");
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
        var member = Expression.Property(x, pi);
        if (visible is null) return CanBeEmpty(pi.PropertyType) ? Expression.NotEqual(member, Expression.Constant(null, pi.PropertyType)) : Expression.Constant(true);
        // the parent keys as a subquery (IN (SELECT key FROM parent WHERE visible)), never a list in memory
        var key = parent.ClrType.GetProperty(parent.KeyProperty)!;
        var keys = Call<IQueryable>(typeof(EntityParentRule), nameof(Keys), [parent.ClrType, key.PropertyType], context.Db, visible, key).Expression;
        Expression Among(Expression value) => Expression.Call(typeof(Queryable), nameof(Queryable.Contains), [key.PropertyType], keys, value);
        return pi.PropertyType == key.PropertyType ? Among(member) : Expression.AndAlso(Expression.Property(member, "HasValue"), Among(Expression.Property(member, "Value")));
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
        if (catalog?.Get(Parent) is not { } parent || parent.Name == entity.Name) return $"the parent entity '{Parent}' is not registered before {entity.Name}.";
        var key = parent.ClrType.GetProperty(parent.KeyProperty)!.PropertyType;
        var fk = entity.ClrType.GetProperty(Property)!.PropertyType;
        if (Plain(fk) != Plain(key) || key != Plain(key)) return $"'{Property}' and the key of {Parent} are not of the same type.";
        return null;
    }
}
