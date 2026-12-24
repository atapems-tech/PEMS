using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Workflow;
using PEMS.WorkflowPlatform.Interfaces;
using PEMS.Persistence.Services;

namespace PEMS.Web.Functions.Supply;

/// <summary>
/// SCRUM-471: the pre-procurement intake (owner decision 2026-10-29: every purchase enters the procurement cartable first).
/// Sources: a replenishment recommendation the warehouse sends, a direct-purchase work-order line (SCRUM-472), an engineering
/// MR issued to procurement (raised by the flow of the requisition). Each demand is one task in the procurement role queue of My Work. The queue, its
/// details and the buyer's decisions are the model supply.demand; what is left here is the raise of the two warehouse / work-order sources;
/// the planned supply is read by warehouse.replenishment. One live demand per source (filtered unique index plus a pre-check).
/// </summary>
public class PreProcurementService : IPreProcurementService
{
    private static readonly string[] ReleasedWorkOrderStatuses = ["Assigned", "InProgress", "OnHold"];

    private readonly PEMSDbContext _context;
    private readonly IWorkflowRuntime _runtime;
    private readonly IPermissionService _permissions;

    public PreProcurementService(PEMSDbContext context, IWorkflowRuntime runtime, IPermissionService permissions)
    {
        _context = context;
        _runtime = runtime;
        _permissions = permissions;
    }

    // ================================================================== raise

    public async Task<PreProcurementResult> SendRecommendationAsync(int recommendationId, PreProcurementActor actor)
    {
        if (!await _permissions.HasPermissionAsync(actor.Roles, "ReplenishmentRecommendation", "Edit")) return PreProcurementResult.Fail("Ppr_Err_Forbidden");

        var rec = await _context.ReplenishmentRecommendations.Include(r => r.MaterialItem)
            .FirstOrDefaultAsync(r => r.ReplenishmentRecommendationId == recommendationId);
        if (rec == null) return PreProcurementResult.Fail("Ppr_Err_NotFound");
        if (rec.Status != ReplenishmentStatuses.Open || !rec.IsCurrentlyDefinitive || rec.RecommendedQuantity <= 0)
            return PreProcurementResult.Fail("Ppr_Err_RecommendationNotOpen");
        if (await IsLiveAsync(ProcurementDemandSources.Replenishment, recommendationId)) return PreProcurementResult.Fail("Ppr_Err_AlreadyRaised");

        var demand = new ProcurementDemand
        {
            SourceType = ProcurementDemandSources.Replenishment,
            SourceId = recommendationId,
            MaterialItemId = rec.MaterialItemId,
            Description = Truncate(rec.MaterialItem?.Description is { Length: > 0 } d ? d : rec.MaterialItem?.MaterialCode ?? $"#{rec.MaterialItemId}", 500),
            Quantity = rec.RecommendedQuantity,
            UomId = rec.UomId,
            WarehouseId = rec.WarehouseId,
        };

        var from = rec.Status;
        rec.Status = ReplenishmentStatuses.Converted;
        rec.History.Add(new ReplenishmentRecommendationHistory
        {
            Revision = rec.Revision, Action = ReplenishmentHistoryActions.SentToProcurement, FromStatus = from, ToStatus = rec.Status,
            ShortageQuantity = rec.ShortageQuantity, UsableQuantity = rec.UsableQuantity, UnreservedDemand = rec.UnreservedDemand,
            InputFingerprint = rec.InputFingerprint, ActorEmployeeId = actor.EmployeeId, Note = "Sent to the pre-procurement queue", OccurredAt = DateTime.Now
        });

        return await RaiseAsync(new[] { demand }, actor, $"Recommendation #{recommendationId}");
    }

