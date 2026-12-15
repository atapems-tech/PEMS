using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Application.Replenishment;
using PEMS.Persistence.Context;
using PEMS.Web.Security;

namespace PEMS.Web.Functions.Warehouse;

/// <summary>One recommendation of the list.</summary>
public sealed record ReplenishmentRow(int Id, string MaterialCode, string Material, string Warehouse, decimal Usable, decimal UnreservedDemand, decimal Shortage, string Status, bool Definitive, DateTime LastEvaluated);

/// <summary>The last calculation run (one row; none before the first run).</summary>
public sealed record ReplenishmentRunRow(int RunId, string Status, DateTime StartedAt, DateTime? CompletedAt, int Evaluated, int Created, int Updated, int Closed, int NotDefinitive);

/// <summary>A line of the notes of the last run: Kind is Attribution (a work-order demand without a warehouse, never assigned by inference) or NotRecommended.</summary>
public sealed record ReplenishmentNoteRow(string Kind, string Text);

/// <summary>One recommendation with its figures and freshness (one row).</summary>
public sealed record ReplenishmentDetailRow(int Id, string MaterialCode, string Material, string Warehouse, int Revision, string Status, bool Definitive, DateTime FirstDetected, DateTime LastEvaluated,
    decimal Usable, decimal OnHand, decimal Reserved, decimal GrossDemand, decimal Covered, decimal Shortage, string BlockingIssues, string Notices, bool RequiresWarehouseAttribution,
    DateTime? LastRunStarted, DateTime? LastRunCompleted, DateTime? StockUpdated, DateTime? DemandChanged, DateTime? DismissedAt, string DismissedReason, string ClosedReason, bool CanSend);

public sealed record ReplenishmentSourceRow(int Index, string SourceType, string Number, decimal Gross, decimal Covered, decimal Unreserved);

public sealed record ReplenishmentHistoryRow(int Index, DateTime Date, int Revision, string Action, string Status, decimal Shortage, decimal Usable, string By, string Note);

/// <summary>
/// SCRUM-1341 (W5-S): in the named-function home of the module warehouse: the operations of the area Replenishment, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-663: what ReplenishmentController showed and did, as operations; the service keeps every rule, the switch (Features:ReplenishmentRecommendations:Enabled) answers nothing while it is off.
/// Contract: The replenishment recommendations (SCRUM-663) as operations over IReplenishmentRecommendationService, behind the same feature switch as the controller (a switched-off module answers nothing). The reads take the signed-in user from the context and resolve the actor the way the controller did; the commands take the actor record built from the context, and the definitions run them under the strict access guard (denials are recorded) like ProtectedActionGuard.
/// </summary>
public sealed class ReplenishmentFunctions(IReplenishmentRecommendationService service, IReplenishmentAvailability availability, PEMSDbContext context, IPermissionService permissions)
{
    private const string Module = IReplenishmentRecommendationService.Module;
    private const int Limit = 2000;
    private const string Off = "This module is not available.";
    private const string NoRight = "You do not have permission for this action.";

    private async Task<ReplenishmentActor> ActorAsync(List<string> roles, string userName)
    {
        var user = string.IsNullOrEmpty(userName) ? null : await context.Users.AsNoTracking().Where(u => u.UserName == userName).Select(u => new { u.Id, u.EmployeeId }).FirstOrDefaultAsync();
        return new ReplenishmentActor(user?.Id, user?.EmployeeId, roles);
    }

    [PEMS.Application.Common.PemsOperation("Replenishment", "List", "ReplenishmentRecommendation.View")]
    public async Task<List<ReplenishmentRow>> ListAsync(List<string> userRoles, string userName, string? status = null, string? q = null, bool definitiveOnly = false)
    {
        if (!availability.IsEnabled) return [];
        var list = await service.GetPagedAsync(new ReplenishmentFilter(string.IsNullOrWhiteSpace(status) ? null : status, string.IsNullOrWhiteSpace(q) ? null : q, definitiveOnly ? true : null), 1, Limit, await ActorAsync(userRoles, userName));
        if (!list.Authorized || list.Data is null) return [];
        return list.Data.Items.Select(r => new ReplenishmentRow(r.Id, r.MaterialCode, $"{r.MaterialCode} - {r.MaterialDescription}", r.WarehouseCode, r.UsableQuantity, r.UnreservedDemand, r.ShortageQuantity, r.Status, r.IsCurrentlyDefinitive, r.LastEvaluatedAt)).ToList();
    }

    [PEMS.Application.Common.PemsOperation("Replenishment", "LastRun", "ReplenishmentRecommendation.View")]
    public async Task<List<ReplenishmentRunRow>> LastRunAsync(List<string> userRoles, string userName)
    {
        if (!availability.IsEnabled) return [];
        var last = await service.GetLastRunAsync(await ActorAsync(userRoles, userName));
        return last.Data is { } r ? [new ReplenishmentRunRow(r.RunId, r.Status, r.StartedAt, r.CompletedAt, r.ResultsEvaluated, r.Created, r.Updated, r.Closed, r.NotDefinitive)] : [];
    }

