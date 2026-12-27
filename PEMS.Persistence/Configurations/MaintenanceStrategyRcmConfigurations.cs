using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

/// <summary>
/// پیکربندی RCM کلاس‌محور: الگوی استراتژی (کلاس/حالت خرابی/نسخه) + تخصیص به تگ + تاریخچه.
/// همه‌ی FK ها Restrict (قرارداد کل کدبیس) و رکوردهای تاریخچه هرگز حذف نمی‌شوند.
/// </summary>
public sealed class MaintenanceStrategyRcmConfiguration() : Mapping<MaintenanceStrategy>(builder =>
{
    builder.Property(x => x.Status).HasMaxLength(20).HasDefaultValue("Draft");
    builder.Length(200, x => x.Title, x => x.ApprovedBy);
    builder.Length(500, x => x.FunctionalFailure, x => x.FailureEffect, x => x.RequiredSkills);
    builder.Length(30, x => x.TaskType, x => x.Source, x => x.ThresholdUnit);
    builder.Length(100, x => x.CbmParameter);
    builder.Property(x => x.EstimatedDurationHours).HasPrecision(9, 2);
    builder.Property(x => x.AlarmThreshold).HasPrecision(18, 4);
    builder.Property(x => x.TripThreshold).HasPrecision(18, 4);

    builder.Restrict(x => x.EquipmentClass, x => x.FailureMode, x => x.FailureCause, x => x.OwnerDiscipline);

    builder.HasIndex(x => x.EquipmentClassId).HasDatabaseName("IX_MaintenanceStrategies_EquipmentClassId");
    builder.HasIndex(x => x.FamilyId).HasDatabaseName("IX_MaintenanceStrategies_FamilyId");
    builder.HasIndex(x => new { x.Status, x.IsActive }).HasDatabaseName("IX_MaintenanceStrategies_Status_IsActive");
});

public sealed class MaintenanceStrategyAssignmentConfiguration() : Mapping<MaintenanceStrategyAssignment>(builder =>
{
    builder.Length(20, x => x.Status, x => x.OverrideStatus);

    builder.RowOf(x => x.MaintenanceStrategy, x => x.Assignments);
    builder.Restrict(x => x.Equipment);

    // یک تگ برای یک نسخه‌ی استراتژی فقط یک تخصیص فعال دارد
    builder.HasIndex(x => new { x.MaintenanceStrategyId, x.EquipmentId })
        .IsUnique()
        .HasFilter("[IsActive] = 1")
        .HasDatabaseName("UX_MaintenanceStrategyAssignments_Strategy_Equipment_Active");
    builder.HasIndex(x => x.EquipmentId).HasDatabaseName("IX_MaintenanceStrategyAssignments_EquipmentId");
});

public sealed class MaintenanceStrategyHistoryConfiguration() : Mapping<MaintenanceStrategyHistory>(builder =>
{
    builder.Restrict(x => x.MaintenanceStrategy);
    builder.HasIndex(x => new { x.MaintenanceStrategyId, x.Timestamp })
        .HasDatabaseName("IX_MaintenanceStrategyHistories_Strategy_Timestamp");
});

public sealed class MaintenancePlanRcmConfiguration() : Mapping<MaintenancePlan>(builder =>
{
    builder.Property(x => x.ScheduleMode).HasMaxLength(10).HasDefaultValue("Fixed");

    builder.Restrict(x => x.MaintenanceStrategyAssignment);
    builder.HasIndex(x => x.MaintenanceStrategyAssignmentId)
        .HasDatabaseName("IX_MaintenancePlans_MaintenanceStrategyAssignmentId");
});
