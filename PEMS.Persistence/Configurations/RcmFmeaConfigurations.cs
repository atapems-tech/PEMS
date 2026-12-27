using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

/// <summary>
/// طبق «PEMS Phase 4 — RCM/FMEA/FMECA Decision Intelligence» بند ۴۱-۴۲: همه‌ی FK های اشاره‌کننده
/// به تاکسونومی/مرجع موجود (FailureMode/Cause/Mechanism/Effect/Consequence، MaintenanceStrategyType،
/// StandardReference، PMTemplate، EquipmentClass) عمداً Restrict هستند - حذف یک ردیف مرجع هرگز
/// نباید به‌صورت آبشاری یک تحلیل تاییدشده را نابود کند.
/// </summary>
public sealed class FunctionalRequirementConfiguration() : Mapping<FunctionalRequirement>(builder =>
{
    builder.Length(50, x => x.Code);
    builder.Length(200, x => x.Title);
    builder.Length(30, x => x.Unit);
    builder.Property(x => x.MinimumPerformance).HasPrecision(18, 4);
    builder.Property(x => x.MaximumPerformance).HasPrecision(18, 4);

    builder.HasIndex(x => new { x.EquipmentClassId, x.Code }).IsUnique();

    builder.Restrict(x => x.EquipmentClass);
});

public sealed class FunctionalFailureConfiguration() : Mapping<FunctionalFailure>(builder =>
{
    builder.Length(50, x => x.Code);
    builder.Length(200, x => x.Title);

    builder.HasIndex(x => new { x.FunctionalRequirementId, x.Code }).IsUnique();

    builder.PartOf(x => x.FunctionalRequirement, x => x.FunctionalFailures);
});

public sealed class FMEAAnalysisConfiguration() : Mapping<FMEAAnalysis>(builder =>
{
    builder.Length(200, x => x.Title, x => x.PreparedBy, x => x.ReviewedBy, x => x.ApprovedBy);
    builder.Length(20, x => x.Status);

    builder.HasIndex(x => new { x.EquipmentClassId, x.Status });

    builder.Restrict(x => x.EquipmentClass, x => x.SupersededByAnalysis);
});

public sealed class FMEAItemConfiguration() : Mapping<FMEAItem>(builder =>
{
    builder.Ignore(x => x.RiskPriorityNumber);

    builder.PartOf(x => x.FMEAAnalysis, x => x.Items);

    builder.Restrict(x => x.FunctionalFailure, x => x.FailureMode, x => x.FailureCause, x => x.FailureMechanism,
        x => x.FailureEffect, x => x.FailureConsequence,
        x => x.MaintenanceStrategyType, x => x.StandardReference);
});

public sealed class RCMAnalysisConfiguration() : Mapping<RCMAnalysis>(builder =>
{
    builder.Length(20, x => x.Status);
    builder.Length(200, x => x.PreparedBy, x => x.ReviewedBy, x => x.ApprovedBy);

    builder.HasIndex(x => new { x.EquipmentClassId, x.Status });

    builder.Restrict(x => x.EquipmentClass, x => x.FMEAAnalysis);
});

public sealed class RCMDecisionConfiguration() : Mapping<RCMDecision>(builder =>
{
    builder.Length(30, x => x.DecisionType, x => x.ConsequenceCategory);
    builder.Length(20, x => x.Status);
    builder.Length(200, x => x.ApprovedBy);

    builder.PartOf(x => x.RCMAnalysis, x => x.Decisions);

    builder.Restrict(x => x.FMEAItem, x => x.MaintenanceStrategyType, x => x.RecommendedPMTemplate);
});