    public async Task<PreProcurementResult> RaiseDirectPurchaseLinesAsync(int workOrderId, PreProcurementActor actor)
    {
        if (!await _permissions.HasPermissionAsync(actor.Roles, "WorkOrder", "Edit")) return PreProcurementResult.Fail("Ppr_Err_Forbidden");

        var wo = await _context.WorkOrders.AsNoTracking().FirstOrDefaultAsync(w => w.WorkOrderId == workOrderId && w.IsActive);
        if (wo == null) return PreProcurementResult.Fail("Ppr_Err_NotFound");
        if (!ReleasedWorkOrderStatuses.Contains(wo.Status)) return PreProcurementResult.Fail("Whi_Err_NotReleased");

        var lines = await _context.WorkOrderMaterials.AsNoTracking().Include(m => m.MaterialItem)
            .Where(m => m.WorkOrderId == workOrderId && m.SupplyCode == WorkOrderMaterialSupplyCodes.DirectPurchase)
            .ToListAsync();
        var raised = await GetLiveSourceIdsAsync(ProcurementDemandSources.WorkOrderDirectPurchase, lines.Select(l => l.WorkOrderMaterialId).ToList());
        var demands = lines.Where(l => !raised.Contains(l.WorkOrderMaterialId) && l.RequiredQuantity > 0).Select(l => new ProcurementDemand
        {
            SourceType = ProcurementDemandSources.WorkOrderDirectPurchase,
            SourceId = l.WorkOrderMaterialId,
            MaterialItemId = l.MaterialItemId,
            Description = Truncate(l.MaterialItem?.Description is { Length: > 0 } d ? d : l.MaterialItem?.MaterialCode ?? $"#{l.MaterialItemId}", 500),
            Quantity = l.RequiredQuantity,
            UomId = l.UomId ?? l.MaterialItem?.UomId,
            WorkOrderId = workOrderId,
        }).ToList();
        if (demands.Count == 0) return new PreProcurementResult(true, null, null, 0);

        return await RaiseAsync(demands, actor, $"WorkOrder {wo.WorkOrderNumber}");
    }

    private async Task<PreProcurementResult> RaiseAsync(IReadOnlyList<ProcurementDemand> demands, PreProcurementActor actor, string what)
    {
        var now = DateTime.Now;
        foreach (var d in demands)
        {
            d.Status = ProcurementDemandStatuses.Open;
            d.RaisedAt = now;
            d.RaisedByEmployeeId = actor.EmployeeId;
            d.RaisedByUserName = actor.UserName;
        }

        try
        {
            await _context.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var tx = await _context.Database.BeginTransactionAsync();
                _context.ProcurementDemands.AddRange(demands);
                await _context.SaveChangesAsync();
                foreach (var d in demands)
                    await _runtime.StartInstanceAsync(PreProcurementFlow.Module, PreProcurementFlow.BusinessObjectType,
                        d.ProcurementDemandId, PreProcurementFlow.Category, d.ProjectId, actor.EmployeeId);
                Audit(demands[0].ProcurementDemandId, "Raise",
                    $"{what}\nSource: {demands[0].SourceType}\nItems: {string.Join(", ", demands.Select(d => $"#{d.ProcurementDemandId} {d.Description} x {Qty(d.Quantity)}"))}", actor);
                await _context.SaveChangesAsync();
                await tx.CommitAsync();
            });
        }
        catch (DbUpdateException)
        {
            // the filtered unique index (live source) is the final guard against a concurrent second raise
            _context.ChangeTracker.Clear();
            return PreProcurementResult.Fail("Ppr_Err_AlreadyRaised");
        }

        return new PreProcurementResult(true, null, demands[0].ProcurementDemandId, demands.Count);
    }

    public async Task<IReadOnlySet<int>> GetLiveSourceIdsAsync(string sourceType, IReadOnlyCollection<int> sourceIds)
    {
        if (sourceIds.Count == 0) return new HashSet<int>();
        var ids = sourceIds.ToList();
        return (await _context.ProcurementDemands.AsNoTracking()
            .Where(d => d.SourceType == sourceType && ids.Contains(d.SourceId) && ProcurementDemandStatuses.Live.Contains(d.Status))
            .Select(d => d.SourceId).ToListAsync()).ToHashSet();
    }

    // ================================================================== helpers

    private Task<bool> IsLiveAsync(string sourceType, int sourceId) =>
        _context.ProcurementDemands.AnyAsync(d => d.SourceType == sourceType && d.SourceId == sourceId && ProcurementDemandStatuses.Live.Contains(d.Status));

    private void Audit(int id, string action, string summary, PreProcurementActor actor) =>
        _context.AuditLogs.Add(new AuditLog
        {
            EntityName = nameof(ProcurementDemand),
            EntityKeyValue = id.ToString(CultureInfo.InvariantCulture),
            Action = action,
            ChangedFieldsSummary = summary,
            UserName = actor.UserName,
            Timestamp = DateTime.Now
        });

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];
    private static string Qty(decimal q) => q.ToString("0.###", CultureInfo.InvariantCulture);
}
