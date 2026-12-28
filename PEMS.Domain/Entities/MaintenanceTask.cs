using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class MaintenanceTask : BaseEntity
{
    public int MaintenanceTaskId { get; set; }

    public int JobPlanId { get; set; }
    public JobPlan? JobPlan { get; set; }

    public int TaskNumber { get; set; }

    public string Title { get; set; } = string.Empty;

    public string? Description { get; set; }

    public int? EstimatedDurationMinutes { get; set; }

    public bool IsActive { get; set; } = true;
}
