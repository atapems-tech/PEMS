using System.Linq.Expressions;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;
using static PEMS.Web.Definitions.EntityChecks;
using static PEMS.Web.Definitions.EntityExpressions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1398: the writes of a table no model writes (the roles, whose audit rows hold the values of the row): <c>entity.create</c> and <c>entity.delete</c>, under the rights of its registration.
/// Every other table is written by the record handlers.
/// </summary>
public abstract class EntityWriteAction(IServiceScopeFactory scopes, EntityCatalog catalog, string key) : IActionHandler, IAccessGate<ActionInvocation>
{
    public string Key => key;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    protected abstract string? PermissionOf(EntityRegistration e);
    protected abstract Task<ActionOutcome> RunAsync(PEMSDbContext db, EntityRegistration entity, JsonObject p, ActionInvocation invocation, CancellationToken ct);
    protected abstract IReadOnlyList<DefinitionFieldError> Check(EntityRegistration entity, JsonObject p);

    protected static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        if (catalog.Get(EntityJson.Str(invocation.Parameters?["entity"])) is not { } entity) return ActionOutcome.Refused(Msg("The action is not set up.", "کنش درست تنظیم نشده است."));
        if (!await EntityAccess.CanWriteAsync(scope.ServiceProvider, entity, PermissionOf(entity), invocation.Roles, ct)) return ActionOutcome.Refused(Msg("You may not do this.", "اجازه‌ی انجام این کار را ندارید."));
        return await RunAsync(scope.ServiceProvider.GetRequiredService<PEMSDbContext>(), entity, invocation.Parameters!, invocation, ct);
    }

    /// <summary>SCRUM-1283: the right <see cref="ExecuteAsync"/> asks; an action that is not set up is refused for that, not for the user.</summary>
    public async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        return catalog.Get(EntityJson.Str(invocation.Parameters?["entity"])) is not { } entity || await EntityAccess.CanWriteAsync(scope.ServiceProvider, entity, PermissionOf(entity), invocation.Roles, ct);
    }

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
        => catalog.Get(EntityJson.Str(parameters?["entity"])) is { } entity ? Check(entity, parameters!) : [NoEntity(catalog)];
}

/// <summary>A new row: <c>map</c> (form field to property), <c>required</c>, <c>unique</c> (<c>{ fields, message }</c>, text compared without case) and <c>redirect</c> (a path with <c>{Property}</c> of the new row).</summary>
public sealed class EntityCreateAction(IServiceScopeFactory scopes, EntityCatalog catalog) : EntityWriteAction(scopes, catalog, "entity.create")
{
    protected override string? PermissionOf(EntityRegistration e) => e.CreatePermission;

    protected override async Task<ActionOutcome> RunAsync(PEMSDbContext db, EntityRegistration entity, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        var row = Activator.CreateInstance(entity.ClrType)!;
        if (Apply(entity, p, invocation, row) is { } invalid) return invalid;
        if (await TakenAsync(db, entity, p, row, ct) is { } taken) return taken;
        entity.BeforeCreate?.Invoke(row);
        db.Add(row);
        await db.SaveChangesAsync(ct);
        // SCRUM-594: what the row has now (the new key included), for a following step or the redirect
        var saved = EntityJson.Row(row, entity).ToDictionary(v => v.Key, v => (string?)EntityJson.Show(v.Value), StringComparer.Ordinal);
        var redirect = saved.Aggregate(EntityJson.Str(p["redirect"]), (path, v) => path?.Replace("{" + v.Key + "}", Uri.EscapeDataString(v.Value ?? ""), StringComparison.Ordinal));
        return ActionOutcome.Done(null, redirect, saved);
    }

    /// <summary>Writes the posted values into the row; the refusal of the first that is missing or not valid, null when all are written.</summary>
    private static ActionOutcome? Apply(EntityRegistration entity, JsonObject p, ActionInvocation invocation, object row)
    {
        var required = EntityJson.Names(p["required"]);
        foreach (var (field, name) in (JsonObject)p["map"]!)
        {
            var property = entity.ClrType.GetProperty(EntityJson.Str(name)!)!;
            var posted = invocation.Values.GetValueOrDefault(field);
            if (string.IsNullOrWhiteSpace(posted) && required.Contains(property.Name)) return ActionOutcome.Refused(field, Msg("This field is required.", "این فیلد الزامی است."));
            var value = EntityJson.Convert(property.PropertyType, posted);
            if (value is EntityJson.NotConvertible) return ActionOutcome.Refused(field, Msg("The value is not valid.", "مقدار معتبر نیست."));
            if (EntityConstraints.Check(property, field, posted) is { } invalid) return invalid;   // SCRUM-373: the declared length and range
            EntityJson.SetValue(property, row, value);
        }
        return null;
    }

