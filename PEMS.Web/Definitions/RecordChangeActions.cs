using System.Data.Common;
using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

public sealed class RecordUpdateAction(IServiceScopeFactory scopes) : RecordWriteAction(scopes, "record.update")
{
    protected override string? PermissionOf(RecordModel t) => t.EditPermission;
    protected override bool StoresFiles => true;
    protected override bool Changes => true;

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        base.Check(parameters, errors);
        if (parameters?["computed"] is { } computed) RecordReadColumns.Check(new JsonObject { ["computed"] = computed.DeepClone() }, [], errors);
    }

    /// <summary>The change, its rollups and its effects together, over a row no other change touches meanwhile: what the gate and the refusals read is still so
    /// when the row is written.</summary>
    protected override Task<ActionOutcome> RunAsync(IServiceProvider services, PEMSDbContext db, RecordModel type, JsonObject p,
        ActionInvocation invocation, CancellationToken ct)
        => RecordTransaction.RunAsync(db, () => ChangeAsync(services, db, type, p, invocation, ct), ct);

    private static async Task<ActionOutcome> ChangeAsync(IServiceProvider services, PEMSDbContext db, RecordModel type, JsonObject p,
        ActionInvocation invocation, CancellationToken ct)
    {
        if (RecordWrites.ReadOnly(type) is { } readOnly) return readOnly;   // a read-only adoption
        if (Id(invocation) is not { } id) return type.NotFound();
        await RecordLocks.RowAsync(db, type, id, ct);
        if (await RecordFields.RowAsync(db, type, id, ct) is not { } current) return type.NotFound();
        if (!await RecordRowAccess.CanSeeAsync(db, type, id, invocation.Roles, invocation.UserName, ct)) return type.NotFound();
        if (await RecordGates.RefusalAsync(services, db, type, p, id, invocation, ct) is { } gated) return gated;   // found first, then the named gate
        // a rule may read user.employee and user.discipline (FlowUser reads them only when a rule names them)
        if (await RefusalTexts.DeniedAsync(services, db, type, p["deny"], current, invocation, ct) is { } denied) return ActionOutcome.Refused(denied);
        var changes = new Dictionary<string, object?>(StringComparer.Ordinal);
        invocation = await RecordTakes.ApplyAsync(services, p, invocation);
        // after deny, before the values are read
        var (unresolved, resolvedInvocation) = await RecordResolve.ApplyAsync(services, db, type, p, invocation, current, ct);
        if (unresolved is not null) return unresolved;
        invocation = resolvedInvocation;
        if (Apply(type, p, invocation, changes, current) is { } invalid) return invalid;
        await RecordWrites.ApplyDefaultsAsync(db, type, p, changes, invocation.UserName, ct, stored: current);
        // The steps of the write in RecordWrites (the status guard, required for the changed fields, compute, rules, unique, the update, rollups) "version":
        // the posted name of the row version the page was built on
        var expected = Str(p["version"]) is { Length: > 0 } versionName && !string.IsNullOrWhiteSpace(invocation.Values.GetValueOrDefault(versionName))
            ? invocation.Values.GetValueOrDefault(versionName) : null;
        if (await RecordWrites.UpdateAsync(services, db, type, id, current, changes, invocation.UserName, ct, p, expected) is { } refused) return refused;
        // the saved row reaches the next steps (step:{as}.field): the stored values with the changes, without the fields the user may not read
        var saved = new Dictionary<string, object?>(current, StringComparer.Ordinal);
        foreach (var (name, value) in changes) saved[name] = value;
        var hidden = type.HiddenFrom(invocation.Roles);
        var returned = RecordPosting.Shown(saved).Where(r => !hidden.Contains(r.Key))
            .ToDictionary(r => r.Key, r => (string?)EntityJson.Show(r.Value), StringComparer.Ordinal);
        returned["id"] = id.ToString(CultureInfo.InvariantCulture);
        if (RecordChanges.Has(p)) returned[RecordChanges.Parameter] = RecordChanges.Text(p, current, saved, hidden);
        if (await RecordEffects.AfterAsync(services, db, type, p, id, current, saved, invocation, ct) is { } afterRefused) return afterRefused;
        return ActionOutcome.Done(null, null, returned);
    }
}

