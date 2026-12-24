using Microsoft.EntityFrameworkCore;
using PEMS.Application.Common;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Common;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;

namespace PEMS.Web.Functions.Maintenance;

/// <summary>
/// The check and the create of the strategy import (<see cref="StrategyImportService"/>): the rules of StrategyRules and the catalogue checks, a draft of version 1 and its history row.
/// The strategy page itself runs on the model maintenance.strategy (SCRUM-1350): its rule set content holds the same rules.
/// </summary>
public class MaintenanceStrategyCommandService : IMaintenanceStrategyCommandService
{
    private readonly PEMSDbContext _context;

    public MaintenanceStrategyCommandService(PEMSDbContext context) => _context = context;

    public async Task<List<RuleError>> ValidateAsync(StrategyInputDto input)
    {
        Normalize(input);
        return await RulesAsync(input);
    }

    // ==================== Create ====================

    public async Task<OpResult> CreateAsync(StrategyInputDto input, StrategyActor actor)
    {
        Normalize(input);
        var errors = await RulesAsync(input);
        if (errors.Count > 0) return OpResult.Fail(errors);

        var mode = await _context.FailureModes.AsNoTracking().FirstAsync(x => x.FailureModeId == input.FailureModeId);

        var strategy = new MaintenanceStrategy
        {
            Status = RcmCodes.Status.Draft,
            VersionNumber = 1,
            FamilyId = Guid.NewGuid(),
            AuthorEmployeeId = actor.EmployeeId,
            IsActive = true,
            CreatedDate = DateTime.Now
        };
        Apply(strategy, input, mode);
        strategy.MaintenanceStrategyTypeId = await ResolveTypeIdAsync(strategy.StrategyType);

        _context.MaintenanceStrategies.Add(strategy);
        await _context.SaveChangesAsync();

        AddHistory(strategy, RcmCodes.HistoryAction.Created, null, strategy.Status, null, null, actor);
        await _context.SaveChangesAsync();

        return OpResult.Ok(strategy.MaintenanceStrategyId);
    }

    // ==================== Validation ====================

    private async Task<List<RuleError>> RulesAsync(StrategyInputDto input)
    {
        var errors = StrategyRules.Validate(new StrategyRuleInput
        {
            StrategyType = input.StrategyType,
            ConsequenceCategory = input.ConsequenceCategory,
            IsHiddenFailure = input.IsHiddenFailure,
            FailureModeId = input.FailureModeId,
            EquipmentClassId = input.EquipmentClassId,
            Justification = input.Justification,
            Frequency = input.Frequency,
            DefaultIntervalDays = input.DefaultIntervalDays,
            RecommendedTriggerType = input.RecommendedTriggerType,
            StartDate = input.StartDate,
            TaskType = input.TaskType,
            Source = input.Source,
            CbmParameter = input.CbmParameter,
            PfIntervalDays = input.PfIntervalDays,
            InspectionIntervalDays = input.InspectionIntervalDays,
            OwnerDisciplineId = input.OwnerDisciplineId,
            EstimatedDurationHours = input.EstimatedDurationHours
        });

        if (!input.EquipmentClassId.HasValue)
        {
            errors.Add(new RuleError("Rcm_Err_ClassRequired", "equipmentClassId"));
        }
        else if (!await _context.EquipmentClasses.AnyAsync(x => x.EquipmentClassId == input.EquipmentClassId && x.IsActive))
        {
            errors.Add(new RuleError("Rcm_Err_ClassNotFound", "equipmentClassId"));
        }

        if (input.FailureModeId.HasValue)
        {
            var mode = await _context.FailureModes.AsNoTracking().FirstOrDefaultAsync(x => x.FailureModeId == input.FailureModeId && x.IsActive);
            if (mode == null)
            {
                errors.Add(new RuleError("Rcm_Err_FailureModeNotFound", "failureModeId"));
            }
            else if (mode.EquipmentClassId.HasValue && input.EquipmentClassId.HasValue
                && !await ClassChainContainsAsync(input.EquipmentClassId.Value, mode.EquipmentClassId.Value))
            {
                errors.Add(new RuleError("Rcm_Err_FailureModeClassMismatch", "failureModeId"));
            }
        }

        if (input.FailureCauseId.HasValue && !await _context.FailureCauses.AnyAsync(x => x.FailureCauseId == input.FailureCauseId && x.IsActive))
            errors.Add(new RuleError("Rcm_Err_FailureCauseNotFound", "failureCauseId"));

        if (input.OwnerDisciplineId.HasValue && !await _context.Disciplines.AnyAsync(x => x.DisciplineId == input.OwnerDisciplineId && x.IsActive))
            errors.Add(new RuleError("Rcm_Err_DisciplineNotFound", "ownerDisciplineId"));

        // تکراری: همان کلاس + همان حالت خرابی + همان نوع (فقط ردیف‌های زنده‌ی خانواده‌ی دیگر)
        if (errors.Count == 0 && input.FailureModeId.HasValue)
        {
            var duplicate = await _context.MaintenanceStrategies.AnyAsync(x =>
                x.IsActive && RcmCodes.Status.Live.Contains(x.Status)
                && x.EquipmentClassId == input.EquipmentClassId
                && x.FailureModeId == input.FailureModeId
                && x.StrategyType == input.StrategyType);
            if (duplicate) errors.Add(new RuleError("Rcm_Err_DuplicateStrategy", "failureModeId"));
        }

        return errors;
    }

