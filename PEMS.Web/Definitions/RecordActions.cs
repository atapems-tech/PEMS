using System.Data.Common;
using System.Globalization;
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

    /// <summary>SCRUM-1302 (A13 rest): whether the verb stores the posted files of a model's file fields before its run, and whether it changes a row (an edit keeps a file it gets none for).</summary>
    protected virtual bool StoresFiles => false;
    protected virtual bool Changes => false;
    /// <summary>SCRUM-1350: whether the verb works on one stored row, so its step may name the <c>permission</c> the row is found under (a change, a switch and a delete).</summary>
    protected virtual bool FindsRow => Changes;

    protected static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));
    protected static ActionOutcome NotSetUp() => ActionOutcome.Refused(Msg("The action is not set up.", "کنش درست تنظیم نشده است."));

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
                if (unique[i] is not JsonObject rule || EntityJson.Names(rule["fields"]).Count == 0) { errors.Add(new($"/unique/{i}", "wrong-type", "Def_Err_Type", "A unique rule is { fields, message, ignoreEmpty, where, separator, against }.")); continue; }
                RecordFields.CheckNames(EntityJson.Names(rule["fields"]), $"/unique/{i}/fields", errors);
                if (rule["where"] is { } w && w is not JsonObject) errors.Add(new($"/unique/{i}/where", "wrong-type", "Def_Err_Type", "where is an object: field to value."));
                if (rule["message"] is { } msg) RefusalTexts.Check(msg, $"/unique/{i}/message", ["values"], errors);
                RecordListUnique.Check(rule, $"/unique/{i}", errors);   // SCRUM-1398
                if (rule["symmetric"] is { } sym && (!(sym is JsonValue sv && sv.TryGetValue<bool>(out _)) || EntityJson.Names(rule["fields"]).Count != 2))   // SCRUM-1250 (wave 2, P22)
                    errors.Add(new($"/unique/{i}/symmetric", "wrong-fields", "Def_Err_Type", "symmetric is true or false, on a rule of exactly two fields: (A, B) is the same pair as (B, A)."));
            }
        }
        if (FindsRow) RecordAccess.CheckPermission(parameters[RecordAccess.Permission], "/permission", errors);   // SCRUM-1364
        RecordEffects.Check(parameters, errors);   // SCRUM-1250 (wave 2, P21): "after"
        errors.AddRange(EntityJson.CheckDeny(parameters["deny"]));
        RecordRules.CheckSetParameter(parameters, errors);   // SCRUM-1350: "rules" names a rule set of the model
        RecordChanges.Check(parameters, errors);   // SCRUM-1350: "changes", the changed fields as a text for a later step
        RecordGates.CheckParameter(parameters, errors);   // SCRUM-1250 (wave 2, P19): "gate" names a row gate of the model
        RecordTakes.Check(parameters, errors);   // SCRUM-1250 (wave 2f): "takes", a posted value only a holder of a permission may send
        RecordResolve.Check(parameters, errors);   // SCRUM-1250 (wave 2): "resolve", a typed text to the id of the entity row it names
        RecordAuditNote.Check(parameters, errors);   // SCRUM-1250 (wave 2): "note", the audit row of a deactivation
        return errors;
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var (type, gate) = await GateAsync(scope.ServiceProvider, invocation, ct);
        if (gate.Refusal is { } refused) return refused;
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        if (StoresFiles)   // SCRUM-1302 (A13 rest): a model's file fields take the keys of their stored files
        {
            var (uploadRefusal, withFiles) = await RecordFormInputs.StoreFilesAsync(scope.ServiceProvider, type!, invocation, Changes, ct);
            if (uploadRefusal is not null) return uploadRefusal;
            invocation = withFiles;
        }
        return await RunAsync(scope.ServiceProvider, db, type!, invocation.Parameters!, invocation, ct);
    }

    /// <summary>SCRUM-1283: the gate of the run (<see cref="IAccessGate{TRequest}"/>): the same decision <see cref="ExecuteAsync"/> takes before it writes.</summary>
    public async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var (type, gate) = await GateAsync(scope.ServiceProvider, invocation, ct);
        if (gate.Denied) return false;
        // SCRUM-1250 (wave 2 audit): the named row gate is part of the decision, so a control the run would refuse is not shown (what no row can pass is hidden; a row condition is the run's)
        return type is null || EntityJson.Str(invocation.Parameters?["gate"]) is not { } named || RecordGates.Possible(type, named);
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
        if (ModelAdoptions.LacksActive(type) && targets.Contains(RecordSql.SystemName(type, "isActive"), StringComparer.Ordinal)) return (null, GateResult.Stop(NotSetUp()));   // SCRUM-1250 (P2): the table has no active column
        if (ModelSystemTables.Refuse(type) is { } kept) return (null, GateResult.Deny(kept));   // SCRUM-1302 (SCRUM-1292): users only read a system model
        if (!await RecordAccess.CanWriteAsync(services, type, PermissionOf(type), invocation.Roles, ct)) return (null, GateResult.Deny(ActionOutcome.Refused(Msg("You may not do this.", "اجازه‌ی انجام این کار را ندارید."))));
        // SCRUM-1310: the row grant of the user, for the row checks of the run; SCRUM-1364: or, for a change of a row, the permission the step names (the write right and the gate still decide)
        if (await RecordAccess.RowsForAsync(services, type, FindsRow ? EntityJson.Str(p[RecordAccess.Permission]) : null, invocation.Roles, ct) is not { } seen)
            return (null, GateResult.Deny(ActionOutcome.Refused(Msg("You may not do this.", "اجازه‌ی انجام این کار را ندارید."))));
        type = seen with { Admitted = true };   // SCRUM-1398
        return (type, await GateMoreAsync(services, type, p, invocation, ct));
    }

    /// <summary>SCRUM-1283: a verb's own checks before its run, no row read (the template list of createFrom); <see cref="GateResult.Pass"/> by default.</summary>
    protected virtual Task<GateResult> GateMoreAsync(IServiceProvider services, RecordType type, JsonObject p, ActionInvocation invocation, CancellationToken ct) => Task.FromResult(GateResult.Pass);

    protected abstract Task<ActionOutcome> RunAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject p, ActionInvocation invocation, CancellationToken ct);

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
            value = RecordValues.OrDefault(field, value, invocation.UserName);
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

    /// <summary>A row as the deny rules and the returned values see it: dates as ISO text, numbers as numbers.</summary>
    protected static IReadOnlyDictionary<string, object?> Shown(Dictionary<string, object?> row) => row.ToDictionary(r => r.Key, r => RecordValues.Shown(r.Value), StringComparer.Ordinal);
}

