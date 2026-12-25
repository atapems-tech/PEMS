using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1350, SCRUM-1398: the sources of record.createMany. The rows of a model (or record type):
//   { "recordType": "shop.test", "where": { "is-active": true, "valid-until": { "gte": "$now" }, "kind": "param:kind" }, "sort": "-valid-until", "limit": 50,
//     "map": { "parent": { "input": "id" }, "kind": { "value": "Test" }, "reference": { "from": "id" }, "text": { "text": "{order.number} - {place} - until {valid-until:yyyy-MM-dd HH:mm}" } } }
// where is the record where (operators, $now, paths, exists; param:name is a value of the step, a missing one keeps no row). from is a field of the row or id. text has the places {field},
// {field:format} and {lookup.field} for a field of the row a lookup to a model points to; every place is replaced, an empty one by nothing. {state.stored} is a status or choice of an adopted
// table as the table keeps it ("UnderReview", not "under-review").
// Or the lines of a text: { "lines": "notes", "map": { "parent": { "input": "id" }, "kind": { "value": "Note" }, "text": { "from": "line" } } }: one row for each line that is not empty.
// Rights: the step's "permission" stands for the read of the rows and of the rows they point to; without it each model is read under its own read right and row access. A field the user may
// not read is empty.

/// <summary>The sources of <c>record.createMany</c>: the rows of a model (<c>recordType</c>) or the lines of a text (<c>lines</c>).</summary>
public static class RecordCreateManySources
{
    public const string Property = "recordType";
    /// <summary>SCRUM-1120: <c>{state.stored}</c>, the value of a status or choice field as the table keeps it.</summary>
    public const string Stored = "stored";
    private const int Chunk = 1000;   // the ids of one read of the rows that are pointed to
    private static readonly Regex Place = new(@"\{([A-Za-z][A-Za-z0-9_-]*)(?:\.([A-Za-z][A-Za-z0-9_-]*))?(?::([^{}]{1,40}))?\}", RegexOptions.CultureInvariant);

    /// <summary>The rows of a source: each with its fields, and the rows its lookups point to by lookup and id.</summary>
    public sealed record Read(IReadOnlyList<Dictionary<string, object?>> Rows, IReadOnlyDictionary<string, IReadOnlyDictionary<int, Dictionary<string, object?>>> Pointed);

    /// <summary>Whether a source is the lines of a text (<c>lines</c> in place of <c>recordType</c>).</summary>
    public static bool IsLines(JsonObject source) => source["lines"] is not null;

    /// <summary>The lines of a text that are not empty, trimmed, in their order.</summary>
    public static string[] Lines(string? text) => string.IsNullOrWhiteSpace(text) ? [] : text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>The checks of a source that need no model: the shape of the parts and the names. A name the model does not have is refused when the step runs.</summary>
    public static IEnumerable<DefinitionFieldError> Check(JsonObject source, string at)
    {
        var lines = IsLines(source);
        var inputs = lines ? CatalogInputs.Of("action:record.createMany.lines") : CatalogInputs.Of("action:record.createMany.source");
        foreach (var p in source) if (!inputs.Contains(p.Key)) yield return new($"{at}/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of this source.");
        if (lines ? string.IsNullOrWhiteSpace(EntityJson.Str(source["lines"])) : !RecordSql.IsTypeKey(EntityJson.Str(source[Property])))
            yield return new($"{at}/{Property}", "required", "Def_Err_Required", "A source is recordType, the address of the model (module.model) whose rows are read, or lines, the name of a value whose text lines become rows.");
        if (source["where"] is { } where && !RecordFilter.IsWhere(where)) yield return new($"{at}/where", "wrong-type", "Def_Err_Type", RecordFilter.WhereShape);
        if (source["sort"] is { } sort && !RecordSql.IsName(EntityJson.Str(sort)?.TrimStart('-'))) yield return new($"{at}/sort", "invalid-name", "Def_Err_Key", "sort is a field of the model, with - for descending.");
        if (source["limit"] is { } limit && DefinitionChecks.WholeNumber(limit) is not >= 1) yield return new($"{at}/limit", "out-of-range", "Def_Err_Range", "limit is a whole number of 1 or more.");
        if (source["map"] is not JsonObject { Count: > 0 } map) { yield return new($"{at}/map", "required", "Def_Err_Required", "map is required: field of the new row to its value."); yield break; }
        foreach (var (field, spec) in map)
        {
            if (!RecordSql.IsName(field)) yield return new($"{at}/map/{field}", "invalid-name", "Def_Err_Key", "map names fields of the new row.");
            if (!FitsMap(spec, lines)) yield return new($"{at}/map/{field}", "wrong-type", "Def_Err_Type", "A map value is one of { from: field }, { value }, { input } or { text: \"{field} - {lookup.field}\" }; for lines { from: \"line\" }, { value } or { input }.");
        }
    }