    private async Task<bool> ClassChainContainsAsync(int classId, int ancestorOrSelfId)
    {
        var current = (int?)classId;
        var guard = 0;
        while (current.HasValue && guard++ < 10)
        {
            if (current == ancestorOrSelfId) return true;
            current = await _context.EquipmentClasses.AsNoTracking()
                .Where(x => x.EquipmentClassId == current.Value).Select(x => x.ParentEquipmentClassId).FirstOrDefaultAsync();
        }
        return false;
    }

    // ==================== Helpers ====================

    private static void Normalize(StrategyInputDto i)
    {
        i.StrategyType = LegacyMaps.StrategyType(i.StrategyType) ?? i.StrategyType?.Trim();
        i.ConsequenceCategory = LegacyMaps.Consequence(i.ConsequenceCategory) ?? i.ConsequenceCategory?.Trim();
        if (!string.IsNullOrWhiteSpace(i.Frequency)) i.Frequency = LegacyMaps.Frequency(i.Frequency) ?? i.Frequency.Trim();
        if (i.ConsequenceCategory == RcmCodes.Consequence.Hidden) i.IsHiddenFailure = true;
        i.Justification = i.Justification?.Trim();
        i.Title = string.IsNullOrWhiteSpace(i.Title) ? null : i.Title.Trim();
        i.Description = string.IsNullOrWhiteSpace(i.Description) ? null : i.Description.Trim();
        i.RecommendedTriggerType = string.IsNullOrWhiteSpace(i.RecommendedTriggerType) ? RcmCodes.Trigger.Calendar : i.RecommendedTriggerType.Trim();
        // فرکانس معنا دارد → تناوب پیش‌فرض (روز) از آن مشتق می‌شود، مگر این‌که صریح داده شده باشد
        if (!i.DefaultIntervalDays.HasValue) i.DefaultIntervalDays = RcmCodes.Frequency.ToDays(i.Frequency);
    }

    private static void Apply(MaintenanceStrategy s, StrategyInputDto i, FailureMode mode)
    {
        s.StrategyType = i.StrategyType!;
        s.ConsequenceCategory = i.ConsequenceCategory!;
        s.IsHiddenFailure = i.IsHiddenFailure;
        s.EquipmentClassId = i.EquipmentClassId ?? s.EquipmentClassId;
        s.FailureModeId = mode.FailureModeId;
        s.FailureModeCode = mode.Code;
        s.FailureCauseId = i.FailureCauseId;
        s.Title = i.Title;
        s.FunctionalFailure = i.FunctionalFailure;
        s.FailureEffect = i.FailureEffect;
        s.Justification = i.Justification;
        s.RecommendedTriggerType = i.RecommendedTriggerType ?? RcmCodes.Trigger.Calendar;
        s.Frequency = i.Frequency;
        s.DefaultIntervalDays = i.DefaultIntervalDays;
        s.Description = i.Description;
        s.StartDate = i.StartDate;
        s.TaskType = i.TaskType;
        s.OwnerDisciplineId = i.OwnerDisciplineId;
        s.RequiredSkills = i.RequiredSkills;
        s.EstimatedDurationHours = i.EstimatedDurationHours;
        s.CbmParameter = i.CbmParameter;
        s.ThresholdUnit = i.ThresholdUnit;
        s.AlarmThreshold = i.AlarmThreshold;
        s.TripThreshold = i.TripThreshold;
        s.PfIntervalDays = i.PfIntervalDays;
        s.InspectionIntervalDays = i.InspectionIntervalDays;
        s.Source = i.Source;
        s.ReviewDate = i.ReviewDate;
        s.ConditionMonitoringPointId = i.ConditionMonitoringPointId;
    }

    private async Task<int?> ResolveTypeIdAsync(string strategyType)
    {
        var code = strategyType switch
        {
            RcmCodes.StrategyType.Preventive => "PM",
            RcmCodes.StrategyType.Predictive => "PDM",
            RcmCodes.StrategyType.Cbm => "CBM",
            RcmCodes.StrategyType.Corrective => "CM",
            RcmCodes.StrategyType.RunToFailure => "RTF",
            _ => null
        };
        if (code == null) return null;
        return await _context.MaintenanceStrategyTypes.AsNoTracking()
            .Where(x => x.Code == code).Select(x => (int?)x.MaintenanceStrategyTypeId).FirstOrDefaultAsync();
    }

    private void AddHistory(MaintenanceStrategy s, string action, string? from, string? to, string? changes,
        string? comment, StrategyActor actor, int? assignmentId = null)
    {
        _context.MaintenanceStrategyHistories.Add(new MaintenanceStrategyHistory
        {
            MaintenanceStrategy = s,
            MaintenanceStrategyAssignmentId = assignmentId,
            VersionNumber = s.VersionNumber,
            Action = action,
            FromStatus = from,
            ToStatus = to,
            ChangesSummary = changes,
            Comment = comment,
            ActorEmployeeId = actor.EmployeeId,
            ActorName = actor.UserName,
            Timestamp = DateTime.Now
        });
    }
}
