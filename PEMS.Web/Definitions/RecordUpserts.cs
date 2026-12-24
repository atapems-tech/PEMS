using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (wave 2, batch B; P13, P14): three optional inputs of the record writes. Without them the writes work as before.
//
// record.save as an upsert:   "key": ["work-space", "employee"], "onExisting": "update" | "keep" | "refuse", "existsMessage": { fa, en }, "remove": "values.allowed == 'false'"
//   SCRUM-1080: "keyWhere": { "is-active": true } looks for the row among the rows that hold these values only.
//   With key and no posted id, the row whose key fields hold the posted values (through map) is the row of the save: update changes it (the default), keep answers success and writes
//   nothing, refuse answers existsMessage; no such row is a create. remove is an expression over the posted values: when it holds, the matching row is deleted instead (record.delete
//   with the action's recordType, gate and deny; no row = success), so one action toggles a pair.
//
// record.create with seeded rows:   "seed": [ { "recordType": "example.status", "parent": "work-space", "as": "todo", "values": { "name": "To Do", "sort-order": 1 } },
//                                             { "recordType": "example.transition", "parent": "work-space", "values": { "from-status": "seed:todo", "to-status": "seed:doing" } } ],
//                                   "seedPairs": { "recordType": "example.transition", "parent": "work-space", "of": ["todo", "doing", "done"], "from": "from-status", "to": "to-status" }
//   After the record, in its transaction, each seed row is written through the record engine (defaults, rules, unique, audit) with parent = the new record; "seed:<as>" is the id of
//   an earlier seeded row. seedPairs writes every ordered pair of the named rows (6 rows for 3). The seeded rows are the engine's part of the create: the create right decides.
//
// record.read (a step):   { "recordType": "shop.review", "match": { "order": "id" }, "where": { "is-active": true }, "order": "revision-no", "desc": true }
//   Loads one row under the read right and row access and returns its readable fields, so a later step reads step:{as}.{field}. Without match the posted id names the row; with it
//   the first row whose fields hold the named step values, in the order. No row refuses ("The record no longer exists."; the text of "missing": { fa, en } when given, with or without a match).
//   "permission": "Module.Action" (ERP round 1; the word of entity.read): the step reads under that permission IN PLACE of the model's read right and row access, for an action of another module
//   whose user may not open the model itself. The read roles of a field still count, and nothing else of the model opens.

public static class RecordUpserts
{
    public const int MaxKey = 4;
    public static readonly IReadOnlyCollection<string> Roots = ["values"];
    private static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    public static bool Has(JsonObject? parameters) => parameters?["key"] is JsonArray { Count: > 0 };

    public static void Check(JsonObject parameters, List<DefinitionFieldError> errors)
    {
        var hasKey = parameters["key"] is not null;
        if (parameters["key"] is { } key)
        {
            if (key is not JsonArray list || list.Count is 0 or > MaxKey || list.Any(k => !RecordSql.IsName(EntityJson.Str(k)))) errors.Add(new("/key", "wrong-type", "Def_Err_Type", $"key is a list of 1 to {MaxKey} fields: the row that holds the posted values of them is the row of the save."));
            else foreach (var name in EntityJson.Names(key).Where(n => !MapOf(parameters).Any(m => EntityJson.Str(m.Value) == n)))
                errors.Add(new("/key", "unknown-field", "Def_Err_UnknownField", $"'{name}' is not written by map: a key field takes its value from the form."));
        }
        if (parameters["onExisting"] is { } on && (!hasKey || EntityJson.Str(on) is not ("update" or "keep" or "refuse"))) errors.Add(new("/onExisting", "wrong-type", "Def_Err_Type", "onExisting is update, keep or refuse, with key."));
        if (parameters["keyWhere"] is { } keyWhere && (!hasKey || keyWhere is not JsonObject { Count: > 0 } kw || kw.Any(w => !RecordSql.IsName(w.Key) || w.Value is JsonObject or JsonArray))) errors.Add(new("/keyWhere", "wrong-type", "Def_Err_Type", "keyWhere is an object of field to value, with key: only the rows that hold them are the row of the save."));   // SCRUM-1080
        if (parameters["existsMessage"] is { } message) { if (!hasKey) errors.Add(new("/existsMessage", "wrong-type", "Def_Err_Type", "existsMessage goes with key.")); else DataSourceDefinitionKind.CheckLabel(message, "/existsMessage", errors); }
        if (parameters["remove"] is { } remove)
        {
            if (!hasKey || EntityJson.Str(remove) is not { Length: > 0 and <= 2000 } expression) errors.Add(new("/remove", "wrong-type", "Def_Err_Type", "remove is an expression over the posted values, with key."));
            else if (!ExpressionCompiler.TryCompile(expression, out _, out var error, Roots)) errors.Add(new("/remove", error!.Code, "Def_Err_Expression", error.Message));
        }
    }