public sealed class RecordCreateAction(IServiceScopeFactory scopes) : RecordWriteAction(scopes, "record.create")
{
    protected override string? PermissionOf(RecordType t) => t.CreatePermission;
    protected override bool StoresFiles => true;

    public override IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = base.ValidateParameters(parameters).ToList();
        if (parameters?["redirect"] is { } r && (EntityJson.Str(r) is not { } s || !s.StartsWith('/') || s.StartsWith("//"))) errors.Add(new("/redirect", "invalid-redirect", "Def_Err_Redirect", "redirect is a path of this site."));
        RecordSeeds.Check(parameters, errors);   // SCRUM-1250 (wave 2, P13): seed, seedPairs
        RecordLines.Check(parameters, errors);   // SCRUM-1250 (ERP round 1): lines (child rows typed as lines of text)
        return errors;
    }

    protected override async Task<ActionOutcome> RunAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        var row = new Dictionary<string, object?>(StringComparer.Ordinal);
        invocation = await RecordTakes.ApplyAsync(services, p, invocation);   // SCRUM-1250 (wave 2f): the values this user may not send are left out
        var (unresolved, resolvedInvocation) = await RecordResolve.ApplyAsync(services, db, type, p, invocation, null, ct);   // SCRUM-1250 (wave 2)
        if (unresolved is not null) return unresolved;
        invocation = resolvedInvocation;
        if (Apply(type, p, invocation, row) is { } invalid) return invalid;
        if (await RecordGates.RefusalAsync(services, db, type, p, row, invocation, ct) is { } gated) return gated;   // SCRUM-1250 (wave 2, P19): the create gate over the posted values
        if (await RecordFormInputs.CheckOwnersAsync(services, db, type, p, row, null, invocation.Roles, invocation.UserName, ct) is { } foreignOwner) return foreignOwner;   // SCRUM-1302: a preset owner the user may edit
        // SCRUM-1302 (E1-A5): the steps of the write in RecordWrites; deny is the gate, after required and before the rules, where it ran here
        var denyUser = await FlowUser.ForDenyAsync(services, db, p["deny"], invocation.UserName, invocation.Roles, ct);   // SCRUM-1080: user.employee, user.discipline and hasPermission in a create's deny
        Task<ActionOutcome?> Create() => RecordWrites.CreateAsync(services, db, type, row, invocation.UserName, invocation.Roles,
                () => EntityJson.Denied(p["deny"], (IReadOnlyDictionary<string, object?>?)null, invocation.Values, denyUser) is { } denied
                    ? ActionOutcome.Refused(RefusalTexts.Fill(denied, RefusalTexts.DenyRoots(null, invocation.Values, denyUser), "values", type: type)) : null,
                ct, p);
        // SCRUM-1250 (wave 2, P13, P21): the seeded rows and the effects after the record, in its transaction (the steps' one, else its own); without them the create runs as before
        var more = RecordSeeds.Has(p) || RecordEffects.Has(p) || RecordLines.Has(p);   // SCRUM-1250 (ERP round 1): lines
        if (await (more
                ? RecordTransaction.RunAsync(db, async () => await Create() ?? await RecordSeeds.WriteAsync(services, db, type, p, row, invocation, ct) ?? await RecordLines.WriteAsync(services, db, type, p, row, invocation, ct)
                    ?? await RecordEffects.AfterAsync(services, db, type, p, RecordLookups.Id(row.GetValueOrDefault("id")) ?? 0, null, row, invocation, ct), done => done is null, ct)
                : Create()) is { } refused) return refused;
        var returned = Shown(row).ToDictionary(r => r.Key, r => (string?)EntityJson.Show(r.Value), StringComparer.Ordinal);
        if (await RecordChanges.AgainstAsync(db, type, p, row, invocation, ct) is { } compared) returned[RecordChanges.Parameter] = compared;   // SCRUM-1350
        var redirect = EntityJson.Str(p["redirect"]);
        if (redirect is not null)
            foreach (var (name, value) in returned) redirect = redirect.Replace("{" + name + "}", Uri.EscapeDataString(value ?? ""), StringComparison.Ordinal);
        return ActionOutcome.Done(null, redirect, returned);
    }
}

