using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1348: the entity catalog, read from the permission sets of the modules, is the catalog the C# list held. One line per entity, written down from that list:
/// name, key | read, create, edit and delete permission | read roles, write roles | number of readable and writable fields | narrow read grants with their number of fields.
/// </summary>
public sealed class EntityCatalogShippedTests
{
    private const string Before = """
        Alarm AlarmId | - - - - | - - | 11 0 |
        ApplicationRole Id | - - - - | SystemAdmin SystemAdmin | 8 3 |
        ApplicationUser Id | - - - - | SystemAdmin - | 4 0 |
        Asset AssetId | - - - - | - - | 10 9 |
        AuditLog AuditLogId | - - - - | SystemAdmin - | 9 0 |
        AuthorizationAuditLog AuthorizationAuditLogId | - - - - | SystemAdmin - | 11 0 |
        Bid BidId | Tender.View - - - | - - | 11 0 | ProcurementPackage.View=2
        BidEvaluation BidEvaluationId | Tender.View - - - | - - | 7 0 |
        CalibrationHistory CalibrationHistoryId | - - - - | - - | 14 0 |
        CauseEffect CauseEffectId | - - - - | - - | 9 0 |
        Certification CertificationId | MaintenanceMasterData.View MaintenanceMasterData.Create MaintenanceMasterData.Edit - | - - | 6 5 | SystemAdmin+EngineeringManager=3
        ConditionMonitoringPoint ConditionMonitoringPointId | CMFinding.Create - - - | - - | 7 0 |
        ConditionPriorityMapping ConditionPriorityMappingId | MaintenanceMasterData.View MaintenanceMasterData.Create MaintenanceMasterData.Edit - | - - | 6 5 |
        ConditionReading ConditionReadingId | CMFinding.Create - - - | - - | 4 0 |
        Contract ContractId | Contracts.View - - - | - - | 13 0 | Vendors.View=2
        ContractApprovalAuthorityRule ContractApprovalAuthorityRuleId | - - - - | SystemAdmin SystemAdmin | 8 7 |
        ContractDocument DocumentId | Contracts.View Contracts.Edit - - | - - | 8 8 |
        ContractNTP ContractNTPId | Contracts.View - - - | - - | 6 0 |
        ControlLoop LoopId | - - - - | - - | 9 0 |
        CorrespondentParty CorrespondentPartyId | Correspondence.Create - - - | - - | 3 0 |
        DefinitionGrant DefinitionGrantId | - - - - | SystemAdmin SystemAdmin | 8 5 |
        DefinitionGrantSummary GrantKey | - - - - | SystemAdmin - | 6 0 |
        Department DepartmentId | - - - - | SystemAdmin+EngineeringManager SystemAdmin+EngineeringManager | 6 5 | Correspondence.Create=3, Correspondence.View=3, EngineeringDocuments.View=3
        Discipline DisciplineId | DisciplineMaster.View DisciplineMaster.Create DisciplineMaster.Edit - | - - | 8 7 | Correspondence.Create=3, Correspondence.View=3, DisciplineWorkspace.View=3, EngineeringDocuments.View=3, MaintenanceMasterData.View=3, MaintenanceStrategy.View=3, MaterialItem.View=3, MaterialRequisition.Create=3, PreProcurement.View=4, ProcurementPackage.Create=3, ProcurementPackage.View=2, Relationship.View=2, SystemAdmin+EngineeringManager=3, Team.View=2, VDR.View=3, WorkOrder.View=3
        DisciplineTask DisciplineTaskId | DisciplineWorkspace.View DisciplineWorkspace.Create DisciplineWorkspace.Edit - | - - | 12 10 |
        Document DocumentId | - - - - | SystemAdmin - | 5 0 | Correspondence.Create=5
        DocumentAttachment AttachmentId | OCRProcessing.View - - - | - - | 7 0 |
        DocumentRevision RevisionId | EngineeringDocuments.View - - - | - - | 6 11 | EngineeringDocuments.Edit=5
        DocumentWorkflow WorkflowId | EngineeringDocuments.View - - - | - - | 4 7 |
        Employee EmployeeId | - - - - | SystemAdmin+EngineeringManager SystemAdmin+EngineeringManager | 16 13 | Correspondence.Create=4, Crew.View=4, DisciplineMaster.View=2, DisciplineWorkspace.View=4, MaterialItem.View=3, MaterialRequisition.Create=4, PartCatalogue.Admin=5, Permit.View=3, Production.View=4, ShiftHandover.View=4, Team.View=4, WorkOrder.View=4
        EngineeringDocument DocumentId | EngineeringDocuments.View - - - | - - | 14 0 | DCC.View=6, DisciplineMaster.View=2, DisciplineWorkspace.View=8, Relationship.View=3
        Equipment EquipmentId | Equipment.View - - - | - - | 24 0 | CMFinding.View=2, CriticalityAssessment.View=4, DisciplineWorkspace.View=6, EquipmentCriticality.View=3, Inspection.View=2, MaintenanceMasterData.View=3, MaintenancePlan.View=3, Production.View=4, RCMFMEA.View=5, Relationship.View=10, WorkOrder.View=3
        EquipmentClass EquipmentClassId | MaintenanceMasterData.View MaintenanceMasterData.Create MaintenanceMasterData.Edit - | - - | 10 7 | CriticalityAssessment.View=3, JobPlan.View=4, MaintenanceStrategy.View=4
        EquipmentCriticality EquipmentCriticalityId | EquipmentCriticality.View - - - | - - | 10 0 |
        EvaluationLimit EvaluationLimitId | MaintenanceMasterData.View MaintenanceMasterData.Create MaintenanceMasterData.Edit - | - - | 9 8 |
        EvaluationProfile EvaluationProfileId | MaintenanceMasterData.View MaintenanceMasterData.Create MaintenanceMasterData.Edit - | - - | 13 11 |
        FailureCause FailureCauseId | CMFinding.View - - - | - - | 6 0 | MaintenanceMasterData.View=4, WorkOrder.View=5
        FailureMode FailureModeId | MaintenanceMasterData.View MaintenanceMasterData.Create MaintenanceMasterData.Edit - | - - | 12 8 | CMFinding.View=3, RCMFMEA.View=4
        Finding FindingId | CMFinding.View CMFinding.Create CMFinding.Create - | - - | 14 8 | Equipment.View=4
        FunctionalFailure FunctionalFailureId | RCMFMEA.View RCMFMEA.Edit - - | - - | 7 4 |
        FunctionalLocation FunctionalLocationId | FunctionalLocation.View - - - | - - | 10 0 | Production.View=3
        FunctionalRequirement FunctionalRequirementId | RCMFMEA.View RCMFMEA.Edit - - | - - | 8 5 |
        IOPoint IOPointId | - - - - | - - | 13 0 |
        IdentityUserRole RoleId | - - - - | SystemAdmin - | 2 0 |
        InspectionRecord InspectionRecordId | Inspection.View - - - | - - | 15 0 | CMFinding.Create=5
        Instrument InstrumentId | - - - - | - - | 37 0 |
        InventoryTransaction InventoryTransactionId | MaterialItem.View - - - | - - | 16 0 |
        JobPlan JobPlanId | JobPlan.View - - - | - - | 11 0 | MaintenanceMasterData.View=5, MaintenancePlan.Create=4
        JobPlanRequiredMaterial JobPlanRequiredMaterialId | JobPlan.View JobPlan.Edit JobPlan.Edit JobPlan.Edit | - - | 6 3 |
        JobPlanRequiredSkill JobPlanRequiredSkillId | JobPlan.View JobPlan.Edit JobPlan.Edit JobPlan.Edit | - - | 6 4 |
        Letter LetterId | Correspondence.View - - - | - - | 15 0 |
        MOC MOCId | - - - - | SystemAdmin - | 1 0 |
        MaintenanceActivity MaintenanceActivityId | MaintenanceMasterData.View MaintenanceMasterData.Create MaintenanceMasterData.Edit - | - - | 11 9 |
        MaintenanceGroup MaintenanceGroupId | MaintenanceMasterData.View MaintenanceMasterData.Create MaintenanceMasterData.Edit - | - - | 9 7 | Team.View=4
        MaintenancePlan MaintenancePlanId | MaintenancePlan.View - - - | - - | 3 0 | JobPlan.View=3
        MaintenanceRole MaintenanceRoleId | Crew.View - - - | - - | 7 0 | Team.View=4
        MaintenanceSpareUsage MaintenanceSpareUsageId | WorkOrder.View - - - | - - | 11 0 |
        MaintenanceStrategyType MaintenanceStrategyTypeId | MaintenanceMasterData.View MaintenanceMasterData.Create MaintenanceMasterData.Edit - | - - | 9 7 | RCMFMEA.View=3
        MaintenanceTask MaintenanceTaskId | JobPlan.View JobPlan.Edit JobPlan.Edit JobPlan.Edit | - - | 7 6 |
        MaintenanceType MaintenanceTypeId | MaintenanceMasterData.View MaintenanceMasterData.Create MaintenanceMasterData.Edit - | - - | 9 7 |
        MaterialCategory MaterialCategoryId | - InventoryMasterData.Create InventoryMasterData.Edit - | - - | 7 6 |
        MaterialItem MaterialItemId | MaterialItem.View - - - | - - | 19 0 | IRN.Create=5, JobPlan.View=5, MrsImport.View=2, Production.View=4, StoreRequisition.View=5, WorkOrder.View=5
        MaterialRequisition MRId | MaterialRequisition.View - - - | - - | 13 8 | Correspondence.Create=3, DisciplineWorkspace.View=5, PreProcurement.View=6, ProcurementPackage.Edit=6, ProcurementPackage.View=7, Relationship.View=3
        MaterialRequisitionQuotation MRQId | MaterialRequisition.View - - - | - - | 8 6 | ProcurementPackage.View=8
        MaterialStock MaterialStockId | MaterialItem.View - - - | - - | 13 0 |
        MaterialUOM MaterialUOMId | - InventoryMasterData.Create InventoryMasterData.Edit - | - - | 7 6 |
        MechanicalEquipment MechanicalEquipmentId | - - - - | - - | 14 0 |
        MrsImportBatch MrsImportBatchId | MrsImport.View - - - | - - | 6 0 |
        MrsImportRow MrsImportRowId | MrsImport.View - - - | - - | 17 0 |
        PMTemplate PMTemplateId | MaintenanceMasterData.View MaintenanceMasterData.Create MaintenanceMasterData.Edit - | - - | 19 1 | Equipment.View=7, RCMFMEA.View=4
        Permission PermissionId | - - - - | SystemAdmin - | 3 0 |
        ProcurementApproval ProcurementApprovalId | ProcurementPackage.View - - - | - - | 6 0 |
        ProcurementPackage ProcurementPackageId | ProcurementPackage.View - - - | - - | 9 0 |
        ProductionBatch ProductionBatchId | Production.View - - - | - - | 14 0 |
        ProductionEvent ProductionEventId | Production.View - - - | - - | 7 0 |
        ProductionInput ProductionInputId | Production.View - - - | - - | 10 0 |
        ProductionLoss ProductionLossId | Production.View - - - | - - | 8 0 |
        ProductionOrder ProductionOrderId | Production.View - - - | - - | 20 0 |
        ProductionOutput ProductionOutputId | Production.View - - - | - - | 11 0 |
        ProductionProduct ProductionProductId | Production.View Production.Create Production.Edit Production.Delete | - - | 9 6 |
        ProductionRecipe ProductionRecipeId | Production.View Production.Create - - | - - | 12 10 |
        ProductionRecipeItem ProductionRecipeItemId | Production.View Production.Edit - - | - - | 11 10 |
        ProductionRun ProductionRunId | Production.View - - - | - - | 15 0 |
        ProductionTarget ProductionTargetId | Production.View - - - | - - | 10 0 |
        ProductionWorkCenter ProductionWorkCenterId | Production.View Production.Create Production.Edit Production.Delete | - - | 8 5 |
        Project ProjectId | - - - - | - - | 13 12 |
        PurchaseOrder PoId | PurchaseOrder.View - - - | - - | 11 6 | IRN.Create=5, Relationship.View=2
        QCDiscipline QCDisciplineId | - - - - | - - | 4 0 |
        Qualification QualificationId | MaintenanceMasterData.View MaintenanceMasterData.Create MaintenanceMasterData.Edit - | - - | 6 5 | SystemAdmin+EngineeringManager=3
        RolePermission RolePermissionId | - - - - | SystemAdmin - | 3 0 |
        RolePermissionGrant RolePermissionGrantId | - - - - | SystemAdmin - | 3 0 |
        RotatingEquipment RotatingEquipmentId | - - - - | - - | 3 0 |
        SecurityEvent SecurityEventId | - - - - | SystemAdmin - | 10 0 |
        ShiftDefinition ShiftDefinitionId | Production.View - - - | - - | 4 0 |
        ShiftHandover ShiftHandoverId | ShiftHandover.View ShiftHandover.Create ShiftHandover.Prepare - | - - | 12 9 |
        ShiftHandoverItem ShiftHandoverItemId | ShiftHandover.View ShiftHandover.Prepare - - | - - | 7 5 |
        ShiftHandoverStatusHistory ShiftHandoverStatusHistoryId | ShiftHandover.View ShiftHandover.Create - - | - - | 7 5 |
        Skill SkillId | MaintenanceMasterData.View MaintenanceMasterData.Create MaintenanceMasterData.Edit - | - - | 6 5 | JobPlan.View=3, SystemAdmin+EngineeringManager=3, WorkOrder.View=3
        SoDPolicy SoDPolicyId | - - - - | SystemAdmin SystemAdmin | 6 5 |
        SparePart SparePartId | - - - - | - - | 13 12 |
        StandardReference StandardReferenceId | MaintenanceMasterData.View MaintenanceMasterData.Create MaintenanceMasterData.Edit - | - - | 16 9 | Equipment.View=3
        StaticEquipment StaticEquipmentId | - - - - | - - | 3 0 |
        StorageLocation StorageLocationId | - InventoryMasterData.Create InventoryMasterData.Edit - | - - | 7 6 |
        StorageProvider StorageProviderId | - - - - | SystemAdmin - | 18 0 |
        StorageRoute StorageRouteId | - - - - | SystemAdmin - | 9 0 |
        Team TeamId | Team.View Team.Create Team.Edit - | - - | 10 0 | WorkOrder.View=3
        Tender TenderId | Tender.View - - - | - - | 12 0 | ProcurementPackage.View=8
        TenderInvitedVendor TenderInvitedVendorId | Tender.View - - - | - - | 6 0 |
        Transmittal TransmittalId | Transmittal.View - - - | - - | 6 8 |
        TransmittalItem TransmittalItemId | Transmittal.View - - - | - - | 4 3 |
        Vendor VendorId | Vendors.View Vendors.Create Vendors.Edit - | - - | 18 11 | IRN.Create=3, MDB.View=3, MaterialItem.View=2, ProcurementPackage.Edit=3, PurchaseOrder.Create=3, SystemAdmin+EngineeringManager=3, Tender.Edit=3, Tender.View=2, VDR.View=2
        Warehouse WarehouseId | - InventoryMasterData.Create InventoryMasterData.Edit - | - - | 6 5 |
        WorkOrder WorkOrderId | WorkOrder.View - - - | - - | 34 0 | Crew.View=5, Relationship.View=2
        WorkOrderLabor WorkOrderLaborId | WorkOrder.View - - - | - - | 10 0 |
        WorkRequest WorkRequestId | - - - - | SystemAdmin - | 3 0 | WorkOrder.View=3
        """;

