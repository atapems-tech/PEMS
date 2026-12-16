using Microsoft.Extensions.DependencyInjection;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Seed;

/// <summary>
/// قالب‌های آماده‌ی نامه‌ی داخلی (درخواست، اطلاع‌رسانی، ابلاغ سیاست، تایید، پیشنهاد، ابلاغیه‌ی رسمی، گزارش وضعیت).
/// فقط افزودنی و Idempotent: قالبی که با همین نام و نوع وجود دارد (فعال یا غیرفعال) دست‌نخورده می‌ماند، پس اگر مدیر قالبی را ویرایش
/// یا غیرفعال کند، اجرای بعدی برنامه آن را برنمی‌گرداند. نشانه‌ها ({{Date}}، {{SenderName}} ...) هنگام باز کردن فرم جایگزین می‌شوند.
/// </summary>
public static class LetterTemplateSeeder
{
    /// <summary>SCRUM-1147: the templates are the reference-data definition reference-data/core/letter-template.json (owner application, matched by Name and LetterType), applied by ReferenceDataApplier.</summary>
    public static Task SeedAsync(IServiceProvider services)
        => PEMS.Persistence.Definitions.ReferenceDataCatalog.ApplyAsync(services.GetRequiredService<PEMSDbContext>(), "letter-template");
}
