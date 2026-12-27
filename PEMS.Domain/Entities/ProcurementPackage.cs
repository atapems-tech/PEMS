using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class ProcurementPackage : BaseEntity
{
    public int ProcurementPackageId { get; set; }

    public string PackageNumber { get; set; } = string.Empty;

    public int ProjectId { get; set; }
    public Project? Project { get; set; }

    public int? DisciplineId { get; set; }
    public Discipline? Discipline { get; set; }

    public string Title { get; set; } = string.Empty;

    public string? Description { get; set; }

    // MR, VendorInquiry, TechnicalClarification, MRQ, Response, Approval, Closeout
    public string Stage { get; set; } = "MR";

    // Open, InProgress, Closed, Cancelled
    public string Status { get; set; } = "Open";

    public string? CriticalityClass { get; set; }
    public string? RiskLevel { get; set; }

    public bool RequiresInspection { get; set; }
    public string? InspectionNotes { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;
    public DateTime? ClosedDate { get; set; }

    public ICollection<MaterialRequisition> MaterialRequisitions { get; set; } = new List<MaterialRequisition>();
    public ICollection<MaterialRequisitionQuotation> Quotations { get; set; } = new List<MaterialRequisitionQuotation>();
    public ICollection<ProcurementApproval> Approvals { get; set; } = new List<ProcurementApproval>();
}
