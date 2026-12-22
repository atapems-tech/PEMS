using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (wave 2): two optional inputs of the record write actions. An action without them runs as before.
//   "resolve": { "equipmentId": { "from": "equipmentTag", "field": "equipment", "by": "TagNumber", "prefer": { "ProjectId": "project" }, "message": { "fa", "en" } } }
//       record.create / record.update: the user types a text (from) that names a row of the entity a lookup field points to (field) by one of its properties (by, compared without case);
//       the row's id is posted under the entry's name (which map writes to the lookup field). Several rows: first the one whose prefer property equals the record's own field (the stored
//       row of an update, else the posted value), then the lowest id. An empty text posts an empty value (the lookup is cleared). No row: refused with the message.
//   SCRUM-1250 (wave 2g): an entry may also hold "create": { "values": { "Name": "{text}", "RiskLevel": "Unknown", "IsActive": true, "CreatedDate": "{now}" }, "permission": "Vendors.Create" }: when no row
//       fits, the row is made (the find-or-create of the staged import, StagedImportEntities.EnsureAsync: only Writable properties of the catalog, {text} is the typed text, {now} the time, any other
//       {name} a posted value) and its id is posted. The permission, when given, is one the user must hold, else the step is refused; without it the right of the action stands for the new row (the
//       rule of the staged import). The new row stays when a later step refuses, unless the action's steps run in one transaction (then they roll back together).
//   "note": { "action": "Deactivate", "text": "Reason: {reason}", "max": 1000 }
//       record.delete with deactivate, record.toggle: one more audit row of the record with that action name and the text, whose {name} slots are the posted values (trimmed, cut to max).

/// <summary>The <c>resolve</c> input: a typed text to the id of the entity row it names.</summary>
public static class RecordResolve
{
    public const string Parameter = "resolve";
    public const int MaxEntries = 5;
    private static readonly HashSet<string> Properties = new(StringComparer.Ordinal) { "from", "field", "by", "prefer", "message", "create" };
    public const int MaxCreateValues = 12;

    public static void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (parameters?[Parameter] is not { } node) return;
        if (node is not JsonObject entries || entries.Count is 0 or > MaxEntries)
        {
            errors.Add(new("/" + Parameter, "wrong-type", "Def_Err_Type", $"resolve is an object of 1 to {MaxEntries} entries: posted name to {{ from, field, by, prefer, message, create }}."));
            return;
        }
        foreach (var (name, value) in entries)
        {
            var at = $"/{Parameter}/{name}";
            if (value is not JsonObject o || o.Any(p => !Properties.Contains(p.Key)) || EntityJson.Str(o["from"]) is not { Length: > 0 } || !RecordSql.IsName(EntityJson.Str(o["field"]))
                || EntityJson.Str(o["by"]) is not { Length: > 0 } by || !RecordLookups.ColumnName.IsMatch(by)
                || o["prefer"] is { } prefer && (prefer is not JsonObject pr || pr.Count != 1 || !RecordLookups.ColumnName.IsMatch(pr.First().Key) || !RecordSql.IsName(EntityJson.Str(pr.First().Value))))
            {
                errors.Add(new(at, "wrong-type", "Def_Err_Type", "A resolve entry is { from: posted text, field: a lookup field to an entity, by: a property of that entity, prefer: { property: own field }, message }."));
                continue;
            }
            if (o["message"] is { } message) DataSourceDefinitionKind.CheckLabel(message, at + "/message", errors);
            if (o["create"] is { } create) CheckCreate(create, at + "/create", errors);
        }
    }

    private static void CheckCreate(JsonNode create, string at, List<DefinitionFieldError> errors)
    {
        if (create is not JsonObject c || c.Any(p => p.Key is not ("values" or "permission")) || c["values"] is not JsonObject { Count: > 0 } values || values.Count > MaxCreateValues
            || values.Any(v => !RecordLookups.ColumnName.IsMatch(v.Key) || v.Value is null or JsonObject or JsonArray))
            errors.Add(new(at, "wrong-type", "Def_Err_Type", $"create is {{ values, permission }}: values (1 to {MaxCreateValues}) is a property of the row to a text with {{text}} or {{now}}, a number or true or false."));
        else if (c["permission"] is { } permission && (EntityJson.Str(permission) is not { } name || !RecordSql.Permission.IsMatch(name)))
            errors.Add(new(at + "/permission", "wrong-type", "Def_Err_Type", "permission is a permission name (Module.Action)."));
    }

    /// <summary>The select of the row a typed text names: the entity's rows whose <paramref name="by"/> equals the text without case, the preferred one first, then the lowest key. Null when a
    /// property is unknown (nothing is found: fail closed). Parameter 0 is the text; parameter 1, with <paramref name="prefer"/>, the preferred value.</summary>
    public static string? Sql((string Table, string Key, IReadOnlyDictionary<string, string> Columns)? entity, string by, string? prefer)
    {
        if (entity is not { } e || !e.Columns.TryGetValue(by, out var column)) return null;
        var order = e.Key;
        if (prefer is not null)
        {
            if (!e.Columns.TryGetValue(prefer, out var preferred)) return null;
            order = $"CASE WHEN {preferred} = @p1 THEN 0 ELSE 1 END, {e.Key}";
        }
        return $"SELECT TOP (1) {e.Key} FROM {e.Table} WHERE UPPER({column}) = UPPER(@p0) ORDER BY {order};";
    }

    /// <summary>The invocation with every resolved id posted under its entry's name; or the refusal of the first text that names no row.</summary>
    public static async Task<(ActionOutcome? Refusal, ActionInvocation Invocation)> ApplyAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject p, ActionInvocation invocation,
        IReadOnlyDictionary<string, object?>? current, CancellationToken ct)
    {
        if (p[Parameter] is not JsonObject entries) return (null, invocation);
        var values = new Dictionary<string, string?>(invocation.Values, StringComparer.Ordinal);
        foreach (var (name, node) in entries)
        {
            if (node is not JsonObject o || EntityJson.Str(o["from"]) is not { } from || !invocation.Values.ContainsKey(from)) continue;   // not posted: the lookup stays as it is
            var text = invocation.Values[from]?.Trim();
            if (string.IsNullOrEmpty(text)) { values[name] = ""; continue; }
            var message = o["message"] is JsonObject m && EntityJson.Str(m["en"]) is { } en && EntityJson.Str(m["fa"]) is { } fa
                ? TranslatableText.Of(("en", en), ("fa", fa)) : TranslatableText.Of(("en", "No row has this value."), ("fa", "ردیفی با این مقدار وجود ندارد."));
            var refused = ActionOutcome.Refused(message);
            if (type.Field(EntityJson.Str(o["field"]) ?? "") is not { Type: "lookup", Target: { } target } lookup || RecordEntityLookups.EntityName(target) is not { } entityName) return (refused, invocation);
            var prefer = (o["prefer"] as JsonObject)?.FirstOrDefault();
            var parameters = new List<object?> { text };
            if (prefer is { Value: { } own })
            {
                var ownField = EntityJson.Str(own) ?? "";
                parameters.Add(current is not null ? current.GetValueOrDefault(ownField) : invocation.Values.GetValueOrDefault(ownField));
            }
            if (Sql(RecordWhere.EntityKeyTable(entityName), EntityJson.Str(o["by"]) ?? "", prefer?.Key) is not { } sql) return (refused, invocation);
            var found = await RecordDb.RowsAsync(db, sql, parameters, ["id"], ct);
            if (found.Count == 0)
            {
                if (o["create"] is not JsonObject create) return (refused, invocation);
                if (EntityJson.Str(create["permission"]) is { } needed && !await services.GetRequiredService<IDefinitionAccess>().CanOpenAsync(needed, invocation.Roles, ct)) return (ActionOutcome.Refused(RecordGates.Forbidden), invocation);   // asked here: the bound permissions of the type are those of its own rules and gates, never this one
                var spec = new JsonObject { ["name"] = EntityJson.Str(o["by"]), ["create"] = new JsonObject { ["values"] = create["values"]!.DeepClone() } };
                var (made, why) = await new StagedImportEntities(db, services.GetRequiredService<EntityCatalog>()).EnsureAsync(lookup, spec, text, n => invocation.Values.GetValueOrDefault(n), ct);
                if (why is not null) return (ActionOutcome.Refused(why), invocation);
                if (made is null) return (refused, invocation);
                values[name] = made.Value.ToString(CultureInfo.InvariantCulture);
                continue;
            }
            values[name] = Convert.ToString(found[0]["id"], CultureInfo.InvariantCulture);
        }
        return (null, invocation with { Values = values });
    }
}

