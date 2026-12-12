using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-34 (#10), ADR-0017: writes of record types, with the parameter vocabulary of the entity handlers (chapter 4 section 7) so a module builder learns one language:
// recordType; map (form field to record field, create and update); required; defaults (create: a literal, "$now", "$utcnow" or "$user"); unique ({ fields, message, ignoreEmpty, where }); deny
// ({ when, message } over row, values and user); deactivate (delete: set isActive to false instead of removing the row); field (toggle: a bool field, isActive when omitted); redirect (create: a path with
// {id} and {field} placeholders). The record type adds its own rules: a required field must have a value, a unique field may not repeat, a value must fit the type, size and range of its field.
// The posted id names the row for update, delete and toggle. The new row's id is returned as "id", so a following step reads it as step:{as}.id.

public abstract class RecordWriteAction(IServiceScopeFactory scopes, string key) : IActionHandler, IAccessGate<ActionInvocation>
{
    public string Key => key;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    protected virtual bool NeedsMap => true;
    protected abstract string? PermissionOf(RecordType t);

    protected static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));
    protected static ActionOutcome NotSetUp() => ActionOutcome.Refused(Msg("The action is not set up.", "کنش درست تنظیم نشده است."));
    protected static ActionOutcome NotFound() => ActionOutcome.Refused(Msg("The record no longer exists.", "رکورد دیگر وجود ندارد."));

    public virtual IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        RecordFields.CheckKey(parameters, errors);
        if (parameters is null) return errors;
        if (NeedsMap && (parameters["map"] is not JsonObject map || map.Count == 0)) errors.Add(new("/map", "required", "Def_Err_Required", "map is required: form field to record field."));
        if (parameters["map"] is JsonObject m) RecordFields.CheckNames(m.Select(x => EntityJson.Str(x.Value) ?? ""), "/map", errors);
        RecordFields.CheckNames(EntityJson.Names(parameters["required"]), "/required", errors);
        if (parameters["defaults"] is { } d)
        {
            if (d is not JsonObject defaults) errors.Add(new("/defaults", "wrong-type", "Def_Err_Type", "defaults is an object: field to value."));
            else RecordFields.CheckNames(defaults.Select(x => x.Key), "/defaults", errors);
        }
        if (parameters["unique"] is { } u)
        {
            if (u is not JsonArray unique) errors.Add(new("/unique", "wrong-type", "Def_Err_Type", "unique is a list of rules."));
            else for (var i = 0; i < unique.Count; i++)
            {
                if (unique[i] is not JsonObject rule || EntityJson.Names(rule["fields"]).Count == 0) { errors.Add(new($"/unique/{i}", "wrong-type", "Def_Err_Type", "A unique rule is { fields, message, ignoreEmpty, where }.")); continue; }
                RecordFields.CheckNames(EntityJson.Names(rule["fields"]), $"/unique/{i}/fields", errors);
                if (rule["where"] is { } w && w is not JsonObject) errors.Add(new($"/unique/{i}/where", "wrong-type", "Def_Err_Type", "where is an object: field to value."));
                if (rule["message"] is { } msg) DataSourceDefinitionKind.CheckLabel(msg, $"/unique/{i}/message", errors);
            }
        }
        errors.AddRange(EntityJson.CheckDeny(parameters["deny"]));
        return errors;
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var (type, gate) = await GateAsync(scope.ServiceProvider, invocation, ct);
        if (gate.Refusal is { } refused) return refused;
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        return await RunAsync(scope.ServiceProvider, db, type!, invocation.Parameters!, invocation, ct);
    }

    /// <summary>SCRUM-1283: the gate of the run (<see cref="IAccessGate{TRequest}"/>): the same decision <see cref="ExecuteAsync"/> takes before it writes.</summary>
    public async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        return !(await GateAsync(scope.ServiceProvider, invocation, ct)).Gate.Denied;
    }

    /// <summary>
    /// SCRUM-1283: the checks before the run, no row read: the record type of the parameters and what the definition may write (else not set up), then the type's write roles and the permission of
    /// the verb (else denied), then <see cref="GateMoreAsync"/>.
    /// </summary>
    private async Task<(RecordType? Type, GateResult Gate)> GateAsync(IServiceProvider services, ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters;
        if (p is null) return (null, GateResult.Stop(NotSetUp()));
        var type = await services.GetRequiredService<RecordTypeRegistry>().GetAsync(EntityJson.Str(p["recordType"]), ct);
        if (type is null || RecordSchemaApplier.Usage("action", p, new Dictionary<string, RecordType> { [type.Key] = type }).Any()) return (null, GateResult.Stop(NotSetUp()));
        // a definition writes fields and isActive only: the id, the record key and the stamps are the engine's
        var targets = ((p["map"] as JsonObject)?.Select(m => EntityJson.Str(m.Value) ?? "") ?? []).Concat((p["defaults"] as JsonObject)?.Select(d => d.Key) ?? []);
        if (targets.Any(t => (type.Field(t) is null && t != RecordSql.SystemName(type, "isActive")) || type.Field(t)?.Rollup is not null)) return (null, GateResult.Stop(NotSetUp()));   // SCRUM-35: the engine writes a rollup; SCRUM-1258: is-active in a model
        if (!await RecordAccess.CanWriteAsync(services, type, PermissionOf(type), invocation.Roles, ct)) return (null, GateResult.Deny(ActionOutcome.Refused(Msg("You may not do this.", "اجازه‌ی انجام این کار را ندارید."))));
        return (type, await GateMoreAsync(services, type, p, invocation, ct));
    }

    /// <summary>SCRUM-1283: a verb's own checks before its run, no row read (the template list of createFrom); <see cref="GateResult.Pass"/> by default.</summary>
    protected virtual Task<GateResult> GateMoreAsync(IServiceProvider services, RecordType type, JsonObject p, ActionInvocation invocation, CancellationToken ct) => Task.FromResult(GateResult.Pass);

    protected abstract Task<ActionOutcome> RunAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject p, ActionInvocation invocation, CancellationToken ct);

    /// <summary>A converted default, or null when it does not fit (the definition check reports it).</summary>
    protected static object? Fitting(object? value) => value is EntityJson.NotConvertible ? null : value;

    protected static int? Id(ActionInvocation invocation) => int.TryParse(invocation.Values.GetValueOrDefault("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : null;

    /// <summary>
    /// Applies the mapped form values to <paramref name="row"/>; the first value that does not fit refuses on its form field. SCRUM-1263: a field the user may not write (its read and write roles)
    /// is left as it is when the post does not carry it or carries its <paramref name="current"/> value (none while the record is new); a post that changes it is refused on its form field.
    /// </summary>
    protected static ActionOutcome? Apply(RecordType type, JsonObject p, ActionInvocation invocation, Dictionary<string, object?> row, IReadOnlyDictionary<string, object?>? current = null)
    {
        foreach (var (formField, target) in p["map"] as JsonObject ?? [])
        {
            // SCRUM-1270: a change of a model row keeps a field the form or the call does not carry (a screen that arranges a few fields, a PUT of some of them); a form carries every field it declares
            if (current is not null && type.IsModel && !invocation.Values.ContainsKey(formField)) continue;
            var field = RecordFields.Of(type, EntityJson.Str(target))!;
            var locked = type.Field(field.Name) is { } own && !own.CanWrite(invocation.Roles);
            if (locked && !invocation.Values.ContainsKey(formField)) continue;
            var value = RecordValues.Convert(field, invocation.Values.GetValueOrDefault(formField), invocation.UserName);
            if (locked)
            {
                if (value is not EntityJson.NotConvertible && Same(value, current?.GetValueOrDefault(field.Name))) continue;
                return ActionOutcome.Refused(formField, Msg("You may not change this field.", "اجازه‌ی تغییر این فیلد را ندارید."));
            }
            // SCRUM-1270: a choice the row already holds is kept although it is not one of the field's choices (removed later, or carried from a customer's value list); a new value must be one
            if (value is EntityJson.NotConvertible && current is not null && field.Type == "choice" && Same(invocation.Values.GetValueOrDefault(formField), current.GetValueOrDefault(field.Name)))
                value = RecordValues.ConvertHeld(field, invocation.Values.GetValueOrDefault(formField), invocation.UserName);
            if (value is EntityJson.NotConvertible) return ActionOutcome.Refused(formField, Msg("The value is not valid.", "مقدار معتبر نیست."));
            row[field.Name] = value;
        }
        return null;
    }

    /// <summary>SCRUM-1263: the same stored value: both empty, the same number, or the same text as the rows show it (dates as ISO text).</summary>
    public static bool Same(object? a, object? b)
    {
        a = RecordValues.Shown(a);
        b = RecordValues.Shown(b);
        if (a is null or "") return b is null or "";
        if (b is null or "") return false;
        if (a is int or long or short or decimal or double && b is int or long or short or decimal or double)
            return Convert.ToDecimal(a, CultureInfo.InvariantCulture) == Convert.ToDecimal(b, CultureInfo.InvariantCulture);
        return string.Equals(EntityJson.Show(a), EntityJson.Show(b), StringComparison.Ordinal);
    }

    /// <summary>The required fields (of the record type and of the action) that have no value; refused on the form field that carries it, else for the form.</summary>
    protected static ActionOutcome? CheckRequired(RecordType type, JsonObject p, Dictionary<string, object?> row, bool onlyMapped)
    {
        var map = p["map"] as JsonObject ?? [];
        // a numbered field is filled by the engine at insert (SCRUM-35), so it is not required of the form (SCRUM-1017: this comment once cut the statement off)
        var required = type.Fields.Where(f => f.Required && f.Numbering is null).Select(f => f.Name).Concat(EntityJson.Names(p["required"])).Distinct(StringComparer.Ordinal);
        foreach (var name in required)
        {
            if (onlyMapped && !row.ContainsKey(name)) continue;
            if (row.GetValueOrDefault(name) is not (null or "")) continue;
            var formField = map.FirstOrDefault(m => EntityJson.Str(m.Value) == name).Key;
            return formField is null ? ActionOutcome.Refused(Msg($"'{name}' is required.", $"«{name}» الزامی است.")) : ActionOutcome.Refused(formField, Msg("This field is required.", "این فیلد الزامی است."));
        }
        return null;
    }

    /// <summary>The unique fields of the record type and the unique rules of the action: no other row may have the same values (text compared without case).</summary>
    protected static async Task<ActionOutcome?> CheckUniqueAsync(PEMSDbContext db, RecordType type, JsonObject p, Dictionary<string, object?> row, int? self, string? userName, CancellationToken ct)
    {
        var map = p["map"] as JsonObject ?? [];
        var rules = type.Fields.Where(f => f.Unique).Select(f => (Fields: (IReadOnlyList<string>)new[] { f.Name }, Rule: (JsonObject?)null)).ToList();
        if (type.UniqueRules is { } typeRules) rules.AddRange(typeRules.Select(u => (EntityJson.Names(u["fields"]), (JsonObject?)u)));   // SCRUM-1233: the record type's rules
        if (p["unique"] is JsonArray unique) rules.AddRange(unique.OfType<JsonObject>().Select(u => (EntityJson.Names(u["fields"]), (JsonObject?)u)));
        foreach (var (fields, rule) in rules)
        {
            var values = fields.Select(f => row.GetValueOrDefault(f)).ToList();
            var ignoreEmpty = rule is null || rule["ignoreEmpty"] is JsonValue ie && ie.TryGetValue<bool>(out var skip) && skip;
            if (ignoreEmpty && values.Any(v => v is null or "")) continue;
            var parameters = new List<object?>();
            var filter = new RecordFilter(type, parameters);
            for (var i = 0; i < fields.Count; i++)
            {
                var column = RecordSql.Column(type, fields[i]);
                filter.Add(values[i] switch
                {
                    null => $"{column} IS NULL",
                    string s => $"LOWER(LTRIM(RTRIM({column}))) = {filter.Param(s.Trim().ToLowerInvariant())}",
                    var v => $"{column} = {filter.Param(v)}",
                });
            }
            filter.Fixed(rule?["where"] as JsonObject, userName);
            if (self is { } id) filter.Add($"{RecordSql.Sys(type, "id")} <> {filter.Param(id)}");
            var exists = Convert.ToInt32(await RecordDb.ScalarAsync(db, $"SELECT CASE WHEN EXISTS (SELECT 1 FROM {RecordSql.Quoted(type.Key)}{filter.Sql}) THEN 1 ELSE 0 END;", parameters, ct), CultureInfo.InvariantCulture) == 1;
            if (!exists) continue;
            var message = rule?["message"]?.Deserialize<TranslatableText>(PemsJson.Options) ?? Msg("This already exists.", "این مورد از قبل وجود دارد.");
            var formField = map.FirstOrDefault(m => fields.Contains(EntityJson.Str(m.Value) ?? "")).Key;
            return formField is null ? ActionOutcome.Refused(message) : ActionOutcome.Refused(formField, message);
        }
        return null;
    }

    /// <summary>SCRUM-35: works out the computed fields into <paramref name="row"/>; a refusal when one does not fit its field (a definition error, reported on the form).</summary>
    protected static async Task<ActionOutcome?> ComputeAsync(IServiceProvider services, PEMSDbContext db, RecordType type, Dictionary<string, object?> row, string? userName, CancellationToken ct)
    {
        var keys = type.Fields.Select(f => f.Compute is null ? null : f.ComputeSettings).OfType<string>().ToList();
        var settings = keys.Count == 0 ? null : await RecordRules.SettingsAsync(services, db, keys, ct);   // SCRUM-1027: computed fields that read settings
        return RecordComputed.Apply(type, row, userName, DateTime.Today, settings) is { } field
            ? ActionOutcome.Refused(Msg($"The computed value '{field}' could not be worked out.", $"مقدار محاسبه‌ای «{field}» به دست نیامد."))
            : null;
    }

    /// <summary>SCRUM-1007: the refusal of a broken record rule, on the form field that carries the rule's field when the form maps it.</summary>
    protected static ActionOutcome Refusal(JsonObject p, RecordRule rule)
    {
        var formField = rule.Field is null ? null : (p["map"] as JsonObject ?? []).FirstOrDefault(m => EntityJson.Str(m.Value) == rule.Field).Key;
        return formField is null ? ActionOutcome.Refused(RecordRules.MessageOf(rule)) : ActionOutcome.Refused(formField, RecordRules.MessageOf(rule));
    }

    /// <summary>A row as the deny rules and the returned values see it: dates as ISO text, numbers as numbers.</summary>
    protected static IReadOnlyDictionary<string, object?> Shown(Dictionary<string, object?> row) => row.ToDictionary(r => r.Key, r => RecordValues.Shown(r.Value), StringComparer.Ordinal);
}

public sealed class RecordCreateAction(IServiceScopeFactory scopes) : RecordWriteAction(scopes, "record.create")
{
    protected override string? PermissionOf(RecordType t) => t.CreatePermission;

    public override IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = base.ValidateParameters(parameters).ToList();
        if (parameters?["redirect"] is { } r && (EntityJson.Str(r) is not { } s || !s.StartsWith('/') || s.StartsWith("//"))) errors.Add(new("/redirect", "invalid-redirect", "Def_Err_Redirect", "redirect is a path of this site."));
        return errors;
    }

    protected override async Task<ActionOutcome> RunAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        var row = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (Apply(type, p, invocation, row) is { } invalid) return invalid;
        // defaults of the action, then of the record type, for what the form left empty
        foreach (var (name, v) in p["defaults"] as JsonObject ?? [])
            if (row.GetValueOrDefault(name) is null or "") row[name] = Fitting(RecordValues.Default(RecordFields.Of(type, name)!, v, invocation.UserName));
        foreach (var (name, v) in type.Defaults ?? [])   // SCRUM-1233: the record type's defaults
            if (row.GetValueOrDefault(name) is null or "") row[name] = Fitting(RecordValues.Default(RecordFields.Of(type, name)!, v, invocation.UserName));
        foreach (var f in type.Fields.Where(f => f.Default is not null))
            if (row.GetValueOrDefault(f.Name) is null or "") row[f.Name] = Fitting(RecordValues.Default(f, f.Default, invocation.UserName));
        var flow = await ModelFlows.ForAsync(services, type, ct);   // SCRUM-1264: a model with a workflow starts in its initial status
        if (flow is not null) ModelFlows.SetInitial(flow, type, row);
        if (await ComputeAsync(services, db, type, row, invocation.UserName, ct) is { } uncomputable) return uncomputable;
        if (CheckRequired(type, p, row, onlyMapped: false) is { } missing) return missing;
        if (EntityJson.Denied(p["deny"], (IReadOnlyDictionary<string, object?>?)null, invocation.Values, invocation.UserName, invocation.Roles) is { } denied) return ActionOutcome.Refused(denied);
        if (await RecordRules.CheckAsync(services, db, type, row, null, invocation.UserName, ct) is { } broken) return Refusal(p, broken);   // SCRUM-1007
        if (await CheckUniqueAsync(db, type, p, row, null, invocation.UserName, ct) is { } duplicate) return duplicate;
        await using var own = flow is not null && db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;   // SCRUM-1264: the row and its start in the history together
        await InsertAsync(db, type, row, invocation.UserName, ct);
        if (flow is not null && await ModelFlows.StartedAsync(services, db, flow, type, row, invocation, ct) is { } unstarted) return unstarted;   // SCRUM-1304 (F22): a Failed entry undoes the create
        await RecordRollups.RefreshAsync(services, db, type, [row], invocation.UserName, ct);   // SCRUM-35
        if (own is not null) await own.CommitAsync(ct);
        var returned = Shown(row).ToDictionary(r => r.Key, r => (string?)EntityJson.Show(r.Value), StringComparer.Ordinal);
        var redirect = EntityJson.Str(p["redirect"]);
        if (redirect is not null)
            foreach (var (name, value) in returned) redirect = redirect.Replace("{" + name + "}", Uri.EscapeDataString(value ?? ""), StringComparison.Ordinal);
        return ActionOutcome.Done(null, redirect, returned);
    }

    /// <summary>Inserts one row and writes its new id (and the number of a numbered field left empty) back into <paramref name="row"/>. SCRUM-1004: shared by record.create and record.createFrom.</summary>
    internal static async Task InsertAsync(PEMSDbContext db, RecordType type, Dictionary<string, object?> row, string? userName, CancellationToken ct)
    {
        // SCRUM-35: a numbered field left empty gets the next number of its pattern inside the insert (one statement, update lock)
        var numbered = type.Fields.FirstOrDefault(f => f.Numbering is not null && row.GetValueOrDefault(f.Name) is null or "");
        foreach (var f in type.Fields.Where(f => f.Rollup is { Measure: "count" or "sum" }))
            row[f.Name] = f.Type == "decimal" ? 0m : 0;   // SCRUM-35: a new record has no children yet
        var writable = row.Where(r => r.Key != "id" && r.Key != numbered?.Name).ToList();
        var parameters = new List<object?> { userName };
        var columns = new List<string> { RecordSql.Sys(type, "createdBy") };
        var values = new List<string> { "@p0" };
        foreach (var (name, value) in writable)
        {
            parameters.Add(value);
            columns.Add(RecordSql.Column(type, name));
            values.Add("@p" + (parameters.Count - 1).ToString(CultureInfo.InvariantCulture));
        }
        var output = "INSERTED." + RecordSql.Sys(type, "id");
        if (numbered is not null)
        {
            var prefix = RecordNumbering.Prefix(numbered.Numbering!, DateTime.Now);
            parameters.Add(prefix);
            columns.Add(RecordSql.Column(type, numbered.Name));
            values.Add(RecordNumbering.NextSql(type, numbered, "@p" + (parameters.Count - 1).ToString(CultureInfo.InvariantCulture), prefix.Length));
            output += ", INSERTED." + RecordSql.Column(type, numbered.Name);
        }
        var sql = $"INSERT INTO {RecordSql.Quoted(type.Key)} ({string.Join(", ", columns)}) OUTPUT {output} VALUES ({string.Join(", ", values)});";
        var inserted = (await RecordDb.RowsAsync(db, sql, parameters, numbered is null ? new[] { "id" } : new[] { "id", numbered.Name }, ct))[0];
        var id = Convert.ToInt32(inserted["id"], CultureInfo.InvariantCulture);
        row["id"] = id;
        if (numbered is not null) row[numbered.Name] = inserted[numbered.Name];
    }
}