    /// <summary>The refusal of the first <c>unique</c> rule that another row already meets; null when none does.</summary>
    private static async Task<ActionOutcome?> TakenAsync(PEMSDbContext db, EntityRegistration entity, JsonObject p, object row, CancellationToken ct)
    {
        foreach (var rule in (p["unique"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var fields = EntityJson.Names(rule["fields"]);
            if (!await Call<Task<bool>>(typeof(EntityCreateAction), nameof(ExistsAsync), [entity.ClrType], db, row, fields, ct)) continue;
            var message = rule["message"]?.Deserialize<TranslatableText>(PemsJson.Options) ?? Msg("This already exists.", "این مورد از قبل وجود دارد.");
            return ActionOutcome.Refused(((JsonObject)p["map"]!).First(m => fields.Contains(EntityJson.Str(m.Value) ?? "")).Key, message);
        }
        return null;
    }

    private static Task<bool> ExistsAsync<T>(PEMSDbContext db, object row, IReadOnlyList<string> fields, CancellationToken ct) where T : class
    {
        var x = Expression.Parameter(typeof(T), "x");
        Expression Has(string name)
        {
            var property = typeof(T).GetProperty(name)!;
            var value = property.GetValue(row);
            if (property.PropertyType != typeof(string)) return Same(x, property, value);
            var stored = Expression.Coalesce(Expression.Property(x, property), Expression.Constant(""));
            return Expression.Equal(Expression.Call(stored, nameof(string.ToLower), Type.EmptyTypes), Expression.Constant((value as string ?? "").Trim().ToLowerInvariant()));
        }
        return db.Set<T>().AsNoTracking().AnyAsync(Where<T>(fields.Select(Has).Aggregate(Expression.AndAlso), x), ct);
    }

    protected override IReadOnlyList<DefinitionFieldError> Check(EntityRegistration entity, JsonObject p)
    {
        var errors = new List<DefinitionFieldError>();
        var map = p["map"] as JsonObject ?? [];
        if (map.Count == 0) errors.Add(Required("/map", "map is required: form field to property."));
        foreach (var (field, node) in map)
            if (EntityJson.Str(node) is var name && (!entity.Writable.Contains(name ?? "") || !Settable(entity, name!))) errors.Add(NotWritable("/map/" + field, $"'{name}' is not a writable property of {entity.Name}."));
        var mapped = map.Select(m => EntityJson.Str(m.Value) ?? "").ToHashSet(StringComparer.Ordinal);
        foreach (var name in EntityJson.Names(p["required"]).Where(r => !mapped.Contains(r))) errors.Add(NotWritable("/required", $"'{name}' is not a property of the map."));
        foreach (var (rule, at) in Objects(p["unique"], "/unique", "A unique rule is an object.", errors))
        {
            var fields = EntityJson.Names(rule["fields"]);
            if (!fields.Any(mapped.Contains) || fields.Any(f => entity.ClrType.GetProperty(f)?.IsSecret() != false)) errors.Add(UnknownField($"{at}/fields", $"fields are properties of {entity.Name}, one of them in the map."));
            DataSourceDefinitionKind.CheckLabel(rule["message"], $"{at}/message", errors);
        }
        if (p["redirect"] is { } redirect && (EntityJson.Str(redirect) is not { } path || !path.StartsWith('/') || path.StartsWith("//"))) errors.Add(new("/redirect", "invalid-redirect", "Def_Err_Redirect", "redirect is a path of this site."));
        return errors;
    }
}

/// <summary>Deletes the row of the form's <c>id</c>, unless a <c>deny</c> rule (<c>{ when, message }</c>: an expression over <c>row</c>, <c>values</c> and <c>user</c>) holds for it.</summary>
public sealed class EntityDeleteAction(IServiceScopeFactory scopes, EntityCatalog catalog) : EntityWriteAction(scopes, catalog, "entity.delete")
{
    protected override string? PermissionOf(EntityRegistration e) => e.DeletePermission;
    protected override IReadOnlyList<DefinitionFieldError> Check(EntityRegistration entity, JsonObject p) => EntityJson.CheckDeny(p["deny"], []);

    protected override async Task<ActionOutcome> RunAsync(PEMSDbContext db, EntityRegistration entity, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        var id = invocation.Values.GetValueOrDefault("id");
        var known = !string.IsNullOrWhiteSpace(id) && EntityJson.Convert(entity.ClrType.GetProperty(entity.KeyProperty)!.PropertyType, id) is not (null or EntityJson.NotConvertible);
        if (!known || await Call<Task<object?>>(typeof(EntityDeleteAction), nameof(FirstAsync), [entity.ClrType], db, entity.KeyProperty, id, ct) is not { } row)
            return ActionOutcome.Refused(Msg("The record no longer exists.", "رکورد دیگر وجود ندارد."));
        if (EntityJson.Denied(p["deny"], EntityJson.Row(row, entity), invocation.Values, invocation.UserName, invocation.Roles) is { } denied) return ActionOutcome.Refused(denied);
        db.Remove(row);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            return ActionOutcome.Refused(Msg("This record is in use and cannot be deleted.", "این رکورد در حال استفاده است و حذف نمی‌شود."));
        }
        return ActionOutcome.Done();
    }

    private static async Task<object?> FirstAsync<T>(PEMSDbContext db, string keyProperty, string id, CancellationToken ct) where T : class
        => await db.Set<T>().FirstOrDefaultAsync(EntityJson.KeyEquals<T>(keyProperty, id), ct);
}
