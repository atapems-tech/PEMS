using Microsoft.EntityFrameworkCore;
using PEMS.Application.Common;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;

namespace PEMS.Web.Functions.Assets;

/// <summary>
/// Digital Equipment Passport: هر تجهیز به مدارک مهندسی، آیتم‌های VDR، MR های مرتبط
/// (بر اساس شماره تگ)، و تاریخچه‌ی Work Order وصل می‌شود - طبق سند Enterprise Development Guidelines.
/// </summary>
public class EquipmentService : IEquipmentService
{
    private readonly PEMSDbContext _context;
    private readonly IRelationshipService _relationshipService;

    public EquipmentService(PEMSDbContext context, IRelationshipService relationshipService)
    {
        _context = context;
        _relationshipService = relationshipService;
    }

    // SCRUM-1086: the head, requisitions, non-conformance reports and technical queries of the page are record sources of their models (equipment-head, -mrs, -ncrs, -tqs); left are the lists of the reliability models.
    public async Task<EquipmentPassportDto?> GetPassportAsync(int equipmentId)
    {
        if (!await _context.Equipments.AnyAsync(x => x.EquipmentId == equipmentId)) return null;

        var passport = new EquipmentPassportDto();

        // پیشنهادهای تاییدنشده‌ی Relationship Explorer (از روی MRNumberRaw/PONumberRaw)
        var exploration = await _relationshipService.ExploreFromEquipmentAsync(equipmentId);
        passport.SuggestedLinks = exploration?.SuggestedLinks ?? new List<RelationshipNodeDto>();

        // استراتژی + PM: روابط موجود دامنه (EquipmentId مستقیم روی MaintenanceStrategy/MaintenancePlan) - رابطه‌ی جدیدی ساخته نشده
        passport.Strategies = await _context.MaintenanceStrategies
            .Where(s => s.EquipmentId == equipmentId && s.IsActive)
            .OrderBy(s => s.StrategyType)
            .Select(s => new EquipmentStrategySummaryDto
            {
                MaintenanceStrategyId = s.MaintenanceStrategyId,
                StrategyType = s.StrategyType,
                RecommendedTriggerType = s.RecommendedTriggerType,
                Frequency = s.Frequency,
                ConsequenceCategory = s.ConsequenceCategory
            }).ToListAsync();
        passport.Plans = await _context.MaintenancePlans
            .Where(p => p.EquipmentId == equipmentId && p.IsActive)
            .OrderBy(p => p.NextDueDate == null).ThenBy(p => p.NextDueDate)
            .Select(p => new EquipmentPlanSummaryDto
            {
                MaintenancePlanId = p.MaintenancePlanId,
                PlanNumber = p.PlanNumber,
                Title = p.Title,
                TriggerType = p.TriggerType,
                IntervalDays = p.IntervalDays,
                LastExecutionDate = p.LastExecutionDate,
                NextDueDate = p.NextDueDate
            }).ToListAsync();

        // طبق «PEMS — Equipment Passport Audit & CBM» فاز ۱ ممیزی §2/§5-1: پایش وضعیت باید
        // همین‌جا هم خلاصه دیده شود - جزئیات کامل همچنان روی Reliability/ConditionMonitoring
        // و Finding/Index می‌مانند. هیچ منطق ارزیابی/محاسبه‌ی تازه‌ای این‌جا نیست - فقط همون
        // Query هایی که ConditionMonitoringService/FindingController از قبل دارند.
        var cmPoints = await _context.ConditionMonitoringPoints
            .Where(x => x.EquipmentId == equipmentId && x.IsActive)
            .Include(x => x.EvaluationProfile)
            .ToListAsync();

        if (cmPoints.Count > 0)
        {
            var pointIds = cmPoints.Select(p => p.ConditionMonitoringPointId).ToList();
            var lastReadings = await _context.ConditionReadings
                .Where(x => pointIds.Contains(x.ConditionMonitoringPointId))
                .GroupBy(x => x.ConditionMonitoringPointId)
                .Select(g => new { PointId = g.Key, Count = g.Count(), Last = g.OrderByDescending(x => x.ReadingDate).First() })
                .ToListAsync();

            var cbmStrategy = await _context.MaintenanceStrategies
                .Where(x => x.EquipmentId == equipmentId && x.IsActive && x.ConditionMonitoringPointId != null && pointIds.Contains(x.ConditionMonitoringPointId!.Value))
                .FirstOrDefaultAsync();

            DateTime? nextDue = null;
            if (cbmStrategy != null)
            {
                nextDue = await _context.MaintenancePlans
                    .Where(x => x.MaintenanceStrategyId == cbmStrategy.MaintenanceStrategyId && x.IsActive)
                    .OrderBy(x => x.NextDueDate)
                    .Select(x => x.NextDueDate)
                    .FirstOrDefaultAsync();
            }

            var openFindingCount = await _context.Findings
                .CountAsync(x => x.EquipmentId == equipmentId && x.IsActive && x.Status == "Open");

            passport.ConditionMonitoring = new ConditionMonitoringPassportSummaryDto
            {
                PointCount = cmPoints.Count,
                OpenFindingCount = openFindingCount,
                HasCbmStrategy = cbmStrategy != null,
                NextDueDate = nextDue,
                Points = cmPoints.Select(p =>
                {
                    var last = lastReadings.FirstOrDefault(x => x.PointId == p.ConditionMonitoringPointId);
                    return new ConditionMonitoringPointDto
                    {
                        ConditionMonitoringPointId = p.ConditionMonitoringPointId,
                        EquipmentId = p.EquipmentId,
                        VariableType = p.VariableType,
                        Tag = p.Tag,
                        Unit = p.Unit,
                        AlarmThresholdLow = p.AlarmThresholdLow,
                        AlarmThresholdHigh = p.AlarmThresholdHigh,
                        ReadingCount = last?.Count ?? 0,
                        LastReadingDate = last?.Last.ReadingDate,
                        LastValue = last?.Last.Value,
                        LastReadingIsAlarm = last?.Last.IsAlarm ?? false,
                        LastReadingId = last?.Last.ConditionReadingId,
                        EvaluationProfileId = p.EvaluationProfileId,
                        EvaluationProfileCode = p.EvaluationProfile?.Code,
                        LastReadingEvaluationStatus = last?.Last.EvaluationStatus ?? "NotEvaluated"
                    };
                }).ToList()
            };
        }

        return passport;
    }
}
