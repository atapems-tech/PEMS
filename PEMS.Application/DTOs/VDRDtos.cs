namespace PEMS.Application.DTOs;

public class VDRItemDto
{
    public int VDRItemId { get; set; }
    public int SequenceNo { get; set; }
    public int ProjectId { get; set; }
    public string ProjectName { get; set; } = "";
    public string? DisciplineCodeRaw { get; set; }
    public bool IsMultiDiscipline { get; set; }
    public string? MRNumber { get; set; }
    public int VendorId { get; set; }
    public string VendorName { get; set; } = "";
    public int? EquipmentId { get; set; }
    public string? EquipmentTagNumber { get; set; }
    public string? PoNumber { get; set; }
    public string? PackageDescription { get; set; }
    public string DocumentTypeCode { get; set; } = "";
    public string DocumentNumber { get; set; } = "";
    public string? DocumentDescription { get; set; }
    public string? MaterialCode { get; set; }
    public string? TypologyCode { get; set; }
    public string? VendorFormatDocumentNumber { get; set; }
    public string? ResponsiblePartyCode { get; set; }
    public int? DocumentClass { get; set; }
    public DateTime? PlannedFirstIssueDate { get; set; }
    public string WorkflowStatus { get; set; } = "";
    public int RevisionCount { get; set; }
    public int? LatestRevisionNo { get; set; }
    public string? LatestReviewCategory { get; set; }
    public DateTime? LatestVendorActualIssuedDate { get; set; }
    public bool IsOverdue { get; set; }
    public int? DelayDays { get; set; }

    // SCRUM-559: the More actions menu (soft delete and hold live on the Document base)
    public bool IsActive { get; set; } = true;
    public bool IsOnHold { get; set; }
    public string? HoldReason { get; set; }
    public DateTime? HoldDate { get; set; }
}
