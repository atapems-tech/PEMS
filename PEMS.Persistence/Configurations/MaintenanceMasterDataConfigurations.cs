using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

/// <summary>
/// طبق «PEMS — Enterprise Maintenance Master Data &amp; Standards Implementation»: پیکربندی EF
/// Core برای ۵ Master Data جدید + ۳ جدول الحاقی کاربردپذیری. طبق بند ۱۹ (Data Quality Rules):
/// Code هرکدام Unique است (نه Count()+1)، و جدول‌های الحاقی با کلید ترکیبی (بدون Id مجزا) رابطه‌ی
/// چند-به-چند را داده‌محور نگه می‌دارند.
/// </summary>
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

    // طبق فاز ۱ سند CM: HasDefaultValue صریح، چون فقط CLR-Default (initializer) روی
    // رکوردهای امروز که این ستون تازه را می‌گیرند اعمال نمی‌شود - Migration بدون این خط
    // مقدار خالی "" را برای استانداردهای موجود می‌نشاند، نه "Current" (الگوی دقیقاً همان
    // NodeKind در MaintenanceWorkforceConfigurations).
    builder.Property(x => x.Status).HasMaxLength(30).IsRequired().HasDefaultValue("Current");

    // طبق بند ۱۹: «duplicate standard references are prohibited»
    builder.HasIndex(x => x.Code).IsUnique();
    builder.HasIndex(x => new { x.Organization, x.StandardNumber }).IsUnique();
});

public sealed class MaintenanceActivityConfiguration() : Mapping<MaintenanceActivity>(builder =>
{
    // طبق ممیزی این پاس: برخلاف بقیه‌ی Master Data (که کدهای کوتاهی مثل "CONDITION_BASED"
    // دارند)، کد فعالیت‌ها می‌تواند توصیفی و طولانی باشد (مثلاً "ACT_DAMAGE_MECHANISM_
    // ASSESSMENT" = ۳۲ کاراکتر) - با ۳۰ کاراکتر Insert واقعی روی SQL Server با خطای
    // Truncation شکست می‌خورد (که کل Batch Seed را می‌شکند، نه فقط همون یک ردیف).
    builder.Length(50, x => x.Code);
    builder.Length(200, x => x.Name, x => x.NameFa);

    builder.HasIndex(x => x.Code).IsUnique();

    // طبق بند ۱۹: «orphan Maintenance Activities are prohibited» - Group همیشه اجباری است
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

// طبق بند ۱۷: ارتباط افزودنی/اختیاری Equipment → EquipmentClass (Nullable، بدون شکستن هیچ
// کد/Import موجودی که فقط EquipmentType رشته‌ای را می‌نویسد)
public sealed class EquipmentClassLinkConfiguration() : Mapping<Equipment>(builder =>
{
    builder.HasOne(x => x.EquipmentClassRef)
        .WithMany()
        .HasForeignKey(x => x.EquipmentClassId)
        .OnDelete(DeleteBehavior.Restrict);
});

// طبق بند ۹: ارتباط افزودنی/اختیاری MaintenanceStrategy (رکورد تراکنشی RCM) → MaintenanceStrategyType
public sealed class MaintenanceStrategyTypeLinkConfiguration() : Mapping<MaintenanceStrategy>(builder =>
{
    builder.HasOne(x => x.MaintenanceStrategyTypeRef)
        .WithMany()
        .HasForeignKey(x => x.MaintenanceStrategyTypeId)
        .OnDelete(DeleteBehavior.Restrict);
});
