using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

/// <summary>پیوند اختیاری MaintenanceStrategy(StrategyType=CBM) به ConditionMonitoringPoint - Restrict، دقیقاً همون قرارداد کل کدبیس (رجوع کنید به
/// ConditionMonitoringConfiguration.EquipmentId).</summary>
public sealed class MaintenanceStrategyCMConfiguration() : Mapping<MaintenanceStrategy>(builder =>
{
    builder.Restrict(x => x.ConditionMonitoringPoint);

    builder.HasIndex(x => x.ConditionMonitoringPointId)
        .HasDatabaseName("IX_MaintenanceStrategies_ConditionMonitoringPointId");
});