/// <summary>
/// SCRUM-1004 (ADR-0017): <c>record.createFrom</c> creates one child record for each row of a template record type (a list shipped as <c>reference-data</c> or kept by the customer), usually as the
/// step after the parent's record.create: <c>{ "as": "items", "handler": "record.createFrom", "parameters": { "recordType": "audit-item", "source": { "recordType": "audit-template-item",
/// "where": { "isActive": true }, "match": { "category": "category" }, "order": "sortOrder" }, "map": { "title": "title", "weight": "weight" }, "parent": "auditId", "defaults": { "status": "open" } },
/// "values": { "parentId": "step:audit.id" } }</c>. <c>map</c> is source field to child field; <c>match</c> is source field to a value of the step (a posted value or an earlier step's result), so the
/// template rows can follow the parent's choice; <c>parent</c> is the child's lookup field set to the value <c>parentId</c> (else <c>id</c>). The rows are copied once: after that they are the record's own.
/// The user needs the read permission of the source and the create permission of the child; each row gets the defaults, computed fields, required and unique checks and numbering of record.create; all rows
/// are written in one transaction (the steps' one, else its own) and more than <c>limit</c> rows (at most 500) refuse the whole step. Returns <c>count</c>.
/// </summary>
public sealed class RecordCreateFromAction(IServiceScopeFactory scopes) : RecordWriteAction(scopes, "record.createFrom")
{
    public const int MaxRows = 500;
    protected override string? PermissionOf(RecordType t) => t.CreatePermission;

