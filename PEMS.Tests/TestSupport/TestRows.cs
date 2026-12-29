using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using PEMS.Domain.Common;
using PEMS.Domain.Entities;

namespace PEMS.Tests.TestSupport;

// The rows of the tables of TestTables that imports, matchers, lists and packages reach by name: the columns of each table, nothing else.

public sealed class DocumentTypeCode
{
    public int DocumentTypeCodeId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? ImportAliases { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; }
}

public sealed class VendorDocumentTypologyCode
{
    public int VendorDocumentTypologyCodeId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; }
}

public sealed class EngineeringDocument : Document
{
    public string? Description { get; set; }
    public int? EquipmentId { get; set; }
    public int? ContractId { get; set; }
    public int? VendorId { get; set; }
    public int? RelatedMRId { get; set; }
    public string? IssuePurpose { get; set; }
    public string? PreparedBy { get; set; }
    public string? CheckedBy { get; set; }
    public string? ApprovedBy { get; set; }
    public int? PreparedById { get; set; }
    public int? CheckedById { get; set; }
    public int? ApprovedById { get; set; }
    public DateTime? CheckedDate { get; set; }
    public DateTime? ApprovedDate { get; set; }
    public string? ClientApprovalStatus { get; set; }
    public string? ClientComment { get; set; }
    public DateTime? ClientResponseDate { get; set; }
    public DateTime? DeletedDate { get; set; }
    public int? DeletedById { get; set; }
}

