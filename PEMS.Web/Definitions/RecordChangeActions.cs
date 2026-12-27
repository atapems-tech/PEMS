using System.Data.Common;
using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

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
        var expected = Str(p["version"]) is { Length: > 0 } versionName && !string.IsNullOrWhiteSpace(invocation.Values.GetValueOrDefault(versionName)) ? invocation.Values.GetValueOrDefault(versionName) : null;   // SCRUM-1250 (Tasks): "version": the posted name of the row version the page was built on
        if (await RecordWrites.UpdateAsync(services, db, type, id, current, changes, invocation.UserName, ct, p, expected) is { } refused) return refused;
        // SCRUM-1250 (wave 2, P14): the saved row reaches the next steps (step:{as}.field): the stored values with the changes, without the fields the user may not read
        var saved = new Dictionary<string, object?>(current, StringComparer.Ordinal);
        foreach (var (name, value) in changes) saved[name] = value;
        var hidden = type.HiddenFrom(invocation.Roles);
        var returned = RecordPosting.Shown(saved).Where(r => !hidden.Contains(r.Key)).ToDictionary(r => r.Key, r => (string?)EntityJson.Show(r.Value), StringComparer.Ordinal);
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
public sealed class RecordSaveAction(IServiceScopeFactory scopes) : DefinitionHandler("record.save"), IActionHandler
{
    private readonly RecordCreateAction _create = new(scopes);
    private readonly RecordUpdateAction _update = new(scopes);

    /// <summary>SCRUM-1270: the parameters that set one mode apart.</summary>
    public static readonly IReadOnlyList<string> Modes = ["create", "update"];

    public override IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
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
                    RecordFields.CheckNames(map.Select(x => Str(x.Value) ?? ""), $"/{mode}/map", errors);
                    break;
                default:
                    errors.WrongType($"/{mode}", mode + " is true, false (no form offers it) or { map } (the fields it writes).");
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
                var mode = Str(invocation.Parameters!["onExisting"]) ?? "update";
                if (mode == "keep") return ActionOutcome.Done(null, null, new Dictionary<string, string?> { ["id"] = existing.ToString(CultureInfo.InvariantCulture) });
                if (mode == "refuse") return ActionOutcome.Refused(RecordUpserts.ExistsMessage(invocation.Parameters));
                invocation = invocation with { Values = new Dictionary<string, string?>(invocation.Values, StringComparer.Ordinal) { ["id"] = existing.ToString(CultureInfo.InvariantCulture) } };
                update = true;
            }
        }
        // SCRUM-1250 (ERP round 1): without an id and without "key", a save on a singleton model is the save of its one active row (none yet: a create).
        // Not where the action turns the create off ("create": false): that save needs the id it is posted, and is refused below before anything is read.
        else if (!update && !(invocation.Parameters?["create"] is JsonValue off && off.TryGetValue<bool>(out var creates) && !creates) && Str(invocation.Parameters?["recordType"]) is { } singleton)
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
        if (parameters?["deactivate"] is { } d && !(d is JsonValue v && v.TryGetValue<bool>(out _))) errors.WrongType("/deactivate", "deactivate is true or false.");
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

    private static ActionOutcome InUse() => ActionOutcome.Refused(RefusalTexts.InUse);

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
        if (parameters?["field"] is { } f && !RecordSql.IsName(Str(f))) errors.InvalidName("/field", "field is a bool field (isActive when omitted).");
        return errors;
    }

    protected override async Task<ActionOutcome> RunAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        var name = Str(p["field"]) ?? RecordSql.SystemName(type, "isActive");
        if (RecordFields.Of(type, name)?.Type != "bool") return ActionOutcome.NotSetUp;
        if (ModelAdoptions.LacksActive(type) && name == RecordSql.SystemName(type, "isActive")) return ActionOutcome.Refused(ModelAdoptions.NoActive);   // SCRUM-1250 (P2)
        if (type.Field(name) is { } toggled && !toggled.CanWrite(invocation.Roles)) return ActionOutcome.NotPermitted;   // SCRUM-1263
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
        var old = (await scope.ServiceProvider.GetRequiredService<RecordTypeRegistry>().GetAsync(Str(source["recordType"]), ct))?.OldNames;
        return map.Where(m => old?.ContainsKey(Str(m.Value) ?? "") == true).ToDictionary(m => m.Key, m => old![Str(m.Value)!], StringComparer.Ordinal);
    }

    public async Task<IReadOnlyDictionary<string, string?>?> LoadAsync(JsonObject source, string id, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        if (source["map"] is not JsonObject map || !int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var rowId)) return null;
        using var scope = ActionScope.Open(scopes);
        var type = await scope.ServiceProvider.GetRequiredService<RecordTypeRegistry>().GetAsync(Str(source["recordType"]), ct);
        if (type is null || !await RecordAccess.CanReadAsync(scope.ServiceProvider, type, roles, ct)) return null;
        type = await RecordRowAccess.BindAsync(scope.ServiceProvider, type, roles, ct);   // SCRUM-1310: the row grant of the user
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var row = await RecordFields.RowAsync(db, type, rowId, ct);
        if (row is null || !await RecordRowAccess.CanSeeAsync(db, type, rowId, roles, http?.HttpContext?.User.Identity?.Name, ct)) return null;   // SCRUM-1005
        var hidden = type.HiddenFrom(roles);   // SCRUM-1263: a field the user may not read loads empty (the form hides it)
        // SCRUM-1250 (wave 2, P15): a field with a codec loads as the text the user edits
        return map.ToDictionary(m => m.Key, m => hidden.Contains(Str(m.Value) ?? "") ? null
            : FieldCodecs.Decode(scope.ServiceProvider, type.Field(Str(m.Value)), (string?)EntityJson.Show(RecordValues.Shown(row.GetValueOrDefault(Str(m.Value) ?? "")))), StringComparer.Ordinal);
    }
}
