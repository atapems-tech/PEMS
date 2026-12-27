using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>
/// the base of the rank handlers (<c>{ "recordType": "m.x", "field": "rank" }</c>, the edit permission of the model as a record write): the row (gone or not
/// visible: "no longer exists"), then the gate in the row's scope (<see cref="RecordRanks.Gate"/>: the edit permission, checked before the run, and the field's
/// <c>exists</c> membership asked for that row), then the pure step, then the writes of the ranks in one transaction.
/// </summary>
public abstract class RankAction(IServiceScopeFactory scopes, string key) : RecordWriteAction(scopes, key)
{
    protected override string? PermissionOf(RecordType t) => t.EditPermission;
    protected override bool NeedsMap => false;

    public override IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = base.ValidateParameters(parameters).ToList();
        if (!Slug.IsValid(Str(parameters?["field"]))) errors.Required("/field", "field is the slug of the rank field (a decimal field with rank).");
        return errors;
    }

    /// <summary>The rank field of the parameters and its rule, or null when the model has no such rank field (not set up).</summary>
    protected static (RecordField Field, RankSpec Spec)? RankOf(RecordType type, JsonObject p)
        => type.Fields.FirstOrDefault(f => f.Name == Str(p["field"])) is { Rank: { } spec } field ? (field, spec) : null;

    protected static ActionOutcome Refusal(RankRefusal refusal) => ActionOutcome.Refused(refusal.Message);

    private static string Column(RecordType type, string name) => RecordSql.Column(type, name);

    /// <summary>
    /// The rows of one or more scopes as ranked rows: those whose scope fields hold <paramref name="scopes"/>' values (each a row's scope values), plus the
    /// rows of <paramref name="ids"/>.
    /// </summary>
    protected static async Task<List<RankedRow>> RowsAsync(PEMSDbContext db, RecordType type, RecordField field, RankSpec spec,
        IEnumerable<IReadOnlyDictionary<string, object?>> scopeRows,
        IReadOnlyCollection<int> ids, CancellationToken ct)
    {
        var parameters = new List<object?>();
        var any = new List<string>();
        foreach (var scope in scopeRows)
        {
            var held = spec.Scope.Select(s => RecordDb.Holds(Column(type, s), scope.GetValueOrDefault(s), parameters)).ToList();
            any.Add(held.Count == 0 ? "1 = 1" : "(" + string.Join(" AND ", held) + ")");
        }
        foreach (var id in ids) any.Add($"{RecordSql.Column(type, "id")} = {RecordDb.Param(parameters, id)}");
        if (any.Count == 0) return [];
        var names = new List<string> { "id", "rank", "active" };
        names.AddRange(spec.Scope);
        var active = spec.Active is { } a ? Column(type, a) : "1";
        var sql = $"SELECT {RecordSql.Column(type, "id")}, {Column(type, field.Name)}, {active}{string.Concat(spec.Scope.Select(s => ", " + Column(type, s)))} "
            + $"FROM {RecordSql.Quoted(type.Key)} WHERE {string.Join(" OR ", any)};";
        var rows = await RecordDb.RowsAsync(db, sql, parameters, names, ct);
        return rows.Select(r => new RankedRow(RecordDb.IdOf(r), r["rank"] is null ? 0m : Convert.ToDecimal(r["rank"], CultureInfo.InvariantCulture),
            r["active"] is null || Convert.ToBoolean(r["active"], CultureInfo.InvariantCulture), RecordRanks.ScopeOf(spec, r))).ToList();
    }

    /// <summary>
    /// The gate of the row <paramref name="id"/>'s scope: the edit permission was checked before the run; the field's <c>exists</c> membership is the A10
    /// condition on that row (a member row that matches the row's scope, names the user and holds the where). Without a gate the edit permission alone decides.
    /// </summary>
    protected static async Task<bool> MayRankAsync(PEMSDbContext db, RecordType type, RankSpec spec, int id, string? userName, CancellationToken ct)
    {
        if (spec.Gate is null && spec.GateName is null) return true;
        var parameters = new List<object?> { id };
        string Param(object? value) => RecordDb.Param(parameters, value);
        // a named gate is the model's own gate SQL (the type is bound to the user by the action's gate), the same the actions and the grid columns ask
        var condition = spec.GateName is { } named ? RecordGates.Sql(type, named, userName, Param)
            : RecordRowAccess.ExistsCondition(type, spec.Gate!["exists"] as JsonObject, userName, Param);
        var found = await RecordDb.CountAsync(db, 
            $"SELECT COUNT(*) FROM {RecordSql.Quoted(type.Key)} WHERE {RecordSql.Column(type, "id")} = @p0 AND {condition};",
            parameters, ct) > 0;
        return spec.GateName is not null ? found : RecordRanks.Gate(true, spec, _ => found);
    }

    /// <summary>The new ranks, in one transaction (with the stamps of the change).</summary>
    protected static async Task WriteAsync(PEMSDbContext db, RecordType type, RecordField field, IReadOnlyList<RankWrite> writes, string? userName,
        CancellationToken ct)
    {
        if (writes.Count == 0) return;
        await RecordTransaction.RunAsync(db, async () =>
        {
            foreach (var write in writes)
                await RecordAudit.UpdateAsync(db, type, $"{Column(type, field.Name)} = @p0{ModelAdoptions.Stamp(type, "@p1")}",
                    $"{RecordSql.Column(type, "id")} = @p2",
                    [write.Rank, PEMS.Application.Common.ActorName.Resolve(userName), write.Id],
                        new Dictionary<string, object?>(StringComparer.Ordinal) { [field.Name] = write.Rank }, userName, ct);
            return true;
        }, _ => true, ct);
    }

    /// <summary>The row of the posted id, when it exists and the user may see it.</summary>
    protected static async Task<(int Id, Dictionary<string, object?> Row)?> VisibleAsync(PEMSDbContext db, RecordType type, ActionInvocation invocation,
        CancellationToken ct)
        => Id(invocation) is { } id && await RecordFields.RowAsync(db, type, id, ct) is { } row
            && await RecordRowAccess.CanSeeAsync(db, type, id, invocation.Roles, invocation.UserName, ct)
            ? (id, row) : null;
}

