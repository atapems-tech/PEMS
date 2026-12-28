using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>
/// <c>record.post</c>, a quantity posting as an action (see the head of <see cref="RecordPosting"/>'s file). The action definition's own permission decides
/// who may post.
/// </summary>
public sealed class RecordPostAction(IServiceScopeFactory scopes) : DefinitionHandler(HandlerKey), IActionHandler, IAccessGate<ActionInvocation>
{
    public const string HandlerKey = "record.post";

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors) => RecordPosting.Check(parameters, "", errors, action: true);

    public Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct) => RecordAccess.MayReadAsync(scopes, invocation, ct);

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        if (invocation.Parameters is not { } spec) return ActionOutcome.NotSetUp;
        var db = services.GetRequiredService<PEMSDbContext>();
        RecordType? type = null;
        int? id = null;
        Dictionary<string, object?>? record = null;
        if (Str(spec["recordType"]) is { } key)
        {
            type = await services.GetRequiredService<RecordTypeRegistry>().GetAsync(key, ct);
            if (type is null) return ActionOutcome.NotSetUp;
            if (!await RecordAccess.CanReadAsync(services, type, invocation.Roles, ct)) return ActionOutcome.NotPermitted;
            type = await RecordRowAccess.BindAsync(services, type, invocation.Roles, ct);
            var notFound = type.NotFound();
            if (RecordLookups.Id(invocation.Values.GetValueOrDefault("id")) is not { } posted || posted <= 0) return notFound;
            if (!await RecordRowAccess.CanSeeAsync(db, type, posted, invocation.Roles, invocation.UserName, ct)) return notFound;
            record = await RecordFields.RowAsync(db, type, posted, ct);
            if (record is null) return notFound;
            id = posted;
        }
        // "ledger": the id of the last ledger row the posting wrote (none: no key), so a step after it can keep it on the record that was posted
        var ledgers = new List<int>();
        return await RecordTransaction.RunAsync(db, async () =>
        {
            if (await RecordPosting.RunAsync(services, db, spec, type, id, record, invocation, ct, ledgers) is { } refused) return refused;
            var returned = new Dictionary<string, string?>(StringComparer.Ordinal);
            if (id is { } done) returned["id"] = done.ToString(CultureInfo.InvariantCulture);
            if (ledgers.Count > 0) returned["ledger"] = ledgers[^1].ToString(CultureInfo.InvariantCulture);
            return ActionOutcome.Done(null, null, returned.Count > 0 ? returned : null);
        }, ct);
    }
}