/// <summary>
/// SCRUM-1004 (ADR-0017): <c>record.createFrom</c> creates one child record for each row of a template record type (a list shipped as <c>reference-data</c> or kept by the customer), usually as the
/// step after the parent's record.create: <c>{ "as": "items", "handler": "record.createFrom", "parameters": { "recordType": "audit-item", "source": { "recordType": "audit-template-item",
/// "where": { "isActive": true }, "match": { "category": "category" }, "order": "sortOrder" }, "map": { "title": "title", "weight": "weight" }, "parent": "auditId", "defaults": { "status": "open" } },
/// "values": { "parentId": "step:audit.id" } }</c>. <c>map</c> is source field to child field; <c>match</c> is source field to a value of the step (a posted value or an earlier step's result), so the
/// template rows can follow the parent's choice; <c>parent</c> is the child's lookup field set to the value <c>parentId</c> (else <c>id</c>). The rows are copied once: after that they are the record's own.
/// The user needs the read permission of the source and the create permission of the child; each row gets the defaults, computed fields, required and unique checks and numbering of record.create; all rows
/// are written in one transaction (the steps' one, else its own) and more than <c>limit</c> rows (500 when left out, at most 5000) refuse the whole step. Returns <c>count</c>.
/// </summary>
public sealed class RecordCreateFromAction(IServiceScopeFactory scopes) : RecordWriteAction(scopes, "record.createFrom")
{
    public const int MaxRows = 500;
    /// <summary>SCRUM-1350: the most rows a definition may ask for with <c>limit</c>; without it the step copies at most <see cref="MaxRows"/>.</summary>
    public const int MostRows = 5000;
    protected override string? PermissionOf(RecordType t) => t.CreatePermission;