public sealed class DocumentRevision
{
    [Key] public int RevisionId { get; set; }
    public int DocumentId { get; set; }
    public string RevisionNo { get; set; } = "00";
    public string? PreviousRevisionNo { get; set; }
    public string Status { get; set; } = "Draft";
    public string? IssuePurpose { get; set; }
    public string? Comment { get; set; }
    public DateTime RevisionDate { get; set; } = DateTime.Now;
    public int? PreparedById { get; set; }
    public int? CheckedById { get; set; }
    public int? ApprovedById { get; set; }
    public string? Reason { get; set; }
    public string? ChangeDescription { get; set; }
    public string? VendorComment { get; set; }
    public int? ReviewerId { get; set; }
    public int? CreatedById { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.Now;
    public DateTime? IssuedDate { get; set; }
    public DateTime? EffectiveDate { get; set; }
    public int? SupersededRevisionId { get; set; }
    public string? AIRevisionSummary { get; set; }
    public bool IsActive { get; set; } = true;
    public string? ClientReviewStatus { get; set; }
    public string? ClientReviewComment { get; set; }
    public DateTime? ClientReviewDate { get; set; }
    public int? ClientReviewLetterId { get; set; }
}

public sealed class DocumentWorkflow
{
    [Key] public int WorkflowId { get; set; }
    public int DocumentId { get; set; }
    public string FromStatus { get; set; } = string.Empty;
    public string ToStatus { get; set; } = string.Empty;
    public string ActionType { get; set; } = string.Empty;
    public string? Comment { get; set; }
    public DateTime ActionDate { get; set; } = DateTime.Now;
    public int? ActionById { get; set; }
    public string? IPAddress { get; set; }
    public string? Browser { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class Equipment : BaseEntity
{
    public int EquipmentId { get; set; }
    public string TagNumber { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string EquipmentType { get; set; } = string.Empty;
    public int? EquipmentClassId { get; set; }
    public string? ClassificationConfidence { get; set; }
    public string? ClassificationSource { get; set; }
    public int ProjectId { get; set; }
    public int DisciplineId { get; set; }
    public string? Manufacturer { get; set; }
    public string? Model { get; set; }
    public string? SerialNumber { get; set; }
    public string Status { get; set; } = "Active";
    public string? Description { get; set; }
    public string? Area { get; set; }
    public string? PIDNumber { get; set; }
    public int? FunctionalLocationId { get; set; }
    public int? ParentEquipmentId { get; set; }
    public DateTime? InstallationDate { get; set; }
    public int? RelatedMRId { get; set; }
    public string? MRNumberRaw { get; set; }
    public string? PONumberRaw { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class WorkOrder : BaseEntity
{
    public int WorkOrderId { get; set; }
    public int EquipmentId { get; set; }
    public int? MaintenancePlanId { get; set; }
    public DateTime? DueDate { get; set; }
    public int? SourceWorkRequestId { get; set; }
    public string WorkOrderNumber { get; set; } = string.Empty;
    public string WorkOrderType { get; set; } = string.Empty;
    public string Priority { get; set; } = "Medium";
    public string Status { get; set; } = "Open";
    public string? AssignedTo { get; set; }
    public int? AssignedTeamId { get; set; }
    public int? AssignedEmployeeId { get; set; }
    public string? FailureModeCode { get; set; }
    public string? FailureCauseCode { get; set; }
    public int? FailureModeId { get; set; }
    public int? FailureCauseId { get; set; }
    public string? RootCause { get; set; }
    [MaxLength(500)] public string? FailureEffect { get; set; }
    public bool IsHseRelated { get; set; }
    public decimal? DowntimeHours { get; set; }
    public decimal? ContractorCost { get; set; }
    public string? ContractorName { get; set; }
    public DateTime? StartDate { get; set; }
    public DateTime? CompletionDate { get; set; }
    public DateTime? PlannedStart { get; set; }
    public DateTime? PlannedFinish { get; set; }
    public string? Description { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.Now;
    public bool IsActive { get; set; } = true;
    [MaxLength(30)] public string? OriginatingOrganization { get; set; }
    public int? OriginatingDisciplineId { get; set; }
    public int? OriginatingRequestedById { get; set; }
    [MaxLength(30)] public string? ResponsibleOrganization { get; set; }
    public int? ResponsibleDisciplineId { get; set; }
}

public sealed class MaterialCategory : BaseEntity
{
    public int MaterialCategoryId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int? ParentCategoryId { get; set; }
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class MaterialUOM : BaseEntity
{
    public int MaterialUOMId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public decimal? ConversionFactor { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class Warehouse : BaseEntity
{
    public int WarehouseId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class StorageLocation : BaseEntity
{
    public int StorageLocationId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int WarehouseId { get; set; }
    public int? ParentLocationId { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class PartCatalogueRequestAttribute : BaseEntity
{
    public int RequestAttributeId { get; set; }
    public int PartCatalogueRequestId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Value { get; set; }
    public int SortOrder { get; set; }
}

public sealed class IrnReceipt : BaseEntity
{
    public int IrnReceiptId { get; set; }
    public string IrnNumber { get; set; } = string.Empty;
    public string Status { get; set; } = "Draft";
    public int VendorId { get; set; }
    public DateTime ReceivingDate { get; set; } = DateTime.Now;
    public int WarehouseId { get; set; }
    public int? PurchaseOrderId { get; set; }
    public int? MrsImportBatchId { get; set; }
    public int ReceivedById { get; set; }
    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class WorkRequest : BaseEntity
{
    public int WorkRequestId { get; set; }
    public string RequestNumber { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public int RequestedById { get; set; }
    public DateTime RequestedDate { get; set; } = DateTime.Now;
    public int? EquipmentId { get; set; }
    public int? AssetId { get; set; }
    public int? FunctionalLocationId { get; set; }
    public string? ReportedCondition { get; set; }
    public string Priority { get; set; } = "Medium";
    public int? SuggestedDisciplineId { get; set; }
    public string Status { get; set; } = "Draft";
    public int? ReviewedById { get; set; }
    public DateTime? ReviewedDate { get; set; }
    public string? RejectionReason { get; set; }
    public int? ApprovedById { get; set; }
    public DateTime? ApprovedDate { get; set; }
    public int? LinkedWorkOrderId { get; set; }
    public bool IsActive { get; set; } = true;
    public string SourceType { get; set; } = "Manual";
    public string? SourceIdentifier { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.Now;
    public bool IsHseRelated { get; set; }
    public bool IsEmergency { get; set; }
    public int? RiskLikelihood { get; set; }
    public int? RiskSeverity { get; set; }
    public int? RiskScore { get; set; }
    [MaxLength(20)] public string? RiskLevel { get; set; }
    [MaxLength(20)] public string? RequestedPriority { get; set; }
    [MaxLength(500)] public string? PriorityRationale { get; set; }
    public DateTime? ResponseDueDate { get; set; }
    public DateTime? ResolutionDueDate { get; set; }
    public int? FailureModeId { get; set; }
    [MaxLength(500)] public string? FailureEffect { get; set; }
    [Column(TypeName = "decimal(9,2)")] public decimal? ReportedDowntimeHours { get; set; }
}

public sealed class Permit : BaseEntity
{
    public int PermitId { get; set; }
    public string PermitNumber { get; set; } = string.Empty;
    public string PermitType { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public int? EquipmentId { get; set; }
    public int? FunctionalLocationId { get; set; }
    public int? WorkOrderId { get; set; }
    public int RequestedByEmployeeId { get; set; }
    public int? PermitIssuerEmployeeId { get; set; }
    public int? PermitReceiverEmployeeId { get; set; }
    public string Status { get; set; } = "Draft";
    public string Priority { get; set; } = "Medium";
    public DateTime? ValidFrom { get; set; }
    public DateTime? ValidTo { get; set; }
    public DateTime? ClosedDate { get; set; }
    public string? CancellationReason { get; set; }
    public string? RevocationReason { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class Transmittal
{
    public int TransmittalId { get; set; }
    public string TransmittalNo { get; set; } = string.Empty;
    public int ProjectId { get; set; }
    public string From { get; set; } = string.Empty;
    public string To { get; set; } = string.Empty;
    public string Purpose { get; set; } = "For Information";
    public string? Description { get; set; }
    public string Status { get; set; } = "Draft";
    public DateTime TransmittalDate { get; set; } = DateTime.Now;
    public DateTime? SentDate { get; set; }
    public int? SentById { get; set; }
    public bool ResponseRequired { get; set; }
    public DateTime? ResponseDueDate { get; set; }
    public DateTime? ResponseReceivedDate { get; set; }
    public string? ResponseNote { get; set; }
    public DateTime? CancelledDate { get; set; }
    public string? CancelledReason { get; set; }
    public int? CancelledById { get; set; }
    public int? SupersedesTransmittalId { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
    [Timestamp] public byte[]? RowVersion { get; set; }
}

public sealed class TransmittalItem
{
    public int TransmittalItemId { get; set; }
    public int TransmittalId { get; set; }
    public int DocumentId { get; set; }
    public string RevisionNo { get; set; } = "00";
    public string? Remarks { get; set; }
    public int? DocumentRevisionId { get; set; }
    public int? DocumentAttachmentId { get; set; }
    public string? SnapshotFileName { get; set; }
    public string? SnapshotFileHash { get; set; }
    public long? SnapshotFileSize { get; set; }
}

public sealed class MaterialRequisition : BaseEntity
{
    [Key] public int MRId { get; set; }
    public string MRNumber { get; set; } = string.Empty;
    public int ProjectId { get; set; }
    public int? ProcurementPackageId { get; set; }
    public int DisciplineId { get; set; }
    public string? EquipmentTagNumber { get; set; }
    public string Description { get; set; } = string.Empty;
    public DateTime? RequiredDate { get; set; }
    public int? ResponsibleEngineerId { get; set; }
    public string Status { get; set; } = "Draft";
    public int? RelatedDocumentId { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class MaterialRequisitionQuotation
{
    [Key] public int MRQId { get; set; }
    public string MRQNumber { get; set; } = string.Empty;
    public int MRId { get; set; }
    public int? ProcurementPackageId { get; set; }
    public string VendorName { get; set; } = string.Empty;
    public DateTime? InquiryDate { get; set; }
    public decimal? QuotedAmount { get; set; }
    public string? Currency { get; set; } = "USD";
    public string QuotationStatus { get; set; } = "Not Sent";
    public string TechnicalEvaluation { get; set; } = "Pending";
    public string CommercialEvaluation { get; set; } = "Pending";
    public string ApprovalStatus { get; set; } = "Pending";
    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class AIExtractedTag
{
    [Key] public int ExtractedTagId { get; set; }
    public int AttachmentId { get; set; }
    public string TagNumber { get; set; } = string.Empty;
    public string? TagType { get; set; }
    public string? Area { get; set; }
    public string? Service { get; set; }
    public string? Description { get; set; }
    public double? Confidence { get; set; }
    public string ReviewStatus { get; set; } = "Draft";
    public string? ReviewComment { get; set; }
    public DateTime? ReviewedDate { get; set; }
    public int? ReviewedById { get; set; }
    public int? LinkedEquipmentId { get; set; }
    public int? CreatedTagId { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class Vendor : BaseEntity
{
    public int VendorId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? VendorCode { get; set; }
    public string? Country { get; set; }
    public string? ContactName { get; set; }
    public string? ContactEmail { get; set; }
    public string? ContactPhone { get; set; }
    public string RiskLevel { get; set; } = "Unknown";
    public double? RiskScore { get; set; }
    public DateTime? RiskAssessedDate { get; set; }
    public string QualificationStatus { get; set; } = "NotQualified";
    public string? QualificationCategory { get; set; }
    public DateTime? QualificationEffectiveDate { get; set; }
    public DateTime? QualificationExpiryDate { get; set; }
    public string? QualificationEvidenceReference { get; set; }
    public int? QualificationReviewedById { get; set; }
    public string? QualificationNotes { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class Contract : BaseEntity
{
    public int ContractId { get; set; }
    public string ContractNo { get; set; } = string.Empty;
    public int ProjectId { get; set; }
    public int VendorId { get; set; }
    public string? ScopeOfWork { get; set; }
    public decimal? ContractValue { get; set; }
    public decimal? CurrentValue { get; set; }
    public string? Currency { get; set; } = "USD";
    public DateTime? StartDate { get; set; }
    public DateTime? EndDate { get; set; }
    public string Status { get; set; } = "Draft";
    public DateTime? ApprovedDate { get; set; }
    public int? ApprovedById { get; set; }
    public DateTime? SignedDate { get; set; }
    public int? SignedById { get; set; }
    public DateTime? EffectiveDate { get; set; }
    public string? CriticalityClass { get; set; }
    public bool RequiresInspection { get; set; }
    public DateTime? CompletedDate { get; set; }
    public DateTime? TerminatedDate { get; set; }
    public string? TerminationReason { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class PurchaseOrder : BaseEntity
{
    [Key] public int PoId { get; set; }
    public string PoNumber { get; set; } = string.Empty;
    public int ProjectId { get; set; }
    public int VendorId { get; set; }
    public int? ContractId { get; set; }
    public string? Description { get; set; }
    public decimal? Value { get; set; }
    public string? Currency { get; set; } = "USD";
    public string Status { get; set; } = "Issued";
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
    public int? MaterialRequisitionId { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public string? SubmittedByUserName { get; set; }
    public int? AuthorityRuleId { get; set; }
    public string? ApproverRole { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public string? ApprovedByUserName { get; set; }
    public string? RejectionReason { get; set; }
}

public sealed class DocumentIdcReferral
{
    public int DocumentIdcReferralId { get; set; }
    public int DocumentId { get; set; }
    public int DisciplineId { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.Now;
    public int? CreatedById { get; set; }
    public string Status { get; set; } = "Pending";
    public string? Comment { get; set; }
    public int? RespondedById { get; set; }
    public DateTime? RespondedDate { get; set; }
}

public sealed class QCDiscipline : BaseEntity
{
    public int QCDisciplineId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class TechnicalQuery : BaseEntity
{
    public int TechnicalQueryId { get; set; }
    public string QueryNumber { get; set; } = string.Empty;
    public string QueryType { get; set; } = "TQ";
    public int ProjectId { get; set; }
    public int DisciplineId { get; set; }
    public string Subject { get; set; } = string.Empty;
    public string? Description { get; set; }
    public int? RelatedDocumentId { get; set; }
    public int? RelatedEquipmentId { get; set; }
    public int? RaisedById { get; set; }
    public DateTime RaisedDate { get; set; } = DateTime.Now;
    public DateTime? RequiredResponseDate { get; set; }
    public string? ResponseText { get; set; }
    public int? RespondedById { get; set; }
    public DateTime? RespondedDate { get; set; }
    public string Status { get; set; } = "Open";
    public string Priority { get; set; } = "Normal";
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class MOC : BaseEntity
{
    public int MOCId { get; set; }
    public string MOCNumber { get; set; } = string.Empty;
    public int ProjectId { get; set; }
    public int DisciplineId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string? Reason { get; set; }
    public string ChangeType { get; set; } = "Permanent";
    public DateTime? TemporaryExpiryDate { get; set; }
    public string RiskLevel { get; set; } = "Low";
    public int? RelatedDocumentId { get; set; }
    public int? RelatedEquipmentId { get; set; }
    public int? RequestedById { get; set; }
    public DateTime RequestedDate { get; set; } = DateTime.Now;
    public string? RiskAssessmentText { get; set; }
    public int? RiskAssessedById { get; set; }
    public DateTime? RiskAssessedDate { get; set; }
    public int? ApprovedById { get; set; }
    public DateTime? ApprovedDate { get; set; }
    public string? RejectionReason { get; set; }
    public string? ImplementationPlan { get; set; }
    public int? ImplementedById { get; set; }
    public DateTime? ImplementedDate { get; set; }
    public bool DocumentsUpdated { get; set; }
    public string? UpdatedDocumentsNote { get; set; }
    public bool TrainingRequired { get; set; }
    public bool TrainingCompleted { get; set; }
    public string Status { get; set; } = "Draft";
    public int? ClosedById { get; set; }
    public DateTime? ClosedDate { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class MaintenanceRole : BaseEntity
{
    public int MaintenanceRoleId { get; set; }
    public string Name { get; set; } = string.Empty;
    public int DisciplineId { get; set; }
    public string Level { get; set; } = "Junior";
    public bool IsCrewLeadRole { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class MaintenanceGroup : BaseEntity
{
    public int MaintenanceGroupId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int DisciplineId { get; set; }
    public int? ParentMaintenanceGroupId { get; set; }
    public string? Description { get; set; }
    public bool IsSystemDefault { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class MaintenanceType : BaseEntity
{
    public int MaintenanceTypeId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? NameFa { get; set; }
    public string? Description { get; set; }
    public bool IsSystemDefault { get; set; }
    public bool IsActive { get; set; } = true;
    public int DisplayOrder { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class MaintenanceStrategyType : BaseEntity
{
    public int MaintenanceStrategyTypeId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? NameFa { get; set; }
    public string? Description { get; set; }
    public bool IsSystemDefault { get; set; }
    public bool IsActive { get; set; } = true;
    public int DisplayOrder { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class EquipmentClass : BaseEntity
{
    public int EquipmentClassId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? NameFa { get; set; }
    public string? Description { get; set; }
    public bool IsSystemDefault { get; set; }
    public bool IsActive { get; set; } = true;
    public int DisplayOrder { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.Now;
    public int? ParentEquipmentClassId { get; set; }
}

public sealed class StandardReference : BaseEntity
{
    public int StandardReferenceId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Organization { get; set; } = string.Empty;
    public string StandardNumber { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? TitleFa { get; set; }
    public string? Category { get; set; }
    public string? Description { get; set; }
    public bool IsSystemDefault { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Edition { get; set; }
    public DateTime? PublishedDate { get; set; }
    public DateTime? EffectiveFrom { get; set; }
    public DateTime? EffectiveTo { get; set; }
    public string Status { get; set; } = "Current";
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class MaintenanceActivity : BaseEntity
{
    public int MaintenanceActivityId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? NameFa { get; set; }
    public string? Description { get; set; }
    public bool IsSystemDefault { get; set; }
    public bool IsActive { get; set; } = true;
    public int DisplayOrder { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.Now;
    public int MaintenanceGroupId { get; set; }
    public int? MaintenanceTypeId { get; set; }
}

public sealed class MaintenanceActivityEquipmentClass
{
    public int MaintenanceActivityId { get; set; }
    public int EquipmentClassId { get; set; }
}

public sealed class MaintenanceActivityStrategyType
{
    public int MaintenanceActivityId { get; set; }
    public int MaintenanceStrategyTypeId { get; set; }
}

public sealed class MaintenanceActivityStandardReference
{
    public int MaintenanceActivityId { get; set; }
    public int StandardReferenceId { get; set; }
}

public sealed class FailureMode : BaseEntity
{
    public int FailureModeId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? NameFa { get; set; }
    public string? Description { get; set; }
    public bool IsSystemDefault { get; set; }
    public bool IsActive { get; set; } = true;
    public int DisplayOrder { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.Now;
    public int? EquipmentClassId { get; set; }
    public int? FailureEffectId { get; set; }
    public int? FailureConsequenceId { get; set; }
}

public sealed class FailureCause : BaseEntity
{
    public int FailureCauseId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? NameFa { get; set; }
    public string? Description { get; set; }
    public bool IsSystemDefault { get; set; }
    public bool IsActive { get; set; } = true;
    public int DisplayOrder { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class FailureMechanism : BaseEntity
{
    public int FailureMechanismId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? NameFa { get; set; }
    public string? Description { get; set; }
    public bool IsSystemDefault { get; set; }
    public bool IsActive { get; set; } = true;
    public int DisplayOrder { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class FailureEffect : BaseEntity
{
    public int FailureEffectId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? NameFa { get; set; }
    public string? Description { get; set; }
    public bool IsSystemDefault { get; set; }
    public bool IsActive { get; set; } = true;
    public int DisplayOrder { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class FailureConsequence : BaseEntity
{
    public int FailureConsequenceId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? NameFa { get; set; }
    public string? Description { get; set; }
    public bool IsSystemDefault { get; set; }
    public bool IsActive { get; set; } = true;
    public int DisplayOrder { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.Now;
    public string Category { get; set; } = string.Empty;
}

public sealed class FailureModeCause
{
    public int FailureModeId { get; set; }
    public int FailureCauseId { get; set; }
}

public sealed class FailureCauseMechanism
{
    public int FailureCauseId { get; set; }
    public int FailureMechanismId { get; set; }
}

public sealed class PMTemplate : BaseEntity
{
    public int PMTemplateId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? NameFa { get; set; }
    public string? Description { get; set; }
    public bool IsSystemDefault { get; set; }
    public bool IsActive { get; set; } = true;
    public int DisplayOrder { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.Now;
    public int? EquipmentClassId { get; set; }
    public int? MaintenanceStrategyTypeId { get; set; }
    public int? MaintenanceTypeId { get; set; }
    public int? JobPlanId { get; set; }
    public string TriggerType { get; set; } = "Calendar";
    public int? IntervalDays { get; set; }
    public string? MeterType { get; set; }
    public decimal? MeterInterval { get; set; }
    public string? ApplicableCriticalityClasses { get; set; }
    public int? StandardReferenceId { get; set; }
}

public sealed class ConditionMonitoringPoint : BaseEntity
{
    public int ConditionMonitoringPointId { get; set; }
    public int EquipmentId { get; set; }
    public string VariableType { get; set; } = string.Empty;
    public string Tag { get; set; } = string.Empty;
    public string? Unit { get; set; }
    public decimal? AlarmThresholdLow { get; set; }
    public decimal? AlarmThresholdHigh { get; set; }
    public int? EvaluationProfileId { get; set; }
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class EvaluationProfile : BaseEntity
{
    public int EvaluationProfileId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? NameFa { get; set; }
    public int? StandardReferenceId { get; set; }
    public int? EquipmentClassId { get; set; }
    public string VariableType { get; set; } = string.Empty;
    public string? OperatingCondition { get; set; }
    public int Version { get; set; } = 1;
    public DateTime EffectiveFrom { get; set; } = DateTime.Now;
    public DateTime? EffectiveTo { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class EvaluationLimit : BaseEntity
{
    public int EvaluationLimitId { get; set; }
    public int EvaluationProfileId { get; set; }
    public string Status { get; set; } = string.Empty;
    public decimal? LowValue { get; set; }
    public decimal? HighValue { get; set; }
    public bool LowInclusive { get; set; } = true;
    public bool HighInclusive { get; set; } = true;
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class ConditionPriorityMapping : BaseEntity
{
    public int ConditionPriorityMappingId { get; set; }
    public string Condition { get; set; } = string.Empty;
    public string Priority { get; set; } = "Medium";
    public bool IsSystemDefault { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class Skill : BaseEntity
{
    public int SkillId { get; set; }
    public string Name { get; set; } = string.Empty;
    public int? DisciplineId { get; set; }
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class Qualification : BaseEntity
{
    public int QualificationId { get; set; }
    public string Name { get; set; } = string.Empty;
    public int? DisciplineId { get; set; }
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class Certification : BaseEntity
{
    public int CertificationId { get; set; }
    public string Name { get; set; } = string.Empty;
    public int? DisciplineId { get; set; }
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class WorkOrderChangeLog
{
    public int WorkOrderChangeLogId { get; set; }
    public int WorkOrderId { get; set; }
    [MaxLength(50)] public string Section { get; set; } = string.Empty;
    [MaxLength(30)] public string Action { get; set; } = string.Empty;
    [MaxLength(100)] public string? RecordRef { get; set; }
    [MaxLength(20)] public string Outcome { get; set; } = "Allowed";
    [MaxLength(60)] public string Code { get; set; } = "Allowed";
    [MaxLength(30)] public string? WorkOrderStatus { get; set; }
    [MaxLength(100)] public string? WorkflowStage { get; set; }
    public int? ChangedByEmployeeId { get; set; }
    public int? ChangedByUserId { get; set; }
    [MaxLength(256)] public string? ChangedByUserName { get; set; }
    public DateTime ChangedDate { get; set; } = DateTime.Now;
    [MaxLength(500)] public string? Reason { get; set; }
    public string? BeforeValue { get; set; }
    public string? AfterValue { get; set; }
    public bool IsSecurityEvent { get; set; }
    [MaxLength(64)] public string? IpAddress { get; set; }
}

public sealed class LetterTemplate : BaseEntity
{
    public int LetterTemplateId { get; set; }
    [Required, MaxLength(150)] public string Name { get; set; } = string.Empty;
    [MaxLength(20)] public string? LetterType { get; set; }
    [Required, MaxLength(300)] public string Subject { get; set; } = string.Empty;
    public string? Body { get; set; }
    [Required, MaxLength(20)] public string Priority { get; set; } = "Normal";
    [Required, MaxLength(30)] public string ConfidentialityLevel { get; set; } = "Internal";
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class LetterLink
{
    public int LetterLinkId { get; set; }
    public int LetterId { get; set; }
    [Required, MaxLength(30)] public string LinkType { get; set; } = string.Empty;
    public int TargetId { get; set; }
    [MaxLength(100)] public string? TargetNumber { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class Tender : BaseEntity
{
    public int TenderId { get; set; }
    public string TenderNumber { get; set; } = string.Empty;
    public int ProcurementPackageId { get; set; }
    public string Title { get; set; } = string.Empty;
    public DateTime? IssueDate { get; set; }
    public DateTime? ResponseDeadline { get; set; }
    public bool RequiresVendorQualification { get; set; } = true;
    public string? TechnicalRequirements { get; set; }
    public string? CommercialRequirements { get; set; }
    public string? InspectionRequirements { get; set; }
    public string? ContractualRequirements { get; set; }
    public string Status { get; set; } = "Draft";
    public int? AwardedBidId { get; set; }
    public DateTime? AwardedDate { get; set; }
    public int? AwardedById { get; set; }
    public int? ContractId { get; set; }
    public bool IsActive { get; set; } = true;
}
