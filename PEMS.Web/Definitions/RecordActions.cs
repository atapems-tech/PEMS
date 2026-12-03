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

public abstract class RecordWriteAction(IServiceScopeFactory scopes, string key) : IActionHandler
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
        var p = invocation.Parameters;
        if (p is null) return NotSetUp();
        using var scope = ActionScope.Open(scopes);
        var type = await scope.ServiceProvider.GetRequiredService<RecordTypeRegistry>().GetAsync(EntityJson.Str(p["recordType"]), ct);
        if (type is null || RecordSchemaApplier.Usage("action", p, new Dictionary<string, RecordType> { [type.Key] = type }).Any()) return NotSetUp();
        // a definition writes fields and isActive only: the id, the record key and the stamps are the engine's
        var targets = ((p["map"] as JsonObject)?.Select(m => EntityJson.Str(m.Value) ?? "") ?? []).Concat((p["defaults"] as JsonObject)?.Select(d => d.Key) ?? []);
        if (targets.Any(t => type.Field(t) is null && t != "isActive")) return NotSetUp();
        if (!await RecordAccess.CanWriteAsync(scope.ServiceProvider, type, PermissionOf(type), invocation.Roles, ct)) return ActionOutcome.Refused(Msg("You may not do this.", "اجازه‌ی انجام این کار را ندارید."));
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        return await RunAsync(scope.ServiceProvider, db, type, p, invocation, ct);
    }

    protected abstract Task<ActionOutcome> RunAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject p, ActionInvocation invocation, CancellationToken ct);

    /// <summary>A converted default, or null when it does not fit (the definition check reports it).</summary>
    protected static object? Fitting(object? value) => value is EntityJson.NotConvertible ? null : value;

    protected static int? Id(ActionInvocation invocation) => int.TryParse(invocation.Values.GetValueOrDefault("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : null;

    /// <summary>Applies the mapped form values to <paramref name="row"/>; the first value that does not fit refuses on its form field.</summary>
    protected static ActionOutcome? Apply(RecordType type, JsonObject p, ActionInvocation invocation, Dictionary<string, object?> row)
    {
        foreach (var (formField, target) in p["map"] as JsonObject ?? [])
        {
            var field = RecordFields.Of(type, EntityJson.Str(target))!;
            var value = RecordValues.Convert(field, invocation.Values.GetValueOrDefault(formField), invocation.UserName);
            if (value is EntityJson.NotConvertible) return ActionOutcome.Refused(formField, Msg("The value is not valid.", "مقدار معتبر نیست."));
            row[field.Name] = value;
        }
        return null;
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
            if (self is { } id) filter.Add($"[Id] <> {filter.Param(id)}");
            var exists = Convert.ToInt32(await RecordDb.ScalarAsync(db, $"SELECT CASE WHEN EXISTS (SELECT 1 FROM {RecordSql.Quoted(type.Key)}{filter.Sql}) THEN 1 ELSE 0 END;", parameters, ct), CultureInfo.InvariantCulture) == 1;
            if (!exists) continue;
            var message = rule?["message"]?.Deserialize<TranslatableText>(PemsJson.Options) ?? Msg("This already exists.", "این مورد از قبل وجود دارد.");
            var formField = map.FirstOrDefault(m => fields.Contains(EntityJson.Str(m.Value) ?? "")).Key;
            return formField is null ? ActionOutcome.Refused(message) : ActionOutcome.Refused(formField, message);
        }
        return null;
    }

    /// <summary>SCRUM-35: works out the computed fields into <paramref name="row"/>; a refusal when one does not fit its field (a definition error, reported on the form).</summary>
    protected static ActionOutcome? Compute(RecordType type, Dictionary<string, object?> row, string? userName)
        => RecordComputed.Apply(type, row, userName, DateTime.Today) is { } field
            ? ActionOutcome.Refused(Msg($"The computed value '{field}' could not be worked out.", $"مقدار محاسبه‌ای «{field}» به دست نیامد."))
            : null;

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
        foreach (var f in type.Fields.Where(f => f.Default is not null))
            if (row.GetValueOrDefault(f.Name) is null or "") row[f.Name] = Fitting(RecordValues.Default(f, f.Default, invocation.UserName));
        if (Compute(type, row, invocation.UserName) is { } uncomputable) return uncomputable;
        if (CheckRequired(type, p, row, onlyMapped: false) is { } missing) return missing;
        if (EntityJson.Denied(p["deny"], (IReadOnlyDictionary<string, object?>?)null, invocation.Values, invocation.UserName, invocation.Roles) is { } denied) return ActionOutcome.Refused(denied);
        if (await CheckUniqueAsync(db, type, p, row, null, invocation.UserName, ct) is { } duplicate) return duplicate;

        // SCRUM-35: a numbered field left empty gets the next number of its pattern inside the insert (one statement, update lock)
        var numbered = type.Fields.FirstOrDefault(f => f.Numbering is not null && row.GetValueOrDefault(f.Name) is null or "");
        var writable = row.Where(r => r.Key != "id" && r.Key != numbered?.Name).ToList();
        var parameters = new List<object?> { invocation.UserName };
        var columns = new List<string> { "[CreatedBy]" };
        var values = new List<string> { "@p0" };
        foreach (var (name, value) in writable)
        {
            parameters.Add(value);
            columns.Add(RecordSql.Column(type, name));
            values.Add("@p" + (parameters.Count - 1).ToString(CultureInfo.InvariantCulture));
        }
        var output = "INSERTED.[Id]";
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
        var returned = Shown(row).ToDictionary(r => r.Key, r => (string?)EntityJson.Show(r.Value), StringComparer.Ordinal);
        var redirect = EntityJson.Str(p["redirect"]);
        if (redirect is not null)
            foreach (var (name, value) in returned) redirect = redirect.Replace("{" + name + "}", Uri.EscapeDataString(value ?? ""), StringComparison.Ordinal);
        return ActionOutcome.Done(null, redirect, returned);
    }
}

