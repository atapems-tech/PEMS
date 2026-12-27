using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class Crew : BaseEntity
{
    public int CrewId { get; set; }

    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public int? WorkOrderId { get; set; }
    public WorkOrder? WorkOrder { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;

}
