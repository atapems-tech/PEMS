using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using PEMS.Domain.Entities;
using PEMS.Persistence.Configurations;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Seed;
using PEMS.WorkflowPlatform.Entities;
using PEMS.WorkflowPlatform.Interfaces;
using PEMS.WorkflowPlatform.Services;

namespace PEMS.Persistence.Context;

public partial class PEMSDbContext
    : IdentityDbContext<ApplicationUser, ApplicationRole, int>, IWorkflowDbContext
{
    /// <summary>Assembly that holds the migrations (project PEMS.Migrations), so this assembly changes only with its own code.</summary>
    public const string MigrationsAssemblyName = "PEMS.Migrations";

    public PEMSDbContext(DbContextOptions<PEMSDbContext> options)
        : base(options)
    {
    }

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

    // این دو مقدار توسط یک Middleware ساده در PEMS.Web ابتدای هر Request از روی کاربر لاگین‌شده
    // پر می‌شوند (نه از طریق IHttpContextAccessor داخل خود Persistence، تا وابستگی اضافه به
    // پکیج‌های ASP.NET Core در این لایه اضافه نشود).
    public int? CurrentUserId { get; set; }
    public string? CurrentUserName { get; set; }

    public DbSet<AuditLog> AuditLogs { get; set; }
    public DbSet<DatabaseUpdateRun> DatabaseUpdateRuns { get; set; }
    public DbSet<LicenseSealRecord> LicenseSeals { get; set; }
    public DbSet<LicenseEventRecord> LicenseEvents { get; set; }
    public DbSet<RolePermission> RolePermissions { get; set; }

    // طبق سند RBAC-ABAC Authorization Architecture (فاز ۱): مدل داده‌ی هسته‌ی مجوزدهی عمومی -
    // RolePermission/RoleModuleAction دست‌نخورده باقی می‌مانند، این‌ها لایه‌ی عمومی‌شده‌ی زیرشان است
    public DbSet<Permission> Permissions { get; set; }
    public DbSet<RolePermissionGrant> RolePermissionGrants { get; set; }
    public DbSet<RoleAssignment> RoleAssignments { get; set; }
    public DbSet<AuthorizationAuditLog> AuthorizationAuditLogs { get; set; }

    // طبق سند RBAC-ABAC Authorization Architecture (فاز ۲): سلسله‌مراتب سازمانی/سمت + تفکیک وظایف
    public DbSet<Position> Positions { get; set; }
    public DbSet<SoDPolicy> SoDPolicies { get; set; }

    // طبق سند «PEMS Phase 6 — User Module & Navigation Visibility Architecture»: تنها Entity
    // تازه‌ی این فاز - استثنای دستیِ Visibility، عمداً جدا از مدل داده‌ی Authorization بالا
    public DbSet<NavigationVisibilityOverride> NavigationVisibilityOverrides { get; set; }
    public DbSet<DefinitionGrant> DefinitionGrants { get; set; }   // SCRUM-591
    public DbSet<ReferenceDataRowState> ReferenceDataRowStates { get; set; }   // SCRUM-803
    public DbSet<DefinitionGrantSummary> DefinitionGrantSummaries { get; set; }   // SCRUM-806 (database view, read-only)
    public DbSet<AppliedPackage> AppliedPackages { get; set; }   // SCRUM-807, 814
    public DbSet<GridSavedView> GridSavedViews { get; set; }   // SCRUM-793

    // سایدبار داده‌محور (مدیریت توسط SystemAdmin؛ قاعده‌ی نمایش آیتم‌های سیستمی از کد)
    public DbSet<NavigationMenuItem> NavigationMenuItems { get; set; }
    public DbSet<AIDocumentClassification> AIDocumentClassifications { get; set; }
    public DbSet<DocumentTagLink> DocumentTagLinks { get; set; }
    public DbSet<Document> Documents { get; set; }
    public DbSet<ContractDocument> ContractDocuments { get; set; }
    public DbSet<MaintenanceDocument> MaintenanceDocuments { get; set; }

    // نام‌گذاری «LegacyUsers» تا با DbSet<ApplicationUser> Users که از IdentityUserContext
    // به ارث می‌رسد تداخل نکند. نام جدول فیزیکی دیتابیس همچنان "Users" است (پایین‌تر در
    // OnModelCreating با ToTable("Users") مشخص شده) تا هیچ Migration/داده‌ی موجودی خراب نشود.
    public DbSet<User> LegacyUsers { get; set; }
    public DbSet<Discipline> Disciplines { get; set; }

    // Definition store (SCRUM-434)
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
    public DbSet<TableExtractionBatch> TableExtractionBatches { get; set; }
    public DbSet<TableExtractionRow> TableExtractionRows { get; set; }
    public DbSet<IOPoint> IOPoints { get; set; }
    public DbSet<EquipmentDatasheet> EquipmentDatasheets { get; set; }
    public DbSet<ControlLoop> ControlLoops { get; set; }
    public DbSet<Alarm> Alarms { get; set; }
    public DbSet<CauseEffect> CauseEffects { get; set; }
    public DbSet<ElectricalEquipment> ElectricalEquipments { get; set; }
    public DbSet<Cable> Cables { get; set; }
    public DbSet<Panel> Panels { get; set; }
    public DbSet<CableConnection> CableConnections { get; set; }
    public DbSet<MechanicalEquipment> MechanicalEquipments { get; set; }
    public DbSet<RotatingEquipment> RotatingEquipments { get; set; }
    public DbSet<StaticEquipment> StaticEquipments { get; set; }
    public DbSet<PipingLine> PipingLines { get; set; }
    public DbSet<Valve> Valves { get; set; }
    public DbSet<PipingComponent> PipingComponents { get; set; }
    public DbSet<PipeSpecification> PipeSpecifications { get; set; }
    public DbSet<EquipmentNozzle> EquipmentNozzles { get; set; }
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

    // طبق سند Inventory & Material Management: Material Master
    public DbSet<MaterialCategory> MaterialCategories { get; set; }
    public DbSet<MaterialUOM> MaterialUOMs { get; set; }
    public DbSet<MaterialItem> MaterialItems { get; set; }
    public DbSet<Warehouse> Warehouses { get; set; }
    public DbSet<StorageLocation> StorageLocations { get; set; }
    public DbSet<MaterialStock> MaterialStocks { get; set; }
    public DbSet<InventoryTransaction> InventoryTransactions { get; set; }
    public DbSet<MaterialReservation> MaterialReservations { get; set; }

    // Phase 2 / P5 - توصیه‌های تأمین (فقط‌خواندن از موجودی/تقاضا؛ هیچ MR/PO/رزرویی نمی‌سازد)
    public DbSet<NetDemandRun> NetDemandRuns { get; set; }
    public DbSet<ReplenishmentRecommendation> ReplenishmentRecommendations { get; set; }
    public DbSet<ReplenishmentRecommendationSource> ReplenishmentRecommendationSources { get; set; }
    public DbSet<ReplenishmentRecommendationHistory> ReplenishmentRecommendationHistories { get; set; }
    public DbSet<StoreRequisition> StoreRequisitions { get; set; }

    // ---- Warehouse: درخواست کاتالوگ قطعه (Part Catalogue Request)
    public DbSet<PartCatalogueTechnicalClass> PartCatalogueTechnicalClasses { get; set; }
    public DbSet<PartCatalogueCommodityGroup> PartCatalogueCommodityGroups { get; set; }
    public DbSet<PartCatalogueProductFamily> PartCatalogueProductFamilies { get; set; }
    public DbSet<PartCatalogueSection> PartCatalogueSections { get; set; }
    public DbSet<PartCatalogueManufacturer> PartCatalogueManufacturers { get; set; }
    public DbSet<PartCatalogueSupplier> PartCatalogueSuppliers { get; set; }
    public DbSet<PartCatalogueCurrency> PartCatalogueCurrencies { get; set; }
    public DbSet<PartCatalogueStockGrade> PartCatalogueStockGrades { get; set; }
    public DbSet<PartCataloguePlanningMethod> PartCataloguePlanningMethods { get; set; }
    public DbSet<PartCatalogueTypeDesignation> PartCatalogueTypeDesignations { get; set; }
    public DbSet<PartCatalogueSectionCommodityGroup> PartCatalogueSectionCommodityGroups { get; set; }
    public DbSet<PartCatalogueCommodityGroupChild> PartCatalogueCommodityGroupChildren { get; set; }
    public DbSet<PartCatalogueWorkflowStep> PartCatalogueWorkflowSteps { get; set; }
    public DbSet<PartCatalogueApproverAssignment> PartCatalogueApproverAssignments { get; set; }
    public DbSet<PartCatalogueOrgLink> PartCatalogueOrgLinks { get; set; }
    public DbSet<PartCatalogueRequest> PartCatalogueRequests { get; set; }
    public DbSet<PartCatalogueSettings> PartCatalogueSettings { get; set; }
    public DbSet<KpiTarget> KpiTargets { get; set; }
    public DbSet<PartCatalogueRequestEquipment> PartCatalogueRequestEquipment { get; set; }
    public DbSet<PartCatalogueRequestAttribute> PartCatalogueRequestAttributes { get; set; }
    public DbSet<PartCatalogueRequestNote> PartCatalogueRequestNotes { get; set; }
    public DbSet<PartCatalogueRequestAttachment> PartCatalogueRequestAttachments { get; set; }
    public DbSet<PartCatalogueRequestStep> PartCatalogueRequestSteps { get; set; }
    public DbSet<PartCatalogueRequestApproval> PartCatalogueRequestApprovals { get; set; }
    public DbSet<StoreRequisitionLine> StoreRequisitionLines { get; set; }
    public DbSet<StoreRequisitionStatusHistory> StoreRequisitionStatusHistories { get; set; }
    public DbSet<WorkOrderMaterial> WorkOrderMaterials { get; set; }
    public DbSet<MrsImportBatch> MrsImportBatches { get; set; }
    public DbSet<MrsImportRow> MrsImportRows { get; set; }
    public DbSet<MrsImportRowMetadata> MrsImportRowMetadata { get; set; }
    public DbSet<NumberingSequence> NumberingSequences { get; set; }

    // SCRUM-40: الگوهای شماره‌گذاری که مدیر سامانه تعیین می‌کند
    public DbSet<NumberingScheme> NumberingSchemes { get; set; }

    // طبق ممیزی Material Management (Gap A) + Step 1/Step 2: IRN - سند رسمی دریافت مادی،
    // جدا از MrsImportBatch/Row (که مکانیزم Import اکسل است).
    public DbSet<IrnReceipt> IrnReceipts { get; set; }
    public DbSet<IrnReceiptLine> IrnReceiptLines { get; set; }
    public DbSet<IrnReceiptStatusHistory> IrnReceiptStatusHistories { get; set; }
    public DbSet<IrnDispositionRecord> IrnDispositionRecords { get; set; }

    // طبق «PEMS Operations & Production Architecture Spec v1» فاز ۱ (Production Core) - همه‌ی
    // موجودیت‌های جدید، بدون تغییر در جدول‌های بالا (Warehouse/StorageLocation/MaterialStock/
    // InventoryTransaction دست‌نخورده می‌مانند - طبق قاعده‌ی REUSE > EXTEND > CREATE).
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

    // طبق «PEMS Operations Phase 2A — Foundational Hardening»: بدون تغییر در جدول‌های فاز ۱ -
    // فقط دو موجودیت جدید (Target/Downtime) و یک ستون افزودنی روی InventoryTransaction (بالاتر
    // در Configuration خودش، نه این‌جا).
    public DbSet<ProductionTarget> ProductionTargets { get; set; }
    public DbSet<ProductionDowntimeEvent> ProductionDowntimeEvents { get; set; }

    // طبق CMMS Production Baseline v1 بند ۱۰.۳-۱۰.۴ (CMMS-02: Maintenance Planning)
    public DbSet<JobPlan> JobPlans { get; set; }
    public DbSet<MaintenanceTask> MaintenanceTasks { get; set; }
    public DbSet<JobPlanRequiredSkill> JobPlanRequiredSkills { get; set; }
    public DbSet<JobPlanRequiredMaterial> JobPlanRequiredMaterials { get; set; }
    public DbSet<WorkOrderTask> WorkOrderTasks { get; set; }

    // طبق CMMS Production Baseline v1 بند P0-05/۸-۹ (CMMS-03: Work Management)
    public DbSet<WorkRequest> WorkRequests { get; set; }
    public DbSet<WorkRequestStatusHistory> WorkRequestStatusHistories { get; set; }
    public DbSet<Permit> Permits { get; set; }
    public DbSet<PermitStatusHistory> PermitStatusHistories { get; set; }
    public DbSet<RoleModuleAction> RoleModuleActions { get; set; }
    public DbSet<IsolationPoint> IsolationPoints { get; set; }
    public DbSet<IsolationStatusHistory> IsolationStatusHistories { get; set; }
    public DbSet<GasTest> GasTests { get; set; }
    public DbSet<GasReading> GasReadings { get; set; }
    public DbSet<GasParameterLimit> GasParameterLimits { get; set; }
    public DbSet<GasTestValidityRule> GasTestValidityRules { get; set; }
    public DbSet<GasTestStatusHistory> GasTestStatusHistories { get; set; }
    public DbSet<SimopsConflict> SimopsConflicts { get; set; }
    public DbSet<SimopsInteractionRule> SimopsInteractionRules { get; set; }
    public DbSet<SimopsConflictStatusHistory> SimopsConflictStatusHistories { get; set; }
    public DbSet<ShiftHandover> ShiftHandovers { get; set; }
    public DbSet<ShiftHandoverItem> ShiftHandoverItems { get; set; }
    public DbSet<ShiftHandoverStatusHistory> ShiftHandoverStatusHistories { get; set; }
    public DbSet<ExecutionGateDecision> ExecutionGateDecisions { get; set; }
    public DbSet<PermitExecutionRequirement> PermitExecutionRequirements { get; set; }
    public DbSet<WebAuthnCredential> WebAuthnCredentials { get; set; }
    public DbSet<PermitApprovalCompetencyRequirement> PermitApprovalCompetencyRequirements { get; set; }
    public DbSet<EmployeeAreaScope> EmployeeAreaScopes { get; set; }
    public DbSet<PermitApprovalAuditRecord> PermitApprovalAuditRecords { get; set; }
    public DbSet<InspectionRecord> InspectionRecords { get; set; }
    public DbSet<InspectionChecklist> InspectionChecklists { get; set; }
    public DbSet<Transmittal> Transmittals { get; set; }
    public DbSet<TransmittalRecipient> TransmittalRecipients { get; set; }
    public DbSet<TransmittalItem> TransmittalItems { get; set; }
    public DbSet<MaterialRequisition> MaterialRequisitions { get; set; }
    public DbSet<MaterialRequisitionItem> MaterialRequisitionItems { get; set; }
    // SCRUM-471: pre-procurement items
    public DbSet<ProcurementDemand> ProcurementDemands { get; set; }
    // SCRUM-470: purchase-order lines and the PO authority table
    public DbSet<PurchaseOrderLine> PurchaseOrderLines { get; set; }
    public DbSet<PurchaseOrderAuthorityRule> PurchaseOrderAuthorityRules { get; set; }
    public DbSet<MaterialRequisitionQuotation> MaterialRequisitionQuotations { get; set; }
    public DbSet<AIExtractedTag> AIExtractedTags { get; set; }
    public DbSet<AIExtractedSpecification> AIExtractedSpecifications { get; set; }
    public DbSet<ChatMessage> ChatMessages { get; set; }
    public DbSet<Vendor> Vendors { get; set; }
    public DbSet<Contract> Contracts { get; set; }
    public DbSet<PurchaseOrder> PurchaseOrders { get; set; }
    public DbSet<ManufacturerDataBook> ManufacturerDataBooks { get; set; }
    public DbSet<MDBDocument> MDBDocuments { get; set; }

    // ارجاع IDC (فاز D - IDC واقعی) - کدام دیسیپلین‌ها برای این مدرک انتخاب شده‌اند
    public DbSet<DocumentIdcReferral> DocumentIdcReferrals { get; set; }

    // بخش QC/QA - دیسیپلین‌های QC (جدا از دیسیپلین مهندسی)، ITP، و NCR
    public DbSet<QCDiscipline> QCDisciplines { get; set; }
    public DbSet<InspectionTestPlan> InspectionTestPlans { get; set; }
    public DbSet<ITPLineItem> ITPLineItems { get; set; }
    public DbSet<NonConformanceReport> NonConformanceReports { get; set; }

    // فاز ۱ نقشه‌راه معماری: TQ/TSR/RFI مستقل
    public DbSet<TechnicalQuery> TechnicalQueries { get; set; }

    // فاز ۲ نقشه‌راه معماری: MOC مستقل
    public DbSet<MOC> MOCs { get; set; }

    // بازنگری CMMS: نقش‌ها و گروه‌های کاری تعمیرونگهداری
    public DbSet<MaintenanceRole> MaintenanceRoles { get; set; }
    public DbSet<MaintenanceGroup> MaintenanceGroups { get; set; }

    // طبق «PEMS — Enterprise Maintenance Master Data & Standards Implementation»: تاکسونومی
    // مرجع نگهداری (Master Data) - جدا از MaintenanceStrategy/MaintenanceTask که رکوردهای
    // تراکنشی‌اند
    public DbSet<MaintenanceType> MaintenanceTypes { get; set; }
    public DbSet<MaintenanceStrategyType> MaintenanceStrategyTypes { get; set; }
    public DbSet<EquipmentClass> EquipmentClasses { get; set; }
    public DbSet<StandardReference> StandardReferences { get; set; }
    public DbSet<MaintenanceActivity> MaintenanceActivities { get; set; }
    public DbSet<MaintenanceActivityEquipmentClass> MaintenanceActivityEquipmentClasses { get; set; }
    public DbSet<MaintenanceActivityStrategyType> MaintenanceActivityStrategyTypes { get; set; }
    public DbSet<MaintenanceActivityStandardReference> MaintenanceActivityStandardReferences { get; set; }

    // طبق «PEMS Phase 2 — Equipment Classification + ISO 14224 Failure Taxonomy + PM/Job Plan
    // Intelligence»: تاکسونومی مرجع خرابی + قالب نگهداری پیشگیرانه
    public DbSet<FailureMode> FailureModes { get; set; }
    public DbSet<FailureCause> FailureCauses { get; set; }
    public DbSet<FailureMechanism> FailureMechanisms { get; set; }
    public DbSet<FailureEffect> FailureEffects { get; set; }
    public DbSet<FailureConsequence> FailureConsequences { get; set; }
    public DbSet<FailureModeCause> FailureModeCauses { get; set; }
    public DbSet<FailureCauseMechanism> FailureCauseMechanisms { get; set; }
    public DbSet<PMTemplate> PMTemplates { get; set; }

    // طبق «PEMS Phase 3 — Equipment Classification Completion» بند ۹: صف بازبینی انسانی
    public DbSet<EquipmentClassificationSuggestion> EquipmentClassificationSuggestions { get; set; }

    // طبق «PEMS Phase 4 — RCM/FMEA/FMECA Decision Intelligence»
    public DbSet<FunctionalRequirement> FunctionalRequirements { get; set; }
    public DbSet<FunctionalFailure> FunctionalFailures { get; set; }
    public DbSet<FMEAAnalysis> FMEAAnalyses { get; set; }
    public DbSet<FMEAItem> FMEAItems { get; set; }
    public DbSet<RCMAnalysis> RCMAnalyses { get; set; }
    public DbSet<RCMDecision> RCMDecisions { get; set; }

    // طبق «PEMS Phase 7 — Maintenance Intelligence & Reliability Operationalization» بند ۲۰
    public DbSet<RcmReviewRecommendation> RcmReviewRecommendations { get; set; }

    // طبق «PEMS Phase 7.6 — Engineering Criticality Assessment & Controlled Maintenance Activation»
    public DbSet<CriticalityAssessment> CriticalityAssessments { get; set; }
    public DbSet<CriticalityAssessmentEvidence> CriticalityAssessmentEvidences { get; set; }

    // طبق «PEMS Phase 9 — Enterprise Reliability, RAM & Predictive Maintenance Intelligence»
    public DbSet<ConditionMonitoringPoint> ConditionMonitoringPoints { get; set; }
    public DbSet<ConditionReading> ConditionReadings { get; set; }
    public DbSet<PredictiveMaintenanceModel> PredictiveMaintenanceModels { get; set; }
    public DbSet<PredictiveMaintenanceResult> PredictiveMaintenanceResults { get; set; }
    public DbSet<AIReliabilityInsight> AIReliabilityInsights { get; set; }

    // طبق «PEMS — Standards-Based Mechanical Equipment Passport & Condition Monitoring» فاز ۱
    public DbSet<EvaluationProfile> EvaluationProfiles { get; set; }
    public DbSet<EvaluationLimit> EvaluationLimits { get; set; }
    public DbSet<Finding> Findings { get; set; }

    // طبق «PEMS — Equipment Passport Audit & CBM» فاز ۱ ممیزی §3.7
    public DbSet<ConditionPriorityMapping> ConditionPriorityMappings { get; set; }

    // طبق «PEMS CMMS — Equipment Functional Location Assignment & Import»: همون الگوی
    // Staging/Batch بالا - فقط برای پیشنهاد/تایید تخصیص Equipment.FunctionalLocationId موجود،
    // نه ساخت رکورد جدید.

    // طبق «PEMS — Enterprise Barcode System»: یک جدول هویت مشترک برای کل PEMS - نه یک جدول
    // جدا به‌ازای هر ماژول (Equipment/Material/Warehouse/StorageLocation).
    public DbSet<BarcodeIdentity> BarcodeIdentities { get; set; }

    // طبق «PEMS — Enterprise File Storage Management»
    public DbSet<StorageProvider> StorageProviders { get; set; }
    public DbSet<StorageRoute> StorageRoutes { get; set; }
    public DbSet<Team> Teams { get; set; }
    public DbSet<TeamMember> TeamMembers { get; set; }
    public DbSet<Crew> Crews { get; set; }
    public DbSet<CrewMember> CrewMembers { get; set; }

    // طبق «PEMS Dynamic Maintenance Organization»
    public DbSet<EmployeeAssignment> EmployeeAssignments { get; set; }

    // طبق PEMS_CMMS_MAINTENANCE_ORGANIZATION_BLUEPRINT.md: مهارت‌ها
    public DbSet<Skill> Skills { get; set; }
    public DbSet<EmployeeSkill> EmployeeSkills { get; set; }
    public DbSet<RequiredSkill> RequiredSkills { get; set; }

    // طبق PEMS_CMMS_MAINTENANCE_ORGANIZATION_BLUEPRINT.md بخش ۱۸-۱۹: صلاحیت و گواهینامه
    public DbSet<Qualification> Qualifications { get; set; }
    public DbSet<EmployeeQualification> EmployeeQualifications { get; set; }
    public DbSet<Certification> Certifications { get; set; }
    public DbSet<EmployeeCertification> EmployeeCertifications { get; set; }

    // طبق سند معماری Labor Cost
    public DbSet<EmployeeLaborRate> EmployeeLaborRates { get; set; }
    public DbSet<WorkOrderLabor> WorkOrderLabors { get; set; }

    // طبق درخواست: ثبت نظر چند دیسیپلین روی یک WorkOrder
    public DbSet<WorkOrderDisciplineReferral> WorkOrderDisciplineReferrals { get; set; }
    public DbSet<WorkOrderDisciplineFinding> WorkOrderDisciplineFindings { get; set; }

    // طبق PEMS_CMMS_ARCHITECTURE.md بخش ۸: تاریخچه‌ی تغییر وضعیت WorkOrder (چه‌کسی/چه‌زمانی/چرا)
    public DbSet<WorkOrderStatusHistory> WorkOrderStatusHistories { get; set; }
    public DbSet<WorkOrderChangeLog> WorkOrderChangeLogs { get; set; }

    // ==============================================================================
    // Workflow Platform (فاز A) - این DbSet ها اینترفیس IWorkflowDbContext (تعریف‌شده در
    // پروژه‌ی مستقل PEMS.WorkflowPlatform) را پیاده‌سازی می‌کنند؛ طبق اصل Dependency
    // Inversion، PEMS.WorkflowPlatform هیچ وابستگی‌ای به این پروژه ندارد.
    // ==============================================================================
    public DbSet<WorkflowDefinition> WorkflowDefinitions { get; set; }
    public DbSet<WorkflowVersion> WorkflowVersions { get; set; }
    public DbSet<WorkflowStage> WorkflowStages { get; set; }
    public DbSet<WorkflowTransition> WorkflowTransitions { get; set; }
    public DbSet<WorkflowInstance> WorkflowInstances { get; set; }
    public DbSet<WorkflowInstanceStage> WorkflowInstanceStages { get; set; }
    public DbSet<WorkflowInstanceStageCandidate> WorkflowInstanceStageCandidates { get; set; }
    public DbSet<WorkflowActorResponsibility> WorkflowActorResponsibilities { get; set; }
    public DbSet<WorkflowActorResponsibilityPosition> WorkflowActorResponsibilityPositions { get; set; }
    public DbSet<CommodityGroupResponsible> CommodityGroupResponsibles { get; set; }
    public DbSet<WorkflowHistory> WorkflowHistories { get; set; }
    public DbSet<WorkflowBinding> WorkflowBindings { get; set; }
    public DbSet<WorkflowConfigAudit> WorkflowConfigAudits { get; set; }
    public DbSet<RoutingRule> RoutingRules { get; set; }
    public DbSet<AIConfidenceSettings> AIConfidenceSettings { get; set; }
    public DbSet<EngineeringRelationship> EngineeringRelationships { get; set; }
    public DbSet<KnowledgeBaseEntry> KnowledgeBaseEntries { get; set; }
    public DbSet<SavedFilter> SavedFilters { get; set; }
    public DbSet<UserDashboardWidget> UserDashboardWidgets { get; set; }
    public DbSet<LetterStar> LetterStars { get; set; }
    public DbSet<LetterTemplate> LetterTemplates { get; set; }
    public DbSet<LetterApprovalStep> LetterApprovalSteps { get; set; }
    public DbSet<LetterVersion> LetterVersions { get; set; }
    public DbSet<LetterViewLog> LetterViewLogs { get; set; }
    public DbSet<LetterNumberSequence> LetterNumberSequences { get; set; }
    public DbSet<LetterRecipient> LetterRecipients { get; set; }
    public DbSet<CorrespondentParty> CorrespondentParties { get; set; }
    public DbSet<LetterLink> LetterLinks { get; set; }

    // کارتابل نامه‌نگاری: وضعیت شخصی (سطل/آرشیو)، تفویض، قانون مسیریابی، گروه مخاطبین، یادآور، تنظیمات
    public DbSet<LetterUserState> LetterUserStates { get; set; }
    public DbSet<LetterDelegation> LetterDelegations { get; set; }
    public DbSet<LetterRoutingRule> LetterRoutingRules { get; set; }
    public DbSet<LetterContactGroup> LetterContactGroups { get; set; }
    public DbSet<LetterContactGroupMember> LetterContactGroupMembers { get; set; }
    public DbSet<LetterReminder> LetterReminders { get; set; }
    public DbSet<Tag> Tags { get; set; }
    public DbSet<LetterTag> LetterTags { get; set; }

    // SCRUM-1250 (wave 2g): the tasks, task spaces, members, watchers, meetings and attendees are the models of the module tasks on their tables (no entity here)

    public DbSet<Letter> Letters { get; set; }
    public DbSet<LetterReferral> LetterReferrals { get; set; }
    public DbSet<LetterReview> LetterReviews { get; set; }
    public DbSet<Notification> Notifications { get; set; }
    public DbSet<ProcurementPackage> ProcurementPackages { get; set; }
    public DbSet<ProcurementCommunication> ProcurementCommunications { get; set; }
    public DbSet<ProcurementCommunicationResponse> ProcurementCommunicationResponses { get; set; }
    public DbSet<ProcurementApproval> ProcurementApprovals { get; set; }

    // Package Procurement Contract Finalization (Phase 1 — Domain/Data Foundation)
    public DbSet<VendorQualificationHistory> VendorQualificationHistories { get; set; }
    public DbSet<ContractRevision> ContractRevisions { get; set; }
    public DbSet<ContractDisciplineReview> ContractDisciplineReviews { get; set; }
    public DbSet<Tender> Tenders { get; set; }
    public DbSet<TenderInvitedVendor> TenderInvitedVendors { get; set; }
    public DbSet<Bid> Bids { get; set; }

    // SCRUM-429: ارسال ایمیلی دعوت‌نامه‌ی مناقصه (سابقه‌ی ارسال)
    public DbSet<TenderInvitationDispatch> TenderInvitationDispatches { get; set; }
    public DbSet<BidEvaluation> BidEvaluations { get; set; }
    public DbSet<BidNegotiation> BidNegotiations { get; set; }
    public DbSet<ContractNTP> ContractNTPs { get; set; }
    public DbSet<ContractApprovalAuthorityRule> ContractApprovalAuthorityRules { get; set; }
    public DbSet<DisciplineTask> DisciplineTasks { get; set; }

    /// <summary>رویدادهای امنیتی بازیابی حساب مدیر (SCRUM-357)؛ فقط‌افزودنی.</summary>
    public DbSet<SecurityEvent> SecurityEvents { get; set; }

    /// <summary>کدهای بازیابی یکبارمصرف حساب مدیر (SCRUM-355)؛ فقط هش، فقط‌افزودنی.</summary>
    public DbSet<AdminRecoveryCode> AdminRecoveryCodes { get; set; }

    /// <summary>Replaced password hashes for the password-history rule (SCRUM-412); hashes only.</summary>
    public DbSet<PasswordHistoryEntry> PasswordHistory { get; set; }

    public override int SaveChanges()
    {
        // Phase 1 Hardening: نسخه‌ی Published/Retired گردش‌کار تغییرناپذیر است (ساختار، مراحل، گذارها)
        WorkflowVersionImmutabilityGuard.Enforce(this);
        var pending = BeforeSave();
        var result = base.SaveChanges();
        if (pending.Count > 0)
        {
            FinalizeAuditEntries(pending);
            base.SaveChanges();
        }
        return result;
    }

    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        await WorkflowVersionImmutabilityGuard.EnforceAsync(this, cancellationToken);
        var pending = BeforeSave();
        var result = await base.SaveChangesAsync(cancellationToken);
        if (pending.Count > 0)
        {
            FinalizeAuditEntries(pending);
            await base.SaveChangesAsync(cancellationToken);
        }
        return result;
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // One IEntityTypeConfiguration<T> per entity in PEMS.Persistence/Configurations, and those of PEMS.WorkflowPlatform (its own assembly). What stands in ContextModel runs last.
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(PEMSDbContext).Assembly);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(WorkflowInstance).Assembly);
        ContextModel.Apply(modelBuilder);
        ModelSeed.Apply(modelBuilder);
    }
}