    public override IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = base.ValidateParameters(parameters).ToList();
        if (parameters is null) return errors;
        if (parameters["source"] is not JsonObject source) { errors.Add(new("/source", "required", "Def_Err_Required", "source is { recordType, where, match, order }: the template rows.")); return errors; }
        if (!RecordSql.IsTypeKey(EntityJson.Str(source["recordType"]))) errors.Add(new("/source/recordType", "required", "Def_Err_Required", "source.recordType is the key of the template record type or the address of a template model (module.model)."));   // SCRUM-1260
        if (source["where"] is { } w && (w is not JsonObject || !RecordFilter.IsWhere(w))) errors.Add(new("/source/where", "wrong-type", "Def_Err_Type", RecordFilter.WhereShape));
        RecordCreateFromValues.Check(parameters, errors);   // SCRUM-1350: values, empty, source.lookups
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
        RecordAccess.CheckPermission(source[RecordAccess.Permission], "/source/permission", errors);   // SCRUM-1364: the source rows are read under this permission
        foreach (var extra in source.Select(x => x.Key).Where(k => k is not ("recordType" or "where" or "match" or "order" or RecordCreateFromValues.Lookups or RecordAccess.Permission)))
            errors.Add(new($"/source/{extra}", "unknown-property", "Def_Err_UnknownProperty", $"'{extra}' is not a property of source."));
        if (parameters["map"] is JsonObject map) RecordFields.CheckNames(map.Select(x => x.Key), "/map", errors);
        if (parameters["parent"] is { } parent && !RecordSql.IsName(EntityJson.Str(parent))) errors.Add(new("/parent", "invalid-name", "Def_Err_Key", "parent is the child's lookup field to the parent record."));
        if (parameters["limit"] is { } l && !(l is JsonValue lv && lv.TryGetValue<int>(out var limit) && limit is >= 1 and <= MostRows)) errors.Add(new("/limit", "out-of-range", "Def_Err_Range", $"limit is a whole number from 1 to {MostRows}."));
        return errors;
    }

    /// <summary>The most rows the step copies: <c>limit</c>, else <see cref="MaxRows"/>.</summary>
    public static int Limit(JsonObject p) => p["limit"] is JsonValue v && v.TryGetValue<int>(out var l) && l is >= 1 and <= MostRows ? l : MaxRows;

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
        if (await RecordAccess.ReaderAsync(services, sourceType, EntityJson.Str(source[RecordAccess.Permission]), invocation.Roles, ct) is null) return GateResult.Deny(ActionOutcome.Refused(Msg("You may not read the template list.", "اجازه‌ی خواندن فهرست الگو را ندارید.")));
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
        // SCRUM-1364: bound to the reader (a rule for a permission lets no row of an unbound type through), or under the permission the source names
        if (await RecordAccess.RowsForAsync(services, sourceType, EntityJson.Str(source[RecordAccess.Permission]), invocation.Roles, ct) is not { } readable) return NotSetUp();
        sourceType = readable;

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
        // SCRUM-1350: the where is prepared, so it may hold a value of the step (param:name), exists / notExists and paths
        filter.Fixed(await RecordWhere.PrepareAsync(services, filter, sourceType, source["where"] as JsonObject, key => invocation.Values.GetValueOrDefault(key), ct), invocation.UserName);
        foreach (var (name, valueName) in source["match"] as JsonObject ?? [])
        {
            var value = RecordValues.Convert(RecordFields.Of(sourceType, name)!, invocation.Values.GetValueOrDefault(EntityJson.Str(valueName) ?? ""), invocation.UserName);
            if (value is EntityJson.NotConvertible) return ActionOutcome.Refused(Msg("The value that selects the template rows is not valid.", "مقداری که ردیف‌های الگو را انتخاب می‌کند معتبر نیست."));
            filter.Add(value is null ? RecordSql.Column(sourceType, name) + " IS NULL" : RecordSql.Column(sourceType, name) + " = " + filter.Param(value));
        }
        // SCRUM-1350: a step that works its rows out reads every field of the source (its expressions name them), else only the mapped ones
        var names = RecordCreateFromValues.Has(p) ? sourceType.Fields.Select(f => f.Name).Prepend("id").ToList() : map.Select(m => m.Key).Distinct(StringComparer.Ordinal).ToList();
        var limit = Limit(p);
        var order = EntityJson.Str(source["order"]) is { } o ? RecordSql.Column(sourceType, o) + ", " + RecordSql.Sys(sourceType, "id") : RecordSql.Sys(sourceType, "id");
        var sql = $"SELECT TOP ({(limit + 1).ToString(CultureInfo.InvariantCulture)}) {string.Join(", ", names.Select(n => n == "id" ? RecordSql.Sys(sourceType, "id") : RecordSql.Column(sourceType, n)))} FROM {RecordSql.Quoted(sourceType.Key)}{filter.Sql} ORDER BY {order};";
        var rows = await RecordDb.RowsAsync(db, sql, parameters, names, ct);
        if (rows.Count > limit) return ActionOutcome.Refused(Msg($"The template has more than {limit} rows.", $"الگو بیش از {limit} ردیف دارد."));
        if (rows.Count == 0 && RecordCreateFromValues.EmptyText(p) is { } empty) return ActionOutcome.Refused(empty);
        if (source[RecordCreateFromValues.Lookups] is JsonArray sourceLookups)
            await RecordLookups.ApplyAsync(services, db, sourceType, rows, sourceLookups.ToJsonString(), invocation.Roles, invocation.UserName, invocation.Culture, ct);

        return await RecordTransaction.RunAsync(db, async () =>
        {
            var written = new List<IReadOnlyDictionary<string, object?>>();
            var flow = await ModelFlows.ForAsync(services, type, ct);   // SCRUM-1264: a model with a workflow starts each row in its initial status
            foreach (var source1 in rows)
            {
                var row = new Dictionary<string, object?>(StringComparer.Ordinal);
                if (MapRow(type, map, source1, invocation.UserName, row) is { } bad)
                    return ActionOutcome.Refused(Msg($"The template value '{bad}' does not fit the record.", $"مقدار «{bad}» الگو با رکورد جور نیست."));
                if (RecordCreateFromValues.Work(type, p, source1, invocation.Values, invocation.UserName, row, DateTime.Now) is { } unworked)
                    return ActionOutcome.Refused(Msg($"The value of '{unworked}' could not be worked out for the record.", $"مقدار «{unworked}» برای رکورد قابل محاسبه نبود."));
                if (EntityJson.Str(p["parent"]) is { } parent) row[parent] = parentId;
                // SCRUM-1302 (E1-A5): the steps of record.create for each row (no gate: createFrom has no deny); the rollups once for all the rows below
                if (await RecordWrites.CreateRowAsync(services, db, type, row, invocation.UserName, invocation.Roles, null, flow, p, rollups: false, ct) is { } refused) return refused;
                written.Add(row);
            }
            await RecordWrites.RollupsAsync(services, db, type, written, invocation.UserName, ct);   // SCRUM-35: once for all the rows, inside the transaction
            return ActionOutcome.Done(null, null, new Dictionary<string, string?> { ["count"] = rows.Count.ToString(CultureInfo.InvariantCulture) });
        }, ct);
    }
}

