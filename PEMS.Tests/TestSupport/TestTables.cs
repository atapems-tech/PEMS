using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Common;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;

namespace PEMS.Tests.TestSupport;

/// <summary>The database of the product, and the tables only definitions read and write: no class of the product holds them, so the tests bring one for each
/// table they fill or look at. It runs no migration (they belong to <see cref="PEMSDbContext"/>).</summary>
public sealed class TestTables(DbContextOptions<PEMSDbContext> options) : PEMSDbContext(options)
{
    public DbSet<AIDocumentClassification> AIDocumentClassifications { get; set; }
    public DbSet<TableExtractionRow> TableExtractionRows { get; set; }
    public DbSet<MaintenanceStrategyHistory> MaintenanceStrategyHistories { get; set; }
    public DbSet<FailureRecord> FailureRecords { get; set; }
    public DbSet<KpiTarget> KpiTargets { get; set; }
    public DbSet<WorkRequestStatusHistory> WorkRequestStatusHistories { get; set; }
    public DbSet<BarcodeIdentity> BarcodeIdentities { get; set; }
    public DbSet<WorkOrderDisciplineReferral> WorkOrderDisciplineReferrals { get; set; }
    public DbSet<WorkOrderDisciplineFinding> WorkOrderDisciplineFindings { get; set; }
    public DbSet<WorkOrderStatusHistory> WorkOrderStatusHistories { get; set; }
    public DbSet<MaintenanceHistory> MaintenanceHistories { get; set; }
    public DbSet<WorkOrderTask> WorkOrderTasks { get; set; }
    public DbSet<PermitExecutionRequirement> PermitExecutionRequirements { get; set; }
    public DbSet<RequiredSkill> RequiredSkills { get; set; }
    public DbSet<EmployeeLaborRate> EmployeeLaborRates { get; set; }
    public DbSet<IsolationPoint> IsolationPoints { get; set; }
    public DbSet<GasTest> GasTests { get; set; }
    public DbSet<Crew> Crews { get; set; }
    public DbSet<EquipmentTag> EquipmentTags { get; set; }
    public DbSet<Instrument> Instruments { get; set; }
    public DbSet<IOPoint> IOPoints { get; set; }
    public DbSet<FunctionalLocation> FunctionalLocations { get; set; }
    public DbSet<EquipmentCriticality> EquipmentCriticalities { get; set; }
    public DbSet<MaintenanceStrategy> MaintenanceStrategies { get; set; }
    public DbSet<MaintenanceStrategyAssignment> MaintenanceStrategyAssignments { get; set; }
    public DbSet<MaintenancePlan> MaintenancePlans { get; set; }
    public DbSet<MaintenanceSpareUsage> MaintenanceSpareUsages { get; set; }
    public DbSet<MaterialItem> MaterialItems { get; set; }
    public DbSet<MaterialStock> MaterialStocks { get; set; }
    public DbSet<InventoryTransaction> InventoryTransactions { get; set; }
    public DbSet<WorkOrderMaterial> WorkOrderMaterials { get; set; }
    public DbSet<ProductionTarget> ProductionTargets { get; set; }
    public DbSet<JobPlan> JobPlans { get; set; }
    public DbSet<TransmittalRecipient> TransmittalRecipients { get; set; }
    public DbSet<Team> Teams { get; set; }
    public DbSet<TeamMember> TeamMembers { get; set; }
    public DbSet<WorkOrderLabor> WorkOrderLabors { get; set; }
    public DbSet<LetterReferral> LetterReferrals { get; set; }
    public DbSet<DocumentTypeCode> DocumentTypeCodes { get; set; }
    public DbSet<VendorDocumentTypologyCode> VendorDocumentTypologyCodes { get; set; }
    public DbSet<EngineeringDocument> EngineeringDocuments { get; set; }
    public DbSet<DocumentRevision> DocumentRevisions { get; set; }
    public DbSet<DocumentWorkflow> DocumentWorkflows { get; set; }
    public DbSet<Equipment> Equipments { get; set; }
    public DbSet<WorkOrder> WorkOrders { get; set; }
    public DbSet<MaterialCategory> MaterialCategories { get; set; }
    public DbSet<MaterialUOM> MaterialUOMs { get; set; }
    public DbSet<Warehouse> Warehouses { get; set; }
    public DbSet<StorageLocation> StorageLocations { get; set; }
    public DbSet<PartCatalogueRequestAttribute> PartCatalogueRequestAttributes { get; set; }
    public DbSet<IrnReceipt> IrnReceipts { get; set; }
    public DbSet<WorkRequest> WorkRequests { get; set; }
    public DbSet<Permit> Permits { get; set; }
    public DbSet<Transmittal> Transmittals { get; set; }
    public DbSet<TransmittalItem> TransmittalItems { get; set; }
    public DbSet<MaterialRequisition> MaterialRequisitions { get; set; }
    public DbSet<MaterialRequisitionQuotation> MaterialRequisitionQuotations { get; set; }
    public DbSet<AIExtractedTag> AIExtractedTags { get; set; }
    public DbSet<Vendor> Vendors { get; set; }
    public DbSet<Contract> Contracts { get; set; }
    public DbSet<PurchaseOrder> PurchaseOrders { get; set; }
    public DbSet<DocumentIdcReferral> DocumentIdcReferrals { get; set; }
    public DbSet<QCDiscipline> QCDisciplines { get; set; }
    public DbSet<TechnicalQuery> TechnicalQueries { get; set; }
    public DbSet<MOC> MOCs { get; set; }
    public DbSet<MaintenanceRole> MaintenanceRoles { get; set; }
    public DbSet<MaintenanceGroup> MaintenanceGroups { get; set; }
    public DbSet<MaintenanceType> MaintenanceTypes { get; set; }
    public DbSet<MaintenanceStrategyType> MaintenanceStrategyTypes { get; set; }
    public DbSet<EquipmentClass> EquipmentClasses { get; set; }
    public DbSet<StandardReference> StandardReferences { get; set; }
    public DbSet<MaintenanceActivity> MaintenanceActivities { get; set; }
    public DbSet<MaintenanceActivityEquipmentClass> MaintenanceActivityEquipmentClasses { get; set; }
    public DbSet<MaintenanceActivityStrategyType> MaintenanceActivityStrategyTypes { get; set; }
    public DbSet<MaintenanceActivityStandardReference> MaintenanceActivityStandardReferences { get; set; }
    public DbSet<FailureMode> FailureModes { get; set; }
    public DbSet<FailureCause> FailureCauses { get; set; }
    public DbSet<FailureMechanism> FailureMechanisms { get; set; }
    public DbSet<FailureEffect> FailureEffects { get; set; }
    public DbSet<FailureConsequence> FailureConsequences { get; set; }
    public DbSet<FailureModeCause> FailureModeCauses { get; set; }
    public DbSet<FailureCauseMechanism> FailureCauseMechanisms { get; set; }
    public DbSet<PMTemplate> PMTemplates { get; set; }
    public DbSet<ConditionMonitoringPoint> ConditionMonitoringPoints { get; set; }
    public DbSet<EvaluationProfile> EvaluationProfiles { get; set; }
    public DbSet<EvaluationLimit> EvaluationLimits { get; set; }
    public DbSet<ConditionPriorityMapping> ConditionPriorityMappings { get; set; }
    public DbSet<Skill> Skills { get; set; }
    public DbSet<Qualification> Qualifications { get; set; }
    public DbSet<Certification> Certifications { get; set; }
    public DbSet<WorkOrderChangeLog> WorkOrderChangeLogs { get; set; }
    public DbSet<LetterTemplate> LetterTemplates { get; set; }
    public DbSet<LetterLink> LetterLinks { get; set; }
    public DbSet<Tender> Tenders { get; set; }

