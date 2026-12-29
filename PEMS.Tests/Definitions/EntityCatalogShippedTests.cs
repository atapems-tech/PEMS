using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Identity;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>The tables a feed or an import may name, with who may write which of their fields (SCRUM-1348, SCRUM-1498).</summary>
public sealed class EntityCatalogShippedTests
{
    /// <summary>One line per table: name | create and edit permission | roles | fields. Written down from the rights before SCRUM-1498; a wanted change of the access
    /// changes its line.</summary>
    private const string Rights = """
        Asset | - - | - | AssetNumber, CommissioningDate, Description, EquipmentId, FunctionalLocation, FunctionalLocationId, IsActive, MaintenanceClass, Status
        Certification | MaintenanceMasterData.Create MaintenanceMasterData.Edit | - | CreatedDate, Description, DisciplineId, IsActive, Name
        ConditionPriorityMapping | MaintenanceMasterData.Create MaintenanceMasterData.Edit | - | Condition, CreatedDate, IsActive, IsSystemDefault, Priority
        ContractApprovalAuthorityRule | - - | SystemAdmin | CriticalityClass, Description, IsActive, MaxValue, MinValue, Priority, RequiredApproverRole
        ContractDocument | Contracts.Edit - | - | ClauseReference, ContractId, DocumentKind, DocumentNo, DocumentType, ProjectId, Status, Title
        Department | - - | SystemAdmin+EngineeringManager | Code, CreatedDate, Description, IsActive, Name
        Discipline | DisciplineMaster.Create DisciplineMaster.Edit | - | Code, CreatedDate, Description, ImportAliases, IsActive, Name, TransmittalCode
        DisciplineTask | DisciplineWorkspace.Create DisciplineWorkspace.Edit | - | CompletedDate, CreatedDate, Description, DisciplineId, DueDate, ProjectId, ResponsibleEmployeeId, Status, Title, Type
        DocumentRevision | - - | - | Comment, CreatedDate, DocumentId, IsActive, IssuePurpose, IssuedDate, PreviousRevisionNo, RevisionDate, RevisionNo, Status, SupersededRevisionId
        DocumentWorkflow | - - | - | ActionDate, ActionType, Comment, DocumentId, FromStatus, IsActive, ToStatus
        Employee | - - | SystemAdmin+EngineeringManager | DepartmentId, DisciplineId, Email, FirstName, HireDate, HomeAddress, LastName, Location, PersonnelCode, PersonnelType, Phone, Shift, VendorId
        EquipmentClass | MaintenanceMasterData.Create MaintenanceMasterData.Edit | - | Code, CreatedDate, Description, IsActive, IsSystemDefault, Name, NameFa
        EvaluationLimit | MaintenanceMasterData.Create MaintenanceMasterData.Edit | - | CreatedDate, EvaluationProfileId, HighInclusive, HighValue, IsActive, LowInclusive, LowValue, Status
        EvaluationProfile | MaintenanceMasterData.Create MaintenanceMasterData.Edit | - | Code, CreatedDate, EffectiveFrom, EquipmentClassId, IsActive, Name, NameFa, OperatingCondition, StandardReferenceId, VariableType, Version
        FailureMode | MaintenanceMasterData.Create MaintenanceMasterData.Edit | - | Code, CreatedDate, Description, EquipmentClassId, IsActive, IsSystemDefault, Name, NameFa
        Finding | CMFinding.Create CMFinding.Create | - | ConditionReadingId, Description, FailureCauseId, FailureModeId, InspectionRecordId, RecommendedAction, Status, WorkRequestId
        FunctionalFailure | RCMFMEA.Edit - | - | Code, FailureDefinition, FunctionalRequirementId, Title
        FunctionalRequirement | RCMFMEA.Edit - | - | Code, Description, EquipmentClassId, RequiredFunction, Title
        JobPlanRequiredMaterial | JobPlan.Edit JobPlan.Edit | - | JobPlanId, MaterialItemId, RequiredQuantity
        JobPlanRequiredSkill | JobPlan.Edit JobPlan.Edit | - | JobPlanId, MinimumProficiencyLevel, PlannedHours, SkillId
        MaintenanceActivity | MaintenanceMasterData.Create MaintenanceMasterData.Edit | - | Code, CreatedDate, Description, IsActive, IsSystemDefault, MaintenanceGroupId, MaintenanceTypeId, Name, NameFa
        MaintenanceGroup | MaintenanceMasterData.Create MaintenanceMasterData.Edit | - | Code, CreatedDate, Description, DisciplineId, IsActive, Name, ParentMaintenanceGroupId
        MaintenanceStrategyType | MaintenanceMasterData.Create MaintenanceMasterData.Edit | - | Code, CreatedDate, Description, IsActive, IsSystemDefault, Name, NameFa
        MaintenanceTask | JobPlan.Edit JobPlan.Edit | - | Description, EstimatedDurationMinutes, IsActive, JobPlanId, TaskNumber, Title
        MaintenanceType | MaintenanceMasterData.Create MaintenanceMasterData.Edit | - | Code, CreatedDate, Description, IsActive, IsSystemDefault, Name, NameFa
        MaterialCategory | InventoryMasterData.Create InventoryMasterData.Edit | - | Code, CreatedDate, Description, IsActive, Name, ParentCategoryId
        MaterialRequisition | - - | - | CreatedDate, Description, DisciplineId, IsActive, MRNumber, ProcurementPackageId, ProjectId, Status
        MaterialRequisitionQuotation | - - | - | CreatedDate, IsActive, MRId, MRQNumber, QuotationStatus, VendorName
        MaterialUOM | InventoryMasterData.Create InventoryMasterData.Edit | - | Code, ConversionFactor, CreatedDate, Description, IsActive, Name
        PMTemplate | MaintenanceMasterData.Create MaintenanceMasterData.Edit | - | IsActive
        ProductionProduct | Production.Create Production.Edit | - | Category, Code, DefaultUnit, Grade, Name, Notes
        ProductionRecipe | Production.Create - | - | BaseOutputQuantity, BaseOutputUnit, Code, ManufacturingMode, Name, Notes, ProductCode, ProductName, ProductionProductId, VersionNumber
        ProductionRecipeItem | Production.Edit - | - | IsCritical, ItemType, MaterialCode, MaterialName, Notes, ProductionRecipeId, ScrapAllowancePercent, SequenceNo, StandardQuantityPerBase, Unit
        ProductionWorkCenter | Production.Create Production.Edit | - | Code, Description, EquipmentId, FunctionalLocationId, Name
        Project | - - | - | ClientName, CreatedDate, EndDate, IsActive, JobNumber, Location, PlantCode, ProjectCode, ProjectName, StartDate, Status, UnitCode
        PurchaseOrder | - - | - | CreatedDate, IsActive, PoNumber, ProjectId, Status, VendorId
        Qualification | MaintenanceMasterData.Create MaintenanceMasterData.Edit | - | CreatedDate, Description, DisciplineId, IsActive, Name
        ShiftHandover | ShiftHandover.Create ShiftHandover.Prepare | - | AcknowledgedDate, CompletedDate, HandoverDate, IncomingEmployeeId, Notes, OutgoingEmployeeId, PreparedDate, ShiftLabel, Status
        ShiftHandoverItem | ShiftHandover.Prepare - | - | Description, ItemType, ReferenceId, ReferenceType, ShiftHandoverId
        ShiftHandoverStatusHistory | ShiftHandover.Create - | - | ChangedById, FromStatus, Reason, ShiftHandoverId, ToStatus
        Skill | MaintenanceMasterData.Create MaintenanceMasterData.Edit | - | CreatedDate, Description, DisciplineId, IsActive, Name
        SparePart | - - | - | CreatedDate, Description, IsActive, Manufacturer, MinStockLevel, Model, PartName, PartNumber, QuantityOnHand, ReorderPoint, StorageLocation, Unit
        StandardReference | MaintenanceMasterData.Create MaintenanceMasterData.Edit | - | Category, Code, CreatedDate, Description, IsActive, IsSystemDefault, Organization, StandardNumber, Title
        StorageLocation | InventoryMasterData.Create InventoryMasterData.Edit | - | Code, CreatedDate, IsActive, Name, ParentLocationId, WarehouseId
        Transmittal | - - | - | From, IsActive, ProjectId, Purpose, Status, To, TransmittalDate, TransmittalNo
        TransmittalItem | - - | - | DocumentId, RevisionNo, TransmittalId
        Vendor | Vendors.Create Vendors.Edit | - | ContactEmail, ContactName, ContactPhone, Country, CreatedDate, IsActive, Name, RiskAssessedDate, RiskLevel, RiskScore, VendorCode
        Warehouse | InventoryMasterData.Create InventoryMasterData.Edit | - | Code, CreatedDate, Description, IsActive, Name
        """;