    [PEMS.Application.Common.PemsOperation("Replenishment", "Notes", "ReplenishmentRecommendation.View")]
    public async Task<List<ReplenishmentNoteRow>> NotesAsync(List<string> userRoles, string userName)
    {
        if (!availability.IsEnabled) return [];
        var last = await service.GetLastRunAsync(await ActorAsync(userRoles, userName));
        return last.Data?.NotDefinitiveSummary.Select(s => new ReplenishmentNoteRow(s.Contains(ReplenishmentRules.RequiresWarehouseAttribution, StringComparison.Ordinal) ? "Attribution" : "NotRecommended", s)).ToList() ?? [];
    }

    [PEMS.Application.Common.PemsOperation("Replenishment", "Detail", "ReplenishmentRecommendation.View")]
    public async Task<List<ReplenishmentDetailRow>> DetailAsync(List<string> userRoles, string userName, int id)
    {
        if (!availability.IsEnabled) return [];
        var details = await service.GetDetailsAsync(id, await ActorAsync(userRoles, userName));
        if (!details.Authorized || details.Data is not { } d) return [];
        var s = d.Summary;
        var canReview = await permissions.HasPermissionAsync(userRoles, Module, "Edit");
        return [new ReplenishmentDetailRow(s.Id, s.MaterialCode, $"{s.MaterialCode} - {s.MaterialDescription}", s.WarehouseCode, s.Revision, s.Status, s.IsCurrentlyDefinitive, d.FirstDetectedAt, s.LastEvaluatedAt,
            s.UsableQuantity, d.OnHandQuantity, d.ReservedQuantity, d.GrossEligibleDemand, d.CoveredByReservations, s.ShortageQuantity, d.BlockingIssueCodes ?? "", d.NoticeCodes ?? "", d.RequiresWarehouseAttribution,
            d.LastRunStartedAt, d.LastRunCompletedAt, d.StockLastUpdatedAt, d.DemandLastChangedAt, d.DismissedAt, d.DismissedReason ?? "", d.ClosedReason ?? "", canReview && s.Status == "Open" && s.IsCurrentlyDefinitive)];
    }

    [PEMS.Application.Common.PemsOperation("Replenishment", "Sources", "ReplenishmentRecommendation.View")]
    public async Task<List<ReplenishmentSourceRow>> SourcesAsync(List<string> userRoles, string userName, int id)
    {
        if (!availability.IsEnabled) return [];
        var details = await service.GetDetailsAsync(id, await ActorAsync(userRoles, userName));
        if (!details.Authorized || details.Data is null) return [];
        var i = 0;
        return details.Data.Sources.Select(x => new ReplenishmentSourceRow(++i, x.SourceType == 1 ? "Store requisition" : "Work order", x.IsRestricted ? "(restricted)" : x.ParentNumber ?? "#" + x.SourceLineId,
            x.GrossRemainingQuantity, x.CoveredByReservation, x.UnreservedQuantity)).ToList();
    }

    [PEMS.Application.Common.PemsOperation("Replenishment", "History", "ReplenishmentRecommendation.View")]
    public async Task<List<ReplenishmentHistoryRow>> HistoryAsync(List<string> userRoles, string userName, int id)
    {
        if (!availability.IsEnabled) return [];
        var details = await service.GetDetailsAsync(id, await ActorAsync(userRoles, userName));
        if (!details.Authorized || details.Data is null) return [];
        var i = 0;
        return details.Data.History.Select(h => new ReplenishmentHistoryRow(++i, h.OccurredAt, h.Revision, h.Action, (h.FromStatus is null ? "" : h.FromStatus + " → ") + h.ToStatus, h.ShortageQuantity, h.UsableQuantity, h.ActorName ?? "", h.Note ?? "")).ToList();
    }

    /// <summary>Runs the calculation; the same request key never runs twice (the definition posts a fresh key per form).</summary>
    [PEMS.Application.Common.PemsOperation("Replenishment", "Run", "ReplenishmentRecommendation.Create")]
    public async Task<(bool Success, string? Error)> RunAsync(string? requestKey, ReplenishmentActor actor)
    {
        if (!availability.IsEnabled) return (false, Off);
        var result = await service.RunAsync(new ReplenishmentRunRequest(null, null, string.IsNullOrWhiteSpace(requestKey) ? Guid.NewGuid().ToString("N") : requestKey), actor);
        return result.Forbidden ? (false, NoRight) : (result.Success, result.Error);
    }

    private async Task<(bool Success, string? Error)> CommandAsync(int id, ReplenishmentActor actor, Func<byte[]?, Task<ReplenishmentCommandResult>> run)
    {
        if (!availability.IsEnabled) return (false, Off);
        var details = await service.GetDetailsAsync(id, actor);
        if (!details.Authorized) return (false, NoRight);
        if (details.Data is null) return (false, "Not found.");
        var result = await run(details.Data.RowVersion);
        return result.Forbidden ? (false, NoRight) : result.NotFound ? (false, "Not found.") : (result.Success, result.Error);
    }

    [PEMS.Application.Common.PemsOperation("Replenishment", "Dismiss", "ReplenishmentRecommendation.Edit")]
    public Task<(bool Success, string? Error)> DismissAsync(int id, string reason, ReplenishmentActor actor)
        => CommandAsync(id, actor, version => service.DismissAsync(id, version, reason ?? "", actor));

    [PEMS.Application.Common.PemsOperation("Replenishment", "Reopen", "ReplenishmentRecommendation.Edit")]
    public Task<(bool Success, string? Error)> ReopenAsync(int id, string? note, ReplenishmentActor actor)
        => CommandAsync(id, actor, version => service.ReopenAsync(id, version, note, actor));
}
