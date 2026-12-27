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

public abstract class RecordWriteAction(IServiceScopeFactory scopes, string key) : DefinitionHandler(key), IActionHandler, IAccessGate<ActionInvocation>
{
    protected virtual bool NeedsMap => true;
    protected abstract string? PermissionOf(RecordType t);

    /// <summary>SCRUM-1302 (A13 rest): whether the verb stores the posted files of a model's file fields before its run, and whether it changes a row (an edit keeps a file it gets none for).</summary>
    protected virtual bool StoresFiles => false;
    protected virtual bool Changes => false;
    /// <summary>SCRUM-1350: whether the verb works on one stored row, so its step may name the <c>permission</c> the row is found under (a change, a switch and a delete).</summary>
    protected virtual bool FindsRow => Changes;

    public override IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        RecordFields.CheckKey(parameters, errors);
        if (parameters is null) return errors;
        if (NeedsMap && (parameters["map"] is not JsonObject map || map.Count == 0)) errors.Required("/map", "map is required: form field to record field.");
        if (parameters["map"] is JsonObject m) RecordFields.CheckNames(m.Select(x => Str(x.Value) ?? ""), "/map", errors);
        RecordFields.CheckNames(EntityJson.Names(parameters["required"]), "/required", errors);
        if (parameters["defaults"] is { } d)
        {
            if (d is not JsonObject defaults) errors.WrongType("/defaults", "defaults is an object: field to value.");
            else RecordFields.CheckNames(defaults.Select(x => x.Key), "/defaults", errors);
        }
        if (parameters["unique"] is { } u)
        {
            if (u is not JsonArray unique) errors.WrongType("/unique", "unique is a list of rules.");
            else for (var i = 0; i < unique.Count; i++)
            {
                if (unique[i] is not JsonObject rule || EntityJson.Names(rule["fields"]).Count == 0) { errors.WrongType($"/unique/{i}", "A unique rule is { fields, message, ignoreEmpty, where, separator, against }."); continue; }
                RecordFields.CheckNames(EntityJson.Names(rule["fields"]), $"/unique/{i}/fields", errors);
                if (rule["where"] is { } w && w is not JsonObject) errors.WrongType($"/unique/{i}/where", "where is an object: field to value.");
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
        return type is null || Str(invocation.Parameters?["gate"]) is not { } named || RecordGates.Possible(type, named);
    }

    /// <summary>
    /// SCRUM-1283: the checks before the run, no row read: the record type of the parameters and what the definition may write (else not set up), then the type's write roles and the permission of
    /// the verb (else denied), then <see cref="GateMoreAsync"/>.
    /// </summary>
    private async Task<(RecordType? Type, GateResult Gate)> GateAsync(IServiceProvider services, ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters;
        if (p is null) return (null, GateResult.Stop(ActionOutcome.NotSetUp));
        var type = await services.GetRequiredService<RecordTypeRegistry>().GetAsync(Str(p["recordType"]), ct);
        if (type is null || RecordSchemaApplier.Usage("action", p, new Dictionary<string, RecordType> { [type.Key] = type }).Any()) return (null, GateResult.Stop(ActionOutcome.NotSetUp));
        // a definition writes fields and isActive only: the id, the record key and the stamps are the engine's
        var targets = ((p["map"] as JsonObject)?.Select(m => Str(m.Value) ?? "") ?? []).Concat((p["defaults"] as JsonObject)?.Select(d => d.Key) ?? []);
        if (targets.Any(t => (type.Field(t) is null && t != RecordSql.SystemName(type, "isActive")) || type.Field(t)?.Rollup is not null)) return (null, GateResult.Stop(ActionOutcome.NotSetUp));   // SCRUM-35: the engine writes a rollup; SCRUM-1258: is-active in a model
        if (ModelAdoptions.LacksActive(type) && targets.Contains(RecordSql.SystemName(type, "isActive"), StringComparer.Ordinal)) return (null, GateResult.Stop(ActionOutcome.NotSetUp));   // SCRUM-1250 (P2): the table has no active column
        if (ModelSystemTables.Refuse(type) is { } kept) return (null, GateResult.Deny(kept));   // SCRUM-1302 (SCRUM-1292): users only read a system model
        if (!await RecordAccess.CanWriteAsync(services, type, PermissionOf(type), invocation.Roles, ct)) return (null, GateResult.Deny(ActionOutcome.NotPermitted));
        // SCRUM-1310: the row grant of the user, for the row checks of the run; SCRUM-1364: or, for a change of a row, the permission the step names (the write right and the gate still decide)
        if (await RecordAccess.RowsForAsync(services, type, FindsRow ? Str(p[RecordAccess.Permission]) : null, invocation.Roles, ct) is not { } seen)
            return (null, GateResult.Deny(ActionOutcome.NotPermitted));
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
            var field = RecordFields.Of(type, Str(target))!;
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
            if (value is EntityJson.NotConvertible) return ActionOutcome.Refused(formField, RefusalTexts.NotValid);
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
}

public sealed class RecordCreateAction(IServiceScopeFactory scopes) : RecordWriteAction(scopes, "record.create")
{
    protected override string? PermissionOf(RecordType t) => t.CreatePermission;
    protected override bool StoresFiles => true;

    public override IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = base.ValidateParameters(parameters).ToList();
        if (parameters?["redirect"] is { } r && (Str(r) is not { } s || !s.StartsWith('/') || s.StartsWith("//"))) errors.Add(new("/redirect", "invalid-redirect", "Def_Err_Redirect", "redirect is a path of this site."));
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
        var returned = RecordPosting.Shown(row).ToDictionary(r => r.Key, r => (string?)EntityJson.Show(r.Value), StringComparer.Ordinal);
        if (await RecordChanges.AgainstAsync(db, type, p, row, invocation, ct) is { } compared) returned[RecordChanges.Parameter] = compared;   // SCRUM-1350
        var redirect = Str(p["redirect"]);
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
public sealed partial class RecordCreateFromAction(IServiceScopeFactory scopes) : RecordWriteAction(scopes, "record.createFrom")
{
    public const int MaxRows = 500;
    /// <summary>SCRUM-1350: the most rows a definition may ask for with <c>limit</c>; without it the step copies at most <see cref="MaxRows"/>.</summary>
    public const int MostRows = 5000;
    protected override string? PermissionOf(RecordType t) => t.CreatePermission;

    public override IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = base.ValidateParameters(parameters).ToList();
        if (parameters is null) return errors;
        if (parameters["source"] is not JsonObject source) { errors.Required("/source", "source is { recordType, where, match, order }: the template rows."); return errors; }
        if (!RecordSql.IsTypeKey(Str(source["recordType"]))) errors.Required("/source/recordType", "source.recordType is the key of the template record type or the address of a template model (module.model).");   // SCRUM-1260
        if (source["where"] is { } w && (w is not JsonObject || !RecordFilter.IsWhere(w))) errors.WrongType("/source/where", RecordFilter.WhereShape);
        RecordCreateFromValues.Check(parameters, errors);   // SCRUM-1350: values, empty, source.lookups
        if (source["match"] is { } m)
        {
            if (m is not JsonObject match) errors.WrongType("/source/match", "match is an object: source field to the name of a value of the step.");
            else
            {
                RecordFields.CheckNames(match.Select(x => x.Key), "/source/match", errors);
                foreach (var (name, value) in match)
                    if (Str(value) is not { Length: > 0 }) errors.WrongType($"/source/match/{name}", "A match names a value of the step (text).");
            }
        }
        if (source["order"] is { } o && !RecordSql.IsName(Str(o))) errors.InvalidName("/source/order", "order is a field of the source.");
        RecordAccess.CheckPermission(source[RecordAccess.Permission], "/source/permission", errors);   // SCRUM-1364: the source rows are read under this permission
        foreach (var extra in source.Select(x => x.Key).Where(k => k is not ("recordType" or "where" or "match" or "order" or RecordCreateFromValues.Lookups or RecordAccess.Permission)))
            errors.Unknown($"/source/{extra}", $"'{extra}' is not a property of source.");
        if (parameters["map"] is JsonObject map) RecordFields.CheckNames(map.Select(x => x.Key), "/map", errors);
        if (parameters["parent"] is { } parent && !RecordSql.IsName(Str(parent))) errors.InvalidName("/parent", "parent is the child's lookup field to the parent record.");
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
            var field = RecordFields.Of(child, Str(target));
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
        if (p["source"] is not JsonObject source || p["map"] is not JsonObject map) return GateResult.Stop(ActionOutcome.NotSetUp);
        var sourceType = await services.GetRequiredService<RecordTypeRegistry>().GetAsync(Str(source["recordType"]), ct);
        if (sourceType is null || RecordSchemaApplier.SourceUsage("action", p, new Dictionary<string, RecordType> { [sourceType.Key] = sourceType }).Any()) return GateResult.Stop(ActionOutcome.NotSetUp);
        if (await RecordAccess.ReaderAsync(services, sourceType, Str(source[RecordAccess.Permission]), invocation.Roles, ct) is null) return GateResult.Deny(ActionOutcome.Refused(Msg("You may not read the template list.", "اجازه‌ی خواندن فهرست الگو را ندارید.")));
        // SCRUM-1263: the copied fields are read from the source and written into the child with the user's field roles
        if (map.Any(m => sourceType.Field(m.Key) is { } src && !src.CanRead(invocation.Roles) || type.Field(Str(m.Value)) is { } dst && !dst.CanWrite(invocation.Roles)))
            return GateResult.Deny(ActionOutcome.NotPermitted);
        return GateResult.Pass;
    }
}