/// <summary><c>record.save</c>, the one save of a derived model form: with a posted <c>id</c> it is <c>record.update</c> of that row, without one
/// <c>record.create</c>.</summary>
public sealed class RecordSaveAction(IServiceScopeFactory scopes) : DefinitionHandler("record.save"), IActionHandler
{
    private readonly RecordCreateAction _create = new(scopes);
    private readonly RecordUpdateAction _update = new(scopes);

    public static readonly IReadOnlyList<string> Modes = ["create", "update"];

    /// <summary>What a save gives a new row only: its defaults and its seeded rows.</summary>
    private static readonly string[] OfNewRows = ["defaults", "seed", "seedPairs"];

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (parameters is null) { errors.AddRange(_create.OwnErrors(parameters)); return; }
        var shared = (JsonObject)parameters.DeepClone();
        foreach (var mode in Modes) shared.Remove(mode);
        errors.AddRange(_create.OwnErrors(shared));
        RecordUpserts.Check(parameters, errors);   // key, onExisting, remove
        foreach (var mode in Modes)
        {
            if (parameters[mode] is JsonObject own && own.All(p => p.Key == "map") && own["map"] is JsonObject map)
                RecordFields.CheckNames(map.Select(x => Str(x.Value) ?? ""), $"/{mode}/map", errors);
            else errors.Expect(parameters[mode], IsYesNo, $"/{mode}", mode + " is true, false (no form offers it) or { map } (the fields it writes).");
        }
    }

    private readonly RecordDeleteAction _delete = new(scopes);
    private readonly IServiceScopeFactory _scopes = scopes;

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var update = int.TryParse(invocation.Values.GetValueOrDefault("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0;
        // with "key" and no posted id, the row whose key fields hold the posted values is the row of the save
        if (!update && RecordUpserts.Has(invocation.Parameters))
        {
            using var scope = ActionScope.Open(_scopes);
            var (decided, found) = await RecordUpserts.FindAsync(scope.ServiceProvider, invocation, ct);
            if (decided is not null) return decided;
            bool removes;
            try { removes = RecordUpserts.Removes(invocation); }
            catch (ExpressionException broken) { return BrokenConditions.Refused(scope.ServiceProvider, broken, Key, found); }
            if (removes)
                return found is null ? ActionOutcome.Done() : await _delete.ExecuteAsync(RecordUpserts.ForDelete(invocation, found.Value), ct);
            if (found is { } existing)
            {
                var mode = Str(invocation.Parameters!["onExisting"]) ?? "update";
                if (mode == "keep")
                    return ActionOutcome.Done(null, null, new Dictionary<string, string?> { ["id"] = existing.ToString(CultureInfo.InvariantCulture) });
                if (mode == "refuse") return ActionOutcome.Refused(RefusalTexts.Exists);
                invocation = invocation with { Values = new Dictionary<string, string?>(invocation.Values,
                    StringComparer.Ordinal) { ["id"] = existing.ToString(CultureInfo.InvariantCulture) } };
                update = true;
            }
        }
        // Without an id and without "key", a save on a singleton model is the save of its one active row (none yet: a create).
        else if (!update && !Off(invocation.Parameters?["create"])
            && Str(invocation.Parameters?["model"]) is { } singleton)
        {
            using var scope = ActionScope.Open(_scopes);
            if (await ModelSingletons.NewestAsync(scope.ServiceProvider, singleton, ct) is (true, { } row))
            {
                invocation = invocation with { Values = new Dictionary<string, string?>(invocation.Values,
                    StringComparer.Ordinal) { ["id"] = row.ToString(CultureInfo.InvariantCulture) } };
                update = true;
            }
        }
        return await SaveAsync(invocation, update, ct);
    }

    private Task<ActionOutcome> SaveAsync(ActionInvocation invocation, bool update, CancellationToken ct)
    {
        var p = invocation.Parameters;
        var own = p?[update ? "update" : "create"];
        if (Off(own))
            return Task.FromResult(ActionOutcome.Refused(update
                ? EngineText("record.recordCannotChangedHere")
                : EngineText("record.recordCannotAddedHere")));
        if (p is not null)
        {
            var effective = (JsonObject)p.DeepClone();
            foreach (var mode in Modes) effective.Remove(mode);
            if (update) foreach (var ofNew in OfNewRows) effective.Remove(ofNew);
            if (own is JsonObject o && o["map"] is JsonObject map) effective["map"] = map.DeepClone();
            invocation = invocation with { Parameters = effective };
        }
        return update ? _update.ExecuteAsync(invocation, ct) : _create.ExecuteAsync(invocation, ct);
    }
}

