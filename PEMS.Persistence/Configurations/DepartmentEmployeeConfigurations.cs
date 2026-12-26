using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class DepartmentConfiguration() : Mapping<Department>(builder =>
{
    builder.Length(30, x => x.Code);
    builder.Length(150, x => x.Name);

    // Master data: Department should not be duplicated.
    builder.HasIndex(x => x.Name).IsUnique();

    // طبق سند RBAC-ABAC Authorization Architecture بخش ۲: سلسله‌مراتب خودارجاع - Restrict
    // تا حذف یک دپارتمان والد، زیرمجموعه‌هایش را یتیم/آبشاری حذف نکند
    builder.Restrict(x => x.ParentDepartment);
});

public sealed class EmployeeConfiguration() : Mapping<Employee>(builder =>
{
    // PersonnelCode is optional because some employees/contractors may not
    // have a personnel code at onboarding time. Non-empty codes remain unique.
    builder.Property(x => x.PersonnelCode)
        .HasMaxLength(50)
        .IsRequired(false);

    builder.Length(100, x => x.FirstName, x => x.LastName, x => x.Shift);

    // طبق «Employee Details — Stitch UI Redesign»: فیلدهای افزایشی پروفایل
    builder.Length(200, x => x.Location);
    builder.Length(500, x => x.HomeAddress);

    builder.HasIndex(x => x.PersonnelCode)
        .IsUnique()
        .HasFilter("[PersonnelCode] IS NOT NULL AND [PersonnelCode] <> ''");

    // Department and Discipline are master data. Their removal must never
    // cascade into historical Employee records.
    builder.Restrict(x => x.Department, x => x.Discipline);

    // طبق سند RBAC-ABAC Authorization Architecture بخش ۳: لینک اختیاری به رکورد واقعی Position
    builder.HasOne(x => x.PositionRef)
        .WithMany()
        .HasForeignKey(x => x.PositionId)
        .OnDelete(DeleteBehavior.Restrict);
});

public sealed class PositionConfiguration() : Mapping<Position>(builder =>
{
    builder.Length(150, x => x.Title);
    builder.Length(500, x => x.Description);
    builder.Length(50, x => x.PositionCode);

    builder.HasIndex(x => x.PositionCode).IsUnique().HasFilter("[PositionCode] IS NOT NULL");
    builder.RowOf(x => x.ParentPosition, x => x.ChildPositions);

    builder.Restrict(x => x.Department);

    // طبق «PEMS Dynamic Maintenance Organization» بخش ۱۴-۱۶: یک سمت معمولاً جای مشخصی در
    // سلسله‌مراتب تعمیرونگهداری دارد (مثلاً «سرگروه»/«سرشیفت» زیر یک Team). Null یعنی سمت
    // عمومی/سطح دپارتمان (رفتار امروز، دست‌نخورده) - این فقط یک ستون اضافه است، جایگزین
    // DepartmentId نیست.
    builder.RowOf(x => x.Team, x => x.Positions);
});