    /// <summary>The names of all fields, readable, writable and per grant (see <see cref="Fields"/>), as the C# list had them. A wanted change of the access changes the lines above and this value together.</summary>
    private const string FieldsBefore = "67f199182694e971055c243d094e5d657cb64ab82e3aba20739301db721dcba3";

    private static IEnumerable<EntityRegistration> Entities(EntityCatalog catalog) => catalog.Names.Order(StringComparer.Ordinal).Select(n => catalog.Get(n)!);

    private static string Holder(EntityReadGrant g) => g.Permission ?? string.Join("+", g.Roles!);

    private static string Line(EntityRegistration e)
    {
        var grants = string.Join(", ", (e.ReadGrants ?? []).Select(g => $"{Holder(g)}={g.Fields.Count}").Order(StringComparer.Ordinal));
        var permissions = string.Join(" ", new[] { e.ReadPermission, e.CreatePermission, e.EditPermission, e.DeletePermission }.Select(p => p ?? "-"));
        return $"{e.Name} {e.KeyProperty} | {permissions} | {string.Join("+", e.ReadRoles ?? ["-"])} {string.Join("+", e.WriteRoles ?? ["-"])} | {e.Readable.Count} {e.Writable.Count} | {grants}".TrimEnd();
    }

    private static string Fields(EntityRegistration e)
    {
        static string Sorted(IEnumerable<string> names) => string.Join(",", names.Order(StringComparer.Ordinal));
        return $"{e.Name}:{Sorted(e.Readable)}/{Sorted(e.Writable)}/{string.Join(";", (e.ReadGrants ?? []).Select(g => $"{Holder(g)}={Sorted(g.Fields)}").Order(StringComparer.Ordinal))}";
    }

