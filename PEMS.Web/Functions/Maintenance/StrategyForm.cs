using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using PEMS.Application.Common;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Common;
using PEMS.Persistence.Context;
using PEMS.Web.Resources;
using PEMS.Web.Security;
using System.Globalization;
using PEMS.Web.Services;

namespace PEMS.Web.Functions.Maintenance;

public sealed record StrategyAnswer(bool Success, string? Error, int NewId);
public sealed record StrategyChoice(string Value, string Label);
public sealed record StrategyCandidateRow(int Id, string Tag, string Name, string? Class, string? Area, string? Unit, string? Criticality, string Conflict, bool WillReceive);

/// <summary>
/// SCRUM-1319 (W1-M, G-NF): in the named-function home of the module maintenance: the option lists and the bulk assign (same operations, permissions and texts).
/// Was: SCRUM-829: the strategy forms and the bulk assignment as operations (see <see cref="IStrategyFormOperations"/>).
/// Contract: SCRUM-829: the bulk assignment (candidates, assign) and its option lists as operations over the same services; the rules and the messages are the services'.
/// </summary>
public sealed class StrategyFormFunctions(PEMSDbContext context, IStrategyAssignmentService assignments,
    ICurrentUserService currentUser, IStringLocalizer<SharedResource> l)
{

    private static int? Int(string? s) => int.TryParse(s, out var v) ? v : null;
    private static List<StrategyChoice> Pick<T>(IEnumerable<T> rows, Func<T, string> v, Func<T, string> t) => rows.Select(r => new StrategyChoice(v(r), t(r))).ToList();

    [PemsOperation("StrategyForm", "Strategies", "MaintenanceStrategy.Approve")]
    public async Task<List<StrategyChoice>> StrategiesAsync()
        => Pick(await context.MaintenanceStrategies.AsNoTracking().Where(s => s.IsActive && (s.Status == RcmCodes.Status.Approved || s.Status == RcmCodes.Status.Active)).OrderBy(s => s.EquipmentClass!.Name).ThenBy(s => s.FailureModeCode)
            .Select(s => new { s.MaintenanceStrategyId, Class = s.EquipmentClass != null ? s.EquipmentClass.Name : "-", s.StrategyType, Mode = s.FailureMode != null ? s.FailureMode.Name : s.FailureModeCode, s.VersionNumber }).Take(500).ToListAsync(),
            x => x.MaintenanceStrategyId.ToString(), x => $"{x.Class} · {x.StrategyType} · {x.Mode} · v{x.VersionNumber}");
    [PemsOperation("StrategyForm", "EquipmentTypes", "MaintenanceStrategy.Approve")]
    public async Task<List<StrategyChoice>> EquipmentTypesAsync() => Pick(await context.Equipments.Where(x => x.IsActive && x.EquipmentType != "").Select(x => x.EquipmentType).Distinct().OrderBy(x => x).ToListAsync(), x => x, x => x);
    [PemsOperation("StrategyForm", "Plants", "MaintenanceStrategy.Approve")]
    public async Task<List<StrategyChoice>> PlantsAsync() => Pick(await context.FunctionalLocations.Where(x => x.IsActive && x.Plant != null && x.Plant != "").Select(x => x.Plant!).Distinct().OrderBy(x => x).ToListAsync(), x => x, x => x);
    [PemsOperation("StrategyForm", "Areas", "MaintenanceStrategy.Approve")]
    public async Task<List<StrategyChoice>> AreasAsync() => Pick(await context.FunctionalLocations.Where(x => x.IsActive && x.Area != null && x.Area != "").Select(x => x.Area!).Distinct().OrderBy(x => x).ToListAsync(), x => x, x => x);
    [PemsOperation("StrategyForm", "Units", "MaintenanceStrategy.Approve")]
    public async Task<List<StrategyChoice>> UnitsAsync() => Pick(await context.FunctionalLocations.Where(x => x.IsActive && x.Unit != null && x.Unit != "").Select(x => x.Unit!).Distinct().OrderBy(x => x).ToListAsync(), x => x, x => x);

    /// <summary>The equipment a bulk assignment may take: nothing without a narrowing filter, at most 200 rows; with a strategy each row says whether it would receive it.</summary>
    [PemsOperation("StrategyForm", "Candidates", "MaintenanceStrategy.Approve")]
    public async Task<List<StrategyCandidateRow>> CandidatesAsync(string? strategyId = null, string? classId = null, string? disciplineId = null, string? equipmentType = null, string? plant = null, string? area = null, string? unit = null, string? tagSearch = null, string? tagList = null)
    {
        const int maxResults = 200;
        var requestedTags = (tagList ?? "").Split([',', '\n', '\r', ';'], StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var cls = Int(classId);
        HashSet<int>? classScope = null;
        if (cls.HasValue)
        {
            var pairs = await context.EquipmentClasses.AsNoTracking().Select(c => new { c.EquipmentClassId, c.ParentEquipmentClassId }).ToListAsync();
            classScope = [cls.Value];
            var queue = new Queue<int>(classScope);
            while (queue.Count > 0) { var cur = queue.Dequeue(); foreach (var child in pairs.Where(p => p.ParentEquipmentClassId == cur)) if (classScope.Add(child.EquipmentClassId)) queue.Enqueue(child.EquipmentClassId); }
        }
        var disciplineIds = new List<int>();
        if (Int(disciplineId) is { } did)
        {
            var name = (await context.Disciplines.AsNoTracking().Where(d => d.DisciplineId == did).Select(d => d.Name).FirstOrDefaultAsync() ?? "").Trim().ToLowerInvariant();
            disciplineIds = (await context.Disciplines.AsNoTracking().Where(d => d.IsActive).Select(d => new { d.DisciplineId, d.Name }).ToListAsync()).Where(d => (d.Name ?? "").Trim().ToLowerInvariant() == name).Select(d => d.DisciplineId).ToList();
            if (disciplineIds.Count == 0) disciplineIds.Add(did);
        }
        var narrowing = disciplineIds.Count > 0 || !string.IsNullOrWhiteSpace(equipmentType) || !string.IsNullOrWhiteSpace(plant) || !string.IsNullOrWhiteSpace(area) || !string.IsNullOrWhiteSpace(unit) || !string.IsNullOrWhiteSpace(tagSearch) || classScope != null;
        if (!narrowing && requestedTags.Count == 0) return [];
        var ids = new HashSet<int>();
        if (narrowing)
        {
            var q = context.Equipments.Where(x => x.IsActive);
            if (disciplineIds.Count > 0) q = q.Where(x => disciplineIds.Contains(x.DisciplineId));
            if (!string.IsNullOrWhiteSpace(equipmentType)) q = q.Where(x => x.EquipmentType == equipmentType);
            if (classScope != null) q = q.Where(x => x.EquipmentClassId != null && classScope.Contains(x.EquipmentClassId.Value));
            if (!string.IsNullOrWhiteSpace(plant)) q = q.Where(x => x.FunctionalLocationRef != null && x.FunctionalLocationRef.Plant == plant);
            if (!string.IsNullOrWhiteSpace(area)) q = q.Where(x => x.FunctionalLocationRef != null && x.FunctionalLocationRef.Area == area);
            if (!string.IsNullOrWhiteSpace(unit)) q = q.Where(x => x.FunctionalLocationRef != null && x.FunctionalLocationRef.Unit == unit);
            if (!string.IsNullOrWhiteSpace(tagSearch)) q = q.Where(x => x.TagNumber.Contains(tagSearch.Trim()));
            foreach (var id in await q.OrderBy(x => x.TagNumber).Take(maxResults).Select(x => x.EquipmentId).ToListAsync()) ids.Add(id);
        }
        if (requestedTags.Count > 0)
            foreach (var id in await context.Equipments.Where(x => x.IsActive && requestedTags.Contains(x.TagNumber)).Select(x => x.EquipmentId).ToListAsync()) ids.Add(id);
        var list = await context.Equipments.AsNoTracking().Include(x => x.EquipmentClassRef).Where(x => ids.Contains(x.EquipmentId)).OrderBy(x => x.TagNumber).Take(maxResults).ToListAsync();
        var equipmentIds = list.Select(x => x.EquipmentId).ToList();
        var criticality = await context.EquipmentCriticalities.Where(x => x.IsActive && equipmentIds.Contains(x.EquipmentId)).ToDictionaryAsync(x => x.EquipmentId, x => x.CriticalityClass);
        var candidates = Int(strategyId) is { } sid && equipmentIds.Count > 0 ? (await assignments.EvaluateAsync(sid, equipmentIds)).ToDictionary(c => c.Equipment.EquipmentId) : [];
        return list.Select(x => new StrategyCandidateRow(x.EquipmentId, x.TagNumber, x.Name, x.EquipmentClassRef?.Name, null, null, criticality.GetValueOrDefault(x.EquipmentId),
            candidates.TryGetValue(x.EquipmentId, out var c) ? c.Conflict : "", !candidates.TryGetValue(x.EquipmentId, out var c2) || c2.WillReceive)).ToList();
    }

    [PemsOperation("StrategyForm", "Assign", "MaintenanceStrategy.Approve")]
    public async Task<StrategyAnswer> AssignAsync(int strategyId, List<int> equipmentIds, string? culture = null)
    {
        if (equipmentIds == null || equipmentIds.Count == 0) return new(false, l["Rcm_Err_NoEquipmentSelected"].Value, 0);
        var result = await assignments.AssignAsync(strategyId, equipmentIds, await context.ResolveStrategyActorAsync(currentUser));
        if (result.Errors.Count > 0) return new(false, string.Join(" | ", l.TranslateAll(result.Errors)), 0);
        var parts = new List<string> { l["Rcm_Info_AssignedCount", result.Assigned].Value };
        if (result.SkippedAlreadyAssigned > 0) parts.Add(l["Rcm_Info_SkippedAlready", result.SkippedAlreadyAssigned].Value);
        if (result.SkippedConflict > 0) parts.Add(l["Rcm_Info_SkippedConflict", result.SkippedConflict].Value);
        if (result.SkippedCriticality > 0) parts.Add(l["Rcm_Info_SkippedCriticality", result.SkippedCriticality].Value);
        if (result.SkippedNotFound > 0) parts.Add(l["Rcm_Info_SkippedNotFound", result.SkippedNotFound].Value);
        if (result.Skipped.Count > 0) parts.Add(string.Join(", ", result.Skipped.Take(20).Select(s => $"{s.Tag} ({s.Reason})")) + (result.Skipped.Count > 20 ? " ..." : ""));
        return new(true, string.Join(" · ", parts), strategyId);
    }
}