    public override IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = base.ValidateParameters(parameters).ToList();
        if (parameters is null) return errors;
        if (parameters["source"] is not JsonObject source) { errors.Add(new("/source", "required", "Def_Err_Required", "source is { recordType, where, match, order }: the template rows.")); return errors; }
        if (!RecordSql.IsTypeKey(EntityJson.Str(source["recordType"]))) errors.Add(new("/source/recordType", "required", "Def_Err_Required", "source.recordType is the key of the template record type or the address of a template model (module.model)."));   // SCRUM-1260
        if (source["where"] is { } w && w is not JsonObject) errors.Add(new("/source/where", "wrong-type", "Def_Err_Type", "where is an object: field to value."));
        if (source["match"] is { } m)
        {
            if (m is not JsonObject match) errors.Add(new("/source/match", "wrong-type", "Def_Err_Type", "match is an object: source field to the name of a value of the step."));
            else
            {
                RecordFields.CheckNames(match.Select(x => x.Key), "/source/match", errors);
                foreach (var (name, value) in match)
                    if (EntityJson.Str(value) is not { Length: > 0 }) errors.Add(new($"/source/match/{name}", "wrong-type", "Def_Err_Type", "A match names a value of the step (text)."));
            }
        }
        if (source["order"] is { } o && !RecordSql.IsName(EntityJson.Str(o))) errors.Add(new("/source/order", "invalid-name", "Def_Err_Key", "order is a field of the source."));
        foreach (var extra in source.Select(x => x.Key).Where(k => k is not ("recordType" or "where" or "match" or "order")))
            errors.Add(new($"/source/{extra}", "unknown-property", "Def_Err_UnknownProperty", $"'{extra}' is not a property of source."));
        if (parameters["map"] is JsonObject map) RecordFields.CheckNames(map.Select(x => x.Key), "/map", errors);
        if (parameters["parent"] is { } parent && !RecordSql.IsName(EntityJson.Str(parent))) errors.Add(new("/parent", "invalid-name", "Def_Err_Key", "parent is the child's lookup field to the parent record."));
        if (parameters["limit"] is { } l && !(l is JsonValue lv && lv.TryGetValue<int>(out var limit) && limit is >= 1 and <= MaxRows)) errors.Add(new("/limit", "out-of-range", "Def_Err_Range", $"limit is a whole number from 1 to {MaxRows}."));
        return errors;
    }

    /// <summary>The most rows the step copies: <c>limit</c>, else <see cref="MaxRows"/>.</summary>
    public static int Limit(JsonObject p) => p["limit"] is JsonValue v && v.TryGetValue<int>(out var l) && l is >= 1 and <= MaxRows ? l : MaxRows;

    /// <summary>One child row from one source row through <c>map</c> (source field to child field); null in <paramref name="row"/> and the source field name when a value does not fit its child field.</summary>
    public static string? MapRow(RecordType child, JsonObject map, IReadOnlyDictionary<string, object?> source, string? userName, Dictionary<string, object?> row)
    {
        foreach (var (from, target) in map)
        {
            var field = RecordFields.Of(child, EntityJson.Str(target));
            if (field is null) return from;
            // SCRUM-1270: a copied value is one a row holds: a choice outside the field's choices is copied as it is
            var value = RecordValues.ConvertHeld(field, EntityJson.Show(RecordValues.Shown(source.GetValueOrDefault(from))) is { Length: > 0 } text ? text : null, userName);
            if (value is EntityJson.NotConvertible) return from;
            row[field.Name] = value;
        }
        return null;
    }

    /// <summary>SCRUM-1283: the template list must be readable, and the copied fields readable in it and writable in the child (the checks the run made first, moved into the gate).</summary>
    protected override async Task<GateResult> GateMoreAsync(IServiceProvider services, RecordType type, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        if (p["source"] is not JsonObject source || p["map"] is not JsonObject map) return GateResult.Stop(NotSetUp());
        var sourceType = await services.GetRequiredService<RecordTypeRegistry>().GetAsync(EntityJson.Str(source["recordType"]), ct);
        if (sourceType is null || RecordSchemaApplier.SourceUsage("action", p, new Dictionary<string, RecordType> { [sourceType.Key] = sourceType }).Any()) return GateResult.Stop(NotSetUp());
        if (!await RecordAccess.CanReadAsync(services, sourceType, invocation.Roles, ct)) return GateResult.Deny(ActionOutcome.Refused(Msg("You may not read the template list.", "اجازه‌ی خواندن فهرست الگو را ندارید.")));
        // SCRUM-1263: the copied fields are read from the source and written into the child with the user's field roles
        if (map.Any(m => sourceType.Field(m.Key) is { } src && !src.CanRead(invocation.Roles) || type.Field(EntityJson.Str(m.Value)) is { } dst && !dst.CanWrite(invocation.Roles)))
            return GateResult.Deny(ActionOutcome.Refused(Msg("You may not do this.", "اجازه‌ی انجام این کار را ندارید.")));
        return GateResult.Pass;
    }

    protected override async Task<ActionOutcome> RunAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        // the gate (GateMoreAsync) has checked the source, the map and the rights
        var source = (JsonObject)p["source"]!;
        var map = (JsonObject)p["map"]!;
        var sourceType = (await services.GetRequiredService<RecordTypeRegistry>().GetAsync(EntityJson.Str(source["recordType"]), ct))!;

        object? parentId = null;
        if (EntityJson.Str(p["parent"]) is { } parentName)
        {
            if (type.Field(parentName) is not { Type: "lookup" } parentField) return NotSetUp();
            parentId = RecordValues.Convert(parentField, invocation.Values.GetValueOrDefault("parentId") ?? invocation.Values.GetValueOrDefault("id"), invocation.UserName);
            if (parentId is null or EntityJson.NotConvertible) return ActionOutcome.Refused(Msg("The parent record is missing.", "رکورد اصلی مشخص نیست."));
        }

        // the template rows: active only, the fixed where, the match on the step's values, in the source's order
        var parameters = new List<object?>();
        var filter = new RecordFilter(sourceType, parameters);
        RecordRowAccess.Apply(filter, sourceType, invocation.Roles, invocation.UserName);   // SCRUM-1005
        filter.Add(RecordSql.Sys(sourceType, "isActive") + " = 1");
        filter.Fixed(source["where"] as JsonObject, invocation.UserName);
        foreach (var (name, valueName) in source["match"] as JsonObject ?? [])
        {
            var value = RecordValues.Convert(RecordFields.Of(sourceType, name)!, invocation.Values.GetValueOrDefault(EntityJson.Str(valueName) ?? ""), invocation.UserName);
            if (value is EntityJson.NotConvertible) return ActionOutcome.Refused(Msg("The value that selects the template rows is not valid.", "مقداری که ردیف‌های الگو را انتخاب می‌کند معتبر نیست."));
            filter.Add(value is null ? RecordSql.Column(sourceType, name) + " IS NULL" : RecordSql.Column(sourceType, name) + " = " + filter.Param(value));
        }
        var names = map.Select(m => m.Key).Distinct(StringComparer.Ordinal).ToList();
        var limit = Limit(p);
        var order = EntityJson.Str(source["order"]) is { } o ? RecordSql.Column(sourceType, o) + ", " + RecordSql.Sys(sourceType, "id") : RecordSql.Sys(sourceType, "id");
        var sql = $"SELECT TOP ({(limit + 1).ToString(CultureInfo.InvariantCulture)}) {string.Join(", ", names.Select(n => RecordSql.Column(sourceType, n)))} FROM {RecordSql.Quoted(sourceType.Key)}{filter.Sql} ORDER BY {order};";
        var rows = await RecordDb.RowsAsync(db, sql, parameters, names, ct);
        if (rows.Count > limit) return ActionOutcome.Refused(Msg($"The template has more than {limit} rows.", $"الگو بیش از {limit} ردیف دارد."));

        await using var own = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        var written = new List<IReadOnlyDictionary<string, object?>>();
        var flow = await ModelFlows.ForAsync(services, type, ct);   // SCRUM-1264: a model with a workflow starts each row in its initial status
        foreach (var source1 in rows)
        {
            var row = new Dictionary<string, object?>(StringComparer.Ordinal);
            if (MapRow(type, map, source1, invocation.UserName, row) is { } bad)
                return ActionOutcome.Refused(Msg($"The template value '{bad}' does not fit the record.", $"مقدار «{bad}» الگو با رکورد جور نیست."));
            if (EntityJson.Str(p["parent"]) is { } parent) row[parent] = parentId;
            foreach (var (name, v) in p["defaults"] as JsonObject ?? [])
                if (row.GetValueOrDefault(name) is null or "") row[name] = Fitting(RecordValues.Default(RecordFields.Of(type, name)!, v, invocation.UserName));
            foreach (var (name, v) in type.Defaults ?? [])   // SCRUM-1233: the record type's defaults
                if (row.GetValueOrDefault(name) is null or "") row[name] = Fitting(RecordValues.Default(RecordFields.Of(type, name)!, v, invocation.UserName));
            foreach (var f in type.Fields.Where(f => f.Default is not null))
                if (row.GetValueOrDefault(f.Name) is null or "") row[f.Name] = Fitting(RecordValues.Default(f, f.Default, invocation.UserName));
            if (flow is not null) ModelFlows.SetInitial(flow, type, row);
            if (await ComputeAsync(services, db, type, row, invocation.UserName, ct) is { } uncomputable) return uncomputable;
            if (CheckRequired(type, p, row, onlyMapped: false) is { } missing) return missing;
            if (await RecordRules.CheckAsync(services, db, type, row, null, invocation.UserName, ct) is { } broken) return Refusal(p, broken);   // SCRUM-1007
            if (await CheckUniqueAsync(db, type, p, row, null, invocation.UserName, ct) is { } duplicate) return duplicate;
            await RecordCreateAction.InsertAsync(db, type, row, invocation.UserName, ct);
            if (flow is not null && await ModelFlows.StartedAsync(services, db, flow, type, row, invocation, ct) is { } unstarted) return unstarted;   // SCRUM-1304 (F22): a Failed entry undoes them all
            written.Add(row);
        }
        await RecordRollups.RefreshAsync(services, db, type, written, invocation.UserName, ct);   // SCRUM-35: once for all the rows, inside the transaction
        if (own is not null) await own.CommitAsync(ct);
        return ActionOutcome.Done(null, null, new Dictionary<string, string?> { ["count"] = rows.Count.ToString(CultureInfo.InvariantCulture) });
    }
}

