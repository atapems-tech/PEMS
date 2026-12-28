using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class Contract : BaseEntity
{
    public int ContractId { get; set; }

    public string ContractNo { get; set; } = string.Empty;

    public int ProjectId { get; set; }
    public Project? Project { get; set; }

    public int VendorId { get; set; }
    public Vendor? Vendor { get; set; }

    public string? ScopeOfWork { get; set; }

    public decimal? ContractValue { get; set; }

    public decimal? CurrentValue { get; set; }

    public string? Currency { get; set; } = "USD";

    public DateTime? StartDate { get; set; }

    public DateTime? EndDate { get; set; }

    public string Status { get; set; } = "Draft";

    public DateTime? ApprovedDate { get; set; }
    public int? ApprovedById { get; set; }
    public Employee? ApprovedBy { get; set; }

    public DateTime? SignedDate { get; set; }
    public int? SignedById { get; set; }
    public Employee? SignedBy { get; set; }

    public DateTime? EffectiveDate { get; set; }

    public string? CriticalityClass { get; set; }

    public bool RequiresInspection { get; set; }

    public DateTime? CompletedDate { get; set; }

    public DateTime? TerminatedDate { get; set; }
    public string? TerminationReason { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public ICollection<PurchaseOrder> PurchaseOrders { get; set; } = new List<PurchaseOrder>();

    public ICollection<EngineeringDocument> EngineeringDocuments { get; set; } = new List<EngineeringDocument>();


}
