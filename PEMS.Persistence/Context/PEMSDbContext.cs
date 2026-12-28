using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using PEMS.Domain.Entities;
using PEMS.Persistence.Configurations;
using PEMS.Persistence.Definitions;
using PEMS.Persistence.Identity;

namespace PEMS.Persistence.Context;

public partial class PEMSDbContext
    : IdentityDbContext<ApplicationUser, ApplicationRole, int>
{
    /// <summary>Assembly that holds the migrations (project PEMS.Migrations), so this assembly changes only with its own code.</summary>
    public const string MigrationsAssemblyName = "PEMS.Migrations";

    public PEMSDbContext(DbContextOptions<PEMSDbContext> options) : base(options) { }

    /// <summary>Points every relational provider configuration (host, tests, tools) at the migrations assembly unless the caller already chose one, so a
    /// plain UseSqlServer(...) finds the migrations and no call site has to know where they live.</summary>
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
    public DbSet<Permission> Permissions { get; set; }
    public DbSet<RolePermissionGrant> RolePermissionGrants { get; set; }
    public DbSet<RoleAssignment> RoleAssignments { get; set; }
    public DbSet<AuthorizationAuditLog> AuthorizationAuditLogs { get; set; }

    public DbSet<Position> Positions { get; set; }
    public DbSet<SoDPolicy> SoDPolicies { get; set; }

    public DbSet<NavigationVisibilityOverride> NavigationVisibilityOverrides { get; set; }
    public DbSet<DefinitionGrant> DefinitionGrants { get; set; }
    public DbSet<ReferenceDataRowState> ReferenceDataRowStates { get; set; }
    public DbSet<AppliedPackage> AppliedPackages { get; set; }
    public DbSet<GridSavedView> GridSavedViews { get; set; }

    public DbSet<NavigationMenuItem> NavigationMenuItems { get; set; }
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
    public DbSet<Asset> Assets { get; set; }
    public DbSet<WorkOrder> WorkOrders { get; set; }
    public DbSet<SparePart> SpareParts { get; set; }

    public DbSet<MaterialCategory> MaterialCategories { get; set; }
    public DbSet<MaterialUOM> MaterialUOMs { get; set; }
    public DbSet<Warehouse> Warehouses { get; set; }
    public DbSet<StorageLocation> StorageLocations { get; set; }

    public DbSet<PartCatalogueRequestAttribute> PartCatalogueRequestAttributes { get; set; }
    public DbSet<NumberingSequence> NumberingSequences { get; set; }

    public DbSet<NumberingScheme> NumberingSchemes { get; set; }

    public DbSet<IrnReceipt> IrnReceipts { get; set; }

    public DbSet<ProductionWorkCenter> ProductionWorkCenters { get; set; }
    public DbSet<ProductionProduct> ProductionProducts { get; set; }
    public DbSet<ProductionRecipe> ProductionRecipes { get; set; }
    public DbSet<ProductionRecipeItem> ProductionRecipeItems { get; set; }


    public DbSet<MaintenanceTask> MaintenanceTasks { get; set; }
    public DbSet<JobPlanRequiredSkill> JobPlanRequiredSkills { get; set; }
    public DbSet<JobPlanRequiredMaterial> JobPlanRequiredMaterials { get; set; }

    public DbSet<WorkRequest> WorkRequests { get; set; }
    public DbSet<Permit> Permits { get; set; }
    public DbSet<ShiftHandover> ShiftHandovers { get; set; }
    public DbSet<ShiftHandoverItem> ShiftHandoverItems { get; set; }
    public DbSet<ShiftHandoverStatusHistory> ShiftHandoverStatusHistories { get; set; }
    public DbSet<WebAuthnCredential> WebAuthnCredentials { get; set; }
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

    public DbSet<FunctionalRequirement> FunctionalRequirements { get; set; }
    public DbSet<FunctionalFailure> FunctionalFailures { get; set; }

    public DbSet<ConditionMonitoringPoint> ConditionMonitoringPoints { get; set; }

    public DbSet<EvaluationProfile> EvaluationProfiles { get; set; }
    public DbSet<EvaluationLimit> EvaluationLimits { get; set; }
    public DbSet<Finding> Findings { get; set; }

    public DbSet<ConditionPriorityMapping> ConditionPriorityMappings { get; set; }

    public DbSet<StorageProvider> StorageProviders { get; set; }
    public DbSet<StorageRoute> StorageRoutes { get; set; }

    public DbSet<EmployeeAssignment> EmployeeAssignments { get; set; }

    public DbSet<Skill> Skills { get; set; }

    public DbSet<Qualification> Qualifications { get; set; }
    public DbSet<Certification> Certifications { get; set; }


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
    public DbSet<LetterLink> LetterLinks { get; set; }

    public DbSet<Tag> Tags { get; set; }

    public DbSet<Letter> Letters { get; set; }
    public DbSet<Notification> Notifications { get; set; }
    public DbSet<ProcurementPackage> ProcurementPackages { get; set; }

    public DbSet<Tender> Tenders { get; set; }

    public DbSet<ContractApprovalAuthorityRule> ContractApprovalAuthorityRules { get; set; }
    public DbSet<DisciplineTask> DisciplineTasks { get; set; }

    /// <summary>رویدادهای امنیتی بازیابی حساب مدیر؛ فقط‌افزودنی.</summary>
    public DbSet<SecurityEvent> SecurityEvents { get; set; }

    /// <summary>کدهای بازیابی یکبارمصرف حساب مدیر؛ فقط هش، فقط‌افزودنی.</summary>
    public DbSet<AdminRecoveryCode> AdminRecoveryCodes { get; set; }

    /// <summary>Replaced password hashes for the password-history rule; hashes only.</summary>
    public DbSet<PasswordHistoryEntry> PasswordHistory { get; set; }

    /// <summary>The rows of the table a definition names; null when the word stands for none.</summary>
    public virtual Task<TableRows?> TableAsync(string? name, CancellationToken ct = default) => SqlTableRows.OfAsync(this, name, ct);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // One IEntityTypeConfiguration<T> per entity in PEMS.Persistence/Configurations. What stands in ContextModel runs last.
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(PEMSDbContext).Assembly);
        ContextModel.Apply(modelBuilder);
        ModelSeed.Apply(modelBuilder);
    }
}
