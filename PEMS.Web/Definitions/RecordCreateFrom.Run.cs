using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// the run of record.createFrom: the parent, the template rows, then one child for each of them in one transaction
public sealed partial class RecordCreateFromAction
{
    protected override async Task<ActionOutcome> RunAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject p,
        ActionInvocation invocation, CancellationToken ct)
    {
        // the gate (GateMoreAsync) has checked the source, the map and the rights
        var source = (JsonObject)p["source"]!;
        var sourceType = (await services.GetRequiredService<RecordTypeRegistry>().GetAsync(Str(source["recordType"]), ct))!;
        // bound to the reader (a rule for a permission lets no row of an unbound type through), or under the permission the source names
        if (await RecordAccess.RowsForAsync(services, sourceType, Str(source[RecordAccess.Permission]), invocation.Roles, ct) is not { } readable)
            return ActionOutcome.NotSetUp;

        object? parentId = null;
        if (Str(p["parent"]) is { } parentName)
        {
            if (type.Field(parentName) is not { Type: "lookup" } parentField) return ActionOutcome.NotSetUp;
            var posted = invocation.Values.GetValueOrDefault("parentId") ?? invocation.Values.GetValueOrDefault("id");
            parentId = RecordValues.Convert(parentField, posted, invocation.UserName);
            if (parentId is null or EntityJson.NotConvertible)
                return ActionOutcome.Refused(Msg("The parent record is missing.", "رکورد اصلی مشخص نیست."));
        }
        var (rows, refused) = await TemplateRowsAsync(services, db, readable, p, invocation, ct);
        if (refused is not null) return refused;
        return await RecordTransaction.RunAsync(db, () => CreateAllAsync(services, db, type, p, rows, parentId, invocation, ct), ct);
    }

    /// <summary>
    /// The template rows: active only, the fixed where, the match on the step's values, in the source's order and with the labels of its lookups.
    /// </summary>
    private static async Task<(List<Dictionary<string, object?>> Rows, ActionOutcome? Refused)> TemplateRowsAsync(IServiceProvider services, PEMSDbContext db,
        RecordType type, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        var source = (JsonObject)p["source"]!;
        var parameters = new List<object?>();
        var filter = new RecordFilter(type, parameters);
        RecordRowAccess.Apply(filter, type, invocation.Roles, invocation.UserName);
        filter.Add(RecordSql.Sys(type, "isActive") + " = 1");
        // the where is prepared, so it may hold a value of the step (param:name), exists / notExists and paths
        await filter.WhereAsync(services, source["where"] as JsonObject, key => invocation.Values.GetValueOrDefault(key), invocation.UserName, ct);
        foreach (var (name, valueName) in source["match"] as JsonObject ?? [])
        {
            var value = RecordValues.Convert(RecordFields.Of(type, name)!, invocation.Values.GetValueOrDefault(Str(valueName) ?? ""), invocation.UserName);
            if (value is EntityJson.NotConvertible)
                return ([], ActionOutcome.Refused(Msg(
                    "The value that selects the template rows is not valid.", "مقداری که ردیف‌های الگو را انتخاب می‌کند معتبر نیست.")));
            filter.Add(RecordSql.Column(type, name) + (value is null ? " IS NULL" : " = " + filter.Param(value)));
        }
        // a step that works its rows out reads every field of the source (its expressions name them), else only the mapped ones
        var names = RecordCreateFromValues.Has(p) ? type.Fields.Select(f => f.Name).Prepend("id").ToList()
            : ((JsonObject)p["map"]!).Select(m => m.Key).Distinct(StringComparer.Ordinal).ToList();
        var limit = Limit(p);
        var id = RecordSql.Sys(type, "id");
        var order = Str(source["order"]) is { } o ? RecordSql.Column(type, o) + ", " + id : id;
        var columns = string.Join(", ", names.Select(n => n == "id" ? id : RecordSql.Column(type, n)));
        var sql = $"SELECT TOP ({(limit + 1).ToString(CultureInfo.InvariantCulture)}) {columns} "
            + $"FROM {RecordSql.Quoted(type.Key)}{filter.Sql} ORDER BY {order};";
        var rows = await RecordDb.RowsAsync(db, sql, parameters, names, ct);
        if (rows.Count > limit)
            return ([], ActionOutcome.Refused(Msg($"The template has more than {limit} rows.", $"الگو بیش از {limit} ردیف دارد.")));
        if (rows.Count == 0 && RecordCreateFromValues.EmptyText(p) is { } empty) return ([], ActionOutcome.Refused(empty));
        if (source[RecordCreateFromValues.Lookups] is JsonArray lookups)
            await RecordLookups.ApplyAsync(services, db, type, rows, lookups.ToJsonString(), invocation.Roles, invocation.UserName, invocation.Culture, ct);
        return (rows, null);
    }

    /// <summary>One child for each template row, by the steps of record.create (no gate: createFrom has no deny); the first refusal stops them all.</summary>
    private static async Task<ActionOutcome> CreateAllAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject p,
        List<Dictionary<string, object?>> rows, object? parentId, ActionInvocation invocation, CancellationToken ct)
    {
        var map = (JsonObject)p["map"]!;
        var written = new List<IReadOnlyDictionary<string, object?>>();
        var flow = await ModelFlows.ForAsync(services, type, ct);   // a model with a workflow starts each row in its initial status
        foreach (var source in rows)
        {
            var row = new Dictionary<string, object?>(StringComparer.Ordinal);
            if (MapRow(type, map, source, invocation.UserName, row) is { } bad)
                return ActionOutcome.Refused(Msg($"The template value '{bad}' does not fit the record.", $"مقدار «{bad}» الگو با رکورد جور نیست."));
            if (RecordCreateFromValues.Work(type, p, source, invocation.Values, invocation.UserName, row, Clock.Now) is { } unworked)
                return ActionOutcome.Refused(Msg(
                    $"The value of '{unworked}' could not be worked out for the record.", $"مقدار «{unworked}» برای رکورد قابل محاسبه نبود."));
            if (Str(p["parent"]) is { } parent) row[parent] = parentId;
            var refused = await RecordWrites.CreateRowAsync(services, db, type, row, invocation.UserName, invocation.Roles, null, flow, p, rollups: false, ct);
            if (refused is not null) return refused;
            written.Add(row);
        }
        await RecordWrites.RollupsAsync(services, db, type, written, invocation.UserName, ct);   // once for all the rows, inside the transaction
        return ActionOutcome.Done(null, null, new Dictionary<string, string?> { ["count"] = rows.Count.ToString(CultureInfo.InvariantCulture) });
    }
}
