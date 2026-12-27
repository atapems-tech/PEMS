using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

/// <summary>What is to be produced; the product is a MaterialItem. An order may have several runs.
/// Status is a text: Draft, Planned, Released, InProgress, OnHold, Completed, Closed, Cancelled. Only ProductionRunService sets InProgress, at the first run that starts,
/// so an order never shows as running without a run.</summary>
public class ProductionOrder : BaseEntity
{
    public int ProductionOrderId { get; set; }

    public string OrderNumber { get; set; } = string.Empty;

    public int MaterialItemId { get; set; }
    public MaterialItem? MaterialItem { get; set; }

    public int? ProductionProductId { get; set; }
    public ProductionProduct? ProductionProduct { get; set; }

    public decimal PlannedQuantity { get; set; }

    public int? UomId { get; set; }
    public MaterialUOM? Uom { get; set; }

    public DateTime? PlannedStartDate { get; set; }
    public DateTime? PlannedFinishDate { get; set; }
    public DateTime? ActualStartDate { get; set; }
    public DateTime? ActualFinishDate { get; set; }

    public string Status { get; set; } = "Draft";

    // طبق «Hold/Resume»: وضعیت قبل از تعلیق، تا Resume دقیقاً به همان‌جا برگردد (نه همیشه InProgress)
    public string? PreHoldStatus { get; set; }

    public int ProductionWorkCenterId { get; set; }
    public ProductionWorkCenter? ProductionWorkCenter { get; set; }

    // اختیاری - اگر خالی باشد، تجهیز اصلیِ ProductionWorkCenter استفاده می‌شود
    public int? EquipmentId { get; set; }
    public Equipment? Equipment { get; set; }

    public int? ResponsibleEmployeeId { get; set; }
    public Employee? ResponsibleEmployee { get; set; }

    public string? Notes { get; set; }
    public string? CancellationReason { get; set; }
    public string? HoldReason { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public ICollection<ProductionRun> ProductionRuns { get; set; } = new List<ProductionRun>();
}
