namespace PEMS.Application.Interfaces;

/// <summary>Who acts on the pre-procurement queue (identity from the server-side principal).</summary>
public sealed record PreProcurementActor(int? EmployeeId, IReadOnlyList<string> Roles, string? UserName);

/// <summary>Outcome of a pre-procurement command. <c>Error</c> is a resource key (<c>Ppr_Err_*</c>).</summary>
public sealed record PreProcurementResult(bool Success, string? Error, int? Id = null, int Count = 0)
{
    public static PreProcurementResult Fail(string error) => new(false, error);
}

/// <summary>
/// SCRUM-471: the pre-procurement intake. Every purchase enters the procurement queue of My Work as a <c>ProcurementDemand</c>
/// (owner decision 2026-10-29) and the buyer decides it. A live demand exists at most once per source.
/// </summary>
public interface IPreProcurementService
{
    /// <summary>The warehouse hands an Open replenishment recommendation to procurement; the recommendation becomes Converted.</summary>
    [PEMS.Application.Common.PemsOperation("PreProcurement", "SendRecommendation")]
    Task<PreProcurementResult> SendRecommendationAsync(int recommendationId, PreProcurementActor actor);

    /// <summary>Raises the direct-purchase lines of a released work order that are not raised yet (<c>Count</c> = new items).</summary>
    Task<PreProcurementResult> RaiseDirectPurchaseLinesAsync(int workOrderId, PreProcurementActor actor);

    /// <summary>Source ids that already have a live demand (for showing "sent" on the source pages).</summary>
    Task<IReadOnlySet<int>> GetLiveSourceIdsAsync(string sourceType, IReadOnlyCollection<int> sourceIds);
}

/// <summary>
/// SCRUM-471 / net-demand design §6.1 (PlannedSupply): quantity already handed to procurement for a stock shortage, so the next
/// replenishment run does not recommend it again. Ends when the demand is dismissed or its MR is closed or cancelled
/// (until PO lines and receipts exist, SCRUM-470/473).
/// </summary>
public interface IProcurementPipeline
{
    Task<IReadOnlyDictionary<(int MaterialItemId, int WarehouseId), decimal>> GetPlannedSupplyAsync(IReadOnlyCollection<int>? materialItemIds, CancellationToken ct = default);
}