public sealed class RecordUpdateAction(IServiceScopeFactory scopes) : RecordWriteAction(scopes, "record.update")
{
    protected override string? PermissionOf(RecordType t) => t.EditPermission;
    protected override bool StoresFiles => true;
    protected override bool Changes => true;

    protected override async Task<ActionOutcome> RunAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        if (RecordWrites.ReadOnly(type) is { } readOnly) return readOnly;   // SCRUM-1302 (A7): a read-only adoption
        if (Id(invocation) is not { } id || await RecordFields.RowAsync(db, type, id, ct) is not { } current) return type.NotFound();
        if (!await RecordRowAccess.CanSeeAsync(db, type, id, invocation.Roles, invocation.UserName, ct)) return type.NotFound();   // SCRUM-1005
        if (await RecordGates.RefusalAsync(services, db, type, p, id, invocation, ct) is { } gated) return gated;   // SCRUM-1250 (wave 2, P19): found first, then the named gate
        // SCRUM-1250 (E5): a rule may read user.employee and user.discipline (FlowUser reads them only when a rule names them)
        if (await RefusalTexts.DeniedAsync(services, db, type, p["deny"], current, invocation, ct) is { } denied) return ActionOutcome.Refused(denied);
        var changes = new Dictionary<string, object?>(StringComparer.Ordinal);
        invocation = await RecordTakes.ApplyAsync(services, p, invocation);   // SCRUM-1250 (wave 2f)
        var (unresolved, resolvedInvocation) = await RecordResolve.ApplyAsync(services, db, type, p, invocation, current, ct);   // SCRUM-1250 (wave 2): after deny, before the values are read
        if (unresolved is not null) return unresolved;
        invocation = resolvedInvocation;
        if (Apply(type, p, invocation, changes, current) is { } invalid) return invalid;
        if (await RecordFormInputs.CheckOwnersAsync(services, db, type, p, changes, current, invocation.Roles, invocation.UserName, ct) is { } foreignOwner) return foreignOwner;   // SCRUM-1302: a changed owner the user may edit
        // SCRUM-1302 (E1-A5): the steps of the write in RecordWrites (the status guard, required for the changed fields, compute, rules, unique, the update, rollups)
        var expected = EntityJson.Str(p["version"]) is { Length: > 0 } versionName && !string.IsNullOrWhiteSpace(invocation.Values.GetValueOrDefault(versionName)) ? invocation.Values.GetValueOrDefault(versionName) : null;   // SCRUM-1250 (Tasks): "version": the posted name of the row version the page was built on
        if (await RecordWrites.UpdateAsync(services, db, type, id, current, changes, invocation.UserName, ct, p, expected) is { } refused) return refused;
        // SCRUM-1250 (wave 2, P14): the saved row reaches the next steps (step:{as}.field): the stored values with the changes, without the fields the user may not read
        var saved = new Dictionary<string, object?>(current, StringComparer.Ordinal);
        foreach (var (name, value) in changes) saved[name] = value;
        var hidden = type.HiddenFrom(invocation.Roles);
        var returned = Shown(saved).Where(r => !hidden.Contains(r.Key)).ToDictionary(r => r.Key, r => (string?)EntityJson.Show(r.Value), StringComparer.Ordinal);
        returned["id"] = id.ToString(CultureInfo.InvariantCulture);
        if (RecordChanges.Has(p)) returned[RecordChanges.Parameter] = RecordChanges.Text(p, current, saved, hidden);   // SCRUM-1350
        if (await RecordEffects.AfterAsync(services, db, type, p, id, current, saved, invocation, ct) is { } afterRefused) return afterRefused;   // SCRUM-1250 (wave 2, P21)
        return ActionOutcome.Done(null, null, returned);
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
        RecordUpserts.Check(parameters, errors);   // SCRUM-1250 (wave 2, P13): key, onExisting, remove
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

