using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// The lookups of a staged import to platform entities, and the rows a commit creates when a lookup finds none. Rights decision: the stage runs with the
// profile's stage permission and the commit with its commit permission.

/// <summary>The entity side of the staged import: candidates for a lookup at stage, find-or-create and links at commit.</summary>
internal sealed class StagedImportEntities(PEMSDbContext db, EntityCatalog catalog)
{
    private static readonly Regex Token = new(@"\{([A-Za-z0-9_.\-]+)(?::([^}]+))?\}", RegexOptions.Compiled);
    private static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);

    // "entity|scope" to the normalised key text to the row's key
    private readonly Dictionary<string, Dictionary<string, int>> _cache = new(StringComparer.Ordinal);
    private readonly List<(string Cache, string Key)> _made = [];
    private readonly Dictionary<string, Table?> _tables = new(StringComparer.Ordinal);

    public static string Normal(string? text) => Spaces.Replace((text ?? "").Trim(), " ").ToLowerInvariant();

    private static bool Blank(object? v) => v is null or DBNull || v is string s && string.IsNullOrWhiteSpace(s);

    /// <summary>A lookup the profile names without a model field: <c>{ entity,... }</c> (the entity the key of the row stands for); the field of the model when
    /// it has one.</summary>
    public static RecordField? FieldOf(RecordModel type, string name, JsonObject? spec)
        => type.Field(name) ?? (Str(spec?["entity"]) is { Length: > 0 } entity
            ? new RecordField(name, "lookup", Target: OldTargets.Model(ModelTargets.Platform + entity))
                { TargetLabel = (Str(spec?["label"]) ?? Str(spec?["name"])) is { } label ? OldTargets.Label(entity, label) : null }
            : null);

    /// <summary>True when the rows of the lookup are read from their table by the columns the profile names; a profile that names fields of the model reads the
    /// model, with its access.</summary>
    public static bool ByColumns(RecordField field, JsonObject spec)
        => OldTargets.TableOf(field.Target) is not null
            && !((Str(spec["code"]) ?? Str(spec["name"])) is { Length: > 0 } name && char.IsAsciiLetterLower(name[0]));

    private static string? LabelOf(Table table, RecordField field)
        => table.Rows.Columns.Keys.FirstOrDefault(c => OldTargets.Field(table.Name, c) == field.TargetLabel);

    // ---- stage: the candidates of a lookup field

    /// <summary>The rows a lookup of an entity can resolve to, within the scope of the profile's <c>scope</c> (entity property to a context value); null when
    /// the entity is not in the catalog.</summary>
    public async Task<IReadOnlyList<StagedImportClassifier.LookupCandidate>?> CandidatesAsync(RecordField field, JsonObject spec,
        IReadOnlyDictionary<string, object?> context, CancellationToken ct)
    {
        if (await OpenAsync(OldTargets.TableOf(field.Target), ct) is not { } table) return null;
        string? Named(string key, string? fallback) => (Str(spec[key]) ?? fallback) is { } name && table.Has(name) ? name : null;
        var code = Named("code", null);
        var title = Named("name", LabelOf(table, field));
        var aliases = Named("aliases", null);
        var parent = Named("parent", null);
        var active = table.Has("IsActive") ? "IsActive" : null;
        var scope = ScopeOf(table, spec, name => context.GetValueOrDefault(name));
        if (scope is null) return [];   // a scope the row has no value for: nothing to match
        var agree = StagedImportConfirm.AgreeNames(spec);
        var names = new[] { code, title, aliases, parent, active }.Concat(agree).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        var rows = await table.Rows.ReadAsync(names, scope, ct);
        // parentCode { entity, code, source }: the code of the parent row of each candidate (the parent is named by its text in another column of the file)
        Dictionary<int, string>? parentCodes = null;
        if (parent is not null && spec["parentCode"] is JsonObject parentCode && await OpenAsync(Str(parentCode["entity"]), ct) is { } parents
            && Str(parentCode["code"]) is { } parentCodeName && parents.Has(parentCodeName))
        {
            var wanted = rows.Where(r => r[parent] is not null).Select(r => Convert.ToInt32(r[parent], CultureInfo.InvariantCulture)).ToHashSet();
            parentCodes = (await parents.Rows.ReadAsync([parentCodeName], new Dictionary<string, object?>(), ct))
                .Select(r => (Id: parents.Rows.KeyOf(r), Code: EntityJson.Show(r[parentCodeName])))
                .Where(x => wanted.Contains(x.Id)).ToDictionary(x => x.Id, x => x.Code);
        }
        return rows.Select(r => Candidate(r, table.Right.KeyProperty, active, (code, title, aliases, parent), agree))
            .Select(c => c with { ParentCode = c.ParentId is { } above ? parentCodes?.GetValueOrDefault(above) : null }).ToList();
    }

    /// <summary>A row a lookup can resolve to; a name that is null is not read.</summary>
    public static StagedImportClassifier.LookupCandidate Candidate(IReadOnlyDictionary<string, object?> row, string key, string? active,
        (string? Code, string? Title, string? Aliases, string? Parent) names, IReadOnlyList<string> agree)
    {
        string? Text(string? name) => name is null ? null : EntityJson.Show(row[name]);
        return new(Convert.ToInt32(row[key], CultureInfo.InvariantCulture), Text(names.Code), Text(names.Title),
            Text(names.Aliases)?.Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            active is null || row[active] is not false,
            names.Parent is { } parent && row[parent] is { } above ? Convert.ToInt32(above, CultureInfo.InvariantCulture) : null,
            Compared: StagedImportConfirm.AgreeValues(agree, row));
    }

    /// <summary>The rows of a catalog entity for <see cref="StagedImportFill"/>, in key order: the one of key <paramref name="id"/> (when given) that also
    /// holds the <paramref name="where"/> values.</summary>
    public async Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>?> ReadAsync(string entityName, object? id, IReadOnlyDictionary<string, object?> where,
        CancellationToken ct)
    {
        if (await OpenAsync(entityName, ct) is not { } table || !where.Keys.All(table.Has)) return null;
        var filter = new Dictionary<string, object?>(where, StringComparer.Ordinal);
        if (id is not null) filter[table.Right.KeyProperty] = id;
        return await table.Rows.ReadAsync([], filter, ct);
    }

    private static Dictionary<string, object?>? ScopeOf(Table table, JsonObject spec, Func<string, object?> value)
    {
        var scope = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (spec["scope"] is not JsonObject given) return scope;
        foreach (var (property, from) in given)
        {
            if (!table.Has(property) || Str(from) is not { } fieldName) return null;
            var v = value(fieldName);
            if (Blank(v)) return null;
            scope[property] = v;
        }
        return scope;
    }

    /// <summary>The problem of a profile lookup of an entity (an unknown or unreadable property), or null.</summary>
    public async Task<string?> ProblemAsync(RecordField field, JsonObject spec, CancellationToken ct)
    {
        if (await OpenAsync(OldTargets.TableOf(field.Target), ct) is not { } table)
            return $"'{field.Target}' is not an entity of the catalog.";
        foreach (var key in new[] { "code", "name", "aliases", "parent" })
            if (Str(spec[key]) is { } n && !table.Has(n)) return $"'{n}' is not a readable property of {table.Name}.";
        foreach (var n in StagedImportConfirm.AgreeNames(spec))
            if (!table.Has(n)) return $"'{n}' is not a readable property of {table.Name}.";
        foreach (var (property, _) in spec["scope"] as JsonObject ?? [])
            if (!table.Has(property)) return $"'{property}' is not a readable property of {table.Name}.";
        if (spec["parentCode"] is JsonObject parentCode)   // the parent entity and its code property
        {
            if (await OpenAsync(Str(parentCode["entity"]), ct) is not { } parents) return $"'{Str(parentCode["entity"])}' is not an entity of the catalog.";
            if (!parents.Has(Str(parentCode["code"]))) return $"'{Str(parentCode["code"])}' is not a readable property of {parents.Name}.";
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

    /// <summary>The key of the row of <paramref name="field"/>'s entity that holds <paramref name="text"/> (by the spec's key property, in the spec's scope),
    /// made when there is none with the spec's <c>create.values</c>. Id null and no refusal: a <c>requires</c> field is empty, so the field stays
    /// empty.</summary>
    public async Task<(int? Id, TranslatableText? Refusal)> EnsureAsync(RecordField field, JsonObject spec, string text, Func<string, object?> token,
        CancellationToken ct)
    {
        if (await OpenAsync(OldTargets.TableOf(field.Target), ct) is not { } table || spec["create"] is not JsonObject create)
            return (null, EngineText("stagedImport.lookupCannotCreateRows", field.Name));
        foreach (var required in EntityJson.Names(create["requires"]))
            if (Blank(token(required))) return (null, null);
        var match = EntityJson.Names(spec["match"]);
        var keyProperty = (match.Contains("code") ? Str(spec["code"]) : null) ?? Str(spec["name"]) ?? LabelOf(table, field);
        if (keyProperty is null || !table.Has(keyProperty))
            return (null, EngineText("stagedImport.lookupNoKeyProperty", field.Name));
        // a scope field is empty: the field stays empty, as for a blank required field, and no row is searched or made outside the scope
        if (ScopeOf(table, spec, token) is not { } scope) return (null, null);
        var cacheKey = table.Name + "|" + string.Join(",", scope.Select(s => s.Key + "=" + EntityJson.Show(s.Value)));
        if (!_cache.TryGetValue(cacheKey, out var map))
        {
            map = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var r in await table.Rows.ReadAsync([keyProperty], scope, ct))
                if (!Blank(r[keyProperty])) map.TryAdd(Normal(EntityJson.Show(r[keyProperty])), table.Rows.KeyOf(r));
            _cache[cacheKey] = map;
        }
        var normal = Normal(text);
        if (map.TryGetValue(normal, out var found)) return (found, null);

        var (row, refusal) = Build(table, create["values"] as JsonObject ?? [], name => name == "text" ? text.Trim() : token(name));
        if (refusal is not null) return (null, refusal);
        var id = await table.Rows.InsertAsync(row, ct);
        map[normal] = id;
        _made.Add((cacheKey, normal));
        return (id, null);
    }

    /// <summary>What a link did: the refusal, the key of the row it made or found (null when its <c>when</c> had nothing to say), and whether it made the
    /// row.</summary>
    public sealed record Linked(TranslatableText? Refusal, int? Id, bool Made);

    /// <summary>A row of an entity made once for a pair of values: <c>{ entity, when, unique, values }</c>.</summary>
    public async Task<Linked> LinkAsync(JsonObject link, Func<string, object?> token, CancellationToken ct)
    {
        if (await OpenAsync(Str(link["entity"]), ct) is not { } table)
            return new(EngineText("stagedImport.linkNamesEntityNotCatalog"), null, false);
        var whens = link["when"] is JsonArray ? EntityJson.Names(link["when"]) : Str(link["when"]) is { } single ? [single] : (IReadOnlyList<string>)[];
        if (whens.Count > 0 && whens.All(w => Blank(token(w)))) return new(null, null, false);
        var (row, refusal) = Build(table, link["values"] as JsonObject ?? [], token);
        if (refusal is not null) return new(refusal, null, false);
        var unique = EntityJson.Names(link["unique"]);
        if (unique.Count > 0)
        {
            var where = unique.ToDictionary(n => n, n => row.GetValueOrDefault(n), StringComparer.Ordinal);
            if ((await table.Rows.ReadAsync(unique, where, ct)) is [var found, ..]) return new(null, table.Rows.KeyOf(found), false);
        }
        return new(null, await table.Rows.InsertAsync(row, ct), true);
    }

    /// <summary>Sets one writable property of the row of an entity (the chain of a link: the older revision names the newer).</summary>
    public async Task<TranslatableText?> SetAsync(string entityName, int id, string property, object? value, CancellationToken ct)
    {
        if (await OpenAsync(entityName, ct) is not { } table || table.Writable(property) is null)
            return EngineText("stagedImport.notWritableProperty", property, entityName);
        await table.Rows.UpdateAsync(id, new Dictionary<string, object?> { [property] = value }, ct);
        return null;
    }

    private static (Dictionary<string, object?> Row, TranslatableText? Refusal) Build(Table table, JsonObject values, Func<string, object?> token)
    {
        var row = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (name, template) in values)
        {
            if (table.Writable(name) is not { } column) return (row, EngineText("stagedImport.notWritableProperty", name, table.Name));
            var typed = Str(template) is { } written ? Expand(written, token) : null;
            var value = Str(template) is null ? EntityJson.Convert(column.Type, template)
                : typed is null || column.Type.IsInstanceOfType(typed) ? typed : EntityJson.Convert(column.Type, EntityJson.Show(typed));
            if (value is EntityJson.NotConvertible) return (row, EngineText("stagedImport.valueDoesNotFit", name));
            row[name] = value;
        }
        return (row, null);
    }

    /// <summary>A template with tokens (<see cref="StagedImportTemplates"/>): one token alone is its value as it is (an id stays a number), else the tokens are
    /// replaced by their text; <c>{now}</c> is the time of the import.</summary>
    private static object? Expand(string template, Func<string, object?> token) => StagedImportTemplates.Expand(template, token);

    /// <summary>A table a definition names: who may write it, and its rows.</summary>
    private sealed record Table(EntityRegistration Right, TableRows Rows)
    {
        public string Name => Right.Name;
        public bool Has(string? column) => column is not null && Rows.Columns.ContainsKey(column);
        public TableColumn? Writable(string column) => Right.Writable.Contains(column) ? Rows.Columns.GetValueOrDefault(column) : null;
    }

    private async Task<Table?> OpenAsync(string? name, CancellationToken ct)
    {
        if (name is null || catalog.Get(name) is not { } right) return null;
        if (!_tables.TryGetValue(name, out var table))
            _tables[name] = table = await db.TableAsync(name, ct) is { } rows ? new(right, rows) : null;
        return table;
    }
}