    private static JsonObject MapOf(JsonObject parameters) => parameters["map"] as JsonObject ?? (parameters["create"] as JsonObject)?["map"] as JsonObject ?? [];

    /// <summary>The question "which row holds these key values": the first such row's id. An empty value is compared as NULL.</summary>
    public static (string Sql, List<object?> Parameters) FindSql(RecordType type, IReadOnlyList<string> key, IReadOnlyDictionary<string, object?> values, JsonObject? where = null)
    {
        var parameters = new List<object?>();
        var fixedWhere = where is null ? null : RecordRowAccess.WhereCondition(type, where, null, v => { parameters.Add(v); return "@p" + (parameters.Count - 1).ToString(CultureInfo.InvariantCulture); });   // SCRUM-1080: keyWhere
        var conditions = key.Select(k =>
        {
            if (values.GetValueOrDefault(k) is null or "") return RecordSql.Column(type, k) + " IS NULL";
            parameters.Add(values[k]);
            return $"{RecordSql.Column(type, k)} = @p{(parameters.Count - 1).ToString(CultureInfo.InvariantCulture)}";
        }).Concat(fixedWhere is null ? [] : [fixedWhere]);
        return ($"SELECT TOP (1) {RecordSql.Sys(type, "id")} FROM {RecordSql.Quoted(type.Key)} WITH (UPDLOCK, HOLDLOCK) WHERE {string.Join(" AND ", conditions)} ORDER BY {RecordSql.Sys(type, "id")};", parameters);
    }

    /// <summary>The key values of the post: each key field's posted value through <c>map</c>, converted as the write converts it; null when a key field is not mapped or its value does not fit.</summary>
    public static Dictionary<string, object?>? KeyValues(RecordType type, JsonObject parameters, ActionInvocation invocation)
    {
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var name in EntityJson.Names(parameters["key"]))
        {
            var formField = MapOf(parameters).FirstOrDefault(m => EntityJson.Str(m.Value) == name).Key;
            if (formField is null || RecordFields.Of(type, name) is not { } field) return null;
            var value = RecordValues.Convert(field, invocation.Values.GetValueOrDefault(formField), invocation.UserName);
            if (value is EntityJson.NotConvertible) return null;
            values[name] = value;
        }
        return values;
    }

    /// <summary>The row of the save: a refusal when the action is not set up, else the id of the row that holds the key values (null: none).</summary>
    internal static async Task<(ActionOutcome? Decided, int? Found)> FindAsync(IServiceProvider services, ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters!;
        var notSetUp = ActionOutcome.Refused(Msg("The action is not set up.", "کنش درست تنظیم نشده است."));
        if (await services.GetRequiredService<RecordTypeRegistry>().GetAsync(EntityJson.Str(p["recordType"]), ct) is not { } type) return (notSetUp, null);
        if (KeyValues(type, p, invocation) is not { } values) return (ActionOutcome.Refused(Msg("The value is not valid.", "مقدار معتبر نیست.")), null);
        var (sql, parameters) = FindSql(type, EntityJson.Names(p["key"]), values, p["keyWhere"] as JsonObject);
        return (null, RecordLookups.Id(await RecordDb.ScalarAsync(services.GetRequiredService<PEMSDbContext>(), sql, parameters, ct)));
    }

    /// <summary>Whether the post asks to remove the pair (<c>remove</c> holds for the posted values).</summary>
    public static bool Removes(ActionInvocation invocation)
    {
        if (EntityJson.Str(invocation.Parameters?["remove"]) is not { } remove) return false;
        try
        {
            return ExpressionCompiler.Compile(remove, Roots).EvaluateCondition(new ExpressionContext(
                new Dictionary<string, object?> { ["values"] = invocation.Values.ToDictionary(v => v.Key, v => (object?)v.Value, StringComparer.Ordinal) }, DateTime.Now));
        }
        catch (ExpressionException) { return false; }
    }

    /// <summary>The delete of the found row: the action's record type, gate and deny, on the row's id.</summary>
    public static ActionInvocation ForDelete(ActionInvocation invocation, int id)
    {
        var p = invocation.Parameters!;
        var parameters = new JsonObject { ["recordType"] = p["recordType"]?.DeepClone(), ["missing"] = "ok" };
        foreach (var name in new[] { "gate", "deny" }) if (p[name] is { } node) parameters[name] = node.DeepClone();
        return invocation with { Parameters = parameters, Values = new Dictionary<string, string?>(invocation.Values, StringComparer.Ordinal) { ["id"] = id.ToString(CultureInfo.InvariantCulture) } };
    }

    public static TranslatableText ExistsMessage(JsonObject? parameters)
        => parameters?["existsMessage"]?.Deserialize<TranslatableText>(PemsJson.Options) ?? Msg("This already exists.", "این مورد از قبل وجود دارد.");
}