    [Fact]
    public void The_shipped_entities_give_the_access_of_the_old_list()
    {
        var catalog = EntityCatalog.Default();
        Assert.Equal(Before.ReplaceLineEndings("\n").Split('\n'), Entities(catalog).Select(Line));
        var fields = string.Join("\n", Entities(catalog).Select(Fields));
        Assert.Equal(FieldsBefore, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(fields))));
        Assert.Equal(["Letter"], Entities(catalog).Where(e => e.RowScope is not null).Select(e => e.Name));
        Assert.Equal(["ApplicationRole"], Entities(catalog).Where(e => e.BeforeCreate is not null).Select(e => e.Name));
    }

    [Fact]
    public void The_rows_of_a_letter_keep_their_rules()
    {
        var scope = EntityCatalog.Default().Get("Letter")!.RowScope!;
        Assert.Equal(["Correspondence.Approve"], scope.Bypass);
        Assert.Equal(new EntityOwnerRule("RegisteredById"), scope.Rules[0]);
        Assert.Equal(new EntityMemberRule("LetterId", typeof(PEMS.Domain.Entities.LetterApprovalStep), "LetterId", "ApproverUserId", EntityUserKey.UserId), scope.Rules[1]);
        var all = Assert.IsType<EntityAllRule>(scope.Rules[2]);
        Assert.Equal(["Draft", "PendingApproval", "ReturnedForRevision", "Approved", "Rejected"], Assert.IsType<EntityWhereRule>(all.Rules[0]).Where["Status"]!["notIn"]!.AsArray().Select(s => (string)s!));
        var any = Assert.IsType<EntityAnyRule>(all.Rules[1]);
        Assert.Equal(["Public", "Internal"], Assert.IsType<EntityWhereRule>(any.Rules[0]).Where["ConfidentialityLevel"]!["in"]!.AsArray().Select(s => (string)s!));
        Assert.Equal(new EntityMemberRule("LetterId", typeof(PEMS.Domain.Entities.LetterReferral), "LetterId", "ReferredToEmployeeId"), any.Rules[1]);
        Assert.Equal(new EntityMemberRule("LetterId", typeof(PEMS.Domain.Entities.LetterRecipient), "LetterId", "EmployeeId"), any.Rules[2]);
    }

    [Theory]
    [InlineData("""{ "Nothing": { "key": "Id" } }""", "/entities/Nothing")]
    [InlineData("""{ "Warehouse": { "key": "WarehouseId", "fields": { "Bogus": "read" } } }""", "/entities/Warehouse")]
    [InlineData("""{ "Warehouse": { "key": "WarehouseId", "fields": { "Code": "all" } } }""", "/entities/Warehouse")]
    [InlineData("""{ "Warehouse": { "key": "WarehouseId", "permission": { "read": "A.B" } } }""", "/entities/Warehouse")]
    [InlineData("""{ "Warehouse": { "key": "WarehouseId", "permissions": { "read": 1 } } }""", "/entities/Warehouse")]
    [InlineData("""{ "Warehouse": { "key": "WarehouseId", "roles": { "read": [] } } }""", "/entities/Warehouse")]
    [InlineData("""{ "Warehouse": { "key": "WarehouseId", "fields": { "Code": "read" }, "grants": [ { "fields": [ "Code" ] } ] } }""", "/entities/Warehouse")]
    [InlineData("""{ "Warehouse": { "key": "WarehouseId", "rows": { "any": [ { "owner": "Code" } ] } } }""", "/entities/Warehouse")]
    [InlineData("[]", "/entities")]
    public void A_wrong_entity_is_refused(string entities, string pointer)
        => Assert.Contains(new PermissionSetKind().Validate("{ \"module\": \"Desk\", \"entities\": " + entities + " }", new DefinitionLimits()), e => e.Pointer == pointer);

    [Fact]
    public void Every_shipped_set_with_entities_is_valid()
    {
        var sets = ShippedDefinitions.All("permission-set").Where(d => d.Payload["entities"] is JsonObject).ToList();
        Assert.Equal(15, sets.Count);
        Assert.All(sets, d => Assert.Empty(new PermissionSetKind().Validate(d.PayloadJson, new DefinitionLimits())));
    }
}
