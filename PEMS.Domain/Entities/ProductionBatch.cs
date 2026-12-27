using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

/// <summary>The stable identity of a produced batch. Quantity is a kept total that only ProductionRunService changes, with every ProductionOutput it saves.
/// QualityStatus goes from Produced to AwaitingQC to Released, or to Blocked or Rejected.
/// The barcode is not kept here, as with Equipment and MaterialItem: the model barcode.identity finds it (target-type = ProductionBatch, target-id =
/// ProductionBatchId).</summary>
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

    // مجموع نگهداری‌شده - فقط توسط ProductionRunService.RecordOutputAsync تغییر می‌کند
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

    // طبق بخش AA (Traceability Lifecycle در سند معماری): قلاب ژنالوژی برای فاز ۳+ -
    // ورودی‌هایی که این بچ به‌عنوان مادهٔ منبع مصرف کرده‌اند (Batch Genealogy). فاز ۱ فقط
    // این رابطه را برقرار می‌کند - موتور ژنالوژی کامل ساخته نمی‌شود.
    public ICollection<ProductionInput> ConsumedAsSourceIn { get; set; } = new List<ProductionInput>();
}
