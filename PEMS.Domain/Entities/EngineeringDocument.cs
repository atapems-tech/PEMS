namespace PEMS.Domain.Entities;

public class EngineeringDocument : Document
{
    public string? Description { get; set; }


    public int? EquipmentId { get; set; }
    public Equipment? Equipment { get; set; }

    public int? ContractId { get; set; }
    public Contract? Contract { get; set; }

    public int? VendorId { get; set; }
    public Vendor? Vendor { get; set; }

    public int? RelatedMRId { get; set; }
    public MaterialRequisition? RelatedMR { get; set; }


    public string? IssuePurpose { get; set; }

    public string? PreparedBy { get; set; }
    public string? CheckedBy { get; set; }
    public string? ApprovedBy { get; set; }

    public int? PreparedById { get; set; }
    public Employee? PreparedByEmployee { get; set; }

    public int? CheckedById { get; set; }
    public Employee? CheckedByEmployee { get; set; }

    public int? ApprovedById { get; set; }
    public Employee? ApprovedByEmployee { get; set; }

    public DateTime? CheckedDate { get; set; }
    public DateTime? ApprovedDate { get; set; }

    public string? ClientApprovalStatus { get; set; }
    public string? ClientComment { get; set; }
    public DateTime? ClientResponseDate { get; set; }


    public DateTime? DeletedDate { get; set; }
    public int? DeletedById { get; set; }
    public Employee? DeletedBy { get; set; }


    public ICollection<DocumentAttachment> Attachments { get; set; }
        = new List<DocumentAttachment>();

    public ICollection<DocumentRevision> Revisions { get; set; }
        = new List<DocumentRevision>();

    public ICollection<DocumentWorkflow> Workflows { get; set; }
        = new List<DocumentWorkflow>();
}
