using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class MaintenanceSpareUsage : BaseEntity
{
    public int MaintenanceSpareUsageId { get; set; }

    public int WorkOrderId { get; set; }

    public WorkOrder? WorkOrder { get; set; }

    public int MaterialItemId { get; set; }

    public MaterialItem? MaterialItem { get; set; }

    public decimal Quantity { get; set; }

    public decimal? UnitCost { get; set; }

    public decimal? TotalCost { get; set; }

    public decimal? ReturnedQuantity { get; set; }

    public DateTime UsageDate { get; set; } = DateTime.Now;

    public string? Description { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public bool IsActive { get; set; } = true;
}