/// <summary>One row a create seeds: its model, the lookup to the new record, its name for later rows, and its values (a text, or <c>seed:name</c>).</summary>
public sealed record SeedRow(string RecordType, string Parent, string? As, IReadOnlyDictionary<string, string?> Values);

public static class RecordSeeds
{
    public const int MaxSeeds = 30;
    public const int MaxPairsOf = 8;
    public const string Reference = "seed:";
    /// <summary>SCRUM-1250 (wave 2g): a seed value <c>field:name</c> is the posted value of the action named <c>name</c> (a file or a text the new record's child row carries).</summary>
    public const string Posted = "field:";

    public static bool Has(JsonObject? parameters) => parameters?["seed"] is JsonArray { Count: > 0 } || parameters?["seedPairs"] is JsonObject;

    public static void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (parameters is null) return;
        var names = new HashSet<string>(StringComparer.Ordinal);
        if (parameters["seed"] is { } seed)
        {
            if (seed is not JsonArray list || list.Count is 0 or > MaxSeeds) errors.Add(new("/seed", "wrong-type", "Def_Err_Type", $"seed is a list of 1 to {MaxSeeds} rows {{ recordType, parent, as, values }}."));
            else for (var i = 0; i < list.Count; i++)
            {
                var at = $"/seed/{i}";
                if (list[i] is not JsonObject row || !RecordSql.IsTypeKey(EntityJson.Str(row["recordType"])) || !RecordSql.IsName(EntityJson.Str(row["parent"])) || row["values"] is not JsonObject values
                    || row.Any(p => !CatalogInputs.Of("seed.row").Contains(p.Key)))
                { errors.Add(new(at, "wrong-type", "Def_Err_Type", "A seed row is { recordType, parent, as, values }: a model, its lookup to the new record, a name for later rows, and its values.")); continue; }
                foreach (var (field, value) in values)
                {
                    if (!RecordSql.IsName(field) || value is JsonObject or JsonArray) errors.Add(new($"{at}/values/{field}", "wrong-type", "Def_Err_Type", "A seed value is a field to a text, a number, true or false, seed:name or field:posted-name."));
                    else if (EntityJson.Str(value) is { } posted && posted.StartsWith(Posted, StringComparison.Ordinal) && !RecordSql.IsName(posted[Posted.Length..])) errors.Add(new($"{at}/values/{field}", "wrong-type", "Def_Err_Type", "field: names a posted value (field:name)."));
                    else if (EntityJson.Str(value) is { } text && text.StartsWith(Reference, StringComparison.Ordinal) && !names.Contains(text[Reference.Length..]))
                        errors.Add(new($"{at}/values/{field}", "unknown-step", "Def_Err_UnknownField", $"'{text[Reference.Length..]}' is not an earlier seed row (as)."));
                }
                if (row["as"] is { } alias && (EntityJson.Str(alias) is not { } name || !Slug.IsValid(name) || !names.Add(name))) errors.Add(new(at + "/as", "invalid-name", "Def_Err_Type", "as is a slug, used once."));
            }
        }
        if (parameters["seedPairs"] is { } pairsNode)
        {
            if (pairsNode is not JsonObject pairs || !RecordSql.IsTypeKey(EntityJson.Str(pairs["recordType"])) || !RecordSql.IsName(EntityJson.Str(pairs["parent"])) || !RecordSql.IsName(EntityJson.Str(pairs["from"]))
                || !RecordSql.IsName(EntityJson.Str(pairs["to"])) || pairs["of"] is not JsonArray of || of.Count is < 2 or > MaxPairsOf || pairs.Any(p => !CatalogInputs.Of("seed.pairs").Contains(p.Key)))
                errors.Add(new("/seedPairs", "wrong-type", "Def_Err_Type", $"seedPairs is {{ recordType, parent, of, from, to }}: every ordered pair of the 2 to {MaxPairsOf} seed rows named in of."));
            else foreach (var name in EntityJson.Names(of).Where(n => !names.Contains(n)))
                errors.Add(new("/seedPairs/of", "unknown-step", "Def_Err_UnknownField", $"'{name}' is not a seed row (as)."));
        }
    }

    /// <summary>The rows the create seeds, in their order: the <c>seed</c> rows, then every ordered pair of <c>seedPairs</c>.</summary>
    public static IReadOnlyList<SeedRow> Rows(JsonObject? parameters)
    {
        static string? Text(JsonNode? node) => node is null ? null : EntityJson.Str(node) ?? node.ToJsonString();
        var rows = (parameters?["seed"] as JsonArray ?? []).OfType<JsonObject>().Select(r => new SeedRow(EntityJson.Str(r["recordType"]) ?? "", EntityJson.Str(r["parent"]) ?? "", EntityJson.Str(r["as"]),
            (r["values"] as JsonObject ?? []).ToDictionary(v => v.Key, v => Text(v.Value), StringComparer.Ordinal))).ToList();
        if (parameters?["seedPairs"] is JsonObject pairs)
        {
            var of = EntityJson.Names(pairs["of"]);
            foreach (var from in of)
                foreach (var to in of.Where(t => t != from))
                    rows.Add(new SeedRow(EntityJson.Str(pairs["recordType"]) ?? "", EntityJson.Str(pairs["parent"]) ?? "", null,
                        new Dictionary<string, string?>(StringComparer.Ordinal) { [EntityJson.Str(pairs["from"]) ?? ""] = Reference + from, [EntityJson.Str(pairs["to"]) ?? ""] = Reference + to }));
        }
        return rows;
    }

    /// <summary>Writes the seeded rows of the new record in <paramref name="created"/> (its id is there), in the running transaction. Null when all were written, else the refusal.</summary>
    internal static async Task<ActionOutcome?> WriteAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject parameters, IReadOnlyDictionary<string, object?> created, ActionInvocation invocation,
        CancellationToken ct)
    {
        var rows = Rows(parameters);
        if (rows.Count == 0) return null;
        var notSetUp = ActionOutcome.Refused(TranslatableText.Of(("en", "The action is not set up."), ("fa", "کنش درست تنظیم نشده است.")));
        if (RecordLookups.Id(created.GetValueOrDefault("id")) is not { } parentId) return notSetUp;
        var registry = services.GetRequiredService<RecordTypeRegistry>();
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var seed in rows)
        {
            if (await registry.GetAsync(seed.RecordType, ct) is not { } child || child.Field(seed.Parent) is not { Type: "lookup" } parent || parent.Target != type.Key) return notSetUp;
            var row = new Dictionary<string, object?>(StringComparer.Ordinal) { [parent.Name] = parentId };
            foreach (var (name, text) in seed.Values)
            {
                if (RecordFields.Of(child, name) is not { } field) return notSetUp;
                object? value;
                if (text is not null && text.StartsWith(Reference, StringComparison.Ordinal)) { if (!ids.TryGetValue(text[Reference.Length..], out var earlier)) return notSetUp; value = earlier; }
                else if (text is not null && text.StartsWith(Posted, StringComparison.Ordinal)) value = RecordValues.Convert(field, invocation.Values.GetValueOrDefault(text[Posted.Length..]), invocation.UserName);   // SCRUM-1250 (wave 2g)
                else value = RecordValues.Convert(field, text, invocation.UserName);
                if (value is EntityJson.NotConvertible) return notSetUp;
                row[field.Name] = value;
            }
            if (await RecordWrites.CreateAsync(services, db, child, row, invocation.UserName, invocation.Roles, null, ct) is { } refused) return refused;
            if (seed.As is { } alias && RecordLookups.Id(row.GetValueOrDefault("id")) is { } id) ids[alias] = id;
        }
        return null;
    }
}

