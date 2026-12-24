using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

/// <summary>
/// طبق «PEMS — Standards-Based Mechanical Equipment Passport &amp; Condition Monitoring» فاز ۱/بند ۳۶:
/// Finding به شش جدول مستقل پیوند دارد (Equipment، ConditionReading، InspectionRecord، FailureMode،
/// FailureCause، WorkRequest) - همه Restrict، دقیقاً همان قرارداد کل کدبیس برای EquipmentId
/// (رجوع کنید به ConditionMonitoringConfiguration/CriticalityAssessmentConfiguration/...). Cascade
/// اینجا هرگز مناسب نیست چون Finding یک فرزند انحصاری هیچ‌کدام از این والدین نیست.
/// </summary>
public class FindingConfiguration : IEntityTypeConfiguration<Finding>
{
    public void Configure(EntityTypeBuilder<Finding> builder)
    {
        builder.Restrict(x => x.Equipment, x => x.ConditionReading, x => x.InspectionRecord, x => x.FailureMode, x => x.FailureCause, x => x.WorkRequest);

        builder.HasIndex(x => x.EquipmentId)
            .HasDatabaseName("IX_Findings_EquipmentId");

        builder.HasIndex(x => x.Status)
            .HasDatabaseName("IX_Findings_Status");
    }
}
