using System.Linq.Expressions;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using static PEMS.Web.Definitions.EntityExpressions;

namespace PEMS.Web.Definitions;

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

    /// <summary>The scope a registration configures.</summary>
    public static EntityRowScope Build(Action<EntityRowScopeBuilder> configure)
    {
        var builder = new EntityRowScopeBuilder();
        configure(builder);
        return builder.Build();
    }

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
        if (EntityAccess.InRole(scope.BypassRoles, roles)) return true;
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
                return Expression.Lambda(Expression.Constant(false), Expression.Parameter(entity.ClrType, "x"));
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
                if (await rule.ConditionAsync(x, context, ct) is { } condition) body = Or(body, condition);
            all = And(all, body ?? Expression.Constant(false));
        }
        return Expression.Lambda(all ?? Expression.Constant(false), x);
    }

    /// <summary>
    /// The row of this key among those the user may see (<paramref name="tracked"/>: to write it); null when there is none, or when <paramref name="id"/> is no key of the entity.
    /// </summary>
    public static async Task<object?> FindAsync(PEMSDbContext db, EntityRegistration entity, string id, LambdaExpression? visible, CancellationToken ct, bool tracked = false)
    {
        if (EntityJson.Convert(entity.ClrType.GetProperty(entity.KeyProperty)!.PropertyType, id) is EntityJson.NotConvertible or null) return null;
        return await Call<Task<object?>>(typeof(EntityRows), nameof(FirstAsync), [entity.ClrType], db, entity.KeyProperty, id, visible, tracked, ct);
    }

    private static async Task<object?> FirstAsync<T>(PEMSDbContext db, string keyProperty, string id, LambdaExpression? visible, bool tracked, CancellationToken ct) where T : class
        => await Of<T>(db, visible, tracked).FirstOrDefaultAsync(EntityJson.KeyEquals<T>(keyProperty, id), ct);
}
