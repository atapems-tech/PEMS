using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (ERP round 1): record.update-where (a step): changes every row of a record type that fits a where, each through the update pipeline (rules, unique, audit, stamps), in the
// transaction of the action. It is the "close the open row before the new one is added" and "end the rows of this parent" of a write that touches rows it was not given the id of.
//   { "handler": "record.update-where", "as": "closed", "values": { "ownerId": "field:ownerId", "from": "field:from" },
//     "parameters": { "recordType": "shop.price", "where": { "owner": "param:ownerId", "is-active": true, "valid-to": null },
//                     "set": { "valid-to": "addDays(values.from, -1)" }, "first": { "order": "valid-from", "desc": true } } }
// where is the record where (P8: operators, $now, $today, exists / notExists, paths); "param:name" is a value the step was given (values) or the post; a required parameter that is missing
// fits no row. set is a field (or the active flag) to an expression over values (the step's values, texts) and row (the matched row as stored). first keeps one row, the first in that
// order. "remove": true in place of set deletes each matched row (SCRUM-1087: a reset that clears the rows of one owner): the delete right decides, and each row goes through record.delete, with
// its rules on delete, the check that nothing uses it and its audit row. The user needs the edit right of the record type and changes only rows the row access shows. No row is a success (count 0); more than MaxRows refuses; a refusal of any row is
// the refusal of the step. It returns count, so a later step reads step:{as}.count.