    private readonly RecordDeleteAction _delete = new(scopes);
    private readonly IServiceScopeFactory _scopes = scopes;

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var update = int.TryParse(invocation.Values.GetValueOrDefault("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0;
        // SCRUM-1250 (wave 2, P13): with "key" and no posted id, the row whose key fields hold the posted values is the row of the save
        if (!update && RecordUpserts.Has(invocation.Parameters))
        {
            using var scope = ActionScope.Open(_scopes);
            var (decided, found) = await RecordUpserts.FindAsync(scope.ServiceProvider, invocation, ct);
            if (decided is not null) return decided;
            if (RecordUpserts.Removes(invocation))
                return found is null ? ActionOutcome.Done() : await _delete.ExecuteAsync(RecordUpserts.ForDelete(invocation, found.Value), ct);
            if (found is { } existing)
            {
                var mode = EntityJson.Str(invocation.Parameters!["onExisting"]) ?? "update";
                if (mode == "keep") return ActionOutcome.Done(null, null, new Dictionary<string, string?> { ["id"] = existing.ToString(CultureInfo.InvariantCulture) });
                if (mode == "refuse") return ActionOutcome.Refused(RecordUpserts.ExistsMessage(invocation.Parameters));
                invocation = invocation with { Values = new Dictionary<string, string?>(invocation.Values, StringComparer.Ordinal) { ["id"] = existing.ToString(CultureInfo.InvariantCulture) } };
                update = true;
            }
        }
        // SCRUM-1250 (ERP round 1): without an id and without "key", a save on a singleton model is the save of its one active row (none yet: a create).
        // Not where the action turns the create off ("create": false): that save needs the id it is posted, and is refused below before anything is read.
        else if (!update && !(invocation.Parameters?["create"] is JsonValue off && off.TryGetValue<bool>(out var creates) && !creates) && EntityJson.Str(invocation.Parameters?["recordType"]) is { } singleton)
        {
            using var scope = ActionScope.Open(_scopes);
            if (await ModelSingletons.NewestAsync(scope.ServiceProvider, singleton, ct) is (true, { } row))
            {
                invocation = invocation with { Values = new Dictionary<string, string?>(invocation.Values, StringComparer.Ordinal) { ["id"] = row.ToString(CultureInfo.InvariantCulture) } };
                update = true;
            }
        }
        return await SaveAsync(invocation, update, ct);
    }

    private Task<ActionOutcome> SaveAsync(ActionInvocation invocation, bool update, CancellationToken ct)
    {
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
            if (update) { effective.Remove("seed"); effective.Remove("seedPairs"); }   // SCRUM-1250 (wave 2, P13): rows are seeded by the create only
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
    protected override bool FindsRow => true;   // SCRUM-1350: "permission", as record.update has it

    public override IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = base.ValidateParameters(parameters).ToList();
        if (parameters?["deactivate"] is { } d && !(d is JsonValue v && v.TryGetValue<bool>(out _))) errors.Add(new("/deactivate", "wrong-type", "Def_Err_Type", "deactivate is true or false."));
        RecordCascade.Check(parameters, errors);   // SCRUM-1250 (wave 2, P12)
        return errors;
    }

    protected override async Task<ActionOutcome> RunAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        if (RecordWrites.ReadOnly(type) is { } readOnly) return readOnly;   // SCRUM-1302 (A7): a read-only adoption
        // SCRUM-1250 (wave 2, P12): with missing: "ok", an id that does not exist (or is no id) answers success, as a delete that found nothing to do
        if (Id(invocation) is not { } id || await RecordFields.RowAsync(db, type, id, ct) is not { } current) return RecordCascade.MissingOk(p) ? ActionOutcome.Done() : type.NotFound();
        if (!await RecordRowAccess.CanSeeAsync(db, type, id, invocation.Roles, invocation.UserName, ct)) return type.NotFound();   // SCRUM-1005
        if (await RecordGates.RefusalAsync(services, db, type, p, id, invocation, ct) is { } gated) return gated;   // SCRUM-1250 (wave 2, P19)
        if (await RefusalTexts.DeniedAsync(services, db, type, p["deny"], current, invocation, ct) is { } denied) return ActionOutcome.Refused(denied);
        // SCRUM-1080: the rules "on": "delete" (a count of the rows that still use the record, a state in which it stays)
        if (RecordWrites.Refusal(null, await RecordRules.CheckAsync(services, db, type, current, id, invocation.UserName, ct, current, deleting: true)) is { } kept) return kept;
        if (p["deactivate"] is JsonValue dv && dv.TryGetValue<bool>(out var deactivate) && deactivate)
        {
            if (ModelAdoptions.LacksActive(type)) return ActionOutcome.Refused(ModelAdoptions.NoActive);   // SCRUM-1250 (P2)
            await RecordAudit.UpdateAsync(db, type, $"{RecordSql.Sys(type, "isActive")} = 0{ModelAdoptions.Stamp(type, "@p0")}", $"{RecordSql.Sys(type, "id")} = @p1", [PEMS.Application.Common.ActorName.Resolve(invocation.UserName), id],   // SCRUM-1323 (G-WA)
                new Dictionary<string, object?>(StringComparer.Ordinal) { [RecordSql.SystemName(type, "isActive")] = false }, invocation.UserName, ct);
            await RecordAuditNote.WriteAsync(db, type, p, id, invocation, ct);   // SCRUM-1250 (wave 2): why, as one more audit row
            await RecordRollups.RefreshAsync(services, db, type, [current], invocation.UserName, ct);   // SCRUM-35
            return ActionOutcome.Done();
        }
        // a row another record type points to (a lookup) is in use: there are no foreign keys between record tables, so the engine checks (SCRUM-1258: a model's lookups too)
        var inUse = InUse();
        var cascade = RecordCascade.Of(p);   // SCRUM-1250 (wave 2, P12): the lookups the cascade empties itself are not "in use"
        if (cascade.Count == 0) return await RemoveAsync(services, db, type, id, current, invocation.UserName, ct) ?? ActionOutcome.Done();
        if (await RecordCascade.InUseAsync(services, db, type, id, RecordCascade.Covered(cascade), ct)) return inUse;
        // SCRUM-1250 (wave 2, P12): the parts and the row in one transaction (the steps' one, else its own); a part that fails rolls everything back
        try
        {
            return await RecordTransaction.RunAsync(db, async () =>
            {
                if (!await RecordCascade.BeforeAsync(services, db, type, id, cascade, invocation.UserName, ct)) return inUse;
                await RecordAudit.DeleteAsync(db, type, id, invocation.UserName, ct);
                if (!await RecordCascade.AfterAsync(services, db, type, current, cascade, invocation.UserName, ct)) return inUse;
                await RecordRollups.RefreshAsync(services, db, type, [current], invocation.UserName, ct);
                return ActionOutcome.Done();
            }, ct);
        }
        catch (DbException) { return inUse; }
    }