public sealed class RecordDeleteAction(IServiceScopeFactory scopes) : RecordWriteAction(scopes, "record.delete")
{
    protected override string? PermissionOf(RecordModel t) => t.DeletePermission;
    protected override bool NeedsMap => false;
    protected override bool FindsRow => true;   // "permission", as record.update has it

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        base.Check(parameters, errors);
        RecordCascade.Check(parameters, errors);
    }

    protected override async Task<ActionOutcome> RunAsync(IServiceProvider services, PEMSDbContext db, RecordModel type, JsonObject p,
        ActionInvocation invocation, CancellationToken ct)
    {
        if (RecordWrites.ReadOnly(type) is { } readOnly) return readOnly;   // a read-only adoption
        // with missing: "ok", an id that does not exist (or is no id) answers success, as a delete that found nothing to do
        if (Id(invocation) is not { } id || await RecordFields.RowAsync(db, type, id, ct) is not { } current)
            return RecordCascade.MissingOk(p) ? ActionOutcome.Done() : type.NotFound();
        if (!await RecordRowAccess.CanSeeAsync(db, type, id, invocation.Roles, invocation.UserName, ct)) return type.NotFound();
        if (await RecordGates.RefusalAsync(services, db, type, p, id, invocation, ct) is { } gated) return gated;
        if (await RefusalTexts.DeniedAsync(services, db, type, p["deny"], current, invocation, ct) is { } denied) return ActionOutcome.Refused(denied);
        // the rules "on": "delete" (a count of the rows that still use the record, a state in which it stays)
        if (RecordWrites.Refusal(null, await RecordRules.CheckAsync(services, db, type, current, id, invocation.UserName, ct, current,
            deleting: true)) is { } kept) return kept;
        if (On(p["deactivate"]))
        {
            if (ModelAdoptions.LacksActive(type)) return ActionOutcome.Refused(ModelAdoptions.NoActive);
            await RecordAudit.UpdateAsync(db, type, $"{RecordSql.Column(type, "is-active")} = 0{ModelAdoptions.Stamp(type, "@p0")}",
                $"{RecordSql.Column(type, "id")} = @p1", [PEMS.Application.Common.ActorName.Resolve(invocation.UserName), id],
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["is-active"] = false }, invocation.UserName, ct);
            await RecordAuditNote.WriteAsync(db, type, p, id, invocation, ct);   // why, as one more audit row
            await RecordRollups.RefreshAsync(services, db, type, [current], invocation.UserName, ct);
            return ActionOutcome.Done();
        }
        // A row another model points to (a lookup) is in use: there are no foreign keys between record tables, so the engine checks
        var inUse = InUse();
        var cascade = RecordCascade.Of(p);   // the lookups the cascade empties itself are not "in use"
        if (cascade.Count == 0) return await RemoveAsync(services, db, type, id, current, invocation.UserName, ct) ?? ActionOutcome.Done();
        if (await RecordCascade.InUseAsync(services, db, type, id, RecordCascade.Covered(cascade), ct)) return inUse;
        // the parts and the row in one transaction (the steps' one, else its own); a part that fails rolls everything back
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

    /// <summary>Removes one row without parts of its own, with its log of changes and the roll-ups; the refusal when another record still points to it, else
    /// null.</summary>
    internal static async Task<ActionOutcome?> RemoveAsync(IServiceProvider services, PEMSDbContext db, RecordModel type, int id,
        IReadOnlyDictionary<string, object?> current, string? userName, CancellationToken ct)
    {
        if (await RecordCascade.InUseAsync(services, db, type, id, RecordCascade.Covered([]), ct)) return InUse();
        try { await RecordAudit.DeleteAsync(db, type, id, userName, ct); }
        catch (DbException) { return InUse(); }
        await RecordRollups.RefreshAsync(services, db, type, [current], userName, ct);
        return null;
    }
}

public sealed class RecordToggleAction(IServiceScopeFactory scopes) : RecordWriteAction(scopes, "record.toggle")
{
    protected override string? PermissionOf(RecordModel t) => t.EditPermission;
    protected override bool NeedsMap => false;
    protected override bool FindsRow => true;   // the step may name the permission the row is found under

