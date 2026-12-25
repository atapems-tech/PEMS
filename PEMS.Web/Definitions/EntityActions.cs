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

public sealed class EntityCreateAction(IServiceScopeFactory scopes, EntityCatalog catalog) : EntityWriteAction(scopes, catalog, "entity.create")
{
    protected override string? PermissionOf(EntityRegistration e) => e.CreatePermission;

    protected override async Task<ActionOutcome> RunAsync(PEMSDbContext db, EntityRegistration entity, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        var row = Activator.CreateInstance(entity.ClrType)!;
        if (Apply(entity, p, invocation, row) is { } invalid) return invalid;
        foreach (var (name, value) in p["defaults"] as JsonObject ?? [])
            if (entity.ClrType.GetProperty(name) is { } property) EntityJson.SetValue(property, row, EntityJson.Convert(property.PropertyType, value));
        if (EntityJson.Denied(p["deny"], entity, null, invocation.Values, invocation.UserName, invocation.Roles) is { } denied) return ActionOutcome.Refused(denied);
        if (await TakenAsync(db, entity, p, row, ct) is { } taken) return taken;
        entity.BeforeCreate?.Invoke(row);
        db.Add(row);
        await db.SaveChangesAsync(ct);
        // SCRUM-594: what the row has now (the new key included), for a following step or the redirect
        var saved = EntityJson.Row(row, entity).ToDictionary(v => v.Key, v => (string?)EntityJson.Show(v.Value), StringComparer.Ordinal);
        var redirect = saved.Aggregate(EntityJson.Str(p["redirect"]), (path, v) => path?.Replace("{" + v.Key + "}", Uri.EscapeDataString(v.Value ?? ""), StringComparison.Ordinal));
        return ActionOutcome.Done(null, redirect, saved);
    }

