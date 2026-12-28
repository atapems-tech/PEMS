using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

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