    private static ActionOutcome InUse() => ActionOutcome.Refused(Msg("This record is in use and cannot be deleted.", "این رکورد در حال استفاده است و حذف نمی‌شود."));

    /// <summary>SCRUM-1350: removes one row without parts of its own, with its log of changes and the roll-ups; the refusal when another record still points to it, else null. The rights are the caller's.</summary>
    internal static async Task<ActionOutcome?> RemoveAsync(IServiceProvider services, PEMSDbContext db, RecordType type, int id, IReadOnlyDictionary<string, object?> current, string? userName, CancellationToken ct)
    {
        if (await RecordCascade.InUseAsync(services, db, type, id, RecordCascade.Covered([]), ct)) return InUse();
        try { await RecordAudit.DeleteAsync(db, type, id, userName, ct); }
        catch (DbException) { return InUse(); }
        await RecordRollups.RefreshAsync(services, db, type, [current], userName, ct);   // SCRUM-35
        return null;
    }
}

public sealed class RecordToggleAction(IServiceScopeFactory scopes) : RecordWriteAction(scopes, "record.toggle")
{
    protected override string? PermissionOf(RecordType t) => t.EditPermission;
    protected override bool NeedsMap => false;
    protected override bool FindsRow => true;   // SCRUM-1398: the step may name the permission the row is found under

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
        if (ModelAdoptions.LacksActive(type) && name == RecordSql.SystemName(type, "isActive")) return ActionOutcome.Refused(ModelAdoptions.NoActive);   // SCRUM-1250 (P2)
        if (type.Field(name) is { } toggled && !toggled.CanWrite(invocation.Roles)) return ActionOutcome.Refused(Msg("You may not do this.", "اجازه‌ی انجام این کار را ندارید."));   // SCRUM-1263
        if (RecordWrites.ReadOnly(type) is { } readOnly) return readOnly;   // SCRUM-1302 (A7): a read-only adoption
        if (Id(invocation) is not { } id || await RecordFields.RowAsync(db, type, id, ct) is not { } current) return type.NotFound();
        if (!await RecordRowAccess.CanSeeAsync(db, type, id, invocation.Roles, invocation.UserName, ct)) return type.NotFound();   // SCRUM-1005
        if (await RecordGates.RefusalAsync(services, db, type, p, id, invocation, ct) is { } gated) return gated;   // SCRUM-1250 (wave 2, P19)
        if (await RefusalTexts.DeniedAsync(services, db, type, p["deny"], current, invocation, ct) is { } denied) return ActionOutcome.Refused(denied);
        var column = RecordSql.Column(type, name);
        await RecordAudit.UpdateAsync(db, type, $"{column} = CASE WHEN {column} = 1 THEN 0 ELSE 1 END{ModelAdoptions.Stamp(type, "@p0")}", $"{RecordSql.Sys(type, "id")} = @p1", [PEMS.Application.Common.ActorName.Resolve(invocation.UserName), id],   // SCRUM-1323 (G-WA)
            new Dictionary<string, object?>(StringComparer.Ordinal) { [name] = RecordAudit.AsStored }, invocation.UserName, ct);
        await RecordAuditNote.WriteAsync(db, type, p, id, invocation, ct);   // SCRUM-1250 (wave 2): why, as one more audit row
        await RecordRollups.RefreshAsync(services, db, type, [current], invocation.UserName, ct);   // SCRUM-35: a where on the toggled field changes the total
        return ActionOutcome.Done();
    }
}

