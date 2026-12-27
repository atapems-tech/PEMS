using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

/// <summary>پیکربندی Enterprise Document Core (Table-Per-Type) و انواع تخصصی آن - طبق استاندارد جدید (Volume V): یک کلاس به‌ازای هر Entity، همه در یک فایل
/// چون به‌شدت به‌هم مرتبط‌اند (خانواده‌ی Document).</summary>
public sealed class DocumentConfiguration() : Mapping<Document>(builder =>
{
    builder.Restrict(x => x.Project, x => x.Discipline);

    builder.RestrictBy(x => x.FrozenByEmployee, x => x.FrozenById);
    builder.RestrictBy(x => x.UnfrozenByEmployee, x => x.UnfrozenById);

    builder.HasIndex(x => new { x.IsActive, x.DisciplineId, x.CreatedDate });
    builder.HasIndex(x => new { x.IsActive, x.ProjectId, x.CreatedDate });
    builder.HasIndex(x => new { x.IsActive, x.Status });

    // جلوگیری از تکرار شماره‌ی مدرک در سطح دیتابیس - چه از مسیر خودکار (NumberingService اتمیک) چه از مسیر شماره‌گذاری دستی (CanManualNumber). فیلتر روی
    // مقادیر غیرخالی چون بعضی رکوردهای قدیمی/تست ممکن است DocumentNo خالی داشته باشند و SQL Server یک ایندکس Unique معمولی بیش از یک NULL/خالی را رد می‌کند.
    builder.HasIndex(x => x.DocumentNo)
        .IsUnique()
        .HasFilter("[DocumentNo] IS NOT NULL AND [DocumentNo] <> ''");
});

/// <summary>طبق بخش G ممیزی (بند ۲۲ - Numbering Regression: «No duplicate formal transmittal numbers»): چک برنامه‌ای یکتایی به‌تنهایی کافی نیست، چون یک
/// پنجره‌ی Race واقعی دارد (دو درخواست هم‌زمان می‌توانند هر دو از این چک با موفقیت رد شوند، قبل از این‌که هیچ‌کدام Commit شود). دقیقاً هم‌الگو با DocumentNo
/// بالا: یکتایی واقعی فقط با ایندکس Unique سطح دیتابیس تضمین می‌شود.</summary>
public sealed class TransmittalConfiguration() : Mapping<Transmittal>(builder =>
{
    builder.HasIndex(x => x.TransmittalNo)
        .IsUnique()
        .HasFilter("[TransmittalNo] IS NOT NULL AND [TransmittalNo] <> ''");
});

/// <summary>هر دو FK جدید Restrict هستند (نه Cascade) طبق قرارداد این نشست - حذف یک DocumentRevision/DocumentAttachment/Employee هرگز نباید تاریخچه‌ی یک
/// Transmittal صادرشده را خودکار پاک کند.</summary>
public sealed class TransmittalItemConfiguration() : Mapping<TransmittalItem>(builder =>
{
    builder.Restrict(x => x.DocumentRevision, x => x.DocumentAttachment);
});

public sealed class TransmittalRecipientConfiguration() : Mapping<TransmittalRecipient>(builder =>
{
    builder.Restrict(x => x.AcknowledgedBy);
});

public sealed class EngineeringDocumentConfiguration() : Mapping<EngineeringDocument>(builder =>
{
    builder.ToTable("EngineeringDocuments");

    builder.RowOf(x => x.Vendor, x => x.EngineeringDocuments);

    builder.RowOf(x => x.RelatedMR, x => x.EngineeringDocuments);

    builder.RowOf(x => x.Equipment, x => x.EngineeringDocuments);

    builder.RowOf(x => x.Contract, x => x.EngineeringDocuments);

    builder.RestrictBy(x => x.PreparedByEmployee, x => x.PreparedById);
    builder.RestrictBy(x => x.CheckedByEmployee, x => x.CheckedById);
    builder.RestrictBy(x => x.ApprovedByEmployee, x => x.ApprovedById);
});

public sealed class ContractDocumentConfiguration() : Mapping<ContractDocument>(builder =>
{
    builder.ToTable("ContractDocuments");

    builder.Restrict(x => x.Contract);
});

public sealed class MaintenanceDocumentConfiguration() : Mapping<MaintenanceDocument>(builder =>
{
    builder.ToTable("MaintenanceDocuments");

    builder.Restrict(x => x.Equipment, x => x.WorkOrder);
});

/// <summary>پیوست یک مدرک اختیاراً می‌تواند به یک رویژن مشخص وصل شود. Restrict (نه Cascade) طبق قرارداد این نشست برای جلوگیری از ریسک چرخه‌ی Cascade چندگانه
/// در SQL Server - حذف یک رویژن نباید پیوست‌هایش را خودکار حذف کند.</summary>
public sealed class DocumentAttachmentRevisionConfiguration() : Mapping<DocumentAttachment>(builder =>
{
    builder.RowOf(x => x.DocumentRevision, x => x.Attachments);
});

/// <summary>پاسخ کارفرما مخصوص یک رویژن - Restrict (نه Cascade) طبق قرارداد این نشست، تا حذف یک نامه هرگز تاریخچه‌ی پاسخ کارفرمای یک رویژن را خودکار پاک
/// نکند.</summary>
public sealed class DocumentRevisionClientReviewConfiguration() : Mapping<DocumentRevision>(builder =>
{
    builder.Restrict(x => x.ClientReviewLetter);
});