    private static IEnumerable<EntityRegistration> Written(EntityCatalog catalog) => catalog.Names.Select(n => catalog.Get(n)!).Where(e => e.IsWritten)
        .OrderBy(e => e.Name, StringComparer.Ordinal);

    private static string Line(EntityRegistration e)
        => $"{e.Name} | {e.CreatePermission ?? "-"} {e.EditPermission ?? "-"} | {(e.WriteRoles is null ? "-" : string.Join("+", e.WriteRoles))} | "
            + string.Join(", ", e.Writable.Order(StringComparer.Ordinal));

    [Fact]
    public void The_shipped_sets_give_the_write_rights_of_before()
        => Assert.Equal(Rights.ReplaceLineEndings("\n").Split('\n'), Written(EntityCatalog.Default()).Select(Line));

    [Fact]
    public async Task The_published_rights_hold_from_the_start_and_from_a_publish_on()
    {
        var catalog = EntityCatalog.Default();
        Assert.Empty(await catalog.ReadAsync(new Sets(ShippedDefinitions.All("permission-set").Select(d => d.PayloadJson))));
        Assert.Equal(Written(EntityCatalog.Default()).Select(Line), Written(catalog).Select(Line));

        const string changed = """{ "module": "Desk", "entities": { "Warehouse": { "create": "Desk.Add", "roles": [ "Keeper" ], "fields": [ "Code" ] } } }""";
        Assert.Empty(await catalog.ReadAsync(new Sets(changed)));
        Assert.Equal(["Warehouse | Desk.Add - | Keeper | Code"], Written(catalog).Select(Line));   // a table no set names any more is written by nobody

        Assert.NotEmpty(await catalog.ReadAsync(new Sets(changed.Replace("\"Code\"", "\"Ghost\"", StringComparison.Ordinal))));   // told, and gives no right
        Assert.Empty(Written(catalog));
    }

