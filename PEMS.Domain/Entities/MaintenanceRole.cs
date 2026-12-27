using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class MaintenanceRole : BaseEntity
{
    public int MaintenanceRoleId { get; set; }

    public string Name { get; set; } = string.Empty;

    public int DisciplineId { get; set; }
    public Discipline? Discipline { get; set; }

    // Junior, Senior, Lead
    public string Level { get; set; } = "Junior";

    public bool IsCrewLeadRole { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;
}