/// <summary>The current values of one record for an edit form: the form's action names the record type and maps form fields to record fields (SCRUM-34).</summary>
public sealed class RecordFormLoader(IServiceScopeFactory scopes, IHttpContextAccessor? http = null)
{
    /// <summary>SCRUM-1425: the fields of a form whose record field had another name before its model was converted (<see cref="RecordType.OldNames"/>), each with that name: an address written with it still fills the field.</summary>
    public async Task<IReadOnlyDictionary<string, string>> OldNamesAsync(JsonObject? source, CancellationToken ct)
    {
        if (source?["map"] is not JsonObject map) return new Dictionary<string, string>();
        using var scope = ActionScope.Open(scopes);
        var old = (await scope.ServiceProvider.GetRequiredService<RecordTypeRegistry>().GetAsync(EntityJson.Str(source["recordType"]), ct))?.OldNames;
        return map.Where(m => old?.ContainsKey(EntityJson.Str(m.Value) ?? "") == true).ToDictionary(m => m.Key, m => old![EntityJson.Str(m.Value)!], StringComparer.Ordinal);
    }

    public async Task<IReadOnlyDictionary<string, string?>?> LoadAsync(JsonObject source, string id, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        if (source["map"] is not JsonObject map || !int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var rowId)) return null;
        using var scope = ActionScope.Open(scopes);
        var type = await scope.ServiceProvider.GetRequiredService<RecordTypeRegistry>().GetAsync(EntityJson.Str(source["recordType"]), ct);
        if (type is null || !await RecordAccess.CanReadAsync(scope.ServiceProvider, type, roles, ct)) return null;
        type = await RecordRowAccess.BindAsync(scope.ServiceProvider, type, roles, ct);   // SCRUM-1310: the row grant of the user
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var row = await RecordFields.RowAsync(db, type, rowId, ct);
        if (row is null || !await RecordRowAccess.CanSeeAsync(db, type, rowId, roles, http?.HttpContext?.User.Identity?.Name, ct)) return null;   // SCRUM-1005
        var hidden = type.HiddenFrom(roles);   // SCRUM-1263: a field the user may not read loads empty (the form hides it)
        // SCRUM-1250 (wave 2, P15): a field with a codec loads as the text the user edits
        return map.ToDictionary(m => m.Key, m => hidden.Contains(EntityJson.Str(m.Value) ?? "") ? null
            : FieldCodecs.Decode(scope.ServiceProvider, type.Field(EntityJson.Str(m.Value)), (string?)EntityJson.Show(RecordValues.Shown(row.GetValueOrDefault(EntityJson.Str(m.Value) ?? "")))), StringComparer.Ordinal);
    }
}