public sealed class RecordUpdateAction(IServiceScopeFactory scopes) : RecordWriteAction(scopes, "record.update")
{
    protected override string? PermissionOf(RecordType t) => t.EditPermission;

    protected override async Task<ActionOutcome> RunAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        if (Id(invocation) is not { } id || await RecordFields.RowAsync(db, type, id, ct) is not { } current) return NotFound();
        if (!await RecordRowAccess.CanSeeAsync(db, type, id, invocation.Roles, invocation.UserName, ct)) return NotFound();   // SCRUM-1005
        if (EntityJson.Denied(p["deny"], Shown(current), invocation.Values, invocation.UserName, invocation.Roles) is { } denied) return ActionOutcome.Refused(denied);
        var changes = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (Apply(type, p, invocation, changes, current) is { } invalid) return invalid;
        // SCRUM-1264: the status a workflow drives changes only through its transitions (posting the same value back is fine)
        if (ModelFlow.StatusField(type) is { } statusField && changes.TryGetValue(statusField.Name, out var newStatus) && !Equals(newStatus, current.GetValueOrDefault(statusField.Name))
            && await ModelFlows.ForAsync(services, type, ct) is not null)
            return ActionOutcome.Refused(Msg("The status changes only through the steps of the workflow.", "وضعیت فقط با گام‌های گردش‌کار تغییر می‌کند."));
        if (CheckRequired(type, p, changes, onlyMapped: true) is { } missing) return missing;
        var merged = new Dictionary<string, object?>(current, StringComparer.Ordinal);
        foreach (var (k, v) in changes) merged[k] = v;
        // SCRUM-35: the computed fields follow the changed values
        if (await ComputeAsync(services, db, type, merged, invocation.UserName, ct) is { } uncomputable) return uncomputable;
        foreach (var f in type.Fields.Where(f => f.Compute is not null)) changes[f.Name] = merged[f.Name];
        if (await RecordRules.CheckAsync(services, db, type, merged, id, invocation.UserName, ct) is { } broken) return Refusal(p, broken);   // SCRUM-1007
        if (await CheckUniqueAsync(db, type, p, merged, id, invocation.UserName, ct) is { } duplicate) return duplicate;
        var parameters = new List<object?> { invocation.UserName, id };
        var sets = new List<string> { RecordSql.Sys(type, "updatedAtUtc") + " = SYSUTCDATETIME()", RecordSql.Sys(type, "updatedBy") + " = @p0" };
        foreach (var (name, value) in changes.Where(c => c.Key != "id"))
        {
            parameters.Add(value);
            sets.Add($"{RecordSql.Column(type, name)} = @p{(parameters.Count - 1).ToString(CultureInfo.InvariantCulture)}");
        }
        var count = await RecordDb.ExecuteAsync(db, $"UPDATE {RecordSql.Quoted(type.Key)} SET {string.Join(", ", sets)} WHERE {RecordSql.Sys(type, "id")} = @p1;", parameters, ct);
        if (count > 0) await RecordRollups.RefreshAsync(services, db, type, [current, merged], invocation.UserName, ct);   // SCRUM-35: the parent before and after
        return count == 0 ? NotFound() : ActionOutcome.Done(null, null, new Dictionary<string, string?> { ["id"] = id.ToString(CultureInfo.InvariantCulture) });
    }
}