/// <summary>SCRUM-1250 (wave 2, P14): <c>record.read</c>, the step that loads one row for the steps after it (see the head of this file).</summary>
public sealed class RecordReadAction(IServiceScopeFactory scopes) : IActionHandler, IAccessGate<ActionInvocation>
{
    public const string HandlerKey = "record.read";
    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;
    private static readonly CatalogInputs Properties = CatalogInputs.Of("action:record.read");
    /// <summary>SCRUM-1250 (ERP round 1): <c>"optional": true</c> - a match that finds no row is not a refusal: the step is done with <c>found</c> = false and no field (a later step's <c>when</c> reads it).</summary>
    public const string Optional = "optional", Found = "found";
    /// <summary>SCRUM-1069: <c>"allRows": true</c> - a match reads the rows its where keeps, whoever may see them (a check over records of other users), as <c>allRows</c> of a grid source; the read right of the model is still asked.</summary>
    private static bool AllRows(JsonObject p) => p["allRows"] is JsonValue v && v.TryGetValue<bool>(out var all) && all;
    private static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        RecordFields.CheckKey(parameters, errors);
        if (parameters is null) return errors;
        foreach (var p in parameters) if (!Properties.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a parameter of record.read."));
        RecordAccess.CheckPermission(parameters[RecordAccess.Permission], "/permission", errors);   // SCRUM-1364: the row is read under this permission, not under the model's read right and row access
        if (parameters["match"] is { } m)
        {
            if (m is not JsonObject match || match.Count == 0 || match.Any(x => !RecordSql.IsName(x.Key) || EntityJson.Str(x.Value) is not { Length: > 0 }))
                errors.Add(new("/match", "wrong-type", "Def_Err_Type", "match is an object: a field of the record to the name of a value of the step."));
        }
        else if (parameters["order"] is not null || parameters["desc"] is not null || parameters["where"] is not null) errors.Add(new("/match", "required", "Def_Err_Required", "where, order and desc pick among the rows of a match; without match the posted id names the row."));
        if (parameters["where"] is { } w && !RecordFilter.IsWhere(w)) errors.Add(new("/where", "wrong-type", "Def_Err_Type", RecordFilter.WhereShape));
        if (parameters["order"] is { } o && !RecordSql.IsName(EntityJson.Str(o))) errors.Add(new("/order", "invalid-name", "Def_Err_Key", "order is a field of the record."));
        if (parameters["desc"] is { } d && !(d is JsonValue dv && dv.TryGetValue<bool>(out _))) errors.Add(new("/desc", "wrong-type", "Def_Err_Type", "desc is true or false."));
        RecordReadPick.Check(parameters, errors);   // SCRUM-1350: orderExpr, agree
        RecordGates.CheckParameter(parameters, errors);   // SCRUM-1250 (ERP round 1): "gate" names a row gate of the model; the row read must pass it (a read that is a right check)
        // SCRUM-1250 (wave 2): "missing": { fa, en } - what the step answers when no row of the match fits the where (a read that is a check: "a review is running")
        // SCRUM-1250 (ERP round 1): and without a match, what the step answers when the posted id names no row the user sees (in place of "The record no longer exists.")
        if (parameters["missing"] is { } missing) DataSourceDefinitionKind.CheckLabel(missing, "/missing", errors);
        if (parameters["allRows"] is { } every && (parameters["match"] is null || parameters["where"] is null || !(every is JsonValue ev && ev.TryGetValue<bool>(out _))))
            errors.Add(new("/allRows", "wrong-type", "Def_Err_Type", "allRows is true or false, on a read with match and a where that says which rows may be read."));
        if (parameters[Optional] is { } optional && (parameters["match"] is null || parameters["missing"] is not null || !(optional is JsonValue ov && ov.TryGetValue<bool>(out _))))
            errors.Add(new("/" + Optional, "wrong-type", "Def_Err_Type", "optional is true or false, on a read with match and without missing: no row is then not a refusal."));
        return errors;
    }

