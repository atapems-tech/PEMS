using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class IrnReceipt : BaseEntity
{
    public int IrnReceiptId { get; set; }

    public string IrnNumber { get; set; } = string.Empty;

    public string Status { get; set; } = "Draft";

    public int VendorId { get; set; }
    public Vendor? Vendor { get; set; }

    public DateTime ReceivingDate { get; set; } = DateTime.Now;

    public int WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }

    public int? PurchaseOrderId { get; set; }
    public PurchaseOrder? PurchaseOrder { get; set; }

    public int? MrsImportBatchId { get; set; }
    public MrsImportBatch? MrsImportBatch { get; set; }

    public int ReceivedById { get; set; }
    public Employee? ReceivedBy { get; set; }

    public string? Notes { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;
}