/// <summary>
/// SCRUM-1258 (design §3.2): <c>record.save</c>, the one save of a derived model form: with a posted <c>id</c> it is <c>record.update</c> of that row, without one <c>record.create</c>. Same parameters,
/// same checks and rights as the two (create needs the create permission, update the edit permission; for a model both are <c>m.x.write</c>). SCRUM-1270: creating stays apart from changing:
/// <c>"create"</c> and <c>"update"</c> may each be <c>false</c> (that mode is refused: no form offers it) or <c>{ "map": {...} }</c> (that mode writes only these fields, in place of <c>map</c>).
/// </summary>
public sealed class RecordSaveAction(IServiceScopeFactory scopes) : IActionHandler
{
    private readonly RecordCreateAction _create = new(scopes);
    private readonly RecordUpdateAction _update = new(scopes);

    public string Key => "record.save";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    /// <summary>SCRUM-1270: the parameters that set one mode apart.</summary>
    public static readonly IReadOnlyList<string> Modes = ["create", "update"];

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        if (parameters is null) return _create.ValidateParameters(parameters);
        var shared = (JsonObject)parameters.DeepClone();
        foreach (var mode in Modes) shared.Remove(mode);
        var errors = _create.ValidateParameters(shared).ToList();
        foreach (var mode in Modes)
        {
            switch (parameters[mode])
            {
                case null:
                case JsonValue v when v.TryGetValue<bool>(out _):
                    break;
                case JsonObject own when own.All(p => p.Key == "map") && own["map"] is JsonObject map:
                    RecordFields.CheckNames(map.Select(x => EntityJson.Str(x.Value) ?? ""), $"/{mode}/map", errors);
                    break;
                default:
                    errors.Add(new($"/{mode}", "wrong-type", "Def_Err_Type", mode + " is true, false (no form offers it) or { map } (the fields it writes)."));
                    break;
            }
        }
        return errors;
    }

    public Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var update = int.TryParse(invocation.Values.GetValueOrDefault("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0;
        var p = invocation.Parameters;
        var own = p?[update ? "update" : "create"];
        if (own is JsonValue v && v.TryGetValue<bool>(out var offered) && !offered)
            return Task.FromResult(ActionOutcome.Refused(update
                ? TranslatableText.Of(("en", "This record cannot be changed here."), ("fa", "این رکورد اینجا تغییر نمی‌کند."))
                : TranslatableText.Of(("en", "A record cannot be added here."), ("fa", "اینجا رکوردی افزوده نمی‌شود."))));
        if (p is not null)
        {
            var effective = (JsonObject)p.DeepClone();
            foreach (var mode in Modes) effective.Remove(mode);
            if (own is JsonObject o && o["map"] is JsonObject map) effective["map"] = map.DeepClone();
            invocation = invocation with { Parameters = effective };
        }
        return update ? _update.ExecuteAsync(invocation, ct) : _create.ExecuteAsync(invocation, ct);
    }
}

