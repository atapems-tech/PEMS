using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// SCRUM-1399: where a record stands in a flow. The flow of a record's own status keeps the place in the status field. A flow beside a record ("of": "shop.order" in place of "model") is an approval
// that runs next to the status: its place is the open task under its own address, so it has no column, no page and no right of its own. It is started, moved and stopped by the steps workflow.start,
// workflow.transition and workflow.cancel ("flow": "shop.order-approval"), and it may run again after its end.

/// <summary>The place of a record in its flow (see the file comment).</summary>
public static class FlowPlace
{
    /// <summary>The name a row holds the place of a flow beside the record under; no field of a type has it (a slug and a field name have no colon).</summary>
    public const string Name = "flow:status";

    /// <summary>The status field of a flow beside a record: read from its open task, written with it.</summary>
    public static readonly RecordField Field = new(Name, "status", null, false, 0, 0, false, false, null, null, null, null, null, null);

    private const string Hold = """
        UPDATE [admin].[workflow-task] SET [updated-at] = SYSUTCDATETIME(), [updated-by] = @p4 WHERE [module] = @p0 AND [model] = @p1 AND [record] = @p2 AND [status] = @p3 AND [closed-at] IS NULL;
        """;

    /// <summary>The record with its place in the flow; null when there is no such record.</summary>
    public static async Task<Dictionary<string, object?>?> RowAsync(PEMSDbContext db, RecordType type, int id, CancellationToken ct)
    {
        var row = await RecordFields.RowAsync(db, type, id, ct);
        if (row is not null && type.Beside is not null) row[Name] = (await ModelFlowActors.OpenTaskAsync(db, type, id, ct))?.Status;
        return row;
    }

    /// <summary>Holds the record for the caller's transaction, so of two starts of one flow at the same moment the second waits and finds it running.</summary>
    public static Task HoldAsync(PEMSDbContext db, RecordType type, int id, CancellationToken ct)
        => RecordDb.ScalarAsync(db, $"SELECT {RecordSql.Sys(type, "id")} FROM {RecordSql.Quoted(type.Key)} WITH (UPDLOCK) WHERE {RecordSql.Sys(type, "id")} = @p0;", [id], ct);

    /// <summary>
    /// Moves the record from <paramref name="stored"/>, the place that was read (null: none yet), to <paramref name="to"/>; false when it left that place meanwhile. Beside the record the open task is
    /// held for the caller's transaction, whose entry closes it.
    /// </summary>
    public static async Task<bool> MoveAsync(PEMSDbContext db, RecordType type, RecordField field, int id, string? stored, string to, string? userName, CancellationToken ct)
    {
        if (type.Beside is { } flow)
        {
            RecordSql.IsModelKey(flow, out var module, out var model);
            return await RecordDb.ExecuteAsync(db, Hold, [module, model, id, stored, userName], ct) > 0;
        }
        // SCRUM-1323 (G-WA): the status column as the table stores it (an adopted entity's own values), and only the stamp columns the table has
        var (column, storedTo) = ModelAdoptions.WriteColumn(type, field.Name, to);
        var parameters = new List<object?> { storedTo, PEMS.Application.Common.ActorName.Resolve(userName), id };
        var still = stored is null ? $"{RecordSql.Column(type, field.Name)} IS NULL" : $"{RecordSql.Column(type, field.Name)} = @p3";
        if (stored is not null) parameters.Add(stored);
        return await RecordAudit.UpdateAsync(db, type, $"{column} = @p0{ModelAdoptions.Stamp(type, "@p1")}", $"{RecordSql.Sys(type, "id")} = @p2 AND {still}", parameters,   // SCRUM-1250: with its audit row
            new Dictionary<string, object?>(StringComparer.Ordinal) { [field.Name] = to }, userName, ct) > 0;
    }

    /// <summary>The key of the record type or model a flow stands beside; null for the flow of a status.</summary>
    public static string? Parent(string? payloadJson) => payloadJson is null ? null : EntityJson.Str((JsonNode.Parse(payloadJson) as JsonObject)?["of"]);

    /// <summary>The record type <paramref name="flowKey"/> moves: the type it stands beside, the model of its address, or the record type whose status field names it; null when none is published.</summary>
    public static async Task<RecordType?> TypeAsync(RecordTypeRegistry registry, string flowKey, string? payloadJson, CancellationToken ct)
    {
        if (Parent(payloadJson) is { } parent) return await registry.GetAsync(parent, ct) is { } beside ? beside with { Beside = flowKey } : null;
        return await registry.GetAsync(flowKey, ct) ?? (await registry.AllAsync(ct)).FirstOrDefault(t => t.FlowKey == flowKey);
    }

    /// <summary>Every type with a flow it runs by: the models and record types with one for their status, and once more for each flow beside them.</summary>
    public static async Task<IReadOnlyList<(RecordType Type, ModelFlow Flow)>> AllAsync(IServiceProvider services, CancellationToken ct)
    {
        var registry = services.GetRequiredService<RecordTypeRegistry>();
        var found = new List<(RecordType, ModelFlow)>();
        foreach (var type in (await registry.ModelsAsync(ct)).Concat(await registry.AllAsync(ct)))
            if (await ModelFlows.ForAsync(services, type, ct) is { } flow) found.Add((type, flow));
        foreach (var published in await services.GetRequiredService<IDefinitionStore>().ListPublishedAsync(SlugKinds.Workflow, "core", ct))
            if (Parent(published.PayloadJson) is not null && ModelFlow.Parse(published.Key, published.PayloadJson) is { } beside && await TypeAsync(registry, published.Key, published.PayloadJson, ct) is { } type)
                found.Add((type, beside));
        return found;
    }

    /// <summary>The record type a step names (<c>recordType</c>), read for the flow beside it when the step names one (<c>flow</c>); null when either is unknown.</summary>
    public static async Task<RecordType?> NamedAsync(IServiceProvider services, string? recordType, string? flow, CancellationToken ct)
        => await services.GetRequiredService<RecordTypeRegistry>().GetAsync(recordType, ct) is { } type ? await NamedAsync(services, type, flow, ct) : null;

    /// <summary>The same for a type that was read already; it keeps what it is bound to.</summary>
    public static async Task<RecordType?> NamedAsync(IServiceProvider services, RecordType type, string? flow, CancellationToken ct)
    {
        if (flow is null || flow == type.FlowKey) return type;
        var beside = type with { Beside = flow };
        return await ModelFlows.ForAsync(services, beside, ct) is { } found && found.Of is { } of && of == type.Key ? beside : null;
    }
}