/// <summary>The <c>note</c> input of a deactivation: one more audit row that says why.</summary>
public static class RecordAuditNote
{
    public const string Parameter = "note";
    public const int MaxText = 4000;

    public static void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (parameters?[Parameter] is not { } node) return;
        if (node is not JsonObject o || o.Any(p => p.Key is not ("action" or "text" or "max")) || EntityJson.Str(o["action"]) is not { Length: > 0 and <= 50 } || EntityJson.Str(o["text"]) is not { Length: > 0 and <= 500 }
            || o["max"] is { } max && !(max is JsonValue mv && mv.TryGetValue<int>(out var n) && n is >= 1 and <= MaxText))
            errors.Add(new("/" + Parameter, "wrong-type", "Def_Err_Type", $"note is {{ action, text, max }}: the action name and the text of one more audit row; {{name}} in the text is a posted value, cut to max (1 to {MaxText})."));
    }

    /// <summary>The text of the note: every <c>{name}</c> slot filled with the posted value, trimmed and cut to <paramref name="max"/> characters; an unknown name reads empty.</summary>
    public static string Text(string template, IReadOnlyDictionary<string, string?> values, int max)
        => System.Text.RegularExpressions.Regex.Replace(template, @"\{([A-Za-z][A-Za-z0-9]*)\}", m =>
        {
            var value = (values.GetValueOrDefault(m.Groups[1].Value) ?? "").Trim();
            return value.Length <= max ? value : value[..max];
        });

    public static Task WriteAsync(PEMSDbContext db, RecordType type, JsonObject p, int id, ActionInvocation invocation, CancellationToken ct)
    {
        if (p[Parameter] is not JsonObject o || EntityJson.Str(o["action"]) is not { } action || EntityJson.Str(o["text"]) is not { } text) return Task.CompletedTask;
        var max = o["max"] is JsonValue mv && mv.TryGetValue<int>(out var n) ? n : 1000;
        return RecordAudit.WriteAsync(db, [new RecordAuditRow(RecordAudit.EntityOf(type), id.ToString(CultureInfo.InvariantCulture), action, Text(text, invocation.Values, max))], invocation.UserName, ct);
    }
}
