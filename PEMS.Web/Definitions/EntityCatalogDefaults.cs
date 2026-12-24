using Microsoft.AspNetCore.Identity;
using PEMS.Domain.Entities;
using PEMS.Persistence.Identity;

namespace PEMS.Web.Definitions;

/// <summary>
/// The entities definitions may use (the waves of the migration): one registration per entity with the permission and the roles that guard it today (the same as its controller), and the property names a
/// grid or an option list may read and a create or edit may write. Registering an entity is all the code a master-data page, form and action need; the rest is definition files
/// (<c>tools/definitions/make_entity_pages.py</c>). Entities with business rules express them as <c>deny</c> and <c>unique</c> rules in the action definition, never as a handler.
/// </summary>
internal static class EntityCatalogDefaults
{
    private static readonly string[] AdminRoles = [SystemRoles.SystemAdmin];
    private static readonly string[] OrganizationRoles = [SystemRoles.SystemAdmin, SystemRoles.EngineeringManager];

    public static EntityCatalog Build() => new EntityCatalog()
        // Administration (W1)
        .Add<Department>("DepartmentId", e => e.Roles(OrganizationRoles, OrganizationRoles)
            .Readable("Code", "Name", "Description", "IsActive", "CreatedDate").Writable("Code", "Name", "Description", "IsActive", "CreatedDate")
            // SCRUM-1135: the department choices of the engineering document issue form (B11; B5 agrees)
            .ReadFields("EngineeringDocuments.View", "Name", "IsActive")
            // SCRUM-1081, SCRUM-1077 (B4 COR; B5 agrees): the department choices of the letter compose form (the LetterCompose.Departments operation checked Correspondence.Create)
            // and of the letter refer and add-recipient forms (LetterDetail.Departments checked Correspondence.View)
            .ReadFields("Correspondence.Create", "Name", "IsActive").ReadFields("Correspondence.View", "Name", "IsActive"))
        .Add<ApplicationRole>("Id", e => e.Roles(AdminRoles, AdminRoles)
            .Readable("Name", "DisplayName", "Description", "Domain", "Category", "IsSystemRole", "SortOrder").Writable("Name", "DisplayName", "Description")
            .BeforeCreate(r => { r.NormalizedName = r.Name?.ToUpperInvariant(); r.ConcurrencyStamp = Guid.NewGuid().ToString(); }))
        .Add<SecurityEvent>("SecurityEventId", e => e.Roles(AdminRoles, null)
            .Readable("EventType", "Method", "Result", "FailureReason", "ActorUserName", "TargetUserName", "IpAddress", "OccurredAtUtc", "ForwardedToSiemAt"))   // R6 (D-946): the baseline Forwarded column
        .Add<AuditLog>("AuditLogId", e => e.Roles(AdminRoles, null)
            .Readable("EntityName", "EntityKeyValue", "Action", "ChangedFieldsSummary", "UserId", "UserName", "Timestamp", "IsAIAssisted"))
        .Add<AuthorizationAuditLog>("AuthorizationAuditLogId", e => e.Roles(AdminRoles, null)
            .Readable("UserId", "ResourceName", "ActionName", "ResourceId", "ScopeType", "ScopeValue", "Decision", "Reason", "Timestamp", "IpAddress"))
        .Add<DefinitionGrant>("DefinitionGrantId", e => e.Roles(AdminRoles, AdminRoles)   // SCRUM-591: an administrator opens or closes a definition for a role without a deploy
            .Readable("Kind", "DefinitionKey", "RoleName", "Effect", "Reason", "CreatedBy", "CreatedDate").Writable("Kind", "DefinitionKey", "RoleName", "Effect", "Reason"))
        .Add<DefinitionGrantSummary>("GrantKey", e => e.Roles(AdminRoles, null)   // SCRUM-806: a database view as a read-only entity
            .Readable("Kind", "DefinitionKey", "AllowCount", "DenyCount", "RoleCount"))
        .Add<Project>("ProjectId", e => e   // SCRUM-740: the Projects controller had no permission of its own; the menu rule and the signed-in user decide, as before
            .Readable("ProjectCode", "ProjectName", "ClientName", "Location", "StartDate", "EndDate", "Status", "IsActive", "CreatedDate", "PlantCode", "UnitCode", "JobNumber")
            .Writable("ProjectCode", "ProjectName", "ClientName", "Location", "StartDate", "EndDate", "Status", "IsActive", "CreatedDate", "PlantCode", "UnitCode", "JobNumber"))   // SCRUM-1018: the numbering codes the projects-edit form maps (SCRUM-944)
        .Add<Discipline>("DisciplineId", e => e.Read("DisciplineMaster.View").Create("DisciplineMaster.Create").Edit("DisciplineMaster.Edit")   // SCRUM-682: reads and writes go through the DisciplineMaster operations; the catalog loads the row into the edit form
            .Readable("Code", "Name", "Description", "ImportAliases", "TransmittalCode", "IsActive", "CreatedDate").Writable("Code", "Name", "Description", "ImportAliases", "TransmittalCode", "IsActive", "CreatedDate")
            .ReadFields("PreProcurement.View", "Code", "Name", "IsActive").ReadFields("ProcurementPackage.Create", "Name", "IsActive").ReadFields("ProcurementPackage.View", "Name")
            // SCRUM-1135: the discipline choices of the engineering documents list and forms (B11; B5 agrees)
            .ReadFields("EngineeringDocuments.View", "Name", "IsActive")
            // SCRUM-1134: the discipline choices of the vendor-document submit-review form (B11; B5 agrees)
            .ReadFields("VDR.View", "Name", "IsActive")
            // SCRUM-1130: the discipline choices of the DCC register-incoming form (B11; B5 agrees)
            .ReadFields("Correspondence.Create", "Name", "IsActive")
            // SCRUM-1079 (B4 COR; B5 agrees): the discipline filter of the letters list (the LetterPage.Disciplines operation checked Correspondence.View)
            .ReadFields("Correspondence.View", "Name", "IsActive")
            // SCRUM-1061 (B9): the discipline choices of the material item forms, read with MaterialItem.View
            .ReadFields("MaterialItem.View", "Name", "IsActive")
            // SCRUM-1063 (B9): the discipline choices of the material requisition forms, read with MaterialRequisition.Create
            .ReadFields("MaterialRequisition.Create", "Name", "IsActive")
            // B5 PPL (SCRUM-1105): the discipline choices of the discipline page and task form (read with the discipline view right)
            .ReadFields("DisciplineWorkspace.View", "Name", "IsActive")
            // SCRUM-1091 (B8, B5 agrees): the discipline choices of the strategy forms and the bulk assignment filter, read with MaintenanceStrategy.View as StrategyForm.Disciplines checked
            .ReadFields("MaintenanceStrategy.View", "Name", "IsActive")
            // SCRUM-1250: the discipline name and choices of the maintenance master data lists and forms, read with the right the old page operations checked
            .ReadFields("MaintenanceMasterData.View", "Name", "IsActive")
            // SCRUM-1181: the discipline of a maintenance group (B5 team-groups); the employee form choices of B5 (roles)
            // SCRUM-1129 (B7; B5 agrees): the discipline choices of the work order forms (WorkOrderDetail.DisciplineOptions checked WorkOrder.View)
            .ReadFields("WorkOrder.View", "Name", "IsActive")
            .ReadFields("Team.View", "Name").ReadFieldsForRoles(OrganizationRoles, "Name", "IsActive")   // B5 (SCRUM-1093): activate / deactivate through entity.toggle and the creation date of entity.create; SCRUM-1171: the discipline choices and labels of pre-procurement and the procurement packages (B10)
            .ReadFields("Relationship.View", "Name").ReadFields("Reliability.View", "Name"))
        // B5 PPL (SCRUM-1105): the tasks, activities and deliverables of a discipline, read with the view right and written with the create / edit rights,
        // the rights the task list, add-task and set-status operations checked
        .Add<DisciplineTask>("DisciplineTaskId", e => e.Read("DisciplineWorkspace.View").Create("DisciplineWorkspace.Create").Edit("DisciplineWorkspace.Edit")
            .Readable("DisciplineId", "ProjectId", "Title", "Description", "Type", "ResponsibleEmployeeId", "DueDate", "Status", "CompletedDate", "IsActive", "CreatedDate")
            .Writable("DisciplineId", "ProjectId", "Title", "Description", "Type", "ResponsibleEmployeeId", "DueDate", "Status", "CompletedDate", "CreatedDate"))
        .Add<SoDPolicy>("SoDPolicyId", e => e.Roles(AdminRoles, AdminRoles)
            .Readable("PermissionAId", "PermissionBId", "Description", "IsActive", "CreatedDate").Writable("PermissionAId", "PermissionBId", "Description", "IsActive", "CreatedDate"))
        .Add<ContractApprovalAuthorityRule>("ContractApprovalAuthorityRuleId", e => e.Roles(AdminRoles, AdminRoles)
            .Readable("MinValue", "MaxValue", "CriticalityClass", "RequiredApproverRole", "Description", "Priority", "IsActive")
            .Writable("MinValue", "MaxValue", "CriticalityClass", "RequiredApproverRole", "Description", "Priority", "IsActive"))
        .Add<RoutingRule>("RoutingRuleId", e => e.Roles(AdminRoles, null).Readable("DocumentCategory", "TargetModule", "AllowAutoRouting", "Description", "IsActive"))
        .Add<AIConfidenceSettings>("AIConfidenceSettingsId", e => e.Roles(AdminRoles, null).Readable("HighThreshold", "MediumThreshold", "ModifiedDate"))
        .Add<StorageRoute>("StorageRouteId", e => e.Roles(AdminRoles, null).Readable("Module", "DocumentType", "StorageProviderId", "RelativeRootPath", "IsEnabled", "IsDefault", "Priority", "IsActive"))   // R6: the baseline counted the active routes of a provider
        .Add<StorageProvider>("StorageProviderId", e => e.Roles(AdminRoles, null).Readable("Name", "Code", "ProviderType", "Host", "Port", "Username", "RootPath", "BaseUrl", "UseSsl", "UsePassiveMode", "AllowRead", "AllowWrite", "AllowDelete", "IsEnabled", "IsDefault", "LastHealthStatus", "LastHealthCheckAt"))
        // read-only registrations used for related counts and labels
        .Add<Equipment>("EquipmentId", e => e.Read("Equipment.View").Create("Equipment.Create")   // SCRUM-692: the create form writes the new equipment (the permission EquipmentController checked)
            .Readable("TagNumber", "Name", "IsActive", "Status",
                // SCRUM-1095 (Robust DEC B6): every scalar column, so the equipment, maintenance and reliability definitions read the register through the generic providers
                "EquipmentType", "EquipmentClassId", "ClassificationConfidence", "ClassificationSource", "ProjectId", "DisciplineId", "Manufacturer", "Model", "SerialNumber", "Description",
                "Area", "PIDNumber", "FunctionalLocationId", "ParentEquipmentId", "InstallationDate", "RelatedMRId", "MRNumberRaw", "PONumberRaw", "CreatedDate").Writable("RelatedMRId", "TagNumber", "Name", "EquipmentType", "ProjectId", "DisciplineId", "Manufacturer", "Model", "SerialNumber", "Description", "Status", "IsActive", "CreatedDate")
            .ReadFields("Relationship.View", "TagNumber", "Name", "Area", "IsActive", "ProjectId", "DisciplineId", "RelatedMRId", "MRNumberRaw", "PONumberRaw")   // SCRUM-1349: the link suggestions and the gap report
            .ReadFields("WorkOrder.View", "TagNumber", "Description")   // SCRUM-667: the choices of the AI tag approval form; SCRUM-1171: the equipment tag and description a work order shows (B3)
            .ReadFields("Production.View", "TagNumber", "Name", "IsActive")   // SCRUM-1071 (Robust DEC B2): the equipment choices and the work-center list of production, read with Production.View as the Production operations did
            // B5 PPL (SCRUM-1105, coordinator OK for B6): the equipment list of a discipline (read with the discipline view right)
            .ReadFields("DisciplineWorkspace.View", "DisciplineId", "ProjectId", "TagNumber", "Name", "IsActive")
            .ReadFields("MaintenancePlan.View", "TagNumber", "Name")   // SCRUM-1250 (ERP round 1): the equipment tag and name of the maintenance plan list, read with MaintenancePlan.View as MaintenancePlanPage.List did
            // SCRUM-1090: the equipment tag, its class and the number of active equipment in the criticality assessments and the published criticality, read with their own view rights
            .ReadFields("CriticalityAssessment.View", "TagNumber", "IsActive", "EquipmentClassId").ReadFields("EquipmentCriticality.View", "TagNumber", "IsActive")
            .ReadFields("TableExtraction.View", "TagNumber")   // SCRUM-1132 (Robust DEC B11): the matched equipment tag of a table extraction row (TablePage.BatchRows checked TableExtraction.View)
            .ReadFields("CMFinding.View", "TagNumber")   // SCRUM-1083 (B8, coordinator approval, B6 closed): the equipment tag of the findings list, read with CMFinding.View as Finding.List did
            // SCRUM-1089 (B8, coordinator approval, B6 closed): the "Tag - Name" equipment choices of the RCM decision apply form, the class's equipment, read with RCMFMEA.View as RcmFmeaPage.EquipmentOptions checked
            .ReadFields("RCMFMEA.View", "TagNumber", "Name", "IsActive", "EquipmentClassId")
            // SCRUM-1086 (B8, coordinator approval): the equipment tag of the inspection fleet list, read with Inspection.View as Inspection.Fleet did
            .ReadFields("Inspection.View", "TagNumber")
            .ReadFields("Reliability.View", "TagNumber", "Name", "IsActive", "EquipmentType", "EquipmentClassId", "ParentEquipmentId", "DisciplineId", "ClassificationConfidence", "ClassificationSource")
            .ReadFields("MaintenanceMasterData.View", "EquipmentClassId", "IsActive"))
        .Add<EngineeringDocument>("DocumentId", e => e.Read("EngineeringDocuments.View").Readable("ProjectId", "DisciplineId", "DocumentNo", "Title", "Status", "CommentStatus", "IsActive", "CreatedDate",
            "ModifiedDate", "ApprovedDate", "PlannedDate", "ActualDate", "EquipmentId")   // R6 (D-944-07): the Documents count of a project, read as the engineering documents list; B11 (SCRUM-1135): the fields the reports, executive and home figures of B3 read, with the Status/CommentStatus of the PendingApproval, Rejected and ReturnedWithComments rules
            .ReadFields("Relationship.View", "EquipmentId", "IsActive")   // SCRUM-1349: the link suggestions and the gap report
            // B5 PPL (SCRUM-1093, B11 OK): the Documents count of the disciplines grid, every document with a discipline as DisciplineMaster.List counted them for DisciplineMaster.View
            .ReadFields("DisciplineMaster.View", "DisciplineId")
            // B5 PPL (SCRUM-1105, B11 OK): the documents list of a discipline (read with the discipline view right)
            .ReadFields("DisciplineWorkspace.View", "DisciplineId", "ProjectId", "DocumentNo", "Title", "Status", "IsActive", "CreatedDate")
            // B11 DOC (SCRUM-1130): the approved documents waiting for issue on the DCC page (DocumentPage.DccPendingIssue checked DCC.View)
            .ReadFields("DCC.View", "DocumentNo", "Title", "Status", "IsActive", "ModifiedDate"))
        .Add<ApplicationUser>("Id", e => e.Roles(AdminRoles, null).Readable("UserName", "FullName", "EmployeeId"))   // SCRUM-1080: the name and the employee of a user a model points to (labelWith model)
        .Add<Permission>("PermissionId", e => e.Roles(AdminRoles, null).Readable("Name", "IsActive"))
        .Add<Employee>("EmployeeId", e => e.Roles(OrganizationRoles, OrganizationRoles)   // SCRUM-687: the edit form loads the row and entity.update writes the personal fields (the checks are the Employee.ValidateEdit operation)
            .Readable("PersonnelCode", "FirstName", "LastName", "Email", "Phone", "DepartmentId", "DisciplineId", "PersonnelType", "VendorId", "IsActive", "HireDate", "Location", "Shift", "HomeAddress", "Position")
            .Writable("PersonnelCode", "FirstName", "LastName", "Email", "Phone", "DepartmentId", "DisciplineId", "PersonnelType", "VendorId", "HireDate", "Location", "Shift", "HomeAddress")
            // SCRUM-1181: the "First Last" of work orders, crews, shift handovers (B7) and team members (B5)
            .ReadFields("WorkOrder.View", "FirstName", "LastName", "IsActive").ReadFields("Crew.View", "FirstName", "LastName", "IsActive")
            .ReadFields("ShiftHandover.View", "FirstName", "LastName", "IsActive").ReadFields("Team.View", "FirstName", "LastName", "IsActive")
            // B5 PPL (SCRUM-1105): the "First Last" of the discipline forms (read with the discipline view right)
            .ReadFields("DisciplineWorkspace.View", "FirstName", "LastName", "IsActive")
            .ReadFields("Production.View", "FirstName", "LastName", "IsActive")   // SCRUM-1078 (Robust DEC B2, B5 OK): the people choices of the production forms, read with Production.View as the Production operations did
            // SCRUM-1063 (B9): the engineer choices of the material requisition forms, read with MaterialRequisition.Create
            .ReadFields("MaterialRequisition.Create", "FirstName", "LastName", "IsActive")
            // SCRUM-1081 (B4 COR; B5 agrees): the "First Last" of the letter compose, contact group and routing rule forms (the LetterCompose.Employees operation checked Correspondence.Create)
            .ReadFields("Correspondence.Create", "FirstName", "LastName", "IsActive")
            // B5 PPL (SCRUM-1093): the Employees count of the disciplines grid (DisciplineMaster.List counted every employee of a discipline for DisciplineMaster.View)
            .ReadFields("DisciplineMaster.View", "DisciplineId")
            // SCRUM-1125 (B7; B5 agrees): the "First Last" of who changed a permit's status (PermitDetails.StatusHistory checked Permit.View)
            .ReadFields("Permit.View", "FirstName", "LastName")
            // SCRUM-1058 (B9; B5 agrees): the "First Last" of who posted an inventory transaction (the Inventory.Ledger operation checked MaterialItem.View)
            .ReadFields("MaterialItem.View", "FirstName", "LastName")
            // SCRUM-1070 (B9; dec-sweep for B5 agrees): the requester choices of the part catalogue diagnosis page (PartCatalogueAdmin.EmployeeChoices checked PartCatalogue.Admin)
            .ReadFields("PartCatalogue.Admin", "FirstName", "LastName", "PersonnelCode", "IsActive")
            .ReadFields("Reliability.View", "FirstName", "LastName"))
        .Add<IdentityUserRole<int>>("RoleId", e => e.Roles(AdminRoles, null).Readable("UserId", "RoleId"))
        .Add<RolePermissionGrant>("RolePermissionGrantId", e => e.Roles(AdminRoles, null).Readable("RoleId", "IsActive"))
        // SCRUM-932: the module rows of the permission matrix (one per role and module), read only, for the configured-module count of the role list
        .Add<RolePermission>("RolePermissionId", e => e.Roles(AdminRoles, null).Readable("RoleName", "ModuleName"))
        // Inventory master data (W4): InventoryMasterData permissions
        .Add<MaterialUOM>("MaterialUOMId", e => e.Create("InventoryMasterData.Create").Edit("InventoryMasterData.Edit")
            .Readable("Code", "Name", "Description", "ConversionFactor", "IsActive", "CreatedDate").Writable("Code", "Name", "Description", "ConversionFactor", "IsActive", "CreatedDate"))
        .Add<MaterialCategory>("MaterialCategoryId", e => e.Create("InventoryMasterData.Create").Edit("InventoryMasterData.Edit")
            .Readable("Code", "Name", "Description", "ParentCategoryId", "IsActive", "CreatedDate").Writable("Code", "Name", "Description", "ParentCategoryId", "IsActive", "CreatedDate"))
        .Add<StorageLocation>("StorageLocationId", e => e.Create("InventoryMasterData.Create").Edit("InventoryMasterData.Edit")
            .Readable("Code", "Name", "WarehouseId", "ParentLocationId", "IsActive", "CreatedDate").Writable("Code", "Name", "WarehouseId", "ParentLocationId", "IsActive", "CreatedDate"))
        // Maintenance master data (W2): MaintenanceMasterData permissions
        .Add<MaintenanceGroup>("MaintenanceGroupId", e => e.Read("MaintenanceMasterData.View").Create("MaintenanceMasterData.Create").Edit("MaintenanceMasterData.Edit")
            .Readable("Code", "Name", "DisciplineId", "ParentMaintenanceGroupId", "Description", "IsSystemDefault", "IsActive", "CreatedDate").Writable("Code", "Name", "DisciplineId", "ParentMaintenanceGroupId", "Description", "IsActive", "CreatedDate")
            // SCRUM-1181: the groups of a team (B5)
            .ReadFields("Team.View", "Name", "IsActive", "DisciplineId"))
        .Add<Skill>("SkillId", e => e.Read("MaintenanceMasterData.View").Create("MaintenanceMasterData.Create").Edit("MaintenanceMasterData.Edit")
            .Readable("Name", "DisciplineId", "Description", "IsActive", "CreatedDate").Writable("Name", "DisciplineId", "Description", "IsActive", "CreatedDate")
            // SCRUM-1181: the skills of a job plan (B7, SCRUM-1180); the employee form choices of B5 (roles)
            .ReadFields("JobPlan.View", "Name", "IsActive")
            // SCRUM-1129 (B7; B5 agrees): the skill choices of the work order forms (WorkOrderDetail.SkillOptions checked WorkOrder.View)
            .ReadFields("WorkOrder.View", "Name", "IsActive").ReadFieldsForRoles(OrganizationRoles, "Name", "IsActive"))
        .Add<Qualification>("QualificationId", e => e.Read("MaintenanceMasterData.View").Create("MaintenanceMasterData.Create").Edit("MaintenanceMasterData.Edit")
            .Readable("Name", "DisciplineId", "Description", "IsActive", "CreatedDate").Writable("Name", "DisciplineId", "Description", "IsActive", "CreatedDate")
            // SCRUM-1181: the employee form choices of B5 (roles)
            .ReadFieldsForRoles(OrganizationRoles, "Name", "IsActive"))
        // Material Master: read only here; the model that adopts the table writes it (one writer per table), with the permissions of the old controller on its actions
        .Add<MaterialItem>("MaterialItemId", e => e.Read("MaterialItem.View")
            .Readable("MaterialCode", "MaterialType", "Description", "LongDescription", "CategoryId", "DisciplineId", "UomId", "VendorId", "Manufacturer", "ManufacturerPartNumber", "Model", "Size", "MaterialGrade", "Specification", "IsStockItem", "IsCritical", "IsActive", "CreatedDate")
            // SCRUM-1180 (B7, agreed with B9): the required materials of a job plan and their choices, read with JobPlan.View
            .ReadFields("IRN.Create", "MaterialCode", "Description", "IsStockItem", "IsActive").ReadFields("JobPlan.View", "MaterialCode", "Description", "IsStockItem", "IsActive")   // SCRUM-1171: the material choices of a new IRN (B10)
            .ReadFields("Production.View", "MaterialCode", "Description", "IsActive")   // SCRUM-1078 (Robust DEC B2, B9 OK): the material choices of the production forms, read with Production.View as the Production operations did
            .ReadFields("StoreRequisition.View", "MaterialCode", "Description", "IsStockItem", "IsActive")   // SCRUM-1062 (B9): the stock materials of a store requisition line
            .ReadFields("MrsImport.View", "MaterialCode")   // SCRUM-1065 (B9): the matched material of a staged MRS import row
            // SCRUM-1129 (B7; B9 agrees): the stock material choices of the work order forms (WorkOrderDetail.MaterialItemOptions checked WorkOrder.View)
            .ReadFields("WorkOrder.View", "MaterialCode", "Description", "IsStockItem", "IsActive"))
        // Vendors (SCRUM-763): create, edit and activate / deactivate are the generic entity actions (the qualification stays on its service; the risk is the risk action's steps)
        .Add<Vendor>("VendorId", e => e.Read("Vendors.View").Create("Vendors.Create").Edit("Vendors.Edit")
            .Readable("Name", "VendorCode", "Country", "ContactName", "ContactEmail", "ContactPhone", "IsActive", "CreatedDate",
                // SCRUM-1051 (B10): the risk and qualification the vendor list and details show (read only; set by their operations)
                "RiskLevel", "RiskScore", "RiskAssessedDate", "QualificationStatus", "QualificationCategory", "QualificationEffectiveDate", "QualificationExpiryDate", "QualificationEvidenceReference", "QualificationNotes")
            // SCRUM-1250 (wave 2e): the risk is written by the risk action's measure and entity.update steps (the same right as an edit: Vendors.Edit)
            .Writable("Name", "VendorCode", "Country", "ContactName", "ContactEmail", "ContactPhone", "IsActive", "CreatedDate", "RiskLevel", "RiskScore", "RiskAssessedDate")
            // SCRUM-1171: the vendor choices of the purchase order, IRN, procurement package and tender forms (B10)
            .ReadFields("PurchaseOrder.Create", "Name", "IsActive").ReadFields("IRN.Create", "Name", "IsActive").ReadFields("ProcurementPackage.Edit", "Name", "IsActive").ReadFields("Tender.Edit", "Name", "IsActive")
            // SCRUM-1056: the vendor names of the invited vendors on the tender details page, shown to Tender.View users before (parity, B10)
            .ReadFields("Tender.View", "Name")
            // SCRUM-1121: the vendor filter of the MDB list (B11; B10 agrees)
            .ReadFields("MDB.View", "Name", "IsActive")
            // SCRUM-1134: the vendor filter of the vendor-document list, every vendor (B11; B10 agrees)
            .ReadFields("VDR.View", "Name")
            // SCRUM-1061 (B9): the vendor choices of the material item forms, every vendor, read with MaterialItem.View
            .ReadFields("MaterialItem.View", "Name")
            // SCRUM-1181: the employee form choices of B5 (roles)
            .ReadFieldsForRoles(OrganizationRoles, "Name", "IsActive"))
        // Spare parts (W2): the controller has no permission check beyond signing in
        .Add<SparePart>("SparePartId", e => e.Readable("PartNumber", "PartName", "Manufacturer", "Model", "Unit", "Description", "QuantityOnHand", "MinStockLevel", "ReorderPoint", "StorageLocation", "IsActive", "CreatedDate")
            .Writable("PartNumber", "PartName", "Manufacturer", "Model", "Unit", "Description", "QuantityOnHand", "MinStockLevel", "ReorderPoint", "StorageLocation", "IsActive", "CreatedDate"))
        .Add<Warehouse>("WarehouseId", e => e.Create("InventoryMasterData.Create").Edit("InventoryMasterData.Edit")
            .Readable("Code", "Name", "Description", "IsActive", "CreatedDate").Writable("Code", "Name", "Description", "IsActive", "CreatedDate"))
        // Mechanical equipment (SCRUM-727): the controller had no permission check beyond signing in; the rotating and static sub-classes are only counted by the list
        .Add<MechanicalEquipment>("MechanicalEquipmentId", e => e.Readable("EquipmentId", "TagNumber", "EquipmentType", "Manufacturer", "Model", "Material", "DesignPressure", "DesignTemperature", "OperatingPressure", "OperatingTemperature", "Description", "IsActive", "CreatedDate")
            .Writable("EquipmentId", "TagNumber", "EquipmentType", "Manufacturer", "Model", "Material", "DesignPressure", "DesignTemperature", "OperatingPressure", "OperatingTemperature", "Description", "IsActive", "CreatedDate"))
        .Add<RotatingEquipment>("RotatingEquipmentId", e => e.Readable("MechanicalEquipmentId", "IsActive"))
        .Add<StaticEquipment>("StaticEquipmentId", e => e.Readable("MechanicalEquipmentId", "IsActive"))
        // Instruments (SCRUM-708): the controller had no permission check beyond signing in; create and edit are the generic entity actions, the passport and the commands are operations
        .Add<Instrument>("InstrumentId", e => e.Readable("EquipmentId", "InstrumentType", "LoopNumber", "System", "SignalClass", "RangeMin", "RangeMax", "Unit", "SignalType", "ProcessVariable", "Accuracy", "OutputSignal", "PowerSupply", "Communication", "IPRating", "ProcessConnection", "ElectricalConnection", "HazardousArea", "ExProtection", "Zone", "GasGroup", "TempClass", "FailAction", "AlarmSetpoint", "TripSetpoint", "SIL", "JunctionBox", "MarshallingCabinet", "CableNumber", "BarrierRelay", "IOCardChannel", "SystemCabinet", "CalibrationInterval", "CurrentStatus", "IsActive", "CreatedDate")
            .Writable("EquipmentId", "InstrumentType", "LoopNumber", "System", "SignalClass", "RangeMin", "RangeMax", "Unit", "SignalType", "ProcessVariable", "Accuracy", "OutputSignal", "PowerSupply", "Communication", "IPRating", "ProcessConnection", "ElectricalConnection", "HazardousArea", "ExProtection", "Zone", "GasGroup", "TempClass", "FailAction", "AlarmSetpoint", "TripSetpoint", "SIL", "JunctionBox", "MarshallingCabinet", "CableNumber", "BarrierRelay", "IOCardChannel", "SystemCabinet", "CalibrationInterval", "CurrentStatus", "IsActive", "CreatedDate"))
        // Assets and functional locations (SCRUM-670, 700): the controllers had Asset with no permission check and FunctionalLocation with FunctionalLocation.View; create and edit are the generic entity actions, the location edit also runs the Validate operation (unique code, no cycle)
        .Add<Asset>("AssetId", e => e.Readable("EquipmentId", "AssetNumber", "FunctionalLocation", "FunctionalLocationId", "MaintenanceClass", "CommissioningDate", "Status", "Description", "IsActive").Writable("EquipmentId", "AssetNumber", "FunctionalLocation", "FunctionalLocationId", "MaintenanceClass", "CommissioningDate", "Status", "Description", "IsActive"))
        .Add<FunctionalLocation>("FunctionalLocationId", e => e.Read("FunctionalLocation.View").Create("FunctionalLocation.Create").Edit("FunctionalLocation.Edit").Readable("Code", "Name", "ParentId", "Plant", "Area", "Unit", "Description", "IsActive", "CreatedDate").Writable("Code", "Name", "ParentId", "Plant", "Area", "Unit", "Description", "IsActive", "CreatedDate")
            .ReadFields("Production.View", "Code", "Name"))   // SCRUM-1071 (Robust DEC B2): the functional-location choices and the work-center list of production, read with Production.View as the Production operations did
        // B5 PPL (SCRUM-1108): maintenance teams and nodes, with the permissions TeamOperations checks (Team.View, Team.Create, Team.Edit). Read only for now; the writes stay on the Team operations,
        // which also keep a user without SystemAdmin or EngineeringManager to the teams of their own discipline, until the team slice moves that scope into definitions
        .Add<Team>("TeamId", e => e.Read("Team.View").Create("Team.Create").Edit("Team.Edit")
            .Readable("Code", "Name", "MaintenanceGroupId", "SupervisorEmployeeId", "Shift", "ParentTeamId", "NodeKind", "IsActive", "CreatedDate")
            .ReadFields("WorkOrder.View", "Name", "IsActive"))   // SCRUM-1171: the team name a work order shows (B3); SCRUM-1098 (B7, agreed with B5): IsActive for the active teams of the maintenance calendar filter
        // SCRUM-1095 (Robust DEC B6): the shared equipment and asset tables for the generic entity provider. The permissions are the ones the operations check today; Writable is what
        // the create operations write plus the active switch. Maintenance master data: MaintenanceMasterData.View / Create / Edit
        .Add<EquipmentClass>("EquipmentClassId", e => e.Read("MaintenanceMasterData.View").Create("MaintenanceMasterData.Create").Edit("MaintenanceMasterData.Edit")
            .Readable("Code", "Name", "NameFa", "Description", "ParentEquipmentClassId", "IsSystemDefault", "IsActive", "DisplayOrder", "CreatedDate")
            .Writable("Code", "Name", "NameFa", "Description", "IsSystemDefault", "IsActive", "CreatedDate")
            // SCRUM-1127 (B7, agreed with B6): the equipment class name of the job plan list and head, read with JobPlan.View; Code and IsActive for the "Code Name" class choices
            // of the job plan forms, as JobPlanPage.EquipmentClassChoices showed them (coordinator approval, B6 closed)
            .ReadFields("JobPlan.View", "Code", "Name", "IsActive")
            // SCRUM-1091 (B8, coordinator approval): the "Name (Code)" class choices of the strategy forms and the bulk assignment filter, read with MaintenanceStrategy.View as StrategyForm.Classes checked
            .ReadFields("MaintenanceStrategy.View", "Code", "Name", "IsActive")
            // SCRUM-1198: active class filter on the criticality assessment queue (equipment-class-filter), read with CriticalityAssessment.View
            .ReadFields("CriticalityAssessment.View", "Name", "IsActive"))
        .Add<MaintenanceType>("MaintenanceTypeId", e => e.Read("MaintenanceMasterData.View").Create("MaintenanceMasterData.Create").Edit("MaintenanceMasterData.Edit")
            .Readable("Code", "Name", "NameFa", "Description", "IsSystemDefault", "IsActive", "DisplayOrder", "CreatedDate")
            .Writable("Code", "Name", "NameFa", "Description", "IsSystemDefault", "IsActive", "CreatedDate"))
        .Add<MaintenanceStrategyType>("MaintenanceStrategyTypeId", e => e.Read("MaintenanceMasterData.View").Create("MaintenanceMasterData.Create").Edit("MaintenanceMasterData.Edit")
            .Readable("Code", "Name", "NameFa", "Description", "IsSystemDefault", "IsActive", "DisplayOrder", "CreatedDate")
            .Writable("Code", "Name", "NameFa", "Description", "IsSystemDefault", "IsActive", "CreatedDate")
            // SCRUM-1089 (B8, coordinator approval): the strategy type choices of the RCM decision and FMEA item forms, read with RCMFMEA.View as RcmFmeaPage.StrategyTypeOptions checked
            .ReadFields("RCMFMEA.View", "Name", "IsActive"))
        .Add<MaintenanceActivity>("MaintenanceActivityId", e => e.Read("MaintenanceMasterData.View").Create("MaintenanceMasterData.Create").Edit("MaintenanceMasterData.Edit")
            .Readable("Code", "Name", "NameFa", "Description", "MaintenanceGroupId", "MaintenanceTypeId", "IsSystemDefault", "IsActive", "DisplayOrder", "CreatedDate")
            .Writable("Code", "Name", "NameFa", "Description", "MaintenanceGroupId", "MaintenanceTypeId", "IsSystemDefault", "IsActive", "CreatedDate"))
        .Add<FailureMode>("FailureModeId", e => e.Read("MaintenanceMasterData.View").Create("MaintenanceMasterData.Create").Edit("MaintenanceMasterData.Edit")
            .Readable("Code", "Name", "NameFa", "Description", "EquipmentClassId", "FailureEffectId", "FailureConsequenceId", "IsSystemDefault", "IsActive", "DisplayOrder", "CreatedDate")
            .Writable("Code", "Name", "NameFa", "Description", "EquipmentClassId", "IsSystemDefault", "IsActive", "CreatedDate")   // the fields the failure mode catalogue wrote (since SCRUM-1250 the model maintenance.failure-mode writes the table; the switch of a mode stays on entity.update)
            // SCRUM-1083 (B8, coordinator approval, B6 closed): the failure mode choices and the mode name of the findings list, read with CMFinding.View as the Finding operations did
            .ReadFields("CMFinding.View", "Name", "IsActive")
            // SCRUM-1089 (B8, coordinator approval, B6 closed): the failure mode choices of the FMEA item form, the class's modes, read with RCMFMEA.View as RcmFmeaPage.FailureModeOptions checked
            .ReadFields("RCMFMEA.View", "Name", "IsActive", "EquipmentClassId"))
        .Add<PMTemplate>("PMTemplateId", e => e.Read("MaintenanceMasterData.View").Create("MaintenanceMasterData.Create").Edit("MaintenanceMasterData.Edit")
            .Readable("Code", "Name", "NameFa", "Description", "EquipmentClassId", "MaintenanceStrategyTypeId", "MaintenanceTypeId", "JobPlanId", "TriggerType", "IntervalDays", "MeterType", "MeterInterval",
                "ApplicableCriticalityClasses", "StandardReferenceId", "IsSystemDefault", "IsActive", "DisplayOrder", "CreatedDate")
            .Writable("IsActive")
            // SCRUM-1089 (B8, coordinator approval, B6 closed): the PM template choices of the RCM decision form, the class's templates, read with RCMFMEA.View as RcmFmeaPage.PmTemplateOptions checked
            .ReadFields("RCMFMEA.View", "Name", "IsActive", "EquipmentClassId")
            .ReadFields("Equipment.View", "EquipmentClassId", "Code", "Name", "TriggerType", "IntervalDays", "IsActive")   // SCRUM-1090: what an equipment inherits from its class (equipment passport)
            .ReadFields("Reliability.View", "EquipmentClassId", "Code", "Name", "TriggerType", "IntervalDays", "IsActive"))
        .Add<StandardReference>("StandardReferenceId", e => e.Read("MaintenanceMasterData.View").Create("MaintenanceMasterData.Create").Edit("MaintenanceMasterData.Edit")
            .Readable("Code", "Organization", "StandardNumber", "Title", "TitleFa", "Category", "Description", "IsSystemDefault", "IsActive", "Edition", "PublishedDate", "EffectiveFrom", "EffectiveTo", "Status", "CreatedDate")
            .Writable("Code", "Organization", "StandardNumber", "Title", "Category", "Description", "IsSystemDefault", "IsActive", "CreatedDate")
            .ReadFields("Equipment.View", "Code", "Title"))   // SCRUM-1090: the standards an equipment inherits from its class
        .Add<Certification>("CertificationId", e => e.Read("MaintenanceMasterData.View").Create("MaintenanceMasterData.Create").Edit("MaintenanceMasterData.Edit")
            .Readable("Name", "DisciplineId", "Description", "IsActive", "CreatedDate").Writable("Name", "DisciplineId", "Description", "IsActive", "CreatedDate")
            // SCRUM-1181: the employee form choices of B5 (roles)
            .ReadFieldsForRoles(OrganizationRoles, "Name", "IsActive"))
        .Add<EvaluationProfile>("EvaluationProfileId", e => e.Read("MaintenanceMasterData.View").Create("MaintenanceMasterData.Create").Edit("MaintenanceMasterData.Edit")
            .Readable("Code", "Name", "NameFa", "StandardReferenceId", "EquipmentClassId", "VariableType", "OperatingCondition", "Version", "EffectiveFrom", "EffectiveTo", "IsActive", "CreatedDate")
            .Writable("Code", "Name", "NameFa", "StandardReferenceId", "EquipmentClassId", "VariableType", "OperatingCondition", "Version", "EffectiveFrom", "IsActive", "CreatedDate")
            .ReadFields("Reliability.View", "Code"))
        .Add<EvaluationLimit>("EvaluationLimitId", e => e.Read("MaintenanceMasterData.View").Create("MaintenanceMasterData.Create").Edit("MaintenanceMasterData.Edit")
            .Readable("EvaluationProfileId", "Status", "LowValue", "HighValue", "LowInclusive", "HighInclusive", "IsActive", "CreatedDate")
            .Writable("EvaluationProfileId", "Status", "LowValue", "HighValue", "LowInclusive", "HighInclusive", "IsActive", "CreatedDate"))
        .Add<ConditionPriorityMapping>("ConditionPriorityMappingId", e => e.Read("MaintenanceMasterData.View").Create("MaintenanceMasterData.Create").Edit("MaintenanceMasterData.Edit")
            .Readable("Condition", "Priority", "IsSystemDefault", "IsActive", "CreatedDate").Writable("Condition", "Priority", "IsSystemDefault", "IsActive", "CreatedDate"))
        // Instrument children: read only, no permission beyond signing in (as Instrument)
        .Add<Alarm>("AlarmId", e => e.Readable("InstrumentId", "AlarmTag", "AlarmType", "Priority", "SetPoint", "Unit", "Description", "Action", "CreatedDate", "IsActive"))
        .Add<CalibrationHistory>("CalibrationHistoryId", e => e.Readable("InstrumentId", "CalibrationDate", "CalibrationType", "StandardReference", "RangeUnit", "AsFound", "AsLeft", "Result",
            "TechnicianEmployeeId", "CertificateNo", "NextDue", "Remarks", "CreatedDate"))
        .Add<CauseEffect>("CauseEffectId", e => e.Readable("AlarmId", "Cause", "Effect", "ActionType", "TripSignal", "Description", "CreatedDate", "IsActive"))
        .Add<ControlLoop>("LoopId", e => e.Readable("LoopNumber", "Description", "ProcessArea", "ControllerType", "ControllerSystem", "InstrumentId", "CreatedDate", "IsActive"))
        .Add<IOPoint>("IOPointId", e => e.Readable("InstrumentId", "TagNumber", "IOType", "SignalType", "PLCName", "Rack", "Slot", "Channel", "Address", "Description", "CreatedDate", "IsActive"))
        // Barcodes and criticality: read only, with the view permission of their operations
        .Add<BarcodeIdentity>("BarcodeIdentityId", e => e.Read("Barcode.View").Readable("Code", "Symbology", "TargetType", "TargetId", "Status", "CreatedById", "CreatedDate", "PrintCount", "LastPrintedDate",
            "DisabledDate", "DisabledById", "DisableReason", "RevokedDate", "RevokedById", "RevokeReason", "ReplacedByBarcodeIdentityId", "ReplacesBarcodeIdentityId"))
        .Add<EquipmentCriticality>("EquipmentCriticalityId", e => e.Read("EquipmentCriticality.View").Readable("EquipmentId", "CriticalityClass", "RiskLevel", "SafetyImpact", "ProductionImpact",
            "EnvironmentImpact", "Description", "CreatedDate", "IsActive"))
        // SCRUM-1250 (E1 of the MOC pilot): the management-of-change table, so the model moc.change can adopt it with write (ModelAdoption: one writer per table, so the catalog writes nothing
        // here: no writable property and no create, edit or delete permission); the entity providers read it for the system administrator only
        .Add<MOC>("MOCId", e => e.Roles(AdminRoles, null))
        // SCRUM-1250 (wave 3): the work requests table, so the model work.work-request can adopt it with write (one writer per table: the catalog writes nothing here; the old service writes only its status steps, which move to the model later)
        // SCRUM-1250 (ERP round 1): a reader with WorkOrder.View counts the active requests by status (the CMMS operations dashboard, as its deleted operations did); no other field is opened
        .Add<WorkRequest>("WorkRequestId", e => e.Roles(AdminRoles, null).Readable("Status", "IsActive").ReadFields("WorkOrder.View", "Status", "IsActive"))
        // SCRUM-1250 (MOC pilot): the old documents table, only so a lookup labels a related document by its number (moc.change related-document, "labelWith": "model"); read only, admin
        .Add<Document>("DocumentId", e => e.Roles(AdminRoles, null).Readable("DocumentNo", "IsActive"))
        // Production product catalog (SCRUM-1064, Robust DEC B2): the Production.Products / ProductChoices operations checked Production.View, ProductionProduct.Create checked Production.Create;
        // IsActive and CreatedDate keep the entity's initial values on create, as the service set them
        .Add<ProductionProduct>("ProductionProductId", e => e.Read("Production.View").Create("Production.Create").Edit("Production.Edit").Delete("Production.Delete")
            .Readable("Code", "Name", "Grade", "Category", "DefaultUnit", "IsActive", "Notes", "CreatedDate").Writable("Code", "Name", "Grade", "Category", "DefaultUnit", "Notes"))
        // Robust DEC B8 REL (SCRUM-1083): the finding screens, with the permissions IFindingOperations checked (list and choices CMFinding.View, record and close CMFinding.Create)
        .Add<Finding>("FindingId", e => e.Read("CMFinding.View").Create("CMFinding.Create").Edit("CMFinding.Create")
            .Readable("EquipmentId", "ConditionReadingId", "InspectionRecordId", "ObservedAt", "Description", "RecommendedAction", "Condition", "FailureModeId", "FailureCauseId", "WorkRequestId", "Status", "IsActive", "CreatedDate")
            .Writable("Status", "WorkRequestId", "ConditionReadingId", "InspectionRecordId", "Description", "RecommendedAction", "FailureModeId", "FailureCauseId")   // the close, the link to the work request raised from it, and the record from a reading or an inspection
            .ReadFields("Equipment.View", "EquipmentId", "Status", "IsActive")   // SCRUM-1090: the open findings of an equipment on its page
            .ReadFields("Reliability.View", "Status", "IsActive"))
        // SCRUM-1250: the effect and the consequence a failure mode names, for the lookup columns of the maintenance master data list
        .Add<FailureEffect>("FailureEffectId", e => e.Read("MaintenanceMasterData.View").Readable("Code", "Name", "NameFa", "IsActive"))
        .Add<FailureConsequence>("FailureConsequenceId", e => e.Read("MaintenanceMasterData.View").Readable("Code", "Name", "NameFa", "IsActive"))
        .Add<FailureCause>("FailureCauseId", e => e.Read("CMFinding.View").Readable("Code", "Name", "NameFa", "IsActive", "DisplayOrder")   // the cause choices of the finding forms
            .ReadFields("MaintenanceMasterData.View", "Name", "NameFa", "IsActive")   // SCRUM-1074: the cause choices of the failure mode form; SCRUM-1250: and the cause names of the catalogue list (name / Persian name)
            // SCRUM-1129 (B7; B8 agrees): the failure cause choices of the work order completion forms ("code - name", by display order; WorkOrderDetail.FailureCauseOptions checked WorkOrder.View)
            .ReadFields("WorkOrder.View", "Code", "Name", "DisplayOrder", "IsActive"))
        // the sources a finding is recorded from (copyFrom of finding-create-from-reading and -inspection): CreateFromReading and CreateFromInspection read them under CMFinding.Create, so the
        // same right reads them here, and only what the finding copies is readable (the reading's point gives the equipment)
        .Add<ConditionReading>("ConditionReadingId", e => e.Read("CMFinding.Create").Readable("ConditionMonitoringPointId", "ReadingDate", "EvaluationStatus"))
        // SCRUM-1350 (ERP round 1): the staged import of readings (import reading-import of the model reliability.condition-reading) finds the point by its tag among the active points of an equipment and
        // reads its thresholds and evaluation profile at the commit (lookup parentCode, profile fill), so these are readable too
        .Add<ConditionMonitoringPoint>("ConditionMonitoringPointId", e => e.Read("CMFinding.Create").Readable("EquipmentId", "Tag", "IsActive", "AlarmThresholdLow", "AlarmThresholdHigh", "EvaluationProfileId"))
        // SCRUM-1086 (B8, coordinator ruling): the inspection fleet list reads with Inspection.View (Inspection.Fleet's check); a finding creator keeps only the fields a finding copies
        // (copyFrom accepts a field grant that covers the copied property)
        .Add<InspectionRecord>("InspectionRecordId", e => e.Read("Inspection.View")
            .Readable("EquipmentId", "InspectionType", "InspectionDate", "Inspector", "MeasurementValue", "MeasurementUnit", "LowerLimit", "UpperLimit", "NextInspectionDate", "Recommendation",
                "Description", "Condition", "Result", "IsActive")
            .ReadFields("CMFinding.Create", "EquipmentId", "InspectionDate", "Condition", "Result"))
        // Robust DEC B8 REL (SCRUM-1089): the functional requirements and failures of the RCM class page, with the permissions IRcmFmeaOperations / IRcmFmeaPagesOperations checked
        // (read RCMFMEA.View, create RCMFMEA.Edit); Writable is what CreateFunctionalRequirement and CreateFunctionalFailure wrote from the form
        .Add<FunctionalRequirement>("FunctionalRequirementId", e => e.Read("RCMFMEA.View").Create("RCMFMEA.Edit")
            .Readable("EquipmentClassId", "Code", "Title", "Description", "RequiredFunction", "IsActive", "CreatedDate").Writable("EquipmentClassId", "Code", "Title", "Description", "RequiredFunction")
            .ReadFields("Reliability.View", "EquipmentClassId", "IsActive"))
        .Add<FunctionalFailure>("FunctionalFailureId", e => e.Read("RCMFMEA.View").Create("RCMFMEA.Edit")
            .Readable("FunctionalRequirementId", "Code", "Title", "FailureDefinition", "IsActive", "CreatedDate").Writable("FunctionalRequirementId", "Code", "Title", "FailureDefinition"))
        // Robust DEC B8 REL (SCRUM-1088): the QC discipline choices of the ITP and NCR forms; the Qc operations had no permission of their own (the menu rule and the signed-in user decide), so neither has this
        .Add<QCDiscipline>("QCDisciplineId", e => e.Readable("Code", "Name", "IsActive"))
        // Robust DEC B7 MNT, shift handovers (SCRUM-1109): the carried items of a handover, read with the view permission of the ShiftHandoverPage operations (ShiftHandover.View);
        // SCRUM-1250 (ERP round 1): the prepare step writes them (entity.createMany of the action shift-handover-prepare, under ShiftHandover.Prepare)
        .Add<ShiftHandoverItem>("ShiftHandoverItemId", e => e.Read("ShiftHandover.View").Create("ShiftHandover.Prepare").Readable("ShiftHandoverId", "ItemType", "ReferenceType", "ReferenceId", "Description", "CreatedDate")
            .Writable("ShiftHandoverId", "ItemType", "ReferenceType", "ReferenceId", "Description"))
        // Robust DEC B7 MNT, shift handovers (SCRUM-1109): the handover and its status history, read with ShiftHandover.View as the ShiftHandoverPage List/Head/History operations checked;
        // SCRUM-1250 (ERP round 1): create, prepare, acknowledge and complete are steps of the screen actions (each names its own permission); the shift handover service is deleted
        .Add<ShiftHandover>("ShiftHandoverId", e => e.Read("ShiftHandover.View").Create("ShiftHandover.Create").Edit("ShiftHandover.Prepare")
            .Readable("OutgoingEmployeeId", "IncomingEmployeeId", "ShiftLabel", "HandoverDate", "Notes", "Status", "PreparedDate", "AcknowledgedDate", "CompletedDate", "IsActive", "CreatedDate")
            .Writable("OutgoingEmployeeId", "IncomingEmployeeId", "ShiftLabel", "HandoverDate", "Notes", "Status", "PreparedDate", "AcknowledgedDate", "CompletedDate"))
        .Add<ShiftHandoverStatusHistory>("ShiftHandoverStatusHistoryId", e => e.Read("ShiftHandover.View").Create("ShiftHandover.Create")
            .Readable("ShiftHandoverId", "FromStatus", "ToStatus", "ChangedById", "ChangedDate", "Reason").Writable("ShiftHandoverId", "FromStatus", "ToStatus", "ChangedById", "Reason"))
        // SCRUM-1250 (ERP round 1): what a shift handover carries at prepare, read with Permit.View (or under the permission a step names): permits, isolation points, gas tests and SIMOPS conflicts
        .Add<Permit>("PermitId", e => e.Read("Permit.View").Readable("PermitNumber", "PermitType", "Title", "Status", "IsActive"))
        .Add<IsolationPoint>("IsolationPointId", e => e.Read("Permit.View").Readable("PermitId", "EnergyType", "Location", "Status", "IsActive"))
        .Add<GasTest>("GasTestId", e => e.Read("Permit.View").Readable("PermitId", "Location", "Status", "ValidUntil", "IsActive"))
        .Add<SimopsConflict>("SimopsConflictId", e => e.Read("Permit.View").Readable("PermitAId", "PermitBId", "Severity", "Status", "IsActive"))
        // SCRUM-1125 (B7): the status history of a permit, read with Permit.View as PermitDetails.StatusHistory checked (the permit details page filters it by PermitId)
        .Add<PermitStatusHistory>("PermitStatusHistoryId", e => e.Read("Permit.View")
            .Readable("PermitId", "FromStatus", "ToStatus", "ChangedById", "ChangedDate", "Reason"))
        // SCRUM-1129 (B7): the labor entries of a work order, read only with WorkOrder.View as WorkOrderDetail.Labor checked (the details page filters them by WorkOrderId); WorkOrderLabor.AddEntry writes them
        .Add<WorkOrderLabor>("WorkOrderLaborId", e => e.Read("WorkOrder.View")
            .Readable("WorkOrderId", "EmployeeId", "TeamId", "WorkDate", "RegularHours", "OvertimeHours", "LaborCost", "Notes", "IsActive")
            .ReadFields("Reliability.View", "WorkOrderId", "RegularHours", "OvertimeHours", "LaborCost", "IsActive"))
        // SCRUM-1129 (B7): the discipline findings of a work order review, read only with WorkOrder.View as WorkOrderDetail.Findings checked (the details page filters them by WorkOrderId)
        .Add<WorkOrderDisciplineFinding>("WorkOrderDisciplineFindingId", e => e.Read("WorkOrder.View")
            .Readable("WorkOrderId", "DisciplineId", "CycleNumber", "Decision", "Findings", "FailureModeCode", "FailureCauseCode", "RespondedDate"))
        // Production work centers (SCRUM-1071, Robust DEC B2): the Production.WorkCenters / WorkCenterChoices operations checked Production.View, ProductionWorkCenter.Create checked Production.Create;
        // IsActive keeps the entity's initial value on create, as the operation set it
        .Add<ProductionWorkCenter>("ProductionWorkCenterId", e => e.Read("Production.View").Create("Production.Create").Edit("Production.Edit").Delete("Production.Delete")
            .Readable("Code", "Name", "FunctionalLocationId", "EquipmentId", "Description", "IsActive", "CreatedDate").Writable("Code", "Name", "FunctionalLocationId", "EquipmentId", "Description"))
        // Letter templates (SCRUM-1068, Robust DEC B4): managing templates needs Correspondence.Approve, as the operations had it; the token check and the sample preview stay operations
        .Add<LetterTemplate>("LetterTemplateId", e => e.Read("Correspondence.Approve").Create("Correspondence.Approve").Edit("Correspondence.Approve")
            .Readable("Name", "LetterType", "Subject", "Body", "Priority", "ConfidentialityLevel", "IsActive", "CreatedDate").Writable("Name", "LetterType", "Subject", "Body", "Priority", "ConfidentialityLevel", "IsActive")
            // SCRUM-1081 (B4 COR): the template choices of the letter compose form (the LetterCompose.Templates operation checked Correspondence.Create)
            .ReadFields("Correspondence.Create", "Name", "IsActive"))
        // B9 WHS (Robust DEC, SCRUM-1058): stock per material and warehouse, and the inventory ledger, read only with MaterialItem.View, the permission the Inventory and MaterialItem read
        // operations check. The writes (receive, adjust, transfer, issue) stay on IMaterialStockService and IInventoryTransactionService: they post the ledger and the stock together
        .Add<MaterialStock>("MaterialStockId", e => e.Read("MaterialItem.View")
            .Readable("MaterialItemId", "WarehouseId", "StorageLocationId", "OnHandQuantity", "ReservedQuantity", "MinimumQuantity", "MaximumQuantity", "ReorderPoint", "ReorderQuantity", "LastUpdated", "IsActive", "CreatedDate"))
        .Add<InventoryTransaction>("InventoryTransactionId", e => e.Read("MaterialItem.View")
            .Readable("MaterialItemId", "WarehouseId", "StorageLocationId", "TransactionType", "Quantity", "UomId", "ReferenceType", "ReferenceId", "WorkOrderId", "StoreRequisitionLineId",
                "MaterialReservationId", "EmployeeId", "TransactionDate", "Reason", "ProductionBatchId"))
        // Robust DEC B7 MNT, crews (SCRUM-1107): the maintenance roles, read with Crew.View as CrewAdmin.RoleChoices checked; read only, the role master data stays where it is
        .Add<MaintenanceRole>("MaintenanceRoleId", e => e.Read("Crew.View").Readable("Name", "DisciplineId", "Level", "IsCrewLeadRole", "IsActive", "CreatedDate")
            // B5 PPL (SCRUM-1108, B7 OK): the role choices of the team member add and move forms (Team.MaintenanceRoles checked Team.View)
            .ReadFields("Team.View", "Name", "DisciplineId", "IsActive"))
        // Robust DEC B7 MNT, job plans (SCRUM-1127): the tasks, required skills and required materials of a job plan, read with JobPlan.View (the JobPlanPage operations)
        // and written with JobPlan.Edit, the permission the JobPlan.AddTask/RemoveTask/AddRequiredSkill/... operations checked; a task is removed by clearing IsActive, as the service did
        .Add<MaintenanceTask>("MaintenanceTaskId", e => e.Read("JobPlan.View").Create("JobPlan.Edit").Edit("JobPlan.Edit").Delete("JobPlan.Edit")
            .Readable("JobPlanId", "TaskNumber", "Title", "Description", "EstimatedDurationMinutes", "IsActive")
            .Writable("JobPlanId", "TaskNumber", "Title", "Description", "EstimatedDurationMinutes", "IsActive"))
        .Add<JobPlanRequiredSkill>("JobPlanRequiredSkillId", e => e.Read("JobPlan.View").Create("JobPlan.Edit").Edit("JobPlan.Edit").Delete("JobPlan.Edit")
            .Readable("JobPlanId", "SkillId", "MinimumProficiencyLevel", "PlannedHours", "CreatedDate")
            .Writable("JobPlanId", "SkillId", "MinimumProficiencyLevel", "PlannedHours"))
        .Add<JobPlanRequiredMaterial>("JobPlanRequiredMaterialId", e => e.Read("JobPlan.View").Create("JobPlan.Edit").Edit("JobPlan.Edit").Delete("JobPlan.Edit")
            .Readable("JobPlanId", "MaterialItemId", "RequiredQuantity", "UomId", "CreatedDate")
            .Writable("JobPlanId", "MaterialItemId", "RequiredQuantity"))
        // Robust DEC B7 MNT, job plans (SCRUM-1127): the job plan list and head, read only with JobPlan.View as JobPlanPage.List/Head checked; SCRUM-1250: create and update are the model work.job-plan (one writer per table: the catalog writes nothing here)
        .Add<JobPlan>("JobPlanId", e => e.Read("JobPlan.View")
            .Readable("JobPlanNumber", "Title", "Scope", "EstimatedDurationHours", "SafetyRequirements", "EquipmentClassId", "PermitRequired", "LOTORequired", "IsActive", "CreatedDate")
            // SCRUM-1128: the job plan choices of the maintenance plan form ("number - title", active), under MaintenancePlan.Create as MaintenancePlanPage.JobPlanChoices checked
            .ReadFields("MaintenancePlan.Create", "JobPlanNumber", "Title", "IsActive")
            .ReadFields("Reliability.View", "EquipmentClassId", "JobPlanNumber", "Title", "PermitRequired", "LOTORequired", "IsActive")
            .ReadFields("MaintenanceMasterData.View", "EquipmentClassId", "JobPlanNumber", "Title", "IsActive"))
        // Robust DEC B7 MNT (SCRUM-1127): the maintenance plans, for now only the job plan they use and whether they are active: the plan usage count of the job plan list reads them under JobPlan.View;
        // the maintenance plan unit (SCRUM-1128) adds its own fields
        // SCRUM-1250 (ERP round 1): the model work.pm-plan adopts the plans table with write (one writer per table: the catalog writes nothing here; the deactivation is the model's record.delete)
        .Add<MaintenancePlan>("MaintenancePlanId", e => e.Read("MaintenancePlan.View")
            .Readable("JobPlanId", "IsActive")
            .ReadFields("JobPlan.View", "JobPlanId", "IsActive"))
        // B2 PRD (Robust DEC, SCRUM-1076): production targets, outputs and losses, read only with Production.View, the permission the production read operations check.
        // Writes stay on IProductionTargetService and IProductionRunService (outputs post inventory); B3 and the B2 run slices read these through the generic grid and aggregate
        .Add<ProductionTarget>("ProductionTargetId", e => e.Read("Production.View")
            .Readable("TargetDate", "ProductionOrderId", "MaterialItemId", "ProductionWorkCenterId", "ShiftDefinitionId", "TargetQuantity", "UomId", "IsActive", "CreatedDate"))
        .Add<ProductionOutput>("ProductionOutputId", e => e.Read("Production.View")
            .Readable("ProductionRunId", "MaterialItemId", "ProductionBatchId", "Quantity", "UomId", "OutputClassification", "InventoryTransactionId", "EmployeeId", "TransactionDate", "Notes"))
        .Add<ProductionLoss>("ProductionLossId", e => e.Read("Production.View")
            .Readable("ProductionRunId", "Quantity", "UomId", "LossCategory", "EmployeeId", "TransactionDate", "Notes"))
        // Robust DEC B7 MNT, work orders (SCRUM-1129): the work order and its spare usage, read only, with WorkOrder.View, the permission the WorkOrderPage and WorkOrderDetail reads check (and the CMMS dashboard and backlog sources read with);
        // every scalar column of the domain is readable (the reports, calendar and home figures of B3 read them); the writes stay on the work order lifecycle service
        .Add<WorkOrder>("WorkOrderId", e => e.Read("WorkOrder.View")
            .Readable("EquipmentId", "MaintenancePlanId", "DueDate", "SourceWorkRequestId", "WorkOrderNumber", "WorkOrderType", "Priority", "Status", "AssignedTo", "AssignedTeamId", "AssignedEmployeeId",
                "FailureModeCode", "FailureCauseCode", "FailureModeId", "FailureCauseId", "RootCause", "FailureEffect", "IsHseRelated", "DowntimeHours", "ContractorCost", "ContractorName", "StartDate",
                "CompletionDate", "PlannedStart", "PlannedFinish", "Description", "CreatedDate", "IsActive", "OriginatingOrganization", "OriginatingDisciplineId", "OriginatingRequestedById",
                "ResponsibleOrganization", "ResponsibleDisciplineId")
            // SCRUM-1107: the open work order choices of the crew form (number, newest first) under Crew.View, the permission CrewAdmin.WorkOrderChoices checked
            .ReadFields("Crew.View", "WorkOrderNumber", "Status", "IsActive", "CreatedDate")
            .ReadFields("Relationship.View", "EquipmentId")
            .ReadFields("Reliability.View", "EquipmentId", "MaintenancePlanId", "WorkOrderNumber", "WorkOrderType", "Status", "IsActive", "CreatedDate", "DueDate", "StartDate", "CompletionDate", "DowntimeHours"))
        // SCRUM-1250 (ERP round 1): the task check-off, the required skills and the required materials of a work order are steps of the details page (read with WorkOrder.View, written with
        // WorkOrder.Edit, the permission the WorkOrderTask, WorkOrderSkill and WorkOrderMaterial operations checked); the store requisition rows only answer "does a live requisition supply this line"
        .Add<WorkOrderTask>("WorkOrderTaskId", e => e.Read("WorkOrder.View").Create("WorkOrder.Edit").Edit("WorkOrder.Edit")
            .Readable("WorkOrderId", "TaskNumber", "Title", "Description", "IsCompleted", "CompletedBy", "CompletedDate", "CreatedDate")
            // SCRUM-1350: the parent and the texts are written when the tasks of a job plan are copied to a generated work order (entity.createMany); no action changes them afterwards
            .Writable("WorkOrderId", "TaskNumber", "Title", "Description", "IsCompleted", "CompletedBy", "CompletedDate"))
        .Add<RequiredSkill>("RequiredSkillId", e => e.Read("WorkOrder.View").Create("WorkOrder.Edit").Delete("WorkOrder.Edit")
            .Readable("WorkOrderId", "SkillId", "MinimumProficiencyLevel", "PlannedHours", "CreatedDate").Writable("WorkOrderId", "SkillId", "MinimumProficiencyLevel", "PlannedHours", "CreatedDate"))
        .Add<WorkOrderMaterial>("WorkOrderMaterialId", e => e.Read("WorkOrder.View").Create("WorkOrder.Edit").Delete("WorkOrder.Edit")
            .Readable("WorkOrderId", "MaterialItemId", "RequiredQuantity", "UomId", "SupplyCode", "CreatedDate").Writable("WorkOrderId", "MaterialItemId", "RequiredQuantity", "UomId", "CreatedDate"))
        .Add<StoreRequisition>("StoreRequisitionId", e => e.Read("StoreRequisition.View").Readable("Status", "IsActive"))
        .Add<StoreRequisitionLine>("StoreRequisitionLineId", e => e.Read("StoreRequisition.View").Readable("StoreRequisitionId", "WorkOrderMaterialId", "IsActive"))
        .Add<MaintenanceSpareUsage>("MaintenanceSpareUsageId", e => e.Read("WorkOrder.View")
            .Readable("WorkOrderId", "MaterialItemId", "Quantity", "UnitCost", "TotalCost", "ReturnedQuantity", "UsageDate", "Description", "CreatedDate", "IsActive"))
        // Robust DEC B11 DOC (SCRUM-1135): the document tables B3's reports, executive dashboard and home figures read, read only, each with the permission its operations check today
        // (the revision, head, submission, OCR queue and transmittal reads); the writes stay on their services until the B11 write slices
        .Add<DocumentRevision>("RevisionId", e => e.Read("EngineeringDocuments.View")
            .Readable("DocumentId", "RevisionNo", "Status", "IssuedDate", "IsActive")
            // SCRUM-1250 (wave 2, MDR): the revisions a staged document import makes (the chain of a revision to the one that supersedes it is set by the import)
            .Writable("DocumentId", "RevisionNo", "PreviousRevisionNo", "Status", "IssuePurpose", "Comment", "RevisionDate", "IssuedDate", "SupersededRevisionId", "CreatedDate", "IsActive")
            .ReadFields("EngineeringDocuments.Edit", "DocumentId", "RevisionNo", "Status", "IsActive"))   // SCRUM-1135: the revision choices of the document form (EngDocForm.Revisions checked Edit)
        // SCRUM-1250 (wave 2, MDR): the workflow rows (submitted, reviewed, replied) a staged document import writes for each revision it makes; read and written by import profiles only
        .Add<DocumentWorkflow>("WorkflowId", e => e.Read("EngineeringDocuments.View")
            .Readable("DocumentId", "ActionType", "ActionDate")
            .Writable("DocumentId", "FromStatus", "ToStatus", "ActionType", "Comment", "ActionDate", "IsActive"))
        // SCRUM-1250 (wave 2, MDR): the quotation a staged document import adds to the requisition it makes (the vendor is not known yet)
        .Add<MaterialRequisitionQuotation>("MRQId", e => e.Read("MaterialRequisition.View")
            .Readable("MRId", "MRQNumber", "ProcurementPackageId", "VendorName", "QuotedAmount", "QuotationStatus", "ApprovalStatus")
            // SCRUM-1250 (ERP round 1): the quotations of a procurement package, shown on its page to its readers as before
            .ReadFields("ProcurementPackage.View", "MRId", "MRQNumber", "ProcurementPackageId", "VendorName", "QuotedAmount", "QuotationStatus", "ApprovalStatus")
            .Writable("MRQNumber", "MRId", "VendorName", "QuotationStatus", "IsActive", "CreatedDate"))
        .Add<DocumentAttachment>("AttachmentId", e => e.Read("OCRProcessing.View")
            .Readable("AIStatus", "IntakeStage", "IsActive", "FileName", "FileExtension", "UploadDate")
            .ReadFields("TableExtraction.View", "FileName", "FileExtension", "UploadDate", "AIStatus", "IsActive"))   // SCRUM-1132: the attachment list of table extraction (TablePage.Attachments checked TableExtraction.View)
        // Robust DEC B11 table (SCRUM-1132): the review batch of a table extraction and its rows, read only with TableExtraction.View as TablePage.BatchHead/BatchRows checked;
        // confirming, rejecting and linking a row stay on their operations (service rules)
        .Add<TableExtractionBatch>("TableExtractionBatchId", e => e.Read("TableExtraction.View")
            .Readable("SourceAttachmentId", "SourceFileName", "ExtractionMethod", "TotalRows", "CreatedDate"))
        .Add<TableExtractionRow>("TableExtractionRowId", e => e.Read("TableExtraction.View")
            .Readable("TableExtractionBatchId", "TagNumber", "Description", "JunctionBox", "CableNo", "DcsTagNo", "MatchStatus", "MatchedEquipmentId", "ResultInstrumentId"))
        .Add<Transmittal>("TransmittalId", e => e.Read("Transmittal.View")
            .Readable("TransmittalNo", "ProjectId", "Status", "TransmittalDate", "IsActive")
            // SCRUM-1250 (wave 2, E1-b): a staged import creates the transmittal a submission refers to when it does not exist (no create permission: only an import profile writes it)
            .Writable("TransmittalNo", "ProjectId", "From", "To", "Purpose", "Status", "TransmittalDate", "IsActive"))
        // SCRUM-1250 (wave 2, E1-b): the link of a transmittal to a document that a staged import makes (the revision it was sent as); read and written by import profiles only
        .Add<TransmittalItem>("TransmittalItemId", e => e.Read("Transmittal.View")
            .Readable("TransmittalId", "DocumentId", "RevisionNo")
            .Writable("TransmittalId", "DocumentId", "RevisionNo"))
        // B2 PRD (Robust DEC, SCRUM-1072): the BOM items of a production recipe, read with Production.View as Production.RecipeItems checked (the recipe details page filters them by
        // recipe), and added with Production.Edit as Production.AddItem checked (production-recipe-add-item on entity.create, its defaults as transform steps)
        .Add<ProductionRecipeItem>("ProductionRecipeItemId", e => e.Read("Production.View").Create("Production.Edit")
            .Readable("ProductionRecipeId", "SequenceNo", "MaterialCode", "MaterialName", "ItemType", "StandardQuantityPerBase", "Unit", "ScrapAllowancePercent", "IsCritical", "Notes")
            .Writable("ProductionRecipeId", "SequenceNo", "MaterialCode", "MaterialName", "ItemType", "StandardQuantityPerBase", "Unit", "ScrapAllowancePercent", "IsCritical", "Notes"))
        // B2 PRD (Robust DEC, SCRUM-1076): production orders, runs and batches, read only with Production.View, the permission the production read operations check; every scalar
        // column is readable (B3's operations report reads the work center of a run or its order and the quality status of a batch). The lifecycles stay on the order and run services
        .Add<ProductionOrder>("ProductionOrderId", e => e.Read("Production.View")
            .Readable("OrderNumber", "MaterialItemId", "ProductionProductId", "PlannedQuantity", "UomId", "PlannedStartDate", "PlannedFinishDate", "ActualStartDate", "ActualFinishDate", "Status",
                "PreHoldStatus", "ProductionWorkCenterId", "EquipmentId", "ResponsibleEmployeeId", "Notes", "CancellationReason", "HoldReason", "IsActive", "CreatedDate"))
        .Add<ProductionRun>("ProductionRunId", e => e.Read("Production.View")
            .Readable("ProductionOrderId", "RunNumber", "StartDate", "EndDate", "Status", "PreHoldStatus", "ProductionWorkCenterId", "EquipmentId", "OperatorEmployeeId", "ShiftDefinitionId",
                "Notes", "HoldReason", "CancellationReason", "CreatedDate"))
        .Add<ProductionBatch>("ProductionBatchId", e => e.Read("Production.View")
            .Readable("BatchNumber", "ProductionOrderId", "ProductionRunId", "MaterialItemId", "Quantity", "UomId", "ProducedDate", "QualityStatus", "QualityStatusReason",
                "QualityStatusChangedDate", "QualityStatusChangedById", "Notes", "CreatedDate"))
        // B9 WHS (Robust DEC, SCRUM-1063): material requisitions, read only with MaterialRequisition.View, the permission the MaterialRequisition list and detail
        // operations checked. Create, status changes and quotations stay on IMaterialRequisitionOperations until the write and workflow recipe is on main
        .Add<MaterialRequisition>("MRId", e => e.Read("MaterialRequisition.View")
            .Readable("MRNumber", "ProjectId", "ProcurementPackageId", "DisciplineId", "EquipmentTagNumber", "Description", "RequiredDate", "ResponsibleEngineerId", "Status",
                "RelatedDocumentId", "IsActive", "CreatedDate")
            .ReadFields("Relationship.View", "MRNumber", "EquipmentTagNumber")   // SCRUM-1349: the link suggestions and the gap report
            // SCRUM-1250 (wave 2, E1-b): a staged import creates the requisition a document refers to when it does not exist
            .Writable("MRNumber", "ProjectId", "DisciplineId", "Description", "Status", "IsActive", "CreatedDate", "ProcurementPackageId")   // SCRUM-1250 (ERP round 1): the link of a requisition to a package is an entity.update step of the package
            // SCRUM-1171: the requisition choices of pre-procurement and the procurement package edit form (B10, agreed by B9)
            .ReadFields("PreProcurement.View", "MRNumber", "Description", "Status", "IsActive", "ProcurementPackageId")
            .ReadFields("ProcurementPackage.Edit", "MRNumber", "Description", "Status", "IsActive", "ProcurementPackageId")
            // SCRUM-1250 (ERP round 1): the requisitions of a procurement package and their count, shown on its pages to its readers as before
            .ReadFields("ProcurementPackage.View", "MRNumber", "Description", "Status", "RequiredDate", "IsActive", "ProcurementPackageId")
            // B5 PPL (SCRUM-1105, B9 OK): the MR list of a discipline (read with the discipline view right)
            .ReadFields("DisciplineWorkspace.View", "DisciplineId", "ProjectId", "MRNumber", "Status")
            // SCRUM-1081 (B4 COR; B9 agrees): the requisition choices of the letter compose and register-incoming forms (LetterCompose.Requisitions checked Correspondence.Create)
            .ReadFields("Correspondence.Create", "MRNumber", "CreatedDate"))
        // Robust DEC B4 COR, cartable (SCRUM-1075): a personal routing rule belongs to its owner (OwnerUserId): the owner alone reads, switches and deletes it, with no bypass and no
        // permission. The list and the save stay operations. Reminders, contact groups and delegations are models that adopt their tables (SCRUM-1080)
        .Add<LetterRoutingRule>("LetterRoutingRuleId", e => e.Owner("OwnerUserId").Readable("Name", "IsActive").Writable("IsActive"))
        // Robust DEC B4 COR (SCRUM-1081): correspondent parties, read with Correspondence.Create as the LetterCompose.Parties operation checked; the party choices of the compose and
        // contact group forms. Read only; party writes stay where they are
        .Add<CorrespondentParty>("CorrespondentPartyId", e => e.Read("Correspondence.Create").Readable("Name", "IsActive"))
        // Robust DEC B4 COR (SCRUM-1079): letters, read with Correspondence.View (the letter pages' permission) through the rule of LetterVisibility / LetterAccessRules.CanView
        // (SCRUM-1182): the author, an approver at any status, and after sending (not a pre-send status) a Public/Internal letter or one the user receives or is referred;
        // Correspondence.Approve (and SystemAdmin) reads every letter. Read only: the lifecycle, compose and numbering stay operations (U5, U6). The fields the lists and B3's reports read
        .Add<Letter>("LetterId", e => e.Read("Correspondence.View")
            .Rows(s => s
                .Owner("RegisteredById")
                .Member<LetterApprovalStep>("LetterId", "LetterId", "ApproverUserId", EntityUserKey.UserId)
                .All(g => g.Where("""{ "Status": { "notIn": ["Draft", "PendingApproval", "ReturnedForRevision", "Approved", "Rejected"] } }""")
                    .Any(a => a.Where("""{ "ConfidentialityLevel": { "in": ["Public", "Internal"] } }""")
                        .Member<LetterReferral>("LetterId", "LetterId", "ReferredToEmployeeId")
                        .Member<LetterRecipient>("LetterId", "LetterId", "EmployeeId")))
                .Bypass("Correspondence.Approve"))
            .Readable("LetterNumber", "LetterType", "LetterDate", "Subject", "Status", "ConfidentialityLevel", "Priority", "Sender", "ProjectId", "DisciplineId", "ParentLetterId",
                "ResponseRequired", "ResponseDueDate", "IsActive"))
        // Robust DEC B10 PUR (SCRUM-1052): purchase orders, read only with PurchaseOrder.View, the permission the PurchaseOrder list and detail operations checked; the fields the list
        // and detail show and the procurement reports read (B3). Create, approval, issue and lines stay on the PurchaseOrder operations (lifecycle, recipe step 6)
        .Add<PurchaseOrder>("PoId", e => e.Read("PurchaseOrder.View")
            .Readable("PoNumber", "ProjectId", "VendorId", "ContractId", "Description", "Value", "Currency", "Status", "IsActive", "CreatedDate")
            .ReadFields("Relationship.View", "PoNumber")   // SCRUM-1349: the link suggestions and the gap report
            // SCRUM-1250 (wave 2, E1-b): a staged import creates the purchase order a document refers to when it does not exist
            .Writable("PoNumber", "ProjectId", "VendorId", "Status", "IsActive", "CreatedDate")
            .ReadFields("IRN.Create", "PoNumber", "VendorId", "Status", "IsActive"))   // SCRUM-1250 (ERP round 1): the issued orders a new IRN chooses from (source irn-purchase-orders; the operation Irn.PurchaseOrders read them with IRN.Create)
        // Robust DEC B10 PUR (SCRUM-1055): procurement packages and their approval history, read only with ProcurementPackage.View, the permission the ProcurementPackage list, detail
        // and approvals operations checked; the fields the list, detail and history show and the procurement report reads (B3). Create, stages, links and closeout stay on the operations
        .Add<ProcurementPackage>("ProcurementPackageId", e => e.Read("ProcurementPackage.View")
            .Readable("PackageNumber", "ProjectId", "DisciplineId", "Title", "Stage", "Status", "IsActive", "CreatedDate"))
        .Add<ProcurementApproval>("ProcurementApprovalId", e => e.Read("ProcurementPackage.View")
            .Readable("ProcurementPackageId", "ApproverName", "Decision", "Comment", "ApprovalDate"))
        // Robust DEC B10 PUR (SCRUM-1057): contracts, their notices to proceed and their documents, read only with Contracts.View, the permission the ContractPage list, head,
        // NTP and document operations checked; the fields those screens show and the reports read (B3). The lifecycle (review, approve, sign, NTP issue, terminate) stays on the operations
        .Add<Contract>("ContractId", e => e.Read("Contracts.View")
            .Readable("ContractNo", "ProjectId", "VendorId", "ScopeOfWork", "ContractValue", "Currency", "StartDate", "EndDate", "Status", "RequiresInspection", "IsActive", "CreatedDate")
            .ReadFields("Vendors.View", "VendorId"))   // SCRUM-1051 (B10): the contract count of the vendor list and details, shown to Vendors.View users before (parity)
        .Add<ContractNTP>("ContractNTPId", e => e.Read("Contracts.View")
            .Readable("ContractId", "NTPNumber", "IssuedDate", "EffectiveStartDate", "Status"))
        // SCRUM-1250 (ERP round 1): a contract document is added by the action contract-add-document (entity.create under Contracts.Edit, the permission the operation asked)
        .Add<ContractDocument>("DocumentId", e => e.Read("Contracts.View").Create("Contracts.Edit")
            .Readable("ContractId", "DocumentNo", "Title", "DocumentType", "ClauseReference", "Status", "CreatedDate")
            .Writable("ContractId", "ProjectId", "DocumentKind", "DocumentNo", "Title", "DocumentType", "ClauseReference", "Status"))
        // Robust DEC B10 PUR (SCRUM-1056): tenders, their invited vendors, bids and bid evaluations, read only with Tender.View, the permission the TenderPage and TenderDetails
        // reads checked; the fields those screens and the procurement reports (B3) read. Requirements texts, submission references and the awarding employee stay unreadable.
        // Award, invitations, clarifications and negotiation stay on the operations (E7)
        .Add<Tender>("TenderId", e => e.Read("Tender.View")
            .Readable("TenderNumber", "ProcurementPackageId", "Title", "IssueDate", "ResponseDeadline", "RequiresVendorQualification", "Status", "AwardedBidId", "AwardedDate", "ContractId", "IsActive")
            // SCRUM-1250 (ERP round 1): the tenders of a procurement package, shown on its page to its readers as before
            .ReadFields("ProcurementPackage.View", "TenderNumber", "ProcurementPackageId", "Title", "Status", "AwardedBidId", "AwardedDate", "ContractId"))
        .Add<TenderInvitedVendor>("TenderInvitedVendorId", e => e.Read("Tender.View")
            .Readable("TenderId", "VendorId", "InvitedDate", "QualificationConfirmed", "IsActive"))
        .Add<Bid>("BidId", e => e.Read("Tender.View")
            .Readable("BidNumber", "TenderId", "VendorId", "SubmittedDate", "OriginalValue", "Currency", "NegotiatedValue", "FinalValue", "Status", "IsActive")
            .ReadFields("ProcurementPackage.View", "BidNumber"))   // SCRUM-1250 (ERP round 1): the awarded bid of a tender on the package page
        .Add<BidEvaluation>("BidEvaluationId", e => e.Read("Tender.View")
            .Readable("BidId", "EvaluationType", "DisciplineRole", "Decision", "EvaluationDate", "IsActive"))
        // Robust DEC B2 PRD (SCRUM-1078, B7 confirmed): shift definitions, read only with Production.View, the permission Production.ShiftChoices checked; only production reads them
        .Add<ShiftDefinition>("ShiftDefinitionId", e => e.Read("Production.View").Readable("Code", "Name", "IsActive"))
        // Robust DEC B2 PRD (SCRUM-1076): the event log of production orders and runs, read only with Production.View (the permission Production.RunEvents checked); the lifecycle services write it
        .Add<ProductionEvent>("ProductionEventId", e => e.Read("Production.View").Readable("ProductionOrderId", "ProductionRunId", "EventType", "EventDate", "EmployeeId", "Details"))
        // Robust DEC B2 PRD (SCRUM-1076): the material inputs of a production run, read only with Production.View (the permission Production.RunInputs checked); the run service writes and posts them
        .Add<ProductionInput>("ProductionInputId", e => e.Read("Production.View")
            .Readable("ProductionRunId", "MaterialItemId", "Quantity", "UomId", "SourceProductionBatchId", "InventoryTransactionId", "EmployeeId", "TransactionDate", "Notes"))
        // Robust DEC B9 WHS (SCRUM-1065): the staged MRS import batches and their rows, read only with MrsImport.View, the permission the MrsImport Batches, Batch and Rows operations checked;
        // upload, commit and reject stay on the operations (they create materials, stock and inventory transactions)
        .Add<MrsImportBatch>("MrsImportBatchId", e => e.Read("MrsImport.View").Readable("SourceFileName", "SourceSheet", "Status", "TotalRows", "ImportDate"))
        .Add<MrsImportRow>("MrsImportRowId", e => e.Read("MrsImport.View")
            .Readable("MrsImportRowId", "MrsImportBatchId", "RawMrsNo", "RawItemCode", "RawSupplier", "RawPoNo", "RawDescription", "RawUom", "RawQtyReceived", "RawQtyIssued", "RawInventory", "RawDateReceived",
                "ResolvedWarehouseCode", "MatchStatus", "MatchedMaterialItemId", "ReviewStatus", "ErrorMessage"))
        // Robust DEC B9 WHS (SCRUM-1069): the reference lists of the part catalogue request form, read only and without a read permission, as the PcForm Sections, Families,
        // Currencies, StockGrades, PlanningMethods, TypeDesignations, TechnicalClasses, Manufacturers and Suppliers operations checked none; only the fields the choices read
        .Add<PartCatalogueSection>("SectionId", e => e.Readable("Code", "SortOrder", "IsActive", "NameFa", "RequiresSparePartsReview", "RoutingNeedsConfirmation")   // SCRUM-1070: the last three for the admin sections grid (its data source checks PartCatalogue.Admin)
            .Edit("PartCatalogue.Admin").Writable("RequiresSparePartsReview", "IsActive"))   // SCRUM-1070 slice 2: the admin "set section" (RoutingNeedsConfirmation is cleared by a transform)
        .Add<PartCatalogueProductFamily>("ProductFamilyId", e => e.Readable("Code", "Description", "IsActive"))
        .Add<PartCatalogueCurrency>("CurrencyId", e => e.Readable("Code", "SortOrder", "IsActive"))
        .Add<PartCatalogueStockGrade>("StockGradeId", e => e.Readable("Grade", "Description", "IsActive"))
        .Add<PartCataloguePlanningMethod>("PlanningMethodId", e => e.Readable("Code", "IsActive"))
        .Add<PartCatalogueTypeDesignation>("TypeDesignationId", e => e.Readable("Code", "SortOrder", "IsActive"))
        .Add<PartCatalogueTechnicalClass>("TechnicalClassId", e => e.Readable("Code", "Description", "IsActive"))
        .Add<PartCatalogueManufacturer>("ManufacturerId", e => e.Readable("Name", "IsLocal", "IsWrong", "IsActive"))
        .Add<PartCatalogueSupplier>("SupplierId", e => e.Readable("Name", "IsActive"))
        // B2 PRD (Robust DEC, SCRUM-1072): production recipes, list and head with Production.View and create with Production.Create, the permissions the recipe operations checked
        .Add<ProductionRecipe>("ProductionRecipeId", e => e.Read("Production.View").Create("Production.Create")
            .Readable("Code", "Name", "ProductionProductId", "ProductCode", "ProductName", "VersionNumber", "ManufacturingMode", "BaseOutputQuantity", "BaseOutputUnit", "IsActive", "Notes")
            .Writable("Code", "Name", "ProductionProductId", "ProductCode", "ProductName", "VersionNumber", "ManufacturingMode", "BaseOutputQuantity", "BaseOutputUnit", "Notes"))
        // Robust DEC B9 WHS (SCRUM-1070): the part catalogue admin grids and choices, read under PartCatalogue.Admin as the PartCatalogueAdmin operations checked
        .Add<PartCatalogueWorkflowStep>("WorkflowStepId", e => e.Read("PartCatalogue.Admin")
            .Readable("StepKey", "StepOrder", "NameEn", "NameFa", "Kind", "ApproverSource", "ConditionKey", "IsActive", "NeedsConfirmation")
            .Edit("PartCatalogue.Admin").Writable("StepOrder", "IsActive", "ConditionKey"))
        .Add<PartCatalogueCommodityGroup>("CommodityGroupId", e => e.Read("PartCatalogue.Admin").Readable("Code", "Description", "IsActive"))
        .Add<PartCatalogueCommodityGroupChild>("CommodityGroupChildId", e => e.Read("PartCatalogue.Admin").Create("PartCatalogue.Admin").Delete("PartCatalogue.Admin")
            .Readable("ParentGroupId", "ChildGroupId", "NeedsConfirmation").Writable("ParentGroupId", "ChildGroupId"))
        // Robust DEC B9 WHS (SCRUM-1070 slice 2): the section commodity group maps and the step approvers of the admin page, written under PartCatalogue.Admin as the PartCatalogueAdmin commands checked
        .Add<PartCatalogueSectionCommodityGroup>("SectionCommodityGroupId", e => e.Read("PartCatalogue.Admin").Create("PartCatalogue.Admin").Delete("PartCatalogue.Admin")
            .Readable("SectionId", "CommodityGroupId", "NeedsConfirmation").Writable("SectionId", "CommodityGroupId"))
        .Add<PartCatalogueApproverAssignment>("ApproverAssignmentId", e => e.Read("PartCatalogue.Admin").Delete("PartCatalogue.Admin")
            .Readable("StepKey", "EmployeeId", "IsActive").Writable("IsActive"));
}