/// <summary><c>rank.up</c>, one place up in the active rows of the row's scope (posts <c>{ id }</c>; MoveRankAsync).</summary>
public sealed class RankUpAction(IServiceScopeFactory scopes) : RankStepAction(scopes, HandlerKey, up: true)
{
    public const string HandlerKey = "rank.up";
}

/// <summary><c>rank.down</c>, one place down; see <see cref="RankUpAction"/>.</summary>
public sealed class RankDownAction(IServiceScopeFactory scopes) : RankStepAction(scopes, HandlerKey, up: false)
{
    public const string HandlerKey = "rank.down";
}

/// <summary>The step of <see cref="RankUpAction"/> and <see cref="RankDownAction"/>.</summary>
public abstract class RankStepAction(IServiceScopeFactory scopes, string key, bool up) : RankAction(scopes, key)
{
    protected override async Task<ActionOutcome> RunAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject p,
        ActionInvocation invocation, CancellationToken ct)
    {
        if (RankOf(type, p) is not { } rank) return ActionOutcome.NotSetUp;
        var (field, spec) = rank;
        if (await VisibleAsync(db, type, invocation, ct) is not { } visible) return type.NotFound();
        var (id, row) = visible;
        var may = await MayRankAsync(db, type, spec, id, invocation.UserName, ct);
        var rows = may ? await RowsAsync(db, type, field, spec, [row], [], ct) : new List<RankedRow>();
        var outcome = up ? RecordRanks.Up(may, rows, id) : RecordRanks.Down(may, rows, id);
        if (outcome.Refusal is { } refused) return Refusal(refused);
        await WriteAsync(db, type, field, outcome.Writes, invocation.UserName, ct);
        return ActionOutcome.Done();
    }
}

/// <summary><c>rank.reorder</c>, the given rows in the given order inside their own slots (posts <c>{ ids: [..] }</c>, a JSON list or a comma list;
/// ReorderAsync).</summary>
public sealed class RankReorderAction(IServiceScopeFactory scopes) : RankAction(scopes, HandlerKey)
{
    public const string HandlerKey = "rank.reorder";

    /// <summary>The posted ids in order; null when one is not a whole number above 0 (a stale list).</summary>
    public static IReadOnlyList<int>? Ids(string? posted)
    {
        var parts = (posted ?? "").Trim().TrimStart('[').TrimEnd(']').Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var ids = new List<int>();
        foreach (var part in parts)
            if (RecordLookups.Id(part.Trim('"')) is { } id && id > 0) ids.Add(id);
            else return null;
        return ids;
    }

