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
    public const string Prefix = "entity:";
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
        if (label is not null && RecordLookups.Names(label).FirstOrDefault(n => !entity.Readable.Contains(n)) is { } unreadable) return $"'{unreadable}' is not a readable property of {entityName}.";
        return null;
    }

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
/// the label the user's full name (the user name when it is empty); inactive users are left out unless <c>activeOnly</c> is false. Any signed-in user may read it, as an assignment picker needs.
/// </summary>
public sealed class UserOptionsProvider(IServiceScopeFactory scopes) : IDataSourceProvider
{
    public const int MaxOptions = 2000;
    public string Key => "user-options";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(System.Text.Json.Nodes.JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        if (parameters?["activeOnly"] is { } a && !(a is System.Text.Json.Nodes.JsonValue av && av.TryGetValue<bool>(out _))) errors.Add(new("/activeOnly", "wrong-type", "Def_Err_Type", "activeOnly is true or false."));
        return errors;
    }

    public async Task<IReadOnlyList<FieldOption>> LoadAsync(DataSourceRequest request, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var users = db.Users.AsNoTracking();
        if (request.Parameters.GetValueOrDefault("activeOnly") is not "false") users = users.Where(u => u.IsActive);
        var rows = await users.OrderBy(u => u.FullName).ThenBy(u => u.UserName).Take(MaxOptions).Select(u => new { u.UserName, u.FullName }).ToListAsync(ct);
        return rows.Where(r => !string.IsNullOrEmpty(r.UserName))
            .Select(r => new FieldOption { Value = r.UserName!, Label = TranslatableText.Literal(string.IsNullOrWhiteSpace(r.FullName) ? r.UserName! : r.FullName) }).ToList();
    }
}
