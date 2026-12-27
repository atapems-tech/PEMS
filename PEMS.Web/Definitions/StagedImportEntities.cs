using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// the lookups of a staged import to platform entities, and the rows a commit creates when a lookup finds none. A model's lookup field that points to a catalog
// entity (a model over its table) is resolved at stage by the entity's own properties (the profile's code, name, aliases and scope), and with "missing":
// "create" the commit finds or creates the row: the profile's lookup names the entity properties to set (<c>create.values</c>, templates over the row's
// fields), the ones that must exist first (<c>requires</c>) and the scope of the match (<c>scope</c>: entity property to a field of the row, the project of a
// document register). Rights decision: the stage runs with the profile's stage permission and the commit with its commit permission; neither asks the entity's
// own read or create right, because the import is the one place the profile's permission stands for them (as the old import services did), but only the
// properties the entity catalog lists as Readable (stage) and Writable (commit) can be used, so a profile cannot reach what the catalog does not offer. Nothing
// here names an entity or a module.

/// <summary>The entity side of the staged import: candidates for a lookup at stage, find-or-create and links at commit.</summary>
internal sealed class StagedImportEntities(PEMSDbContext db, EntityCatalog catalog)
{
    private static readonly Regex Token = new(@"\{([A-Za-z0-9_.\-]+)(?::([^}]+))?\}", RegexOptions.Compiled);
    private static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);

    // "entity|scope" to the normalised key text to the row's key
    private readonly Dictionary<string, Dictionary<string, int>> _cache = new(StringComparer.Ordinal);
    private readonly List<(string Cache, string Key)> _made = [];

    public static string Normal(string? text) => Spaces.Replace((text ?? "").Trim(), " ").ToLowerInvariant();

    private static bool Blank(object? v) => v is null or DBNull || v is string s && string.IsNullOrWhiteSpace(s);

    /// <summary>A lookup the profile names without a model field: <c>{ entity, ... }</c> (the entity the key of the row stands for); the field of the model
    /// when it has one.</summary>
    public static RecordField? FieldOf(RecordType type, string name, JsonObject? spec)
        => type.Field(name) ?? (Str(spec?["entity"]) is { Length: > 0 } entity
            ? new RecordField(name, "lookup", null, false, 0, 0, false, false, OldTargets.Model(ModelTargets.Platform + entity), null, null, null, null,
                null) { TargetLabel = (Str(spec?["label"]) ?? Str(spec?["name"])) is { } label ? OldTargets.Label(entity, label) : null }
            : null);

    /// <summary>True when the rows of the lookup are read from their table by the columns the profile names; a profile that names fields of the model reads the
    /// model, with its access.</summary>
    public static bool ByColumns(RecordField field, JsonObject spec)
        => OldTargets.TableOf(field.Target) is not null
            && !((Str(spec["code"]) ?? Str(spec["name"])) is { Length: > 0 } name && char.IsAsciiLetterLower(name[0]));

    /// <summary>The property behind the field that labels the lookup; null when the label is a template or none.</summary>
    private static string? LabelOf(EntityRegistration entity, RecordField field)
        => entity.Readable.FirstOrDefault(p => OldTargets.Field(entity.Name, p) == field.TargetLabel);

    // ---- stage: the candidates of a lookup field

    /// <summary>The rows a lookup of an entity can resolve to, within the scope of the profile's <c>scope</c> (entity property to a context value); null when
    /// the entity is not in the catalog.</summary>
    public async Task<IReadOnlyList<StagedImportClassifier.LookupCandidate>?> CandidatesAsync(RecordField field, JsonObject spec,
        IReadOnlyDictionary<string, object?> context, CancellationToken ct)
    {
        if (OldTargets.TableOf(field.Target) is not { } entityName || catalog.Get(entityName) is not { } entity) return null;
        string? Named(string key, string? fallback) => (Str(spec[key]) ?? fallback) is { } name && entity.Readable.Contains(name) ? name : null;
        var code = Named("code", null);
        var title = Named("name", LabelOf(entity, field));
        var aliases = Named("aliases", null);
        var parent = Named("parent", null);
        var active = entity.Readable.Contains("IsActive") ? "IsActive" : null;
        var scope = ScopeOf(entity, spec, name => context.GetValueOrDefault(name));
        if (scope is null) return [];   // a scope the row has no value for: nothing to match
        var agree = StagedImportConfirm.AgreeNames(spec);
        var names = new[] { code, title, aliases, parent, active }.Concat(agree).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        var rows = await RowsAsync(entity, names, scope, ct);
        // parentCode { entity, code, source }: the code of the parent row of each candidate (the parent is named by its text in another column of the file)
        Dictionary<int, string>? parentCodes = null;
        if (parent is not null && spec["parentCode"] is JsonObject parentCode && catalog.Get(Str(parentCode["entity"])) is { } parentEntity
            && Str(parentCode["code"]) is { } parentCodeName && parentEntity.Readable.Contains(parentCodeName))
        {
            var wanted = rows.Where(r => r[parent] is not null).Select(r => Convert.ToInt32(r[parent], CultureInfo.InvariantCulture)).ToHashSet();
            parentCodes = (await RowsAsync(parentEntity, [parentCodeName], new Dictionary<string, object?>(StringComparer.Ordinal), ct))
                .Select(r => (Id: Convert.ToInt32(r[parentEntity.KeyProperty], CultureInfo.InvariantCulture), Code: EntityJson.Show(r[parentCodeName])))
                .Where(x => wanted.Contains(x.Id)).ToDictionary(x => x.Id, x => x.Code);
        }
        return rows.Select(r => new StagedImportClassifier.LookupCandidate(
            Convert.ToInt32(r[entity.KeyProperty], CultureInfo.InvariantCulture),
            code is null ? null : EntityJson.Show(r[code]),
            title is null ? null : EntityJson.Show(r[title]),
            aliases is null ? null : EntityJson.Show(r[aliases])
                .Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            active is null || r[active] is not false,
            parent is not null && r[parent] is { } pv ? Convert.ToInt32(pv, CultureInfo.InvariantCulture) : null,
            parentCodes is not null && parent is not null && r[parent] is { } pk
                ? parentCodes.GetValueOrDefault(Convert.ToInt32(pk, CultureInfo.InvariantCulture)) : null,
            StagedImportConfirm.AgreeValues(agree, r))).ToList();
    }

    /// <summary>
    /// the rows of a catalog entity for <see cref="StagedImportFill"/>, in key order: the one of key <paramref name="id"/> (when given) that also holds the
    /// <paramref name="where"/> values. Each row has the entity's Readable properties and its key, nothing else; null when the entity is not in the catalog or
    /// a where name is not a Readable property.
    /// </summary>
    public async Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>?> ReadAsync(string entityName, object? id, IReadOnlyDictionary<string, object?> where,
        CancellationToken ct)
    {
        if (catalog.Get(entityName) is not { } entity) return null;
        var filter = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (id is not null) filter[entity.KeyProperty] = id;
        foreach (var (property, value) in where)
        {
            if (!entity.Readable.Contains(property) || entity.ClrType.GetProperty(property) is null) return null;
            filter[property] = value;
        }
        var readable = entity.Readable.Where(n => entity.ClrType.GetProperty(n) is not null).ToList();
        var rows = await RowsAsync(entity, readable, filter, ct);
        return rows.OrderBy(r => Convert.ToInt32(r[entity.KeyProperty], CultureInfo.InvariantCulture)).Select(r => (IReadOnlyDictionary<string, object?>)r)
            .ToList();
    }

    /// <summary>The scope of a lookup as entity property to value; empty when it names none; null when a scope field has no value (a Readable check applies to
    /// each property).</summary>
    private static Dictionary<string, object?>? ScopeOf(EntityRegistration entity, JsonObject spec, Func<string, object?> value)
    {
        var scope = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (spec["scope"] is not JsonObject given) return scope;
        foreach (var (property, from) in given)
        {
            if (!entity.Readable.Contains(property) || Str(from) is not { } fieldName) return null;
            var v = value(fieldName);
            if (Blank(v)) return null;
            scope[property] = v;
        }
        return scope;
    }

    /// <summary>The problem of a profile lookup of an entity (an unknown or unreadable property), or null.</summary>
    public string? Problem(RecordField field, JsonObject spec)
    {
        if (OldTargets.TableOf(field.Target) is not { } entityName || catalog.Get(entityName) is not { } entity)
            return $"'{field.Target}' is not an entity of the catalog.";
        foreach (var key in new[] { "code", "name", "aliases", "parent" })
            if (Str(spec[key]) is { } n && !entity.Readable.Contains(n)) return $"'{n}' is not a readable property of {entity.Name}.";
        foreach (var n in StagedImportConfirm.AgreeNames(spec))
            if (!entity.Readable.Contains(n)) return $"'{n}' is not a readable property of {entity.Name}.";
        foreach (var (property, _) in spec["scope"] as JsonObject ?? [])
            if (!entity.Readable.Contains(property)) return $"'{property}' is not a readable property of {entity.Name}.";
        if (spec["parentCode"] is JsonObject parentCode)   // the parent entity and its code property
        {
            if (catalog.Get(Str(parentCode["entity"])) is not { } parentEntity) return $"'{Str(parentCode["entity"])}' is not an entity of the catalog.";
            if (Str(parentCode["code"]) is not { } parentCodeName || !parentEntity.Readable.Contains(parentCodeName))
                return $"'{Str(parentCode["code"])}' is not a readable property of {parentEntity.Name}.";
        }
        return null;
    }

    // ---- commit: find or create

    /// <summary>The lookups of <paramref name="names"/> in the order they can be made: one whose <c>create</c> values or <c>requires</c> name another lookup of
    /// the set (<c>{vendor}</c>) comes after it; else the order of the profile.</summary>
    public static IReadOnlyList<string> Order(JsonObject specs, IEnumerable<string> names)
    {
        var pending = specs.Select(s => s.Key).Where(names.ToHashSet(StringComparer.Ordinal).Contains).ToList();
        var done = new List<string>();
        while (pending.Count > 0)
        {
            var next = pending.FirstOrDefault(n => !Needs(specs[n], pending.Where(o => o != n))) ?? pending[0];   // a cycle is made in the profile's order
            done.Add(next);
            pending.Remove(next);
        }
        return done;
    }

    private static bool Needs(JsonNode? spec, IEnumerable<string> others)
    {
        var create = (spec as JsonObject)?["create"] as JsonObject;
        var used = EntityJson.Names(create?["requires"]).ToHashSet(StringComparer.Ordinal);
        foreach (var (_, template) in create?["values"] as JsonObject ?? [])
            if (Str(template) is { } text)
                foreach (Match m in Token.Matches(text)) used.Add(m.Groups[1].Value);
        return others.Any(used.Contains);
    }

    /// <summary>The mark to <see cref="Forget"/> back to: a row that is rolled back takes the rows it created out of the caches.</summary>
    public int Mark => _made.Count;

    public void Forget(int mark)
    {
        for (var i = _made.Count - 1; i >= mark; i--)
        {
            if (_cache.TryGetValue(_made[i].Cache, out var map)) map.Remove(_made[i].Key);
            _made.RemoveAt(i);
        }
    }

    /// <summary>
    /// The key of the row of <paramref name="field"/>'s entity that holds <paramref name="text"/> (by the spec's key property, in the spec's scope), made when
    /// there is none with the spec's <c>create.values</c>. Id null and no refusal: a <c>requires</c> field is empty, so the field stays empty.
    /// <paramref name="token"/> gives the value of a field of the row.
    /// </summary>
    public async Task<(int? Id, TranslatableText? Refusal)> EnsureAsync(RecordField field, JsonObject spec, string text, Func<string, object?> token,
        CancellationToken ct)
    {
        if (OldTargets.TableOf(field.Target) is not { } entityName || catalog.Get(entityName) is not { } entity || spec["create"] is not JsonObject create)
            return (null, Msg($"The lookup {field.Name} cannot create rows.", $"فیلد {field.Name} نمی‌تواند ردیف بسازد."));
        foreach (var required in EntityJson.Names(create["requires"]))
            if (Blank(token(required))) return (null, null);
        var match = EntityJson.Names(spec["match"]);
        var keyProperty = (match.Contains("code") ? Str(spec["code"]) : null) ?? Str(spec["name"]) ?? LabelOf(entity, field);
        if (keyProperty is null || !entity.Readable.Contains(keyProperty))
            return (null, Msg($"The lookup {field.Name} has no key property.", $"فیلد {field.Name} ویژگی کلید ندارد."));
        // a scope field is empty: the field stays empty, as for a blank required field, and no row is searched or made outside the scope
        if (ScopeOf(entity, spec, token) is not { } scope) return (null, null);
        var cacheKey = entity.Name + "|" + string.Join(",", scope.Select(s => s.Key + "=" + EntityJson.Show(s.Value)));
        if (!_cache.TryGetValue(cacheKey, out var map))
        {
            map = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var r in await RowsAsync(entity, [keyProperty], scope, ct))
                if (!Blank(r[keyProperty]))
                    map.TryAdd(Normal(EntityJson.Show(r[keyProperty])), Convert.ToInt32(r[entity.KeyProperty], CultureInfo.InvariantCulture));
            _cache[cacheKey] = map;
        }
        var normal = Normal(text);
        if (map.TryGetValue(normal, out var found)) return (found, null);

        var (row, refusal) = Build(entity, create["values"] as JsonObject ?? [], name => name == "text" ? text.Trim() : token(name));
        if (refusal is not null) return (null, refusal);
        var id = await InsertAsync(entity, row!, ct);
        map[normal] = id;
        _made.Add((cacheKey, normal));
        return (id, null);
    }

    /// <summary>What a link did: the refusal, the key of the row it made or found (null when its <c>when</c> had nothing to say), and whether it made the
    /// row.</summary>
    public sealed record Linked(TranslatableText? Refusal, int? Id, bool Made);

    /// <summary>
    /// A row of an entity made once for a pair of values: <c>{ entity, when, unique, values }</c>. It is made only when the <c>when</c> field (or one of the
    /// listed fields) has a value and no row of the entity already holds the <c>unique</c> properties' values (the link between a transmittal and a document);
    /// then the row found is the answer. The key of the row is also the answer when it is made.
    /// </summary>
    public async Task<Linked> LinkAsync(JsonObject link, Func<string, object?> token, CancellationToken ct)
    {
        if (catalog.Get(Str(link["entity"])) is not { } entity)
            return new(Msg("The link names an entity that is not in the catalog.", "پیوند به موجودیتی اشاره دارد که در فهرست نیست."), null, false);
        var whens = link["when"] is JsonArray ? EntityJson.Names(link["when"]) : Str(link["when"]) is { } single ? [single] : (IReadOnlyList<string>)[];
        if (whens.Count > 0 && whens.All(w => Blank(token(w)))) return new(null, null, false);
        var (row, refusal) = Build(entity, link["values"] as JsonObject ?? [], token);
        if (refusal is not null) return new(refusal, null, false);
        var unique = EntityJson.Names(link["unique"]);
        if (unique.Count > 0)
        {
            var where = unique.ToDictionary(n => n, n => entity.ClrType.GetProperty(n)?.GetValue(row), StringComparer.Ordinal);
            if ((await RowsAsync(entity, unique, where, ct)) is { Count: > 0 } found)
                return new(null, Convert.ToInt32(found[0][entity.KeyProperty], CultureInfo.InvariantCulture), false);
        }
        return new(null, await InsertAsync(entity, row!, ct), true);
    }

    /// <summary>Sets one writable property of the row of an entity (the chain of a link: the older revision names the newer).</summary>
    public async Task<TranslatableText?> SetAsync(string entityName, int id, string property, object? value, CancellationToken ct)
    {
        if (catalog.Get(entityName) is not { } entity || !entity.Writable.Contains(property) || entity.ClrType.GetProperty(property) is not { } pi)
            return Msg($"'{property}' is not a writable property of {entityName}.", $"«{property}» ویژگی قابل نوشتن {entityName} نیست.");
        var row = await db.FindAsync(entity.ClrType, [id], ct);
        if (row is null) return null;
        EntityJson.SetValue(pi, row, value);
        await db.SaveChangesAsync(ct);
        db.Entry(row).State = EntityState.Detached;
        return null;
    }

    /// <summary>A new row of <paramref name="entity"/> with the properties of <paramref name="values"/> (templates over the row, <c>{field}</c> or
    /// <c>{field:format}</c>), each a Writable property of the catalog.</summary>
    private static (object? Row, TranslatableText? Refusal) Build(EntityRegistration entity, JsonObject values, Func<string, object?> token)
    {
        var row = Activator.CreateInstance(entity.ClrType)!;
        foreach (var (property, template) in values)
        {
            var pi = entity.ClrType.GetProperty(property);
            if (pi is null || !entity.Writable.Contains(property))
                return (null, Msg($"'{property}' is not a writable property of {entity.Name}.", $"«{property}» ویژگی قابل نوشتن {entity.Name} نیست."));
            object? value;
            if (template is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.String)
            {
                var typed = Expand((string?)v ?? "", token);
                value = typed is null ? null : pi.PropertyType.IsInstanceOfType(typed) ? typed : EntityJson.Convert(pi.PropertyType, EntityJson.Show(typed));
            }
            else value = EntityJson.Convert(pi.PropertyType, template);
            if (value is EntityJson.NotConvertible) return (null, Msg($"The value of '{property}' does not fit.", $"مقدار «{property}» معتبر نیست."));
            EntityJson.SetValue(pi, row, value);
        }
        return (row, null);
    }

    /// <summary>A template with tokens (<see cref="StagedImportTemplates"/>): one token alone is its value as it is (an id stays a number), else the tokens are
    /// replaced by their text; <c>{now}</c> is the time of the import.</summary>
    private static object? Expand(string template, Func<string, object?> token) => StagedImportTemplates.Expand(template, token);

    private async Task<int> InsertAsync(EntityRegistration entity, object row, CancellationToken ct)
    {
        entity.BeforeCreate?.Invoke(row);
        db.Add(row);
        await db.SaveChangesAsync(ct);
        var id = Convert.ToInt32(entity.ClrType.GetProperty(entity.KeyProperty)!.GetValue(row), CultureInfo.InvariantCulture);
        db.Entry(row).State = EntityState.Detached;
        return id;
    }

    // ---- reading rows of an entity by reflection (the properties asked for and the key)

    private Task<List<Dictionary<string, object?>>> RowsAsync(EntityRegistration entity, IReadOnlyCollection<string> properties,
        IReadOnlyDictionary<string, object?> where, CancellationToken ct)
        => (Task<List<Dictionary<string, object?>>>)typeof(StagedImportEntities).GetMethod(nameof(Read), BindingFlags.NonPublic | BindingFlags.Instance)!
            .MakeGenericMethod(entity.ClrType).Invoke(this, [entity.KeyProperty, properties, where, ct])!;

    private async Task<List<Dictionary<string, object?>>> Read<T>(string key, IReadOnlyCollection<string> properties,
        IReadOnlyDictionary<string, object?> where, CancellationToken ct) where T : class
    {
        IQueryable<T> query = db.Set<T>().AsNoTracking();
        foreach (var (name, value) in where)
        {
            var p = Expression.Parameter(typeof(T), "x");
            var pi = typeof(T).GetProperty(name)!;
            var underlying = Nullable.GetUnderlyingType(pi.PropertyType) ?? pi.PropertyType;
            var constant = Expression.Constant(value is null ? null : Convert.ChangeType(value, underlying, CultureInfo.InvariantCulture), pi.PropertyType);
            query = query.Where(Expression.Lambda<Func<T, bool>>(Expression.Equal(Expression.Property(p, pi), constant), p));
        }
        var rows = await query.ToListAsync(ct);
        var names = properties.Append(key).Distinct(StringComparer.Ordinal).ToList();
        return rows.Select(r => names.ToDictionary(n => n, n => typeof(T).GetProperty(n)!.GetValue(r), StringComparer.Ordinal)).ToList();
    }
}
