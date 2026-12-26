using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class WorkOrderStatusHistoryConfiguration() : Mapping<WorkOrderStatusHistory>(builder =>
{
    builder.PartOf(x => x.WorkOrder);

    builder.Restrict(x => x.ChangedBy);
});
