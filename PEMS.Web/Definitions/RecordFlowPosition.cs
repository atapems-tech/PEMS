using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>Where a record stands in the flow of its model: the slug of its open step (null: none is open), the title of that step, whether it started in the
/// flow (not a record carried over without a start) and whether the flow still runs.</summary>
public sealed record RecordPosition(string? Status, string? Stage, bool Started, bool Running);

/// <summary>Reads <see cref="RecordPosition"/>; null for a model without a flow.</summary>
public interface IRecordFlowPosition
{
    Task<RecordPosition?> ReadAsync(RecordModel type, int id, CancellationToken ct);
}

/// <summary>The position from the open task and the start row of the record in the flow's own tables.</summary>
public sealed class RecordFlowPosition(PEMSDbContext db, IServiceProvider services) : IRecordFlowPosition
{
    public async Task<RecordPosition?> ReadAsync(RecordModel type, int id, CancellationToken ct)
    {
        if (await ModelFlows.ForAsync(services, type, ct) is not { } flow) return null;
        var started = await ModelFlowActors.StartedAsync(db, flow, type, id, ct);
        var open = (await ModelFlowActors.OpenTaskAsync(db, type, id, ct))?.Status;
        var status = flow.Status(open);
        return new RecordPosition(status?.Slug, status?.En ?? status?.Fa ?? status?.Slug, started, started && status is { Final: false });
    }
}
