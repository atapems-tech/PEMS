using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

// پیکربندی‌های تازه‌ی خودارجاعِ MaintenanceGroup/ Team/Position به کلاس‌های IEntityTypeConfiguration موجودشان (MaintenanceWorkforceConfigurations.cs،
// DepartmentEmployeeConfigurations.cs) اضافه شدند - نه این‌جا، چون آن‌ها از قبل configuration اختصاصی داشتند (این فایل اولیه اشتباهاً فرض کرده بود که ندارند
// - اصلاح شد پیش از هر Migration). EmployeeAssignment یک Entity کاملاً تازه است؛ فقط همین یکی این‌جا پیکربندی می‌شود.
public sealed class EmployeeAssignmentConfiguration() : Mapping<EmployeeAssignment>(builder =>
{
    builder.Length(500, x => x.Notes);
    builder.Length(20, x => x.AssignmentType);

    builder.HasIndex(x => x.EmployeeId, "IX_EmployeeAssignments_EmployeeId");   // جست‌وجوی تخصیص‌های کارمند (همان Index قبلی)

    builder.HasIndex(x => x.EmployeeId).IsUnique().HasFilter("[IsActive] = 1 AND [IsPrimary] = 1")
        .HasDatabaseName("IX_EmployeeAssignments_EmployeeId_ActivePrimary");

    // a position never has two active holders at the same time
    builder.HasIndex(x => x.PositionId)
        .IsUnique()
        .HasFilter("[IsActive] = 1")
        .HasDatabaseName("IX_EmployeeAssignments_PositionId_ActiveOnly");

    builder.RowOf(x => x.Position, x => x.Assignments);

    builder.Restrict(x => x.Employee);
});
