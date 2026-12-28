using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class MaintenanceRoleConfiguration() : Mapping<MaintenanceRole>(builder =>
{
    builder.Length(150, x => x.Name);
    builder.Length(20, x => x.Level);

    builder.HasIndex(x => new { x.DisciplineId, x.Name }).IsUnique();

    builder.Restrict(x => x.Discipline);
});

public sealed class MaintenanceGroupConfiguration() : Mapping<MaintenanceGroup>(builder =>
{
    builder.Length(30, x => x.Code);
    builder.Length(150, x => x.Name);

    builder.HasIndex(x => x.Code).IsUnique();
    builder.HasIndex(x => x.Name).IsUnique();

    builder.Restrict(x => x.Discipline);

    builder.RowOf(x => x.ParentMaintenanceGroup, x => x.Children);
});

public sealed class TeamConfiguration() : Mapping<Team>(builder =>
{
    builder.Length(30, x => x.Code);
    builder.Length(150, x => x.Name);
    // HasDefaultValue صریح چون فقط CLR-Default (initializer) روی رکوردهای امروز که ستون تازه‌ای می‌گیرند اعمال نمی‌شود؛ Migration بدون این خط مقدار خالی ""
    // را برای تیم‌های موجود می‌نشاند، نه "Team".
    builder.Property(x => x.NodeKind).HasMaxLength(30).IsRequired().HasDefaultValue("Team");

    builder.HasIndex(x => x.Code).IsUnique();
    builder.HasIndex(x => x.Name).IsUnique();

    builder.Restrict(x => x.MaintenanceGroup, x => x.SupervisorEmployee);

    builder.HasMany(x => x.Members)
        .WithOne(x => x.Team)
        .HasForeignKey(x => x.TeamId)
        .OnDelete(DeleteBehavior.Restrict);

    builder.RowOf(x => x.ParentTeam, x => x.Children);
});

// جایگزین MaintenanceCrewMemberConfiguration - طبق بند ۷ سند (جلوگیری از Duplicate Membership فعال)، Unique Index فقط شرطی روی رکوردهای فعال اعمال می‌شود تا
// Reactivate بعد از ترک تیم ممکن بماند.
public sealed class TeamMemberConfiguration() : Mapping<TeamMember>(builder =>
{
    builder.HasIndex(x => new { x.TeamId, x.EmployeeId, x.IsActive })
        .IsUnique()
        .HasFilter("[IsActive] = 1");

    builder.Restrict(x => x.Employee, x => x.Role);
});

public sealed class EmployeeLaborRateConfiguration() : Mapping<EmployeeLaborRate>(builder =>
{
    builder.Length(20, x => x.RateType);
    builder.Length(10, x => x.Currency);
    builder.Stored("decimal(18,2)", x => x.Rate);

    builder.Restrict(x => x.Employee);
});

public sealed class WorkOrderLaborConfiguration() : Mapping<WorkOrderLabor>(builder =>
{
    builder.Stored("decimal(10,2)", x => x.RegularHours, x => x.OvertimeHours);
    builder.Stored("decimal(18,2)", x => x.Rate, x => x.OvertimeRate, x => x.LaborCost);

    builder.RowOf(x => x.WorkOrder, x => x.LaborEntries);

    builder.Restrict(x => x.Employee, x => x.Team);
});

public sealed class WorkOrderAssignmentConfiguration() : Mapping<WorkOrder>(builder =>
{
    builder.HasIndex(x => x.WorkOrderNumber).IsUnique();

    builder.Restrict(x => x.Equipment, x => x.MaintenancePlan, x => x.AssignedTeam, x => x.AssignedEmployee);
});
