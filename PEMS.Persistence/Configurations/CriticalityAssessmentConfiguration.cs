using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

/// <summary>
/// طبق «PEMS Phase 7.6»: طبق تجربه‌ی مستقیم فاز ۷ (RcmReviewRecommendations - خطای SQL Server
/// "may cause cycles or multiple cascade paths")، هر دو FK این‌جا عمداً Restrict هستند:
/// SupersededByAssessmentId چون خودارجاع است (Cascade روی خودارجاع همیشه توسط SQL Server رد
/// می‌شود)، و EquipmentId چون یک رکورد ارزیابی/شواهد هرگز نباید با حذف زنجیره‌ای Equipment
/// بی‌صدا ناپدید شود (همان استدلال CalibrationHistoryConfiguration/RcmReviewRecommendationConfiguration).
/// </summary>
public sealed class CriticalityAssessmentConfiguration() : Mapping<CriticalityAssessment>(builder =>
{
    builder.Restrict(x => x.Equipment, x => x.SupersededByAssessment);

    // طبق بند ۹/۲۳: صفحه‌بندی Queue بر اساس Status/Equipment فیلتر می‌شود - همان الگوی
    // Query جدید این فاز.
    builder.HasIndex(x => new { x.EquipmentId, x.Status })
        .HasDatabaseName("IX_CriticalityAssessments_EquipmentId_Status");
});
