using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class WorkOrderChangeLogConfiguration() : Mapping<WorkOrderChangeLog>(builder =>
{
    builder.HasIndex(x => new { x.WorkOrderId, x.ChangedDate });
    builder.HasIndex(x => x.IsSecurityEvent);
});
