using System.Linq.Expressions;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>
/// The write handlers of the entity layer: <c>entity.create</c>, <c>entity.update</c>, <c>entity.delete</c> and <c>entity.toggle</c> share one parameter vocabulary:
/// <c>entity</c>; <c>map</c> (form field to property, create and update); <c>required</c>; <c>defaults</c> (create; a literal, <c>"$now"</c>, <c>"$utcnow"</c> or a signed-in user value, <c>"$user.employeeId"</c>, <c>"$user.id"</c> or <c>"$user.name"</c>);
/// <c>transform</c> (create and update, SCRUM-1064: property to an ordered list of steps that run after <c>map</c> and before <c>required</c> and every rule; the kind <c>default</c> sets <c>value</c>, a literal or
/// one of the values <c>defaults</c> takes, when the property is blank, with <c>blankBelow</c> a number below it is blank too; a transformed property is required on its value after the steps; SCRUM-1083: <c>compute</c> sets the value of an <c>expression</c> over <c>row</c>, <c>values</c> and
/// <c>user</c>, and <c>copyFrom</c> copies <c>property</c> of a related registered <c>entity</c> picked by the id in the form field <c>key</c> (or by the id a nested source gives), read with that entity's own rights;
/// with <c>whenBlank</c> either sets only a blank property); <c>unique</c> (<c>{ fields, message, ignoreEmpty, symmetric, where }</c>: no other row
/// may have the same values, text compared without case, an empty value skipped when <c>ignoreEmpty</c>; <c>symmetric</c> with two fields makes (A, B) and (B, A) the same pair; <c>where</c> limits the rows compared, e.g. only active ones); <c>deny</c> (<c>{ when, message }</c>: an expression over <c>row</c> (the current row), <c>values</c> and
/// <c>user</c>; the first that holds refuses); <c>property</c> (toggle: the bool property); <c>deactivate</c> (delete: a bool property set to false instead of removing the row); <c>redirect</c> (create: a path with
/// <c>{Property}</c> placeholders of the new row); <c>validate</c> (create and update, SCRUM-774: <c>{ model, action, args }</c>, a <c>[PemsOperation]</c> that runs before the write with the form values, usually
/// the validation of the service that owns the rule; a refusal shows the service message and nothing is written). The values of the form carry <c>id</c> for update, delete and toggle.
/// </summary>
public abstract partial class EntityWriteAction(IServiceScopeFactory scopes, EntityCatalog catalog, string key) : IActionHandler, IAccessGate<ActionInvocation>
{
    public string Key => key;
    public IReadOnlyCollection<string>? AllowedRoles => null;
    protected IServiceScopeFactory Scopes => scopes;
    protected EntityCatalog Catalog => catalog;

    protected abstract string? PermissionOf(EntityRegistration e);
    protected virtual bool NeedsMap => true;

