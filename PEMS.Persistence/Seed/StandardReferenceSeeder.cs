using Microsoft.Extensions.DependencyInjection;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Seed;

/// <summary>
/// طبق «PEMS — Enterprise Maintenance Master Data &amp; Standards Implementation» بند ۲/۱۰: فقط
/// ابرداده‌ی استانداردها (سازمان/شماره/عنوان/دسته/توضیح کاربردی کوتاه) - هیچ متن دارای Copyright
/// خودِ استاندارد این‌جا ذخیره نشده است؛ Description ها صرفاً توضیح می‌دهند این استاندارد برای
/// چه کاربردی در PEMS مرجع قرار گرفته، نه محتوای استاندارد.
/// </summary>
public static class StandardReferenceSeeder
{
    /// <summary>SCRUM-1183 (Robust DEC B6): the rows are the reference-data definition reference-data/core/standard-reference.json (owner platform), applied by ReferenceDataApplier.</summary>
    public static Task SeedAsync(IServiceProvider services)
        => PEMS.Persistence.Definitions.ReferenceDataCatalog.ApplyAsync(services.GetRequiredService<PEMSDbContext>(), "standard-reference");
}
