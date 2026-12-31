using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>The rows of other models an import reads, finds or makes: the candidates of a lookup, the row a lookup or a link makes, the rows of a fill. They
/// are written as the records of their model are. The stage runs with the profile's stage permission and the commit with its commit permission, so a made row
/// asks for no other right.</summary>
internal sealed class StagedImportRows(IServiceProvider services, PEMSDbContext db, string? userName, IReadOnlyCollection<string> roles)
{
    private static readonly Regex Token = new(@"\{([A-Za-z0-9_.\-]+)(?::([^}]+))?\}", RegexOptions.Compiled);
    private static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);

    // "model|scope" to the normalised key text to the row's id
    private readonly Dictionary<string, Dictionary<string, int>> _cache = new(StringComparer.Ordinal);
    private readonly List<(string Cache, string Key)> _made = [];
    private readonly Dictionary<string, RecordModel?> _models = new(StringComparer.Ordinal);   // read once for all the lines

    public static string Normal(string? text) => Spaces.Replace((text ?? "").Trim(), " ").ToLowerInvariant();

    private static bool Blank(object? v) => v is null or DBNull || v is string s && string.IsNullOrWhiteSpace(s);

    /// <summary>The field of a lookup of a profile: the one of the model, else a field of the file alone, whose rows are those of the <c>model</c> the lookup
    /// names.</summary>
    public static RecordField? FieldOf(RecordModel type, string name, JsonObject? spec)
        => type.Field(name) ?? (Str(spec?["model"]) is { Length: > 0 } model ? new RecordField(name, "lookup", Target: model) : null);

    // ---- read

    /// <summary>The asked fields and the id of the rows that hold the values of <paramref name="where"/>, in the order of their ids; null when the model has no
    /// field of one of the names.</summary>
    public static async Task<List<Dictionary<string, object?>>?> ReadAsync(PEMSDbContext db, RecordModel type, IEnumerable<string> names,
        IReadOnlyDictionary<string, object?> where, CancellationToken ct)
    {
        var read = names.Prepend("id").Distinct(StringComparer.Ordinal).ToList();
        if (RecordFields.Unknown(type, read.Concat(where.Keys)) is not null) return null;
        var parameters = new List<object?>();
        var held = where.Select(w => RecordDb.Holds(RecordSql.Column(type, w.Key), Fit(RecordFields.Of(type, w.Key)!, w.Value) switch
        {
            EntityJson.NotConvertible => throw new FormatException($"The value of {w.Key} does not fit."),
            var value => value,
        }, parameters)).ToList();
        return await RecordDb.RowsAsync(db, $"SELECT {string.Join(", ", read.Select(n => RecordSql.Column(type, n)))} FROM {RecordSql.Quoted(type.Key)}"
            + (held.Count > 0 ? " WHERE " + string.Join(" AND ", held) : "") + $" ORDER BY {RecordSql.Column(type, "id")};", parameters, read, ct);
    }

    /// <summary>The rows of a model for <see cref="StagedImportFill"/>, with every field: the one of <paramref name="id"/> (when given) that also holds the
    /// <paramref name="where"/> values; null when there is no such model or field.</summary>
    public async Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>?> ReadAsync(string model, object? id, IReadOnlyDictionary<string, object?> where,
        CancellationToken ct)
    {
        if (await ModelAsync(model, ct) is not { } type) return null;
        var held = new Dictionary<string, object?>(where, StringComparer.Ordinal);
        if (id is not null) held["id"] = id;
        return await ReadAsync(db, type, RecordFields.All(type), held, ct);
    }

    /// <summary>The values the rows of a lookup must hold (its <c>scope</c>: field of the list to field of the line); null when the line has none for one of
    /// them, so nothing matches.</summary>
    public static Dictionary<string, object?>? ScopeOf(JsonObject spec, Func<string, object?> value)
    {
        var scope = (spec["scope"] as JsonObject ?? []).ToDictionary(s => s.Key, s => Str(s.Value) is { } from ? value(from) : null, StringComparer.Ordinal);
        return scope.Values.Any(Blank) ? null : scope;
    }

    // ---- find or create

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

    /// <summary>The id of the row of <paramref name="field"/>'s list that holds <paramref name="text"/> (in the field the spec matches by, in the spec's
    /// scope), made when there is none with the spec's <c>create.values</c>. Id null and no refusal: a <c>requires</c> or scope field is empty, so the field
    /// stays empty.</summary>
    public async Task<(int? Id, TranslatableText? Refusal)> EnsureAsync(RecordField field, JsonObject spec, string text, Func<string, object?> token,
        CancellationToken ct)
    {
        if (await ModelAsync(field.Target, ct) is not { } type || spec["create"] is not JsonObject create)
            return (null, EngineText("stagedImport.lookupCannotCreateRows", field.Named()));
        if (EntityJson.Names(create["requires"]).Any(required => Blank(token(required))) || ScopeOf(spec, token) is not { } scope) return (null, null);
        var key = (EntityJson.Names(spec["match"]).Contains("code") ? Str(spec["code"]) : null) ?? Str(spec["name"]) ?? type.TitleField;
        var cacheKey = type.Key + "|" + string.Join(",", scope.Select(s => s.Key + "=" + EntityJson.Show(s.Value)));
        if (!_cache.TryGetValue(cacheKey, out var map))
        {
            if (key is null || await ReadAsync(db, type, [key], scope, ct) is not { } rows)
                return (null, EngineText("stagedImport.lookupNoKeyProperty", field.Named()));
            map = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var r in rows)
                if (!Blank(r[key])) map.TryAdd(Normal(EntityJson.Show(r[key])), RecordDb.IdOf(r));
            _cache[cacheKey] = map;
        }
        var normal = Normal(text);
        if (map.TryGetValue(normal, out var found)) return (found, null);

        var (row, refusal) = Build(type, create["values"], name => name == "text" ? text.Trim() : token(name));
        if ((refusal ?? await CreateAsync(type, row, ct)) is { } refused) return (null, refused);
        _made.Add((cacheKey, normal));
        return (map[normal] = RecordDb.IdOf(row), null);
    }

    /// <summary>What a link did: the refusal, the id of the row it made or found (null when its <c>when</c> had nothing to say), and whether it made the
    /// row.</summary>
    public sealed record Linked(TranslatableText? Refusal, int? Id, bool Made);

    /// <summary>A row of a model made once for a pair of values: <c>{ model, when, unique, values }</c>.</summary>
    public async Task<Linked> LinkAsync(JsonObject link, Func<string, object?> token, CancellationToken ct)
    {
        if (await ModelAsync(Str(link["model"]), ct) is not { } type) return new(EngineText("stagedImport.linkNamesNoModel"), null, false);
        var whens = link["when"] is JsonArray ? EntityJson.Names(link["when"]) : Str(link["when"]) is { } single ? [single] : (IReadOnlyList<string>)[];
        if (whens.Count > 0 && whens.All(w => Blank(token(w)))) return new(null, null, false);
        var (row, refusal) = Build(type, link["values"], token);
        if (refusal is not null) return new(refusal, null, false);
        if (EntityJson.Names(link["unique"]) is { Count: > 0 } unique
            && await ReadAsync(db, type, [], unique.ToDictionary(n => n, n => row.GetValueOrDefault(n), StringComparer.Ordinal), ct) is [var found, ..])
            return new(null, RecordDb.IdOf(found), false);
        return await CreateAsync(type, row, ct) is { } refused ? new(refused, null, false) : new(null, RecordDb.IdOf(row), true);
    }

    /// <summary>Sets one field of a row (the chain of a link: the older revision names the newer).</summary>
    public async Task<TranslatableText?> SetAsync(string? model, int id, string field, object? value, CancellationToken ct)
    {
        if (await ModelAsync(model, ct) is not { } type || type.Field(field) is null) return EngineText("stagedImport.notWritableProperty", field, model ?? "");
        return await RecordFields.RowAsync(db, type, id, ct) is { } stored
            && await RecordWrites.UpdateAsync(services, db, type, id, stored, new(StringComparer.Ordinal) { [field] = value }, userName, ct) is { } refused
                ? StagedImportRuns.Reason(refused, type) : null;
    }

    private async Task<RecordModel?> ModelAsync(string? key, CancellationToken ct)
    {
        if (key is null) return null;
        if (!_models.TryGetValue(key, out var type)) _models[key] = type = await services.GetRequiredService<RecordModelRegistry>().GetAsync(key, ct);
        return type;
    }

    /// <summary>Creates the row as a form does (defaults, required, rules, unique, history), in the import's transaction. What the file gives stays: its number
    /// is not numbered again, a parent that is no longer active stays its parent, and its status is the one the record starts in.</summary>
    private async Task<TranslatableText?> CreateAsync(RecordModel type, Dictionary<string, object?> row, CancellationToken ct)
    {
        type = type with
        {
            Fields = type.Fields.Select(f => Blank(row.GetValueOrDefault(f.Name)) ? f
                : f with { Scheme = null, MustExist = null, RequireActive = false }).ToList(),
        };
        var flow = await ModelFlows.ForAsync(services, type, ct);
        if (flow is not null) flow = flow with { StartGiven = true };
        return await RecordTransaction.RunAsync(db, () => RecordWrites.CreateRowAsync(services, db, type, row, userName, roles, null, flow, null, rollups: true,
            ct), refused => refused is null, ct) is { } why ? StagedImportRuns.Reason(why, type) : null;
    }

    /// <summary>The row of the templates of <paramref name="values"/> (<see cref="StagedImportTemplates"/>): one token alone is its value as it is, <c>{now}</c>
    /// is the time of the import.</summary>
    private static (Dictionary<string, object?> Row, TranslatableText? Refusal) Build(RecordModel type, JsonNode? values, Func<string, object?> token)
    {
        var row = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (name, template) in values as JsonObject ?? [])
        {
            if ((type.Field(name) ?? (name is "is-active" or "created-at" ? RecordFields.Of(type, name) : null)) is not { } field)
                return (row, EngineText("stagedImport.notWritableProperty", name, type.Key));
            row[name] = Fit(field, Str(template) is { } written ? StagedImportTemplates.Expand(written, token) : template);
            if (row[name] is EntityJson.NotConvertible) return (row, EngineText("stagedImport.valueDoesNotFit", field.Named()));
        }
        return (row, null);
    }

    private static object? Fit(RecordField field, object? value) => value switch
    {
        null => null,
        JsonNode node => EntityJson.Convert(field.ClrType, node),
        _ => field.ClrType.IsInstanceOfType(value) ? value : EntityJson.Convert(field.ClrType, EntityJson.Show(value)),
    };
}