public sealed class RecordUpdateWhereAction(IServiceScopeFactory scopes) : IActionHandler, IStepResultKeys, IAccessGate<ActionInvocation>
{
    public const string HandlerKey = "record.update-where";
    public const int MaxRows = 500;
    public static readonly IReadOnlyCollection<string> Roots = RecordRowFind.Roots;   // SCRUM-1350: found, the row a find gave for the matched row (RecordRowFind)
    private static readonly CatalogInputs Properties = CatalogInputs.Of("action:record.update-where");
    private static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));
    private static ActionOutcome NotSetUp() => ActionOutcome.Refused(Msg("The action is not set up.", "کنش درست تنظیم نشده است."));

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyCollection<string>? ReturnedKeys(JsonObject? parameters) => ["count"];

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        RecordFields.CheckKey(parameters, errors);
        if (parameters is null) return errors;
        foreach (var p in parameters) if (!Properties.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a parameter of record.update-where."));
        if (parameters["where"] is not JsonObject { Count: > 0 } where || !RecordFilter.IsWhere(where)) errors.Add(new("/where", "required", "Def_Err_Required", "where says which rows change (never every row). " + RecordFilter.WhereShape));
        if (parameters["remove"] is { } remove && !(remove is JsonValue rv && rv.TryGetValue<bool>(out _))) errors.Add(new("/remove", "wrong-type", "Def_Err_Type", "remove is true or false."));
        if (Removes(parameters))
        {
            if (parameters["set"] is not null) errors.Add(new("/set", "wrong-type", "Def_Err_Type", "A row is changed (set) or deleted (remove), not both."));
        }
        else if (parameters["set"] is not JsonObject { Count: > 0 } set) errors.Add(new("/set", "required", "Def_Err_Required", "set is an object: a field of the record to an expression over values and row."));
        else foreach (var (name, node) in set)
        {
            if (!RecordSql.IsName(name)) errors.Add(new("/set/" + name, "invalid-name", "Def_Err_Key", "set names fields of the record."));
            if (EntityJson.Str(node) is not { Length: > 0 and <= 2000 } expression) errors.Add(new("/set/" + name, "wrong-type", "Def_Err_Type", "A set value is an expression over values and row."));
            else if (!ExpressionCompiler.TryCompile(expression, out _, out var error, Roots)) errors.Add(new("/set/" + name, error!.Code, "Def_Err_Expression", error.Message));
        }
        if (parameters["first"] is { } first && (first is not JsonObject f || !RecordSql.IsName(EntityJson.Str(f["order"])) || f.Any(x => !CatalogInputs.Of("action:record.update-where.first").Contains(x.Key)) || (f["desc"] is { } d && !(d is JsonValue dv && dv.TryGetValue<bool>(out _)))))
            errors.Add(new("/first", "wrong-type", "Def_Err_Type", "first is { order: field, desc: true or false }: only the first matched row in that order changes."));
        RecordRowFind.Check(parameters, errors);
        RecordAccess.CheckPermission(parameters[RecordAccess.Permission], "/permission", errors);   // SCRUM-1364
        return errors;
    }

    /// <summary>Whether the step deletes the matched rows instead of changing them. Pure.</summary>
    public static bool Removes(JsonObject? parameters) => parameters?["remove"] is JsonValue v && v.TryGetValue<bool>(out var remove) && remove;

    /// <summary>The <c>TOP (1) </c> prefix and the ORDER BY of the read of the rows: with <c>first</c> one row, the first in that order, else every row by id. Pure.</summary>
    public static (string Top, string Order) FirstOrder(RecordType type, JsonObject parameters)
    {
        var id = RecordSql.Sys(type, "id");
        if (parameters["first"] is not JsonObject first || RecordFields.Of(type, EntityJson.Str(first["order"])) is not { } field) return ("", id);
        var down = first["desc"] is JsonValue d && d.TryGetValue<bool>(out var desc) && desc ? " DESC" : "";
        return ("TOP (1) ", $"{RecordSql.Column(type, field.Name)}{down}, {id}{down}");
    }

    /// <summary>
    /// The changes of one matched row: each <c>set</c> expression over the step's values and the row, converted as a write converts a posted text. The reason when a field is unknown, an
    /// expression cannot be worked out or a value does not fit its field. Pure.
    /// </summary>
    public static (Dictionary<string, object?>? Changes, TranslatableText? Problem) Changes(RecordType type, JsonObject set, IReadOnlyDictionary<string, string?> values, IReadOnlyDictionary<string, object?> row, string? userName,
        IReadOnlyDictionary<string, object?>? found = null)
    {
        var context = new ExpressionContext(new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["values"] = values.ToDictionary(v => v.Key, v => (object?)v.Value, StringComparer.Ordinal),
            ["row"] = row.ToDictionary(r => r.Key, r => RecordValues.Shown(r.Value), StringComparer.Ordinal),
            [RecordRowFind.Found] = found ?? new Dictionary<string, object?>(StringComparer.Ordinal),
        }, DateTime.Now);
        var changes = new Dictionary<string, object?>(StringComparer.Ordinal);
        var active = RecordSql.SystemName(type, "isActive");
        foreach (var (name, node) in set)
        {
            object? result;
            try { result = ExpressionCompiler.Compile(EntityJson.Str(node) ?? "", Roots).Evaluate(context); }
            catch (ExpressionException) { return (null, Msg($"The value of '{name}' could not be worked out.", $"مقدار «{name}» قابل محاسبه نبود.")); }
            if (name == active)
            {
                if (result is not bool flag) return (null, Msg($"The value of '{name}' does not fit its field.", $"مقدار «{name}» با فیلد خود جور نیست."));
                changes[name] = flag;
                continue;
            }
            if (type.Field(name) is not { } field || field.Rollup is not null) return (null, Msg("The action is not set up.", "کنش درست تنظیم نشده است."));
            var text = result switch { null => null, DateTime d => d.ToString("s", CultureInfo.InvariantCulture), bool b => b ? "true" : "false", IFormattable f => f.ToString(null, CultureInfo.InvariantCulture), _ => result.ToString() };
            var value = RecordValues.Convert(field, text, userName);
            if (value is EntityJson.NotConvertible) return (null, Msg($"The value of '{name}' does not fit its field.", $"مقدار «{name}» با فیلد خود جور نیست."));
            changes[name] = value;
        }
        return (changes, null);
    }

    /// <summary>SCRUM-1283: the checks before the run, no row read: the parameters and the record type (else not set up), then a system model and the edit right of the type (else denied).</summary>
    private static async Task<(RecordType? Type, GateResult Gate)> GateAsync(IServiceProvider services, ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters;
        var removes = Removes(p);
        if (p?["where"] is not JsonObject || !removes && p["set"] is not JsonObject) return (null, GateResult.Stop(NotSetUp()));
        if (await services.GetRequiredService<RecordTypeRegistry>().GetAsync(EntityJson.Str(p["recordType"]), ct) is not { } type) return (null, GateResult.Stop(NotSetUp()));
        if (ModelSystemTables.Refuse(type) is { } kept) return (null, GateResult.Deny(kept));
        if (!removes && ModelAdoptions.LacksActive(type) && ((JsonObject)p["set"]!).ContainsKey(RecordSql.SystemName(type, "isActive"))) return (null, GateResult.Stop(NotSetUp()));
        if (!await RecordAccess.CanWriteAsync(services, type, removes ? type.DeletePermission : type.EditPermission, invocation.Roles, ct))
            return (null, GateResult.Deny(ActionOutcome.Refused(Msg("You may not do this.", "اجازه‌ی انجام این کار را ندارید."))));
        // SCRUM-1364: the rows bound to the reader, or every row the where keeps for a holder of the permission the step names (the edit right still decides)
        return await RecordAccess.RowsForAsync(services, type, EntityJson.Str(p[RecordAccess.Permission]), invocation.Roles, ct) is { } rows
            ? (rows, GateResult.Pass)
            : (null, GateResult.Deny(ActionOutcome.Refused(Msg("You may not do this.", "اجازه‌ی انجام این کار را ندارید."))));
    }

    public async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        return !(await GateAsync(scope.ServiceProvider, invocation, ct)).Gate.Denied;
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var p = invocation.Parameters;
        var (gated, gate) = await GateAsync(services, invocation, ct);
        if (gate.Refusal is { } denied) return denied;
        var (set, where) = (p!["set"] as JsonObject ?? [], (JsonObject)p["where"]!);
        var removes = Removes(p);
        var type = gated!;
        var db = services.GetRequiredService<PEMSDbContext>();

        var parameters = new List<object?>();
        var filter = new RecordFilter(type, parameters);
        RecordRowAccess.Apply(filter, type, invocation.Roles, invocation.UserName);
        filter.Fixed(await RecordWhere.PrepareAsync(services, filter, type, where, key => invocation.Values.GetValueOrDefault(key), ct), invocation.UserName);
        var table = RecordSql.Quoted(type.Key);
        var id = RecordSql.Sys(type, "id");
        var (top, order) = FirstOrder(type, p);
        var count = Convert.ToInt32(await RecordDb.ScalarAsync(db, $"SELECT COUNT(*) FROM {table}{filter.Sql};", parameters, ct), CultureInfo.InvariantCulture);
        if (top.Length == 0 && count > MaxRows)
            return ActionOutcome.Refused(Msg($"This step would change {count} records, more than {MaxRows}; it is refused.", $"این گام {count} رکورد را تغییر می‌داد، بیش از {MaxRows}؛ پذیرفته نشد."));
        var ids = (await RecordDb.RowsAsync(db, $"SELECT {top}{id} FROM {table}{filter.Sql} ORDER BY {order};", parameters, ["id"], ct)).Select(r => Convert.ToInt32(r["id"], CultureInfo.InvariantCulture)).ToList();
        var changed = 0;
        foreach (var matched in ids)
        {
            if (await RecordFields.RowAsync(db, type, matched, ct) is not { } current) continue;
            // SCRUM-1350: the row a find gives for this row, then the refusals over it, before the change
            var posted = invocation.Values.ToDictionary(v => v.Key, v => (object?)v.Value, StringComparer.Ordinal);
            var shown = current.ToDictionary(r => r.Key, r => RecordValues.Shown(r.Value), StringComparer.Ordinal);
            if (await RecordRowFind.FoundAsync(services, p, posted, shown, invocation, ct) is not { } found) return NotSetUp();
            if (RecordRowFind.Refused(p, posted, shown, found, DateTime.Now) is { } refusal) return ActionOutcome.Refused(refusal);
            if (removes)
            {
                var gone = invocation with
                {
                    Parameters = new JsonObject { ["recordType"] = EntityJson.Str(p["recordType"]) },
                    Values = new Dictionary<string, string?>(StringComparer.Ordinal) { ["id"] = matched.ToString(CultureInfo.InvariantCulture) },
                };
                var deleted = await new RecordDeleteAction(scopes).ExecuteAsync(gone, ct);
                if (!deleted.Ok) return deleted;
                changed++;
                continue;
            }
            var (changes, problem) = Changes(type, set, invocation.Values, current, invocation.UserName, found);
            if (changes is null) return ActionOutcome.Refused(problem!);
            if (await RecordWrites.UpdateAsync(services, db, type, matched, current, changes, invocation.UserName, ct) is { } refused) return refused;
            changed++;
        }
        return ActionOutcome.Done(null, null, new Dictionary<string, string?>(StringComparer.Ordinal) { ["count"] = changed.ToString(CultureInfo.InvariantCulture) });
    }
}
