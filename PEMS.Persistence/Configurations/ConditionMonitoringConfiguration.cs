using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

/// <summary>FK به Equipment عمداً Restrict است - رکورد پایش وضعیت هرگز نباید با حذف زنجیره‌ای Equipment بی‌صدا ناپدید شود.</summary>
public sealed class ConditionMonitoringPointConfiguration() : Mapping<ConditionMonitoringPoint>(builder =>
{
    builder.Restrict(x => x.Equipment);

    builder.Restrict(x => x.EvaluationProfile);

    builder.HasIndex(x => x.EquipmentId)
        .HasDatabaseName("IX_ConditionMonitoringPoints_EquipmentId");
});