public sealed class RecordUpdateAction(IServiceScopeFactory scopes) : RecordWriteAction(scopes, "record.update")
{
    protected override string? PermissionOf(RecordType t) => t.EditPermission;

    protected override async Task<ActionOutcome> RunAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        if (Id(invocation) is not { } id || await RecordFields.RowAsync(db, type, id, ct) is not { } current) return NotFound();
        if (EntityJson.Denied(p["deny"], Shown(current), invocation.Values, invocation.UserName, invocation.Roles) is { } denied) return ActionOutcome.Refused(denied);
        var changes = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (Apply(type, p, invocation, changes) is { } invalid) return invalid;
        if (CheckRequired(type, p, changes, onlyMapped: true) is { } missing) return missing;
        var merged = new Dictionary<string, object?>(current, StringComparer.Ordinal);
        foreach (var (k, v) in changes) merged[k] = v;
        // SCRUM-35: the computed fields follow the changed values
        if (Compute(type, merged, invocation.UserName) is { } uncomputable) return uncomputable;
        foreach (var f in type.Fields.Where(f => f.Compute is not null)) changes[f.Name] = merged[f.Name];
        if (await CheckUniqueAsync(db, type, p, merged, id, invocation.UserName, ct) is { } duplicate) return duplicate;
        var parameters = new List<object?> { invocation.UserName, id };
        var sets = new List<string> { "[UpdatedAtUtc] = SYSUTCDATETIME()", "[UpdatedBy] = @p0" };
        foreach (var (name, value) in changes.Where(c => c.Key != "id"))
        {
            parameters.Add(value);
            sets.Add($"{RecordSql.Column(type, name)} = @p{(parameters.Count - 1).ToString(CultureInfo.InvariantCulture)}");
        }
        var count = await RecordDb.ExecuteAsync(db, $"UPDATE {RecordSql.Quoted(type.Key)} SET {string.Join(", ", sets)} WHERE [Id] = @p1;", parameters, ct);
        return count == 0 ? NotFound() : ActionOutcome.Done(null, null, new Dictionary<string, string?> { ["id"] = id.ToString(CultureInfo.InvariantCulture) });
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
        if (EntityJson.Denied(p["deny"], Shown(current), invocation.Values, invocation.UserName, invocation.Roles) is { } denied) return ActionOutcome.Refused(denied);
        if (p["deactivate"] is JsonValue dv && dv.TryGetValue<bool>(out var deactivate) && deactivate)
        {
            await RecordDb.ExecuteAsync(db, $"UPDATE {RecordSql.Quoted(type.Key)} SET [IsActive] = 0, [UpdatedAtUtc] = SYSUTCDATETIME(), [UpdatedBy] = @p0 WHERE [Id] = @p1;", [invocation.UserName, id], ct);
            return ActionOutcome.Done();
        }
        // a row another record type points to (a lookup) is in use: there are no foreign keys between record tables, so the engine checks
        foreach (var other in await services.GetRequiredService<RecordTypeRegistry>().AllAsync(ct))
            foreach (var f in other.Fields.Where(f => f.Type == "lookup" && f.Target == type.Key))
                if (Convert.ToInt32(await RecordDb.ScalarAsync(db, $"SELECT CASE WHEN EXISTS (SELECT 1 FROM {RecordSql.Quoted(other.Key)} WHERE [{f.Name}] = @p0) THEN 1 ELSE 0 END;", [id], ct), CultureInfo.InvariantCulture) == 1)
                    return ActionOutcome.Refused(Msg("This record is in use and cannot be deleted.", "این رکورد در حال استفاده است و حذف نمی‌شود."));
        try { await RecordDb.ExecuteAsync(db, $"DELETE FROM {RecordSql.Quoted(type.Key)} WHERE [Id] = @p0;", [id], ct); }
        catch (DbException) { return ActionOutcome.Refused(Msg("This record is in use and cannot be deleted.", "این رکورد در حال استفاده است و حذف نمی‌شود.")); }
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
        if (parameters?["field"] is { } f && !RecordSql.FieldName.IsMatch(EntityJson.Str(f) ?? "")) errors.Add(new("/field", "invalid-name", "Def_Err_Key", "field is a bool field (isActive when omitted)."));
        return errors;
    }

    protected override async Task<ActionOutcome> RunAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        var name = EntityJson.Str(p["field"]) ?? "isActive";
        if (RecordFields.Of(type, name)?.Type != "bool") return NotSetUp();
        if (Id(invocation) is not { } id || await RecordFields.RowAsync(db, type, id, ct) is not { } current) return NotFound();
        if (EntityJson.Denied(p["deny"], Shown(current), invocation.Values, invocation.UserName, invocation.Roles) is { } denied) return ActionOutcome.Refused(denied);
        var column = RecordSql.Column(type, name);
        await RecordDb.ExecuteAsync(db, $"UPDATE {RecordSql.Quoted(type.Key)} SET {column} = CASE WHEN {column} = 1 THEN 0 ELSE 1 END, [UpdatedAtUtc] = SYSUTCDATETIME(), [UpdatedBy] = @p0 WHERE [Id] = @p1;", [invocation.UserName, id], ct);
        return ActionOutcome.Done();
    }
}

/// <summary>The current values of one record for an edit form: the form's action names the record type and maps form fields to record fields (SCRUM-34).</summary>
public sealed class RecordFormLoader(IServiceScopeFactory scopes)
{
    public async Task<IReadOnlyDictionary<string, string?>?> LoadAsync(JsonObject source, string id, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        if (source["map"] is not JsonObject map || !int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var rowId)) return null;
        using var scope = ActionScope.Open(scopes);
        var type = await scope.ServiceProvider.GetRequiredService<RecordTypeRegistry>().GetAsync(EntityJson.Str(source["recordType"]), ct);
        if (type is null || !await RecordAccess.CanReadAsync(scope.ServiceProvider, type, roles, ct)) return null;
        var row = await RecordFields.RowAsync(scope.ServiceProvider.GetRequiredService<PEMSDbContext>(), type, rowId, ct);
        if (row is null) return null;
        return map.ToDictionary(m => m.Key, m => (string?)EntityJson.Show(RecordValues.Shown(row.GetValueOrDefault(EntityJson.Str(m.Value) ?? ""))), StringComparer.Ordinal);
    }
}