    protected override void OnModelCreating(ModelBuilder model)
    {
        base.OnModelCreating(model);
        model.Entity<EngineeringDocument>().ToTable("EngineeringDocuments");
        model.Entity<PartCatalogueRequestAttribute>().HasKey(x => x.RequestAttributeId);
        model.Entity<MaintenanceActivityEquipmentClass>().HasKey(x => new { x.MaintenanceActivityId, x.EquipmentClassId });
        model.Entity<MaintenanceActivityStrategyType>().HasKey(x => new { x.MaintenanceActivityId, x.MaintenanceStrategyTypeId });
        model.Entity<MaintenanceActivityStandardReference>().HasKey(x => new { x.MaintenanceActivityId, x.StandardReferenceId });
        model.Entity<FailureModeCause>().HasKey(x => new { x.FailureModeId, x.FailureCauseId });
        model.Entity<FailureCauseMechanism>().HasKey(x => new { x.FailureCauseId, x.FailureMechanismId });
    }

    public override async Task<TableRows?> TableAsync(string? name, CancellationToken ct = default)
        => Database.IsInMemory() ? ClassRows.Of(this, name) : await base.TableAsync(name, ct);
}

public sealed class AIDocumentClassification
{
    public int AIDocumentClassificationId { get; set; }
    public int AttachmentId { get; set; }
    public int? DocumentId { get; set; }
    public string? PredictedCategory { get; set; }
    public string? PredictedDocumentType { get; set; }
    public string? PredictedDisciplineCode { get; set; }
    public string? PredictedProjectHint { get; set; }
    public string? PredictedArea { get; set; }
    public string? PredictedUnit { get; set; }
    public string? PredictedSystem { get; set; }
    public string? PredictedSubsystem { get; set; }
    public string? PredictedRevisionNo { get; set; }
    public string? PredictedIssuePurpose { get; set; }
    public string? PredictedVendorName { get; set; }
    public string? PredictedMRNumber { get; set; }
    public string? PredictedEquipmentTagNumber { get; set; }
    public double ConfidenceScore { get; set; }
    public string ConfidenceLevel { get; set; } = "Low";
    public string? SuggestedTargetModule { get; set; }
    public string ReviewStatus { get; set; } = "Draft";
    public int? ReviewedById { get; set; }
    public DateTime? ReviewedDate { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class TableExtractionRow
{
    public int TableExtractionRowId { get; set; }
    public int TableExtractionBatchId { get; set; }
    public string? TagNumber { get; set; }
    public string? Description { get; set; }
    public string? JunctionBox { get; set; }
    public string? Terminal { get; set; }
    public string? CableNo { get; set; }
    public string? MarshallingCabinet { get; set; }
    public string? MarshallingTerminal { get; set; }
    public string? SystemCabinet { get; set; }
    public string? IoCard { get; set; }
    public string? IoChannel { get; set; }
    public string? IoAddress { get; set; }
    public string? DcsTagNo { get; set; }
    public string? LoopNo { get; set; }
    public string? System { get; set; }
    public string? SignalClass { get; set; }
    public bool? SpareOrHotSpare { get; set; }
    public string? Remarks { get; set; }
    public string? RawExtraJson { get; set; }
    public string MatchStatus { get; set; } = "Unmatched";
    public int? MatchedEquipmentId { get; set; }
    public int? ResultInstrumentId { get; set; }
    public int? ReviewedById { get; set; }
    public DateTime? ReviewedDate { get; set; }
    public string? ReviewComment { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class MaintenanceStrategyHistory
{
    public int MaintenanceStrategyHistoryId { get; set; }
    public int MaintenanceStrategyId { get; set; }
    public int? MaintenanceStrategyAssignmentId { get; set; }
    public int VersionNumber { get; set; }
    public string Action { get; set; } = string.Empty;
    public string? FromStatus { get; set; }
    public string? ToStatus { get; set; }
    public string? ChangesSummary { get; set; }
    public string? Comment { get; set; }
    public int? ActorEmployeeId { get; set; }
    public string? ActorName { get; set; }
    public DateTime Timestamp { get; set; } = DateTime.Now;
}

public sealed class FailureRecord
{
    public int FailureRecordId { get; set; }
    public int EquipmentId { get; set; }
    public int? WorkOrderId { get; set; }
    public DateTime FailureDate { get; set; }
    public string FailureMode { get; set; } = string.Empty;
    public string? FailureCause { get; set; }
    public string? FailureEffect { get; set; }
    public int? FailureModeId { get; set; }
    public int? FailureCauseId { get; set; }
    public string? RootCause { get; set; }
    public string? CorrectiveAction { get; set; }
    public decimal? DowntimeHours { get; set; }
    public string? Description { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.Now;
    public bool IsActive { get; set; } = true;
}

public sealed class KpiTarget : BaseEntity
{
    public int KpiTargetId { get; set; }
    public string KpiKey { get; set; } = string.Empty;
    public decimal TargetValue { get; set; }
    public decimal? WarnValue { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
    public DateTime? ModifiedDate { get; set; }
}

public sealed class WorkRequestStatusHistory
{
    public int WorkRequestStatusHistoryId { get; set; }
    public int WorkRequestId { get; set; }
    public string FromStatus { get; set; } = string.Empty;
    public string ToStatus { get; set; } = string.Empty;
    public int? ChangedById { get; set; }
    public DateTime ChangedDate { get; set; } = DateTime.Now;
    public string? Reason { get; set; }
}

public sealed class BarcodeIdentity
{
    public int BarcodeIdentityId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Symbology { get; set; } = "Code128";
    public string TargetType { get; set; } = string.Empty;
    public int TargetId { get; set; }
    public string Status { get; set; } = "Active";
    public int? CreatedById { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.Now;
    public int PrintCount { get; set; }
    public DateTime? LastPrintedDate { get; set; }
    public DateTime? DisabledDate { get; set; }
    public int? DisabledById { get; set; }
    public string? DisableReason { get; set; }
    public DateTime? RevokedDate { get; set; }
    public int? RevokedById { get; set; }
    public string? RevokeReason { get; set; }
    public int? ReplacedByBarcodeIdentityId { get; set; }
    public int? ReplacesBarcodeIdentityId { get; set; }
}

public sealed class WorkOrderDisciplineReferral
{
    public int WorkOrderDisciplineReferralId { get; set; }
    public int WorkOrderId { get; set; }
    public int DisciplineId { get; set; }
    public int CycleNumber { get; set; } = 1;
    public int? CreatedById { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class WorkOrderDisciplineFinding
{
    public int WorkOrderDisciplineFindingId { get; set; }
    public int WorkOrderId { get; set; }
    public int DisciplineId { get; set; }
    public int CycleNumber { get; set; } = 1;
    public string Decision { get; set; } = "Approve";
    public string? Findings { get; set; }
    public string? FailureModeCode { get; set; }
    public string? FailureCauseCode { get; set; }
    public int? RespondedById { get; set; }
    public DateTime RespondedDate { get; set; } = DateTime.Now;
}

public sealed class WorkOrderStatusHistory
{
    public int WorkOrderStatusHistoryId { get; set; }
    public int WorkOrderId { get; set; }
    public string FromStatus { get; set; } = string.Empty;
    public string ToStatus { get; set; } = string.Empty;
    public int? ChangedById { get; set; }
    public DateTime ChangedDate { get; set; } = DateTime.Now;
    public string? Reason { get; set; }
}

public sealed class MaintenanceHistory
{
    public int MaintenanceHistoryId { get; set; }
    public int EquipmentId { get; set; }
    public int? WorkOrderId { get; set; }
    public DateTime ExecutionDate { get; set; }
    public string? Finding { get; set; }
    public string? ActionTaken { get; set; }
    public string? Technician { get; set; }
    public decimal? DurationHours { get; set; }
    public decimal? Cost { get; set; }
    public string? Description { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.Now;
    public bool IsActive { get; set; } = true;
}

public sealed class WorkOrderTask
{
    public int WorkOrderTaskId { get; set; }
    public int WorkOrderId { get; set; }
    public int TaskNumber { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsCompleted { get; set; }
    public string? CompletedBy { get; set; }
    public DateTime? CompletedDate { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class PermitExecutionRequirement : BaseEntity
{
    public int PermitExecutionRequirementId { get; set; }
    public string PermitType { get; set; } = string.Empty;
    public bool RequireIsolationVerified { get; set; }
    public bool RequireValidGasTest { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class RequiredSkill
{
    public int RequiredSkillId { get; set; }
    public int WorkOrderId { get; set; }
    public int SkillId { get; set; }
    public string? MinimumProficiencyLevel { get; set; }
    public decimal? PlannedHours { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class EmployeeLaborRate : BaseEntity
{
    public int EmployeeLaborRateId { get; set; }
    public int EmployeeId { get; set; }
    public string RateType { get; set; } = "Normal";
    public decimal Rate { get; set; }
    public string Currency { get; set; } = "IRR";
    public DateTime EffectiveFrom { get; set; } = DateTime.Now;
    public DateTime? EffectiveTo { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class IsolationPoint : BaseEntity
{
    public int IsolationPointId { get; set; }
    public int PermitId { get; set; }
    public int? EquipmentId { get; set; }
    public int? AssetId { get; set; }
    public int? FunctionalLocationId { get; set; }
    public string EnergyType { get; set; } = string.Empty;
    public string Location { get; set; } = string.Empty;
    public string? NormalState { get; set; }
    public string? RequiredIsolationState { get; set; }
    public string? IsolationMethod { get; set; }
    public string? LockNumber { get; set; }
    public string? TagNumber { get; set; }
    public string Status { get; set; } = "Requested";
    public int? IsolatedByEmployeeId { get; set; }
    public DateTime? IsolatedDate { get; set; }
    public int? VerifiedByEmployeeId { get; set; }
    public DateTime? VerifiedDate { get; set; }
    public int? DeisolatedByEmployeeId { get; set; }
    public DateTime? DeisolatedDate { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class GasTest : BaseEntity
{
    public int GasTestId { get; set; }
    public int PermitId { get; set; }
    public int? EquipmentId { get; set; }
    public int? FunctionalLocationId { get; set; }
    public string Location { get; set; } = string.Empty;
    public DateTime TestedAt { get; set; }
    public int TesterEmployeeId { get; set; }
    public string? InstrumentTag { get; set; }
    public DateTime? InstrumentCalibrationDueDate { get; set; }
    public string Status { get; set; } = string.Empty;
    public DateTime? ValidUntil { get; set; }
    public string? InvalidationReason { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class Crew : BaseEntity
{
    public int CrewId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int? WorkOrderId { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class EquipmentTag
{
    [Key]
    public int TagId { get; set; }
    public int EquipmentId { get; set; }
    public string TagNumber { get; set; } = string.Empty;
    public string TagType { get; set; } = string.Empty;
    public string? Area { get; set; }
    public string? Service { get; set; }
    public string? LoopNumber { get; set; }
    public string? Description { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.Now;
    public bool IsActive { get; set; } = true;
}

public sealed class Instrument
{
    public int InstrumentId { get; set; }
    public int EquipmentId { get; set; }
    public string InstrumentType { get; set; } = string.Empty;
    public decimal? RangeMin { get; set; }
    public decimal? RangeMax { get; set; }
    public string? Unit { get; set; }
    public string? SignalType { get; set; }
    public int? CalibrationInterval { get; set; }
    public string? LoopNumber { get; set; }
    public string? System { get; set; }
    public string? SignalClass { get; set; }
    public string? ProcessVariable { get; set; }
    public string? Accuracy { get; set; }
    public string? OutputSignal { get; set; }
    public string? PowerSupply { get; set; }
    public string? Communication { get; set; }
    public string? IPRating { get; set; }
    public string? ProcessConnection { get; set; }
    public string? ElectricalConnection { get; set; }
    public string? HazardousArea { get; set; }
    public string? ExProtection { get; set; }
    public string? Zone { get; set; }
    public string? GasGroup { get; set; }
    public string? TempClass { get; set; }
    public string? FailAction { get; set; }
    public decimal? AlarmSetpoint { get; set; }
    public decimal? TripSetpoint { get; set; }
    public string? SIL { get; set; }
    public string? JunctionBox { get; set; }
    public string? MarshallingCabinet { get; set; }
    public string? CableNumber { get; set; }
    public string? BarrierRelay { get; set; }
    public string? IOCardChannel { get; set; }
    public string? SystemCabinet { get; set; }
    public DateTime? LastCalibrationDate { get; set; }
    public DateTime? NextCalibrationDue { get; set; }
    public DateTime? LastMaintenanceDate { get; set; }
    public DateTime? NextMaintenanceDue { get; set; }
    public string CurrentStatus { get; set; } = "InService";
    public DateTime CreatedDate { get; set; } = DateTime.Now;
    public bool IsActive { get; set; } = true;
}

public sealed class IOPoint
{
    public int IOPointId { get; set; }
    public int InstrumentId { get; set; }
    public string TagNumber { get; set; } = string.Empty;
    public string IOType { get; set; } = string.Empty;
    public string? SignalType { get; set; }
    public string? PLCName { get; set; }
    public string? Rack { get; set; }
    public string? Slot { get; set; }
    public string? Channel { get; set; }
    public string? Address { get; set; }
    public string? Description { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.Now;
    public bool IsActive { get; set; } = true;
}

public sealed class FunctionalLocation
{
    public int FunctionalLocationId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Plant { get; set; }
    public string? Area { get; set; }
    public string? Unit { get; set; }
    public int? ParentId { get; set; }
    public string? Description { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.Now;
    public bool IsActive { get; set; } = true;
}

public sealed class EquipmentCriticality : BaseEntity
{
    public int EquipmentCriticalityId { get; set; }
    public int EquipmentId { get; set; }
    public string CriticalityClass { get; set; } = string.Empty;
    public string? RiskLevel { get; set; }
    public string? SafetyImpact { get; set; }
    public string? ProductionImpact { get; set; }
    public string? EnvironmentImpact { get; set; }
    public string? Description { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.Now;
    public bool IsActive { get; set; } = true;
}

public sealed class MaintenanceStrategy : BaseEntity
{
    public int MaintenanceStrategyId { get; set; }
    public int? EquipmentId { get; set; }
    public int? EquipmentClassId { get; set; }
    public string? Title { get; set; }
    public string StrategyType { get; set; } = string.Empty;
    public int? MaintenanceStrategyTypeId { get; set; }
    public string? FailureModeCode { get; set; }
    public int? FailureModeId { get; set; }
    public int? FailureCauseId { get; set; }
    public string? FunctionalFailure { get; set; }
    public string? FailureEffect { get; set; }
    public bool IsHiddenFailure { get; set; }
    public int? ConditionMonitoringPointId { get; set; }
    public string ConsequenceCategory { get; set; } = "Operational";
    public string? Justification { get; set; }
    public string RecommendedTriggerType { get; set; } = "Calendar";
    public string? Frequency { get; set; }
    public string? Description { get; set; }
    public string? TaskType { get; set; }
    public int? OwnerDisciplineId { get; set; }
    public string? RequiredSkills { get; set; }
    public decimal? EstimatedDurationHours { get; set; }
    public int? DefaultIntervalDays { get; set; }
    public string? CbmParameter { get; set; }
    public string? ThresholdUnit { get; set; }
    public decimal? AlarmThreshold { get; set; }
    public decimal? TripThreshold { get; set; }
    public int? PfIntervalDays { get; set; }
    public int? InspectionIntervalDays { get; set; }
    public string? Source { get; set; }
    public DateTime? ReviewDate { get; set; }
    public string Status { get; set; } = "Draft";
    public int VersionNumber { get; set; } = 1;
    public Guid FamilyId { get; set; } = Guid.NewGuid();
    public int? SupersedesStrategyId { get; set; }
    public int? AuthorEmployeeId { get; set; }
    public int? SubmittedByEmployeeId { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public int? ApprovedByEmployeeId { get; set; }
    public string? ApprovedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public DateTime? RetiredAt { get; set; }
    public DateTime? StartDate { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class MaintenanceStrategyAssignment : BaseEntity
{
    public int MaintenanceStrategyAssignmentId { get; set; }
    public int MaintenanceStrategyId { get; set; }
    public int EquipmentId { get; set; }
    public string Status { get; set; } = "Active";
    public DateTime AssignedDate { get; set; } = DateTime.Now;
    public int? AssignedByEmployeeId { get; set; }
    public int? OverrideIntervalDays { get; set; }
    public string? OverrideTaskNote { get; set; }
    public string? OverrideJustification { get; set; }
    public string OverrideStatus { get; set; } = "None";
    public int? OverrideRequestedByEmployeeId { get; set; }
    public int? OverrideApprovedByEmployeeId { get; set; }
    public DateTime? OverrideApprovedAt { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class MaintenancePlan : BaseEntity
{
    public int MaintenancePlanId { get; set; }
    public int EquipmentId { get; set; }
    public int MaintenanceStrategyId { get; set; }
    public int? MaintenanceStrategyAssignmentId { get; set; }
    public string ScheduleMode { get; set; } = "Fixed";
    public DateTime? LastCompletionDate { get; set; }
    public string PlanNumber { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public int? JobPlanId { get; set; }
    public int? IntervalDays { get; set; }
    public string TriggerType { get; set; } = "Calendar";
    public string? MeterType { get; set; }
    public decimal? MeterInterval { get; set; }
    public decimal? LastExecutionMeterReading { get; set; }
    public decimal? NextDueMeterReading { get; set; }
    public DateTime? LastExecutionDate { get; set; }
    public DateTime? NextDueDate { get; set; }
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class MaintenanceSpareUsage : BaseEntity
{
    public int MaintenanceSpareUsageId { get; set; }
    public int WorkOrderId { get; set; }
    public int MaterialItemId { get; set; }
    public decimal Quantity { get; set; }
    public decimal? UnitCost { get; set; }
    public decimal? TotalCost { get; set; }
    public decimal? ReturnedQuantity { get; set; }
    public DateTime UsageDate { get; set; } = DateTime.Now;
    public string? Description { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.Now;
    public bool IsActive { get; set; } = true;
}

public sealed class MaterialItem : BaseEntity
{
    public int MaterialItemId { get; set; }
    public string MaterialCode { get; set; } = string.Empty;
    public string? MaterialType { get; set; }
    public string Description { get; set; } = string.Empty;
    public string? LongDescription { get; set; }
    public int? CategoryId { get; set; }
    public int? DisciplineId { get; set; }
    public int? UomId { get; set; }
    public string? Manufacturer { get; set; }
    public string? ManufacturerPartNumber { get; set; }
    public int? VendorId { get; set; }
    public string? Specification { get; set; }
    public string? Model { get; set; }
    public string? Size { get; set; }
    public string? MaterialGrade { get; set; }
    public bool IsSerialized { get; set; }
    public bool IsBatchControlled { get; set; }
    public bool IsStockItem { get; set; } = true;
    public bool IsCritical { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class MaterialStock : BaseEntity
{
    public int MaterialStockId { get; set; }
    public int MaterialItemId { get; set; }
    public int WarehouseId { get; set; }
    public int? StorageLocationId { get; set; }
    public decimal OnHandQuantity { get; set; }
    public decimal ReservedQuantity { get; set; }
    public decimal? MinimumQuantity { get; set; }
    public decimal? MaximumQuantity { get; set; }
    public decimal? ReorderPoint { get; set; }
    public decimal? ReorderQuantity { get; set; }
    public DateTime? LastUpdated { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
    [NotMapped]
    public decimal AvailableQuantity => OnHandQuantity - ReservedQuantity;
    [NotMapped]
    public bool IsLowStock => ReorderPoint.HasValue && AvailableQuantity <= ReorderPoint.Value;
    [NotMapped]
    public bool IsOutOfStock => OnHandQuantity <= 0;
}

public sealed class InventoryTransaction
{
    public int InventoryTransactionId { get; set; }
    public int MaterialItemId { get; set; }
    public int WarehouseId { get; set; }
    public int? StorageLocationId { get; set; }
    public string TransactionType { get; set; } = string.Empty;
    public decimal Quantity { get; set; }
    public int? UomId { get; set; }
    public string? ReferenceType { get; set; }
    public int? ReferenceId { get; set; }
    public int? WorkOrderId { get; set; }
    public int? StoreRequisitionLineId { get; set; }
    public int? MaterialReservationId { get; set; }
    public int? EmployeeId { get; set; }
    public DateTime TransactionDate { get; set; } = DateTime.Now;
    public string? Reason { get; set; }
    public int? ProductionBatchId { get; set; }
}

public sealed class WorkOrderMaterial
{
    public int WorkOrderMaterialId { get; set; }
    public int WorkOrderId { get; set; }
    public int MaterialItemId { get; set; }
    public decimal RequiredQuantity { get; set; }
    public int? UomId { get; set; }
    public string SupplyCode { get; set; } = "Stock";
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class ProductionTarget : BaseEntity
{
    public int ProductionTargetId { get; set; }
    public DateTime TargetDate { get; set; }
    public int? ProductionOrderId { get; set; }
    public int MaterialItemId { get; set; }
    public int ProductionWorkCenterId { get; set; }
    public int? ShiftDefinitionId { get; set; }
    public decimal TargetQuantity { get; set; }
    public int? UomId { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class JobPlan : BaseEntity
{
    public int JobPlanId { get; set; }
    public string JobPlanNumber { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? Scope { get; set; }
    public decimal? EstimatedDurationHours { get; set; }
    public string? SafetyRequirements { get; set; }
    public int? EquipmentClassId { get; set; }
    public int? MaintenanceActivityId { get; set; }
    public int? StandardReferenceId { get; set; }
    public bool PermitRequired { get; set; }
    public bool LOTORequired { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class TransmittalRecipient
{
    public int TransmittalRecipientId { get; set; }
    public int TransmittalId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string RecipientType { get; set; } = "External";
    public string? Organization { get; set; }
    public bool ResponseRequired { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
    public DateTime? AcknowledgedAt { get; set; }
    public int? AcknowledgedById { get; set; }
    public string? AcknowledgementNote { get; set; }
}

public sealed class Team : BaseEntity
{
    public int TeamId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int MaintenanceGroupId { get; set; }
    public int? SupervisorEmployeeId { get; set; }
    public string? Shift { get; set; }
    public int? ParentTeamId { get; set; }
    public string NodeKind { get; set; } = "Team";
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class TeamMember : BaseEntity
{
    public int TeamMemberId { get; set; }
    public int TeamId { get; set; }
    public int EmployeeId { get; set; }
    public int RoleId { get; set; }
    public DateTime JoinedDate { get; set; } = DateTime.Now;
    public DateTime? LeftDate { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class WorkOrderLabor : BaseEntity
{
    public int WorkOrderLaborId { get; set; }
    public int WorkOrderId { get; set; }
    public int EmployeeId { get; set; }
    public int? TeamId { get; set; }
    public DateTime WorkDate { get; set; } = DateTime.Now;
    public decimal RegularHours { get; set; }
    public decimal OvertimeHours { get; set; }
    public decimal Rate { get; set; }
    public decimal OvertimeRate { get; set; }
    public decimal LaborCost { get; set; }
    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public sealed class LetterReferral : BaseEntity
{
    public int LetterReferralId { get; set; }
    public int LetterId { get; set; }
    public int? ReferredToEmployeeId { get; set; }
    public int? ReferredToDepartmentId { get; set; }
    public string? Instructions { get; set; }
    public DateTime? DueDate { get; set; }
    public string Status { get; set; } = "Pending";
    public bool IsRead { get; set; }
    public DateTime? ReadDate { get; set; }
    public string? ReferredByName { get; set; }
    public DateTime ReferredDate { get; set; } = DateTime.Now;
    public string? ResponseNote { get; set; }
    public DateTime? CompletedDate { get; set; }
    public int? ReferralLetterId { get; set; }
}
