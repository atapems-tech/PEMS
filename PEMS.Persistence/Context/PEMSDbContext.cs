using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using PEMS.Domain.Entities;
using PEMS.Persistence.Configurations;
using PEMS.Persistence.Identity;

namespace PEMS.Persistence.Context;

public partial class PEMSDbContext
    : IdentityDbContext<ApplicationUser, ApplicationRole, int>
{
    /// <summary>Assembly that holds the migrations (project PEMS.Migrations), so this assembly changes only with its own code.</summary>
    public const string MigrationsAssemblyName = "PEMS.Migrations";

    private readonly TimeProvider _clock;

    public PEMSDbContext(DbContextOptions<PEMSDbContext> options, TimeProvider? clock = null)
        : base(options) => _clock = clock ?? TimeProvider.System;

    /// <summary>
    /// Points every relational provider configuration (host, tests, tools) at the migrations assembly unless the caller already chose one,
    /// so a plain UseSqlServer(...) finds the migrations and no call site has to know where they live.
    /// </summary>
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        var relational = optionsBuilder.Options.Extensions.OfType<RelationalOptionsExtension>().FirstOrDefault();
        if (relational is { MigrationsAssembly: null })
            ((IDbContextOptionsBuilderInfrastructure)optionsBuilder).AddOrUpdateExtension(relational.WithMigrationsAssembly(MigrationsAssemblyName));
    }

    public DbSet<AuditLog> AuditLogs { get; set; }
    public DbSet<DatabaseUpdateRun> DatabaseUpdateRuns { get; set; }
    public DbSet<LicenseSealRecord> LicenseSeals { get; set; }
    public DbSet<LicenseEventRecord> LicenseEvents { get; set; }
    public DbSet<RolePermission> RolePermissions { get; set; }

    public DbSet<Permission> Permissions { get; set; }
    public DbSet<RolePermissionGrant> RolePermissionGrants { get; set; }
    public DbSet<RoleAssignment> RoleAssignments { get; set; }
    public DbSet<AuthorizationAuditLog> AuthorizationAuditLogs { get; set; }

    public DbSet<Position> Positions { get; set; }
    public DbSet<SoDPolicy> SoDPolicies { get; set; }

    public DbSet<NavigationVisibilityOverride> NavigationVisibilityOverrides { get; set; }
    public DbSet<DefinitionGrant> DefinitionGrants { get; set; }
    public DbSet<ReferenceDataRowState> ReferenceDataRowStates { get; set; }
    public DbSet<DefinitionGrantSummary> DefinitionGrantSummaries { get; set; }   // a database view, read-only
    public DbSet<AppliedPackage> AppliedPackages { get; set; }
    public DbSet<GridSavedView> GridSavedViews { get; set; }

    public DbSet<NavigationMenuItem> NavigationMenuItems { get; set; }
    public DbSet<AIDocumentClassification> AIDocumentClassifications { get; set; }
    public DbSet<Document> Documents { get; set; }
    public DbSet<ContractDocument> ContractDocuments { get; set; }
    public DbSet<MaintenanceDocument> MaintenanceDocuments { get; set; }

    // "LegacyUsers", because Users of IdentityUserContext holds the accounts; the table is still "Users" (ToTable in the configuration).
    public DbSet<User> LegacyUsers { get; set; }
    public DbSet<Discipline> Disciplines { get; set; }

    public DbSet<PEMS.Domain.Entities.Definitions.Definition> Definitions { get; set; }
    public DbSet<PEMS.Domain.Entities.Definitions.DefinitionVersion> DefinitionVersions { get; set; }
    public DbSet<PEMS.Domain.Entities.Definitions.DefinitionReference> DefinitionReferences { get; set; }
    public DbSet<PEMS.Domain.Entities.Definitions.DefinitionStamp> DefinitionStamps { get; set; }
    public DbSet<DocumentTypeCode> DocumentTypeCodes { get; set; }
    public DbSet<VendorDocumentTypologyCode> VendorDocumentTypologyCodes { get; set; }
    public DbSet<Department> Departments { get; set; }
    public DbSet<Project> Projects { get; set; }
    public DbSet<Employee> Employees { get; set; }
    public DbSet<EngineeringDocument> EngineeringDocuments { get; set; }
    public DbSet<DocumentAttachment> DocumentAttachments { get; set; }
    public DbSet<DocumentRevision> DocumentRevisions { get; set; }
    public DbSet<DocumentWorkflow> DocumentWorkflows { get; set; }
    public DbSet<Equipment> Equipments { get; set; }
    public DbSet<EquipmentTag> EquipmentTags { get; set; }
    public DbSet<Instrument> Instruments { get; set; }
    public DbSet<CalibrationHistory> CalibrationHistories { get; set; }
    public DbSet<TableExtractionRow> TableExtractionRows { get; set; }
    public DbSet<IOPoint> IOPoints { get; set; }
    public DbSet<ControlLoop> ControlLoops { get; set; }
    public DbSet<Alarm> Alarms { get; set; }
    public DbSet<CauseEffect> CauseEffects { get; set; }
    public DbSet<MechanicalEquipment> MechanicalEquipments { get; set; }
    public DbSet<RotatingEquipment> RotatingEquipments { get; set; }
    public DbSet<StaticEquipment> StaticEquipments { get; set; }
    public DbSet<Valve> Valves { get; set; }
    public DbSet<Asset> Assets { get; set; }
    public DbSet<FunctionalLocation> FunctionalLocations { get; set; }
    public DbSet<EquipmentCriticality> EquipmentCriticalities { get; set; }
    public DbSet<MaintenanceStrategy> MaintenanceStrategies { get; set; }
    public DbSet<MaintenanceStrategyAssignment> MaintenanceStrategyAssignments { get; set; }
    public DbSet<MaintenanceStrategyHistory> MaintenanceStrategyHistories { get; set; }
    public DbSet<MaintenancePlan> MaintenancePlans { get; set; }
    public DbSet<WorkOrder> WorkOrders { get; set; }
    public DbSet<MaintenanceHistory> MaintenanceHistories { get; set; }
    public DbSet<SparePart> SpareParts { get; set; }
    public DbSet<MaintenanceSpareUsage> MaintenanceSpareUsages { get; set; }
    public DbSet<FailureRecord> FailureRecords { get; set; }

    public DbSet<MaterialCategory> MaterialCategories { get; set; }
    public DbSet<MaterialUOM> MaterialUOMs { get; set; }
    public DbSet<MaterialItem> MaterialItems { get; set; }
    public DbSet<Warehouse> Warehouses { get; set; }
    public DbSet<StorageLocation> StorageLocations { get; set; }
    public DbSet<MaterialStock> MaterialStocks { get; set; }
    public DbSet<InventoryTransaction> InventoryTransactions { get; set; }

    public DbSet<PartCatalogueRequestAttribute> PartCatalogueRequestAttributes { get; set; }
    public DbSet<KpiTarget> KpiTargets { get; set; }
    public DbSet<WorkOrderMaterial> WorkOrderMaterials { get; set; }
    public DbSet<MrsImportBatch> MrsImportBatches { get; set; }
    public DbSet<MrsImportRow> MrsImportRows { get; set; }
    public DbSet<NumberingSequence> NumberingSequences { get; set; }

    public DbSet<NumberingScheme> NumberingSchemes { get; set; }

    public DbSet<IrnReceipt> IrnReceipts { get; set; }

    public DbSet<ProductionWorkCenter> ProductionWorkCenters { get; set; }
    public DbSet<ShiftDefinition> ShiftDefinitions { get; set; }
    public DbSet<ProductionOrder> ProductionOrders { get; set; }
    public DbSet<ProductionProduct> ProductionProducts { get; set; }
    public DbSet<ProductionRecipe> ProductionRecipes { get; set; }
    public DbSet<ProductionRecipeItem> ProductionRecipeItems { get; set; }
    public DbSet<ProductionRun> ProductionRuns { get; set; }
    public DbSet<ProductionBatch> ProductionBatches { get; set; }
    public DbSet<ProductionInput> ProductionInputs { get; set; }
    public DbSet<ProductionOutput> ProductionOutputs { get; set; }
    public DbSet<ProductionLoss> ProductionLosses { get; set; }
    public DbSet<ProductionEvent> ProductionEvents { get; set; }

    public DbSet<ProductionTarget> ProductionTargets { get; set; }

    public DbSet<JobPlan> JobPlans { get; set; }
    public DbSet<MaintenanceTask> MaintenanceTasks { get; set; }
    public DbSet<JobPlanRequiredSkill> JobPlanRequiredSkills { get; set; }
    public DbSet<JobPlanRequiredMaterial> JobPlanRequiredMaterials { get; set; }
    public DbSet<WorkOrderTask> WorkOrderTasks { get; set; }

    public DbSet<WorkRequest> WorkRequests { get; set; }
    public DbSet<WorkRequestStatusHistory> WorkRequestStatusHistories { get; set; }
    public DbSet<Permit> Permits { get; set; }
    public DbSet<RoleModuleAction> RoleModuleActions { get; set; }
    public DbSet<IsolationPoint> IsolationPoints { get; set; }
    public DbSet<GasTest> GasTests { get; set; }
    public DbSet<ShiftHandover> ShiftHandovers { get; set; }
    public DbSet<ShiftHandoverItem> ShiftHandoverItems { get; set; }
    public DbSet<ShiftHandoverStatusHistory> ShiftHandoverStatusHistories { get; set; }
    public DbSet<PermitExecutionRequirement> PermitExecutionRequirements { get; set; }
    public DbSet<WebAuthnCredential> WebAuthnCredentials { get; set; }
    public DbSet<InspectionRecord> InspectionRecords { get; set; }
    public DbSet<Transmittal> Transmittals { get; set; }
    public DbSet<TransmittalRecipient> TransmittalRecipients { get; set; }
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

    public DbSet<FunctionalRequirement> FunctionalRequirements { get; set; }
    public DbSet<FunctionalFailure> FunctionalFailures { get; set; }

    public DbSet<ConditionMonitoringPoint> ConditionMonitoringPoints { get; set; }
    public DbSet<ConditionReading> ConditionReadings { get; set; }

    public DbSet<EvaluationProfile> EvaluationProfiles { get; set; }
    public DbSet<EvaluationLimit> EvaluationLimits { get; set; }
    public DbSet<Finding> Findings { get; set; }

    public DbSet<ConditionPriorityMapping> ConditionPriorityMappings { get; set; }

    public DbSet<BarcodeIdentity> BarcodeIdentities { get; set; }

    public DbSet<StorageProvider> StorageProviders { get; set; }
    public DbSet<StorageRoute> StorageRoutes { get; set; }
    public DbSet<Team> Teams { get; set; }
    public DbSet<TeamMember> TeamMembers { get; set; }
    public DbSet<Crew> Crews { get; set; }

    public DbSet<EmployeeAssignment> EmployeeAssignments { get; set; }

    public DbSet<Skill> Skills { get; set; }
    public DbSet<RequiredSkill> RequiredSkills { get; set; }

    public DbSet<Qualification> Qualifications { get; set; }
    public DbSet<Certification> Certifications { get; set; }

    public DbSet<EmployeeLaborRate> EmployeeLaborRates { get; set; }
    public DbSet<WorkOrderLabor> WorkOrderLabors { get; set; }

    public DbSet<WorkOrderDisciplineReferral> WorkOrderDisciplineReferrals { get; set; }
    public DbSet<WorkOrderDisciplineFinding> WorkOrderDisciplineFindings { get; set; }

    public DbSet<WorkOrderStatusHistory> WorkOrderStatusHistories { get; set; }
    public DbSet<WorkOrderChangeLog> WorkOrderChangeLogs { get; set; }

    // The tables of the approvals before the flows of the models: kept to be read (their approvals moved, ModelFlowCutover). Nothing starts or decides in them.
    public DbSet<WorkflowDefinition> WorkflowDefinitions { get; set; }
    public DbSet<WorkflowVersion> WorkflowVersions { get; set; }
    public DbSet<WorkflowStage> WorkflowStages { get; set; }
    public DbSet<WorkflowTransition> WorkflowTransitions { get; set; }
    public DbSet<WorkflowInstance> WorkflowInstances { get; set; }
    public DbSet<WorkflowInstanceStage> WorkflowInstanceStages { get; set; }
    public DbSet<WorkflowInstanceStageCandidate> WorkflowInstanceStageCandidates { get; set; }
    public DbSet<WorkflowActorResponsibility> WorkflowActorResponsibilities { get; set; }
    public DbSet<WorkflowActorResponsibilityPosition> WorkflowActorResponsibilityPositions { get; set; }
    public DbSet<WorkflowHistory> WorkflowHistories { get; set; }
    public DbSet<WorkflowBinding> WorkflowBindings { get; set; }
    public DbSet<KnowledgeBaseEntry> KnowledgeBaseEntries { get; set; }
    public DbSet<LetterTemplate> LetterTemplates { get; set; }
    public DbSet<CorrespondentParty> CorrespondentParties { get; set; }
    public DbSet<LetterLink> LetterLinks { get; set; }

    public DbSet<Tag> Tags { get; set; }

    public DbSet<Letter> Letters { get; set; }
    public DbSet<LetterReferral> LetterReferrals { get; set; }
    public DbSet<Notification> Notifications { get; set; }
    public DbSet<ProcurementPackage> ProcurementPackages { get; set; }
    public DbSet<ProcurementApproval> ProcurementApprovals { get; set; }

    public DbSet<Tender> Tenders { get; set; }
    public DbSet<TenderInvitedVendor> TenderInvitedVendors { get; set; }
    public DbSet<Bid> Bids { get; set; }

    public DbSet<BidEvaluation> BidEvaluations { get; set; }
    public DbSet<ContractNTP> ContractNTPs { get; set; }
    public DbSet<ContractApprovalAuthorityRule> ContractApprovalAuthorityRules { get; set; }
    public DbSet<DisciplineTask> DisciplineTasks { get; set; }

    /// <summary>رویدادهای امنیتی بازیابی حساب مدیر (SCRUM-357)؛ فقط‌افزودنی.</summary>
    public DbSet<SecurityEvent> SecurityEvents { get; set; }

    /// <summary>کدهای بازیابی یکبارمصرف حساب مدیر (SCRUM-355)؛ فقط هش، فقط‌افزودنی.</summary>
    public DbSet<AdminRecoveryCode> AdminRecoveryCodes { get; set; }

    /// <summary>Replaced password hashes for the password-history rule (SCRUM-412); hashes only.</summary>
    public DbSet<PasswordHistoryEntry> PasswordHistory { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // One IEntityTypeConfiguration<T> per entity in PEMS.Persistence/Configurations. What stands in ContextModel runs last.
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(PEMSDbContext).Assembly);
        ContextModel.Apply(modelBuilder);
        ModelSeed.Apply(modelBuilder);
    }
}
