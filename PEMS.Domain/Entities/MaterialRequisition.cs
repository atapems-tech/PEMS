using System.ComponentModel.DataAnnotations;
using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class MaterialRequisition : BaseEntity
{
    [Key]
    public int MRId { get; set; }

    public string MRNumber { get; set; } = string.Empty;

    public int ProjectId { get; set; }
    public Project? Project { get; set; }

    public int? ProcurementPackageId { get; set; }
    public ProcurementPackage? ProcurementPackage { get; set; }

    public int DisciplineId { get; set; }
    public Discipline? Discipline { get; set; }

    public string? EquipmentTagNumber { get; set; }

    public string Description { get; set; } = string.Empty;

    public DateTime? RequiredDate { get; set; }

    public int? ResponsibleEngineerId { get; set; }
    public Employee? ResponsibleEngineer { get; set; }

    // Draft, Submitted, Under Technical Review, Approved, Issued to Procurement, Closed, Cancelled
    public string Status { get; set; } = "Draft";

    public int? RelatedDocumentId { get; set; }
    public EngineeringDocument? RelatedDocument { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public ICollection<MaterialRequisitionQuotation> Quotations { get; set; } = new List<MaterialRequisitionQuotation>();

    public ICollection<EngineeringDocument> EngineeringDocuments { get; set; } = new List<EngineeringDocument>();
}