public sealed class RecordDeleteAction(IServiceScopeFactory scopes) : RecordWriteAction(scopes, "record.delete")
{
    protected override string? PermissionOf(RecordType t) => t.DeletePermission;
    protected override bool NeedsMap => false;

    public override IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = base.ValidateParameters(parameters).ToList();
        if (parameters?["deactivate"] is { } d && !(d is JsonValue v && v.TryGetValue<bool>(out _))) errors.Add(new("/deactivate", "wrong-type", "Def_Err_Type", "deactivate is true or false."));
        return errors;
    }

    protected override async Task<ActionOutcome> RunAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        if (Id(invocation) is not { } id || await RecordFields.RowAsync(db, type, id, ct) is not { } current) return NotFound();
        if (!await RecordRowAccess.CanSeeAsync(db, type, id, invocation.Roles, invocation.UserName, ct)) return NotFound();   // SCRUM-1005
        if (EntityJson.Denied(p["deny"], Shown(current), invocation.Values, invocation.UserName, invocation.Roles) is { } denied) return ActionOutcome.Refused(denied);
        if (p["deactivate"] is JsonValue dv && dv.TryGetValue<bool>(out var deactivate) && deactivate)
        {
            await RecordDb.ExecuteAsync(db, $"UPDATE {RecordSql.Quoted(type.Key)} SET {RecordSql.Sys(type, "isActive")} = 0, {RecordSql.Sys(type, "updatedAtUtc")} = SYSUTCDATETIME(), {RecordSql.Sys(type, "updatedBy")} = @p0 WHERE {RecordSql.Sys(type, "id")} = @p1;", [invocation.UserName, id], ct);
            await RecordRollups.RefreshAsync(services, db, type, [current], invocation.UserName, ct);   // SCRUM-35
            return ActionOutcome.Done();
        }
        // a row another record type points to (a lookup) is in use: there are no foreign keys between record tables, so the engine checks (SCRUM-1258: a model's lookups too)
        var registry = services.GetRequiredService<RecordTypeRegistry>();
        var pointing = type.IsModel ? await registry.ModelsAsync(ct) : await registry.AllAsync(ct);
        foreach (var other in pointing)
            foreach (var f in other.Fields.Where(f => f.Type == "lookup" && f.Target == type.Key))
                if (Convert.ToInt32(await RecordDb.ScalarAsync(db, $"SELECT CASE WHEN EXISTS (SELECT 1 FROM {RecordSql.Quoted(other.Key)} WHERE {RecordSql.Column(other, f.Name)} = @p0) THEN 1 ELSE 0 END;", [id], ct), CultureInfo.InvariantCulture) == 1)
                    return ActionOutcome.Refused(Msg("This record is in use and cannot be deleted.", "این رکورد در حال استفاده است و حذف نمی‌شود."));
        try { await RecordDb.ExecuteAsync(db, $"DELETE FROM {RecordSql.Quoted(type.Key)} WHERE {RecordSql.Sys(type, "id")} = @p0;", [id], ct); }
        catch (DbException) { return ActionOutcome.Refused(Msg("This record is in use and cannot be deleted.", "این رکورد در حال استفاده است و حذف نمی‌شود.")); }
        await RecordRollups.RefreshAsync(services, db, type, [current], invocation.UserName, ct);   // SCRUM-35
        return ActionOutcome.Done();
    }
}

