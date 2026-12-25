using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1398 (was <c>entity.createMany</c>, SCRUM-1152): <c>record.createMany</c> makes one record of a model for each row of one or more sources, so a snapshot of several lists into one child list
/// is one step: <c>{ "recordType": "shop.handover-item", "permission": "Shop.Prepare", "sources": [ { "recordType": "shop.permit", "where": { "state": "open" }, "map": { "handover": { "input": "id" },
/// "kind": { "value": "Permit" }, "reference": { "from": "id" }, "text": { "text": "{number} - {title}" } } }, { "lines": "notes", "map": { ... } } ] }</c> (<see cref="RecordCreateManySources"/>).
/// Each row gets the defaults, computed fields, rules and unique checks of record.create; all of them are written in one transaction (the steps' one, else its own). More rows than <c>limit</c>
/// refuse the whole step (no limit when left out). The user needs the write right of the model; the step's <c>permission</c> stands for the read of the sources. Returns <c>count</c>.
/// </summary>
public sealed class RecordCreateManyAction(IServiceScopeFactory scopes) : RecordWriteAction(scopes, "record.createMany"), IStepResultKeys
{
    public const int MaxSources = 10;

    protected override string? PermissionOf(RecordType t) => t.CreatePermission;
    protected override bool NeedsMap => false;
    protected override bool FindsRow => true;   // "permission": the right of the action the step belongs to

    public IReadOnlyCollection<string>? ReturnedKeys(JsonObject? parameters) => ["count"];

    private static IEnumerable<JsonObject> Sources(JsonObject p) => (p["sources"] as JsonArray ?? []).OfType<JsonObject>();

    public override IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = base.ValidateParameters(parameters).ToList();
        if (parameters is null) return errors;
        if (parameters["limit"] is { } limit && DefinitionChecks.WholeNumber(limit) is not >= 1) errors.Add(new("/limit", "out-of-range", "Def_Err_Range", "limit is a whole number of 1 or more."));
        if (parameters["sources"] is not JsonArray { Count: >= 1 and <= MaxSources } sources) errors.Add(new("/sources", "required", "Def_Err_Required", $"sources lists 1 to {MaxSources} sources {{ recordType, where, sort, limit, map }} or {{ lines, map }}."));
        else
            for (var i = 0; i < sources.Count; i++)
                if (sources[i] is JsonObject source) errors.AddRange(RecordCreateManySources.Check(source, $"/sources/{i}"));
                else errors.Add(new($"/sources/{i}", "wrong-type", "Def_Err_Type", "A source is an object { recordType, where, sort, limit, map } or { lines, map }."));
        return errors;
    }

    /// <summary>The mapped fields must be fields of the model the user may write, and every source readable.</summary>
    protected override async Task<GateResult> GateMoreAsync(IServiceProvider services, RecordType type, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        foreach (var source in Sources(p))
        {
            if (source["map"] is not JsonObject map || map.Any(m => type.Field(m.Key) is null)) return GateResult.Stop(NotSetUp());
            if (map.Any(m => !type.Field(m.Key)!.CanWrite(invocation.Roles))) return GateResult.Deny(ActionOutcome.Refused(Msg("You may not do this.", "اجازه‌ی انجام این کار را ندارید.")));
            if (RecordCreateManySources.IsLines(source)) continue;
            var gate = await RecordCreateManySources.GateAsync(services, source, EntityJson.Str(p[RecordAccess.Permission]), invocation.Roles, ct);
            if (gate.Refusal is not null) return gate;
        }
        return GateResult.Pass;
    }

    protected override async Task<ActionOutcome> RunAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        var cap = DefinitionChecks.WholeNumber(p["limit"]) ?? int.MaxValue;
        var rows = new List<Dictionary<string, object?>>();
        foreach (var source in Sources(p))
        {
            // one more than the room left tells "too many"
            var room = cap == int.MaxValue ? cap : cap - rows.Count + 1;
            var (found, unread) = await RowsOfAsync(services, db, type, p, source, invocation, Math.Min(DefinitionChecks.WholeNumber(source["limit"]) ?? int.MaxValue, room), ct);
            if (unread is not null) return unread;
            rows.AddRange(found);
            if (rows.Count > cap) return ActionOutcome.Refused(Msg($"More than {cap} rows would be created.", $"بیش از {cap} ردیف ساخته می‌شود."));
        }
        return await RecordTransaction.RunAsync(db, async () =>
        {
            var flow = await ModelFlows.ForAsync(services, type, ct);
            foreach (var row in rows)
                if (await RecordWrites.CreateRowAsync(services, db, type, row, invocation.UserName, invocation.Roles, null, flow, p, rollups: false, ct) is { } refused) return refused;
            await RecordWrites.RollupsAsync(services, db, type, rows, invocation.UserName, ct);   // once for all the rows
            return ActionOutcome.Done(null, null, new Dictionary<string, string?> { ["count"] = rows.Count.ToString(CultureInfo.InvariantCulture) });
        }, ct);
    }

    /// <summary>The new rows one source gives, or why it may not be read or a value of it does not fit.</summary>
    private static async Task<(List<Dictionary<string, object?>> Rows, ActionOutcome? Refused)> RowsOfAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject p, JsonObject source,
        ActionInvocation invocation, int take, CancellationToken ct)
    {
        var map = (JsonObject)source["map"]!;
        IEnumerable<Func<JsonObject, string?>> values;
        if (RecordCreateManySources.IsLines(source))
            values = RecordCreateManySources.Lines(invocation.Values.GetValueOrDefault(EntityJson.Str(source["lines"]) ?? "")).Take(take)
                .Select(line => (Func<JsonObject, string?>)(spec => RecordCreateManySources.Value(spec, new() { ["line"] = line }, null, invocation.Values)));
        else
        {
            var (read, refused) = await RecordCreateManySources.ReadAsync(services, db, source, EntityJson.Str(p[RecordAccess.Permission]), invocation, take, ct);
            if (read is null) return ([], refused);
            values = read.Rows.Select(row => (Func<JsonObject, string?>)(spec => RecordCreateManySources.Value(spec, row, read, invocation.Values)));
        }
        var rows = new List<Dictionary<string, object?>>();
        foreach (var valueOf in values)
        {
            var row = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var (name, spec) in map)
            {
                row[name] = RecordValues.Convert(type.Field(name)!, valueOf((JsonObject)spec!), invocation.UserName);
                if (row[name] is EntityJson.NotConvertible) return ([], ActionOutcome.Refused(Msg("The value is not valid.", "مقدار معتبر نیست.")));
            }
            rows.Add(row);
        }
        return (rows, null);
    }
}
