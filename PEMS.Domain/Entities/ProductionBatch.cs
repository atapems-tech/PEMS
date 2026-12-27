using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class ProductionBatch : BaseEntity
{
    public int ProductionBatchId { get; set; }

    public string BatchNumber { get; set; } = string.Empty;

    public int ProductionOrderId { get; set; }
    public ProductionOrder? ProductionOrder { get; set; }

    public int ProductionRunId { get; set; }
    public ProductionRun? ProductionRun { get; set; }

    public int MaterialItemId { get; set; }
    public MaterialItem? MaterialItem { get; set; }

    public decimal Quantity { get; set; }

    public int? UomId { get; set; }
    public MaterialUOM? Uom { get; set; }

    public DateTime ProducedDate { get; set; } = DateTime.Now;

    // Produced, AwaitingQC, Released, Blocked, Rejected
    public string QualityStatus { get; set; } = "Produced";

    public string? QualityStatusReason { get; set; }
    public DateTime? QualityStatusChangedDate { get; set; }
    public int? QualityStatusChangedById { get; set; }
    public Employee? QualityStatusChangedBy { get; set; }

    public string? Notes { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public ICollection<ProductionOutput> Outputs { get; set; } = new List<ProductionOutput>();

    public ICollection<ProductionInput> ConsumedAsSourceIn { get; set; } = new List<ProductionInput>();
}
