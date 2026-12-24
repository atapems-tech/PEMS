using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;

namespace PEMS.Web.Functions.Reliability;

/// <summary>SCRUM-1090: the two figures the executive indicators still read (see <see cref="IReliabilityIntelligenceService"/>).</summary>
public class ReliabilityIntelligenceService(PEMSDbContext context) : IReliabilityIntelligenceService
{
    private readonly PEMSDbContext _context = context;

    public async Task<List<RepeatFailureGroupDto>> GetRepeatFailuresAsync(DateTime? from, DateTime? to, int windowDays = 90)
    {
        var query = _context.FailureRecords.AsNoTracking().Where(x => x.IsActive);
        if (from.HasValue) query = query.Where(x => x.FailureDate >= from.Value);
        if (to.HasValue) query = query.Where(x => x.FailureDate <= to.Value);

        var rows = await query
            .Select(x => new
            {
                x.EquipmentId,
                TagNumber = x.Equipment!.TagNumber,
                FailureModeKey = x.FailureModeRef != null ? x.FailureModeRef.Name : x.FailureMode,
                x.FailureDate
            })
            .ToListAsync();

        var result = new List<RepeatFailureGroupDto>();

        foreach (var group in rows.GroupBy(x => new { x.EquipmentId, x.TagNumber, x.FailureModeKey }))
        {
            var dates = group.Select(x => x.FailureDate).OrderBy(d => d).ToList();
            if (dates.Count < 2) continue;

            // طبق بند ۱۵: قاعده‌ی صریح - حداقل یک زوج خرابی متوالی با فاصله‌ی ≤ windowDays روز
            var hasRepeatPair = false;
            for (var i = 1; i < dates.Count; i++)
            {
                if ((dates[i] - dates[i - 1]).TotalDays <= windowDays) { hasRepeatPair = true; break; }
            }
            if (!hasRepeatPair) continue;

            result.Add(new RepeatFailureGroupDto
            {
                EquipmentId = group.Key.EquipmentId,
                TagNumber = group.Key.TagNumber,
                FailureModeKey = group.Key.FailureModeKey ?? "Unspecified",
                OccurrenceCount = dates.Count,
                FirstOccurrence = dates[0],
                LastOccurrence = dates[^1],
                WindowDays = windowDays,
                OccurrenceDates = dates
            });
        }

        return result.OrderByDescending(x => x.OccurrenceCount).ThenByDescending(x => x.LastOccurrence).ToList();
    }

    public async Task<List<CriticalityFailureMaintenanceRowDto>> GetCriticalityFailureMaintenanceMatrixAsync()
    {
        var criticalityByEquipment = await _context.EquipmentCriticalities.AsNoTracking()
            .Where(x => x.IsActive)
            .Select(x => new { x.EquipmentId, x.CriticalityClass })
            .ToDictionaryAsync(x => x.EquipmentId, x => x.CriticalityClass);

        var equipmentIds = await _context.Equipments.AsNoTracking().Where(x => x.IsActive).Select(x => x.EquipmentId).ToListAsync();

        // طبق بازطراحی RCM کلاس‌محور: استراتژی‌های جدید «الگو» هستند و EquipmentId آن‌ها Null است - پوشش واقعی هر تگ از
        // MaintenanceStrategyAssignment فعال می‌آید. استراتژی‌های قدیمی تک‌تگی (EquipmentId پر) هم همچنان پوشش حساب می‌شوند.
        // کلید Dictionary هرگز Null نیست (قبلاً ToDictionary روی EquipmentId؟ می‌ترکید) و جفت (تجهیز، استراتژی) یک‌بار شمرده
        // می‌شود، چون مهاجرت RCM برای هر استراتژی قدیمی یک Assignment هم می‌سازد.
        var activeStrategies = await _context.MaintenanceStrategies.AsNoTracking()
            .Where(x => x.IsActive)
            .Select(x => new { x.MaintenanceStrategyId, x.EquipmentId })
            .ToListAsync();
        var strategyIds = activeStrategies.Select(x => x.MaintenanceStrategyId).ToHashSet();

        var activeAssignments = await _context.MaintenanceStrategyAssignments.AsNoTracking()
            .Where(a => a.IsActive && a.Status == PEMS.Domain.Common.RcmCodes.AssignmentStatus.Active)
            .Select(a => new { a.EquipmentId, a.MaintenanceStrategyId })
            .ToListAsync();

        var coveredPairs = new HashSet<(int EquipmentId, int StrategyId)>();
        foreach (var s in activeStrategies)
            if (s.EquipmentId.HasValue) coveredPairs.Add((s.EquipmentId.Value, s.MaintenanceStrategyId));
        foreach (var a in activeAssignments)
            if (strategyIds.Contains(a.MaintenanceStrategyId)) coveredPairs.Add((a.EquipmentId, a.MaintenanceStrategyId));
        var covered = coveredPairs.Select(p => p.EquipmentId).ToHashSet();

        return equipmentIds.GroupBy(id => criticalityByEquipment.GetValueOrDefault(id, "Unclassified"))
            .Select(g => new CriticalityFailureMaintenanceRowDto { CriticalityClass = g.Key, EquipmentCount = g.Count(), StrategyCoveredEquipmentCount = g.Count(covered.Contains) })
            .OrderBy(x => x.CriticalityClass, StringComparer.Ordinal)
            .ToList();
    }
}