    private sealed class Sets(params IEnumerable<string> payloads) : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult<PublishedDefinition?>(null);
        public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<PublishedDefinition>>(payloads.Select(p => new PublishedDefinition(kind, "desk", appKey, 1, p, "")).ToList());
    }

    [Theory]   // looked up by the imports of the condition readings, the strategies, the maintenance history and the equipment list
    [InlineData("Equipment", "EquipmentId", "TagNumber")]
    [InlineData("ConditionMonitoringPoint", "ConditionMonitoringPointId", "Tag")]
    [InlineData("WorkOrder", "WorkOrderId", "WorkOrderNumber")]
    [InlineData("MaterialRequisition", "MRId", "MRNumber")]
    public void Any_table_can_be_looked_up_by_its_class(string name, string key, string field)
    {
        var table = EntityCatalog.Default().Get(name)!;
        Assert.Equal(key, table.KeyProperty);
        Assert.Contains(field, table.Readable);
    }

    [Fact]
    public void Every_list_a_shipped_import_names_is_a_model_with_the_fields_it_names()
    {
        static RecordModel Model(string key) => ModelRecords.Parse(key.Split('.')[0], key.Split('.')[1], ShippedDefinitions.Payload("model", key));
        static IEnumerable<string> Names(JsonNode? spec, string part) => (spec?[part] as JsonObject ?? []).Select(p => p.Key);
        var lists = 0;
        foreach (var stage in ShippedDefinitions.All("action").Select(a => (JsonObject)a.Envelope["payload"]!).Where(a => (string?)a["handler"] == StagedImportStageAction.HandlerKey))
        {
            var profile = (JsonObject)stage["parameters"]!;
            var parts = (profile["groups"] as JsonObject ?? []).Where(g => g.Value!["lookups"] is not null)
                .Select(g => (Of: (string)g.Value!["model"]!, Part: (JsonObject)g.Value!)).Append(((string)profile["model"]!, profile));
            foreach (var (of, part) in parts)
                foreach (var (name, spec) in part["lookups"] as JsonObject ?? [])
                {
                    var list = Model(Model(of).Field(name)?.Target ?? (string)spec!["model"]!);
                    var fields = new[] { "code", "name", "aliases", "parent" }.Select(p => (string?)spec![p]).OfType<string>()
                        .Concat(Names(spec, "scope")).Concat(Names(spec!["create"], "values"));
                    Assert.All(fields, field => Assert.True(RecordFields.Of(list, field) is not null, $"{of} {name}: {list.Key} has no {field}"));
                    lists++;
                }
        }
        Assert.True(lists > 15);
    }

    [Fact]
    public void A_secret_is_neither_read_nor_written_and_a_link_table_without_a_key_is_unknown()
    {
        Assert.DoesNotContain("PasswordHash", EntityRegistration.Of(typeof(ApplicationUser))!.Readable);
        Assert.Null(EntityCatalog.Default().Get("IdentityUserRole"));
    }

    [Theory]
    [InlineData("""{ "Nothing": { "fields": [ "Code" ] } }""", "/entities/Nothing")]
    [InlineData("""{ "Warehouse": { "fields": [ "Bogus" ] } }""", "/entities/Warehouse/fields")]
    [InlineData("""{ "Warehouse": { "create": "A.B" } }""", "/entities/Warehouse/fields")]
    [InlineData("""{ "Warehouse": { "permissions": { "create": "A.B" }, "fields": [ "Code" ] } }""", "/entities/Warehouse/permissions")]
    [InlineData("""{ "Warehouse": { "create": 1, "fields": [ "Code" ] } }""", "/entities/Warehouse/create")]
    [InlineData("""{ "Warehouse": { "roles": [], "fields": [ "Code" ] } }""", "/entities/Warehouse/roles")]
    [InlineData("[]", "/entities")]
    public void A_wrong_right_is_refused(string entities, string pointer)
        => Assert.Contains(new PermissionSetPart().Validate("{ \"module\": \"Desk\", \"entities\": " + entities + " }", new DefinitionLimits()), e => e.Pointer == pointer);

    [Fact]
    public void Every_shipped_set_with_entities_is_valid()
    {
        var sets = ShippedDefinitions.All("permission-set").Where(d => d.Payload["entities"] is JsonObject).ToList();
        Assert.Equal(11, sets.Count);
        Assert.All(sets, d => Assert.Empty(new PermissionSetPart().Validate(d.PayloadJson, new DefinitionLimits())));
    }
}
