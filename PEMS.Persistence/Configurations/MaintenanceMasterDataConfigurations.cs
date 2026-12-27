using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

/// <summary>پیکربندی EF Core برای ۵ Master Data جدید + ۳ جدول الحاقی کاربردپذیری. طبق بند ۱۹ (Data Quality Rules): Code هرکدام Unique است (نه Count()+1)، و
/// جدول‌های الحاقی با کلید ترکیبی (بدون Id مجزا) رابطه‌ی چند-به-چند را داده‌محور نگه می‌دارند.</summary>
public sealed class MaintenanceTypeConfiguration() : Mapping<MaintenanceType>(builder =>
{
    builder.Length(30, x => x.Code);
    builder.Length(150, x => x.Name, x => x.NameFa);

    builder.HasIndex(x => x.Code).IsUnique();
});

public sealed class MaintenanceStrategyTypeConfiguration() : Mapping<MaintenanceStrategyType>(builder =>
{
    builder.Length(30, x => x.Code);
    builder.Length(150, x => x.Name, x => x.NameFa);

    builder.HasIndex(x => x.Code).IsUnique();
});

public sealed class EquipmentClassConfiguration() : Mapping<EquipmentClass>(builder =>
{
    builder.Length(30, x => x.Code);
    builder.Length(150, x => x.Name, x => x.NameFa);

    builder.HasIndex(x => x.Code).IsUnique();
});

public sealed class StandardReferenceConfiguration() : Mapping<StandardReference>(builder =>
{
    builder.Length(30, x => x.Code);
    builder.Length(50, x => x.Organization, x => x.StandardNumber);
    builder.Length(300, x => x.Title, x => x.TitleFa);
    builder.Length(100, x => x.Category);

    // HasDefaultValue صریح، چون فقط CLR-Default (initializer) روی رکوردهای امروز که این ستون تازه را می‌گیرند اعمال نمی‌شود - Migration بدون این خط مقدار
    // خالی "" را برای استانداردهای موجود می‌نشاند، نه "Current" (الگوی دقیقاً همان NodeKind در MaintenanceWorkforceConfigurations).
    builder.Property(x => x.Status).HasMaxLength(30).IsRequired().HasDefaultValue("Current");

    builder.HasIndex(x => x.Code).IsUnique();
    builder.HasIndex(x => new { x.Organization, x.StandardNumber }).IsUnique();
});

public sealed class MaintenanceActivityConfiguration() : Mapping<MaintenanceActivity>(builder =>
{
    builder.Length(50, x => x.Code);
    builder.Length(200, x => x.Name, x => x.NameFa);

    builder.HasIndex(x => x.Code).IsUnique();

    // an activity never stands without a group
    builder.Restrict(x => x.MaintenanceGroup, x => x.MaintenanceType);
});

public sealed class MaintenanceActivityEquipmentClassConfiguration() : Mapping<MaintenanceActivityEquipmentClass>(builder =>
{
    builder.HasKey(x => new { x.MaintenanceActivityId, x.EquipmentClassId });

    builder.PartOf(x => x.MaintenanceActivity, x => x.ApplicableEquipmentClasses);

    builder.Restrict(x => x.EquipmentClass);
});

public sealed class MaintenanceActivityStrategyTypeConfiguration() : Mapping<MaintenanceActivityStrategyType>(builder =>
{
    builder.HasKey(x => new { x.MaintenanceActivityId, x.MaintenanceStrategyTypeId });

    builder.PartOf(x => x.MaintenanceActivity, x => x.ApplicableStrategyTypes);

    builder.Restrict(x => x.MaintenanceStrategyType);
});

public sealed class MaintenanceActivityStandardReferenceConfiguration() : Mapping<MaintenanceActivityStandardReference>(builder =>
{
    builder.HasKey(x => new { x.MaintenanceActivityId, x.StandardReferenceId });

    builder.PartOf(x => x.MaintenanceActivity, x => x.ApplicableStandardReferences);

    builder.Restrict(x => x.StandardReference);
});

public sealed class EquipmentClassLinkConfiguration() : Mapping<Equipment>(builder =>
{
    builder.RestrictBy(x => x.EquipmentClassRef, x => x.EquipmentClassId);
});

public sealed class MaintenanceStrategyTypeLinkConfiguration() : Mapping<MaintenanceStrategy>(builder =>
{
    builder.RestrictBy(x => x.MaintenanceStrategyTypeRef, x => x.MaintenanceStrategyTypeId);
});
