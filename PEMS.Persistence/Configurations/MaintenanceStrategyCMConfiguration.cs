using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

/// <summary>
/// طبق «PEMS — Standards-Based Mechanical Equipment Passport & Condition Monitoring» فاز ۴:
/// پیوند اختیاری MaintenanceStrategy(StrategyType=CBM) به ConditionMonitoringPoint - Restrict،
/// دقیقاً همون قرارداد کل کدبیس (رجوع کنید به ConditionMonitoringConfiguration.EquipmentId).
/// </summary>
public sealed class MaintenanceStrategyCMConfiguration() : Mapping<MaintenanceStrategy>(builder =>
{
    builder.Restrict(x => x.ConditionMonitoringPoint);

    builder.HasIndex(x => x.ConditionMonitoringPointId)
        .HasDatabaseName("IX_MaintenanceStrategies_ConditionMonitoringPointId");
});
