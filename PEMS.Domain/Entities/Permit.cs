using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class Permit : BaseEntity
{
    public int PermitId { get; set; }

    public string PermitNumber { get; set; } = string.Empty;

    // Cold Work, Hot Work, Confined Space, Electrical, Excavation, Working at Height, Radiography, Line Breaking, Other - رشته‌ی ساده + اعتبارسنجی سمت سرور،
    // همون الگوی WorkOrderType/Priority در این پروژه؛ نه Enum و نه جدول Lookup جدید.
    public string PermitType { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string? Description { get; set; }

    public int? EquipmentId { get; set; }
    public Equipment? Equipment { get; set; }

    public int? FunctionalLocationId { get; set; }
    public FunctionalLocation? FunctionalLocation { get; set; }

    public int? WorkOrderId { get; set; }
    public WorkOrder? WorkOrder { get; set; }

    public int RequestedByEmployeeId { get; set; }
    public Employee? RequestedByEmployee { get; set; }

    public int? PermitIssuerEmployeeId { get; set; }
    public Employee? PermitIssuerEmployee { get; set; }

    public int? PermitReceiverEmployeeId { get; set; }
    public Employee? PermitReceiverEmployee { get; set; }

    // Draft, Submitted, UnderReview, Approved, Issued, Active, Suspended, Closed, Cancelled, Rejected, Revoked
    public string Status { get; set; } = "Draft";

    // Low, Medium, High, Critical - همون مقادیر WorkOrder.Priority
    public string Priority { get; set; } = "Medium";

    public DateTime? ValidFrom { get; set; }
    public DateTime? ValidTo { get; set; }

    public DateTime? ClosedDate { get; set; }

    public string? CancellationReason { get; set; }
    public string? RevocationReason { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;
}