    protected override async Task<ActionOutcome> RunAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject p,
        ActionInvocation invocation, CancellationToken ct)
    {
        if (RankOf(type, p) is not { } rank) return ActionOutcome.NotSetUp;
        var (field, spec) = rank;
        var ids = Ids(invocation.Values.GetValueOrDefault("ids"));
        if (ids is null || ids.Count is 0 or > RecordRanks.MaxReorder) return Refusal(RecordRanks.Reorder(true, [], []).Refusal!);   // stale, before any read
        // every given row must be one the user sees; one that is gone or hidden makes the list stale
        foreach (var id in ids.Distinct())
            if (!await RecordRowAccess.CanSeeAsync(db, type, id, invocation.Roles, invocation.UserName, ct))
                return Refusal(RecordRanks.Reorder(true, [], []).Refusal!);
        var rows = await RowsAsync(db, type, field, spec, [], ids.Distinct().ToList(), ct);
        var may = await MayRankAsync(db, type, spec, ids[0], invocation.UserName, ct);   // the rows are of one scope (else stale): its gate is the first row's
        var outcome = RecordRanks.Reorder(may, rows, ids);
        if (outcome.Refusal is { } refused) return Refusal(refused);
        await WriteAsync(db, type, field, outcome.Writes, invocation.UserName, ct);
        return ActionOutcome.Done();
    }
}

/// <summary>
/// <c>rank.set-scope</c>, a row moved to another value of a scope field (<c>{ "scope": "sprint" }</c>; posts <c>{ id, sprint }</c>; SetSprintAsync): the gate
/// and an active row, then the field's <c>scopeTargets</c> rule over the target row, then the same value is a no-op; otherwise the row goes last in the new
/// scope, written through the record write (<see cref="RecordWrites.UpdateAsync"/>: rules, rollups).
/// </summary>
public sealed class RankSetScopeAction(IServiceScopeFactory scopes) : RankAction(scopes, HandlerKey)
{
    public const string HandlerKey = "rank.set-scope";

    public override IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = base.ValidateParameters(parameters).ToList();
        if (!Slug.IsValid(Str(parameters?["scope"]))) errors.Required("/scope", "scope is the slug of the scope field the row moves in (sprint).");
        return errors;
    }

    protected override async Task<ActionOutcome> RunAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject p,
        ActionInvocation invocation, CancellationToken ct)
    {
        if (RankOf(type, p) is not { } rank || Str(p["scope"]) is not { } scopeName || !rank.Spec.Scope.Contains(scopeName)
            || RecordFields.Of(type, scopeName) is not { } scopeField) return ActionOutcome.NotSetUp;
        var (field, spec) = rank;
        if (await VisibleAsync(db, type, invocation, ct) is not { } visible) return type.NotFound();
        var (id, row) = visible;
        var posted = invocation.Values.GetValueOrDefault(scopeName);
        var value = string.IsNullOrWhiteSpace(posted) || posted == "0" ? null : RecordValues.Convert(scopeField, posted, invocation.UserName);
        if (value is EntityJson.NotConvertible) return ActionOutcome.Refused(scopeName, RefusalTexts.NotValid);
        var moved = new Dictionary<string, object?>(row, StringComparer.Ordinal) { [scopeName] = value };
        var may = await MayRankAsync(db, type, spec, id, invocation.UserName, ct);
        var target = spec.Targets.GetValueOrDefault(scopeName);
        Dictionary<string, object?>? targetRow = null;
        if (target is not null && value is not null && scopeField.Target is { } targetKey
            && await services.GetRequiredService<RecordTypeRegistry>().GetAsync(targetKey, ct) is { } targetType && RecordLookups.Id(value) is { } targetId)
            targetRow = await RecordFields.RowAsync(db, targetType, targetId, ct);
        var rows = may ? await RowsAsync(db, type, field, spec, [moved], [id], ct) : new List<RankedRow>();
        var outcome = RecordRanks.MoveScope(may, rows, id, RecordRanks.ScopeOf(spec, moved), RecordRanks.TargetHolds(target, value, targetRow, row), target);
        if (outcome.Refusal is { } refused) return Refusal(refused);
        if (outcome.Writes.Count == 0) return ActionOutcome.Done();
        var changes = new Dictionary<string, object?>(StringComparer.Ordinal) { [scopeName] = value, [field.Name] = outcome.Writes[0].Rank };
        return await RecordWrites.UpdateAsync(services, db, type, id, row, changes, invocation.UserName, ct, p) ?? ActionOutcome.Done();
    }
}
