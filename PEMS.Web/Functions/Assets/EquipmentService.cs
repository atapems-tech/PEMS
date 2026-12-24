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
    private readonly IFunctionalLocationService _functionalLocationService;
    private readonly IRecordRows? _rows;

    public EquipmentService(PEMSDbContext context, IRelationshipService relationshipService,
        IFunctionalLocationService functionalLocationService, IRecordRows? rows = null)
    {
        _rows = rows;
        _context = context;
        _relationshipService = relationshipService;
        _functionalLocationService = functionalLocationService;
    }

    public async Task<EquipmentPassportDto?> GetPassportAsync(int equipmentId)
    {
        var equipment = await _context.Equipments
            .Include(x => x.Project)
            .Include(x => x.Discipline)
            .Include(x => x.RelatedMR).ThenInclude(m => m!.Project)
            .Include(x => x.RelatedMR).ThenInclude(m => m!.Discipline)
            .Include(x => x.ParentEquipment)
            .FirstOrDefaultAsync(x => x.EquipmentId == equipmentId);

        if (equipment == null) return null;

        var passport = new EquipmentPassportDto
        {
            Equipment = new EquipmentDto
            {
                EquipmentId = equipment.EquipmentId,
                TagNumber = equipment.TagNumber,
                Name = equipment.Name,
                EquipmentType = equipment.EquipmentType,
                ProjectId = equipment.ProjectId,
                ProjectName = equipment.Project?.ProjectName ?? "",
                DisciplineId = equipment.DisciplineId,
                DisciplineName = equipment.Discipline?.Name ?? "",
                Manufacturer = equipment.Manufacturer,
                Model = equipment.Model,
                Status = equipment.Status,
                Description = equipment.Description,
                Area = equipment.Area,
                PIDNumber = equipment.PIDNumber,
                FunctionalLocationId = equipment.FunctionalLocationId,
                FunctionalLocationBreadcrumb = await _functionalLocationService.GetBreadcrumbAsync(equipment.FunctionalLocationId),
                ParentEquipmentId = equipment.ParentEquipmentId,
                ParentEquipmentTagNumber = equipment.ParentEquipment?.TagNumber,
                InstallationDate = equipment.InstallationDate,
                ChildEquipmentCount = await _context.Equipments.CountAsync(x => x.ParentEquipmentId == equipmentId && x.IsActive),
                CriticalityClass = await _context.EquipmentCriticalities
                    .Where(x => x.EquipmentId == equipmentId && x.IsActive)
                    .Select(x => x.CriticalityClass)
                    .FirstOrDefaultAsync()
            }
        };

        // ==============================================================================
        // طبق درخواست: کلیک روی شماره P&ID باید مستقیم به مدرک مهندسی متناظر منتقل کند. طبق
        // رفع باگ گزارش‌شده: تطبیق کامل (==) کافی نبود چون شماره‌ی ثبت‌شده روی تجهیز گاهی
        // پسوند اضافه (مثلاً شماره‌ی رویژن) در انتها دارد که در DocumentNo واقعی مدرک نیست.
        // حالا از DocumentNumberMatcher (سه‌لایه: کامل → بدون پسوند رویژن → ابتدایی دوطرفه)
        // استفاده می‌شود - نامزدها به همون پروژه محدود می‌شوند تا هم دقیق‌تر باشه هم سریع.
        // ==============================================================================
        if (!string.IsNullOrWhiteSpace(equipment.PIDNumber))
        {
            var candidateDocs = await _context.EngineeringDocuments
                .Where(x => x.IsActive && x.ProjectId == equipment.ProjectId)
                .Select(x => new { x.DocumentId, x.DocumentNo })
                .ToListAsync();

            var bestMatch = PEMS.Shared.Search.DocumentNumberMatcher.FindBestMatch(
                candidateDocs, equipment.PIDNumber, c => c.DocumentNo);

            if (bestMatch != null)
            {
                passport.Equipment.PIDDocumentId = bestMatch.DocumentId;
            }
        }

        // ==============================================================================
        // طبق درخواست: "وقتی رابطه تشخیص داده شد، تمام اطلاعات یکپارچه دیده بشه" - MR ای که
        // از طریق Relationship Explorer صریحاً تایید شده (equipment.RelatedMRId) هم اینجا
        // نشان داده می‌شود، نه فقط MR هایی که به‌صورت متنی EquipmentTagNumber مشابه دارند.
        // ==============================================================================
        var mrs = await _context.MaterialRequisitions
            .Include(x => x.Project)
            .Include(x => x.Discipline)
            .Where(x => x.EquipmentTagNumber == equipment.TagNumber)
            .ToListAsync();

        var mrDtos = mrs.Select(m => new MRDto
        {
            MRId = m.MRId,
            MRNumber = m.MRNumber,
            ProjectName = m.Project?.ProjectName ?? "",
            DisciplineName = m.Discipline?.Name ?? "",
            EquipmentTagNumber = m.EquipmentTagNumber,
            Description = m.Description,
            Status = m.Status,
            RequiredDate = m.RequiredDate
        }).ToList();

        if (equipment.RelatedMR != null && mrDtos.All(x => x.MRId != equipment.RelatedMR.MRId))
        {
            mrDtos.Insert(0, new MRDto
            {
                MRId = equipment.RelatedMR.MRId,
                MRNumber = equipment.RelatedMR.MRNumber,
                ProjectName = equipment.RelatedMR.Project?.ProjectName ?? "",
                DisciplineName = equipment.RelatedMR.Discipline?.Name ?? "",
                EquipmentTagNumber = equipment.RelatedMR.EquipmentTagNumber,
                Description = equipment.RelatedMR.Description,
                Status = equipment.RelatedMR.Status,
                RequiredDate = equipment.RelatedMR.RequiredDate
            });
        }

        passport.RelatedMRs = mrDtos;

        // پیشنهادهای تاییدنشده‌ی Relationship Explorer (از روی MRNumberRaw/PONumberRaw)
        var exploration = await _relationshipService.ExploreFromEquipmentAsync(equipmentId);
        passport.SuggestedLinks = exploration?.SuggestedLinks ?? new List<RelationshipNodeDto>();

        // ==============================================================================
        // طبق فاز ۳ نقشه‌راه معماری: تعمیق محوریت Asset - این‌ها قبلاً هیچ‌جای نمای تجهیز
        // دیده نمی‌شدند، در حالی که مستقیم روی همین تجهیز اثر دارند.
        // ==============================================================================
        var ncrs = await _context.NonConformanceReports
            .Where(x => x.EquipmentId == equipmentId && x.IsActive)
            .OrderByDescending(x => x.RaisedDate)
            .ToListAsync();

        passport.NonConformanceReports = ncrs.Select(n => new RelationshipNodeDto
        {
            NodeType = "NCR",
            NodeId = n.NonConformanceReportId,
            Label = n.NCRNumber,
            SubLabel = $"{n.Severity} — {n.Status}",
            Priority = n.Severity == "Critical" ? "Urgent" : n.Severity == "Major" ? "High" : null,
            PlannedOrDueDate = n.RaisedDate
        }).ToList();

        var tqs = await _context.TechnicalQueries
            .Where(x => x.RelatedEquipmentId == equipmentId && x.IsActive)
            .OrderByDescending(x => x.RaisedDate)
            .ToListAsync();

        passport.TechnicalQueries = tqs.Select(t => new RelationshipNodeDto
        {
            NodeType = "TechnicalQuery",
            NodeId = t.TechnicalQueryId,
            Label = t.QueryNumber,
            SubLabel = $"{t.QueryType} — {t.Status}",
            Priority = t.IsOverdue ? "Urgent" : null,
            PlannedOrDueDate = t.RequiredResponseDate
        }).ToList();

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

        // The lists of these are sources of their models; the head shows how many rows each has.
        passport.Equipment.CalibrationStatus = await _context.Instruments.Where(i => i.EquipmentId == equipmentId).Select(i => new { i.NextCalibrationDue }).FirstOrDefaultAsync() is { } instrument
            ? GetCalibrationStatus(instrument.NextCalibrationDue)
            : null;
        passport.Equipment.DocumentsCount = await _context.EngineeringDocuments.CountAsync(x => x.EquipmentId == equipmentId && x.IsActive);
        passport.Equipment.VDRItemsCount = _rows is null ? 0 : await _rows.CountAsync(await _rows.RecordTypeOfAsync("vendor-document"), new System.Text.Json.Nodes.JsonObject { ["equipment"] = equipmentId, ["is-active"] = true });
        passport.Equipment.WorkRequestsCount = await _context.WorkRequests.CountAsync(r => r.IsActive && (r.EquipmentId == equipmentId || (r.AssetId != null && _context.Assets.Any(a => a.AssetId == r.AssetId && a.EquipmentId == equipmentId))));
        passport.Equipment.WorkOrdersCount = await _context.WorkOrders.CountAsync(x => x.EquipmentId == equipmentId);
        passport.Equipment.MOCCount = await _context.MOCs.CountAsync(x => x.RelatedEquipmentId == equipmentId && x.IsActive);
        passport.Equipment.MRCount = passport.RelatedMRs.Count;
        passport.Equipment.NCRCount = passport.NonConformanceReports.Count;
        passport.Equipment.TQCount = passport.TechnicalQueries.Count;

        return passport;
    }

    // همان منطق InstrumentController.CalibrationStatus - برای هم‌خوانی وضعیت بین Master Instrument
    // List، صفحه‌ی Passport اختصاصی، و همین خلاصه‌ی داخل Equipment/Details
    private static string GetCalibrationStatus(DateTime? nextDue)
    {
        if (!nextDue.HasValue) return "Unknown";
        if (nextDue.Value.Date < DateTime.Today) return "Overdue";
        if (nextDue.Value.Date <= DateTime.Today.AddDays(30)) return "DueSoon";
        return "OK";
    }
}