    private static bool FitsMap(JsonNode? spec, bool lines)
    {
        if (spec is not JsonObject { Count: 1 } one) return false;
        var (kind, node) = one.First();
        return kind switch
        {
            "from" => lines ? EntityJson.Str(node) == "line" : RecordSql.IsName(EntityJson.Str(node)),
            "value" => node is null or JsonValue,
            "input" => !string.IsNullOrWhiteSpace(EntityJson.Str(node)),
            "text" => !lines && Fits(EntityJson.Str(node)),
            _ => false,
        };
    }

    private static bool Fits(string? text) => !string.IsNullOrWhiteSpace(text) && Place.IsMatch(text) && !Place.Replace(text, "").Any(c => c is '{' or '}');

    /// <summary>The fields of the rows the map reads, and by lookup the fields of the rows they point to. Pure.</summary>
    public static (IReadOnlyList<string> Own, IReadOnlyDictionary<string, IReadOnlyList<string>> Pointed) Names(JsonObject map)
    {
        var own = new List<string>();
        var pointed = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var spec in map.Select(m => m.Value).OfType<JsonObject>())
        {
            if (EntityJson.Str(spec["from"]) is { } field) own.Add(field);
            foreach (Match place in Place.Matches(EntityJson.Str(spec["text"]) ?? ""))
            {
                own.Add(place.Groups[1].Value);
                if (!place.Groups[2].Success || place.Groups[2].Value == Stored) continue;
                if (!pointed.TryGetValue(place.Groups[1].Value, out var names)) pointed[place.Groups[1].Value] = names = [];
                if (!names.Contains(place.Groups[2].Value)) names.Add(place.Groups[2].Value);
            }
        }
        return (own.Distinct(StringComparer.Ordinal).ToList(), pointed.ToDictionary(p => p.Key, p => (IReadOnlyList<string>)p.Value, StringComparer.Ordinal));
    }

    /// <summary>The fields a text of the map shows as the table keeps them. Pure.</summary>
    public static IReadOnlyList<string> StoredNames(JsonObject map)
        => map.Select(m => m.Value).OfType<JsonObject>().SelectMany(spec => Place.Matches(EntityJson.Str(spec["text"]) ?? "")).Where(p => p.Groups[2].Value == Stored)
            .Select(p => p.Groups[1].Value).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>
    /// The model of a source and the models its texts point to, as the reader sees them: under <paramref name="permission"/>, else each under its own read right and row access. Not set up when a model
    /// or a field is unknown; refused when the reader may not read one of them.
    /// </summary>
    private static async Task<(RecordType? Type, IReadOnlyDictionary<string, RecordType> Targets, GateResult Gate)> TypesAsync(IServiceProvider services, JsonObject source, string? permission,
        IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        var targets = new Dictionary<string, RecordType>(StringComparer.Ordinal);
        var notSetUp = GateResult.Stop(ActionOutcome.Refused(TranslatableText.Of(("en", "The action is not set up."), ("fa", "کنش درست تنظیم نشده است."))));
        var denied = GateResult.Deny(ActionOutcome.Refused(TranslatableText.Of(("en", "You may not do this."), ("fa", "اجازه‌ی انجام این کار را ندارید."))));
        var registry = services.GetRequiredService<RecordTypeRegistry>();
        if (await registry.GetAsync(EntityJson.Str(source[Property]), ct) is not { } type || source["map"] is not JsonObject map) return (null, targets, notSetUp);
        var (own, pointed) = Names(map);
        if (RecordFields.Unknown(type, EntityJson.Str(source["sort"])?.TrimStart('-') is { } sort ? own.Append(sort) : own) is not null) return (null, targets, notSetUp);
        if (StoredNames(map).Any(n => type.Field(n)?.Type is not ("status" or "choice"))) return (null, targets, notSetUp);
        foreach (var (lookup, fields) in pointed)
        {
            if (type.Field(lookup) is not { Type: "lookup", Target: { } targetKey } || await registry.GetAsync(targetKey, ct) is not { } target || RecordFields.Unknown(target, fields) is not null) return (null, targets, notSetUp);
            if (await RecordAccess.ReaderAsync(services, target, permission, roles, ct) is not { } readableTarget) return (null, targets, denied);
            targets[lookup] = readableTarget;
        }
        if (await RecordAccess.ReaderAsync(services, type, permission, roles, ct) is not { } readable) return (null, targets, denied);
        return (readable, targets, GateResult.Pass);
    }

    /// <summary>The gate of a source, no row read.</summary>
    public static async Task<GateResult> GateAsync(IServiceProvider services, JsonObject source, string? permission, IReadOnlyCollection<string> roles, CancellationToken ct)
        => (await TypesAsync(services, source, permission, roles, ct)).Gate;

    private static string Select(RecordType type, IReadOnlyList<string> names, IReadOnlyCollection<string> roles)
    {
        var hidden = type.HiddenFrom(roles);
        return string.Join(", ", names.Select(n => hidden.Contains(n) ? "NULL" : RecordSql.Column(type, n)));
    }

    /// <summary>The rows of the source under the step's rights, at most <paramref name="take"/>, in the order of <c>sort</c> (then by id), with the rows its texts point to; else the refusal.</summary>
    public static async Task<(Read? Read, ActionOutcome? Refused)> ReadAsync(IServiceProvider services, PEMSDbContext db, JsonObject source, string? permission, ActionInvocation invocation, int take, CancellationToken ct)
    {
        var (type, targets, gate) = await TypesAsync(services, source, permission, invocation.Roles, ct);
        if (type is null) return (null, gate.Refusal);
        var (own, pointed) = Names((JsonObject)source["map"]!);
        var names = own.Append("id").Distinct(StringComparer.Ordinal).ToList();

        var parameters = new List<object?>();
        var filter = new RecordFilter(type, parameters);
        RecordRowAccess.Apply(filter, type, invocation.Roles, invocation.UserName);
        filter.Fixed(await RecordWhere.PrepareAsync(services, filter, type, source["where"] as JsonObject, key => invocation.Values.GetValueOrDefault(key), ct), invocation.UserName);
        var id = RecordSql.Sys(type, "id");
        var order = EntityJson.Str(source["sort"]) is { } sort ? $"{RecordSql.Column(type, sort.TrimStart('-'))}{(sort.StartsWith('-') ? " DESC" : "")}, {id}" : id;
        var rows = await RecordDb.RowsAsync(db,
            $"SELECT TOP ({take.ToString(CultureInfo.InvariantCulture)}) {Select(type, names, invocation.Roles)} FROM {RecordSql.Quoted(type.Key)}{filter.Sql} ORDER BY {order};", parameters, names, ct);
        foreach (var name in StoredNames((JsonObject)source["map"]!))
            foreach (var row in rows)
                if (row.GetValueOrDefault(name) is { } value) row[$"{name}.{Stored}"] = ModelAdoptions.WriteColumn(type, name, value).Value;

        var others = new Dictionary<string, IReadOnlyDictionary<int, Dictionary<string, object?>>>(StringComparer.Ordinal);
        foreach (var (lookup, fields) in pointed)
        {
            var target = targets[lookup];
            var targetNames = fields.Append("id").Distinct(StringComparer.Ordinal).ToList();
            var found = new Dictionary<int, Dictionary<string, object?>>();
            foreach (var ids in rows.Select(r => RecordLookups.Id(r.GetValueOrDefault(lookup))).OfType<int>().Distinct().Chunk(Chunk))
            {
                var targetParameters = new List<object?>();
                var targetFilter = new RecordFilter(target, targetParameters);
                RecordRowAccess.Apply(targetFilter, target, invocation.Roles, invocation.UserName);
                targetFilter.Add($"{RecordSql.Sys(target, "id")} IN ({string.Join(", ", ids.Select(i => targetFilter.Param(i)))})");
                foreach (var row in await RecordDb.RowsAsync(db, $"SELECT {Select(target, targetNames, invocation.Roles)} FROM {RecordSql.Quoted(target.Key)}{targetFilter.Sql};", targetParameters, targetNames, ct))
                    if (RecordLookups.Id(row["id"]) is { } key) found[key] = row;
            }
            others[lookup] = found;
        }
        return (new Read(rows, others), null);
    }

    /// <summary>The text of one map value for one row; null stays null. Pure.</summary>
    public static string? Value(JsonObject spec, Dictionary<string, object?> row, Read? read, IReadOnlyDictionary<string, string?> values)
    {
        var (kind, node) = spec.First();
        return kind switch
        {
            "from" => row.GetValueOrDefault(EntityJson.Str(node)!) is { } own ? EntityJson.Show(own) : null,
            "value" => node is null ? null : EntityJson.Str(node) ?? node.ToJsonString(),
            "input" => values.GetValueOrDefault(EntityJson.Str(node)!),
            _ => Place.Replace(EntityJson.Str(node) ?? "", place =>
            {
                if (place.Groups[2].Value == Stored) return EntityJson.Show(row.GetValueOrDefault($"{place.Groups[1].Value}.{Stored}"));
                var from = !place.Groups[2].Success ? row
                    : RecordLookups.Id(row.GetValueOrDefault(place.Groups[1].Value)) is { } key ? read?.Pointed.GetValueOrDefault(place.Groups[1].Value)?.GetValueOrDefault(key) : null;
                var value = from?.GetValueOrDefault(place.Groups[2].Success ? place.Groups[2].Value : place.Groups[1].Value);
                return place.Groups[3].Success && value is IFormattable formattable ? formattable.ToString(place.Groups[3].Value, CultureInfo.InvariantCulture) : EntityJson.Show(value);
            }),
        };
    }
}
