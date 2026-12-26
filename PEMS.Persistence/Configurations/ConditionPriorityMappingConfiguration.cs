using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

/// <summary>
/// طبق «PEMS — Equipment Passport Audit & CBM» فاز ۱ ممیزی §3.7: هر وضعیت (Condition) دقیقاً یک
/// Priority پیش‌فرض دارد - ایندکس Unique جلوگیری می‌کند از این‌که دو ردیف متناقض برای یک Condition
/// ثبت شود.
/// </summary>
public sealed class ConditionPriorityMappingConfiguration() : Mapping<ConditionPriorityMapping>(builder =>
{
    builder.Length(50, x => x.Condition);
    builder.Length(20, x => x.Priority);

    builder.HasIndex(x => x.Condition).IsUnique();
});
