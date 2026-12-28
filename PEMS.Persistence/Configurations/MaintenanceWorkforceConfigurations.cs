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

public sealed class WorkOrderAssignmentConfiguration() : Mapping<WorkOrder>(builder =>
{
    builder.HasIndex(x => x.WorkOrderNumber).IsUnique();

    builder.Restrict(x => x.Equipment, x => x.AssignedEmployee);
});
