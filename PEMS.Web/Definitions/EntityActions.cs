using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using static PEMS.Web.Definitions.EntityChecks;

namespace PEMS.Web.Definitions;

public sealed class EntityCreateAction(IServiceScopeFactory scopes, EntityCatalog catalog) : EntityWriteAction(scopes, catalog, "entity.create")
{
    protected override string? PermissionOf(EntityRegistration e) => e.CreatePermission;

    public override IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = base.ValidateParameters(parameters).ToList();
        if (parameters?["redirect"] is { } r && (EntityJson.Str(r) is not { } path || !path.StartsWith('/') || path.StartsWith("//")))
            errors.Add(new("/redirect", "invalid-redirect", "Def_Err_Redirect", "redirect is a path of this site."));
        return errors;
    }

    protected override async Task<ActionOutcome> RunAsync(PEMSDbContext db, EntityRegistration entity, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        var row = Activator.CreateInstance(entity.ClrType)!;
        var user = UserOf(p, invocation);
        var (copied, missing) = await CopiedAsync(db, p, invocation, ct);   // SCRUM-1083: the copyFrom sources, read before the transform
        if (missing is not null) return missing;
        if (Apply(entity, p, invocation, row, user, copied) is { } invalid) return invalid;
        ApplyDefaults(entity, p, row, user);
        ApplyFallbacks(entity, p, row, user);   // SCRUM-1155
        if (await StampAsync(db, entity, row, invocation, ct) is { } unowned) return unowned;
        if (EntityJson.Denied(p["deny"], entity, null, invocation.Values, invocation.UserName, invocation.Roles) is { } denied) return ActionOutcome.Refused(denied);
        if (await CheckRowAsync(db, entity, p, row, invocation, ct) is { } refused) return refused;
        entity.BeforeCreate?.Invoke(row);
        db.Add(row);
        await db.SaveChangesAsync(ct);
        // SCRUM-594: what the row has now (the new key included) is returned, so a following step or the redirect of the action can use it as {Id}
        var returned = Snapshot(entity, row);
        var redirect = EntityJson.Str(p["redirect"]);
        foreach (var (name, value) in returned) redirect = redirect?.Replace("{" + name + "}", Uri.EscapeDataString(value ?? ""), StringComparison.Ordinal);
        return ActionOutcome.Done(null, redirect, returned);
    }
}

public sealed class EntityUpdateAction(IServiceScopeFactory scopes, EntityCatalog catalog) : EntityWriteAction(scopes, catalog, "entity.update"), IStepResultKeys
{
    protected override string? PermissionOf(EntityRegistration e) => e.EditPermission;

    public IReadOnlyCollection<string>? ReturnedKeys(JsonObject? parameters) => BeforeAndAfterKeys(parameters);

    protected override async Task<ActionOutcome> RunAsync(PEMSDbContext db, EntityRegistration entity, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        if (await FindAsync(db, entity, invocation, ct) is not { } row) return NotFound();
        if (EntityJson.Denied(p["deny"], entity, row, invocation.Values, invocation.UserName, invocation.Roles) is { } denied) return ActionOutcome.Refused(denied);
        var before = Snapshot(entity, row);   // SCRUM-1164: the row as it was, for a later step (a history row's FromStatus)
        var owners = entity.RowScope?.Stamped.Select(r => entity.ClrType.GetProperty(r.Property)!).Select(pi => (Property: pi, Value: pi.GetValue(row))).ToList() ?? [];
        var user = UserOf(p, invocation);
        var (copied, missing) = await CopiedAsync(db, p, invocation, ct);   // SCRUM-1083: the copyFrom sources, read before the transform
        if (missing is not null) return missing;
        if (Apply(entity, p, invocation, row, user, copied) is { } invalid) { db.Entry(row).State = EntityState.Unchanged; return invalid; }
        // SCRUM-1154: a stamped owner stays unless the user holds the bypass permission
        var refused = owners.Any(o => !Equals(o.Value, o.Property.GetValue(row))) && !await BypassesAsync(entity, invocation, ct) ? NotAllowed() : null;
        if (refused is null)
        {
            ApplyFallbacks(entity, p, row, user);   // SCRUM-1155
            refused = await CheckRowAsync(db, entity, p, row, invocation, ct);
        }
        if (refused is not null) { db.Entry(row).Reload(); return refused; }
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException)
        {
            return ActionOutcome.Refused(Msg("Someone else changed this record at the same time; reload and try again.", "رکورد هم‌زمان توسط کاربر دیگری تغییر کرد؛ دوباره بارگذاری کنید."));
        }
        return ActionOutcome.Done(null, null, BeforeAndAfter(entity, before, row));
    }
}

public sealed class EntityDeleteAction(IServiceScopeFactory scopes, EntityCatalog catalog) : EntityWriteAction(scopes, catalog, "entity.delete")
{
    protected override string? PermissionOf(EntityRegistration e) => e.DeletePermission;
    protected override bool NeedsMap => false;

    public override IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = base.ValidateParameters(parameters).ToList();
        if (parameters?["deactivate"] is { } flag && !IsWritableFlag(parameters, flag)) errors.Add(NotWritable("/deactivate", "deactivate must be a writable bool property."));
        return errors;
    }

    protected override async Task<ActionOutcome> RunAsync(PEMSDbContext db, EntityRegistration entity, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        if (await FindAsync(db, entity, invocation, ct) is not { } row) return NotFound();
        if (EntityJson.Denied(p["deny"], entity, row, invocation.Values, invocation.UserName, invocation.Roles) is { } denied) return ActionOutcome.Refused(denied);
        if (EntityJson.Str(p["deactivate"]) is { } flag) entity.ClrType.GetProperty(flag)!.SetValue(row, false);
        else db.Remove(row);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            return ActionOutcome.Refused(Msg("This record is in use and cannot be deleted.", "این رکورد در حال استفاده است و حذف نمی‌شود."));
        }
        return ActionOutcome.Done();
    }
}

public sealed class EntityToggleAction(IServiceScopeFactory scopes, EntityCatalog catalog) : EntityWriteAction(scopes, catalog, "entity.toggle"), IStepResultKeys
{
    protected override string? PermissionOf(EntityRegistration e) => e.EditPermission;
    protected override bool NeedsMap => false;

    public IReadOnlyCollection<string>? ReturnedKeys(JsonObject? parameters) => BeforeAndAfterKeys(parameters);

    public override IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = base.ValidateParameters(parameters).ToList();
        if (!IsWritableFlag(parameters, parameters?["property"])) errors.Add(NotWritable("/property", "property must be a writable bool property."));
        return errors;
    }

    protected override async Task<ActionOutcome> RunAsync(PEMSDbContext db, EntityRegistration entity, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        if (await FindAsync(db, entity, invocation, ct) is not { } row) return NotFound();
        if (EntityJson.Denied(p["deny"], entity, row, invocation.Values, invocation.UserName, invocation.Roles) is { } denied) return ActionOutcome.Refused(denied);
        var before = Snapshot(entity, row);   // SCRUM-1164
        var flag = entity.ClrType.GetProperty(EntityJson.Str(p["property"])!)!;
        flag.SetValue(row, !(bool)flag.GetValue(row)!);
        await db.SaveChangesAsync(ct);
        return ActionOutcome.Done(null, null, BeforeAndAfter(entity, before, row));
    }
}
