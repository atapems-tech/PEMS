using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;
using static PEMS.Web.Definitions.EntityChecks;
using static PEMS.Web.Definitions.EntityExpressions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1398: the writes of a table that has no model (roles, grants, separation policies): <c>entity.create</c>, <c>entity.delete</c> and <c>entity.toggle</c>. A table with a model is written by the
/// record handlers. The parameters: <c>entity</c>; <c>map</c> (form field to property), <c>required</c>, <c>defaults</c> (a literal, <c>"$now"</c> or <c>"$utcnow"</c>), <c>unique</c>
/// (<c>{ fields, message, symmetric, where }</c>: no other row has the same values, text compared without case; <c>symmetric</c> makes (A, B) and (B, A) one pair; <c>where</c> limits the rows compared)
/// and <c>redirect</c> (a path with <c>{Property}</c> of the new row) of a create; <c>property</c> (the yes/no property) of a toggle; <c>deny</c> (<c>{ when, message }</c>: an expression over <c>row</c>,
/// <c>values</c> and <c>user</c>) of all three. The form's <c>id</c> names the row of a delete and a toggle.
/// </summary>
public abstract class EntityWriteAction(IServiceScopeFactory scopes, EntityCatalog catalog, string key) : IActionHandler, IAccessGate<ActionInvocation>
{
    public string Key => key;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    protected abstract string? PermissionOf(EntityRegistration e);
    protected abstract Task<ActionOutcome> RunAsync(PEMSDbContext db, EntityRegistration entity, JsonObject p, ActionInvocation invocation, CancellationToken ct);
    protected abstract void Check(EntityRegistration entity, JsonObject p, List<DefinitionFieldError> errors);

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
    {
        if (catalog.Get(EntityJson.Str(parameters?["entity"])) is not { } entity) return [NoEntity(catalog)];
        var errors = EntityJson.CheckDeny(parameters!["deny"], []).ToList();
        Check(entity, parameters, errors);
        return errors;
    }

    /// <summary>Finds the row of the form's <c>id</c> and changes it with <paramref name="change"/>, unless a <c>deny</c> rule holds for it.</summary>
    protected static async Task<ActionOutcome> ChangeAsync(PEMSDbContext db, EntityRegistration entity, JsonObject p, ActionInvocation invocation, Action<object> change, CancellationToken ct)
    {
        if (await FindAsync(db, entity, invocation.Values.GetValueOrDefault("id"), ct) is not { } row) return ActionOutcome.Refused(Msg("The record no longer exists.", "رکورد دیگر وجود ندارد."));
        if (EntityJson.Denied(p["deny"], entity, row, invocation.Values, invocation.UserName, invocation.Roles) is { } denied) return ActionOutcome.Refused(denied);
        change(row);
        await db.SaveChangesAsync(ct);
        return ActionOutcome.Done();
    }

    /// <summary>The row of this key, tracked; null when there is none or the text is no key of the table.</summary>
    internal static async Task<object?> FindAsync(PEMSDbContext db, EntityRegistration entity, string? id, CancellationToken ct)
        => string.IsNullOrWhiteSpace(id) || EntityJson.Convert(entity.ClrType.GetProperty(entity.KeyProperty)!.PropertyType, id) is EntityJson.NotConvertible or null ? null
            : await Call<Task<object?>>(typeof(EntityWriteAction), nameof(FirstAsync), [entity.ClrType], db, entity.KeyProperty, id, ct);

    private static async Task<object?> FirstAsync<T>(PEMSDbContext db, string keyProperty, string id, CancellationToken ct) where T : class
        => await db.Set<T>().FirstOrDefaultAsync(EntityJson.KeyEquals<T>(keyProperty, id), ct);
}
