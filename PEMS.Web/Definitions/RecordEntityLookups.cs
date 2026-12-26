using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1006 (ADR-0017): a record field may point to what the platform already has. A lookup with "target": "entity:{Name}" names an entity of the entity catalog (Department,
// Employee, ...); the value is that entity's whole-number key, the record grid's lookups read its label through the catalog with the entity's own read rights, and a select offers
// it through the existing entity-options provider. A user field (a user name) gets its options from user-options. Nothing here names a module or an entity.

public static class RecordEntityLookups
{
    public const string Prefix = ModelTargets.Platform;
    public static readonly Regex EntityTarget = new("^entity:[A-Z][A-Za-z0-9]{0,79}$", RegexOptions.Compiled);

    /// <summary>The entity name of an entity target, or null for a record-type target.</summary>
    public static string? EntityName(string? target) => target is not null && target.StartsWith(Prefix, StringComparison.Ordinal) ? target[Prefix.Length..] : null;

    /// <summary>Why an entity target cannot be used (unknown entity, a key that is not a whole number, a label that is not readable), or null when it can.</summary>
    public static string? Problem(EntityCatalog catalog, string entityName, string? label = null)
    {
        if (catalog.Get(entityName) is not { } entity) return $"'{entityName}' is not an entity of the catalog ({string.Join(", ", catalog.Names.Order(StringComparer.Ordinal))}).";
        var key = entity.ClrType.GetProperty(entity.KeyProperty)?.PropertyType;
        if (key != typeof(int)) return $"the key of {entityName} is not a whole number, so a lookup cannot store it.";
        // SCRUM-1250 (wave 2, P6): a template label reads each property it names
        if (label is not null && RecordLookups.Names(label).FirstOrDefault(n => !Readable(catalog, entity, n)) is { } unreadable) return $"'{unreadable}' is not a readable property of {entityName}.";
        return null;
    }

    /// <summary>SCRUM-1080: a readable property, or a path of one step (<c>EmployeeId.Position</c>): the key property is readable and names an entity of the catalog (the name without Id) whose property is readable.</summary>
    private static bool Readable(EntityCatalog catalog, EntityRegistration entity, string name)
        => !RecordLookups.IsPath(name) ? entity.Readable.Contains(name)
            : name.Split('.') is [var key, var property] && entity.Readable.Contains(key) && catalog.Get(key[..^2])?.Readable.Contains(property) == true;

    /// <summary>
    /// The start check of the lookups of <paramref name="type"/> to platform entities: each names an entity of the catalog with a whole-number key; SCRUM-1302 (E1-A9 part a): a model's names a
    /// readable property as its <c>targetLabel</c> too.
    /// </summary>
    public static IEnumerable<string> Problems(RecordType type, EntityCatalog catalog)
    {
        foreach (var f in type.Fields)
            if (f.Type == "lookup" && EntityName(f.Target) is { } entityName && Problem(catalog, entityName, f.TargetLabel) is { } problem)
                yield return $"{(type.IsModel ? "model" : "record-type")} {type.Key}: the field '{f.Name}': {problem}";
    }

    /// <summary>The labels of the given ids, read with the entity's own read rights; null when the user may not read the entity (the column stays empty).</summary>
    /// <param name="byModel">SCRUM-1250 (E6b): the label is the targetLabel of a model's lookup with <c>"labelWith": "model"</c> (<see cref="ModelLabelWith.Covers"/>) and the caller has checked the
    /// model's read right: the entity's own rights are not asked for this one property.</param>
    public static async Task<Dictionary<int, object?>?> LabelsAsync(IServiceProvider scope, string entityName, string label, IReadOnlyCollection<int> ids, IReadOnlyCollection<string> roles, CancellationToken ct,
        bool byModel = false)
    {
        var catalog = scope.GetRequiredService<EntityCatalog>();
        if (Problem(catalog, entityName, label) is { } problem) throw new GridQueryException($"The lookup to {entityName} is not set up: {problem}");
        var entity = catalog.Get(entityName)!;
        if (!byModel && (await EntityAccess.ReadableAsync(scope, entity, roles, ct) is not { } readable || !EntityAccess.Covers(readable, entity, [label]))) return null;   // SCRUM-1171: a read grant may cover the label
        if (ids.Count == 0) return new Dictionary<int, object?>();
        var db = scope.GetRequiredService<PEMSDbContext>();
        var method = typeof(RecordEntityLookups).GetMethod(nameof(Read), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(entity.ClrType);
        return await (Task<Dictionary<int, object?>>)method.Invoke(null, [db, entity.KeyProperty, label, ids, ct])!;
    }

    /// <summary>
    /// SCRUM-1250 (wave 2, P6): several properties of the given ids (a template label, the <c>columns</c> of a lookup), read as <see cref="LabelsAsync"/> reads one: with the entity's own read
    /// rights, or the model's when <paramref name="byModel"/>; null when the reader may not read one of them.
    /// </summary>
    public static async Task<Dictionary<int, Dictionary<string, object?>>?> ValuesAsync(IServiceProvider scope, string entityName, IReadOnlyList<string> properties, IReadOnlyCollection<int> ids,
        IReadOnlyCollection<string> roles, CancellationToken ct, bool byModel = false)
    {
        var catalog = scope.GetRequiredService<EntityCatalog>();
        foreach (var property in properties)
            if (Problem(catalog, entityName, property) is { } problem) throw new GridQueryException($"The lookup to {entityName} is not set up: {problem}");
        var entity = catalog.Get(entityName) ?? throw new GridQueryException($"The lookup to {entityName} is not set up.");
        if (!byModel && (await EntityAccess.ReadableAsync(scope, entity, roles, ct) is not { } readable || !EntityAccess.Covers(readable, entity, properties))) return null;
        if (ids.Count == 0) return [];
        if (properties.Where(RecordLookups.IsPath).ToList() is { Count: > 0 } paths)   // SCRUM-1080: the keys first, then the rows they point to
        {
            var keys = paths.ToDictionary(p => p, p => p.Split('.')[0], StringComparer.Ordinal);
            var own = await ValuesAsync(scope, entityName, properties.Except(paths).Concat(keys.Values).Distinct(StringComparer.Ordinal).ToList(), ids, roles, ct, byModel);
            foreach (var path in paths)
            {
                var property = path.Split('.')[1];
                var pointed = own is null ? null : await ValuesAsync(scope, keys[path][..^2], [property], own.Values.Select(v => RecordLookups.Id(v[keys[path]])).OfType<int>().Distinct().ToList(), roles, ct, byModel);
                if (own is null || pointed is null) return null;
                foreach (var values in own.Values) values[path] = RecordLookups.Id(values[keys[path]]) is { } to ? pointed.GetValueOrDefault(to)?.GetValueOrDefault(property) : null;
            }
            return own;
        }
        var db = scope.GetRequiredService<PEMSDbContext>();
        var method = typeof(RecordEntityLookups).GetMethod(nameof(ReadMany), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(entity.ClrType);
        return await (Task<Dictionary<int, Dictionary<string, object?>>>)method.Invoke(null, [db, entity.KeyProperty, properties, ids, ct])!;
    }

    private static async Task<Dictionary<int, Dictionary<string, object?>>> ReadMany<T>(PEMSDbContext db, string key, IReadOnlyList<string> properties, IReadOnlyCollection<int> ids, CancellationToken ct) where T : class
    {
        var p = Expression.Parameter(typeof(T), "x");
        var list = ids.ToList();
        var contains = Expression.Call(Expression.Constant(list), typeof(List<int>).GetMethod(nameof(List<int>.Contains))!, Expression.Property(p, key));
        var rows = await db.Set<T>().AsNoTracking().Where(Expression.Lambda<Func<T, bool>>(contains, p)).Take(500).ToListAsync(ct);
        var kp = typeof(T).GetProperty(key)!;
        var read = properties.Distinct(StringComparer.Ordinal).ToDictionary(n => n, n => typeof(T).GetProperty(n)!, StringComparer.Ordinal);
        return rows.ToDictionary(r => (int)kp.GetValue(r)!, r => read.ToDictionary(e => e.Key, e => (object?)System.Convert.ToString(e.Value.GetValue(r), CultureInfo.InvariantCulture), StringComparer.Ordinal));
    }

    private static async Task<Dictionary<int, object?>> Read<T>(PEMSDbContext db, string key, string label, IReadOnlyCollection<int> ids, CancellationToken ct) where T : class
    {
        var p = Expression.Parameter(typeof(T), "x");
        var keyOf = Expression.Property(p, key);
        var list = ids.ToList();
        var contains = Expression.Call(Expression.Constant(list), typeof(List<int>).GetMethod(nameof(List<int>.Contains))!, keyOf);
        var rows = await db.Set<T>().AsNoTracking().Where(Expression.Lambda<Func<T, bool>>(contains, p)).Take(500).ToListAsync(ct);
        var kp = typeof(T).GetProperty(key)!; var lp = typeof(T).GetProperty(label)!;
        return rows.ToDictionary(r => (int)kp.GetValue(r)!, r => (object?)System.Convert.ToString(lp.GetValue(r), CultureInfo.InvariantCulture));
    }
}

/// <summary>
/// The options of a <c>user</c> field (SCRUM-1006): <c>{ "kind": "provider", "provider": "user-options", "parameters": { "activeOnly": true } }</c>. The value is the user name a user field stores,
/// the label the user's full name (the user name when it is empty). SCRUM-1080: <c>"value": "id"</c> gives the user id (for a field that stores one), <c>"exceptSelf": true</c> leaves the signed-in user out,
/// <c>"withEmployee": true</c> keeps only the users with an active employee; inactive users are left out unless <c>activeOnly</c> is false. Any signed-in user may read it, as an assignment picker needs.
/// </summary>
public sealed class UserOptionsProvider(IServiceScopeFactory scopes) : IDataSourceProvider
{
    public const int MaxOptions = 2000;
    public string Key => "user-options";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(System.Text.Json.Nodes.JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        foreach (var flag in new[] { "activeOnly", "exceptSelf", "withEmployee", "byRelation" })
            if (parameters?[flag] is { } a && !(a is System.Text.Json.Nodes.JsonValue av && av.TryGetValue<bool>(out _))) errors.Add(new("/" + flag, "wrong-type", "Def_Err_Type", flag + " is true or false."));
        if (parameters?["firstWithPermission"] is { } right && !(EntityJson.Str(right) is { } name && name.Split('.') is [{ Length: > 0 }, { Length: > 0 }])) errors.Add(new("/firstWithPermission", "wrong-type", "Def_Err_Type", "firstWithPermission is a permission name, as in Module.Action."));
        if (parameters?["readers"] is { } readers && (EntityJson.Names(readers).Count == 0 || EntityJson.Names(readers).Any(string.IsNullOrWhiteSpace))) errors.Add(new("/readers", "wrong-type", "Def_Err_Type", "readers is a list of role names: any other user gets no options."));
        if (parameters?["value"] is { } value && EntityJson.Str(value) is not ("id" or "userName")) errors.Add(new("/value", "wrong-type", "Def_Err_Type", "value is userName (the default, what a user field stores) or id (what a field with a user id stores)."));
        return errors;
    }

    /// <summary>SCRUM-1080: the place of an employee in <c>byRelation</c>: 0 a manager of the reader, 1 a peer, 2 somebody below, 3 anybody else. Pure.</summary>
    public static int RelationRank(PEMS.Application.Organization.OrgRelations relations, int? employee)
        => employee is not { } id ? 3 : relations.ManagerEmployeeIds.Contains(id) ? 0 : relations.PeerEmployeeIds.Contains(id) ? 1 : relations.SubordinateIds.Contains(id) ? 2 : 3;

    /// <summary>SCRUM-1080: whether these roles are given options: every user without <c>readers</c>, else a user with one of its roles. Pure.</summary>
    public static bool MayRead(string? readers, IReadOnlyCollection<string> roles)
        => string.IsNullOrWhiteSpace(readers) || EntityJson.Names(System.Text.Json.Nodes.JsonNode.Parse(readers)).Any(r => roles.Contains(r, StringComparer.OrdinalIgnoreCase));

    public async Task<IReadOnlyList<FieldOption>> LoadAsync(DataSourceRequest request, CancellationToken ct)
    {
        if (!MayRead(request.Parameters.GetValueOrDefault("readers"), request.Roles)) return [];
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var users = db.Users.AsNoTracking();
        if (request.Parameters.GetValueOrDefault("activeOnly") is not "false") users = users.Where(u => u.IsActive);
        // SCRUM-1080: the users whose role holds the right come first; withEmployee does not leave them out
        var right = request.Parameters.GetValueOrDefault("firstWithPermission");
        var holders = string.IsNullOrWhiteSpace(right) ? null : db.UserRoles.Where(ur => db.RolePermissionGrants.Any(g => g.IsActive && g.RoleId == ur.RoleId && db.Permissions.Any(p => p.PermissionId == g.PermissionId && p.IsActive && p.Name == right))).Select(ur => ur.UserId);
        if (request.Parameters.GetValueOrDefault("withEmployee") is "true")   // SCRUM-1080
            users = holders is null ? users.Where(u => db.Employees.Any(e => e.EmployeeId == u.EmployeeId && e.IsActive))
                : users.Where(u => holders.Contains(u.Id) || db.Employees.Any(e => e.EmployeeId == u.EmployeeId && e.IsActive));
        if (request.Parameters.GetValueOrDefault("exceptSelf") is "true") users = users.Where(u => u.UserName != request.UserName);
        var byId = request.Parameters.GetValueOrDefault("value") is "id";
        var ordered = holders is null ? users.OrderBy(u => u.FullName) : users.OrderBy(u => holders.Contains(u.Id) ? 0 : 1).ThenBy(u => u.FullName);
        var rows = await ordered.ThenBy(u => u.UserName).Take(MaxOptions).Select(u => new { u.Id, u.UserName, u.FullName, u.EmployeeId }).ToListAsync(ct);
        if (request.Parameters.GetValueOrDefault("byRelation") is "true"   // SCRUM-1080: the reader's managers first, then the peers, the people below, the others; each by name
            && await db.Users.AsNoTracking().Where(u => u.UserName == request.UserName).Select(u => u.EmployeeId).FirstOrDefaultAsync(ct) is { } own)
        {
            var relations = await scope.ServiceProvider.GetRequiredService<PEMS.Application.Organization.IOrganizationSubordinateResolver>().GetRelationsAsync(own, null, ct);
            rows = rows.OrderBy(r => RelationRank(relations, r.EmployeeId)).ToList();   // a stable sort: the order by name stays inside each group
        }
        return rows.Where(r => !string.IsNullOrEmpty(r.UserName))
            .Select(r => new FieldOption { Value = byId ? r.Id.ToString(CultureInfo.InvariantCulture) : r.UserName!, Label = TranslatableText.Literal(string.IsNullOrWhiteSpace(r.FullName) ? r.UserName! : r.FullName) }).ToList();
    }
}
