using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class MaterialCategoryConfiguration() : Mapping<MaterialCategory>(builder =>
{
    builder.Length(30, x => x.Code);
    builder.Length(150, x => x.Name);

    builder.HasIndex(x => x.Code).IsUnique();

    builder.HasOne(x => x.Parent)
        .WithMany(x => x.Children)
        .HasForeignKey(x => x.ParentCategoryId)
        .OnDelete(DeleteBehavior.Restrict);
});

public sealed class MaterialUOMConfiguration() : Mapping<MaterialUOM>(builder =>
{
    builder.Length(20, x => x.Code);
    builder.Length(100, x => x.Name);
    builder.Stored("decimal(18,6)", x => x.ConversionFactor);

    builder.HasIndex(x => x.Code).IsUnique();
});

public sealed class MaterialItemConfiguration() : Mapping<MaterialItem>(builder =>
{
    builder.Length(100, x => x.MaterialCode);

    // طبق ممیزی «MaterialItems.Description String-Length Integrity»: سقف ۵۰۰ کاراکتری قبلی نه
    // در هیچ Migration/کامنت/Validation Attribute ای مستند بود و نه یک قاعده‌ی کسب‌وکار واقعی
    // داشت - همون Migration اولیه (MaterialMaster) که آن را ساخته، دقیقاً همان لحظه Description
    // را روی MaterialCategory و MaterialUOM بدون سقف (nvarchar(max)) گذاشته بود. داده‌ی واقعی
    // MRS (۱۱٬۸۳۰ ردیف Stage شده) نشان داد شرح‌های واقعی مهندسی (به‌خصوص کابل/ابزار دقیق دوزبانه)
    // به ۵۴۰ کاراکتر هم می‌رسند و رشد می‌کنند - نه یک مقدار پرت اشتباه. پس به‌جای انتخاب یک عدد
    // ثابت دلبخواهی دیگر (۱۰۰۰? ۲۰۰۰?)، Description مثل بقیه‌ی فیلدهای متنی آزاد همین Entity
    // (Specification, Model, Manufacturer, LongDescription, MaterialGrade, Size) بدون سقف
    // (nvarchar(max)) می‌شود - هماهنگ با الگوی از پیش موجود همین جدول، نه یک استثنا.
    builder.Property(x => x.Description).IsRequired();

    builder.HasIndex(x => x.MaterialCode).IsUnique();

    builder.Restrict(x => x.Category, x => x.Discipline, x => x.Uom, x => x.Vendor);
});