    public async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var type = await scope.ServiceProvider.GetRequiredService<RecordTypeRegistry>().GetAsync(EntityJson.Str(invocation.Parameters?["recordType"]), ct);
        return type is not null && await RecordAccess.ReaderAsync(scope.ServiceProvider, type, EntityJson.Str(invocation.Parameters?[RecordAccess.Permission]), invocation.Roles, ct) is not null;
    }

    /// <summary>The read that picks the row of a <c>match</c>: the first row, in the order, whose fields hold the step values, under row access and the where. Null when a field is unknown or a value does not fit.</summary>
    public static (string Sql, List<object?> Parameters)? PickSql(RecordType type, JsonObject p, IReadOnlyDictionary<string, string?> values, IReadOnlyCollection<string> roles, string? userName)
    {
        var parameters = new List<object?>();
        var filter = new RecordFilter(type, parameters);
        RecordRowAccess.Apply(filter, type, roles, userName);
        filter.Fixed(p["where"] as JsonObject, userName);
        return Pick(type, p, values, userName, filter, parameters);
    }

    /// <summary>SCRUM-1250 (ERP round 1): the same read with the where prepared first, so it may hold <c>param:name</c> (a value of the step; a missing required one finds no row), <c>$or</c>, <c>exists</c> and paths.</summary>
    public static async Task<(string Sql, List<object?> Parameters)?> PickSqlAsync(IServiceProvider services, RecordType type, JsonObject p, IReadOnlyDictionary<string, string?> values, IReadOnlyCollection<string> roles,
        string? userName, CancellationToken ct)
    {
        var parameters = new List<object?>();
        var filter = new RecordFilter(type, parameters);
        if (!AllRows(p)) RecordRowAccess.Apply(filter, type, roles, userName);   // SCRUM-1069
        filter.Fixed(await RecordWhere.PrepareAsync(services, filter, type, p["where"] as JsonObject, key => values.GetValueOrDefault(key), ct), userName);
        return Pick(type, p, values, userName, filter, parameters);
    }

    private static (string Sql, List<object?> Parameters)? Pick(RecordType type, JsonObject p, IReadOnlyDictionary<string, string?> values, string? userName, RecordFilter filter, List<object?> parameters)
    {
        foreach (var (name, valueName) in p["match"] as JsonObject ?? [])
        {
            if (RecordFields.Of(type, name) is not { } field) return null;
            var value = RecordValues.ConvertHeld(field, values.GetValueOrDefault(EntityJson.Str(valueName) ?? ""), userName);
            if (value is EntityJson.NotConvertible) return null;
            filter.Add(value is null ? RecordSql.Column(type, name) + " IS NULL" : RecordSql.Column(type, name) + " = " + filter.Param(value));
        }
        var id = RecordSql.Sys(type, "id");
        var desc = p["desc"] is JsonValue dv && dv.TryGetValue<bool>(out var down) && down ? " DESC" : "";
        var order = RecordReadPick.Order(type, p, desc.Length > 0) is { } byExpression ? byExpression : EntityJson.Str(p["order"]) is { } o && RecordFields.Of(type, o) is not null ? $"{RecordSql.Column(type, o)}{desc}, {id}{desc}" : id + desc;
        return ($"SELECT TOP (1) {id} FROM {RecordSql.Quoted(type.Key)}{filter.Sql} ORDER BY {order};", parameters);
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var p = invocation.Parameters;
        var type = await services.GetRequiredService<RecordTypeRegistry>().GetAsync(EntityJson.Str(p?["recordType"]), ct);
        if (p is null || type is null) return ActionOutcome.Refused(Msg("The action is not set up.", "کنش درست تنظیم نشده است."));
        if (await RecordAccess.ReaderAsync(services, type, EntityJson.Str(p[RecordAccess.Permission]), invocation.Roles, ct) is not { } readable) return ActionOutcome.Refused(Msg("You may not do this.", "اجازه‌ی انجام این کار را ندارید."));
        type = readable;
        var db = services.GetRequiredService<PEMSDbContext>();
        var notFound = p["match"] is null && p["missing"] is JsonObject gone && EntityJson.Str(gone["en"]) is { } goneEn && EntityJson.Str(gone["fa"]) is { } goneFa
            ? ActionOutcome.Refused(Msg(goneEn, goneFa))   // SCRUM-1250 (ERP round 1): the text the definition gives for a posted id that names no row
            : ActionOutcome.Refused(Msg("The record no longer exists.", "رکورد دیگر وجود ندارد."));
        int? id;
        if (p["match"] is JsonObject)
        {
            if (await PickSqlAsync(services, type, p, invocation.Values, invocation.Roles, invocation.UserName, ct) is not { } pick) return ActionOutcome.Refused(Msg("The action is not set up.", "کنش درست تنظیم نشده است."));
            id = RecordLookups.Id(await RecordDb.ScalarAsync(db, pick.Sql, pick.Parameters, ct));
            if (id is null && p["missing"] is JsonObject text && EntityJson.Str(text["en"]) is { } en && EntityJson.Str(text["fa"]) is { } fa)
                return ActionOutcome.Refused(RecordWrites.Fill(Msg(en, fa), invocation.Values.ToDictionary(v => v.Key, v => (object?)v.Value, StringComparer.Ordinal)));   // SCRUM-1250 (wave 2); SCRUM-1350: {name} shows a value of the step
        }
        else
        {
            id = int.TryParse(invocation.Values.GetValueOrDefault("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var posted) && posted > 0 ? posted : null;
            if (id is { } asked && !await RecordRowAccess.CanSeeAsync(db, type, asked, invocation.Roles, invocation.UserName, ct)) return notFound;
        }
        if (id is null && p["match"] is JsonObject && p[Optional] is JsonValue optional && optional.TryGetValue<bool>(out var may) && may)
            return ActionOutcome.Done(null, null, new Dictionary<string, string?>(StringComparer.Ordinal) { [Found] = "false" });
        if (id is not { } found || await RecordFields.RowAsync(db, type, found, ct) is not { } row) return notFound;
        if (await RecordReadPick.RefusalAsync(services, db, type, invocation, row, ct) is { } differs) return differs;   // SCRUM-1350: agree
        if (await RecordGates.RefusalAsync(services, db, type, p, found, invocation, ct) is { } gated) return gated;   // found first, then the gate (not found before not allowed)
        var hidden = type.HiddenFrom(invocation.Roles);
        var returned = row.Where(r => !hidden.Contains(r.Key)).ToDictionary(r => r.Key, r => (string?)EntityJson.Show(RecordValues.Shown(r.Value)), StringComparer.Ordinal);
        // SCRUM-1120: a status or choice of an adopted table also as the table keeps it: step:name.state.stored
        foreach (var (name, map) in ModelAdoptions.TableOf(type.Key)?.Values ?? new Dictionary<string, AdoptedValues>())
            if (row.ContainsKey(name) && !hidden.Contains(name)) returned[name + ".stored"] = EntityJson.Show(map.Stored(row[name]));
        returned["id"] = found.ToString(CultureInfo.InvariantCulture);
        returned[Found] = "true";
        return ActionOutcome.Done(null, null, returned);
    }
}
