using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

/// <summary>FKهای پروفایل به جداول مرجع اختیاری و Restrict هستند (همان قرارداد FailureTaxonomyConfigurations): رکورد پایش وضعیت هرگز به‌خاطر حذف پروفایل ناپدید نمی‌شود.</summary>
public sealed class EvaluationProfileConfiguration() : Mapping<EvaluationProfile>(builder =>
{
    builder.HasIndex(x => x.Code).IsUnique();

    builder.Restrict(x => x.StandardReference, x => x.EquipmentClass);

    builder.HasIndex(x => new { x.VariableType, x.EquipmentClassId, x.IsActive })
        .HasDatabaseName("IX_EvaluationProfiles_VariableType_EquipmentClassId_IsActive");
});

public sealed class EvaluationLimitConfiguration() : Mapping<EvaluationLimit>(builder =>
{
    // فرزند مستقیم پروفایل - بدون مسیر چندگانه به Equipment، پس Cascade امن است.
    builder.PartOf(x => x.EvaluationProfile, x => x.Limits);

    builder.HasIndex(x => new { x.EvaluationProfileId, x.Status })
        .HasDatabaseName("IX_EvaluationLimits_EvaluationProfileId_Status");
});