    protected override async Task<ActionOutcome> RunAsync(IServiceProvider services, PEMSDbContext db, RecordModel type, JsonObject p,
        ActionInvocation invocation, CancellationToken ct)
    {
        const string name = "is-active";
        if (ModelAdoptions.LacksActive(type)) return ActionOutcome.Refused(ModelAdoptions.NoActive);
        if (type.Field(name) is { } toggled && !toggled.CanWrite(invocation.Roles)) return ActionOutcome.NotPermitted;
        if (RecordWrites.ReadOnly(type) is { } readOnly) return readOnly;   // a read-only adoption
        if (Id(invocation) is not { } id || await RecordFields.RowAsync(db, type, id, ct) is not { } current) return type.NotFound();
        if (!await RecordRowAccess.CanSeeAsync(db, type, id, invocation.Roles, invocation.UserName, ct)) return type.NotFound();
        if (await RecordGates.RefusalAsync(services, db, type, p, id, invocation, ct) is { } gated) return gated;
        if (await RefusalTexts.DeniedAsync(services, db, type, p["deny"], current, invocation, ct) is { } denied) return ActionOutcome.Refused(denied);
        var on = new Dictionary<string, object?>(current, StringComparer.Ordinal) { [name] = true };   // a row that comes back may repeat an active one
        if (current.GetValueOrDefault(name) is false
            && await RecordWrites.CheckUniqueAsync(services, db, type, p, on, id, invocation.UserName, ct) is { } taken) return taken;
        var column = RecordSql.Column(type, name);
        await RecordAudit.UpdateAsync(db, type, $"{column} = CASE WHEN {column} = 1 THEN 0 ELSE 1 END{ModelAdoptions.Stamp(type, "@p0")}",
            $"{RecordSql.Column(type, "id")} = @p1", [PEMS.Application.Common.ActorName.Resolve(invocation.UserName), id],
            new Dictionary<string, object?>(StringComparer.Ordinal) { [name] = RecordAudit.AsStored }, invocation.UserName, ct);
        await RecordAuditNote.WriteAsync(db, type, p, id, invocation, ct);   // why, as one more audit row
        await RecordRollups.RefreshAsync(services, db, type, [current], invocation.UserName, ct);   // a where on is-active changes the total
        return ActionOutcome.Done();
    }
}

/// <summary>The current values of one record for an edit form: the form's action names the model and maps form fields to record fields; <c>computed</c> gives a
/// form field that the record holds in another form.</summary>
public sealed class RecordFormLoader(IServiceScopeFactory scopes, IHttpContextAccessor? http = null)
{
    public async Task<IReadOnlyDictionary<string, string?>?> LoadAsync(JsonObject source, string id, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        if (source["map"] is not JsonObject map || !int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var rowId)) return null;
        using var scope = ActionScope.Open(scopes);
        var type = await scope.ServiceProvider.GetRequiredService<RecordModelRegistry>().GetAsync(Str(source["model"]), ct);
        if (type is null || !await RecordAccess.CanReadAsync(scope.ServiceProvider, type, roles, ct)) return null;
        type = await RecordRowAccess.BindAsync(scope.ServiceProvider, type, roles, ct);   // the row grant of the user
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var row = await RecordFields.RowAsync(db, type, rowId, ct);
        if (row is null || !await RecordRowAccess.CanSeeAsync(db, type, rowId, roles, http?.HttpContext?.User.Identity?.Name, ct)) return null;
        var hidden = type.HiddenFrom(roles);   // a field the user may not read loads empty (the form hides it)
        foreach (var name in hidden) row.Remove(name);
        // a field with a codec loads as the text the user edits
        var values = map.ToDictionary(m => m.Key, m => FieldCodecs.Decode(scope.ServiceProvider, type.Field(Str(m.Value)),
            (string?)EntityJson.Show(RecordValues.Shown(row.GetValueOrDefault(Str(m.Value) ?? "")))), StringComparer.Ordinal);
        foreach (var (name, value) in Computed(row, source["computed"] as JsonArray)) values[name] = value;
        return values;
    }

    /// <summary>The form fields of <paramref name="computed"/> (<c>[{ "name", "expression" }]</c>, over <c>row</c>) for a saved row. Pure.</summary>
    public static IReadOnlyDictionary<string, string?> Computed(Dictionary<string, object?> row, JsonArray? computed)
    {
        RecordReadColumns.FillComputed([row], computed, new Dictionary<string, object?>(), [], Clock.Now);
        return (computed ?? []).Select(c => Str(c?["name"])).OfType<string>()
            .ToDictionary(name => name, name => (string?)EntityJson.Show(row.GetValueOrDefault(name)), StringComparer.Ordinal);
    }
}