    /// <summary>Puts the mapped form values in the row; refuses the first that does not fit its property, or is required and empty, on its field.</summary>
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
            if (!await Call<Task<bool>>(typeof(EntityCreateAction), nameof(ExistsAsync), [entity.ClrType], db, row, rule, ct)) continue;
            var message = rule["message"]?.Deserialize<TranslatableText>(PemsJson.Options) ?? Msg("This already exists.", "این مورد از قبل وجود دارد.");
            return ActionOutcome.Refused(((JsonObject)p["map"]!).First(m => EntityJson.Names(rule["fields"]).Contains(EntityJson.Str(m.Value) ?? "")).Key, message);
        }
        return null;
    }

    private static Task<bool> ExistsAsync<T>(PEMSDbContext db, object row, JsonObject rule, CancellationToken ct) where T : class
    {
        var x = Expression.Parameter(typeof(T), "x");
        Expression Has(string column, string valueOf)
        {
            var (property, value) = (typeof(T).GetProperty(column)!, typeof(T).GetProperty(valueOf)!.GetValue(row));
            if (property.PropertyType != typeof(string)) return Same(x, property, value);
            var stored = Expression.Coalesce(Expression.Property(x, property), Expression.Constant(""));
            return Expression.Equal(Expression.Call(stored, nameof(string.ToLower), Type.EmptyTypes), Expression.Constant((value as string ?? "").Trim().ToLowerInvariant()));
        }
        var fields = EntityJson.Names(rule["fields"]);
        var same = fields.Select(f => Has(f, f)).Aggregate(Expression.AndAlso);
        if (On(rule["symmetric"])) same = Expression.OrElse(same, Expression.AndAlso(Has(fields[0], fields[1]), Has(fields[1], fields[0])));
        return db.Set<T>().AsNoTracking().AnyAsync(Where<T>(And(AllSame(x, rule["where"] as JsonObject ?? []), same), x), ct);
    }

    protected override void Check(EntityRegistration entity, JsonObject p, List<DefinitionFieldError> errors)
    {
        var map = p["map"] as JsonObject ?? [];
        if (map.Count == 0) errors.Add(Required("/map", "map is required: form field to property."));
        foreach (var (field, node) in map)
            if (EntityJson.Str(node) is var name && (!entity.Writable.Contains(name ?? "") || Settable(entity, name!) is null)) errors.Add(NotWritable("/map/" + field, $"'{name}' is not a writable property of {entity.Name}."));
        var mapped = map.Select(m => EntityJson.Str(m.Value) ?? "").ToHashSet(StringComparer.Ordinal);
        foreach (var name in EntityJson.Names(p["required"]).Where(r => !mapped.Contains(r))) errors.Add(NotWritable("/required", $"'{name}' is not a property of the map."));
        foreach (var (name, value) in p["defaults"] as JsonObject ?? [])
            if (Settable(entity, name) is not { } property) errors.Add(NotWritable("/defaults/" + name, $"'{name}' is not a settable property of {entity.Name}."));
            else if (EntityJson.Convert(property.PropertyType, value) is EntityJson.NotConvertible) errors.Add(Wrong("/defaults/" + name, $"The default of '{name}' does not fit its type."));
        foreach (var (rule, at) in Objects(p["unique"], "/unique", "A unique rule is an object.", errors))
        {
            var fields = EntityJson.Names(rule["fields"]);
            if (!fields.Any(mapped.Contains) || fields.Any(f => entity.ClrType.GetProperty(f)?.IsSecret() != false)) errors.Add(UnknownField($"{at}/fields", $"fields are properties of {entity.Name}, one of them in the map."));
            if (rule["symmetric"] is not null && fields.Count != 2) errors.Add(new($"{at}/symmetric", "wrong-fields", "Def_Err_Type", "symmetric needs exactly two fields."));
            CheckSame(rule["where"], $"{at}/where", entity, errors);
            DataSourceDefinitionKind.CheckLabel(rule["message"], $"{at}/message", errors);
        }
        if (p["redirect"] is { } redirect && (EntityJson.Str(redirect) is not { } path || !path.StartsWith('/') || path.StartsWith("//"))) errors.Add(new("/redirect", "invalid-redirect", "Def_Err_Redirect", "redirect is a path of this site."));
    }
}

public sealed class EntityDeleteAction(IServiceScopeFactory scopes, EntityCatalog catalog) : EntityWriteAction(scopes, catalog, "entity.delete")
{
    protected override string? PermissionOf(EntityRegistration e) => e.DeletePermission;
    protected override void Check(EntityRegistration entity, JsonObject p, List<DefinitionFieldError> errors) { }

    protected override async Task<ActionOutcome> RunAsync(PEMSDbContext db, EntityRegistration entity, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        try { return await ChangeAsync(db, entity, p, invocation, row => db.Remove(row), ct); }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            return ActionOutcome.Refused(Msg("This record is in use and cannot be deleted.", "این رکورد در حال استفاده است و حذف نمی‌شود."));
        }
    }
}

public sealed class EntityToggleAction(IServiceScopeFactory scopes, EntityCatalog catalog) : EntityWriteAction(scopes, catalog, "entity.toggle")
{
    protected override string? PermissionOf(EntityRegistration e) => e.EditPermission;

    protected override Task<ActionOutcome> RunAsync(PEMSDbContext db, EntityRegistration entity, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        var flag = entity.ClrType.GetProperty(EntityJson.Str(p["property"])!)!;
        return ChangeAsync(db, entity, p, invocation, row => flag.SetValue(row, !(bool)flag.GetValue(row)!), ct);
    }

    protected override void Check(EntityRegistration entity, JsonObject p, List<DefinitionFieldError> errors)
    {
        if (EntityJson.Str(p["property"]) is not { } name || !entity.Writable.Contains(name) || entity.ClrType.GetProperty(name)?.PropertyType != typeof(bool))
            errors.Add(NotWritable("/property", "property must be a writable bool property."));
    }
}
