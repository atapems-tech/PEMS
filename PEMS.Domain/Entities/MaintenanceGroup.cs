using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class MaintenanceGroup : BaseEntity
{
    public int MaintenanceGroupId { get; set; }

    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public int DisciplineId { get; set; }
    public Discipline? Discipline { get; set; }

    public int? ParentMaintenanceGroupId { get; set; }
    public MaintenanceGroup? ParentMaintenanceGroup { get; set; }
    public ICollection<MaintenanceGroup> Children { get; set; } = new List<MaintenanceGroup>();

    public string? Description { get; set; }

    public bool IsSystemDefault { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;
}
