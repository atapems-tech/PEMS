using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class JobPlan : BaseEntity
{
    public int JobPlanId { get; set; }

    public string JobPlanNumber { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string? Scope { get; set; }

    public decimal? EstimatedDurationHours { get; set; }

    public string? SafetyRequirements { get; set; }

    public int? EquipmentClassId { get; set; }
    public EquipmentClass? EquipmentClass { get; set; }

    public int? MaintenanceActivityId { get; set; }
    public MaintenanceActivity? MaintenanceActivity { get; set; }

    public int? StandardReferenceId { get; set; }
    public StandardReference? StandardReference { get; set; }

    public bool PermitRequired { get; set; }

    public bool LOTORequired { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public ICollection<MaintenanceTask> Tasks { get; set; } = new List<MaintenanceTask>();
}
