using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class WorkOrderDisciplineReferralConfiguration() : Mapping<WorkOrderDisciplineReferral>(builder =>
{
    builder.HasIndex(x => new { x.WorkOrderId, x.DisciplineId, x.CycleNumber }).IsUnique();

    builder.Restrict(x => x.WorkOrder, x => x.Discipline);
});

public sealed class WorkOrderDisciplineFindingConfiguration() : Mapping<WorkOrderDisciplineFinding>(builder =>
{
    builder.Length(20, x => x.Decision);

    builder.Restrict(x => x.WorkOrder, x => x.Discipline);
});