public sealed class RecordToggleAction(IServiceScopeFactory scopes) : RecordWriteAction(scopes, "record.toggle")
{
    protected override string? PermissionOf(RecordType t) => t.EditPermission;
    protected override bool NeedsMap => false;

    public override IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = base.ValidateParameters(parameters).ToList();
        if (parameters?["field"] is { } f && !RecordSql.IsName(EntityJson.Str(f))) errors.Add(new("/field", "invalid-name", "Def_Err_Key", "field is a bool field (isActive when omitted)."));
        return errors;
    }

    protected override async Task<ActionOutcome> RunAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        var name = EntityJson.Str(p["field"]) ?? RecordSql.SystemName(type, "isActive");
        if (RecordFields.Of(type, name)?.Type != "bool") return NotSetUp();
        if (type.Field(name) is { } toggled && !toggled.CanWrite(invocation.Roles)) return ActionOutcome.Refused(Msg("You may not do this.", "اجازه‌ی انجام این کار را ندارید."));   // SCRUM-1263
        if (Id(invocation) is not { } id || await RecordFields.RowAsync(db, type, id, ct) is not { } current) return NotFound();
        if (!await RecordRowAccess.CanSeeAsync(db, type, id, invocation.Roles, invocation.UserName, ct)) return NotFound();   // SCRUM-1005
        if (EntityJson.Denied(p["deny"], Shown(current), invocation.Values, invocation.UserName, invocation.Roles) is { } denied) return ActionOutcome.Refused(denied);
        var column = RecordSql.Column(type, name);
        await RecordDb.ExecuteAsync(db, $"UPDATE {RecordSql.Quoted(type.Key)} SET {column} = CASE WHEN {column} = 1 THEN 0 ELSE 1 END, {RecordSql.Sys(type, "updatedAtUtc")} = SYSUTCDATETIME(), {RecordSql.Sys(type, "updatedBy")} = @p0 WHERE {RecordSql.Sys(type, "id")} = @p1;", [invocation.UserName, id], ct);
        await RecordRollups.RefreshAsync(services, db, type, [current], invocation.UserName, ct);   // SCRUM-35: a where on the toggled field changes the total
        return ActionOutcome.Done();
    }
}