    protected static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));
    protected static ActionOutcome NotSetUp() => ActionOutcome.Refused(Msg("The action is not set up.", "کنش درست تنظیم نشده است."));
    protected static ActionOutcome NotAllowed() => ActionOutcome.Refused(Msg("You may not do this.", "اجازه‌ی انجام این کار را ندارید."));
    protected static ActionOutcome NotFound() => ActionOutcome.Refused(Msg("The record no longer exists.", "رکورد دیگر وجود ندارد."));

    // ------------------------------------------------------------------ the gate and the run

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var (entity, gate) = await GateAsync(scope.ServiceProvider, invocation, ct);
        if (gate.Refusal is { } refused) return refused;
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        return await RunAsync(db, entity!, invocation.Parameters!, invocation, ct);
    }

    /// <summary>SCRUM-1283: the gate of the run (<see cref="IAccessGate{TRequest}"/>): the same decision <see cref="ExecuteAsync"/> takes before it writes.</summary>
    public async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        return !(await GateAsync(scope.ServiceProvider, invocation, ct)).Gate.Denied;
    }

    /// <summary>SCRUM-1283: the checks before the run, no row read: the entity of the parameters (else not set up), its write roles and the permission of the verb (else denied), then <see cref="GateMoreAsync"/>.</summary>
    private async Task<(EntityRegistration? Entity, GateResult Gate)> GateAsync(IServiceProvider services, ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters;
        if (catalog.Get(EntityJson.Str(p?["entity"])) is not { } entity) return (null, GateResult.Stop(NotSetUp()));
        // SCRUM-1250 (wave 2c): "permission": the write right of a step that belongs to another module's form is that module's permission (the form's own right), not the entity's write roles and permission
        var mayWrite = EntityJson.Str(p?["permission"]) is { Length: > 0 } named
            ? await services.GetRequiredService<IDefinitionAccess>().CanOpenAsync(named, invocation.Roles, ct)
            : await EntityAccess.CanWriteAsync(services, entity, PermissionOf(entity), invocation.Roles, ct);
        return mayWrite ? (entity, await GateMoreAsync(services, entity, p!, invocation, ct)) : (null, GateResult.Deny(NotAllowed()));
    }

    /// <summary>SCRUM-1283: a verb's own rights checks before its run, no row read (the source entities of createMany); <see cref="GateResult.Pass"/> by default.</summary>
    protected virtual Task<GateResult> GateMoreAsync(IServiceProvider services, EntityRegistration entity, JsonObject p, ActionInvocation invocation, CancellationToken ct) => Task.FromResult(GateResult.Pass);

    protected abstract Task<ActionOutcome> RunAsync(PEMSDbContext db, EntityRegistration entity, JsonObject p, ActionInvocation invocation, CancellationToken ct);

    // ------------------------------------------------------------------ the row and its owner

    /// <summary>The row of the form's <c>id</c>, tracked; null when there is none or (SCRUM-1154) it is outside the rows the user may write.</summary>
    protected async Task<object?> FindAsync(PEMSDbContext db, EntityRegistration entity, ActionInvocation invocation, CancellationToken ct)
    {
        var id = invocation.Values.GetValueOrDefault("id");
        if (string.IsNullOrWhiteSpace(id)) return null;
        LambdaExpression? visible = null;
        var purpose = EntityJson.Str(invocation.Parameters?["rows"]);   // SCRUM-1184: the named write gate of this action, in addition to the entity's scope
        if (entity.RowScope is not null || purpose is not null)
        {
            using var scope = ActionScope.Open(scopes);
            visible = await EntityRows.VisibleAsync(scope.ServiceProvider, db, entity, invocation.Roles, invocation.UserName, ct, forWrite: true, catalog: catalog, purpose: purpose);
        }
        return await EntityRows.FindAsync(db, entity, id, visible, ct, tracked: true);
    }

    /// <summary>SCRUM-1154: whether the user holds a bypass permission of the entity's row scope (false without a scope).</summary>
    protected async Task<bool> BypassesAsync(EntityRegistration entity, ActionInvocation invocation, CancellationToken ct)
    {
        if (entity.RowScope is not { } rowScope) return false;
        using var scope = ActionScope.Open(scopes);
        return await EntityRows.BypassesAsync(scope.ServiceProvider, rowScope, invocation.Roles, ct);
    }

    /// <summary>
    /// SCRUM-1154: the owners of a new row (the stamped owner rules). A user without the bypass permission always gets the user's own id; the bypass keeps the value the form or the defaults gave
    /// (none: a shared row when the rule shares empty rows, else the user's id). Null = it may be written, else the refusal (no id for the user: nothing is written).
    /// </summary>
    protected async Task<ActionOutcome?> StampAsync(PEMSDbContext db, EntityRegistration entity, object row, ActionInvocation invocation, CancellationToken ct)
    {
        if (entity.RowScope is not { } scope || !scope.Stamped.Any()) return null;
        var bypass = await BypassesAsync(entity, invocation, ct);
        var user = await EntityUser.OfAsync(db, invocation.UserName, ct);
        foreach (var rule in scope.Stamped)
        {
            var pi = entity.ClrType.GetProperty(rule.Property)!;
            if (bypass && (pi.GetValue(row) is not (null or 0 or "") || rule.SharedWhenEmpty)) continue;
            if (user.Of(rule.Key) is not int id) return NotAllowed();
            pi.SetValue(row, id);
        }
        return null;
    }

    // ------------------------------------------------------------------ what a later step may read

    /// <summary>SCRUM-1164: the readable values of a row as text, taken before a change is applied.</summary>
    protected static Dictionary<string, string?> Snapshot(EntityRegistration entity, object row)
        => entity.Readable.ToDictionary(name => name, name => (string?)EntityJson.Show(entity.ClrType.GetProperty(name)!.GetValue(row)), StringComparer.Ordinal);

    /// <summary>
    /// SCRUM-1164: what an update or a toggle returns to a later step of <c>action.steps</c>: <c>before.X</c> (the row as it was) and <c>after.X</c> (as it was saved) for every readable property X,
    /// so a step can write a history row with the old and the new status (<c>step:upd.before.Status</c>) without trusting a posted value. Nothing else of the row is exposed.
    /// </summary>
    protected static Dictionary<string, string?> BeforeAndAfter(EntityRegistration entity, Dictionary<string, string?> before, object row)
    {
        var returned = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (name, value) in before) returned["before." + name] = value;
        foreach (var (name, value) in Snapshot(entity, row)) returned["after." + name] = value;
        return returned;
    }

    /// <summary>SCRUM-1164: the keys <see cref="BeforeAndAfter"/> can return for the entity of the parameters (null when it is unknown: the parameter check reports that).</summary>
    protected IReadOnlyCollection<string>? BeforeAndAfterKeys(JsonObject? parameters)
        => catalog.Get(EntityJson.Str(parameters?["entity"]))?.Readable.SelectMany(name => new[] { "before." + name, "after." + name }).ToHashSet(StringComparer.Ordinal);
}
