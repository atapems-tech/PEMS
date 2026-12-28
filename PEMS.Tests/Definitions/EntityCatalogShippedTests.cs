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
        ApplicationRole Id | - - - - | SystemAdmin SystemAdmin | 8 3 |
        Asset AssetId | - - - - | - - | 10 9 |
        Certification CertificationId | MaintenanceMasterData.View MaintenanceMasterData.Create MaintenanceMasterData.Edit - | - - | 6 5 | SystemAdmin+EngineeringManager=3
        ConditionPriorityMapping ConditionPriorityMappingId | MaintenanceMasterData.View MaintenanceMasterData.Create MaintenanceMasterData.Edit - | - - | 6 5 |
        ContractApprovalAuthorityRule ContractApprovalAuthorityRuleId | - - - - | SystemAdmin SystemAdmin | 8 7 |
        ContractDocument DocumentId | Contracts.View Contracts.Edit - - | - - | 8 8 |
        Department DepartmentId | - - - - | SystemAdmin+EngineeringManager SystemAdmin+EngineeringManager | 6 5 | Correspondence.Create=3, Correspondence.View=3, EngineeringDocuments.View=3
        Discipline DisciplineId | DisciplineMaster.View DisciplineMaster.Create DisciplineMaster.Edit - | - - | 8 7 | Correspondence.Create=3, Correspondence.View=3, DisciplineWorkspace.View=3, EngineeringDocuments.View=3, MaintenanceMasterData.View=3, MaintenanceStrategy.View=3, MaterialItem.View=3, MaterialRequisition.Create=3, PreProcurement.View=4, ProcurementPackage.Create=3, ProcurementPackage.View=2, Relationship.View=2, SystemAdmin+EngineeringManager=3, Team.View=2, VDR.View=3, WorkOrder.View=3
        DisciplineTask DisciplineTaskId | DisciplineWorkspace.View DisciplineWorkspace.Create DisciplineWorkspace.Edit - | - - | 12 10 |
        DocumentRevision RevisionId | EngineeringDocuments.View - - - | - - | 6 11 | EngineeringDocuments.Edit=5
        DocumentWorkflow WorkflowId | EngineeringDocuments.View - - - | - - | 4 7 |
        Employee EmployeeId | - - - - | SystemAdmin+EngineeringManager SystemAdmin+EngineeringManager | 16 13 | Correspondence.Create=4, Crew.View=4, DisciplineMaster.View=2, DisciplineWorkspace.View=4, MaterialItem.View=3, MaterialRequisition.Create=4, PartCatalogue.Admin=5, Permit.View=3, Production.View=4, ShiftHandover.View=4, Team.View=4, WorkOrder.View=4
        EquipmentClass EquipmentClassId | MaintenanceMasterData.View MaintenanceMasterData.Create MaintenanceMasterData.Edit - | - - | 10 7 | CriticalityAssessment.View=3, JobPlan.View=4, MaintenanceStrategy.View=4
        EvaluationLimit EvaluationLimitId | MaintenanceMasterData.View MaintenanceMasterData.Create MaintenanceMasterData.Edit - | - - | 9 8 |
        EvaluationProfile EvaluationProfileId | MaintenanceMasterData.View MaintenanceMasterData.Create MaintenanceMasterData.Edit - | - - | 13 11 |
        FailureMode FailureModeId | MaintenanceMasterData.View MaintenanceMasterData.Create MaintenanceMasterData.Edit - | - - | 12 8 | CMFinding.View=3, RCMFMEA.View=4
        Finding FindingId | CMFinding.View CMFinding.Create CMFinding.Create - | - - | 14 8 | Equipment.View=4
        FunctionalFailure FunctionalFailureId | RCMFMEA.View RCMFMEA.Edit - - | - - | 7 4 |
        FunctionalRequirement FunctionalRequirementId | RCMFMEA.View RCMFMEA.Edit - - | - - | 8 5 |
        JobPlanRequiredMaterial JobPlanRequiredMaterialId | JobPlan.View JobPlan.Edit JobPlan.Edit JobPlan.Edit | - - | 6 3 |
        JobPlanRequiredSkill JobPlanRequiredSkillId | JobPlan.View JobPlan.Edit JobPlan.Edit JobPlan.Edit | - - | 6 4 |
        MaintenanceActivity MaintenanceActivityId | MaintenanceMasterData.View MaintenanceMasterData.Create MaintenanceMasterData.Edit - | - - | 11 9 |
        MaintenanceGroup MaintenanceGroupId | MaintenanceMasterData.View MaintenanceMasterData.Create MaintenanceMasterData.Edit - | - - | 9 7 | Team.View=4
        MaintenanceStrategyType MaintenanceStrategyTypeId | MaintenanceMasterData.View MaintenanceMasterData.Create MaintenanceMasterData.Edit - | - - | 9 7 | RCMFMEA.View=3
        MaintenanceTask MaintenanceTaskId | JobPlan.View JobPlan.Edit JobPlan.Edit JobPlan.Edit | - - | 7 6 |
        MaintenanceType MaintenanceTypeId | MaintenanceMasterData.View MaintenanceMasterData.Create MaintenanceMasterData.Edit - | - - | 9 7 |
        MaterialCategory MaterialCategoryId | - InventoryMasterData.Create InventoryMasterData.Edit - | - - | 7 6 |
        MaterialRequisition MRId | MaterialRequisition.View - - - | - - | 13 8 | Correspondence.Create=3, DisciplineWorkspace.View=5, PreProcurement.View=6, ProcurementPackage.Edit=6, ProcurementPackage.View=7, Relationship.View=3
        MaterialRequisitionQuotation MRQId | MaterialRequisition.View - - - | - - | 8 6 | ProcurementPackage.View=8
        MaterialUOM MaterialUOMId | - InventoryMasterData.Create InventoryMasterData.Edit - | - - | 7 6 |
        PMTemplate PMTemplateId | MaintenanceMasterData.View MaintenanceMasterData.Create MaintenanceMasterData.Edit - | - - | 19 1 | Equipment.View=7, RCMFMEA.View=4
        ProductionProduct ProductionProductId | Production.View Production.Create Production.Edit Production.Delete | - - | 9 6 |
        ProductionRecipe ProductionRecipeId | Production.View Production.Create - - | - - | 12 10 |
        ProductionRecipeItem ProductionRecipeItemId | Production.View Production.Edit - - | - - | 11 10 |
        ProductionWorkCenter ProductionWorkCenterId | Production.View Production.Create Production.Edit Production.Delete | - - | 8 5 |
        Project ProjectId | - - - - | - - | 13 12 |
        PurchaseOrder PoId | PurchaseOrder.View - - - | - - | 11 6 | IRN.Create=5, Relationship.View=2
        Qualification QualificationId | MaintenanceMasterData.View MaintenanceMasterData.Create MaintenanceMasterData.Edit - | - - | 6 5 | SystemAdmin+EngineeringManager=3
        ShiftHandover ShiftHandoverId | ShiftHandover.View ShiftHandover.Create ShiftHandover.Prepare - | - - | 12 9 |
        ShiftHandoverItem ShiftHandoverItemId | ShiftHandover.View ShiftHandover.Prepare - - | - - | 7 5 |
        ShiftHandoverStatusHistory ShiftHandoverStatusHistoryId | ShiftHandover.View ShiftHandover.Create - - | - - | 7 5 |
        Skill SkillId | MaintenanceMasterData.View MaintenanceMasterData.Create MaintenanceMasterData.Edit - | - - | 6 5 | JobPlan.View=3, SystemAdmin+EngineeringManager=3, WorkOrder.View=3
        SparePart SparePartId | - - - - | - - | 13 12 |
        StandardReference StandardReferenceId | MaintenanceMasterData.View MaintenanceMasterData.Create MaintenanceMasterData.Edit - | - - | 16 9 | Equipment.View=3
        StorageLocation StorageLocationId | - InventoryMasterData.Create InventoryMasterData.Edit - | - - | 7 6 |
        Transmittal TransmittalId | Transmittal.View - - - | - - | 6 8 |
        TransmittalItem TransmittalItemId | Transmittal.View - - - | - - | 4 3 |
        Vendor VendorId | Vendors.View Vendors.Create Vendors.Edit - | - - | 18 11 | IRN.Create=3, MDB.View=3, MaterialItem.View=2, ProcurementPackage.Edit=3, PurchaseOrder.Create=3, SystemAdmin+EngineeringManager=3, Tender.Edit=3, Tender.View=2, VDR.View=2
        Warehouse WarehouseId | - InventoryMasterData.Create InventoryMasterData.Edit - | - - | 6 5 |
        """;

    /// <summary>The names of all fields, readable, writable and per grant (see <see cref="Fields"/>), as the C# list had them. A wanted change of the access changes the lines above and this value together.</summary>
    private const string FieldsBefore = "7c458a897c6c21277d09e2969012759740b3645ad5edbf4fb531bfa947c43f6f";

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
        Assert.Equal(["ApplicationRole"], Entities(catalog).Where(e => e.BeforeCreate is not null).Select(e => e.Name));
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
        => Assert.Contains(new PermissionSetPart().Validate("{ \"module\": \"Desk\", \"entities\": " + entities + " }", new DefinitionLimits()), e => e.Pointer == pointer);

    [Fact]
    public void Every_shipped_set_with_entities_is_valid()
    {
        var sets = ShippedDefinitions.All("permission-set").Where(d => d.Payload["entities"] is JsonObject).ToList();
        Assert.Equal(12, sets.Count);
        Assert.All(sets, d => Assert.Empty(new PermissionSetPart().Validate(d.PayloadJson, new DefinitionLimits())));
    }
}