/// <summary>The current values of one record for an edit form: the form's action names the record type and maps form fields to record fields (SCRUM-34).</summary>
public sealed class RecordFormLoader(IServiceScopeFactory scopes, IHttpContextAccessor? http = null)
{
    public async Task<IReadOnlyDictionary<string, string?>?> LoadAsync(JsonObject source, string id, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        if (source["map"] is not JsonObject map || !int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var rowId)) return null;
        using var scope = ActionScope.Open(scopes);
        var type = await scope.ServiceProvider.GetRequiredService<RecordTypeRegistry>().GetAsync(EntityJson.Str(source["recordType"]), ct);
        if (type is null || !await RecordAccess.CanReadAsync(scope.ServiceProvider, type, roles, ct)) return null;
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var row = await RecordFields.RowAsync(db, type, rowId, ct);
        if (row is null || !await RecordRowAccess.CanSeeAsync(db, type, rowId, roles, http?.HttpContext?.User.Identity?.Name, ct)) return null;   // SCRUM-1005
        var hidden = type.HiddenFrom(roles);   // SCRUM-1263: a field the user may not read loads empty (the form hides it)
        return map.ToDictionary(m => m.Key, m => hidden.Contains(EntityJson.Str(m.Value) ?? "") ? null : (string?)EntityJson.Show(RecordValues.Shown(row.GetValueOrDefault(EntityJson.Str(m.Value) ?? ""))), StringComparer.Ordinal);
    }
}
