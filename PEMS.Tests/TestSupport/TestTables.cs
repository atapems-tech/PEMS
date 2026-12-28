using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Common;
using PEMS.Persistence.Context;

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
