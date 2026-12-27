using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

/// <summary>FK به Equipment عمداً Restrict است - رکورد پایش وضعیت هرگز نباید با حذف زنجیره‌ای Equipment بی‌صدا ناپدید شود. FK از ConditionReading به
/// ConditionMonitoringPoint یک مسیر ساده‌ی والد-فرزند است، پس Cascade امن است (بدون ریسک چرخه/مسیر چندگانه).</summary>
public sealed class ConditionMonitoringPointConfiguration() : Mapping<ConditionMonitoringPoint>(builder =>
{
    builder.Restrict(x => x.Equipment);

    builder.Restrict(x => x.EvaluationProfile);

    builder.HasIndex(x => x.EquipmentId)
        .HasDatabaseName("IX_ConditionMonitoringPoints_EquipmentId");
});

public sealed class ConditionReadingConfiguration() : Mapping<ConditionReading>(builder =>
{
    builder.PartOf(x => x.ConditionMonitoringPoint, x => x.Readings);

    // HasDefaultValue صریح - بدون آن، قرائت‌های موجود این ستون تازه را "" می‌گیرند نه "NotEvaluated" (بند ۲۹: هرگز نباید به‌صورت خاموش Normal/خالی فرض شود).
    builder.Property(x => x.EvaluationStatus).HasMaxLength(30).IsRequired().HasDefaultValue("NotEvaluated");

    builder.HasIndex(x => new { x.ConditionMonitoringPointId, x.ReadingDate })
        .HasDatabaseName("IX_ConditionReadings_PointId_ReadingDate");

    // پیوند اختیاری - حذف یک Instrument نباید هیچ قرائت تاریخی را پاک کند (Append-only).
    builder.Restrict(x => x.Instrument);
});
