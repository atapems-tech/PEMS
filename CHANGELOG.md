# Changelog

All notable changes to PEMS, newest first. From version 2027.1.0 on, the changes of a release are collected from the commit
subjects since the last tag, grouped by issue (`python tools/release/changes.py`, guideline chapter 17); nobody writes them here by hand.
The entries below are older than the first version: by date and theme, the oldest from the git history (initial import 2026-09-05).

## 2026-12-24 - SCRUM-1382: flags instead of names, causes instead of patches (hamid)

### Added

- SCRUM-1382: guideline 10 section 0.2e: an engine reads a flag or condition of the definition, never its name; a limitation is fixed at its cause.

## 2026-12-24 - SCRUM-1378: less code, efficient, as simple as possible (hamid)

### Added

- SCRUM-1378: guideline 10 section 0.2d and `tools/module-guard/simple.py`; the module guard is red for a new file that is not simple and for a change that leaves the edited code less simple in sum.

## 2026-12-24 - SCRUM-1371: every edit improves the file, stored file audit (hamid)

### Added

- SCRUM-1371: `tools/module-guard/file_audit.py` and the list of all product files in `docs/audits/files/` (ok, clean, fix); the module guard keeps ok files ok; guideline 10 section 0.2c and AGENTS.md hold the rule.

## 2026-12-24 - SCRUM-1369: the rule for main: every code line is generic, nothing goes backward (hamid)

### Changed

- SCRUM-1369: guideline 10 section 0.2b holds the rule; the module code lock v7 judges the direction of each module, refuses a new file that names a module outside the generic folders, holds the accepted pages (only their definition may stand in code, `PEMS.Web/AcceptedPages/`), and runs for `main` only.

## 2026-12-09 - SCRUM-1238: record actions converted to conventions (hamid)

### Removed

- SCRUM-1238: 345 record create/edit/update/toggle/delete action files that the conventional record actions (SCRUM-1236) reproduce; 47 more keep only what differs (`"kind": "convention"`: redirectBack, confirm, deny, a permission, the `erm-report-line` unique rule). Action files 1,269 -> 924. The success text of a create now names the record type ("{title} saved." / "{title} ثبت شد."); edits say "Saved.".

## 2026-12-09 - SCRUM-1236: conventional record actions (hamid)

### Added

- SCRUM-1236: the actions `{recordType}-create|edit|update|toggle|delete` that a form or page uses are derived from the record type and its form when no action is stored (map = the form's record fields, success text, list page); a stored action of `"kind": "convention"` keeps only what differs. The System seeder retires shipped record actions that are no longer in the package, uncustomized and covered by the convention.

## 2026-12-09 - SCRUM-766: final cutover, slice 1: dead view models, helpers and DTOs removed (hamid)

### Removed

- SCRUM-766: types nothing references since the views were retired: the Admin area models, the part-catalogue page view models, the RCM strategy view models, DashboardViewModel, LetterStatusBadge, WorkOrderStages, IncomingRegisterRequest, seven empty stub models, ten unused Application DTO files and four unused records. No view, controller or handler is removed.

## 2026-12-08 - SCRUM-1070: part catalogue diagnosis requester choices on entity-options (hamid)

### Changed

- SCRUM-1070 (Robust DEC B9): `pc-admin-employee-choices` is `entity-options` over Employee under PartCatalogue.Admin (active, by last then first name, "{PersonnelCode} - {FirstName} {LastName}"), as PartCatalogueAdmin.EmployeeChoices listed them; the operation is removed and PartCatalogueAdminOperations no longer takes the database context. Employee FirstName, LastName, PersonnelCode and IsActive are granted to PartCatalogue.Admin.

## 2026-12-04 - SCRUM-1051: Robust DEC B10, the vendor list and details on the entity grid (hamid)

### Changed

- SCRUM-1051: `vendors-grid` and `vendor-detail` read the Vendor registration with the generic `entity` provider (permission Vendors.View, as `Vendor.List` and `Vendor.Detail` checked) instead of the operations. The list keeps the order by name and the 2000-row cap. The counts `contracts`, `vdrItems` (every item, as before) and `overdueVdrItems` (not closed, planned before now, never submitted) are grid `counts`. Vendor makes its risk and qualification fields readable. Parity grants for Vendors.View: Contract `VendorId`, VDRItem `VendorId`, `WorkflowStatus` and `PlannedFirstIssueDate` (now readable), VDRSubmission `VDRItemId` (B11 agrees). On the vendor details page three record keys follow the row: `qualificationEffectiveDate`, `qualificationExpiryDate`, `qualificationEvidenceReference`. The qualification history and the two writes stay on their operations for now.

## 2026-12-08 - SCRUM-1067: part catalogue report section filter on the entity grid (hamid)

### Changed

- SCRUM-1067 (Robust DEC B9): the section filter of the part catalogue report reads the generic `entity` grid; PartCatalogueReport.Sections and the uncalled `pc-report-sections` removed.

## 2026-12-08 - SCRUM-1070: part catalogue admin commands on the generic entity writes (hamid)

### Changed

- SCRUM-1070 (Robust DEC B9): set section, update step, add/remove section commodity group, add/remove group 2 map and remove approver run on `entity.update` / `entity.create` / `entity.delete` under PartCatalogue.Admin with deny, unique and copyFrom checks; seven PartCatalogueAdmin commands removed.

## 2026-12-08 - SCRUM-1069: part catalogue request list section filter on the entity grid (hamid)

### Changed

- SCRUM-1069 (Robust DEC B9): the section filter of the part catalogue request list reads the generic `entity` grid; PartCatalogueRequest.SectionChoices and the uncalled `pc-request-sections` removed.

## 2026-12-08 - SCRUM-1189: an operator object inside a where is not a text (hamid)

### Fixed

- SCRUM-1189: the bilingual text check (`FileDefinitionStore.CheckTexts` at start-up and `tools/module-guard/guard.py` in CI) read an operator object of a fixed `where` such as `{ "ne": "Closed" }` or `{ "lt": "$now" }` as a one-language text, because `ne`, `lt` and `eq` look like language codes, so such a definition was refused. Nothing whose pointer contains `/where/` is a text now (entries, operator objects, the conditions of a `none` test). Guard self-test added (it fails without the fix). B7's `notIn` workaround stays as it is. Engine change.

## 2026-12-08 - SCRUM-1177: dates, today() and addDays in the database form of an expression (hamid)

### Changed

- SCRUM-1177 (Robust DEC B9, engine turn): `CompiledExpression.ToLinq` translates date fields (their day), date comparisons and ordering, `today()` (a constant of the query) and `addDays(date, n)` with a whole number of days, so a `$expr` filter or a sortable computed column may compare dates with today (`NextDueDate <= addDays(today(), 30)`). The expression engine itself, its browser twin and the shared cases are unchanged.

## 2026-12-08 - SCRUM-1038: the development pattern is renamed Robust Flexible DEC (hamid)

### Changed

- SCRUM-1038: the owner renamed the one development pattern (Data -> Engines -> Components with the ladder Use -> Extend -> Create) from Robust DEC to **Robust Flexible DEC**. AGENTS.md, the guidelines, the how-to, the PR template and the PEMS skills use the new name, and the PR line is now `Robust Flexible DEC: layer = ...`. Older code comments, CHANGELOG entries, plan rows and the audit snapshot keep the old name.

## 2026-12-04 - SCRUM-1081, SCRUM-1079: Robust DEC B4, the last letter choice lists on the generic entity providers (hamid)

### Changed

- SCRUM-1081: three letter compose choice lists now use `entity-options`, with the same rows and order as before:
  - contact groups: the user's own active groups and the shared ones, shared first, then by name. The LetterContactGroup row scope already reads exactly these.
  - templates: active, ordered by name. A read grant on Correspondence.Create keeps the old check.
  - requisitions: the newest 200 by creation date, labelled with the MR number. A read grant on Correspondence.Create keeps the old check; B9 agrees.
- SCRUM-1079: the project and discipline filters of the letters list now use the `entity` grid: active rows, ordered by name.
  - Project reads have no permission of their own.
  - Discipline gets a read grant on Correspondence.View, the permission the old operation checked; B5 agrees.
- SCRUM-1077: the `letter-departments` grid, which no page uses, now reads active departments by name from the `entity` grid. The Correspondence.View grant on Department covers it.

### Removed

- The operations LetterCompose.Templates, LetterCompose.Requisitions, LetterPage.Projects, LetterPage.Disciplines and LetterDetail.Departments.
  - LetterPagesOperations no longer takes the database context.
  - Cartable.Groups stays: the group list and the compose save use it.

## 2026-12-04 - SCRUM-1130: the DCC documents waiting for issue run on the entity grid with a 10-row limit (hamid)

### Changed

- SCRUM-1130 (Robust DEC B11 dcc): the DCC page reads its "documents waiting for issue" list (the 10 most recently modified approved documents) through the entity grid with a 10-row limit, under a DCC.View read grant on EngineeringDocument. DocumentPage.DccPendingIssue is removed.

## 2026-12-04 - SCRUM-1070: part catalogue admin grids on the generic entity grid (hamid)

### Changed

- SCRUM-1070 (Robust DEC B9): the part catalogue admin sections, workflow steps and group 2 map grids and the diagnosis page's commodity group choices read the generic `entity` grid under PartCatalogue.Admin; three part catalogue tables registered read only under that permission; PartCatalogueAdmin.Sections, Steps, Group2Maps, CommodityGroupChoices and the uncalled SectionChoices (with `pc-admin-section-choices`) removed.

## 2026-12-04 - SCRUM-1129: Robust DEC B7, the work order review findings on the entity grid (hamid)

### Changed

- SCRUM-1129: `work-order-findings` is an `entity` grid over `WorkOrderDisciplineFinding` (newest response first) with the discipline name as a lookup. The work order details page filters it by `workOrderId` and reads `cycleNumber`, `failureModeCode` and `failureCauseCode`. `WorkOrderDisciplineFinding` is registered read only under `WorkOrder.View`, the permission `WorkOrderDetail.Findings` checked; the discipline name is already granted to it (SCRUM-1129).

### Removed

- SCRUM-1129: `WorkOrderDetail.Findings` and its `WorkOrderFindingRow`.

## 2026-12-04 - SCRUM-1129: Robust DEC B7, the work order labor grid on the entity provider (hamid)

### Changed

- SCRUM-1129: `work-order-labor` is an `entity` grid over `WorkOrderLabor` (active entries, newest work date first) with the employee ("First Last") and the team as lookups. The work order details page filters it by `workOrderId`, keys it by `workOrderLaborId`, and reads the cost column as `laborCost`. `WorkOrderLabor` is registered read only under `WorkOrder.View`, the permission `WorkOrderDetail.Labor` checked.

### Removed

- SCRUM-1129: `WorkOrderDetail.Labor` and its `WorkOrderLaborRow`.

## 2026-12-04 - SCRUM-1051: Robust DEC B10, a count's path or none test under a read grant (hamid)

### Changed

- SCRUM-1051: under a read grant, a grid count whose `where` has a one-step path (`Crew.IsActive`) or a `none` test (`Submissions: { none: true }`) now counts when the reader may read what it goes through: the key is in the grant and the related entity's own rights (its full read or its grant) cover the fields it reads (for `none`, its conditions and the related rows' key back), and the related entity has no row scope. This is the rule of a related label (SCRUM-1177, B9). Anything else still leaves the column empty. `EntityFilters.ListOf` is internal for this check. Tests: the Crew count cases under a grant, and `A_count_with_a_none_test_runs_under_the_related_grants_when_they_cover_it` (the vendor overdue VDR items for a Vendors.View reader). Engine change under the dec-sweep lock.

## 2026-12-04 - SCRUM-1051: Robust DEC B10 engine turn, the where of a grid count in the shared filter grammar (hamid)

### Changed

- SCRUM-1051: the `where` of a grid `counts` entry takes the grammar of the grid `where` (`EntityFilters`): operators (`ne`, `lt`, `in`, `notIn` ...), `none` on a list navigation, `$now`, `$user.*`, a path to a parent and `$expr`. A plain value stays equality, as before. It is checked at load by `EntityFilters.Validate` (pointer `/counts/<i>/where/<name>`; no `param:`) and read under the related entity's rights: a field outside the user's read grant, a path or a `none` test under a grant leaves the column empty. Test `A_count_where_takes_operators_a_parent_path_and_the_signed_in_user`; how-to row added. Engine change under the dec-sweep lock (B5 -> B10).

## 2026-12-04 - SCRUM-1129: Robust DEC B7, the work order failure cause choices on entity-options (hamid)

### Changed

- SCRUM-1129: `work-order-failure-cause-options-opts` (the completion forms of a work order) is an `entity-options` source over `FailureCause`: value `Code`, label "code - name", active, by display order and name. `FailureCause` makes `DisplayOrder` readable and grants `Code`, `Name`, `DisplayOrder` and `IsActive` to `WorkOrder.View` (B8 agrees), the permission `WorkOrderDetail.FailureCauseOptions` checked.

### Removed

- SCRUM-1129: `WorkOrderDetail.FailureCauseOptions` and the unused grid source `work-order-failure-cause-options`.

## 2026-12-04 - SCRUM-1058: Robust DEC B9, the inventory ledger on the entity grid (hamid)

### Changed

- SCRUM-1058: `inventory-ledger` is an `entity` grid over `InventoryTransaction`, newest first and capped at the 50 rows the operation returned, with the material, warehouse and employee lookups and the computed `reference` and `reasonShown` columns. The page filters by warehouse, by exact transaction type with the optional `opt:` filter, and by a date `range`. Employee gains `.ReadFields("MaterialItem.View", "FirstName", "LastName")` (B5 agreed).

### Removed

- SCRUM-1058: the `Inventory.Ledger` operation.

## 2026-12-04 - SCRUM-1177: Robust DEC B9, the optional grid url filter `opt:` (hamid)

### Added

- SCRUM-1177: a grid url filter `f.x=opt:value` is an equality when the value is given and no filter when it is blank (a select left empty). `eq:`, `ne:` and `in:` keep their meaning for blank values, so detail pages filtered by `eq:{{params.id}}` never widen to every row.

## 2026-12-04 - SCRUM-1129: Robust DEC B7, the work order discipline, skill and material choices on entity-options (hamid)

### Changed

- SCRUM-1129: `work-order-discipline-options-opts` (Discipline, name, active, by name), `work-order-skill-options-opts` (Skill, name, active, by name) and `work-order-material-item-options-opts` (MaterialItem, "code - description", active stock items, by code) are `entity-options` sources. Discipline and Skill grant `Name` and `IsActive`, and MaterialItem grants `MaterialCode`, `Description`, `IsStockItem` and `IsActive`, to `WorkOrder.View` (B5 and B9 agree), the permission the WorkOrderDetail operations checked.

### Removed

- SCRUM-1129: `WorkOrderDetail.DisciplineOptions`, `SkillOptions` and `MaterialItemOptions`, and the unused grid sources `work-order-discipline-options`, `work-order-skill-options` and `work-order-material-item-options`.

## 2026-12-04 - SCRUM-1105: Robust DEC B5, the discipline workspace MR list on the entity grid (hamid)

### Changed

- SCRUM-1105: `dw-mrs` (the MR list of the discipline workspace) reads `MaterialRequisition` through the entity grid: the first 50 requisitions of the discipline (`param:disciplineId`) and, when one is chosen, of the project (`param:projectId?`), as the service took them (`limit: 50`, in key order). The page passes `f.disciplineId`.
- Catalog: `MaterialRequisition` reads DisciplineId, ProjectId, MRNumber and Status for `DisciplineWorkspace.View` (B9 agreed), the permission the operation checked.
- The `DisciplineWorkspace.Mrs` operation and the `DisciplineMrRow` record are removed. The workspace keeps only Summary and VdrItems on operations (gap on SCRUM-1153).

## 2026-12-04 - SCRUM-1132: the table extraction attachment list runs on the entity grid with a 2000-row limit (hamid)

### Changed

- SCRUM-1132 (Robust DEC B11 table): the attachment list of the table extraction page reads DocumentAttachment through the entity grid. It shows the active files, newest first, up to 2000 (the old cap), with "No AI" for PDF files only as a computed column. A read grant covers TableExtraction.View, and TablePage.Attachments is removed.

## 2026-12-04 - SCRUM-1058: Robust DEC B9, the inventory dashboard grids keep their row caps (hamid)

### Fixed

- SCRUM-1058: `inventory-low-stock` and `inventory-recent-transactions` take the entity grid `limit` (10 and 50 rows, the caps the removed operations really applied: the ledger service turned the requested 15 into its default page of 50), so the dashboard no longer pages past them.

## 2026-12-04 - SCRUM-1105: Robust DEC B5, the discipline workspace documents list on the entity grid (hamid)

### Changed

- SCRUM-1105: `dw-documents` (the documents list of the discipline workspace) reads `EngineeringDocument` through the entity grid: the 50 newest active documents of the discipline (`param:disciplineId`) and, when one is chosen, of the project (`param:projectId?`), as the service took them (`limit: 50`, newest first). The page passes `f.disciplineId`.
- Catalog: `EngineeringDocument` reads DisciplineId, ProjectId, DocumentNo, Title, Status, IsActive and CreatedDate for `DisciplineWorkspace.View` (B11 agreed), the permission the operation checked.
- The `DisciplineWorkspace.Documents` operation and the `DisciplineDocumentRow` record are removed.

## 2026-12-04 - SCRUM-1125: Robust DEC B7, the permit status history on the entity grid (hamid)

### Changed

- SCRUM-1125: `permit-status-history` is an `entity` grid over `PermitStatusHistory` (newest first) with who changed it as an `Employee` lookup ("First Last"). The permit details page filters it by `permitId` and keys the rows by `permitStatusHistoryId`. `PermitStatusHistory` is registered read only under `Permit.View`, and `Employee` grants `FirstName` and `LastName` to `Permit.View` (B5 agrees), the permission `PermitDetails.StatusHistory` checked.

### Removed

- SCRUM-1125: `PermitDetails.StatusHistory` and its `PermitStatusHistoryRow`.

## 2026-12-04 - SCRUM-1105: Robust DEC B5 engine turn, an optional page parameter in a fixed where (hamid)

### Added

- SCRUM-1105: `"param:<name>?"`, an optional parameter in the fixed `where` of an `entity` grid or `entity-options` (next to B11's `param:<name>`, SCRUM-1191). When the request gives it, it binds the same way. When it is missing or blank, only the condition that holds it is dropped: the entry, the operator, or the whole `in`/`notIn` list; an operator object left empty drops in turn. A required parameter next to it still reads no row when missing. A row rule refuses it, as it refuses `param:`.
- Tests: `An_optional_parameter_binds_when_given_and_drops_only_its_condition_when_missing` (given, missing, blank, a required one failing closed, the smallest condition, the name, the grid check and the row-rule refusal). The how-to lists both parameter forms.

## 2026-12-04 - SCRUM-1069: Robust DEC B9, the choice lists of the part catalogue request form on entity-options (hamid)

### Changed

- SCRUM-1069: ten choice lists of `pc-request-edit` (sections, product families, units, currencies, stock grades, planning methods, type designations, technical classes, manufacturers, suppliers) are `entity-options` with the same labels, order and active filter; technical classes, manufacturers and suppliers keep the old 50-row cap. The nine part catalogue reference tables are registered read only without a read permission (the operations checked none), with only the fields the choices read.

### Removed

- SCRUM-1069: the ten unused `pc-form-*` grid twins of those lists, the `PcForm.Sections`, `Families`, `Units`, `Currencies`, `StockGrades`, `PlanningMethods`, `TypeDesignations`, `TechnicalClasses`, `Manufacturers` and `Suppliers` operations, and the uncalled `PcForm.AddNote`.

## 2026-12-04 - SCRUM-1081: Robust DEC B4, the compose employee list keeps its 3000-row cap (hamid)

### Fixed

- SCRUM-1081: `letter-compose-employees-opts` sets `limit: 3000`, the cap the LetterCompose.Employees operation had. Since PR 1080 it had used the entity-options default of 2000. The engine allows up to 5000 since PR 1088 (B2).

## 2026-12-04 - SCRUM-1056: Robust DEC B10, the bid form vendor choice on entity-options (hamid)

### Changed

- The vendor choice of the bid form (`tender-invited-vendor-options`) reads the active invited vendors of the tender through `entity-options` over `TenderInvitedVendor`, labelled `"{Vendor.Name}"`, with the tender from the request (`"TenderId": "param:tenderId"`); `Tender.View` stays on the data source.

## 2026-12-04 - SCRUM-1105: Robust DEC B5, the discipline workspace equipment list on the entity grid (hamid)

### Changed

- SCRUM-1105: `dw-equipment` (the equipment list of the discipline workspace) reads `Equipment` through the entity grid: active equipment of the discipline (and project, when one is chosen), by tag. The page passes `f.disciplineId`.
- Catalog: `Equipment` reads DisciplineId, ProjectId, TagNumber, Name and IsActive for `DisciplineWorkspace.View` (the coordinator agreed for B6), the permission the operation checked.
- The `DisciplineWorkspace.Equipment` operation and the `DisciplineEquipmentRow` record are removed.

## 2026-12-04 - SCRUM-1054: Robust DEC B10, pre-procurement choice lists on entity-options with the label template (hamid)

### Changed

- The project, discipline and draft requisition choices of the pre-procurement decision form read through `entity-options` with `permission: PreProcurement.View`: `"{ProjectCode} - {ProjectName}"` ordered by code, `"{Code} - {Name}"` ordered by code (PreProcurement.View grant on Discipline), and `"{MRNumber} - {Description}"` for draft, active requisitions, newest first, at most 200 (PreProcurement.View grant on MaterialRequisition).
## 2026-12-04 - SCRUM-1132: the table extraction review batch and rows run on the entity grid (hamid)

### Changed

- SCRUM-1132 (Robust DEC B11 table): the table extraction review page reads its batch head and rows through the entity grid. TableExtractionBatch and TableExtractionRow are registered read only under TableExtraction.View.
  - The head's five match-status figures are related counts.
  - The rows keep their order (open first, then by tag), the `-` tag, the `#id` instrument and the confirm and link conditions as computed columns, with the matched equipment's tag as a lookup (a read grant on Equipment).
  - TablePage.BatchHead and BatchRows are removed.

## 2026-12-04 - SCRUM-1135: the revision choices of the engineering document form run on entity-options with param:documentId (hamid)

### Changed

- SCRUM-1135 (Robust DEC B11 DOC): the revision choice of the engineering document upload form (`eng-doc-form-revisions-opts`) reads DocumentRevision through entity-options. It lists the active revisions of the form's document (`param:documentId`, SCRUM-1191), newest first, under `EngineeringDocuments.Edit`, which a new read grant on DocumentRevision covers.

## 2026-12-04 - SCRUM-1126: Robust DEC B7, the MOC project choices on the generic providers (hamid)

### Changed

- SCRUM-1126: `moc-projects` (the MOC raise and contract create forms) is an `entity-options` source over `Project` (name, active), and `moc-projects-filter` (the MOC list project filter) is an `entity` grid over `Project` (active); the page binds `projectId` and `projectName`. `Project` has no read permission of its own, so the signed-in users who saw the choices still see them.

### Removed

- SCRUM-1126: `MocPage.ProjectChoices`. `MocPage.DisciplineChoices` stays: `Discipline` is read under `DisciplineMaster.View`, and the catalog has no field grant for any signed-in user.

## 2026-12-04 - SCRUM-1108: Robust DEC B5, the maintenance role choices of the team forms on entity-options (hamid)

### Changed

- SCRUM-1108: `team-maintenance-roles` (the role choice of the team member add and move forms) reads `MaintenanceRole` through `entity-options` with the related-row label `{Name} ({Discipline.Name})`: active roles by name, as the `Team.MaintenanceRoles` operation listed them.
- Catalog: `MaintenanceRole` reads Name, DisciplineId and IsActive for `Team.View` (B7 agreed); the discipline's name is already granted for Team.View.
- The `Team.MaintenanceRoles` operation is removed from `ITeamOperations` and `TeamOperations`.

## 2026-12-04 - SCRUM-1081, SCRUM-1077: Robust DEC B4, the letter choice lists on the generic entity options (hamid)

### Changed

- SCRUM-1081: the letter compose choice lists run on `entity-options`: employees, projects, disciplines, departments and correspondent parties. The routing rule, contact group and register-incoming forms use them too.
  - Each list is active rows only, ordered as before.
  - The employees show "{FirstName} {LastName}" through a label template.
  - Read grants keep the old permission (`Correspondence.Create`):
    - Employee (FirstName, LastName, IsActive) and Department (Name, IsActive) get grants, agreed with B5;
    - Discipline already had one;
    - Project has no permission of its own.
  - `CorrespondentParty` is a new registered entity, read with `Correspondence.Create` (Name, IsActive).
  - The operations `LetterCompose.Employees`, `Projects`, `Disciplines`, `Departments` and `Parties` are removed.
- SCRUM-1077: the department choices of the letter refer and add-recipient forms (`letter-departments-opts`) run on `entity-options`, with a Department read grant under `Correspondence.View`.
  - The operation `LetterDetail.Departments` stays, because the grid source `letter-departments` still names it.
- The employee list returns at most 2000 rows, the cap of entity-options. The operation returned up to 3000.

## 2026-12-04 - SCRUM-1065: Robust DEC B9, the MRS import batches and review rows on the entity grid (hamid)

### Changed

- SCRUM-1065: `mrs-import-batches` and `mrs-import-batch` are `entity` grids over `MrsImportBatch` (newest first) with the per-status row counts as `counts` over `MrsImportRow`; `mrs-import-rows` is an `entity` grid over `MrsImportRow` with the matched material code as a lookup. Both entities are registered read only with `MrsImport.View`; MaterialItem gains `.ReadFields("MrsImport.View", "MaterialCode")`. The review page filters by `f.mrsImportBatchId=eq:` and the page columns follow the entity keys. The rows grid now pages over every row of a batch (the operation stopped at 5000).

### Removed

- SCRUM-1065: the `MrsImport.Batches`, `MrsImport.Batch` and `MrsImport.Rows` operations and their row records.

## 2026-12-04 - SCRUM-1105: Robust DEC B5, the discipline workspace tasks on the generic entity definitions (hamid)

### Changed

- SCRUM-1105: `DisciplineTask` is registered in the entity catalog: read with DisciplineWorkspace.View, created with DisciplineWorkspace.Create and edited with DisciplineWorkspace.Edit, the permissions the task operations checked.
- `dw-tasks` (the tasks grid of the discipline workspace) reads `DisciplineTask` through the entity grid: active tasks of the discipline (and project, when one is chosen), by due date, with the project name, the responsible "First Last" and the overdue mark as a computed column (not completed and due today or earlier). The page passes `f.disciplineId`, the row key is `disciplineTaskId`, and the due column is a date.
- `discipline-task-add` runs on entity.create: type "Task" when blank, status Open, creation date now; discipline and title required, as the form asks. `discipline-task-open`, `-in-progress` and `-completed` run on entity.update with a fixed status (completed also stamps the completion date).
- The `DisciplineWorkspace.Tasks`, `AddTask` and `SetTaskStatus` operations and the `DisciplineTaskRow` record are removed (`IDisciplineWorkspaceService` keeps its methods).

## 2026-12-04 - SCRUM-1128: Robust DEC B7, maintenance plan job plan choices and deactivate on the generic entity providers (hamid)

### Changed

- SCRUM-1128: the job plan choices of the maintenance plan form (`maintenance-plan-job-plans`) are `entity-options` over `JobPlan` (active, by number, label `{JobPlanNumber} - {Title}`), as `MaintenancePlanPage.JobPlanChoices` listed them; `JobPlan` grants JobPlanNumber, Title and IsActive to `MaintenancePlan.Create`.
- Deactivating a plan (`maintenance-plan-deactivate`) is `entity.delete` with `deactivate: IsActive`, posted from the plans grid with a confirmation (the one-field confirm form is removed); `MaintenancePlan` gets Create/Edit/Delete permissions (MaintenancePlan.Create/Edit/Edit) and writes only IsActive. `MaintenancePlanPage.Deactivate` and `JobPlanChoices` are removed. The success text is fully Persian.

## 2026-12-04 - SCRUM-1191: a page or form parameter in the fixed where of the entity grid and entity-options (hamid)

### Added

- SCRUM-1191 (Robust DEC B11, engine turn E1): the fixed `where` of an entity grid or an entity-options source may name a page or form parameter, `"param:<name>"`, e.g. `{ "DocumentId": "param:documentId" }`.
  - The grid takes it from the url equality filter of the same name (`f.documentId=eq:7`) and consumes that filter; the options list takes it from the request query (the form field's `optionsArgs`).
  - A missing or blank parameter reads no row. A parameter may also be an operator's value, an `in`/`notIn` entry, or stand on a path.
  - Only these two wheres accept it; a row rule refuses it.

## 2026-12-04 - SCRUM-1058: Robust DEC B9, the inventory dashboard's low-stock and recent-transaction grids on the entity grid (hamid)

### Changed

- SCRUM-1058: `inventory-low-stock` is an `entity` grid over `MaterialStock`: active rows whose available quantity (on hand - reserved) is at or below the reorder point (a `$expr` where), with the sortable computed column `available` as its default sort and the warehouse code as a lookup. `inventory-recent-transactions` is an `entity` grid over `InventoryTransaction`, newest first, with the material ("code - description") and warehouse lookups and a computed `reference` column. Both keep `MaterialItem.View`. The grids now page over every matching row (the operations stopped at 10 and 15).

### Removed

- SCRUM-1058: the `Inventory.LowStock` and `Inventory.RecentTransactions` operations.

## 2026-12-04 - SCRUM-1075, SCRUM-1174: Robust DEC B4, the delegation revoke on the generic entity layer (hamid)

### Changed

- SCRUM-1075: `LetterDelegation` is a registered entity, owned by the user who gave it (`DelegatorUserId`, no bypass). The action `cartable-delegation-revoke` runs on `entity.update`:
  - a `compute` step always turns `IsActive` off;
  - a `default` step stamps `RevokedDate` with `$now`, the server time with its time of day;
  - a deny rule refuses a revoked delegation with the old text "The delegation was not found." (fa+en);
  - `map` names IsActive only because entity.update needs a map; whatever is posted for it, the compute step overrides it, and RevokedDate is not mapped, so the client never sets it.
- The operation `Cartable.RevokeDelegation` is removed. The service method stays, because the cartable service tests use it.
- SCRUM-1174 (set fixed values and $now on update) is covered by the write transform (SCRUM-1064, SCRUM-1083) without new engine code. `compute` gives no time of day (`today()` is date only), so `$now` comes from a `default` step on the blank RevokedDate.

## 2026-12-04 - SCRUM-1108: Robust DEC B5, the maintenance group choices of the team forms on entity-options (hamid)

### Changed

- SCRUM-1108: `team-groups` (the group choice of the team create, sub-team create and node move forms) reads `MaintenanceGroup` through `entity-options` with B9's related-row label `{Name} ({Discipline.Name})`: active groups by name, as the `Team.Groups` operation listed them. The catalog's `Team.View` grants already cover the group's name, discipline key and active flag, and the discipline's name.
- The `Team.Groups` operation is removed from `ITeamOperations` and `TeamOperations`.

## 2026-12-04 - SCRUM-1056: Robust DEC B10, tender invited vendors on the entity grid; Vendor names readable under Tender.View (hamid)

### Changed

- The invited vendors of a tender (`tender-vendors`) read `TenderInvitedVendor` through the generic entity grid (active invitations, filtered by the tender on the details page) with the vendor name as a lookup; `Tender.View` stays on the data source. `Vendor` gets the read grant `Tender.View` on `Name`, a parity grant: Tender.View users saw these names before (coordinator, 2026-12-04).

## 2026-12-04 - SCRUM-1053: Robust DEC B10, IRN vendor choices on entity-options; IRN.Create kept on the choices (hamid)

### Changed

- The IRN vendor choice (`irn-vendors`) reads active vendors by name through `entity-options` under the `IRN.Create` read grant on Vendor, the permission of the old operation. `irn-warehouses` gets `permission: IRN.Create` on the data source, the permission its old operation checked (parity fix of slice 1).

## 2026-12-04 - SCRUM-1105: Robust DEC B5, the discipline workspace project and discipline choices on the entity layer (hamid)

### Changed

- SCRUM-1105: `dw-project-options` and `dw-discipline-options` (the discipline task form) read active projects and disciplines through `entity-options`, by name.
- SCRUM-1105: `dw-projects` and `dw-disciplines` (the filters of the discipline workspace page) read them through the entity grid, active only, by name; the page bindings read `projectId`/`projectName` and `disciplineId`/`name`.
- Catalog: a `Discipline` read grant of `Name` and `IsActive` for `DisciplineWorkspace.View`, the permission the operations checked. `Project` has no read permission of its own.
- The `DisciplineWorkspace.Projects` and `DisciplineWorkspace.Disciplines` operations are removed.

## 2026-12-04 - SCRUM-1177: Robust DEC B9 engine turn, computed grid columns and a related-row label placeholder (hamid)

### Added

- SCRUM-1177: the `entity` grid's `computed` columns: an expression of the expression language over the grid's own fields, worked out per row (a failure on a row leaves the cell empty). A `sortable` one must be one the database can run; it is then sorted and filtered like a field, and the default `sort` may name it.
- SCRUM-1177: an `entity-options` label placeholder may name a property of a related row, one reference away (`"{Name} ({Discipline.Name})"`). The reference's key is read under the entity's rights, the property under the related entity's own rights; a related entity with a row scope is refused when the definition is checked.

## 2026-12-04 - SCRUM-1127: Robust DEC B7, job plan class choices on entity-options (hamid)

### Changed

- SCRUM-1127: the equipment class choices of the job plan forms (`job-plan-equipment-classes`) are `entity-options` over `EquipmentClass` (active classes by name, label `{Code} {Name}`), as `JobPlanPage.EquipmentClassChoices` listed them. `EquipmentClass` grants Code and IsActive to `JobPlan.View` next to Name (coordinator approval; B6 is closed). `IJobPlanOperations`, `JobPlanOperations` and their registration are removed: every job plan read is a definition now.

## 2026-12-04 - SCRUM-1093: Robust DEC B5, the disciplines grid on the entity grid with its counts (hamid)

### Changed

- SCRUM-1093: `disciplines-grid` (the list and the details page) reads `Discipline` through the entity grid: active first, then by name and code, with the employee and document counts of each discipline (every employee and every document with that discipline, as before).
- Catalog: `Employee` and `EngineeringDocument` read grants of `DisciplineId` for `DisciplineMaster.View` (coordinator and B11 approved), so a discipline master reader keeps the counts.
- The `DisciplineMaster.List` operation is no longer exposed to definitions; no definition of the disciplines page calls an operation now.

## 2026-12-04 - SCRUM-1098: Robust DEC B7, maintenance calendar leftovers removed (hamid)

### Removed

- SCRUM-1098: `css/pems-maintenance-calendar.css`, the style sheet of the former MVC calendar view: no view, definition, component or test uses its `pems-cal-*` classes, and the calendar page is the `maintenance-calendar` definition. The comments that still named `MaintenanceCalendarController` (deleted earlier) are corrected, and the known-gaps sheet closes the item B12 left open (SCRUM-1178).

## 2026-12-04 - SCRUM-1063: Robust DEC B9, material requisition discipline and engineer choices on the generic entity-options provider (hamid)

### Changed

- SCRUM-1063: `mr-disciplines` reads the active disciplines and `mr-engineers` the active employees through `entity-options`, the engineer labelled "{FirstName} {LastName}" with the label template, with `MaterialRequisition.Create`, the permission the operations checked. `Discipline` grants `MaterialRequisition.Create` a read of `Name` and `IsActive`, `Employee` a read of `FirstName`, `LastName` and `IsActive`. Same rows and labels; the options now read by label (the operations gave database order).

### Removed

- SCRUM-1063: the `MaterialRequisition.Disciplines` and `MaterialRequisition.Engineers` operations.

## 2026-12-04 - SCRUM-1109: Robust DEC B7, shift handover list, head and history on the generic entity grid (hamid)

### Changed

- SCRUM-1109: `shift-handover-list` (active handovers, newest handover date first, the status filter of the page, item count), `shift-handover-head` and `shift-handover-history` (newest first) are entity grids over `ShiftHandover` and `ShiftHandoverStatusHistory`; the outgoing, incoming and changed-by names are lookups to `Employee` with the label `{FirstName} {LastName}`. The details page filters the history by `shiftHandoverId`.
- `ShiftHandover` and `ShiftHandoverStatusHistory` are registered read only with `ShiftHandover.View`, the permission the operations checked; the commands stay on the shift handover service.
- The `ShiftHandoverPage` operations (`IShiftHandoverOperations`, `ShiftHandoverOperations`, their rows and registration) are removed. The history data source's Persian title is translated.

## 2026-12-04 - SCRUM-1105: Robust DEC B5, the discipline workspace employee choice on entity-options (hamid)

### Changed

- SCRUM-1105: `dw-employee-options` reads the active employees through `entity-options` with the label `{FirstName} {LastName}`, ordered by first and last name, under a new `Employee` read grant for `DisciplineWorkspace.View` (first name, last name, active), the permission the operation checked.
- The unused `dw-employees` data source and the `DisciplineWorkspace.Employees` operation are removed.

## 2026-12-04 - SCRUM-1052: Robust DEC B10, purchase order vendor choices on entity-options; PurchaseOrder.Create kept on the choices (hamid)

### Changed

- The purchase order vendor choice (`po-vendors`) reads active vendors by name through `entity-options` under the `PurchaseOrder.Create` read grant on Vendor, the permission of the old operation. `po-projects` gets `permission: PurchaseOrder.Create` on the data source, the permission its old operation checked (parity fix of slice 1).

## 2026-12-04 - SCRUM-1061: Robust DEC B9, material item discipline and vendor choices on the generic entity-options provider (hamid)

### Changed

- SCRUM-1061: `material-item-disciplines` reads the active disciplines and `material-item-vendors` every vendor through `entity-options`, ordered by name, with `MaterialItem.View`, the permission the operations checked. `Discipline` grants `MaterialItem.View` a read of `Name` and `IsActive`, `Vendor` a read of `Name`. Same rows, same labels, same order.

### Removed

- SCRUM-1061: the `MaterialItem.Disciplines` and `MaterialItem.Vendors` operations.

## 2026-12-04 - SCRUM-1109: Robust DEC B7, shift handover employee choices on entity-options (hamid)

### Changed

- SCRUM-1109: the people choices of the shift handover form (`shift-handover-employees`) are `entity-options` over `Employee` (the active employees by first name, label `{FirstName} {LastName}`), as `ShiftHandoverPage.EmployeeChoices` listed them; the operation is removed and `ShiftHandoverOperations` no longer takes the database context. Employee FirstName, LastName and IsActive are granted to `ShiftHandover.View` (B11).

## 2026-12-04 - SCRUM-1062: Robust DEC B9, store requisition stock material choices on the generic entity-options provider (hamid)

### Changed

- SCRUM-1062: `store-requisition-materials` (the material choice of the store requisition add-line form) reads the active stock items through `entity-options` over `MaterialItem`, labelled "{MaterialCode} - {Description}" with the label template, ordered by material code, with `StoreRequisition.View`, the permission the `StoreRequisition.StockMaterials` operation checked. `MaterialItem` grants `StoreRequisition.View` a read of `MaterialCode`, `Description`, `IsStockItem` and `IsActive`. The list stops at the provider's 2000-row cap (the operation took 5000).

### Removed

- SCRUM-1062: the `StoreRequisition.StockMaterials` operation.

## 2026-12-04 - SCRUM-1107: Robust DEC B7, crew employee and work order choices on entity-options (hamid)

### Changed

- SCRUM-1107: the employee choices of the crew member form (`crew-employees`) are `entity-options` over `Employee` (the active employees, label `{FirstName} {LastName}`) and the work order choices of the crew form (`crew-work-orders`) `entity-options` over `WorkOrder` (active and not closed, newest first, label the number), as `CrewAdmin.EmployeeChoices` and `CrewAdmin.WorkOrderChoices` listed them; both operations are removed.
- `WorkOrder` grants WorkOrderNumber, Status, IsActive and CreatedDate to `Crew.View`, the permission the operation checked (B7 owns the entry).

## 2026-12-04 - SCRUM-1093: Robust DEC B5, discipline writes on the entity actions, normalize kinds and a unique separated list (hamid)

### Added

- SCRUM-1093: `transform` steps of kind `upper`, `lower` and `list` (`separator`, optional `join`) on entity.create and entity.update, next to B2's `default`.
- SCRUM-1093: a `unique` rule may name a `separator` with one text field and `against` properties: each item of the list must not equal (case ignored) any of those properties of another row, an item of it when the property is the list itself. The database narrows the rows with a contains test, the items are then compared whole.

### Changed

- SCRUM-1093: `disciplines-create`, `disciplines-edit`, `disciplines-activate` and `disciplines-deactivate` run on entity.create / entity.update with the rules of `DisciplineMasterService` as data:
  - the code and transmittal code in capitals; the import aliases trimmed, each once, joined with ", ";
  - code and name required; too long, and a transmittal code that is not one letter (`isLetter`), refused with the service's texts (fa+en);
  - a code or name another discipline uses, and an alias equal to another discipline's code, name or alias, refused (fa+en).
- The `DisciplineMaster.Create`, `Update` and `SetActive` operations are no longer exposed to definitions; the service keeps them for the REST API and its tests. The list stays an operation until its counts move.
- `tools/definitions/make_entity_pages.py` no longer generates the disciplines page: its files are edited by hand.

## 2026-12-04 - SCRUM-1059: Robust DEC B9, warehouse intake warehouse choices on the generic entity-options provider (hamid)

### Changed

- SCRUM-1059: `warehouse-intake-warehouses` (the warehouse choice of the warehouse intake source forms) reads the active warehouses through `entity-options` over `Warehouse`, labelled "{Code} - {Name}" with the label template, ordered by code, with `StoreRequisition.View`, the permission the `WarehouseIntake.Warehouses` operation checked. Same rows, same labels, same order.

### Removed

- SCRUM-1059: the `WarehouseIntake.Warehouses` operation.

## 2026-12-04 - SCRUM-1108: Robust DEC B5, team employee and team node choices on entity-options (hamid)

### Changed

- SCRUM-1108: `team-employees` reads the active employees through `entity-options` with the label template `{FirstName} {LastName}`, ordered by first and last name (SCRUM-1054 label template, SCRUM-1181 Team.View grant).
- SCRUM-1108: `team-team-nodes` reads the active teams through `entity-options` with the label `{Name} ({NodeKind})`, ordered by name, under the Team read permission (Team.View).
- The `Team.Employees` and `Team.TeamNodes` operations are removed. `team-groups` stays on its operation: its label shows the discipline name of a related row, which a label template cannot read.

## 2026-12-04 - SCRUM-1127: Robust DEC B7, job plan material choices on entity-options (hamid)

### Changed

- SCRUM-1127: the stock material choices of the job plan material form (`job-plan-materials`) are `entity-options` over `MaterialItem` (active stock items by material code, label `{MaterialCode} {Description}`), as `JobPlanPage.MaterialChoices` listed them; the operation is removed. The equipment class choices stay an operation: their "code name" label reads `EquipmentClass.Code`, which is not granted to `JobPlan.View`.

## 2026-12-04 - SCRUM-1056: Robust DEC B10, tenders, bids and evaluations registered; tender vendor choices on entity-options (hamid)

### Changed

- `Tender`, `TenderInvitedVendor`, `Bid` and `BidEvaluation` are registered in the entity catalog, read only with `Tender.View` (the permission of the TenderPage and TenderDetails reads); requirements texts, submission references and the awarding employee are not readable. The tender vendor choice (`tender-vendor-options`) reads active vendors by name through `entity-options` under the `Tender.Edit` read grant on Vendor, the permission of the old operation.

## 2026-12-04 - SCRUM-1098: Robust DEC B7, the executor filter of the maintenance calendar on the generic entity grid (hamid)

### Changed

- SCRUM-1098: the executor choices of the maintenance calendar filter (`cal-employee-options`) are an entity grid over `Employee` (the active employees, by first then last name) with the label column `fullName` (`{FirstName} {LastName}`), as `WorkOrderPage.CalendarEmployeeOptions` listed them; the page binds `employeeId` and `fullName`. The bar's own "All" choice replaces the operation's "-" row. The operation and its `WorkOrderChoice` record are removed.

## 2026-12-04 - SCRUM-1057: Robust DEC B10, contracts registered; contract documents and NTPs on the entity grid (hamid)

### Changed

- `Contract`, `ContractNTP` and `ContractDocument` are registered in the entity catalog, read only with `Contracts.View` (the permission of the ContractPage list, head, NTP and document operations). The contract documents and NTPs on the contract details page read through the generic entity grid, filtered by the contract, newest first; `Contracts.View` stays on both data sources. `CurrentValue` is not readable (no contract screen under Contracts.View shows it).

## 2026-12-04 - SCRUM-1054: Robust DEC B10 engine turn, label template, entity-options where/orderBy/limit and $user.id (hamid)

### Added

- Label template for `entity-options` and grid `lookups` (`"label": "{Code} - {Name}"`, optional `labelFallback`; an empty placeholder drops itself and its joining text), a composed grid column `"labels": [{ "name", "template" }]` over the grid's own fields, `entity-options` `where` (the grid's fixed where through `EntityFilters`), `orderBy` and `limit` (1 to 2000), and `"$user.id"` (the application user id) in a fixed where next to `$user.employeeId` and `$user.name`. Every property named is validated readable and covered by a read grant (`EntityLabel`, `EntityOptionsProvider`, `EntityGridProvider`, `EntityFilters`, `SignedInUser`).

## 2026-12-04 - SCRUM-1055: Robust DEC B10, procurement packages registered; approvals, vendor and discipline choices on the generic entity providers (hamid)

### Changed

- `ProcurementPackage` and `ProcurementApproval` are registered in the entity catalog, read only with `ProcurementPackage.View` (the permission of the list, detail and approvals operations), with the fields those screens show and the procurement report reads. The approval history of a package (`procurement-package-approvals`) reads `ProcurementApproval` through the generic `entity` grid, filtered by the package on the details page (`f.procurementPackageId=eq:`, column `approverName`), newest first as before; its Persian title is now Persian. The vendor choice of the communication form and the discipline choice of the new package form read through `entity-options` under B11's read grants (Vendor under ProcurementPackage.Edit, Discipline under ProcurementPackage.Create); the choices are now ordered by name. Every converted data source keeps the permission its operation checked (`procurement-package-projects` gets `ProcurementPackage.Create` back, which slice 1 left out).

## 2026-12-04 - SCRUM-1113: Robust DEC B5, the task manager row scope on TaskItem (hamid)

### Changed

- SCRUM-1113: `TaskItem` has a row scope, the rule of `TaskAccess.Visible` (SCRUM-1186 membership rules).
  - With `Task.View`: a task of a space the user is a member of (an active membership of an active space, or an active space of the user's department, only while the user's employee is active).
  - Also with `Task.View`: a task the user is assigned, reports, assigned or watches. SystemAdmin gets no task by its role.
  - A meeting action item (RelatedType "Meeting", no space) stays visible to every signed-in user, so the meeting list counts do not change.
  - `TaskItem.WorkSpaceId` is now readable only on the rows of that scope. `WorkSpace` is registered above `TaskItem`, as the scope path needs.

## 2026-12-04 - SCRUM-1075: Robust DEC B4, the unused cartable script templates removed (hamid)

### Removed

- SCRUM-1075: the script-template set `CartableSettings` (the `ct-*` and `cs-*` templates) is removed from `PemsScriptTemplates`, the `ScriptTemplateSet` enum and the component manifest.
  - Nothing renders it: no view names `set="cartable-settings"` and no definition names `cartableSettings`.
  - Its scripts, `pems-cartable.js` and `pems-cartable-settings.js`, were removed in PR 1008.
  - This is a parity cleanup with no change in behaviour. The `ct-*` CSS classes in pems-cartable.css stay, because cartable pages still use them.

## 2026-12-04 - SCRUM-1075: Robust DEC B4, the contact group delete on the generic entity layer (hamid)

### Changed

- SCRUM-1075: `LetterContactGroup` is a registered entity.
  - Every user reads their own groups and the shared ones (no owner).
  - The action `cartable-group-delete` runs on `entity.delete`, which sets IsActive off.
  - It deletes the user's own group, or a shared group with `Correspondence.Approve`, never another user's personal group, as `LetterContactService` had it (row scope groups, SCRUM-1182).
  - An inactive group is refused as "The group was not found." (fa+en).
- The operation `Cartable.DeleteGroup` is removed. The service method stays, because the cartable service tests use it.
- The tag delete stays the operation `Cartable.DeleteTag`, because it refuses a tag that still has active child tags, and that check has no generic home.

## 2026-12-04 - SCRUM-1186: row rules take a reference path, a user attribute as the member side and an active employee (hamid)

### Added

- SCRUM-1186 (Robust DEC B11, engine slot 3d): the three row-scope features B5's task manager lists need.
  - A field-value condition (`s.Where(...)`, SCRUM-1182) may name a field of a parent row through a reference path, e.g. `"WorkSpace.IsActive": true` (SCRUM-1177 grammar). The catalog checks it against the entities registered before this one, and the rows apply it with the entity's own catalog. A related-rows test and a user value are still refused.
  - A membership rule may compare its member user property with an attribute of the user's employee (`userAttribute`), e.g. the spaces of my department: `Member<WorkSpace>("WorkSpaceId", "WorkSpaceId", "OwnerDepartmentId", where: active, userAttribute: "DepartmentId")`.
  - `activeEmployee: true` on a membership or attribute rule lets no row through unless the user's employee is active.

## 2026-12-04 - SCRUM-1183: Robust DEC B6, the standard references as the reference-data list standard-reference (hamid)

### Changed

- SCRUM-1183 (Robust DEC B6, seeders): the 20 standard references (ISO, IEC, API, ASME, SAE, ...) ship as rows of `reference-data/core/standard-reference.json` (owner platform, as confirmed in REFERENCE_DATA_OWNERS), keyed by Code. `ReferenceDataCatalog` binds the list to StandardReference, and `StandardReferenceSeeder.SeedAsync` only applies it, so existing rows with the same values are adopted and a row the customer edited is kept. The catalog list test now names all six shipped lists (numbering-scheme was missing since SCRUM-1136), and a new test checks the standard references against the old seeder.
## 2026-12-04 - SCRUM-1106: Robust DEC B5, the employee choices run on the generic entity providers (hamid)

### Changed

- The department, discipline, vendor, skill, qualification and certification choices of the employee forms read the active rows by name through `entity-options`, and the department and discipline filters of the Employees page through the `entity` grid (active rows, sorted by name). The read rights stay the same: SystemAdmin and EngineeringManager, through SCRUM-1181's role grants. The five unused list data sources are removed. The operations Employee.Departments, Disciplines, Vendors, SkillChoices, QualificationChoices and CertificationChoices are removed; Employee.VacantPositions stays, because its label is built by the organization hierarchy. No screen changes.

## 2026-12-04 - SCRUM-1130: DCC incoming discipline choices on the generic entity providers (hamid)

### Changed

- SCRUM-1130 (Robust DEC B11, unit dcc): the discipline choices of the register-incoming form read the active `Discipline` rows through the generic `entity` and `entity-options` providers, with the permission `Correspondence.Create`.
  - `Discipline` gets the read grant `Correspondence.Create` → `Name`, `IsActive` (B5, the owner, agrees).
  - The unused `DccIncoming.Disciplines` is removed.

## 2026-12-04 - SCRUM-1079: Robust DEC B4, letters registered on the generic entity layer (hamid)

### Added

- SCRUM-1079: `Letter` is a registered entity, read with `Correspondence.View` through the row rule of `LetterVisibility`:
  - the author and an approver at any status;
  - after sending, a Public/Internal letter, or one the user receives or is referred;
  - `Correspondence.Approve` (and SystemAdmin) reads every letter.
- Read only. The lists, the lifecycle and compose stay operations for now (U4 to U6). The readable fields are those the letter lists and the correspondence reports (B3) read.

## 2026-12-04 - SCRUM-1113: Robust DEC B5, the task manager space registered read only (hamid)

### Added

- `WorkSpace` is registered in the entity catalog, read only, with `Task.View` (the permission the task manager reads check) and `IsActive` readable, and `TaskItem.WorkSpaceId` is readable. B11's row rule uses both to require an active space ("WorkSpace.IsActive") for a member's tasks. No screen changes.

## 2026-12-04 - SCRUM-1127: Robust DEC B7, the job plan list and head on the generic entity grid (hamid)

### Changed

- SCRUM-1127: `job-plan-list` and `job-plan-head` are entity grids over the newly registered `JobPlan` (read only, `JobPlan.View`, as `JobPlanPage.List` and `Head` checked). The list keeps the active plans by number, with the equipment class name (lookup), the active task count and the active maintenance plan count (counts); the head reads one plan, active or not. Column key `lotoRequired` becomes `lOTORequired` on both pages, the camel case of the property.
- `EquipmentClass` grants Name to `JobPlan.View` (agreed with B6, the owner; Name only, as the job plan shows today). `MaintenancePlan` is registered with `MaintenancePlan.View` and only JobPlanId and IsActive for now, granted to `JobPlan.View` for the usage count; the maintenance plan unit (SCRUM-1128) adds its fields.
- Removed: `JobPlanPage.List` and `Head` with `JobPlanRow` and `JobPlanHeadRow`; `JobPlanOperations` no longer takes `IJobPlanService` (its list and detail methods stay, the tests use them). The class and material choices stay until the label template.

## 2026-12-04 - SCRUM-1134: VDR discipline and vendor choices on the generic entity providers (hamid)

### Changed

- SCRUM-1134 (Robust DEC B11, unit vdr): the discipline and vendor choices of the VDR screens read `Discipline` and `Vendor` through the generic `entity` and `entity-options` providers, with the permission `VDR.View`.
  - `vdr-disciplines(-opts)` (the submit-review form) list the active disciplines by name.
  - `vdr-vendors` (the list filter) lists every vendor, inactive ones included, by name, as before. The `vdr` page filter reads `vendorId`/`name`.
  - Read grants: `Discipline` `VDR.View` → `Name`, `IsActive` (B5 agrees); `Vendor` `VDR.View` → `Name` (B10 agrees).
  - The unused operations `VdrDetail.Disciplines` and `DocumentPage.VdrVendors` are removed.

## 2026-12-04 - SCRUM-1177: the entity grid's fixed where speaks the shared filter grammar (hamid)

### Added

- SCRUM-1177 (Robust DEC B9, slice 3): the `entity` grid's fixed `where` takes the shared `EntityFilters` forms, not only plain equality.
  - Operators (`{ "Status": { "notIn": [...] } }`), a field of the parent row (`"Crew.IsActive": true`), the signed-in user's values (`"$user.employeeId"`, `"$user.name"`) and a computed comparison (`"$expr"`).
  - Checked when the definition loads; applied over the user's readable fields (a path is refused under a read grant, `$expr` reads only granted fields). A plain value stays equality, as before.

## 2026-12-04 - SCRUM-1098: Robust DEC B7, the team filter of the maintenance calendar on the generic entity grid (hamid)

### Changed

- SCRUM-1098: the team choices of the maintenance calendar filter (`cal-team-options`) are an entity grid over `Team` (the active teams, by name), as `WorkOrderPage.CalendarTeamOptions` listed them; the page binds `teamId` and `name`. The bar's own "All" choice replaces the operation's "-" row, as for the status, type and priority filters (slice 1).
- `Team` also grants IsActive to `WorkOrder.View` next to Name (agreed with B5, the owner), so the active filter reads under the permission the operation checked.
- Removed: `WorkOrderPage.CalendarTeamOptions` and `ICmmsCalendarService.GetActiveTeamsAsync`, which only it called. The employee filter waits for the "first last" label template.

## 2026-12-04 - SCRUM-1135: engineering document discipline and department choices on the generic entity providers (hamid)

### Changed

- SCRUM-1135 (Robust DEC B11, unit eng): the discipline and department choices of the engineering document screens read `Discipline` and `Department` through the generic `entity` and `entity-options` providers, with the permission `EngineeringDocuments.View`.
  - `eng-docs-disciplines`, `eng-doc-all-disciplines(-opts)` and `eng-doc-departments(-opts)` list the active rows by name. `eng-doc-form-disciplines(-opts)` (the create and edit forms) list every discipline, as before.
  - The `eng-docs` page filter reads `disciplineId`/`name`.
  - `Discipline` and `Department` get the read grant `EngineeringDocuments.View` → `Name`, `IsActive` (B5, the owner, agrees).
  - The unused operations `DocumentPage.EngDocsDisciplines`, `EngDocDetail.AllDisciplines`, `EngDocDetail.Departments` and `EngDocForm.Disciplines` are removed.

## 2026-12-04 - SCRUM-1178: Robust DEC B12 (LIB) 4, unused per-screen CSS and JS deleted (hamid)

### Removed

- Per-screen files nothing loads any more: `css/pems-kpi-dashboard.css`, `css/pems-permission-matrix.css`, `css/pems-part-catalogue.css`, `js/pems-part-catalogue-dedup.js`, `js/pems-maintenance-calendar.js`, `js/pems-task-manager.js`, `js/pems-cartable.js`, `js/pems-cartable-settings.js`, `js/pems-part-catalogue.js` (with the whole `part-catalogue` script-template set: its nine `pc-*`/`pcd-*` templates, the `ScriptTemplateSet.PartCatalogue` value, and the `.pc-lookup-list` skip in `pems-ui.js`), and `js/pdfjs-loader.js` with the vendored `lib/pdfjs` (the PDF previews are the registered `file-preview` component). Only the test rows that read them are dropped; README M-17 checks the file preview now.

## 2026-12-04 - SCRUM-1182: Robust DEC B4, entity row scope groups, conditions and a role bypass (hamid)

### Added

- SCRUM-1182: the row scope of a registered entity (SCRUM-1154, SCRUM-1176) can now group and condition its rules:
  - `All(...)` (AND) and `Any(...)` (OR inside a group);
  - `Where(...)`, a field-value condition in the entity layer's where grammar over readable fields;
  - `Empty(property)`;
  - `Permission(perm)`, a condition on the user.
  A part that lets no row through makes its AND group let none through (fail closed). The catalog refuses a condition on a field that is not readable, a path, a user value, an empty group, or a bypass inside a group.
- A scope may name bypass roles. An entity registered with `Roles(read, ...)` and `Rows(...)` now reads as "read role OR a row rule": the read roles see every row, and the other users see the rows of the scope. An entity with roles and no row scope is unchanged, and write roles still decide every write.
- Tests mirror the letter visibility case by case, check that a shared row is written only with the permission and never another user's own row, and cover the Employee "my profile" case, the unchanged roles-only entity and the catalog refusals. No definition uses the new rules yet: Letter, contact groups and tags follow in the B4 slices.

## 2026-12-04 - SCRUM-1121: MDB vendor filter on the generic entity provider (hamid)

### Changed

- SCRUM-1121 (Robust DEC B11, unit mdb): the vendor filter of the MDB list reads the active `Vendor` rows through the generic `entity` provider.
  - `mdb-vendors` uses `entity` with the permission `MDB.View`, and the `mdb` page filter reads `vendorId`/`name`.
  - `Vendor` gets the read grant `MDB.View` → `Name`, `IsActive` (B10, the owner, agrees). A user with MDB.View reads only these fields, just as with the operation today.
  - The unused `DocumentPage.MdbVendors` is removed from `IDocumentPagesOperations` and `DocumentPagesOperations`.

## 2026-12-04 - SCRUM-1180: Robust DEC B7, the required materials of a job plan on the generic entity grid (hamid)

### Fixed

- SCRUM-1180: the "Required materials" table of the job plan page read the material choice list (`job-plan-materials`) since PR 451. It now reads the new entity grid `job-plan-required-materials` over `JobPlanRequiredMaterial`: the material code and description (lookups on `MaterialItem`) and the required quantity, as the page did before PR 451; the remove button posts the row's own key.
- `MaterialItem` grants MaterialCode, Description, IsStockItem and IsActive to `JobPlan.View` (agreed with B9, the owner), as it does to `IRN.Create`. The material choices of "Add material" stay on their operation until the "code - description" label template lands.

## 2026-12-04 - SCRUM-1052: Robust DEC B10, PurchaseOrder registered for the generic entity providers (hamid)

### Added

- `PurchaseOrder` is registered in the entity catalog, read only with `PurchaseOrder.View` (the permission the PurchaseOrder list and detail operations check): PoNumber, ProjectId, VendorId, ContractId, Description, Value, Currency, Status, IsActive, CreatedDate. Nothing reads it yet; the procurement reports (B3) and the PO list conversion build on it. Writes stay on the PurchaseOrder operations.

## 2026-12-04 - SCRUM-1127, SCRUM-1180: Robust DEC B7, the required skills of a job plan and the skill choices on the generic entity providers (hamid)

### Fixed

- SCRUM-1180: the "Required skills" table of the job plan page read the skill choice list (`job-plan-skills`, an option list) since the page became a definition (PR 451). It now reads the new entity grid `job-plan-required-skills` over `JobPlanRequiredSkill`, which shows each required skill (its name through a lookup on `Skill`), the minimum proficiency and the planned hours, as the page did before PR 451. The remove button posts the row's own key.

### Changed

- SCRUM-1127: the skill choices of "Add skill" (`job-plan-skills`) are `entity-options` over `Skill` (active ones, by name), read under the `JobPlan.View` grant of SCRUM-1181; the `JobPlanPage.SkillChoices` operation is removed. The materials table and the class and material choices wait: material code and description are not readable under `JobPlan.View` yet, and the "code - description" labels need the label template.

## 2026-12-04 - SCRUM-1115: Robust DEC B5, the task manager's fixed choices are inline fa+en options (hamid)

### Changed

- The task manager's fixed choice lists move into their definitions, with the same values, order and fa+en labels as the resource texts. Priority is in tm-create-item, tm-update-item and the All Work filter. Status category is in tm-add-status, tm-edit-status and the All Work status filter, with its "Any" choice. Link type is in tm-add-link. Member role is in tm-add-member and tm-set-member. The nine data sources that read them through operations are removed (four were used by nobody), and so are the operations TaskManagerPage.PriorityOptions, StatusCategoryOptions, RoleOptions, CategoryOptions and LinkTypeOptions. No screen changes.

## 2026-12-04 - SCRUM-1177: computed comparison in entity filters (hamid)

### Added

- SCRUM-1177 (Robust DEC B9, slice 2): a fixed `where` of the shared `EntityFilters` grammar takes `"$expr"`, an expression that compares fields of the same row (`"OnHandQuantity - ReservedQuantity <= ReorderPoint"`).
  - It reads the readable properties only, and only the granted ones under a read grant; `"Crew.$expr"` compares fields of the related row.
  - `CompiledExpression.ToLinq` turns the expression into a query predicate with the answer `Evaluate` gives. A part it cannot run the same way is refused at definition validation (`not-translatable`).
  - No new function and no grammar change: pems-expr.js and expression-cases.json are untouched. ExpressionLinqTests runs every translatable shared case both ways.

## 2026-12-04 - SCRUM-1181: role read grants and the people grants (hamid)

### Added

- SCRUM-1181 (Robust DEC B11): `.ReadFieldsForRoles(roles, fields...)`, a narrow read grant held through a role. It is for the lists that today check a role rather than a permission.
- New grants:
  - `Employee` names (FirstName, LastName, IsActive) under WorkOrder.View, Crew.View, ShiftHandover.View and Team.View;
  - `Skill` under JobPlan.View (SCRUM-1180);
  - `MaintenanceGroup` and the `Discipline` name under Team.View;
  - Name and IsActive of `Discipline`, `Vendor`, `Skill`, `Qualification` and `Certification` for SystemAdmin and EngineeringManager.

## 2026-12-04 - SCRUM-1176: membership row rules for registered entities (hamid)

### Added

- SCRUM-1176 (Robust DEC B11): row-scope rules for membership.
  - `Member<TMember>(property, memberProperty, memberUser, key, where, sharedWhenEmpty)`: a row is visible when the user has a row in a related table, e.g. a workspace member, a task watcher or a letter approver. The member rows can be limited to an active membership or a role.
  - `Attribute(property, employeeProperty)`: a row is visible when it matches an attribute of the user's employee, e.g. the department or the discipline.
  - Both fail closed (no user or no membership: no row), are checked when the catalog is built, and combine with the other rules of a row scope.

## 2026-12-04 - SCRUM-1171: narrow read grants for registered entities (hamid)

### Added

- SCRUM-1171 (Robust DEC B11): `.ReadFields(permission, fields...)` on an entity registration. A user who holds that permission, but not the entity's own read, reads only the named fields and the key.
  - It applies on every read path of the generic entity layer: grid, counts, lookups, options, record loader, aggregate and filters.
  - The full read is unchanged. A grant opens no write and never bypasses the row scope.
  - Registered grants:
    - `Vendor` (PurchaseOrder.Create, IRN.Create, ProcurementPackage.Edit, Tender.Edit);
    - `Discipline` (PreProcurement.View, ProcurementPackage.Create, ProcurementPackage.View);
    - `MaterialItem` (IRN.Create);
    - `Equipment` and `Team` (WorkOrder.View);
    - `MaterialRequisition` (PreProcurement.View, ProcurementPackage.Edit).
  - Under a grant, a fixed `where` "none" test (SCRUM-1051) is refused, because a navigation is never granted.

## 2026-12-04 - SCRUM-1127: Robust DEC B7, the job plan tasks, skills and materials added and removed on the generic entity actions (hamid)

### Changed

- SCRUM-1127: `MaintenanceTask` (B7's entry) now also takes writes, and `JobPlanRequiredSkill` and `JobPlanRequiredMaterial` are registered: read with `JobPlan.View`, created, edited and deleted with `JobPlan.Edit`, the permission the `JobPlan.*` operations checked.
- `job-plan-add-task`, `job-plan-add-skill` and `job-plan-add-material` run `entity.create`; the checks of the service are definition rules in fa+en: the task number is unique among the active tasks of the plan, a skill and a material only once per plan, and the quantity must be greater than zero.
- `job-plan-remove-task` (`entity.delete` that clears IsActive, as the service did), `job-plan-remove-skill` and `job-plan-remove-material` (`entity.delete`) are row buttons of the job plan page with a confirm; the three id-only remove forms are deleted.
- `IJobPlanService` loses AddTask, RemoveTask, AddRequiredSkill, RemoveRequiredSkill, AddRequiredMaterial and RemoveRequiredMaterial; the G3 baseline of `JobPlanService.cs` drops from 8 to 3. Create and Update stay on the service (job plan numbering).

## 2026-12-04 - SCRUM-1177: Robust DEC B9, entity filters take a parent property path and the signed-in user's values (hamid)

### Added

- SCRUM-1177: the shared `EntityFilters` grammar takes a path through a reference to a registered entity, such as `"Crew.IsActive": true` on `CrewMember` or `"Crew.Code": { "ne": "C1" }`. The navigation's key must be readable on the entity and the field readable on the related entity; anything else is refused, never ignored.
- SCRUM-1177: a fixed `where` takes the signed-in user's values `"$user.employeeId"` and `"$user.name"` (plain, `eq` or `ne`). They are resolved on the server by one shared resolver, `SignedInUser`, which the write sources can reuse. They never come from the address, and an address filter only narrows. A user without the value matches nothing (`eq`) or every row (`ne`). `entity-aggregate` passes the signed-in user to its `where` and measure `where`.
- Tests in `EntityFiltersTests`; two rows in how-to section 4.1.

## 2026-12-04 - SCRUM-1179: plan row for the equipment read permission decision (hamid)

### Added

- SCRUM-1179 (Robust DEC B6 domain decision): plan row 1179. The equipment page reads are open to every signed-in user while the Equipment entity needs Equipment.View; the owner decides which access is meant before the reads move to the generic providers.
## 2026-12-04 - SCRUM-1172: Robust DEC B12 (LIB) 3b, the contextual help button and drawer are registered components (hamid)

### Changed

- The topbar help button and the help drawer are the registered `help-button` and `help-drawer` components (`<pems-help-button>`, `<pems-help-drawer>`), built from the button frame, icon, offcanvas frame, heading, skeleton and script templates, with fa + en default texts. The markup is the same, so `shared-contextualhelpdrawer.js` is unchanged; the drawer's close button now has a Persian accessible name (it was "Close" in both languages).
- The sidebar component's node markup moved into render fragments (same output), so the literal-text gate no longer reads its C# as text.

### Removed

- `Views/Shared/_ContextualHelpButton.cshtml` and `_ContextualHelpDrawer.cshtml`; their tests read the components now.

## 2026-12-04 - SCRUM-1075: Robust DEC B4, cartable reminders and routing rules switched, completed and deleted on the generic entity actions (hamid)

### Changed

- SCRUM-1075: `LetterReminder` and `LetterRoutingRule` are registered in the entity catalog with an owner rule on `OwnerUserId` (SCRUM-1154): a user reads and writes only their own rows, with no bypass, as the Cartable operations had it.
- `cartable-reminder-complete` (`entity.toggle` IsDone), `cartable-reminder-delete` (`entity.delete`), `cartable-rule-enable`, `cartable-rule-disable`, `cartable-rule-toggle` (`entity.toggle` IsActive) and `cartable-rule-delete` (`entity.delete`) no longer call operations. Deny rules in fa+en keep the switch one-way: an action that would flip a rule or reminder already in the asked state is refused instead of reversing it. A row of another user is "not found", as before.
- The operations `Cartable.ToggleRule`, `DeleteRule`, `CompleteReminder` and `DeleteReminder` are removed. The service methods behind them stay, because the cartable service tests use them. Revoking a delegation stays the operation `Cartable.RevokeDelegation` until the engine can set the server time on update (SCRUM-1174, backlog).

## 2026-12-04 - SCRUM-1175: Robust DEC B6, the criticality evidence list on the entity grid (hamid)

### Changed

- SCRUM-1175 (Robust DEC B6, unit criticality): the evidence tab of the criticality assessment details page reads CriticalityAssessmentEvidence through the generic `entity` grid, filtered by the assessment id and sorted oldest first, instead of `CriticalityAssessment.Evidence`. Access is unchanged (CriticalityAssessment.View). `EvidenceAsync` and its row record are removed. The queue, history, head, dashboard and the workflow commands stay on operations.
## 2026-12-04 - SCRUM-1051: Robust DEC B10 (E1), the shared entity filters test for rows without related rows (hamid)

### Added

- The fixed `where` grammar of the generic entity providers (`EntityFilters`, SCRUM-1104) takes `"none"` on a list navigation: `"Submissions": { "none": true }` keeps the rows that have no related rows, `{ "none": { ... } }` the rows with no related row that matches the conditions. The related entity must be registered and its conditions use its readable properties only; it is not a grid address operator. With the existing `ne` and `lt $now` operators it covers the vendor's overdue VDR items (open, planned before now, never submitted). Tests in `EntityFiltersTests`, how-to 4.1 row.

## 2026-12-04 - SCRUM-1111: Robust DEC B5, uncalled organization operations unregistered (hamid)

### Removed

- The operation registrations `Organization.UpdateAssignment`, `Organization.EndAssignment` and `OrganizationImport.Validate`: no definition calls them (the assignment edit and end actions use `UpdateAssignmentOfPosition` and `EndAssignmentOfPosition`, and the organization import validates through the platform `ImportPreview.Validate`). The methods stay, since the page services still call them. No screen changes.

## 2026-12-04 - SCRUM-1063: Robust DEC B9, MaterialRequisition registered read only for the generic entity provider (hamid)

### Changed

- SCRUM-1063: `MaterialRequisition` is registered in the entity catalog, read only, with `MaterialRequisition.View`, the permission the material requisition list and detail operations check. No definition uses it yet; the material requisition screens are unchanged.

## 2026-12-04 - SCRUM-1053: Robust DEC B10, IRN warehouse choices on the generic entity-options provider (hamid)

### Changed

- The warehouse choice of the new IRN form (`irn-warehouses`) reads the active warehouses through the generic `entity-options` provider over `Warehouse` (label `Code`) instead of the `Irn.Warehouses` operation. Same rows and the same order (by code). The other IRN reads and writes wait for the queued engine inputs.

## 2026-12-04 - SCRUM-1170: Robust DEC B6, the asset active switch on entity.toggle (hamid)

### Changed

- SCRUM-1170 (Robust DEC B6, unit asset): the active switch of the asset list uses the generic `entity.toggle` on Asset `IsActive` instead of `Asset.ToggleActive`. Access is unchanged: neither the operation nor the entity checks a permission. `ModifiedBy` is still stamped by the context. `ToggleAssetAsync` is removed from `IAssetRegisterOperations`. The asset list, head, its related lists and the location options stay on operations.
## 2026-12-04 - SCRUM-1063: Robust DEC B9, material requisition project choices on the generic entity-options provider (hamid)

### Changed

- SCRUM-1063: `mr-projects` (the project choice of the new material requisition form) reads the active projects through `entity-options` over `Project` with `MaterialRequisition.Create`, the permission the `MaterialRequisition.Projects` operation checked. Same rows; the choices are now ordered by name.

### Removed

- SCRUM-1063: the `MaterialRequisition.Projects` operation.

## 2026-12-04 - SCRUM-1165: Robust DEC B12 (LIB) 3a, dead shared partials removed (hamid)

### Removed

- SCRUM-1165: the shared partials nothing renders at run time are deleted: `_BarcodePanel`, `_EquipmentIdentity`, `_RcmErrors`, `_HelpStandardBadges`, `_HelpVisual`, `_HelpNodeTree`, `_PemsResourceHeader`, `_BkChartScripts`, `_BkChartStyles` (pages load the chart bundle with the `script-island` component), the `_PageHeader` and `_Pagination` adapters and the PEMS.UI partials behind them (`_PemsPageHeader`, `_PemsPagination`), with `BarcodePanelViewModel`, `ResourceHeaderViewModel`, `PaginationViewModel`, the types only they used (`PaginationModel`, `PaginationTexts`, `PaginationView`, `PageHeaderModel`, `HelpVisualTreeBuilder`, `HelpNodeTreeItem`). Their golden files and the tests that only checked them are dropped; nothing a user sees changes.

## 2026-12-04 - SCRUM-1154: entity row scope, rules ORed with bypass permissions (hamid)

### Added

- SCRUM-1154 (Robust DEC B4, engine): a registered entity may name ONE row scope, made of rules that are ORed, plus bypass permissions (any one of them lets the user see and write every row).
  - `Owner("OwnerUserId", "Correspondence.Admin", sharedWhenEmpty: true)` is the short form: one owner rule on the user id that stamps new rows.
  - `Rows(s => s.Owner("AssignedToEmployeeId", EntityUserKey.EmployeeId).Owner("ReporterEmployeeId", EntityUserKey.EmployeeId).Owner("AssignedByApplicationUserId", stamp: true).Bypass("A.View", "B.View"))` is the long form: an owner rule per field, each matched by the user id or by the user's employee id.
  - The scope is applied at one query root, `EntityRows.Of`. It covers:
    - the `entity` grid, with its counts and lookups;
    - `entity-options`;
    - the record loader of the edit forms;
    - `entity-aggregate`;
    - the writes by id (`entity.update`, `entity.delete`, `entity.toggle`).
  - A row outside the scope is "not found", never "forbidden". An unknown user matches no owner rule (fail closed). A row without an owner is shared when its rule says so: everyone reads it, and only the bypass writes it.
  - `entity.create` stamps the user's id into the stamped owner fields. Only the bypass may name another owner or leave a shared row. `entity.update` refuses to change a stamped owner without the bypass; reassigning through an owner rule that does not stamp is an ordinary write.
  - A unique rule still compares every row. An entity without a scope is unchanged.
  - `EntityRowRule` is abstract, so membership rules (B11: the user's disciplines; tm: workspace members, watchers) are more subclasses. `EntityRows.In` builds their "value in the user's list" condition.

## 2026-12-04 - SCRUM-1135: the document tables are registered for the generic entity provider (hamid)

### Changed

- SCRUM-1135 (Robust DEC B11): the document tables are readable through the generic `entity` provider, read only, each with the permission its operations check today. B3's reports, executive dashboard and home figures use them.
  - `EngineeringDocument` (EngineeringDocuments.View) adds DocumentNo, Title, Status, CommentStatus, IsActive, CreatedDate, ApprovedDate, PlannedDate and ActualDate.
  - New registrations:
    - `DocumentRevision` (EngineeringDocuments.View);
    - `VDRItem` and `VDRSubmission` (VDR.View);
    - `DocumentAttachment` (OCRProcessing.View): AIStatus, IntakeStage;
    - `Transmittal` (Transmittal.View).

## 2026-12-04 - SCRUM-1062: Robust DEC B9, store requisition warehouse choices on the generic entity-options provider (hamid)

### Changed

- SCRUM-1062: `store-requisition-warehouses` (the warehouse choice of the new store requisition form) reads the active warehouses through `entity-options` over `Warehouse`, by code, with `StoreRequisition.View`, the permission the `StoreRequisition.Warehouses` operation checked. Same rows, same order.

### Removed

- SCRUM-1062: the `StoreRequisition.Warehouses` operation.

## 2026-12-04 - SCRUM-1169: Robust DEC B6, the mechanical equipment active switch on entity.toggle (hamid)

### Changed

- SCRUM-1169 (Robust DEC B6, unit mechanical): the active switch of the mechanical equipment list uses the generic `entity.toggle` on MechanicalEquipment `IsActive` instead of `MechanicalEquipment.ToggleActive`. Access is unchanged: neither the operation nor the entity checks a permission. `ToggleActiveAsync` is removed, and the classification commands return `Mech_Err_*` resource keys in fa and en. Counts, head, the rotating and static lists, and the classification stay on the operation.
## 2026-12-04 - SCRUM-1061: Robust DEC B9, material category, unit and warehouse choices on the generic providers (hamid)

### Changed

- SCRUM-1061: the category, unit and warehouse choices of the material item and stock forms (`material-item-categories`, `material-item-uoms`, `material-item-warehouses`) read `entity-options` over `MaterialCategory` (by name), `MaterialUOM` (by code) and `Warehouse` (by code), active only. The category filter of the material list (`material-item-categories-filter`) reads the `entity` grid over `MaterialCategory`; the page binding reads `materialCategoryId`/`name`. Each keeps the permission the operations checked (`MaterialItem.View`). Same rows, same order.

### Removed

- SCRUM-1061: the `MaterialItem.Categories`, `MaterialItem.Uoms` and `MaterialItem.Warehouses` operations.

## 2026-12-04 - SCRUM-1135: engineering project choices on the generic entity provider (hamid)

### Changed

- SCRUM-1135 (Robust DEC B11, unit eng): the project choices of the engineering screens read `Project` through the generic providers.
  - `eng-dash-projects` (the engineering dashboard filter) uses `entity`, active projects sorted by name. Its operation checked no permission, and neither does `Project`. The `engineering-dashboard` page filter reads `projectId`/`projectName`.
  - `eng-doc-form-projects` uses `entity` and `eng-doc-form-projects-opts` (create and edit engineering document forms) uses `entity-options`. Both list all projects, as before, with the permission `EngineeringDocuments.View`.
  - The unused `EngineeringDashboard.Projects` and `EngDocForm.Projects` are removed from their interfaces and services.

## 2026-12-04 - SCRUM-1156: Robust DEC B6, instrument passport lists and the active switch on the generic entity providers (hamid)

### Changed

- SCRUM-1156 (Robust DEC B6, unit instrument): the instrument passport reads its alarms, control loop and IO points through the generic `entity` grid instead of `InstrumentOperations`:
  - The three lists read Alarm, ControlLoop and IOPoint where `IsActive`. The passport page filters them by `f.instrumentId`, and its id fields and column keys follow the entity keys (`alarmId`, `loopId`, `iOPointId`, `iOType`, `pLCName`).
  - The active switch on the instruments list uses `entity.toggle` on Instrument `IsActive`. Access is unchanged: neither the operation nor the entity checks a permission.
  - `AlarmsAsync`, `ControlLoopAsync`, `IoPointsAsync` and `ToggleActiveAsync` and their row records are removed.
  - The kept commands return `Inst_Err_*` resource keys in fa and en.
  - Calibrations, cause and effect, head, counts, list, the add commands, raise work request and generate calibration work order stay on operations. The engine gaps are tracked in SCRUM-1155.
## 2026-12-04 - SCRUM-1134: VDR project choices on the generic entity provider (hamid)

### Changed

- SCRUM-1134 (Robust DEC B11, unit vdr): the project choices of the VDR screens read `Project` through the generic providers.
  - `vdr-projects` (the VDR list filter) uses `entity` sorted by name, all projects as before, with the permission `VDR.View`. The `vdr` page filter reads `projectId`/`projectName`.
  - `vdr-import-project-options` uses `entity` and `vdr-import-project-options-opts` uses `entity-options`, active projects, with the permission `VDR.View`.
  - `vdr-project-options` (new VDR form) uses `entity-options`, active projects. Its operation checked no permission, and neither does `Project`.
  - The unused `DocumentPage.VdrProjects`, `DocImportPage.VdrProjectOptions` (with its private `ProjectsAsync` helper) and `MdbOptions.Projects` are removed.

## 2026-12-04 - SCRUM-1129: Robust DEC B7, WorkOrder and MaintenanceSpareUsage registered for the generic entity provider (hamid)

### Added

- SCRUM-1129: `WorkOrder` and `MaintenanceSpareUsage` are registered for the generic entity provider, read only, with `WorkOrder.View` (the permission of the WorkOrderPage, WorkOrderDetail and CmmsOperations reads). Every scalar column of the domain is readable; the writes stay on the work order lifecycle service. No definition or table changes.
- Plan row 1164: the engine gap of an `entity.update` step that exposes the row before the change to later steps (status history rows).

## 2026-12-04 - SCRUM-1133: document upload project choices on the generic entity provider (hamid)

### Changed

- SCRUM-1133 (Robust DEC B11, unit document): `document-upload-projects-opts` (the document upload form) and `document-upload-projects` read the active `Project` rows through `entity-options` and `entity`.
  - Access is unchanged: neither the operation nor `Project` names a permission.
  - One visible difference: the form options are now sorted by name.
  - `DocumentPage.UploadProjects` is removed from `IDocumentPagesOperations` and `DocumentPagesOperations`.

## 2026-12-04 - SCRUM-1131: MDR import project choices on the generic entity provider (hamid)

### Changed

- SCRUM-1131 (Robust DEC B11, unit mdr): `mdr-import-project-options-opts` (the upload, rematch and fix-statuses forms) and `mdr-import-project-options` read the active `Project` rows, sorted by name, through `entity-options` and `entity`.
  - Both keep the operation's permission `MDRImport.View`.
  - `DocImportPage.MdrProjectOptions` is removed from `IDocImportPagesOperations` and `DocImportPagesOperations`.

## 2026-12-04 - SCRUM-1127: Robust DEC B7, the job plan tasks on the generic entity grid (hamid)

### Changed

- SCRUM-1127: `job-plan-tasks` (the tasks on the job plan details page) is an entity grid over `MaintenanceTasks` (active tasks, by task number), filtered by the page on `jobPlanId`, instead of the `JobPlanPage.Tasks` operation. Same rows and columns. `MaintenanceTask` is registered read only with `JobPlan.View`.

### Removed

- SCRUM-1127: the `JobPlanPage.Tasks` operation and the uncalled `JobPlanPage.Skills` and `JobPlanPage.Materials` (listed as uncalled by the SCRUM-1097 inventory), with their row records.

## 2026-12-04 - SCRUM-1060: Robust DEC B9, intake project choices on the generic entity-options provider (hamid)

### Changed

- SCRUM-1060: `intake-projects` (the project choice of the intake route form) reads the active projects through `entity-options` over `Project` instead of the `Intake.Projects` operation. The operation checked no permission, and neither does `Project`. Same rows; the choices are now ordered by name.

### Removed

- SCRUM-1060: the `Intake.Projects` operation.

## 2026-12-04 - SCRUM-1130: DCC incoming project choices on the generic entity provider (hamid)

### Changed

- SCRUM-1130 (Robust DEC B11, unit dcc): `dcc-incoming-projects-opts` (the register-incoming form) and `dcc-incoming-projects` read the active `Project` rows, sorted by name, through `entity-options` and `entity`.
  - Both keep the operation's permission `Correspondence.Create` on the data source.
  - `DccIncoming.Projects` is removed from `IDccIncomingOperations` and `DccIncomingOperations`.

## 2026-12-04 - SCRUM-1142: Robust DEC B12 (G10), the sidebar is a registered component (hamid)

### Changed

- SCRUM-1142: the layout draws the sidebar with the registered `sidebar` component (`<pems-sidebar>`), fed by the sidebar builder from the menu definitions. The markup (sections, subheadings, links, icons, badges, active item, collapse) is the one of the former data-driven view; its script moved to `PEMS.UI/wwwroot/pems-sidebar.js`.
- SCRUM-1142: the 834-line legacy `_SidebarMenu.cshtml`, `_DynamicSidebarMenu.cshtml` and the `Features:DynamicSidebar:Enabled` flag are removed; the start-up sync and the navigation menu page always run.
- SCRUM-1142: a menu item takes `"hidden": true`, which inserts it switched off on its first sync (the administrator owns it after that). The eight module menus ship their root section hidden, so the sidebar looks as before; showing them is owner decision SCRUM-1143.

## 2026-12-04 - SCRUM-1107: Robust DEC B7, the crew role choices on the generic entity-options provider (hamid)

### Changed

- SCRUM-1107: `crew-roles` (the role choice of the add-member form) reads the active maintenance roles through `entity-options` over `MaintenanceRole` instead of the `CrewAdmin.RoleChoices` operation. Same rows; the choices are now ordered by name. `MaintenanceRole` is registered read only with `Crew.View`, the permission the operation checked.
- Plan rows 1152 and 1153: two engine gaps found by B7 (a step that inserts one child row per matching row of other entities; a grid column that joins child rows into one text).

### Removed

- SCRUM-1107: the `CrewAdmin.RoleChoices` operation.

## 2026-12-04 - SCRUM-1121: MDB project choices on the generic entity provider (hamid)

### Changed

- SCRUM-1121 (Robust DEC B11, unit mdb): the project choices of the MDB screens read the active `Project` rows through the generic providers.
  - `mdb-project-options` (new MDB form) uses `entity-options`. Its operation checked no permission, and neither does `Project`.
  - `mdb-projects` (the list filter) uses `entity` with the permission `MDB.View`. The `mdb` page filter reads `projectId`/`projectName`.
  - The unused `DocumentPage.MdbProjects` is removed from `IDocumentPagesOperations` and `DocumentPagesOperations`.

## 2026-12-04 - SCRUM-1058: Robust DEC B9, inventory ledger warehouse filter on the generic entity grid (hamid)

### Changed

- SCRUM-1058: `inventory-warehouses-filter` (the warehouse filter of the transaction ledger) reads the active warehouses through the generic `entity` grid over `Warehouse`, by code, instead of the `Inventory.Warehouses` operation; the unused `inventory-warehouses` options source and the operation are removed. `MaterialStock` and `InventoryTransaction` are registered read only with `MaterialItem.View` for the next inventory and material slices. The dashboard counts, low stock, recent transactions and the ledger rows stay on `InventoryOperations` until the generic inputs they need exist (conditional counts, computed comparison, label template, computed columns).

## 2026-12-04 - SCRUM-1068: letter templates on the generic entity provider (hamid)

### Changed

- SCRUM-1068 (Robust DEC B4, approach (a)): the letter template list, the edit form, the save and the activate/deactivate switch run on the generic `entity` grid and the `entity.create`/`entity.update`/`entity.toggle` handlers over the existing `LetterTemplates` table (entity `LetterTemplate`, Correspondence.Approve as before). The save rules of `LetterTemplateService` are definition `required`, `unique` (name per letter type) and `deny` rules with fa+en messages. A new template opens `/f/letter-template-create`; the old `LetterTemplate/Edit` address goes there. The status column reads `isActive`. The token check (`LetterTemplatePage.CheckTokens`, run as the handlers' `validate`) and the sample preview stay operations: no generic input expresses them yet. `LetterTemplateSeeder` stays: a reference-data binding needs a stable key the table does not have.

## 2026-12-04 - SCRUM-1119: transmittal project choices on the generic entity provider (hamid)

### Changed

- SCRUM-1119 (Robust DEC B11, unit transmittal): `transmittal-projects-opts` (the new transmittal form) and `transmittal-projects` read the active `Project` rows through `entity-options` and `entity`, instead of `DocumentPage.TransmittalProjects`.
  - Both keep the permission the operation checked (`Transmittal.Create`) on the data source.
  - One visible difference: the form options are now sorted by name.
  - The unused operation is removed from `IDocumentPagesOperations` and `DocumentPagesOperations`.

## 2026-12-04 - SCRUM-1099: G3 baseline lowered (hamid)

### Changed

- SCRUM-1099: `tools/module-guard/g3-baseline.json` is lowered with `g3_literals.py --update` on main. The help seeders that left code (`HelpContentSeeder`, `HelpVisualSeeder`) or kept only standard records (`HelpKnowledgeSeeder`) drop out, so the baseline goes from 2,587 to 1,645 Persian-only literals in 212 files. On a conflict in this file, take main's version and rerun `--update`.

## 2026-12-04 - SCRUM-1144: Robust DEC B6, maintenance master data on the generic entity providers and handlers (hamid)

### Changed

- SCRUM-1144 (Robust DEC B6, unit mmd): the maintenance master data page reads and writes its reference tables through the generic engines instead of `MaintenanceMasterDataOperations`:
  - Nine creates (group, skill, qualification, certification, maintenance type, strategy type, equipment class, standard reference, condition priority mapping) use `entity.create`. The required fields, defaults and duplicate rules are the same. The duplicate checks now ignore case.
  - Fifteen toggles use `entity.toggle`, and the condition priority update uses `entity.update`.
  - Nine grids use `entity` and five choice lists use `entity-options`. Joined columns are now separate lookup and field columns. Choice labels are a single property: groups show the name, standards and profiles show the code.
  - All titles, labels and messages are fa+en.
  - The unused methods are removed from the service and `IMaintenanceMasterDataOperations`. The remaining operations return resource keys (`Mmd_Err_*`) in fa and en.
  - Kept on operations until the engines can do them: the lists that join a table under another permission, create sub-group, move group, create maintenance activity, create evaluation profile and add evaluation limit.
## 2026-12-04 - SCRUM-1093: discipline fields for the generic entity layer, isLetter in the expression language (hamid)

### Added

- SCRUM-1093 (Robust DEC B5): the expression language has `isLetter(text)`. It is true when the text is not empty and every code point is a letter, in any script. It is the same on the server (`Expression.cs`) and in the browser (`pems-expr.js`), and is proven by nine shared cases in `tools/js-tests/expression-cases.json`. The discipline definitions use it for the one-letter transmittal code.

### Changed

- SCRUM-1093: the `Discipline` registration also writes `IsActive` (activate and deactivate through `entity.toggle`) and `CreatedDate` (set by `entity.create`). `EngineeringDocument` also reads `DisciplineId`, for the documents count of the discipline list. No existing definition changes yet.

## 2026-12-04 - SCRUM-1109: Robust DEC B7, the carried items of a shift handover on the generic entity grid (hamid)

### Changed

- SCRUM-1109: `shift-handover-items` (the carried items on the shift handover details page) is an entity grid over `ShiftHandoverItems`, filtered by the page on `shiftHandoverId`, instead of the `ShiftHandoverPage.Items` operation. Same rows and columns, in the same order (by item id). `ShiftHandoverItem` is registered read only with `ShiftHandover.View`. The fa title of the data source is now Persian.

### Removed

- SCRUM-1109: the `ShiftHandoverPage.Items` operation and its `ShiftHandoverItemRow`.

## 2026-12-04 - SCRUM-1148: the service inventory counts operation calls nested in wrappers (hamid)

### Fixed

- SCRUM-1148: `tools/definition-audit/service_inventory.py` now counts every object with a plain `model` and `action` name as an operation call, wherever it is nested. That covers the datasets of the pdf provider and an operation `precondition`; bindings such as `"field:model"` are not counted. `Barcode.LabelPdf`, `Barcode.LabelSheet`, `LetterPdf.Record`, `PartCatalogueRequest.PrintRecord` and `Licence.BuildEntitled` were wrongly listed as called by no definition. The snapshot in `docs/audit-snapshots/SCRUM-1097/` is regenerated on today's main: 1,788 of 5,286 definitions call one of 1,572 operations, and 19 operations are called by none.

## 2026-12-04 - SCRUM-1118: technical query project choices on the generic entity provider (hamid)

### Changed

- SCRUM-1118 (Robust DEC B11, unit tq): the project choices of the technical queries now read `Project` through the generic providers instead of `TechnicalQueryPage.ProjectChoices`:
  - `tq-projects`, the raise form's options, uses `entity-options` on active projects.
  - `tq-projects-filter`, the list page's project filter, uses `entity` with `where IsActive`. The page filter reads `projectId`/`projectName`.
  - Access is unchanged: the operation checked no permission, and neither does `Project`.
  - One visible difference: the form options are now sorted by name.
  - The unused `ProjectChoicesAsync` is removed from `ITechnicalQueryOperations` and `TechnicalQueryOperations`.

## 2026-12-04 - SCRUM-1055: Robust DEC B10, procurement package project choices on the generic entity-options provider (hamid)

### Changed

- The project choice of the new procurement package form (`procurement-package-projects`) reads the active projects through the generic `entity-options` provider over `Project` instead of the `ProcurementPackage.Projects` operation. Same rows (active projects, id and name); the choices are now ordered by name. The other procurement reads and writes wait for the queued engine inputs.

## 2026-12-04 - SCRUM-1052: Robust DEC B10, PO project choices on the generic entity-options provider (hamid)

### Changed

- SCRUM-1052: `po-projects` (the project choice of the new purchase order form) reads the active projects through `entity-options` over `Project` instead of the `PurchaseOrder.Projects` operation. Same rows; the choices are now ordered by name. The other PO reads and writes wait for the generic engine inputs (vendor read grant, label template, conditional counts) and stay on their operations until then.

## 2026-12-04 - SCRUM-1100: meetings on the generic entity layer (hamid)

### Changed

- SCRUM-1100: the meeting list and head are entity grids over `Meetings`, with the project name as a lookup and the attendee and action-item counts as counts. Scheduling a meeting, updating its minutes, adding an attendee and marking attendance are `entity.create` and `entity.update`. The minutes form loads its row from the entity catalog. `Meeting`, `MeetingAttendee` and `TaskItem` (read only) are registered with no permission, as before. The attendees list and the action items stay operations: the attendee name is an employee name that every signed-in user saw, and adding an action item notifies the assignee.

### Removed

- SCRUM-1100: `IMeetingService`, `MeetingService` and `MeetingDtos`.

## 2026-12-04 - SCRUM-1114: Robust DEC B12 (G10), the sidebar is a menu definition (hamid)

### Changed

- SCRUM-1114: the 122 sidebar items (105 links, 9 sections, 8 subheadings) ship as the menu definition `menu/core/sidebar-menu.json` with the same keys, order, titleKey, icon, rule, target, badge and active matching; `NavigationMenuDefaults.All` reads it instead of listing the items in C#. The start-up sync feeds the published menu definitions only.
- SCRUM-1114: the visibility catalogue of the navigation visibility page (12 modules, 26 CmmsIntegration items with their permission resource, label, order and the Maintenance Planning subgroup) is the `visibility` block of the same definition; `NavigationCatalog` keeps its members and reads it.
- SCRUM-1114: the `menu` kind takes `activeControllers` and `activeArea` on an item and an optional `visibility` block; existing menu definitions are unchanged.

## 2026-12-04 - SCRUM-1108: Team registered for the generic entity provider (hamid)

### Added

- SCRUM-1108 (Robust DEC B5): `Team` is registered in `EntityCatalogDefaults` with the permissions the Team operations check (read `Team.View`, create `Team.Create`, edit `Team.Edit`). Its readable fields are Code, Name, MaintenanceGroupId, SupervisorEmployeeId, Shift, ParentTeamId, NodeKind, IsActive and CreatedDate. Nothing is writable yet. Definitions may now read teams with `entity` and `entity-options` (for example a team choice), and no existing definition changes.

## 2026-12-04 - SCRUM-1099: G3 ratchet on Persian-only C# literals (hamid)

### Added

- SCRUM-1099: `tools/module-guard/g3_literals.py` runs in the module-guard workflow. It counts, per product C# file (tests, EF migrations and generated files excluded), the string literals that hold Persian letters and are not paired with English. A pair is a `"fa"` key, a `TranslatableText`, a `xFa =` twin, or an English literal on the same line. The check fails when a file goes above its row in `tools/module-guard/g3-baseline.json`: 2,587 literals in 215 files today. `--update` only lowers the baseline, and `--report` lists the files.

## 2026-12-04 - SCRUM-1097: Robust DEC service-method inventory per family (hamid)

### Added

- SCRUM-1097: `tools/definition-audit/service_inventory.py` lists, for each definition family, the definitions that still call a hand-written operation (G1), the `[PemsOperation]` methods they call with their interface and implementing classes, the DbSets those classes touch, and the candidate seeders. It also lists the operations no definition calls. It reads the working tree, or a git ref with `--ref` (so it works in a sparse checkout). The snapshot is `docs/audit-snapshots/SCRUM-1097/`: 1,795 of 5,197 definitions call one of 1,581 operations, and 23 operations are called by none.

## 2026-12-04 - SCRUM-1096: Robust DEC approach (a) conversion recipe (hamid)

### Added

- SCRUM-1096: `docs/how-to/build-a-module-as-data.md` section 5 explains how to convert a legacy family to Robust DEC with approach (a). The reads and writes move from hand-written operations to the generic `entity` providers and `entity.*` handlers over the same tables. Rules move into the definitions, texts are fa+en, the service and its seeders are removed, and engine gaps get their own issues. The `meeting` pilot is the worked example.
## 2026-12-04 - SCRUM-1095: Robust DEC B6, the equipment and asset entities for the generic provider (hamid)

### Changed

- SCRUM-1095: the entity catalog reads every scalar column of `Equipment` and registers the maintenance master data tables (equipment classes, maintenance types, strategy types, activities, failure modes, PM templates, standard references, certifications, evaluation profiles and limits, condition priorities) with the MaintenanceMasterData permissions, and the instrument alarms, calibrations, cause and effect rows, control loops, I/O points, barcodes, criticality assessments, their evidence and the equipment criticality as read-only entities with the view permission of their operations. No definition or table changes.

## 2026-12-03 - SCRUM-1039 to 1042: Robust DEC batch B0 (hamid)

### Changed

- SCRUM-1039: a reference list that writes into another module's record type (its key does not start with that record type's module prefix) is applied after that module's lists. The ERM indicator rows ship as `erm-risk-indicators`, so switching `erm` off hides them. The maturity criteria lists of corp-strategy and erm now also apply after the `maturity-*` lists.
- SCRUM-1040: outside the Development environment the start refuses `Definitions:Ownership:{kind}=files` and names the kinds (fa and en); hot reload from files stays a development tool.

### Removed

- SCRUM-1041: 40 per-screen scripts and styles that no view, component, definition, C# file or test loads any more: 28 under `js/views` and 12 under `css/` and `js/`, left over from the converted letter, equipment, work order, warehouse, team, DCC and admin screens.
- SCRUM-1042: the stray `WebApplication1/` Razor Pages template (not in the solution). `legacy-trash/` stays as retired reference material.

## 2026-12-03 - SCRUM-1037: the definition kind harness knows the module kind (hamid)

### Fixed

- `DefinitionKindHarnessTests` maps `ModuleDefinitionKind` to `module`; its sample is the shipped `module/core` definitions.

## 2026-12-03 - SCRUM-1036: the org chart test follows the d3 rebuild (hamid)

### Fixed

- `OrgChartTests` expects the chained `.exportImg({ full: true })` and `.exportSvg()` of the d3 org chart.

## 2026-12-03 - SCRUM-1035: the layered diagram passes the literal-text gate (hamid)

### Fixed

- `PemsLayeredDiagram` keeps its C# in `@code` helpers (`Title`, `Targets`, `ToneOf`, `FirstLineY`, `Shape`), so the ADR-0008 literal-text gate passes; the drawn diagram does not change.

## 2026-12-03 - SCRUM-1025: two tests follow the `variant` rename (hamid)

### Fixed

- `FormEngineTests` sets `FormDefinition.Variant` and expects the error at `/variant`, so `PEMS.Tests` builds again; `DataGridTests` looks for `kpiVariant` and `VARIANTS` in the grid script.

## 2026-12-03 - SCRUM-1024: the component look input is `variant`, base variant `default` (hamid)

### Changed

- Typed Baseline: the look input every component and form takes is `variant` (was `type`), written as `data-pems-variant`; `variant: "default"`, or no variant, is the baseline look byte for byte.
- Data grid, matrix, stepper (`StepperVariants`), content blocks and form definitions name their look property `Variant`; the grid script maps `VARIANTS`, the CSS scopes by `[data-pems-variant]`.
- Every page definition, region tab group and the entity-list / entity-matrix component definitions write `variant`.
- A definition written before the rename keeps its look: a look `type` on a component that gives `type` no meaning of its own (not a button) is read as `variant`.
- Guideline 02 section 1, chapter 7, AGENTS.md and the rebaselining skill say `variant`; a rebaselining look gap is closed by a variant.

## 2026-12-03 - SCRUM-1021: the Typed Baseline final build is green

### Fixed

- Two UI test files compile again (string literals with real line breaks, a raw string with too few `$`).
- The chat panel and rich-text merge fields keep Persian text readable in their JSON (relaxed encoder, as `PemsJson`).
- No literal text in components: matrix toggles, button runs and the side navigation compute in `@code`; the grid pager and dialog close labels are fa/en texts.
- The data grid stylesheet uses theme tokens only; the grid no longer falls back to a browser `confirm`.
- The day-labour request grid lists the `description` field it searches, so every shipped definition loads again.

## 2026-12-03 - SCRUM-947: a suggestion on the first line of a text area

### Added

- `suggest.firstLine: true` lets a suggestion sit on a text area (one without item rows): only its first line is the typed text (`{value}`), and only a change of that line asks again (the baseline part request read its free text from the first line of the attributes). Other suggestions are unchanged.

## 2026-12-03 - SCRUM-1016: an organization chart from rows

### Added

- The registered `pems-org-chart` component now uses the vendored MIT `d3-org-chart` runtime for both team and flat `rows` data. Its generic `presentation` input exposes layout direction, compact layout, initial expansion, paging, search/highlight/centering, pan/zoom/fit, expand/collapse, fullscreen, SVG/image export and non-hierarchical connections; it remains read-only. An empty row subtitle shows the vacant badge, and `treeUrl` remains optional for rows.

## 2026-12-03 - SCRUM-1015: form sections as tabs

### Added

- A form section may say `"presentation": "tab"`: consecutive tab sections share one tab strip, one tab per section titled by the section title (the baseline help article forms had English and Persian tabs). The tab with the first field error opens, and a required field in a closed tab opens its tab when the form is sent. Plain and card sections render as before.

## 2026-12-03 - SCRUM-947: row details in a list

### Added

- A data grid input `rowDetail` (`key`, `column`, `columns`, `toggleLabel`): each row with items in the array value `key` gets a count button that opens and closes a small table of those items under the row (the baseline MRS import review showed the original Excel headers this way). Without it a grid draws as before.

## 2026-12-03 - SCRUM-893: a form that saves each change

### Added

- `autoSave.onChange: true` also saves a form shortly after each change, not only every `seconds` (the baseline permission matrix saved each tick at once); a change made during a save is saved right after it. Without it a form saves as before.

## 2026-12-03 - SCRUM-947: a suggestion and a check under a field

### Added

- A text field may declare `suggest` (`source`, `fill`, `labelField`, `ambiguous`): once the user stops typing it reads a local `/d/` source (`{value}` the text, `{name}` another field) and fills the fields named in `fill` from the one item found, or lists several as candidates to pick under the "ambiguous" note (the baseline technical-class suggestion). A late answer for older text is dropped.
- A text, number, date or select field may declare `check` (`source`, `columns`, `toneField`, `tones`, `found`, `empty`): a read-only result under the field, the items found as lines in the tone of their value, refreshed when the field or a field named in the source changes (the baseline duplicate, part-number and manufacturer checks and the part-number format preview). It never writes a value. A field without either is unchanged.

## 2026-12-03 - SCRUM-845: personal settings of a list and a reading pane

### Added

- A `data-grid` may declare `settings`: a Settings button whose panel lets each user choose the reading pane (`off`, or `side`: a row opens beside the list, the page of `previewUrl` or the row's own view link, following the keyboard cursor), "mark as read when opened" (the post row action `markReadAction` runs quietly and the row loses its emphasis), "ask before deleting" (the confirmation of the row and bulk action `confirmAction`), page size (`pageSizes`), density, keyboard shortcuts on or off, and the chosen and frozen columns. The choices are kept per user in the browser and, with a `viewsKey`, in the saved views store on the server (`{viewsKey}.settings`), so they follow the user (the baseline letters settings). A grid without `settings` is unchanged.

## 2026-12-03 - SCRUM-890: data-view flags and a week of lanes

### Added

- A `data-view` may name `fields.flags` and list `flags` (`value`, `label`, `tone`, `dayCount`): a card or calendar chip whose row carries a flag (overdue, conflict) shows it as a mark in its tone, and each calendar day shows counts such as "2 Overdue" (the baseline maintenance calendar).
- `lanes: true` shows the week and day calendar as lanes (the `group` field; order from `groups` or `groupsUrl`) across the days; dragging a chip to another cell, or Alt+arrows (left/right a day, up/down a lane), posts `{ id, date, to }` with the `moveFields`. The month grid is unchanged; without flags or lanes the configuration is unchanged.

## 2026-12-03 - SCRUM-845: a template picker that reopens the form

### Added

- A select field with `reload: true` opens the form again with the chosen value in its address (`?{name}={value}`), so the form's load and pre-fill read it (the baseline compose "template" picker). The value is not handed to the action. A form without other changes leaves without the leave warning.

## 2026-12-03 - SCRUM-996: item rows for a textarea field

### Added

- A `textArea` field may declare `itemRows`: its lines are edited as a table of rows with Add item and Remove (the baseline MR item rows). Columns are `text`, `number` or `lookup`; a lookup column suggests the items of a local `/d/` data source for the typed text (`{q}`), keeps a value that is not an item and marks it "not catalogued", and fills the empty columns named in `fill` when an item is chosen. The post is unchanged (one line per row, values joined by ` | `), and without script the textarea stays. Without `itemRows` the field is unchanged.

### Changed

- The form side panel (SCRUM-995) also fills the panes of a form opened later in the shared form dialog.

## 2026-12-03 - SCRUM-995: a form side panel and "save and next"

### Added

- A form definition may declare `panels`: tabs beside the fields, each bound to one field. A `files` panel previews the files chosen in a file field (pdf and images in the browser, nothing uploaded before the post); a `rows` panel lists the rows of a `/d/` data source for the field's value (`{value}`), each a link when `href` is given. `panelsRegion` puts the tabs in a region of the form layout (the side column); without it they follow the fields. Without panels the form is unchanged.
- A submit action with `next` opens the empty form again after it succeeded (the baseline "Register and next"); `keep` names the fields whose values fill the next form (the baseline "keep the sender").

## 2026-12-03 - SCRUM-889: a KPI tile that opens its rows

### Added

- A `kpi-tile` with `items` opens a list of those rows under it when clicked (the baseline "vendors at risk" chip); a page fills the rows from a data source with the `navItems` binding. Without items the tile is unchanged.

## 2026-12-03 - SCRUM-889: conversation Expand all and Collapse all

### Added

- A comments thread with `collapsible: true` folds every message to its head line (open at first) and has Expand all and Collapse all above it, as the baseline conversation view. The buttons are a new generic page action, `open-all`, that opens or closes the folded parts it names.

## 2026-12-03 - SCRUM-944: the report switch marks the current report

### Changed

- In `content-blocks` with `type: "buttons"`, the button of the current page is primary and the others outline, as the baseline report switch; when no button is the current page, the first is primary.

## 2026-12-03 - SCRUM-944: tile grids by row, notices by record, entity fields for reports

### Changed

- A page part with both `each` and `col` puts every row in its own column (and its own card), so repeated tiles form a grid as at the baseline.
- A record binding without `map` gives the row to the part only when the component takes `values` (the record view); a content block shown by `showWhen` no longer fails.

### Added

- Definitions may read the Forwarded time of a security event, whether a storage route is active, and the project of an engineering document (for the Documents count of a project), with the permissions of their lists.

## 2026-12-03 - SCRUM-889: card tab links, link buttons, record notices and empty fields

### Added

- A card link of `content-blocks` may name a `tab` of the page: the link selects that tab (the baseline "View all" of a summary card).
- `content-blocks` with `type: "buttons"` draws a run of links as a row of buttons, the first one primary (the baseline quick actions); without it the run stays tabs.
- A record-view notice may have a fixed `text` and a `when` record property that must be true (the baseline "Email is off" note); a record view without a hero takes `notices` too.
- A record-view field may set `emptyText`, and `emptyHref` with `emptyLabel` for a link to fill it (the baseline "No preview yet. Upload a file").

## 2026-12-03 - SCRUM-937: partial grid texts, column links by row value, filter "All" per select

### Changed

- A grid's `texts` may hold only the texts a page changes; every other text keeps its English and Persian default (before, a texts block needed all eighteen).
- A grid column `href` may use `{raw.field}`, another value of the row, as a row action does (a title that opens its letter).
- A select of the page filters may set `allText` for its empty choice (the baseline "All projects"); without it the bar's "All" stays.

## 2026-12-03 - SCRUM-944: page engine layout, card, each, showWhen and chart inputs

### Added

- A page part may set `col` (widths by screen: `xs`, `sm`, `md`, `lg`, `xl`, `xxl`) so parts share a row of the page grid, as at the baseline; `"row": "new"` starts a new row. A hidden part leaves no empty column.
- A page part may set `card: { title }` to sit in a content card with a heading.
- The new `each` binding repeats a part once per row of a data source, with `map` feeding its options (for example one KPI tile per discipline).
- A record binding may set `showWhen`, an expression over `record`, to hide the part (for example a card with no failures).
- The chart binding takes `kind: "gauge"` with `valueField`, `unit`, `decimals` and `centerLabel`, plus `monthly`, `colors` (palette tokens by label), `centerLabel` and `othersLabel` (fold the rows after `top`). The entity chart passes them on.

## 2026-12-03 - SCRUM-937: the baseline grid pager

### Fixed

- The data grid pager is back to the baseline: First, Previous, Next and Last, the "Rows per page" label, "Page x of y", and the status "Showing 1-20 of 57 records" on a list of more than one page. All texts are in English and Persian, and a page may replace them.

## 2026-12-03 - SCRUM-927: maintenance calendar Day, Week and Month

### Changed

- The maintenance calendar has Day, Week and Month links again, as at the baseline. The calendar shows the span of the address (`?span=day|week`); the default is the month. Day by day (the timeline) stays.

## 2026-12-03 - SCRUM-942, SCRUM-943: badge tones by value and kpi tile format

### Added

- Data grid badge columns take `tones` (value to success, danger, warning, info or neutral), as the record view badges do. Without a map, a badge keeps the tone guessed from its word.
- The kpi tile takes `format` (`percent` adds the sign to a stored value) and `emptyText` (for example N/A instead of the dash). Without them the tile is unchanged.

## 2026-12-03 - SCRUM-931: one rebaselining audit environment per session

### Changed

- Developer tooling only. `npm run rebaseline:local` now gives each worktree (session) its own ports (the first free pair from 5102), its own copy of the current audit database (`PEMS_AUDIT_REBASE_<SESSION>`), its own state and logs, and its own host names (`<session>-old.localhost`, `<session>-new.localhost`). Parallel sessions no longer overwrite each other's definitions or sign-ins. `npm run rebaseline:stop` stops only the apps of its own session (`-All` stops every session, `-DropDatabase` drops the copy).

## 2026-12-03 - SCRUM-894: links into forms carry the values the form reads

### Fixed

- Change status on the task details page now carries the task (`taskItemId`), and Assign on the strategy details page carries the strategy (`strategyId`). Before, both sent `id`, which these forms do not read, so they opened empty. The engineering document Comment and Upload shortcuts already send `documentId` (SCRUM-889). A test now checks every link from a shipped page into a shipped form against the names the form reads.

## 2026-12-03 - SCRUM-948: generic import preview

### Changed

- The strategy, tag assignment and organization imports validate first and open the import preview page (rows read, accepted, rejected, the row messages); the valid rows are committed from the kept file by a token, as in the baseline. Other imports can join by registering one more preview kind.

## 2026-12-03 - SCRUM-937, SCRUM-938, SCRUM-939: Typed Baseline, components back to their baseline look

### Changed

- The data grid, region tabs, content blocks, page filters, record view, file preview, single-row grids and the stepper render as at the baseline (1cb3670a) when no type is set.
- The SCRUM-846 restyle is the general type `minimal` (grid, tab group via `tab.type`, content blocks, page filters, record view, file preview, single-row KPI grid); `strip` on navigation content blocks, `toolbar` on single-row action grids and `icons` on the stepper keep the other looks.
- New inputs replace id rules and placement rules: grid `fit`, `facets`, `dockLinks`; stepper `orientation` (`vertical`); live tab counters are opt-in with `tab.showCount: true`.
- The screens that used these looks (equipments, eng-docs, engineering document, VDR and task details, equipment passport, maintenance master data) declare them in their definitions.
- SCRUM-929: every data grid has Reset columns again (last item of its Columns panel): it forgets the widths, hidden and pinned columns and density the user chose.
- SCRUM-927: the data-view calendar takes a `span` input (`month` default, `week`, `day`); previous and next move by the span and drag to reschedule works in each.
- SCRUM-932: a checkbox matrix field can show row toggles, column toggles and a row filter (`rowToggles`, `columnToggles`, `rowFilter`, all off by default); entity counts can match on another field (`parentKey`); the permission matrix uses both again.
- SCRUM-939: a link to a form opens the form's own page by default, as at the baseline; a form with `"openIn": "dialog"` opens in the shared form dialog (owner decision G-12). A select becomes searchable from 8 choices, as at the baseline, or always with the field input `searchable: true`.

## 2026-11-29 - SCRUM-845: definition-driven form regions and section surfaces

### Changed

- Form definitions can place sections in validated responsive regions with 12-column spans and per-section field columns.
- Form sections can opt into the existing registered content-card surface while plain sections keep their previous output.
- The letter composer now describes its main/aside composition and card sections only through form definition inputs.

## 2026-11-28 - SCRUM-851: Jira Step 0 and issue-type work-block rules

### Changed

- Every SCRUM work item description must begin with `Step 0: read AGENTS.md and docs/guidelines/README.md first.`
- Task/Story work audits all open issues, includes related open Bugs and finishes them first; a Bug-led block audits only related open Bugs and never pulls in Tasks/Stories. In Review, Done and Cancelled count as closed, while On Hold is conditionally closed.
- Jira work comments and commit co-author trailers identify the acting agent while retaining the real user attribution.
































































































## 2026-11-21 - SCRUM-679: incoming registration lookups as data sources

### Changed
- The seven lookups of the incoming correspondence registration form (parties, thread of a party, outgoing letters to answer, links, people, next number, duplicate hint) are data sources (/d/dcc-*) over IDccOperations with the Correspondence Create floor and the confidential rule of the thread; the page script reads the items (the search text is sent as term). The registration itself (several files with roles, field by field answer with the duplicate letter) stays on the controller until an action can answer structured errors (gap). Not compiled in this step; tests not run.

## 2026-11-21 - SCRUM-714: personal correspondence cartable writes as definitions

### Changed
- The writes of the cartable (display settings, tags, delegations, routing rules, contact groups, reminders) are definitions (/a/cartable-*) over ILetterCartableOperations with the old rules and texts; the page script posts to the action host, shows the text of a refused command and the host reads a list of plain values in a JSON body as one comma separated text. The reads (settings, tag tree, delegations, rules, contacts, groups, reminders) and the report stay on the controller until a data source can answer one object (gap). Not compiled in this step; tests not run.

## 2026-11-21 - SCRUM-742: batch 9 status in the batch sheet

### Changed
- Batch 9 (documents, VDR, letters) status: 16 of 18 In Review; DCC and LetterCartable stay open; what was not compiled.

## 2026-11-21 - SCRUM-718, 761: new MDB and new VDR item forms as definitions

### Changed
- The new MDB and the new VDR item (manual entry) pages are form definitions (/f/mdb-create, /f/vdr-create, the old addresses redirect) over operations; the project, vendor, equipment and purchase order lists are options of an operation with the same rows as before. The VDR form needs VDR.Create. Compile and tests not run in this step (owner instruction).

## 2026-11-21 - SCRUM-690: delete document, delete attachment and new revision as definitions

### Changed
- Deleting a document from the list, deleting an attachment and creating a new revision are definitions (/a/eng-doc-delete, /a/eng-doc-delete-attachment, /a/eng-doc-create-revision) over IEngineeringDocumentOperations with the same revision rules (highest number plus one, previous revision superseded, frozen refusal, triggering comment link). Delete needs EngineeringDocuments.Delete, the attachment delete Edit, the new revision Create. Not compiled in this step (owner instruction).

## 2026-11-21 - SCRUM-716, 683: letter bulk actions, empty trash, reminders and saved filters as definitions

### Changed
- The bulk action of the letter list (star, submit, archive, trash, restore, read, tags), the empty trash, the manual reminder run and the saved filters of the document register are definitions (/a/letter-bulk, /a/letter-empty-trash, /a/letter-send-reminders, /a/saved-filter-*) over operations with the old rules and texts; a bulk action comes back to the list the user was on. Ported controller tests to the operations. Not compiled in this step (owner instruction: no heavy build); tests not run.

## 2026-11-22 - SCRUM-775, 776, 777, 778: four new inputs of the screen engines (batch 1b, written, not built or run)

- `file-preview` takes `annotationsUrl`, `saveUrl`, `deleteUrl`, `fileId` and `Texts`: pins and notes on PDF pages and images saved through a stored action (`pems-annotate.js`); `entity-file-preview` passes them on.
- `field` of kind `richText` takes `mergeFields` (a list of `{ value, label }` of the form definition): the editor shows an "insert field" picker that inserts `{{value}}`; the form check validates the names; record-view templates already merge the tokens (SCRUM-624).
- `data-view` gantt bars and timeline cards move and resize by mouse, touch and keyboard and post `{ id, start, end }` to `moveUrl` (a stored action keeps the guards of the edit form).
- New component `chat-panel` (`historySource`, `askAction`, `clearAction`) and `pems-chat.js`; the chat assistant page definition uses it.


## 2026-11-21 - SCRUM-719, 762, 761, 716: workbook uploads, VDR submission file and letter attachment as definitions

### Changed
- The MDR and VDR workbook uploads (the staged batch opens in its review), the VDR Files tab upload and the letter attachment upload are definitions (/a/mdr-import-upload, /a/vdr-import-upload, /a/vdr-submission-file, /a/letter-upload-attachment) over operations with the old permissions, folders and texts. Web and tests compile; tests not run (end of batch).

## 2026-11-21 - SCRUM-685: document upload into the AI intake queue as a definition

### Changed
- The multi-file upload of the document upload page is a definition (/a/document-upload) over IDocumentUploadOperations with the same role gate as the Import Center card, the same intake queue and the same message. Web and tests compile; tests not run (end of batch).

## 2026-11-21 - SCRUM-753: table extraction review commands as definitions

### Changed
- Staging a table for review, confirming a row (matched, bulk, by tag) and rejecting a row are definitions (/a/table-extraction-*) over ITableExtractionOperations with the old permissions and texts; the staged batch opens in the review page. Web and tests compile; tests not run (end of batch).

## 2026-11-21 - SCRUM-685, 690, 761: files in operations (optional file, many files); comments and sheets with attachments as definitions

### Changed
- An operation may take an optional file (OperationFile?) or every file of a form field (IReadOnlyList of OperationFile); the action's upload profile checks each file, empty file parts count as no file. The comment and reply forms with attachments of the engineering document and VDR pages and the VDR comment sheet and reply sheet uploads are definitions (/a/eng-doc-comment-*, /a/vdr-comment-*, /a/vdr-*-sheet) over IDocumentFileOperations (same folders and rows). Compile and tests not run (owner instruction).

## 2026-11-21 - SCRUM-718, 760, 719, 762, 689: MDB, transmittal, MDR and VDR import review, document intelligence commands as definitions

### Changed
- The commands of the MDB details page, the transmittal details page (send, cancel, reissue, response, acknowledgement), the MDR and VDR import review (row toggle, commit, discard, discipline and status fixes) and the document intelligence review (classification, tag links, stage, comments) are definitions (/a/mdb-*, /a/transmittal-*, /a/mdr-import-*, /a/vdr-import-*, /a/eng-intel-*) over operations that keep the permission of the controller action they replace. An operation that returns an id now offers it as {result} to the redirect (a reissued transmittal opens the new draft). The stage change message no longer names the stage. Compile and tests not run (owner instruction).

## 2026-11-21 - SCRUM-690: engineering document lifecycle commands as definitions

### Changed
- Freeze, unfreeze, hold, release hold, submit, check, inter-discipline answer, approve, reject, issue, return for revision, client response, comment action status and the relationship analysis are definitions (/a/eng-doc-*) over IEngineeringDocumentOperations. They keep the status rules and messages of EngineeringDocumentsController, the module permission floors, the own-discipline rule of the approval and its separation-of-duties guard. The details page posts to them. The list, details, create, edit, delete, attachments, the new revision and the comments with files stay on the controller (15 actions).

## 2026-11-21 - SCRUM-761: VDR review, hold and details commands as definitions

### Changed
- The review steps (start the review, the discipline answer, the lead decision, return to the vendor), the details edit, hold and release, the deactivation and the comment action status of the vendor document register are definitions (/a/vdr-*); the review steps are the operations of IVdrWorkflowService itself, the rest of IVdrOperations; the module permissions are the floors (a refused user gets the 403 page instead of a message). The two legacy number generators of the controller (the numbering page already uses definitions) are removed. An error of any action definition now brings the user back to the address of the action (when it can be resolved from the posted values) instead of the home page. The list, details, create and the actions with files stay on VDRController (10 actions).

## 2026-11-21 - SCRUM-716, 715: letter commands as definitions

### Changed
- The letter details commands are definitions (/a/letter-*) over ILetterOperations: the response requirement, star, recipients, tags, the review steps, issue, close, the draft edits, referrals, signature, and the send, archive, approver change and draft discard of the compose workspace. Every action on a letter still asks first whether the user may see it; a refusal is the 403 page. The list, the details page, create, reply, the composer's own JSON endpoints, the bulk bar and the files stay on LetterController (17 actions) and LetterComposeController (10). The controller tests of the review steps and of the compose lifecycle were ported to the operations, and the template permission test now reads the operation catalog.

## 2026-11-21 - SCRUM-717: letter templates as definitions

### Changed
- The template list (/p/letter-templates), the edit form (/f/letter-template-edit, which loads the saved template through the new form load input), the save and the activate and deactivate are definitions over ILetterTemplateOperations (floor Correspondence.Approve). The preview of a template with sample values stays on LetterTemplateController (1 action).

## 2026-11-21 - SCRUM-818: a form loads its saved values from a read operation

### Changed
- A form definition may name a read operation in load (model, action, args). /f/{key}/{id} runs it and fills the fields of the same name from the first row, answers 404 when the id gives no row, and the definition is checked like a data source (the operation, its arguments and their sources). Tests: FormLoadTests. This unlocks the edit forms of the converted screens (letter templates, job plans, meeting minutes, part catalogue requests) and the large letter and document controllers.

## 2026-11-21 - Login screen branding

### Changed
- Redesigned the login page as a responsive bilingual industrial-style showcase using the local PEMS icon, reusable PEMS components, and the existing authentication flow.


## 2026-11-21 - SCRUM-684, 686, 732: document revisions, document workflow and OCR processing as definitions

### Changed
- The three screens are page definitions (/p/document-revisions, /p/document-workflow, /p/ocr-processing; the old addresses are routed) over IDocumentFlowOperations. The check, approve and reject of a document are the operations of IDocumentWorkflowService itself (actions document-check, document-approve with the separation-of-duties guard and the Approve floor, document-reject); the OCR retry is the action ocr-retry (floor OCRProcessing.Create), also used by the document details page. The queue rows show Check, Approve or Reject by their status. The orphan Create redirect of DocumentRevisions is gone (nothing linked to it). The three controllers and views are deleted; their controller tests are replaced by operation and definition tests (DocumentFlowOperationsTests).


## 2026-11-21 - SCRUM-684, 686, 732: document revisions, document workflow and OCR processing as definitions

### Changed
- The three screens are page definitions (/p/document-revisions, /p/document-workflow, /p/ocr-processing; the old addresses are routed) over IDocumentFlowOperations. The check, approve and reject of a document are the operations of IDocumentWorkflowService itself (actions document-check, document-approve with the separation-of-duties guard and the Approve floor, document-reject); the OCR retry is the action ocr-retry (floor OCRProcessing.Create), also used by the document details page. The queue rows show Check, Approve or Reject by their status. The orphan Create redirect of DocumentRevisions is gone (nothing linked to it). The three controllers and views are deleted; their controller tests are replaced by operation and definition tests (DocumentFlowOperationsTests).

## 2026-11-21 - SCRUM-723: fixes found by the end-of-batch build and test run of batches 6 and 7

### Changed
- Build: the import row records of IWorkImportOperations were renamed (they clashed with the domain entities) and a wrong namespace in ProductionOperations was fixed. Real bugs found by the tests: read operations got no employee from context:employeeId (it was silently null) and refused context:userId, so the My Work style reads were empty: both are resolved from the signed-in user now (OperationReadContextTests); one data source named a missing operation (contract-list); one action input map used camelCase for an options object (pc-admin-save-responsibility); nine forms were invalid (datetime is not a field kind, a span wider than the form, a form without a field); six sidebar items keep their highlight on pages that stay on controllers (ExtraActiveControllers). Tests: stale tests of deleted controllers and views were removed or ported to the definitions, old redirect and link expectations updated, the OpenAPI snapshot, the data-grid manifest, the definition ratchet, the adoption baseline and the classification sheet recorded.

## 2026-11-21 - SCRUM-817 to 819: plan rows of the batch 7 gap issues and batch 6 and 7 status

### Changed
- Plan rows 817, 818 and 819 for the gap issues of batch 7 (details pages and guarded commands, engine inputs, step-up audit record and ported tests); the batch sheet shows batches 6 and 7 as written and In Review, not built or run.

## 2026-11-21 - SCRUM-721: calendar My Work page and drag and drop reschedule as definitions

### Changed
- The My Work day list is a page definition (/p/calendar-my-work, old address MaintenanceCalendar/MyWork) over ICalendarOperations. The calendar drag and drop reschedules through the existing action definition work-order-set-schedule (same permission, work order section guard and audit as the work order page) and no longer needs MaintenanceCalendar/Reschedule. The month, week and day grid (Index) stays on MaintenanceCalendarController (1 action) until the engine has a calendar component (SCRUM-818).

## 2026-11-21 - SCRUM-756: task manager commands as definitions

### Changed
- The scalar commands of the task manager (assign, status, archive, rank, reorder, sprint, bulk, comments, links, watch, sprint create/edit/start/complete, space members, statuses, transitions, types) are definitions (/a/tm-*) over ITaskManagerOperations. They go back to the page the form came from (redirectBack); the board and backlog drag and drop call them with Accept: application/json. The create and update of a task, the save of a space and the pages stay on TaskManagerController (8 actions). The hidden false next to a checkbox was removed from the admin forms (an unchecked box is a missing field).

## 2026-11-21 - SCRUM-818: redirectBack and a list of numbers for operations

### Changed
- Engine inputs for the controllers that could not be converted: an action setting redirectBack (go to the local returnUrl the form posted, the fixed redirect is the fallback) and operation parameters of type List<int>, IReadOnlyList<int> or int[] bound from a repeated form field. Tests: OperationIdListTests. Still open in SCRUM-818: load a form from an operation, a calendar component.

## 2026-11-21 - SCRUM-755: personal task create and status step as definitions

### Changed
- A new personal task and the status step are now definitions (/a/task-create, /a/task-update-status) over ITaskItemOperations (the actor is the current user; the task manager's object-level rules and error keys are unchanged; a task the user may not touch is refused). The list and the details page stay on TaskController (2 actions). The permission-only controller tests were replaced by operation tests.

## 2026-11-21 - SCRUM-764: work order task, labor, supply code and warehouse request as definitions

### Changed
- Complete and reopen a task, add a labor entry, set the supply code of a material and request the materials are now definitions (/a/work-order-*) over IWorkOrderTaskOperations; the section guard (section x phase x permission, denial record, change log) is the sectionGuard of each action. The details page, status steps, create and the discipline review (a list of ids) stay on WorkOrderController (6 actions). The permission-only controller tests were replaced by operation tests; the section guard tests run through the definitions. The labor-rate-missing hint id is no longer kept in TempData (the message is shown).

## 2026-11-21 - SCRUM-725: maintenance strategy lifecycle and assignment commands as definitions

### Changed
- Submit, review, activate, retire, assign a tag, unassign, request and decide an override are now definitions (/a/strategy-*) over IMaintenanceStrategyOperations (the actor is the current user, rule errors are translated). The strategy Details view posts to them. The list, details, create, edit, bulk assign, tag view and reports stay on MaintenanceStrategyController (12 actions). The legacy Deactivate action is removed. The permission-only controller tests of the removed actions are removed (the operation catalog holds the Edit/Approve floors).

## 2026-11-21 - SCRUM-723: maintenance master data as definitions

### Changed
- IMaintenanceMasterDataOperations: the 14 lists as one row shape and the 29 commands of MaintenanceMasterDataController moved with their validation and messages (generated from the controller), permissions as operation floors; page /p/maintenance-master-data (a grid per list with a toggle row action) and a form and an action per command. Gaps: free text where the old page had a fixed choice (evaluation status, priority, condition, variable type); ids typed on toggle forms; the permission-only controller tests were removed (CreateGroup was ported to the operations).

## 2026-11-21 - SCRUM-734: permits (list, create, approval response, close) as definitions

### Changed
- IPermitOperations (the list with the status filter and the waiting-for-my-approval queue from the workflow runtime, create, the submit and issue steps, the approval response and close); permit-respond-approval and permit-close are stepUp actions (security key) and the operations check the permit authority eligibility first; page /p/permits and forms/actions. PARTIAL: the details page (isolation points, gas tests, SIMOPS, execution gate, approval chain) stays on PermitController (1 action) and posts its commands to the action host. Gaps: the PermitApprovalAuditRecord written on success by the old sensitive-action check is not written by the generic step-up (denials are audited); the pagination test file was removed (the grid pages the rows in memory; the waiting-queue ordering is not covered by a test any more).

## 2026-11-21 - SCRUM-765: work requests (list, create, commands) as definitions

### Changed
- IWorkRequestOperations (list with status filter, choices, create, legacy status step with its permission rule, reject, cancel, convert to a work order); page /p/work-requests and forms/actions; the details page and its workflow view stay on WorkRequestController (1 action) and post the commands to the action host. Gaps: a converted work order is not opened; ids typed on the command forms; the list view test was removed.

## 2026-11-21 - SCRUM-759: tenders (list, create, invitations, clarifications) as definitions

### Changed
- ITenderOperations (list with a package filter, queued email invitations, raise and answer a clarification) and the Create service attribute; page /p/tenders and forms/actions; the details page posts the converted commands to the action host. PARTIAL: the details page and the approval of a negotiation, the choice of the winner and the contract from the winning bid stay on TenderController (4 actions): they carry creator-separation and SoD guards whose controller tests are the safety net, and the details page renders their antiforgery forms. Gaps: list and create tests of the old views were removed.

## 2026-11-21 - SCRUM-676: contracts as definitions

### Changed
- IContractOperations (list, details with the originating tender, discipline reviews, revisions, documents, NTPs, kick-off meetings, ITPs; add document with the editor event, issue NTP, schedule kick-off); pages /p/contracts and /p/contract-details; forms and actions for the commands and for the existing workflow actions. The create form (creator event, uncertain commit recovery, SoD) stays on ContractController (2 actions). Gaps: the workflow history of the instance is not shown; ids typed on forms; the change-status action was replaced by the existing submit-for-review action and its two tests, the list/details forbid assertions and the Contract list view tests were removed.

## 2026-11-21 - SCRUM-724: maintenance plans as definitions

### Changed
- IMaintenancePlanOperations (list, record a meter reading, generate one work order or every due one with the work order governance, deactivate); page /p/maintenance-plans and forms/actions; the create form (it needs the strategy assignment context) stays on MaintenancePlanController (2 actions). Gaps: a generated work order is not opened (the list is shown); ids typed on forms; the plan controller permission tests for the converted actions and the list render tests were removed.

## 2026-11-21 - SCRUM-711: job plans as definitions

### Changed
- IJobPlanOperations reads (list, head, tasks, skills, materials, choices) and attributes on the eight IJobPlanService commands; pages /p/job-plans and /p/job-plan-details and one form and action per command. Gaps: the edit form does not preload the saved values (retype every field); ids typed on remove forms; the controller authorization tests and the list view test were removed (operation floors replace them).

## 2026-11-21 - SCRUM-749: shift handovers as definitions

### Changed
- IShiftHandoverOperations reads (list with a status filter, head, items, history, people) and attributes on the create, prepare, acknowledge and complete service methods; pages /p/shift-handovers and /p/shift-handover-details and one form and action per command. Gaps: the prepare/acknowledge/complete links are always shown (the service enforces who may act); ids are typed on the command forms; the navigation exposure controller tests were removed.

## 2026-11-21 - SCRUM-675, 722: condition reading and maintenance history imports as definitions

### Changed
- IWorkImportOperations (batches, one batch, rows with a status filter, upload staged into a batch, row include toggle, commit, discard) for both staged CMMS imports; pages reading-import, history-import and their review pages, forms and actions; the Import Center cards link the pages by Url. Gaps: the upload opens the batch list, not the new batch; the file name comes from a field; the commit counts are shown on the batch page, not in a message; the history import controller permission tests were removed (the operation permission floors replace them).

## 2026-11-21 - SCRUM-720: management of change as definitions

### Changed
- IMocOperations (list, counts, details with workflow stage, attachments, choices, attachment upload) and the Raise service attribute; pages /p/mocs and /p/moc-details, forms moc-raise, moc-upload-attachment and one form per workflow action. Gaps: the workflow links are always shown (the service enforces the rule); the upload takes the file name from a field; a new MOC returns to the list.

## 2026-11-21 - SCRUM-758: technical queries as definitions

### Changed
- ITechnicalQueryOperations (list, counts, details with workflow stage, attachments, choices, attachment upload) and the Raise service attribute; pages /p/technical-queries and /p/technical-query-details, forms tq-raise, tq-upload-attachment, technical-query-respond/confirm/reopen. Gaps: respond, confirm and reopen links are always shown (the service enforces the rule); the upload takes the file name from a field; a new TQ returns to the list; the two list-page render tests were removed.

## 2026-11-21 - SCRUM-677: crews as definitions

### Changed
- ICrewOperations (crew list, members, choices, create crew, add and remove member with the work order section guard and its change record inside the operation); page /p/crews and crew-* forms and actions. The section-guard test now runs against the operations; the six permission-only controller tests were removed (the operation permission floors replace them). Gap: ids are typed on the add member form.

## 2026-11-21 - SCRUM-699: findings as definitions

### Changed
- IFindingOperations (the inline context logic of FindingController moved into an operations service: list, choices, create from reading or inspection, close, raise a work request with the configured priority mapping), page /p/findings, forms and actions finding-*; the equipment and reliability pages link or post to the definitions. Gap: ids are typed numbers on the close and raise forms; the old list view test was removed.

## 2026-11-21 - SCRUM-737, 738, 739: production dashboard, orders, runs and batches as definitions

### Changed
- IProductionOperations reads (dashboard counts, active orders, recent batches and losses, order list and details with runs, run inputs/outputs/losses/events, batch) plus attributes on IProductionRunService and the order create; pages production-dashboard, production-orders, production-order-details, production-run-details, production-batch-details; one form and action per command (run lifecycle, record input/output/loss, post to inventory, batch QC with the separation-of-duties guard on release and reject). Gaps: ids are typed numbers on forms; the production order create form has no dependent equipment default from the work center; reconciliation is shown as fields.

## 2026-11-21 - SCRUM-707, 728: meetings and inspections as definitions

### Changed
- Meeting list/details/create/add action item and the fleet inspection list, inspection create and one-click work request are operations (IMeetingInspectionOperations), pages meetings, meeting-details, inspections and forms/actions. Gaps: the meeting minutes form does not preload the saved text; a new meeting returns to the list; ids are typed numbers.

## 2026-11-21 - SCRUM-750: SIMOPS as definitions

### Changed
- Create is an action over ISimopsService; Confirm, Resolve and AcceptRisk are stepUp actions over IPermitSafetyOperations (permit authority eligibility first). SimopsController deleted; the permit page posts to /a/simops-*.

## 2026-11-21 - SCRUM-696, 702, 710: execution gate, gas test and isolation verify as definitions

### Changed
- ExecutionGate StartWork and EmergencyOverride and Isolation Verify are actions with stepUp (security key) over IPermitSafetyOperations, which checks the permit authority eligibility first; GasTest create (fixed O2, LEL, H2S, CO fields) and invalidate are actions. The three controllers are deleted; the permit page posts to /a/... Gap: the approval audit record that AuthorizeSensitiveActionAsync wrote on success is not written by the generic step-up (denials are audited).

## 2026-11-21 - SCRUM-662: Part Catalogue requests as definitions (list, details, workflow, files)

### Changed
- The list, the details, the new draft, approve/return/cancel/register, retry routing, notes, the attachment download and the INWH-PLA-FO-001 Excel and PDF are now IPartCatalogueRequestOperations (model PartCatalogueRequest), the pages pc-requests and pc-request-details, forms/actions pc-request-*, file sources and routes. The long edit form with its scripts, equipment and attachment upload stays on PartCatalogueRequestController (10 actions) until a form can be loaded from an operation.

## 2026-11-21 - SCRUM-658: Part Catalogue administration as definitions

### Changed
- The Part Catalogue administration controller and view are replaced by IPartCatalogueAdminOperations (model PartCatalogueAdmin), the page pc-admin with read data sources, one form and action per command (settings, reference import with upload, sections, group maps, steps, approvers, responsibilities, commodity responsibles), file sources for the preview and the two lookups, and routes from every old address. The preview is now JSON (the old partial is gone); ids are typed numbers instead of search selects.

## 2026-11-21 - Part Catalogue lookups, duplicate checks and reports as file-host sources and a page (SCRUM-659, 660, 661)

### Changed
- The lookup and duplicate-check endpoints of the request form (SCRUM-660, 659) are file sources served by GET /x/pc-... over PartCatalogueLookup.* and PartCatalogueDedup.* operations (the same services and JSON; each is allowed to the users the old controllers allowed); the old addresses redirect to them with the query so the form scripts keep working. /p/pc-report replaces PartCatalogueReportController (SCRUM-661): filters, tiles and grids over PartCatalogueReport.* operations and the workbook (whole or one sheet) as a file source.

## 2026-11-21 - Barcode as definition pages and a generic file host (SCRUM-671, 6b)

### Changed
- New generic input: a data source with the provider operation-file names a read operation whose answer is a file (Bytes, FileName, ContentType) or any object, and GET /x/{key} (FileHostController) serves it under the permission of the operation and the definition; OperationReader.InvokeAsync is the one place a read answer is produced for rows, choices and files; the route table accepts /x/ targets. /p/barcodes, /p/barcode-scan, /p/barcode-verify and /p/barcode-bulk with their forms replace BarcodeController: the SVG, PNG, label PDF, label sheet and the scan JSON are file sources, print and bulk generation are actions that download the label, the shared barcode panel links to the definition forms. The old routes redirect.

## 2026-11-21 - MRS import as definition pages (SCRUM-657)

### Changed
- /p/mrs-import and /p/mrs-import-review (with the upload, commit and reject forms) replace MrsImportController over MrsImport.* operations (same IMrsImportService calls; View, Create and Approve permissions kept). The upload stores the file as a document attachment like before, saved as mrs-import.xlsx; rows are committed or rejected by typed ids or by a whole match status; the Import Center card links the page. The old routes redirect; the controller authorization tests were removed.

## 2026-11-21 - Incoming receipts (IRN) as definition pages (SCRUM-655)

### Changed
- /p/irn-receipts, /p/irn-details and /p/irn-osd (with forms for create, add a line, submit, cancel, the disposition, the QA decision, receiving against order lines, the rejection decision and the hold resolution) replace IrnReceiptController. The disposition and QA approval workflow logic (start the QA workflow with compensation, execute the step, post the accepted quantity, recover a posting that failed after the step) moved unchanged into IrnReceiptOperations; submit and cancel are marked on IIrnReceiptService, the rejection decision and hold resolution on IPurchaseOrderReceivingService. The disposition is typed as a mode for every line or as lines lineId:accepted:rejected:hold. Controller-bound IRN tests were removed with the controller; the old routes redirect.

## 2026-11-21 - Purchase orders as definition pages (SCRUM-741)

### Changed
- /p/purchase-orders and /p/purchase-order-details (with forms for create, create from an MR, add lines, edit and remove a line, submit, route again, approve, reject, issue and release inspection) replace PurchaseOrderController. The reads are PurchaseOrder.* operations, both create commands keep the access-control record behind the separation-of-duties rule, the line, approval and inspection commands are the operations marked on the purchase-order services, and issue runs under the strict access guard. Controller-bound authorization and break-glass tests were removed with the controller (the service-level tests stay); the old routes redirect.

## 2026-11-21 - Procurement packages as definition pages (SCRUM-736)

### Changed
- /p/procurement-packages and /p/procurement-package-details (with the create, stage, MR link, clarification, response, status, approval and close-out forms) replace ProcurementPackageController: the reads are ProcurementPackage.* operations, the create keeps the access-control record behind the separation-of-duties check, and the commands are the operations marked on IProcurementPackageService; approve and close out run under the strict access guard (denials recorded, the creator may not approve). The controller-bound authorization, close-out and guard tests were removed with the controller (the service-level close-out tests stay); the old routes redirect.

## 2026-11-21 - Material requisitions as definition pages (SCRUM-726)

### Changed
- /p/material-requisitions, /p/mr-details and /p/mr-quotations (with the create, status, quotation and evaluation forms) replace MaterialRequisitionController over MaterialRequisition.* operations (same service calls; reaching Approved still needs MaterialRequisition.Approve; an MR issued to procurement still enters the procurement queue). The item lines are typed one per line (description | part number | quantity | unit); the part lookup is the operation MaterialRequisition.PartLookup. The old routes redirect.

## 2026-11-21 - Vendors as definition pages (SCRUM-763)

### Changed
- /p/vendors and /p/vendor-details (with their forms and actions) replace VendorController: create, edit and activate / deactivate are the generic entity actions on a new Vendor registration (permissions Vendors.Create and Vendors.Edit as before), recalculating the risk and setting the qualification are the operations marked on IVendorRiskService and IVendorQualificationService, the reads are Vendor.* operations. The old routes redirect.

## 2026-11-21 - Spare parts controller removed (SCRUM-751)

### Changed
- SparePartController and its view are gone: /p/spare-parts, /p/spare-parts-low-stock and the create, edit and deactivate commands were already generic entity definitions; /SparePart redirects to /p/spare-parts and the menu and sidebar point to it.

## 2026-11-21 - AI intake queue as definition pages (SCRUM-709)

### Changed
- /p/intake and /p/intake-review (with the route and reject forms) replace IntakeController: the reads and the two decisions are Intake.* operations over the same IIntakeService calls (route with the reviewer's corrections, reject). The review form no longer pre-fills the AI suggestion (it is shown above it). /Intake redirects.

## 2026-11-21 - Store requisition as definition pages (SCRUM-664)

### Changed
- /p/store-requisitions and /p/store-requisition-details (with their forms and actions) replace StoreRequisitionController. The reads are StoreRequisition.* operations; the commands (create, add a line, advance, reject, cancel, close with a shortage, set an approved quantity, issue everything or one line) call IStoreRequisitionLifecycleService, which keeps the permission, separation-of-duties and transition rules. The per-line quantity form became per-line commands; the new requisition lands on the list. The old routes redirect.

## 2026-11-21 - Replenishment and the procurement queue as definition pages (SCRUM-663, 735)

### Changed
- /p/replenishment, /p/replenishment-details, /p/pre-procurement and /p/pre-procurement-details (with their forms and actions) replace ReplenishmentController and PreProcurementController. The Replenishment.* operations keep the feature switch (a switched-off module answers nothing) and the commands run under the strict access guard like ProtectedActionGuard; the pre-procurement decisions are the operations marked on IPreProcurementService (convert to a new or a Draft requisition, accept, dismiss or return, send a recommendation). The row version of a recommendation is read when the command runs, not carried by the form. The old routes redirect.

## 2026-11-21 - Material Master as definition pages (SCRUM-656)

### Changed
- /p/material-items, /p/material-item-details and their forms replace MaterialItemController: create, edit and activate / deactivate are the generic entity actions on a new MaterialItem registration (same permissions as before), receive, adjust and transfer stock are the operations MaterialStock.Receive, Adjust and Transfer marked on IMaterialStockService (permissions kept), the reads are MaterialItem.* operations over IMaterialItemService. The barcode panel of the old details page moves with the Barcode controller (SCRUM-671). /Warehouse/MaterialItem redirects.

## 2026-11-21 - Inventory master data landing page (SCRUM-653)

### Changed
- /p/inventory-master-data replaces InventoryMasterDataController (its create and activate / deactivate commands were already the generic entity pages /p/uoms, /p/material-categories, /p/warehouses, /p/storage-locations); /Warehouse/InventoryMasterData redirects; the Barcode redirect and the Quick Setup step point to the page.

## 2026-11-21 - Inventory dashboard, ledger and warehouse intake as definition pages (SCRUM-652, 654, 665)

### Changed
- /p/inventory, /p/inventory-ledger and /p/warehouse-intake (with the two source forms) replace InventoryController, InventoryTransactionController and WarehouseIntakeController; the reads and the sourcing are the operations Inventory.* and WarehouseIntake.* over the same services. The old per-line quantity form became two commands: source every open line, or one line with its quantity. /Warehouse/Inventory, /Warehouse/InventoryTransaction and /Warehouse/WarehouseIntake/Details/{id} redirect.

## 2026-11-20 - Executive dashboard host as a definition page (SCRUM-697)

### Changed
- /p/executive-dashboard mounts the dashboards bundle through the `script-island` component (the Exec_ texts in both languages and the links are in the definition) and replaces the Index view of ExecutiveDashboardController; the controller answers only the JSON read. /ExecutiveDashboard redirects.

## 2026-11-20 - My Profile as a definition page (SCRUM-729)

### Changed
- /p/my-profile (profile tiles, photo, drawn signature through the `signature-pad` component, the photo form /f/my-profile-photo) over `IMyProfileOperations` replaces MyProfileController, its view and script; /MyProfile redirects. New component `image`.

## 2026-11-20 - Components: signature pad and script island (SCRUM-729, SCRUM-697)

### Added
- `signature-pad` (a drawn signature posted to an action definition) and `script-island` (the host of a /dist front-end bundle with its boot data) in the component registry, with samples, render tests and rows in guideline 02. Their manifest snapshots are recorded with `PEMS_GOLDEN_RECORD=1`.

## 2026-11-20 - Definition kind harness and the layout reference of a page (SCRUM-451)

### Added
- `DefinitionKindHarnessTests`: every registered kind has a sample (a shipped definition or a named test); a page now lists its layout as a reference.

## 2026-11-20 - Teams as definition pages (SCRUM-757)

### Changed
- /p/teams and /p/team-details (members, sub-teams and shifts, positions, assignment history, with their forms and row actions) over `ITeamOperations` replace the Index and TeamDetails pages and the 14 write actions of TeamController. The discipline scope rule is unchanged (SystemAdmin and EngineeringManager across disciplines, everybody else only their own discipline, fail closed); Team.View/Create/Edit are the permission floors. The organization chart page and its JSON reads stay in the controller.

## 2026-11-20 - Employees as definition pages (SCRUM-687)

### Changed
- /p/employees (filters, search, details, edit, activate/deactivate, Excel export, add) and /p/employee-details (profile, account, skills, qualifications, certifications, labor rates, team history, with their add forms and remove actions) over `IEmployeeOperations` replace EmployeeController and its views; /Employee and /Employee/Details/{id} redirect. Editing the personal fields is the generic `entity.update` action checked by `Employee.ValidateEdit`.
- The roles of a new account are no longer chosen in the add form: assign them in Administration, Users. An Internal employee must not have a vendor (it is refused instead of cleared). Quick setup links to converted pages work again.

## 2026-11-20 - Home dashboard as a definition page (SCRUM-705)

### Changed
- /p/home (what needs your attention, twelve counts, documents-by-status donut, discipline performance, my widgets) over `IHomeOperations` replaces the Index view of HomeController; `/` forwards to it. Privacy, the status page and the error page stay. The tiles no longer link to their lists and the setup progress is a row, not a bar.

## 2026-11-20 - AI extraction review as definition pages (SCRUM-667)

### Changed
- /p/ai-extraction (analysed files) and /p/ai-extraction-review (tags and specifications with approve/reject actions; the tag approval is the form /f/ai-tag-approve with an equipment choice) over `IAiExtractionOperations` replace AIExtractionController and its views. Permissions AIExtraction.View/Approve/Create are the floors of the operations. Approve/Reject links show on every row; the service ignores rows that are not Draft.

## 2026-11-20 - Discipline workspace as a definition page (SCRUM-682)

### Changed
- /p/discipline-workspace (filters, totals, tasks with status actions, documents, equipment, VDR, MR/MRQ; the add-task form /f/discipline-task) over `IDisciplineWorkspaceOperations` replaces DisciplineController and its view; /Discipline/Details/{id} redirects. Permissions DisciplineWorkspace.View/Create/Edit are the floors of the operations.

## 2026-11-20 - Help center list as a definition page (SCRUM-704)

### Changed
- /p/help (search, category filter, article grid) over `IHelpOperations` replaces the Index, Category and Search pages of HelpController; /Help, /Help/Category/{id} and /Help/Search redirect. The article page, the contextual help JSON and the AI explainer stay in the controller.

## 2026-11-20 - Engineering dashboard as a definition page (SCRUM-688)

### Changed
- /p/engineering-dashboard (filters, KPI tiles, most rejected, revision pressure, attention queue, discipline risk) over `IEngineeringDashboardOperations` replaces EngineeringDashboardController and its view; /EngineeringDashboard redirects. The discipline restriction is unchanged. The tiles no longer link to the filtered document list.

## 2026-11-20 - Definition kinds view and theme (SCRUM-451)

### Added
- `view` (columns, empty text) and `theme` (`--pems-*` design tokens, light or dark) can be stored, validated, published and rolled back like the other kinds; samples and refusal tests; guideline 04 section 7 has the how-to-add-a-kind checklist.

## 2026-11-20 - Charts on the report and KPI pages (batch 5 gap)

### Added
- The five report pages and the executive KPI page now show charts (volume by month, by discipline/status/priority/vendor, equipment by status, top equipment by cost) through `def:entity-chart`; they follow the page filters (a chart `source` may carry `?f.x=...`).
- Report rows carry a stable `Key` and numbers (`Number`, `Number2`); a grid data source of the `operation` provider accepts fixed `where` filters, so one operation feeds several charts.

## 2026-11-20 - Quick setup as a definition page (SCRUM-743)

### Changed
- /p/quick-setup (grid over `QuickSetup.Steps`, permission Setup.View, licence-free like before) replaces QuickSetupController and its view; /QuickSetup redirects. The progress bar is a progress row for now.

## 2026-11-20 - Dashboard settings and chat assistant as definition pages (SCRUM-680, 672)

### Changed
- /p/dashboard-settings (grid, reset, form /f/dashboard-widget) and /p/chat-assistant (history grid, form /f/chat-ask, clear) replace their controllers and views; old addresses redirect. The chat has no in-page async send any more (the form reloads the page).

## 2026-11-20 - Import center as a definition page (SCRUM-706)

### Changed
- /p/import-center (grid over `ImportCenter.Entries`) replaces ImportCenterController and its view; the employee and instrument spreadsheet imports are now forms (/f/employee-import, /f/instrument-import) over `IImportCenterOperations` and their controller actions are removed.
## 2026-11-20 - Warehouse bilingual review polish (SCRUM-540)

- Material details, stock movement labels, receive/edit dialogs and warehouse barcode messages now use the selected language. The part catalogue report shares one period display formatter with its Excel export, eliminating duplicated All time captions.

## 2026-11-20 - Notification inbox as a definition page (SCRUM-731)

### Changed
- /p/notifications (filter bar, grid, mark read / dismiss / mark all / dismiss all as actions over `INotificationOperations`) replaces the Index page of NotificationController; the bell dropdown, the unread counter and the open-redirect stay in the controller (shell widget, code-only).

## 2026-11-20 - Report and KPI labels in both languages, KPI choice list in the target form (SCRUM-713, 747)

### Changed
- Report rows, KPI names, sections and statuses are localized (resource keys `Rpt_*`, `Kpi_*`); the target form picks the KPI from a list (`Kpi.TargetChoices`).

## 2026-11-20 - KPI pages as definitions (SCRUM-713)

### Changed
- /p/kpi and /p/kpi-executive (date filter bar, grids over `IKpiOperations`) plus the form /f/kpi-target with the action kpi-save-target replace KpiController and its views; /Kpi and /Kpi/Executive redirect. Charts and tiles are grids for now. Also removed the chart tests of the deleted Report views (left behind by SCRUM-747).

## 2026-11-20 - The six report pages as definitions (SCRUM-747)

### Changed
- /p/report-correspondence, -engineering, -vdr, -cmms, -procurement (with its pipeline) and -operations (filter bar plus a grid of the report sections over `IReportReads`) replace ReportController and its six views; old addresses redirect. The charts and tiles of the old pages are not part of the definitions yet.

## 2026-11-20 - AI search page as a definition (SCRUM-669)

### Changed
- /p/ai-search (filter bar with query, discipline, document type and status; grid over `AiSearch.Search`) replaces AISearchController and its view; /AISearch redirects.

## 2026-11-20 - Filter bar for report and search pages (SCRUM-747, 713, 669)

### Added
- Component `page-filters` and the instance binding `filterOptions`.

## 2026-11-20 - Global search page as a definition (SCRUM-703)

### Changed
- /p/global-search (grid over `GlobalSearch.Search`) replaces GlobalSearchController and its view; the top-bar form and the command palette link open it; /GlobalSearch redirects.

## 2026-11-20 - CMMS readiness as definitions (SCRUM-674)

### Changed
- /p/cmms-readiness (tiles and class activation backlog) and /p/cmms-readiness-equipment (readiness of every equipment) over `ICmmsReadinessReads` replace CmmsReadinessController and its views; old addresses redirect (the class detail opens the all-equipment grid).

## 2026-11-20 - CMMS operations dashboard and maintenance backlog as definitions (SCRUM-673)

### Changed
- /p/cmms-operations and /p/maintenance-backlog (operations `CmmsOperations.*`, `ICmmsOperationsReads`) replace CmmsOperationsController and its views; old addresses redirect.

## 2026-11-20 - My Work as a definition (SCRUM-730)

### Added
- Operation `MyWork.Approvals` (`IMyWorkOperations`), grid action urls with `{raw.field}`, `Url` on command palette actions.
### Changed
- My Work is the definition page `my-work` (module, stage, personal, record, assigned, due, overdue; open the record); MyWorkController and its view are deleted; /MyWork redirects.

## 2026-11-20 - Engineering Copilot page as a definition (SCRUM-668)

### Added
- Record binding `first` (first row of the source); operations `AiInsights.*` (`IAiInsightsOperations`).
### Changed
- The Engineering Copilot page is the definition `ai-insights` (NCR patterns grid, delay totals as tiles, narrative, three delay grids); AIInsightsController and its view are deleted; /AIInsights redirects.

## 2026-11-20 - Discipline master data and workspace list as definitions (SCRUM-682)

### Changed
- /p/disciplines (master data: create, edit, activate, deactivate through the DisciplineMaster operations) and /p/discipline-workspaces (summary list) replace the Manage and Index actions and views of DisciplineController; Details, AddTask and SetTaskStatus (the workspace) stay in the controller until its page is converted. Old addresses /Discipline and /Discipline/Manage redirect.

## 2026-11-20 - Spreadsheet import by definition; Departments (SCRUM-681)

### Added
- Action handler `entity.import` (see guideline 04) and the Import Center entry field `Url`.
### Changed
- Departments: import and Excel export are the definitions `departments-import` (form and action) and `departments-export`; the list page has Import and Export buttons; both DepartmentControllers and the view are deleted; routes for /Department and /Admin/Department; the Import Center card opens the import form.

## 2026-11-20 - Knowledge base search as a definition, AI smoke test removed (SCRUM-712, 666)

### Added
- Operation grids take the quick-search text as `param:search`; the knowledge-base semantic search is the page `knowledge-base` over `KnowledgeBase.Search`.
### Removed
- `AIController` (`/AI/Test`, a developer smoke test of the language model service that nothing referenced) and `KnowledgeBaseController` with its view.

## 2026-11-20 - Projects as definitions (SCRUM-740)

### Changed
- Projects are the generic entity layer: entity `Project` registered, page, details page, create and edit forms and actions, toggle action, grid data source and an old-address route (all from `tools/definitions/make_entity_pages.py projects`); ProjectsController and its three views are deleted. The unique project code is a `unique` rule of the actions; the generator takes a key to run one spec and Persian labels of static options (`staticFa`).

## 2026-11-20 - Settings hub as a definition (SCRUM-748)

### Added
- `content-blocks` block `cards` (icon, title, text, links).
### Changed
- Settings is the definition page `settings` (roles decide the administration part) with routes for /Settings and /Admin/Settings; both SettingsControllers and the view are deleted; the sidebar entry points at /p/settings.

## 2026-11-20 - Text pages as definitions: content-blocks, Performance page (SCRUM-733)

### Added
- Component `content-blocks` (PEMS.UI): a page that only shows text is a list of blocks written in both languages in a page definition.
### Changed
- The Performance testing page is the definition `performance` (page and old-address route); PerformanceController and its view are deleted.

## 2026-11-19 - Platform-owned system fields in shipped forms (SCRUM-515)

### Changed
- Six shipped forms (po-authority create/edit, routing-rules edit, sod-policies create, storage-routing create/edit) mark their system fields `owner: platform`; business fields stay the customer's.

## 2026-11-19 - Stored file download by definition (SCRUM-615)

### Added
- Action handler `file.download`: a stored file by key, served only inside the folder the definition names, with the action's permission and roles; returned through `ActionOutcome.Download`.

## 2026-11-19 - One field-error shape (SCRUM-380)

### Added
- `ErrorShape`: a refused form or grid action posted for JSON now carries `errors` in the API's field-error shape (pointer, code, messageKey, message, params) beside the older `error` text; an import cell has the same shape (`ImportCell`).

## 2026-11-19 - Shipped reference data and its update rule (SCRUM-516)

### Added
- Definition kind `reference-data` (list, owner, rows with stable keys) and `ReferenceDataSync.Plan`: insert missing rows, update unedited platform rows, never overwrite customer-owned or edited rows (reported as upstream changes), retire rows no longer shipped, never delete.

## 2026-11-19 - Shipped workflow documents (SCRUM-517)

### Added
- `ShippedWorkflow` (document, parse and check, content hash) and `WorkflowShipper`: create-and-publish a missing workflow, never overwrite an existing one, store a changed shipped document as an upstream-changed Draft version with a diff; running instances and published versions are untouched.

## 2026-11-19 - Role grants for definitions (SCRUM-591)

### Added
- Table `DefinitionGrants` (migration `Scrum591DefinitionGrants`) and `IDefinitionAccess.CanOpenAsync(kind, key, ...)`: an administrator opens or closes a page, form, action or data source for a role without a deploy (allow adds, deny wins, the code permission stays the floor); managed with the generic entity pages (entity `DefinitionGrant`), audited.

## 2026-11-19 - Aggregates, menu definitions and validator on entity writes (SCRUM-592, 590, 373)

### Added
- Data source provider `entity-aggregate` (SCRUM-592): group by a property with count, sum, avg, min and max over the rows of a registered entity, fixed filters, `maxRows`, the rights and paging of the entity grid.
- Definition kind `menu` (SCRUM-590): a migrator feed puts a page, form or link into the sidebar with no code; checked when loaded (keys, kinds, targets, icons, the sidebar's visibility rule language), synced at start-up with the ownership rule of the sidebar; `NavigationMenuItemDefinition` carries optional shipped titles (set when an item is created, never overwritten).
- `EntityConstraints` (SCRUM-373): `entity.create` and `entity.update` check a mapped value against the `[MaxLength]`, `[StringLength]` and `[Range]` of the entity with the one validator, in the catalog's texts.

## 2026-11-19 - Render plans, hydration cache and sidebar visibility cache (SCRUM-574, 575, 576)

### Added
- `RenderPlanCache` (SCRUM-576): definitions are parsed once per content hash into an immutable plan, requests work on copies, a new version swaps in atomically, an edit that does not compile keeps the last good plan; the pipeline reports `planCompiles`.
- `HydrationCache` (SCRUM-574): hydrated results shared by the users of one permission set (key: definition hash, sorted roles, culture, scope), with a time to live, hit and miss counts in the log line; data source providers opt in with `CacheSeconds` (none does yet).
- Sidebar (SCRUM-575): the visibility rules of the menu items are evaluated once per permission set for 60 seconds and cleared when the menu changes; the tree, titles, links and the active item are still made per request.

## 2026-11-19 - File upload and file export as settings of an action (SCRUM-596, 615)

### Added
- Handler `file.upload` (SCRUM-596): one uploaded file checked by the existing upload guard with the profile the action definition names (attachment, image, spreadsheet, csv, pdf), an optional smaller size limit, stored by the storage service; returns `key`, `fileName`, `size` and `contentType` for later steps. The generic hosts (`/f`, `/a`) accept files (`[DefinitionUploadPolicy]`), `ActionInvocation.Files` carries them, and a chosen file counts as the value of its form field.
- Handler `file.export` (SCRUM-615): the rows of a grid data source as CSV (UTF-8 with BOM) or Excel, read with the rights of the user, paged, limited by `maxRows`, formula-safe; `ActionOutcome.Download` makes the host send the file.

## 2026-11-19 - Ratchet gate and pipeline diagnostics (SCRUM-611, 577)

### Added
- `DefinitionRatchetTests` and `plan/sheets/definition-ratchet.json` (SCRUM-611): the gate fails with the file or controller when a new Razor view, controller or controller action is added where a definition can express it; host and static controllers of the classification table are exempt; `PEMS_WRITE_RATCHET=1` rewrites the baseline for a reviewed exception.
- Pipeline diagnostics (SCRUM-577): `PipelineResult` carries counts next to the stage timings, the page and form hosts log one line with the trace id (resolve, authorize, hydrate, evaluate, render and the counts) and a warning when a stage is over its budget; settings `Definitions__Budgets__ResolveMs`, `AuthorizeMs`, `HydrateMs`, `EvaluateMs`, `RenderMs` in every `env/*.env`; regression guards for a list page with 1000 rows and a form with 80 fields (`PipelineDiagnosticsTests`).
## 2026-11-19 - Action steps, result binding and step-up as settings of an action (SCRUM-593, 594, 595)

### Added
- Handler `action.steps` (SCRUM-593): several handlers as ordered steps of one action definition, run in one database transaction; the first refusal or exception rolls everything back and stops the later steps. Definitions are checked when loaded (unknown handler, nesting, forward reference, duplicate name, at most 20 steps).
- Result binding (SCRUM-594): `ActionOutcome.Returned` carries values a handler produced; later steps read them with `step:as.key`, and `{as.key}` or `{Name}` in the redirect of an action definition is replaced by them (the entity create action returns the row it wrote).
- Step-up (SCRUM-595): an action definition may declare `stepUp: { resource, action }`; the host gives the WebAuthn challenge (`ActionStatus.StepUpRequired`, HTTP 428 for a fetch), verifies the answer, audits a denial and only then runs the operation; without a verifier it never runs.
- `ActionScope`: handlers open their scope through it so they share the transaction of `action.steps`.

## 2026-11-19 - Definitions: upstream diff and reset, classification table, one field validator (SCRUM-448, 628, 372, 373, 380)

### Added
- Shipped definitions (SCRUM-448): `GET /api/v1/definitions/{id}/upstream` (is the definition customised, did the product ship a newer version, the differences between the customer's published payload and the shipped one) and `POST /api/v1/definitions/{id}/actions/reset-to-shipped` (republishes the shipped payload as a new version; the customer's versions stay in the history).
- Classification closure (SCRUM-628): `plan/sheets/classification.json` lists every controller, hosted service and SignalR hub as `pending`, `host` or `static` (with the reason) or `converted` (receipt); `ClassificationClosureTests` fails when a type is missing or an entry is false.
- One field validator (SCRUM-372, 373, 380): `PEMS.Application/Validation/FieldValidator` with stable constraint codes, create and update modes, hard and advisory fields and a cap on the number of errors (`Validation__MaxErrors` in every `env/*.env`); `ValidationMessages` gives the texts in fa and en and maps violations to the RFC 9457 error list; the catalog is `docs/architecture/FIELD_VALIDATION_CATALOG.md`.

### Changed
- `FormEngine` runs the built-in checks of a field through the new validator; messages and behaviour are unchanged.

## 2026-11-10 - VDR details: no error on load, discipline summary works again (SCRUM-560)

### Fixed
- SCRUM-560: every VDR details page with the start-review form showed "Something went wrong" on load, and ticking disciplines no longer updated the summary next to the start button. When the summary became a `pems-info-grid` (SCRUM-508), its value lost the id `vdrSummaryDisc` that `vdr-details.js` reads. The item has the id again (`value-id`), and the script uses the item's own text as its "none" text and skips a missing element. Test: `VdrDetailsScriptIdsTests` (every id the script reads exists in the view).

## 2026-11-10 - VDR details: More actions menu (SCRUM-559)

### Added
- SCRUM-559 (owner decisions 2026-11-10): VDR details has a More actions menu like Engineering Documents. Each item shows only with its permission:
  - **Edit item details** (VDR Edit): description, class, planned first issue, equipment by tag number, discipline code and vendor-format number, with an audit line.
  - **Generate document numbers**: the existing link to Admin > Document numbering moved into the menu.
  - **Put on hold / Release hold** (VDR Hold / ReleaseHold): uses the shared document hold, with a banner showing the reason.
  - **Deactivate** (VDR Delete): a soft delete with a reason; the item leaves the lists and the page shows a banner.
- Every review step is refused on a held or deactivated item.
- VDR hold grants follow Engineering Documents: EngineeringManager, EngineeringSupervisor and DocumentController can hold and release, DisciplineEngineer can hold. They are in the `PermissionService` defaults and in the one-time data migration `Scrum559VdrHoldGrants`. Tests: `VdrMoreActionsTests`.

## 2026-11-09 - The project code is unique (SCRUM-558)

### Fixed
- SCRUM-558 (follow-up of SCRUM-539, owner decision 2026-11-09): project create and edit accepted a code another project already had. `ProjectService` now refuses it (spaces trimmed, case ignored) with a `ConflictException` (`unique`), and the form shows `Prj_Err_CodeExists` in its validation box. `EngineeringRevisionQualityTests` cut its project codes so short that the random part was lost and left repeating codes in the shared database; it now makes unique codes. Existing databases still hold those leftover test projects, so the unique database index is a separate issue. Tests: `ProjectAndVendorCreateValidationTests`.
## 2026-11-09 - Sprint 2 bug batch D: the deploy runbook and the tracker rules match reality (SCRUM-556, 557)

### Fixed
- SCRUM-556: the deploy runbook said pushes to `staging` and `demo` are limited by GitHub branch rules, but neither branch is protected and the repository has no ruleset. Owner decision 2026-11-09: no ruleset; the runbook now says who may push by agreement (the owner and Hamid, never a force-push or a branch deletion), and the `plan-sync.yml` comment no longer mentions branch protection.
- SCRUM-557: the guideline expected Jira to require *Parent* on the create screen and to have a *Plan ID* field; the team-managed project has neither. Owner decision 2026-11-09: the `plan-<n>` label and the `[#n]` title prefix are the Plan ID and `tracker-check` enforces Parent. Guideline 00 section 5d, guideline 06, `PLAN_TRACKER_WORKFLOW.md`, rule 25 of `plan/sheets/instructions.md` and line C7 of `SPRINT_1_REVIEW_QA.md` say so.

## 2026-11-09 - Sprint 2 bug batch C: vendor qualification, PO authority and re-routing, receiving with the default roles (SCRUM-544, 546, 547)

### Fixed
- SCRUM-544: a vendor could not be qualified in the UI, so a tender that requires qualification could invite no vendor. Vendor details has a qualification panel: the current status, category, validity and evidence, the history (newest first) and, with Vendor Edit, a form posting to the existing `SetQualification` action. Its messages are resource keys (`Vq_*`), and an expiry before the effective date is refused. Tests: `ProcurementDecisionPagesTests`.
- SCRUM-546: the PO authority table accepted any role and overlapping levels, and a PO routed to a role that could not open it was stuck. An active rule now needs a role with PurchaseOrder Approve (the list offers only those; an old rule can still be switched off), and may not overlap another active rule of the same currency. A matching rule whose role lost Approve leaves the responsible not set. A submitted PO whose route is no longer valid shows a warning and "Route again" (owner decision 2026-11-09: only then). Routing again cancels the open approval task and routes by the current table, and the buyer may take such a PO back. Tests: `PurchaseOrderApprovalServiceTests`, `ProcurementDecisionPagesTests`.
- SCRUM-547: receiving against PO lines could not be finished with the default roles. The Warehouse Manager gets IRN Edit (Hold resolution) and the Buyer IRN View (close short / replacement decision): this is in `RoleCatalog` for new databases, plus the one-time data migration `Scrum547IrnDefaultGrants` for existing ones (owner decision 2026-11-09). The IRN QA Approve / Reject buttons show only with IRN Approve. On PO submit, a stock line of a catalogued part without a material record is linked to an existing record with its part number or refused, naming the line and part. Tests: `RoleCatalogTests`, `PurchaseOrderApprovalServiceTests`, `ProcurementDecisionPagesTests`.

## 2026-11-09 - Sprint 2 bug batch B: Persian messages and titles, Jalali date and time, top bar at phone width (SCRUM-540, 542, 543)

### Fixed
- SCRUM-540: on Persian pages the validation, password-policy and Identity messages and several tab titles were English. Identity messages come from `Id_*` keys (`LocalizedIdentityErrorDescriber`); the default validation messages ("The {0} field is required." and similar) become resource keys (`ValidationMessageKeys`) so the data-annotation localizer translates them, also for the implicit [Required]; the messages the review found (MDB, Transmittal, Users) go through the localizer; `_AuthLayout` and `_LayoutEmbed` translate the title like `_Layout`; every literal page title has a Persian value and none is written in Persian in code. English pages read as before. Test: `PersianMessagesAndTitlesTests`.
- SCRUM-543: the eight date-and-time fields (Letter reminder, Meeting, Permit gas test, condition monitoring reading, shift handover, work order planned start and finish) used the browser's Gregorian `datetime-local` picker. `<pems-date>` has a `time` mode: Jalali date and time with the picker's time panel on a Persian page (date-only fields keep their date-only picker), `datetime-local` elsewhere, posting `yyyy-MM-ddTHH:mm` either way. `PemsDate.value` / `PemsDate.setValue` let scripts read and write it (the Letter reminder uses them). Tests: `DateTagHelperTests` (time mode), `NoNativeDateTimeInputTests`.
- SCRUM-542: at 375 px the top bar was 55 px wider than the window on pages with the Help button, so the page scrolled sideways and its title and pager were cut off. Below 576 px the top bar uses less padding and smaller gaps and the Help button shows its icon only. Test: `TopbarPhoneWidthTests`.

## 2026-11-08 - Sprint 2 bug batch A: material edit, help search links, project and vendor forms, sidebar marker (SCRUM-539, 541, 545, 548)

### Fixed
- SCRUM-545: saving the Material Master edit modal cleared the unit, category, discipline, vendor and specification, because the modal did not post them and the service saves every field. The modal now shows the five fields, prefilled (a value that is no longer active stays selectable). Test: `MaterialItemEditKeepsFieldsTests` (every parameter of `Edit` has a field in the modal).
- SCRUM-548: help article results in the Ctrl+K palette and global search linked to `/Help/Article/{code}` (404); they now link to `/Help/Article?code=...`. Test: `SearchProviderUrlTests` checks the URL of every search provider against its action.
- SCRUM-539: an empty Projects form was saved as a project without code and name; code and name are now required on the server and in the browser (create and edit). Vendor create shows server-side errors in the validation box like the other create forms. Test: `ProjectAndVendorCreateValidationTests`. Open question for the owner: should the project code be unique?
- SCRUM-541: the active sidebar link had an accent bar on both edges. The marker is now one `border-inline-start` rule in site.css (left in LTR, right in RTL); admin.css, admin.rtl.css and the turquoise theme no longer set left or right borders, and admin.css uses the colour token. Test: `SidebarActiveMarkerTests`; `ThemeContrastTests` and `PremiumGlassSystemTests` follow the logical edge.

## 2026-11-08 - Deploy run shows why a site did not start (SCRUM-555, slice 1)

### Fixed
- When the staging or demo site answered 5xx after a deploy, the run log showed `sed: ... unknown option to `s'` instead of the error page text: the filter in `deploy-site.yml` used `/` as the sed delimiter while the pattern contains `</style>`. It now uses `#`, and the log step also lists the newest log file names, so a start that wrote no new log is visible. Test: `DeployWorkflowShellTests`. Staging itself still answers 500 (slice 2, needs the server logs in Plesk).

## 2026-11-07 - Related-document links open the right page (SCRUM-538)

### Fixed
- The related document on Letter, MOC and Technical Query details always linked to the engineering document page, so a vendor (VDR) document gave 404. The links now go to the new `DocumentRegister/Open/{id}`, which redirects by the document type: engineering document, VDR item, the contract of a contract document, or the work order (else the equipment) of a maintenance document. The target page checks the permissions as before. Tests: `DocumentLinksTests`.
## 2026-11-07 - Sprint 1 review QA, sections D7 and D8 fixes (SCRUM-549, 550, 551, 552, 553, 554)

### Fixed
- SCRUM-549: the last browser pop-ups are gone. The task board (moving a card to a status it cannot reach, a failed move or reorder), the rich-text editor (failed image upload) and the maintenance calendar fallback show a PEMS toast (`PemsErrors.show`). Test `NoBrowserPopupScriptTests` fails if any of our scripts or views calls `alert(`, `confirm(` or `prompt(`.
- SCRUM-550: deleting a letter tag that has sub-tags, or someone else's personal tag, reloaded the Tags page with the tag still there and no message. `ITagService.DeleteAsync` now returns why (`TagDeleteOutcome`) and the page shows it in Persian and English; the owner of a personal tag may delete it (the controller now passes the user). Tests: `TagDeleteOutcomeTests`.
- SCRUM-551: `<pems-stat-grid>` was a grid only inside admin pages; on Warehouse > MRS import > Review the tiles stacked one per row. `pems-ui.css` now gives the grid and the tile label/value to every page (4 columns, 2 below 992 px, 1 below 576 px; admin pages keep their own rules). The MRS import and table extraction review labels and help text come from resources. Test: `StatGridAndModalTextsTests`.
- SCRUM-552: English text on Persian pages: Letter (Reject, Sign / Acknowledge), Asset (Edit), Engineering Document (approval workflow, freeze, new revision, client response with its body), Maintenance master data (new strategy type, standard reference, activity, and four titles whose Persian value was still half English), Work order badges (status, priority, type) and its Reject confirm, Criticality score labels, and the Organization / Diagnostics / Replenishment page titles now use resource keys in both languages.
- SCRUM-553: the audit log wrote EF's temporary key for a foreign key that points at a row inserted in the same save (definition rollback: `PublishedVersionId: 2 -> -2147482645`). Such values, and the field list of a newly inserted security record, are now written after the save with the real id. Test `AuditTemporaryKeySqlTests` (SQL Server). README M-25 now says that create-draft and rollback need `If-Match`.
- SCRUM-554: adding a required material with an unknown or inactive material id to a work order answered 500 (foreign key); it now returns to the work order with a message. Test in `WorkOrderSectionGuardTests`.

## 2026-11-07 - Letters page: no more "1" confirm (SCRUM-537)

### Fixed
- On Letters (`/Letter`) most clicks opened a confirm dialog with the text "1" and were swallowed. `pems-cartable.js` armed every `[data-confirm-trash]` element with `data-pems-confirm`, which also matched the page container `#ctShell` (its `data-confirm-trash="1"` is the "confirm before trash" setting). It now arms only `button[data-confirm-trash]`. Test: `CartableWebTests.TrashConfirm_ArmsOnlyTheTrashButtons_NeverTheShell`.
- Follow-up 2026-11-17: row-level Trash and purge actions use `data-row-op`, not the bulk form's submit marker. The cartable now arms those real buttons from the document, so the trash confirmation remains available without making the page shell or Archive a confirmation target.

## 2026-11-07 - Script templates before the scripts (SCRUM-536)

### Fixed
- Every main-layout page threw `PemsTemplate: the page has no <template data-pems-template="sb-search">` and showed no sidebar search box: `pems-sidebar-search.js` starts as it loads, but the `shell` template set came after it (since SCRUM-511/512, kept by the SCRUM-527 restore); the global error handler then failed on `pems-error-toast` too. `_Layout` now renders the `global-search`, `layout` and `shell` sets before the first script, `_LayoutEmbed` its `shell` set too, and `_AuthLayout` loads `pems-template.js` (the login button's busy state threw `PemsTemplate is not defined`). Tests: `MainLayoutAssetsTests`.

## 2026-11-07 - Sprint 1 review QA, section B fixes (SCRUM-532, 533, 534, 535)

### Fixed
- SCRUM-532: `docker build` failed at `COPY . .` because the build context held the local graphify knowledge graph (2.6 GB). `.dockerignore` now also leaves out `graphify-out/`, `.claude/`, `.kilo/`, `**/logs/`, `tools/loadtest/results/` and `PEMS.Web/filestore/` (uploaded files are runtime data and are never baked into an image).
- SCRUM-533: 9 tests failed on `main`. The replenishment sidebar test host now registers PEMS.UI like `Program.cs` (the sidebar uses `<pems-icon>` since SCRUM-508), and the two permission view tests check the checked/disabled input itself instead of the old attribute order. The pages themselves were not changed.
- SCRUM-534: `.gitattributes` checks out `deploy/docker/*`, `deploy/tests/*.sh` and `deploy/tests/fakes/*` with LF, so a Windows checkout no longer carries CRLF to the Linux VM and the LF check passes. README "Local tests" no longer lists it as a known failure.
- SCRUM-535: both k6 scripts (`pems-api-baseline.js`, `pems-baseline.js`) set `noCookiesReset: true`. They log in once per virtual user, and k6 had cleared the login cookie before every iteration, so 97% of the API calls got 401. The passing run (0% errors, p95 15-27 ms) is in `tools/loadtest/results/api_baseline_summary.json`.
- Tests: `LinuxDeploymentArtifactsTests` (gitattributes, dockerignore, k6 cookie option).

## 2026-11-06 - VDR Files tab: upload (SCRUM-531)

### Added
- The VDR Files tab has an upload form: revision, kind (document, comment sheet, reply sheet) and file. New action `VDRController.UploadSubmissionFile` with the same rules as the other VDR uploads (upload policy, VDR Edit permission), and the submission must belong to the item. The file is stored in PEMS (`vdr/documents`, `vdr/comment-sheets`, `vdr/reply-sheets`), linked to the submission (a new file replaces the link of that kind; the old file stays stored), and the page opens on the Files tab with it in the preview. This is the first way to attach the main document of a VDR submission on the VDR page; before, it only came from AI Intake or the import. "Upload to FTP" keeps no copy in PEMS, which is why files sent that way never showed. Tests in `VdrNumberingAndFilesTests`.

## 2026-11-06 - VDR: number generation in Admin > Document numbering, Files tab with preview (SCRUM-529, 530)

### Changed
- SCRUM-529 (owner decision): the CONTRACTOR official number and SUB-CONTRACTOR vendor-format number forms left VDR Details > Overview. They now live in Admin > Document numbering, section "VDR document numbers": search an item (document number, description, vendor; 20 results), select it, and the same two forms appear, prefilled. They post to the same `VDRController.GenerateContractorNumber` / `GenerateVendorNumber` actions (same VDR Edit permission, same reference-data updates, same numbering service) with `returnTo=numbering`, so the user comes back to the Admin page. VDR details shows the vendor-format number in its info grid and, for a system administrator, a "Generate document numbers" link to the Admin section for that item.

### Added
- SCRUM-530: VDR details has a Files tab listing the main file, comment sheet and reply sheet of every submission (newest revision first) with Preview and Download. The preview uses the new PEMS.UI component `pems-file-preview` (registry key `file-preview`), which shows `Files/Preview/{id}` inline (SCRUM-202 rules: PDF, images and text only). `?tab=files&file={id}` opens the tab on a file. The comment-pin PDF viewer stays in the Comments tab.
- Tests: `VdrNumberingAndFilesTests` (8), `FilePreviewTests` (3).

## 2026-11-06 - Sprint 1 review fixes: lost layout lines and link buttons (SCRUM-526, 527, 528)

### Fixed
- SCRUM-526: the stage diagrams (Engineering Documents, VDR, WorkOrder) showed every stage on its own line. The merge 97e11c85 had dropped `pems-stage-diagram.css` from `_Layout.cshtml`; it is back.
- SCRUM-527: the notification bell stayed on "Loading..." and every `data-pems-click/change/submit` action did nothing on main-layout pages (call, back, print, check-all, toggles). The same merge had dropped `pems-actions.js` and `<pems-script-templates set="shell">` (confirm dialog and error toast templates); both are back. `MainLayoutAssetsTests` keeps these lines in the three layouts.
- SCRUM-528: Cancel, Open, Back and the other link buttons went nowhere. `<pems-button as="a" asp-action asp-route-*>` rendered no `href` since SCRUM-53, because the routing attributes bind to `PemsButtonTagHelper` (derived from the built-in anchor helper) and it never called `base.Process`. It does now when any routing attribute is set, which fixes 326 links. Tests: `ButtonTagHelperTests`.

## 2026-11-04 - Jalali date picker: pems-date (SCRUM-225 / #206, SCRUM-385 / #368 slice 1)

### Added
- Library search done first (guideline 03 section 3 step 0, new): adopted `@majidh1/jalalidatepicker` 1.0.0 (MIT, vanilla, no dependencies, 26 KB js + 8 KB css), vendored unmodified under `PEMS.Web/wwwroot/lib/jalalidatepicker` with its licence; rejected persian-datepicker (jQuery, 2022), jalali-moment (moment, 2023); conversion libraries (jalaali-js, date-fns-jalali) were not needed because the browser's own Persian calendar (`Intl`) and .NET's `PersianCalendar` agree on every year start 1300 to 1500 (fixture `PEMS.Tests/TestData/jalali-year-starts.json`, `JalaliDateTests`).
- `<pems-date>` (PEMS.UI): always posts the Gregorian ISO date; Persian pages show and pick Jalali dates, other pages keep the native date input. `pems-date.js` writes typed dates too (Persian/Arabic/Latin digits, `/ - .` separators), refuses impossible dates such as 1404/12/30, and falls back to the native input if the library does not load; `pems-date.css` maps the picker to the theme tokens (Light, Dark, Turquoise); `Date_Invalid` text in both languages.
- Tests: `DateTagHelperTests` (13), `JalaliDateTests`, and `node tools/js-tests/pems-date.test.js` (all 73,049 valid days of the Jalali years 1300 to 1500 convert correctly, 1,351 impossible days are rejected). Checked in a browser test page: typed entry, invalid and out-of-range dates, a real click on the picker, the dark theme, the fallback without the library.
- 84 hand-written `<input type="date">` in 47 views became `<pems-date>` (the page keeps every attribute; the same native input on English pages, the Jalali picker on Persian pages, the same ISO value posted). Skipped on purpose and still native (23 left in the ratchet): fields bound with `asp-for`, inputs a script reads by id or a data hook, inputs with handlers or Razor attribute expressions, and 15 tags the converter could not parse. Ratchet: new category `date-input` (107 at the start, 23 now); `text-input` 192 to 48 (the date inputs carried two `form-control` hits each).
- Not in this slice: a date with a time, `asp-for` fields, ranges and relative windows, public holidays and SLA, user time zones and display presets (SCRUM-385 open parts).

## 2026-11-04 - graphify hooks removed (SCRUM-504)

### Changed
- `.claude/settings.json` no longer runs `graphify hook-guard` before every Read, Glob, Grep and search-like Bash call: it added the same 330 to 450 characters (80 to 110 tokens) each time, 25 000 to 35 000 tokens in a long session, for a tool that helps only with orientation questions (a query costs 1 600 to 3 400 tokens). Chapter 09 has the measured costs, the "orientation only" rule and the install note; the root `CLAUDE.md` says the same in two lines.

## 2026-11-04 - Four more project skills (SCRUM-504)

### Added
- `.claude/skills`: `pems-localization` (English and Persian keys, component texts, the key coverage test), `pems-plan-sync` (plan rows and Jira in step), `pems-shared-modal` (one modal for many rows, `data-fill-*`, test registration), `pems-migration-guard` (schema rules, drift gate, when a session without SQL Server stops). Listed in chapter 09 and AGENTS.md.

## 2026-11-04 - Static inline styles become generated classes (SCRUM-347, part 2)

### Changed
- 198 static `style="..."` attributes in 128 views became classes of a generated stylesheet `pems-inline-styles.css` (one class per distinct declaration list, every declaration `!important` so the result equals the old inline style; linked by the three layouts). A proof script checked that each class reproduces its original declarations (198 of 198). Left inline on purpose (587 in 135 files): anything a script sets or clears (`display`, `visibility`, `transform`, `transition`, `box-shadow`, custom properties), widths and positions of table headers and of elements with an id or a data hook, component tags, Razor-driven styles, and two views that use `style.cssText`. A guard test (`ThemeSystemTests`) stops the count from rising.
- Still open in SCRUM-347: the 587 inline styles (each needs a browser check), 60 inline scripts, the Content-Security-Policy itself.

## 2026-11-04 - AI agent efficiency: token rules, project skills, trimmed instructions (SCRUM-504)

### Added
- Guideline chapter 09 (`docs/guidelines/09-ai-agents-and-token-efficiency.md`): what costs tokens with measured numbers (a Jira write echoes the whole issue, about 3k tokens; a search that asks for `parent` about 10k for 15 rows), rules for reading, batching, testing, Jira and reporting, the skill rules, the recommended developer tools, what the instruction files may hold.
- Project skills in `.claude/skills`: `pems-work-block`, `pems-test-gates`, `pems-jira-handover`, `pems-list-page`, `pems-errors` (one-line descriptions, procedures linked to the chapters). A `git pull` of `main` gives every agent the same set.

### Changed
- Root `CLAUDE.md` cut from 2.3 KB to 0.9 KB (the Zaemit tool list is in the tool schemas already; the graphify block says the same in fewer lines); `AGENTS.md` points to chapter 09 and the skills.
- The descriptions of the two skills kept (`graphify`, `ui-ux-pro-max`) are one line each (every description is loaded into every session).
- Removed (owner confirmed 2026-11-04): the third-party skills `banner-design`, `brand`, `design`, `design-system`, `slides` and `ui-styling` (generic marketing, slide and Tailwind/shadcn generators, about 960 KB, nothing in PEMS referred to them) and the stray `.claude/New Text Document.txt`; recoverable from git history. Kept: `graphify`, `ui-ux-pro-max`.

## 2026-11-04 - Test budget for sessions (guideline)

### Added
- `tools/test-gates/gates.py`: prints, from the changed files, the build, the UI tests, the guard classes and the exact test classes that mention the changed files (slow families never chosen), and what is left to the end-of-sprint QA.
- Guideline chapter 05 "Test budget" (measured times and the safe classes per kind of change), chapter 07 section 2b (run every test that fits, the very large suites are left to the end-of-sprint QA, each task keeping its own line d2 (nothing is combined between tasks); two minutes per command, exact class names, never a word or namespace filter, the slow families listed) and the standard not-run line d2 (the broad render suite and the guard classes not run); README "Local tests" note; learnings-log entry. Cause: a whole-namespace run took 11 minutes and a word filter pulled in the SQL families, to find what a one-second guard class finds.

## 2026-11-04 - Work blocks start with a pull and a whole-backlog audit (guideline)

### Added
- Guideline chapter 0, section 0 and AGENTS.md step 0: every go-ahead opens a work block: (0.1) pull `main`; (0.2) audit the whole open backlog against the current code with one verdict per issue (go, modify, split, merge, cancel with the owner's yes, blocked); (0.3) group the survivors into related batches, a blocker travels with the task it blocks, each safe slice merged at once, every issue started in Jira before its first commit; (0.4) state the plan in the first message, the go-ahead is its approval; (0.5) close the block with every issue in In Review or a stated reason. Includes the anti-patterns that happened.

## 2026-11-04 - Error taxonomy and one mapping table (SCRUM-464, slices 2 to 4)

### Added
- `PemsErrorKind` and the taxonomy exceptions in `PEMS.Application.Exceptions`; `PemsErrorMapper` (kind, status, stable code, SQL numbers 2601/2627, 1205, -2, connection errors, concurrency, timeouts) used by the API controller filter, a new `PemsExceptionHandler` (/api failures outside controllers) and the error page.
- The error page now shows the localised status page for the mapped status (404, 403, 409, 429, 503, 500) with the trace id and never the exception message; new texts for 409, 429 and 503 in both languages; 503 sends `Retry-After`. Table documented in guideline chapter 08.
- Still open in SCRUM-464: replacing the 131 generic `throw new Exception(` and the 89 user-visible `ex.Message` controller by controller, the start-up failure report (needs SCRUM-415).

## 2026-11-04 - Client error handling: one fetch wrapper and one toast (SCRUM-467, slice 1)

### Added
- `PEMS.UI/wwwroot/pems-errors.js` and `.css`, loaded by both layouts: `PemsFetch.request/json` (antiforgery header on unsafe verbs, timeout, abort when the page is left, problem+json and `X-Trace-Id` read, retry with backoff only for GET/HEAD on a network failure or 502/503/504, one toast per failed call with the localised message and the reference with a copy button), `PemsErrors.show`, and global capture of `window.onerror` / `unhandledrejection`. Texts come from the layout (`Err_*` keys in both languages). Tests in `ConfirmScriptTests`; behaviour smoke-tested in Node (retry, no retry on POST, token and trace id).
- Not yet in SCRUM-467: the existing 35 `fetch(` calls still use their own handling (they move onto the wrapper file by file), the report endpoint (needs the error store of SCRUM-465), the dynamic-page fallback (needs PageHost, SCRUM-438).

## 2026-11-04 - One trace id from browser to log (SCRUM-464, slice 1)

### Added
- `X-Trace-Id` on every response (the W3C trace id, or the request id when no trace is active), the same value as the `TraceId` property of every log line of the request, as `traceId` in every problem+json body, and as the reference on the error and status pages (it was the full Activity id before). Code in `PEMS.Web/Diagnostics/PemsTrace.cs`, tests in `TraceIdTests`.
- Next slices of SCRUM-464: exception taxonomy and mapping, IExceptionHandler, localised status pages, removing user-visible `ex.Message`.

## 2026-11-04 - Page style blocks move to stylesheets (SCRUM-347, part)

### Changed
- Six `<style>` blocks (navigation visibility index and effective user, admin user details, workflow designer, letter details, the embed layout) moved verbatim to stylesheets under `wwwroot/css` and are linked from the page `Styles` section; a test lists the only two allowed exceptions (the stage diagram partials, which write Razor values into their rules). The pdf.js CDN references were already gone.
- Still open in SCRUM-347: 765 static inline `style=` attributes in 213 views, 60 inline scripts (13 with Razor values), the Content-Security-Policy itself.

## 2026-11-04 - Design tokens: other themes and literal colours move to tokens.css (SCRUM-476, part)

### Changed
- The Turquoise, Ocean, Warm and Midnight theme blocks moved verbatim from `site.css` to the end of `PEMS.UI/wwwroot/tokens.css` (cascade checked: none of their properties is defined in `pems-ui.css` or later in `site.css`).
- The 169 literal hex colours of `site.css`, `pems-workspace.css`, `pems-themes.css` and `administration-design-system.css` became raw palette tokens `--pems-color-<hex>` declared once in `tokens.css` with the same value; substituting them back reproduces the old files exactly. A test keeps literal hex out of the four files.
- Fixed: five list-page texts added earlier today (Inspection and Test Plans, Intake Queue, No ITPs yet., No NCRs yet., No projects yet.) had no Persian entry (`LocalizationKeyCoverageTests`); added to both resource files.
- Not done yet: the physical left/right rules (needs RTL screenshots), the theme blocks in `admin.css`, `pems-glass.css`, `auth.css`, `pems-cartable.css`, and the before/after screenshots.

## 2026-11-04 - Projects are a list page, list search can filter live (SCRUM-337)

### Added
- `pems-list-search` option `live-filter="true"`: for a short list without server paging, typing filters the rows already on the page and the form is not submitted. Default behaviour unchanged. Test in `ListPageComponentTests`.

### Changed
- The projects list is built from `pems-list-page` using it (the old inline search script is gone); "New Project" opens the existing modal; the status colours became badge tones.

## 2026-11-04 - Tasks are a list page (SCRUM-337)

### Changed
- The task list is built from `pems-list-page`: the two tab buttons became the tab filter, the "new personal task" form moved from under the list into a toolbar popover (same fields and post), the task manager link is in the page menu, the status change forms stay in the rows.

## 2026-11-04 - My Work is a list page (SCRUM-337)

### Changed
- My Work (approvals) is built from `pems-list-page`: the chip row became module, personal and overdue filters with removable chips (the counts stay as KPI chips behind the toggle), notifications and action items moved to the page menu, the page-number row became the shared pager.

## 2026-11-04 - Classification review queue and AI extraction list are list pages (SCRUM-337)

### Changed
- The equipment classification review queue (status filter, accept/reject forms kept, shared pager instead of the page-number row) and the AI extraction list are built from `pems-list-page`.

## 2026-11-04 - Maintenance backlog and OCR processing are list pages (SCRUM-337)

### Changed
- The maintenance backlog (status, priority and overdue-only filters with chips) and the OCR processing list (status filter, count tiles kept above) are built from `pems-list-page`; the OCR status colours became badge tones.

## 2026-11-04 - Letter templates are a list page (SCRUM-337)

### Changed
- The letter template list is built from `pems-list-page` (help line = heading tooltip, "Correspondence" in the page menu, activate/deactivate form unchanged). VDR/MDR import pages are upload wizards with a batch table and stay as they are.

## 2026-11-04 - NCR, ITP and referred-letter lists are list pages (SCRUM-337)

### Changed
- QC NCR list, QC ITP list and "Letters referred to me" are built from `pems-list-page`; the NCR and ITP status colours (`bg-*` classes) became badge tones. Guideline: the cancel rule now uses the new Jira status **Cancelled**.

## 2026-11-04 - Re-audit before starting, and how to cancel (guideline)

### Added
- Guideline chapter 0, step 2a: re-audit a task against the current code before starting (go, modify, split, merge or cancel), work from each page as it is now. Cancel rule while Jira has no Won't Do status: comment with reason, label `wont-do`, Done, only with the owner's yes.

## 2026-11-04 - Intake queue is a list page (SCRUM-337)

### Changed
- The Intake queue is built from the `pems-list-page` component: the stage buttons became the stage filter with a removable chip, the intro text the heading tooltip, paging sits in the footer. Page test added to `CmmsListPagesTests`. The DCC page is a dashboard, not a list, and stays as it is.

## 2026-11-04 - Badges with a real tone (SCRUM-502)

### Changed
- The role-count badges of Navigation Visibility and the notification badge of `_Layout` use `tone` (success, neutral, danger) instead of `tone="none"` with `text-bg-*` classes. Two anchor badges (Organization issue count, Permission Matrix role chip) stay until `pems-badge` can be a link.

## 2026-11-04 - ImportCenter uses one shared modal (SCRUM-500)

### Changed
- The ImportCenter import dialog is one `icModal` filled from the opener (`data-fill-formaction`, `data-fill-accept`, title and hint); `pems-modal-fill.js` learned the two keys. The Employee edit modal stays one per row on purpose (its options depend on the row).

## 2026-11-04 - Meetings on the list-page component (SCRUM-337)

### Changed
- `Meeting/Index` is built from `<pems-list-page>`; Schedule Meeting opens the page modal; column resize and paging come from the component. Page test added.

## 2026-11-04 - Production orders and the procurement cartable on the list-page component (SCRUM-337)

### Changed
- `ProductionOrder/Index` and `PreProcurement/Index` are built from `<pems-list-page>` (status and source filters, search, chips, paging in the footer). Page tests added to `CmmsListPagesTests`.

## 2026-11-04 - Browser alert() calls replaced by the layout toast (SCRUM-502)

### Changed
- The 4 `alert()` calls of Warehouse MaterialItem/Details and the webauthn.js fallback use `showLiveToast`; the `alert-call` ratchet is now zero.

## 2026-11-04 - Merge rule made explicit (SCRUM-503)

### Changed
- Chapter 00 now calls a delayed merge a defect: merge once the quick gates pass; unrun tests go on the In Review checklist.

## 2026-11-03 - Adoption leftovers, second part: list-group rows, toasts, stacked progress, spinner attributes (SCRUM-502)

### Added
- `<pems-list-group-item>` (anchor routing attributes, `action`, `active`, `as`), `<pems-toast>`, `<pems-progress-segment>` (stacked bars, `ProgressOptions.Segments`), and `<pems-spinner>` now keeps `css`, `id` and aria attributes.

### Changed
- 5 list-group rows, the 2 toasts of `_Layout`, the ProjectIntelligence stacked bar and the Users permissions spinner moved. Still open in #502: the Pems skin of the small blocks (needs a design decision), the toast built in a script string (#333), `webauthn.js` `alert()` fallback (the auth layout has no dialog), the letter status helper (custom palette).

## 2026-11-03 - Department and SparePart edit modals are shared modals (SCRUM-500)

### Changed
- The Department and SparePart edit modals (one per row, every field prefilled) became one modal each; the opening button carries the row values as `data-fill-*` (`pems-modal-fill.js`). Left on purpose: the Employee edit modal (a position partial and department, discipline and vendor options that differ per row, plus a per-row inline script) and the per-entry import modals of ImportCenter.

## 2026-11-03 - Test policy for sessions written into the guideline (SCRUM-503)

### Changed
- Chapter 07 section 2b: what a session runs (build, PEMS.UI.Tests, the page tests of touched views) and what goes to the QA checklist as `not done` lines (SQL Server tests, the full suite, browser checks); only SQL-safe changes without SQL Server; a stalled command is not a failed job. Chapter 01 and chapter 05 (test recipes, recording flags, known red test) point to it; four learnings added to the log (bound attributes of derived tag helpers, boolean attributes and scope in tag helpers, ratchet scope, timeouts).

## 2026-11-03 - One shared modal per list for the row actions (SCRUM-500)

### Added
- `pems-modal-fill.js` (PEMS.UI): a Bootstrap modal is filled from the opening button (`data-fill-<field>` for form fields by name, `data-fill-text` for text) and its form is reset before each opening; loaded by both layouts.

### Changed
- Seven per-row modals became one shared modal each: VDR and engineering document comment replies, QC inspection, production run post input and post output, RCM decision apply, warehouse storage location. Left for a follow-up in SCRUM-500: the three edit modals with many prefilled fields (Department, Employee, SparePart) and the per-entry import modals of ImportCenter (each posts to its own action).

## 2026-11-03 - No browser confirm() is left; required fields before the question (SCRUM-499)

### Changed
- `pems-confirm.js`: `data-pems-require="field"` checks the named field of the button's form before asking (marks it `is-invalid`, focuses it), and a blank `data-pems-confirm` means no question.
- Work order and work request buttons declare their required comment and the Reject/Cancel question as attributes instead of an inline script; the cartable and the letter bulk form use `data-pems-confirm` (the attribute set by the cartable script and the Letter index views), their own `window.confirm` handlers are gone. Ratchet confirm-call 4 to 0. Lifecycle posts keep their fields: the reasons were already collected by the pages' own comment boxes and modals, so PemsConfirmDialog with a reason stays available for new flows.

## 2026-11-03 - Adoption leftovers: tone helpers, last alerts, validation summaries (SCRUM-502)

### Added
- `<pems-validation-summary>` (derives from the built-in helper), `<pems-alert>` keeps the other attributes of the tag and takes `tone="light"` and `tone="none"`.

### Changed
- Status helpers that only feed badges return tone names: `RcmDisplay` (consequence, status, criticality), `TaskManagerUi` (category, priority) and 43 view-local helpers; 22 alert blocks and 13 validation summaries moved; ratchet alert 22 to 0. Kept as class helpers: `LetterStatusBadge` (custom palette), 9 badges whose class is also used on another element. Still open in #502: list-group items, the Pems skin of the small blocks, the segmented progress bar, the JS-toggled spinner.

## 2026-11-03 - Every hand-written table is a `<pems-table>` (SCRUM-337)

### Added
- `<pems-table kind scale css>` frame helper (`FrameState.Table`): the table element and its classes, rows stay page markup, every other attribute kept.

### Changed
- 255 tables in 134 views (the views and the Admin and Warehouse area views) moved, class order preserved; ratchet table 257 to 1 (`LetterCartable/Report`, class `ct-table`, kept). Record lists keep the pems-list family; moving cell-heavy tables to descriptor-driven PemsTable is the next step of SCRUM-337.

## 2026-11-03 - Decision drafts for the owner: main host platform, module catalogue, price list structure (SCRUM-305, SCRUM-132, SCRUM-28)

### Added
- `plan/adr/0012-main-host-platform.md` (Proposed): one artifact, Windows/IIS for the shared main host, Linux with Docker Compose and Caddy as the second supported install, SQL Server per environment; says why supporting both is possible and when it is worthwhile.
- `docs/commercial/MODULE_CATALOGUE_DRAFT.md` (draft): core parts, 12 module keys with dependencies, three editions, all marked proposed.
- `docs/commercial/PRICE_LIST_V1.md` and `PROPOSAL_TEMPLATE.md` (Persian and English): structure with every number as a placeholder. No price, edition or platform is decided by these files.

## 2026-11-03 - Replan of the component adoption work (SCRUM-499 to SCRUM-503)

### Added
- Plan rows and Jira issues for the remainders of SCRUM-53, 481, 482, 483 and 487: #499 lifecycle confirms with a required reason, #500 one shared modal per list, #501 field groups through pems-field and the date inputs, #502 adoption leftovers (tone helpers, alerts, small blocks), #503 browser QA pass for the batches. The finished parts of the original issues stay In Review for QA.

## 2026-11-03 - TreeView wave T2: the help tree (SCRUM-337)

### Changed
- The help tree (decision trees and entity relationships in help articles, `_HelpNodeTree`) is a `<pems-tree>`: its branches open and close and the keyboard moves through it. One recursive local function replaces the per-node partial `_HelpNodeTreeItem` (removed): a nested tree item has to run inside its parent to count as its child. The inline `<style>` block moved to `site.css` (only the edge label).

### Not moved, on purpose
- The navigation visibility editor (Administration > Navigation visibility) stays a `<details>` disclosure: every node holds role forms and buttons, and a WAI-ARIA tree item may not hold controls.

## 2026-11-03 - TreeView wave T1: one tree (SCRUM-337)

### Added
- `<pems-tree label="..." toggle-label="..." remember-key="...">` with nested `<pems-tree-item label key href current count expanded link-class>` and an optional `<pems-tree-label>` (the page's own label markup), in PEMS.UI: a WAI-ARIA tree (`tree` / `treeitem` / `group`), a named toggle per branch, and `pems-tree.js` (loaded by both layouts): expand / collapse, the collapsed branches remembered per tree in the browser (a branch holding the current item is never collapsed), and the tree keyboard (one tab stop; Up / Down, Right / Left mirrored in Persian, Home / End, Enter follows the link). Styles in `pems-ui.css`.

### Changed
- The organization positions tree (Administration > Organization > Tree) opens and closes its branches and is keyboard navigable (it was a static list).
- The correspondence tag tree is built from `<pems-tree>`; its open / close code left `pems-cartable.js` and the same storage key keeps what a user had collapsed.

## 2026-11-02 - Chart wave C4: no hand-written charts come back (SCRUM-337)

### Added
- Adoption ratchet pattern `chart`: `new Chart(`, a hand-written `data-bk-chart=` host or a chart `<canvas>` in a view or a page script. The baseline is zero, so a new hand-written chart fails the build; use `<pems-chart spec="...">`.

## 2026-11-02 - Chart wave C3: the home donut; one chart engine (SCRUM-337)

### Changed
- The home dashboard's "Documents by status" donut is a `<pems-chart>` (`BkChartSpec.Donut`, the Bklit donut with its hover-linked legend and the total in the centre) instead of its own partial and script. Every chart in the product now goes through `<pems-chart>`.

### Removed
- `_DonutChart`, `DonutChartViewModel`, `pems-donut.js`, `pems-donut.css` and `pems-charts.js` (its colours are the `--pems-chart-*` tokens `BkChartSpec` already uses).

## 2026-11-02 - Chart wave C2: line charts; Chart.js retired (SCRUM-337)

### Added
- A `line` kind for `<pems-chart>`: `BkChartSpec.Line(ariaLabel, emptyText, times, decimals, series...)` (labels are invariant ISO times) and a `LineView` in the Bklit island (`frontend/dashboards/src/islands/ChartIsland.tsx`, the library's `LineChart`); a zero reading is a value, only no readings is empty. The bundle `dist/dashboards/dashboards.js` is rebuilt (`npm run build`, offline).

### Changed
- The condition monitoring trend page (Reliability > Trend) draws its readings with `<pems-chart>` instead of a canvas and Chart.js; the inline chart script is gone.

### Removed
- The vendored Chart.js (`wwwroot/lib/chartjs`, versions 4.4.1 and 4.4.4): no page uses it any more. `pems-charts.js` stays until the home donut moves (C3).

## 2026-11-02 - Chart wave C1: one chart host (SCRUM-337)

### Added
- `<pems-chart spec="..." />` in PEMS.UI: the host of a Bklit chart (`data-bk-chart`, drawn by `dist/dashboards/dashboards.js`) and its visually hidden table (or line, for a gauge) with the same numbers, the markup the `_BkChart` partial rendered. `BkChartSpec` / `BkSeries` moved to PEMS.UI.Abstractions (namespace kept, no page or controller changed).

### Changed
- The five report pages, the maintenance KPI page, the letter cartable report and the part catalogue reports take their 31 charts from `<pems-chart>`. They look the same.

### Removed
- The `_BkChart` partial.

## 2026-11-02 - Confirm and alert dialog; the Admin and Warehouse area views adopted (SCRUM-483, SCRUM-481, SCRUM-482, SCRUM-487)

### Added
- `pems-confirm.js` (PEMS.UI): one shared native dialog for `data-pems-confirm="text"` (button, link, form; tone, title and live-count options) and `window.PemsDialog.confirm / alert` for scripts; layouts carry the texts (`Confirm_Title`, `Confirm_Ok`, `Confirm_Cancel`, fa and en). `ConfirmScriptTests` checks the contract.

### Changed
- 93 browser `confirm(` calls reduced to 4 (two are validated first by their own handler, two belong to the letter bulk form); 4 `alert(` calls in the work order view use the dialog.
- **The 84 area views (Admin, Warehouse) were never converted and never counted by the ratchet.** Converted now: 58 alerts, 60 badges, 145 buttons, 339 controls, 237 labels, 13 modals, 11 tab strips; the ratchet scans `PEMS.Web/Areas` too (its baselines now include what is left there: tables 52, date and conditional controls, a few alerts and badges).

## 2026-11-02 - Labels, modal frames, dropdowns, tabs and breadcrumbs; library-first protocol (SCRUM-482, SCRUM-487)

### Added
- `pems-label`, `pems-modal` and `pems-offcanvas` (frame mode of `PemsModal` / `PemsDrawer`: `ModalOptions.Frame`, `DrawerOptions.Frame`, `OverlaySize.ExtraLarge`), `pems-dropdown-menu`, `pems-nav`, `pems-crumb-trail` (`FrameState`) in `PEMS.UI`.
- `GuidelineRegistryTests`: every `pems-*` tag helper and every registered component key must be listed in chapter 02 of the guideline.

### Changed
- 945 form labels, 99 modals, 3 side panels, 16 dropdown menus, 9 tab strips and 1 breadcrumb in the views moved; ratchet: form-label 946 to 1, modal 99 to 0, dropdown 16 to 0, tabs 8 to 0, breadcrumb 1 to 0, offcanvas 2 to 0. Modals whose form was the `modal-content` itself (4) now put the form inside the frame.
- Guideline chapter 02: the library-first protocol for agents (search, modify safely, add to the library first, never hand-write), the registry table rebuilt as one table with current status; AGENTS.md rule and the PR template line strengthened.
## 2026-11-02 - Skeleton wave S3: no "Loading..." placeholders come back (SCRUM-337)

### Added
- Adoption ratchet pattern `loading-text`: "Loading...", "در حال بارگذاری" and "در حال جستجو" written as a placeholder in a view or a page script. A skeleton's own `label="..."` is not counted. The baseline is zero, so any new loading text fails the build; use `<pems-skeleton>` or `PemsSkeleton.show`.

### Removed
- The organization chart's unused `data-loading-text` attribute.

## 2026-11-02 - Skeleton wave S2: panels that load content (SCRUM-337)

### Changed
- The organization chart shows a card skeleton instead of a spinner while it loads; the correspondence cartable shows skeleton rows while a thread's replies load; the letter composer's distribution-group menu, the part catalogue duplicate search and check, and the technical class description show a skeleton while their data loads (the result panel used to stay empty).
- The panels that only save (user permissions, permission matrix, task manager, notifications, maintenance calendar) keep their busy spinner: a skeleton stands for content that is coming, not for a save.

## 2026-11-02 - Skeleton wave S1: one loading placeholder (SCRUM-337)

### Added
- `<pems-skeleton kind="text|title|card|kpi|table|form" />` (Razor) and `PemsSkeleton.show(element, kind)` / `PemsSkeleton.html(kind)` (`pems-skeleton.js`, loaded by both layouts): the grey placeholder a part of the page shows while its data loads. Both build the same markup as the Blazor `PemsSkeleton`, which now takes the same `Kind`, `Rows` and `Cols`. A status region (`role="status"`, `aria-busy`) with "Loading..." for screen readers in the page language (`<body data-pems-skeleton-label>`); the pulse stops when the user asks for reduced motion.

### Changed
- The help drawer, the global search, the letter preview and the position org chart show the skeleton while they load, instead of "Loading..." text. Global search no longer shows Persian text in the English interface.

### Removed
- The unused skeleton styles in `pems-glass.css`; the styles live in `pems-ui.css`.

## 2026-11-02 - KpiTile wave K4: dashboards (SCRUM-337)

### Changed
- Inventory, AI insights (delays), DCC, equipment classification, QC and QC KPIs, the relationship gap report, the CBM dashboard, reliability data quality and the availability simulation take their 41 number tiles from `<pems-kpi-tile>` instead of a large bold number over a muted label. Coloured numbers keep their colour through `tone`; a label that had an icon in front of it (DCC, QC) shows the icon in the tile's coloured square; CBM keeps its second line as `sub`; tiles inside a card row (equipment classification, data quality) are compact.
- The DCC "Relationship Explorer" card stays as it is: it is a link, not a number.

## 2026-11-02 - KpiTile wave K3: detail-page tiles (SCRUM-337)

### Added
- `<pems-kpi-tile compact>`: a small tile for a detail page (tighter, 18px number, no lift on hover), and `tone="danger|success|warning"` to colour the value.

### Changed
- Asset details (status, criticality, open work orders, total cost), reliability details (MTBF, MTTR, availability, failure count), replenishment details (usable with on-hand minus reserved under it, gross demand, covered, shortage) and the production run reconciliation (input, output, loss, difference in red or green) take their 19 tiles from the component. The number now sits over its label like every other tile; empty values show a dash instead of "N/A".

## 2026-11-02 - KpiTile wave K2: the other kpi-card pages, `_KpiCard` retired (SCRUM-337)

### Changed
- Discipline details, the engineering dashboard (health score, first-pass approval), engineering document intelligence and OCR processing take their 16 tiles from `<pems-kpi-tile>`.
- `<pems-kpi-tile model="...">` takes a `KpiCardViewModel` built in code (title, count with a dash for zero, icon, colour, link, hint; an attribute on the tag wins). The home dashboard, the engineering dashboard summary, the production dashboard (now a list in a code block) and the part catalogue reports use it.

### Removed
- The `_KpiCard` partial and its two golden-markup tests; `KpiCardViewModel` stays as the data of a tile built in code.

## 2026-11-02 - KpiTile wave K1: report pages (SCRUM-337)

### Added
- `<pems-kpi-tile label="..." icon="bi-..." color="green">value</pems-kpi-tile>` in PEMS.UI: one number with its label, the same kpi-card markup as the `_KpiCard` partial. The value is the page's own text (counts, decimals, units); an empty value shows a dash; `href` makes the tile a link, `hint` its tool tip, `sub` adds a line under the label. Adoption ratchet pattern `kpi-tile` (hand-written `class="kpi-card"`).

### Changed
- The six report pages (correspondence, CMMS, engineering, operations, procurement, VDR) take their 40 tiles from the component. The look stays the same; the icons are hidden from screen readers.

## 2026-11-02 - InfoGrid wave I4: CMMS and transmittal headers (SCRUM-337)

### Changed
- Job plan, maintenance strategy, permit, work order, work request and transmittal details take their header blocks from `<pems-info-grid>` (6 grids, 56 items). Labels are localised keys without a trailing colon; 13 new keys (`Info_*`, English and Persian) replace hard-coded English labels such as "Permit Issuer:", "Started:", "From Plan:". Empty values show a dash instead of "N/A"; the permit "Validity" became valid from / valid to. On the work request the emergency, HSE and risk badges and the priority rationale sit over the grid.

### Not moved, on purpose
- Asset, reliability and production run details show quantity tiles (KpiTile, later); the letter list cards keep their one-line meta text.

## 2026-11-01 - InfoGrid wave I3: procurement and warehouse headers (SCRUM-337)

### Changed
- Purchase order, contract (and its procurement origin), tender, material requisition and material item details take their header blocks from `<pems-info-grid>` (7 grids, 43 items): the label over the value in the same grid as the other detail pages, instead of a bold "Label:" before the value or a muted label in a Bootstrap column. Labels are localised keys without a trailing colon (the hard-coded English "Contract No:", "MR Number:", "Equipment Tag:" ... are now localised); the contract's "Start / End" becomes two items; numbers, codes and dates read left to right in Persian.

## 2026-11-01 - InfoGrid wave I2: description lists of detail pages (SCRUM-337)

### Added
- `<pems-info-grid layout="rows">`: each label beside its value (side panels, long technical lists), label over value again at phone width. `value-class` keeps a page's own hook on a value.

### Changed
- Part catalogue request, pre-procurement, purchase order and task details take their description lists from the component (6 grids, 54 items). The page styles `pc-dl` and `tm-dl` are removed. An empty value now shows a dash.

## 2026-11-01 - InfoGrid wave I1: the label / value block of detail pages (SCRUM-337)

### Added
- `<pems-info-grid>` / `<pems-info-item label="...">` in PEMS.UI: the label / value block at the top of a detail page, written as a description list (screen readers read each label with its value) in the responsive grid the pages already used. Options: `wide`, `num` (numbers, codes and dates in a fixed-width left-to-right run), `mono`, `ltr` (phone numbers), `tone="danger"`; an empty value shows a dash. Styles in `pems-ui.css`, loaded by the layout.
- Adoption ratchet pattern `info-grid` (hand-written `vs-info__label` and `<dt>`), so the hand-written form cannot come back.

### Changed
- User, engineering document, equipment, VDR and vendor details take their label / value blocks from the component (8 grids, 49 items). The look stays the same.

## 2026-11-01 - RelatedList wave R3d: work order details (SCRUM-337)

### Changed
- Work order details: its five tables come from `<pems-related-table>`: workflow history, labour, spare parts used, tasks and required materials. The page keeps its tabs, its actions, its forms and the height-limited scroll areas around the labour and spare parts tables. This finishes the RelatedList waves for the heavy detail pages.

## 2026-11-01 - RelatedList wave R3c: VDR details (SCRUM-337)

### Changed
- VDR document details: its four tables come from `<pems-related-table>`: submission history, comment management, workflow history and related correspondence. The page keeps its tabs, its actions and its forms.

## 2026-11-01 - RelatedList wave R3b: permit details (SCRUM-337)

### Changed
- Permit details: its seven tables come from `<pems-related-table>`: execution gate checks, approval steps, LOTO points, isolations, SIMOPS conflicts and links, and status history. The page keeps its sections, its actions and its forms.

## 2026-11-01 - RelatedList wave R3a: part catalogue request and RCM / FMEA class (SCRUM-337)

### Changed
- Part catalogue request (edit): the equipment, attribute and note tables come from `<pems-related-table>`; removing an equipment line uses `<pems-related-remove>`. The page keeps its own sections, the sticky table headers and the attribute script (it finds the table by its `id`).
- RCM / FMEA class detail: the functional failure, FMEA item and RCM decision tables come from `<pems-related-table>`.

## 2026-11-02 - Bare form controls: `pems-input`, `pems-select`, `pems-textarea` (SCRUM-487, #487)

### Added
- `pems-input`, `pems-select`, `pems-textarea` tag helpers and `ControlState` in `PEMS.UI`: the Bootstrap control classes (size, `kind="check"`, `css`) with every other attribute kept; `asp-for` / `asp-items` work because they derive from the built-in helpers.

### Changed
- 1271 inputs, selects and textareas in 177 views moved; ratchet: text-input 1373 to 169, select 706 to 0, textarea 120 to 0, check-radio-switch 75 to 34 (what is left: date and time inputs, controls with a conditional attribute, `form-switch` wrappers).
- Page tests no longer depend on attribute order (class first). `LetterPhase2ViewTests` follows the progress bar markup of the 2026-11-01 batch (it was not run then).

## 2026-11-01 - Sprint membership is set and verified when a batch starts (SCRUM-479)

### Changed
- Guideline chapter 0 and AGENTS.md: moving an issue to In Progress does not put it in the sprint; set the sprint field (`customfield_10020`) in the same step and verify with `sprint in openSprints()`. The session sweep also lists In Progress issues with no sprint. Found when eight issues of the component batch sat outside Sprint 1.

## 2026-11-01 - The rest of the buttons in the views (SCRUM-53, #31)

### Changed
- `<pems-button>` takes `tone="none"` (the page passes the class), `disabled="@(cond)"` and `as="label"`/`as="span"`; `ButtonOptions.Tone` is nullable. 91 more buttons in 49 views moved; the button ratchet is down to the 4 buttons built inside JavaScript strings in `_ContextualHelpDrawer`.

## 2026-11-01 - Card, progress, accordion, list-group and spinner components (SCRUM-53, #31)

### Added
- `PemsCard`, `PemsProgress`, `PemsAccordion`/`PemsAccordionItem`, `PemsListGroup`, `PemsSpinner` in `PEMS.UI` (options records, manifests, samples, tag helpers `pems-card`, `pems-progress`, `pems-accordion`, `pems-accordion-item`/`-header`, `pems-list-group`, `pems-spinner`) writing the Bootstrap markup the pages wrote by hand.

### Changed
- All 25 hand-written blocks in 14 views moved; ratchet baselines for card, progress, accordion, list-group and spinner are now empty (the accordion-item counter no longer matches `pems-accordion-item`). `Letter/Dashboard` `BarRow` became async because it contains a tag helper.

## 2026-11-01 - RelatedList wave R2: tender, procurement package and receipt details (SCRUM-337)

### Changed
- **Tender details:** invited vendors, invitations, bids and clarifications are related sections.
- **Procurement package details:** MRs, quotations, communications and approvals are related sections. Its English-only headings, empty texts and buttons now read in the language.
- **Incoming receipt (IRN) details:** lines, disposition records and status history are related sections; so are receiving from the PO and recording a disposition.
- **Inside the sections:** add forms use `<pems-related-add>` where they are simple and keep their layout otherwise. Every table comes from the component, and the buttons are `pems-button`. Confirmations read in the language.
- 16 texts in English and Persian. The header workflow buttons of the receipt are not changed (SCRUM-53 / SCRUM-483).

## 2026-11-01 - RelatedList: child collections of a detail page (SCRUM-337)

### Added
- **PEMS.UI RelatedList tag helpers:**
  - `<pems-related-list>`: a section with icon, title, count and empty text.
  - `<pems-related-table>`: the child table; it keeps the page's `id` and `data-*` hooks.
  - `<pems-related-add>`: the add form under the table, with the parent key and the antiforgery token.
  - `<pems-related-remove>`: the delete form of one row, with the row and parent keys and an optional confirmation.
  - `<pems-related-row-form>` + `<pems-related-save>`: a row edited in place; the inputs point at the hidden form with `form="..."`.
  - Styles `lp-rel-*` in `pems-list.css`.

### Changed
- JobPlan details: the task and material lists are related lists, with labelled add fields.
- Administration: Numbering, Routing rules and Contract approval authority use the list frame. Each row is edited in place through the component. 8 texts in English and Persian.

## 2026-11-01 - Contract creation SQL tests pass again (SCRUM-498)

### Fixed
- `ContractCreationAtomicitySqlTests` T12 and T13 failed with Forbid: the test user had no user name, so the tender creator separation (P0-10) could not verify the approver and failed closed. The test user now has its name; the product behaviour is unchanged.

## 2026-11-01 - List page component, wave 4b: Administration settings lists (SCRUM-337)

### Changed
- SoD policies, storage providers, storage routes, workflow definitions, help articles and the PO authority table are built from the list-page component; 32 texts in English and Persian (headings, notes, empty texts, provider health, confirmations, publish / unpublish).
- The storage provider count cards are the KPI row; the help filters are chips; the PO authority rule form opens from the toolbar (`pems-list-popover`). Row actions stay.
- Not converted: contract approval authority, numbering and routing rules edit their rows in place; they move with the RelatedList / DataTable row-form mode.

## 2026-10-31 - List page component, wave 4a: users, roles and base data (SCRUM-337)

### Changed
- Users, Roles, Departments, Disciplines, Employees, the Audit Log, Security Events and the Authorization Audit are built from the list-page component; 68 texts in English and Persian (headings, notes, columns, empty texts, statuses, confirmations, audit actions, personnel types).
- Filter rows moved into the filters dropdown, each active filter (also a user opened from another page) is a chip, and paging keeps the filters. The user confirmations read in the language. Row actions, the reset-administrator link and the create / edit modals stay.
- The Admin area loads the PEMS.UI tag helpers from its `_ViewImports`. The adoption baseline is lower for these views. The settings tables of Administration (approval authorities, numbering, SoD, storage, routing, workflow, help) follow in wave 4b.

## 2026-10-31 - List page component, wave 3: procurement and warehouse lists (SCRUM-337)

### Changed
- Purchase Orders, Tenders, Material Requisitions, Vendors, Contracts, Procurement Packages, Inventory Transactions, Store Requisitions, Incoming Receipts (IRN), Replenishment, the Material Master and Part Catalogue Requests are built from the list-page component; 145 texts in English and Persian (headings, columns, empty texts, notes, and the statuses and transaction types that were shown as stored values).
- Filter rows, status selects and the Part Catalogue side panel moved into the filters dropdown (`<pems-list-filter-select>`), each active filter is a chip, and paging keeps the filters (the Material Master pager lost "low stock" and "critical"). A tender list opened from a package shows the package as a chip and offers New for that package.
- The warehouse views load the PEMS.UI tag helpers from the area's `_ViewImports`. The create modals stay until SCRUM-482. The adoption baseline is lower for these views.

## 2026-10-31 - Badge completed in the views (SCRUM-53, #31)

### Changed
- `<pems-badge>` takes `tone="none"` (the page passes the classes), a runtime tone (`tone="@x"`) and the other attributes of the tag; 258 more badges in 106 views moved, the `text-bg-*` view helpers now return tone names, the badge ratchet is down to the 4 toast lines in `_Layout` (the counter no longer counts `bi-person-badge` icons).

## 2026-10-31 - `<pems-button>` takes `asp-*` routing (SCRUM-53, #31)

### Changed
- `<pems-button as="a" asp-controller asp-action asp-route-*>` builds its href through the built-in anchor helper (the tag helper derives from it); 291 more links in 147 views moved; the button ratchet fell again.

## 2026-10-31 - `<pems-button>` and the buttons in the views (SCRUM-53, #31)

### Added
- `<pems-button tone size outline css as>text</pems-button>`: writes a `button` (or an `a` with `as="a"`) with the classes from `ButtonState`, keeps the page's own attributes (type, id, href, data-*, onclick) and content. Tones neutral, primary, danger, success, warning, info, light, dark; sizes small, medium, large.

### Changed
- 741 static buttons and links in 181 views now use `<pems-button>` with the same classes; the button ratchet fell from 1126 to 385. Not moved: tags with `asp-*` attributes (the built-in anchor helper does not run on a renamed element), tags with Razor expressions in the start tag, buttons inside `<script>` strings, solid `btn-primary`, `btn-link`, and other special forms.

## 2026-10-31 - Badge and Button skin, `<pems-badge>` (SCRUM-53, #31)

### Added
- `BadgeOptions` and `ButtonOptions` get `Skin` (default Bootstrap: today's `badge bg-*` / `btn btn-*` markup; Pems: the library classes) and `CssClass` (layout helpers such as `ms-1`, `w-100`). `ButtonOptions.Outline` writes `btn-outline-*`. `Tone` gains Info, Light and Dark (no Pems-skin colour yet).
- `<pems-badge tone="warning" css="ms-1">text</pems-badge>`: tones neutral, primary, danger, success, warning, info, light, dark.

### Changed
- 265 static `<span class="badge bg-*">` blocks in 82 views now use `<pems-badge>` with the same output; the ratchet baseline for badges fell from 689 to 405. Badges with computed classes (`@badgeClass`) and `text-bg-*` stay for the next batch.
- The button and badge golden manifests were re-recorded; the empty and error states keep the Pems skin for their button.

## 2026-10-31 - List page component, wave 2b: the other CMMS lists (SCRUM-337)

### Added
- `open="true"` on `<pems-list-kpis>` and `<pems-list-kpi-toggle>`: the KPI row shows first until the viewer hides it.
- `<pems-list-filter-select id name label value all-text items>`: one select in the filters dropdown, so a page no longer writes the select by hand (SCRUM-341 ratchet).
- `<pems-list-popover id icon label primary>`: a toolbar tool that opens a dropdown panel with the page's own short form (no modal).

### Changed
- Criticality Assessments, Equipment Criticality, Mechanical Equipment, Failure Mode Catalogue, Shift Handovers, RCM / FMEA coverage and the Equipment / Functional Location assignment batches are built from the list-page component; 88 texts in English and Persian. Paging on Criticality Assessments now keeps the filters. The assignment upload opens from the toolbar's Upload button. The adoption baseline is lower for these seven views (badges, buttons, tables, inline scripts).

## 2026-10-31 - Organization import saves again (SCRUM-497)

### Fixed
- **Administration > Organization > Excel import:** committing a valid file failed with "Nothing was saved: The configured execution strategy 'SqlServerRetryingExecutionStrategy' does not support user-initiated transactions". The save now runs inside the SQL Server retry strategy, like the other services. New `OrganizationImportSqlServerTests` (real SQL Server with `EnableRetryOnFailure`); guideline 01 section 3 states the rule.

## 2026-10-31 - Adoption ratchet (SCRUM-341)

### Added
- **PEMS.UI.Tests/AdoptionRatchetTests** and **tools/UiAudit/adoption-baseline.json**: per-view and per-script counts of 22 hand-written patterns (buttons 1148, text inputs 1379, badges 689, selects 716, tables 248 ...). The test fails when a count rises or a new file brings a pattern, and when a count falls without lowering the baseline. Pull request template and guideline 02 updated.

## 2026-10-31 - Alerts come from the component (SCRUM-481)

### Changed
- **PEMS.Web views:** 133 hand-written `alert alert-*` blocks in 67 views are now `<pems-alert tone=... css=...>` (new tag helper in PEMS.UI); the markup is the same, with a `role` added. `PemsAlert` takes page markup as content, extra classes (`CssClass`) and the tones primary and secondary.

## 2026-10-31 - Part Catalogue reports (SCRUM-478)

Owner request 2026-10-31: reports of the Part Catalogue for any period, with an Excel download. Everyone who may view the Part Catalogue sees them; the rows follow the request list's visibility rule.

### Added
- **Warehouse > Part Catalogue reports** (`PartCatalogueReport`). The page uses the list component and has six tabs. Each tab is one table and one Excel sheet:
  - **Summary:** KPIs and charts.
  - **By person:** who created, submitted, approved, returned or cancelled requests, and who registered IFS part numbers.
  - **Activity:** every action with its request.
  - **By equipment:** requests, registered part numbers, in progress and critical.
  - **Parts per equipment:** manufacturer, part numbers, supplier, class, unit, installed quantity, critical, specifications.
  - **Stages:** counts by status and by approval step, age of open requests, completed, average and median days to complete.
- **Period:** this month, last month, this quarter, this year, all time, or a custom range (both dates included). There are also filters for section, type, status, person and equipment.
- **Excel:** the Summary tab downloads the whole workbook; the other tabs download their own sheet. Headers follow the language, and the sheets are right to left in Persian.
- **Links:** both sidebars (Warehouse) and the report hub.
- **Accounts without an employee record** (for example a system admin) can open the reports. With Admin, Review or Approve they see every request; otherwise they see nothing.

### Changed
- The request list and the reports share one visibility rule (`PartCatalogueRequestScope`). The list behaves as before.

## 2026-10-31 - Agents run the issue-creation check themselves until SCRUM-475 (SCRUM-475)

### Changed
- Chapter 0 section 5d and AGENTS.md: until the nightly `tracker-check` runs, an agent reads each issue back after creating it and sweeps the open issues from SCRUM-400 on (parent epic, `[#N]` title, labels, `qa-pending`) at the start of a session and before any In Review, fixes metadata findings and reports the rest.

## 2026-10-31 - PEMS.UI components render today's look (SCRUM-480)

### Changed
- **PEMS.UI:** alert, modal, drawer, confirm-dialog, tabs and breadcrumb take `Skin`; the default `Bootstrap` renders the Bootstrap markup the pages use now, `Pems` keeps the library classes and native dialog. `pems-overlay.js` copies the row key of a Bootstrap modal opener.
- **Layouts** (`_Layout`, `_LayoutEmbed`, `_AuthLayout`): load `pems-ui.css`, `pems-overlay.js` and `pems-form.js` from PEMS.UI.

## 2026-10-31 - List page component, wave 2: CMMS (SCRUM-337)

### Added
- `<pems-list-new modal="...">` opens the page's own create modal (a button instead of a link); `<pems-list-export label="...">` names an export that is not the filtered list. A page's TempData message can sit inside the full-height list page.

### Changed
- Work Orders, Work Requests, Equipment, Functional Locations, Instruments, Letter Tags, Maintenance Plans, Maintenance Strategies, Job Plans, Spare Parts, Permits, Inspections, Findings and Assets are built from the list-page component. Each page keeps its filters, columns, modals, row actions and permissions. Count cards became KPI chips on demand; status button rows (Work Requests, Permits) became the status filter, and "pending my approval" a switch in it; page notes became the title tool tip; coverage, the failure-mode catalogue and bulk assignment moved into the strategies' "more" menu; status badges became tone pills.
- The English and Persian texts written in these pages (headings, columns, empty texts, notes, confirmations and work-order, work-request, permit, finding, instrument and asset statuses, priorities) are resource keys in both languages now (prefixes `Wo_`, `Wr_`, `Tg_`, `Ins_`, `Fn_`, `Mp_`, `Jp_`, `Pt_`, `Eq_`, `Fl_`, `In_`, `Ms_`, `Sp_`, `As_`, `Pri_`).

## 2026-10-31 - Login page in one language (SCRUM-477)

### Fixed
- **Login page:** the page was partly hard-coded. With the Persian language cookie, only the link "Use a recovery code" was Persian among English text, and the sign-in errors were always Persian. Every text of the login page now comes from SharedResource in both languages: the title, hints, Remember me, Sign In, the loading text, Forgot password, the validation messages and the sign-in errors.
- **Sign-in layout** (`_AuthLayout`): now takes `lang`, `dir` and the Bootstrap RTL stylesheet from the current language, so the Persian sign-in pages are right to left. The brand line and the footer are translated.

### Changed
- **Validation messages and `[Display]` names** of view models are now looked up in SharedResource (`AddDataAnnotationsLocalization` provider). A text without a key is shown as written, as before.

## 2026-10-30 - One guard for every upload; sandboxed preview (SCRUM-202)

### Added
- `IUploadGuard` (PEMS.Application/Uploads): every uploaded file is checked against the action's profile (Attachment, Image, Spreadsheet, Csv, Pdf, LicenceFile) - extension allowlist, declared content type, first bytes, size, then the malware-scan hook. Executables, scripts, HTML and SVG are never accepted.
- A global MVC filter runs the guard before model binding for all 34 upload actions (each carries `[UploadPolicy(...)]`); files sent to an action without a policy are refused. A refused page post returns to the page with the message; fetch/AJAX gets 400 JSON, `/api` a problem.
- Malware-scan hook `IMalwareScanner`, offline only: `None` (default) or `Command` (a scanner installed on the server, e.g. ClamAV `clamscan` or Defender `MpCmdRun`, run on a quarantined copy; a failed or timed-out scan refuses the file).
- Settings `Uploads__MaxFileSizeMb` (25), `Uploads__MaxRequestSizeMb` (100) and `Uploads__MalwareScan__*` in all six env files; Kestrel, IIS in-process and the form reader follow the request limit.
- `Files/Preview/{id}`: same access check as Download; PDF, raster images and text are shown inline, every other type is downloaded.
- Served files carry `X-Content-Type-Options: nosniff`, a `Content-Security-Policy` (sandbox; PDFs without `sandbox` because Chromium's viewer refuses it) and PEMS's own content type for the extension.

### Changed
- Profile photos, drawn signatures and letter editor images are stored in the file store (outside wwwroot) and served by `Files/Image`, which needs a login. Old `/uploads/profile-photos|signatures|letters/inline` URLs keep working through the same action; nothing under `/uploads` is served as a static file any more (old editor images, 404 since the containment work, show again).
- The correspondence signature check uses the shared allowlist table.


## 2026-10-30 - Receiving against PO lines and incoming supply (SCRUM-473)

Owner decisions 2026-10-30:
- **D6a:** quantity in QC counts as incoming until the IRN is closed.
- **D6b:** the buyer decides "replacement from vendor" (the default, the PO line reopens) or "close short" for a rejected quantity.
- **D7:** the Warehouse Manager resolves Hold from My Work.
- **Over-receipt:** allowed, with a warning and on the OS&D report.
- **D8:** imported POs without lines stay out of incoming supply.

### Added
- **Receiving against a PO:** an IRN raised against an issued PO receives its lines ("Receive from PO"). Each IRN line links to its PO line (`IrnReceiptLines.PurchaseOrderLineId`, migration `PoLineReceivingAndIncomingSupply`). These are warnings, not errors:
  - more than the open quantity;
  - another warehouse than the line's delivery warehouse;
  - inspection required and not released.

  The vendor must be the PO's vendor.
- **Delivery warehouse per PO line:** defaults from the pre-procurement demand. A stock line needs one to be submitted.
- **Inspection release before shipment per PO line:** optionally against the project's ITP. A user with IRN Approve can release.
- **OS&D report** per IRN, printable: over, short, rejected/damaged and Hold against the open quantity before the receipt.
- **Quantity buckets per PO line** (`PoLineSupply`), shown on the PO page: ordered, in QC, accepted, Hold, rejected (replaced / closed short), open, over-received.
- **Workflow `IRN / HoldResolution`** (17 module workflows): Hold left by an approved disposition is a task for `WH.Manager`. The accepted part is posted to stock; the rejected part follows the buyer's decision.
- **Incoming supply in net demand:**
  - open quantity of stock lines of issued POs at the delivery warehouse, plus quantity in QC at the receiving warehouse;
  - the result is now `CompleteNetDemand` (Projected = Usable + Incoming - Unreserved);
  - a line in another unit, or without a delivery warehouse, makes the result not definitive.

### Changed
- Pre-procurement planned supply no longer counts quantity already on an issued or closed PO line (it is incoming supply), so no unit is counted twice. The replenishment calculator version is now 2.
## 2026-10-30 - Command palette and permission-checked global search (SCRUM-64)

### Added
- Command palette: Ctrl+K / Cmd+K on every page, a click in the top-bar search box, or the search icon on a phone. It finds:
  - menus, read from the sidebar the server already filtered for the user;
  - actions (new letter, document, VDR item, work request, work order, equipment, MR, contract; My work, notifications, help, change password, theme and language), each shown only when the user passes the check of its page;
  - records of every module the user may open, five per type, with "Show all results".
- Keyboard and screen-reader support (dialog, combobox, listbox, `aria-activedescendant`), Light, Dark and Turquoise themes, RTL, phone layout. Component `pems-command-palette.js/.css` in PEMS.UI; no library, no external call.
- Security contract of search providers: every `ISearchableEntityProvider` declares `SearchAccessRule Access` (any user, module + action, or roles; lookup-only), equal to the page its results open. `GlobalSearchService` checks it before the provider runs; row scopes (letter confidentiality, own discipline, own notifications) stay in the providers.

### Changed
- `/GlobalSearch` (the top-bar search page) shows the same checked results as the palette. Before, it queried nine tables directly with no permission or row check, so work orders, confidential letters and documents of other disciplines could be found by any signed-in user.
- Vendor and contract results now need Vendors View / Contracts View, discipline results DisciplineWorkspace View (palette and search page). Form pickers (`/SearchApi?type=`) are unchanged.

## 2026-10-30 - Rich text as a standard field type, sanitized on the server (SCRUM-59)

### Added
- Field kind `RichText` (JSON `"kind":"richText"`) in `FieldDescriptor`: a form from the form builder can hold formatted text. `PemsField` renders it as a labelled `<textarea data-pems-rte>` (a plain textarea without JavaScript).
- `PEMS.UI/wwwroot/pems-rte.js` + `pems-rte.css`, loaded by the layout: the one rich-text editor of PEMS (vendored Quill 1.3.7, BSD-3-Clause, loaded only on pages with a rich-text field).
  - A Persian page starts right-to-left, an English page left-to-right; the direction button switches a paragraph.
  - Every toolbar control has a localised name (`Rte_*`); a required editor is checked on submit; the image button appears only when the field gives an upload URL.
- `FormValueSanitizer` (`PEMS.Web/Definitions`): the server step for posted form values. Rich-text values go through `IRichTextSanitizerService`, an empty editor becomes empty, names the form does not declare are dropped, other values stay as posted.

### Changed
- `_RichTextEditorScripts` (Letters) is now an adapter over `pems-rte.js`: no inline script, same behaviour (editor under its textarea, image upload, `rte-change`).
- `RichTextSanitizerService` is stricter:
  - only the editor's `ql-*` classes are kept (no page CSS classes in stored content);
  - links and images only use http, https, mailto or a relative URL;
  - a link with a `target` gets `rel="noopener noreferrer"`.
  It applies when content is saved; stored content is unchanged until it is saved again.

## 2026-10-30 - List page component, wave 1: document control (SCRUM-337)

### Added
- Two optional list-page tools in `PEMS.UI`: `<pems-list-menu>` (an icon tool with the page's own dropdown items) and `<pems-list-bulk>` (a bar shown while rows are ticked with `data-lp-select` / `data-lp-select-all`; its forms post the ticked ids). Three generic keys (`Lp_SelectedCount`, `Lp_SelectAll`, `Lp_SelectRow`).

### Changed
- Document Register, Document Revisions, Transmittal, TQ / TSR / RFI, MDB, MOC and Document Workflow are built from the list-page component: full-window table, one icon toolbar, filters in a dropdown with chips, counts as KPI chips on demand, the shared empty state. Each page keeps its filters, columns, actions and paging. The Document Register's saved and quick filters moved into one toolbar menu, and its row selection into the shared bulk bar (no page selection script). Document Workflow shows the queue and the recent history as two panels.
- The English texts written in these pages (headings, columns, empty texts, TQ and MOC statuses and risk levels) are resource keys in both languages now (prefixes `Dr_`, `Rv_`, `Tq_`, `Moc_`, `Mdb_`, `Dw_`).

## 2026-10-30 - Purchase-order lines and approval by the PO authority table (SCRUM-470)

### Added
- Purchase-order lines (table `PurchaseOrderLines`, migration `PurchaseOrderLinesAndAuthority`) from the pre-procurement path:
  - "Create PO" on an MR issued to procurement, or raised from the procurement cartable, adds one line per MR item not already ordered, keeping the registered part;
  - the tender and awarded bid are linked when the MR's package has one;
  - "Add lines from MR" works on a draft PO.
- Line rules on submit (SAP text item / IFS no-part line):
  - a line that goes into stock must be catalogued;
  - a free-text line must be direct use or service, with a commodity group and a reason;
  - setting `Procurement__CatalogueOnlyLines` (all six env files, default `false`) allows catalogued parts only.
- The PO authority table, separate from the contract rules (table `PurchaseOrderAuthorityRules`, admin page Administration > PO authority). Nothing is preset.
- Workflow `PurchaseOrderApproval` (16 module workflows): on submit the PO goes to the role of the lowest active level whose currency and amount range match, as a task in My Work. With no match the PO waits as "responsible not set" and "Route again" retries.
- The approver must hold the routed role, and the creator or submitter can never approve. A rejection returns the PO to draft with the reason.
- `PRC.Buyer` gets PurchaseOrder Create/Edit; `PRC.Manager` (Procurement Manager) gets PurchaseOrder Approve and issues approved POs (owner decision 2026-10-30). Both rows are also added at startup on databases where these roles already exist; a row an admin already set is kept.

### Changed
- `PurchaseOrderService.IssueAsync` issues only an **approved** PO (Draft → Submitted → Approved → Issued). The issue action keeps its guard (PurchaseOrder Approve permission, creator cannot issue, SystemAdmin rule). Imported POs still arrive as Issued.
- R6: a concurrent issue now shows a clear message instead of the error page.

## 2026-10-31 - Jira issue-creation guard (SCRUM-479)

### Added
- `plan_sync.py tracker-check` also fails on an issue (SCRUM-400 and later) without a parent epic, without a `[#N]` title equal to its `plan-N` label, without `area-`, `doer-`, `effort-` labels, or In Review without `qa-pending`; the REST client now reads `parent` and the issue type. Tests added.
- Creation checklist in `AGENTS.md` and chapter 00 section 5d; learnings-log entry; open points for the owner in chapter 06 (required Parent in Jira, `JIRA_*` secrets).
- Plan rows 0423 and 0478 for issues that had none.

## 2026-10-29 - Pre-procurement intake in the procurement cartable (SCRUM-471)

### Added
- Every purchase now enters the **procurement cartable** first (owner decision 2026-10-29): table `ProcurementDemands` (migration `PreProcurementDemands`) with one live item per source (filtered unique index `UX_ProcurementDemands_LiveSource`), and `MaterialRequisitionItems.ProcurementDemandId` as the two-way origin link.
- Sources:
  - "Send to procurement" on an open replenishment recommendation (the recommendation becomes `Converted`, history `SentToProcurement`);
  - direct-purchase lines of a released work order, raised with "Request from warehouse" (SCRUM-472);
  - an engineering MR when it reaches "Issued to Procurement".
- New workflow `PreProcurement`, one task per item in the procurement role queue of My Work (contract and binding; 15 module workflows now). New roles `PRC.Buyer` and `PRC.Manager` and permission module `PreProcurement`.
- Procurement cartable page (`/PreProcurement`, sidebar Purchasing). On each item the buyer can:
  - add a material demand to a new MR or an existing Draft MR, carrying the registered part;
  - accept an engineering MR, or return it to engineering (back to Approved);
  - dismiss an item with a reason.

### Changed
- Replenishment run: quantity already in procurement (open items, and converted items whose MR is not closed or cancelled) is subtracted before recommending (design §6.1 PlannedSupply), so a shortage is never recommended twice. A recommendation fully covered closes as `CoveredByProcurement`.

## 2026-10-31 - PEMS.UI: overlays, navigation, more field kinds and the form shell (SCRUM-336, SCRUM-338, SCRUM-352)

### Added
- Components in `PEMS.UI` (each with typed options, texts as inputs, a manifest snapshot, a sample, render tests in fa and en): `alert` (trace id + copy), `modal` (native dialog, one modal for many rows through the opener's row key), `drawer`, `confirm-dialog` (optional required reason, antiforgery token, posts the row key), `tabs`, `breadcrumb`, `stepper`, `menu`, `side-panel-nav`, `form-section`, `action-bar`.
- Field kinds: Password (value never rendered back), Money, Time, Radio, Switch, Tags, CheckboxMatrix (`Options` rows x `Columns`, posts `row|column` pairs); `<pems-field>` maps DataType Password, Currency, Time.
- `pems-overlay.js` (dialogs, tabs, menu, copy, dismiss) and `pems-form.js` (leave guard when `FormDefinition.WarnOnLeave`), both offline and idempotent; `ButtonOptions.Opens` / `RowKey` open a dialog for a row.

### Not built (follow-ups)
- No page uses the new components yet: adoption tasks per component are in the plan (see the adoption tasks of SCRUM-338). Lookup/TreeSelect fields stay with SCRUM-57 and the registry (#10).

## 2026-10-29 - Design token file moved into PEMS.UI (SCRUM-29, SCRUM-19)

### Changed
- The Light and Dark token blocks (`:root`, `[data-theme="dark"]`, `:root[data-theme="dark"]`) moved verbatim from `PEMS.Web/wwwroot/css/site.css` to `PEMS.UI/wwwroot/tokens.css`, served as `/_content/PEMS.UI/tokens.css` and linked right before `site.css` in `_Layout`, `_AuthLayout` and `_LayoutEmbed`. Same selectors and order, so no computed value changes. The theme and accessibility tests read the token file as well as `site.css`.

### Not built (follow-up SCRUM-476)
- Turquoise and the other theme blocks, hex colour and left/right replacement in the four shared CSS files, screenshot comparison.

## 2026-10-29 - Warehouse intake of work-order materials (SCRUM-472)

### Added
- Work-order materials have a supply code: **From stock** (default) or **Direct purchase** (SAP stock / non-stock component, IFS supply code). Migration `WarehouseIntakeSupplyCode`: `WorkOrderMaterials.SupplyCode` (default `Stock`) and `StoreRequisitionLines.WorkOrderMaterialId` (nullable link, no cascade).
- "Request from warehouse" on a released work order (Assigned, In Progress, On Hold) puts one task in the warehouse role queue of My Work (`WH.Manager`, `WH.Storekeeper`); new workflow `WarehouseIntake` with its module contract (14 module workflows now) and binding.
- Warehouse intake page (Warehouse area): the storekeeper picks the supplying warehouse (never pre-filled by inference) and the quantities; a Draft store requisition is raised for that warehouse with each line linked to its work-order line, and the task closes when every stock line is sourced. Submit, approve, reserve and issue stay in the existing store requisition flow.
- `IWarehouseIntakeService.GetDirectPurchaseDemandAsync`: the direct-purchase lines of released work orders, for the procurement intake (SCRUM-471).

### Changed
- Net demand: a work-order line supplied through linked requisition lines is counted on the requisition side (with its warehouse) and keeps only its unsourced quantity; only unlinked requisitions for the same work order and material are still an ambiguous overlap. Direct-purchase lines are excluded as `DirectPurchaseNotStockDemand` (informational, not blocking).
- A work-order material line that a live store requisition supplies can no longer be removed or have its supply code changed.

## 2026-10-29 - Demo pipeline: backup, smoke test, rollback, staging-first rule, runbook (SCRUM-313, SCRUM-314, SCRUM-317)

### Added
- `scripts/ci/smoke-test.sh`: anonymous post-deploy smoke test (health, database state, login form, stylesheet, protected page redirect, 404) run by `deploy-site.yml` after the health wait.
- `scripts/ci/backup-database.sh`: copy-only `BACKUP DATABASE` before a deploy when the optional secret `<P>_BACKUP_DIR` is set; a failing configured backup stops the deploy.
- `deploy-site.yml` inputs `ref` (rollback), `require_staged`, `allow_unstaged`, `backup`; `deploy-demo.yml` / `deploy-staging.yml` accept `rollback_ref` on a manual run.
- A staging run records the tag `staged/<tree hash>`; a demo run refuses a source tree without it (every demo deploy is preceded by a staging deploy of the same tree).
- `docs/deployment/RUNBOOK_DEPLOY_SITES.md`: deploy, roll back, reset and restore per site, access and owner table.

### Not built (follow-up task)
- Sample data pack load, demo licence install from a secret and automatic rollback after a failed smoke test: their dependencies (#140, #145, #352/#353, #301) do not exist yet. The landing site has no pipeline (#294).

## 2026-10-29 - plan-sync: tracker reconcile, pull, check and push (SCRUM-350)

### Added
- `tools/plan-sync/plan_sync.py`: `reconcile` (status differences, rows without issue, issues without row or Plan ID, duplicate titles), `pull` (tracker status into the plan rows), `tracker-check` (exit 1 on drift other than status) and `push` (summary, priority and plan-managed labels; dry run unless `--apply`). Issues come from the Jira REST API (standard library, `JIRA_*` environment variables, retry on 429/5xx) or offline from a Jira CSV/JSON export. `check` also fails on a duplicate task title.
- `.github/workflows/plan-sync.yml`: nightly and manual run (reconcile report, pull with a pull request, tracker-check); inert without the four `JIRA_*` repository secrets.
- 12 offline tests with a fake HTTP transport.

## 2026-10-29 - UI pattern audit: 30 heaviest pages reviewed (SCRUM-18)

### Added
- `docs/design/ui-pattern-review.csv`: hand review of the 30 heaviest pages (A convertible as is 13, B needs new components 16, C custom 1; 15 calls marked uncertain for the QA step).
- `docs/design/UI_PATTERN_AUDIT.md`: the heaviest-pages table lists 30 pages, the review table, the missing components (RelatedList, PdfViewer, TreeView, SidePanelNav, CheckboxMatrix, CommentsThread replies) and the convertible percentage per wave W1-W5 (reviewed pages measured, the rest estimated by a rule).

### Changed
- `tools/UiAudit/pattern-audit.py` reads the review file, counts table rows holding forms and PDF.js use, and writes the review and per-wave sections; static totals refreshed.
- Plan rows #322-#325 prompts list the components the audit found missing.

## 2026-10-29 - Jira key check on pull requests (SCRUM-349)

### Added
- `.github/workflows/commit-key-check.yml` (pull_request only, read-only, no secrets, no deploy) fails a PR when `SCRUM-<n>` is missing from the PR title, the branch name or any commit subject; merge commits, bot commits/PRs and `main`/`staging`/`demo` heads are exempt; batch keys missing from the title only warn. Logic and unit tests (standard library, offline) in `tools/commit-key-check`.

### Changed
- `docs/process/PLAN_TRACKER_WORKFLOW.md` section 3 now uses the `SCRUM-123` branch/commit/title convention of AGENTS.md (was `PEMS-123`); chapter 5, README and the `build.yml` comment no longer say that pull requests run nothing.

## 2026-10-29 - Docker image restore layer (SCRUM-445)

### Fixed
- `Dockerfile`: the restore layer now copies the project files of `PEMS.Licensing`, `PEMS.UI.Abstractions` and `PEMS.UI`, which `PEMS.Web` references; `dotnet restore` inside the image (also the Azure UAT build `az containerapp up --source .`) could not find them. `LinuxDeploymentArtifactsTests` is green again.

## 2026-10-29 - Registered part numbers in material requisition items (SCRUM-428)

### Added
- MR items link to the registered part their part number resolves to: a completed part catalogue request (`PartCatalogueRequestId`) or Material Master (`MaterialItemId`); migration `MaterialRequisitionItemRegisteredPart` (two nullable columns, indexes, restrict FKs). The service resolves on the server (exact, normalised); a registered part fills an empty description and unit; a typed number that is not registered stays free text, shown "Not catalogued".
- New MR form: the part number of each item is a searchable lookup over the registered parts (part number, manufacturer part number, description) that fills description and unit; a typed part can still be used; "Request a new part" opens the part catalogue. MR details show catalogued / not catalogued per item.
- `pems-select`: `data-pems-select-url` (page endpoint source) and `data-pems-select-create` (allow a typed value).

## 2026-10-29 - Tender invitations by the organisation's email (SCRUM-429)

### Added
- Email through the organisation's own SMTP server on MailKit 4.18.2 (MIT): `IEmailSender` with `SmtpEmailSender`; settings `Email__Enabled`, `Email__Host`, `Email__Port`, `Email__Security`, `Email__FromAddress`, `Email__FromName`, `Email__TimeoutSeconds` in every `env/*.env` (off everywhere), `Email__UserName` and `Email__Password` only in the secrets files.
- Tender details: "Send invitations" (one email per invited vendor from a fa/en template) and "Resend" for failed or skipped vendors, with the Tender Edit permission; sending runs in the background (Hangfire, 3 attempts); with email off the page says so.
- Table `TenderInvitationDispatches` (migration `TenderInvitationDispatches`): the send log on the tender (recipient, exact text, status Queued/Sent/Failed/Skipped, attempts, last error, who and when); an audit entry `SendInvitations`/`ResendInvitations` on the tender.

## 2026-10-28 - API quality gates (SCRUM-436)

### Added
- `tools/api-lint`: a Spectral ruleset of the REST standard (path form, no GET actions, 401/403 and problem+json on every operation, If-Match with 412/428 on writes, 201 on collection POST, camelCase names, declared security, summaries), `lint.sh` to lint the approved OpenAPI snapshot and `lint.sh selftest` to prove each rule fires on a deliberately bad document.
- `ApiConformanceTests`: every operation of the OpenAPI document driven through the real pipeline (401, 403, antiforgery, 404, 428/412, 422, 500, problem+json shape); `ApiPipelineBaselineTests`: in-process p95 guard.
- `tools/loadtest/pems-api-baseline.js` (k6, read-only API scenarios with per-endpoint budgets) and `docs/performance/API_PERFORMANCE_BASELINE.md` (budgets and the stored in-process baseline).
- The OpenAPI document now has operation ids, tags, summaries and descriptions, the declared cookie security scheme and no server list.
- The manual build workflow runs the API tests, the lint and its self-test as failing steps.

### Fixed
- Error responses of controller actions were sent as `application/json` instead of `application/problem+json` (the controller-level `[Produces]` overrode them); problems the framework builds itself (antiforgery 400, bare 404/405/415) now have the `urn:pems:problem:` type and an `errors` list.
- `PUT`/`POST` actions on `/api/v1/definitions` judged the body before looking the resource up; an unknown id is now 404 first.

## 2026-10-28 - Definition store REST API (SCRUM-434)

### Added
- Tables `Definitions`, `DefinitionVersions`, `DefinitionReferences`, `DefinitionStamps` (migration `DefinitionStore`) and the service behind them: draft, validate, publish (the old version is retired), rollback (an older version is published again as a new number), discard draft, export and import (hash-checked package), a runtime read side that serves the published version from a cache refreshed by a per-kind stamp.
- `/api/v1/definitions`: list, get, versions, draft (GET/PUT/DELETE with If-Match), actions `create-draft`, `validate`, `publish`, `rollback`, `export`, `import`; two concurrent edits give 412 for the second.
- Kinds `form` (the FormDefinition record) and `page` (regions of component instances, options checked against the component manifest); limits `Definitions__MaxPayloadBytes`, `Definitions__MaxInstancesPerPage`, `Definitions__MaxJsonDepth` in every `env/*.env`.
- Permission module `Definitions` in the permission matrix (grant it to a role to use the API; publish and rollback need Approve).

### Changed
- The generic audit trail no longer stores the old/new text of `PayloadJson` columns.

## 2026-10-28 - The plan is markdown files, not an Excel workbook (SCRUM-446)

### Changed
- `plan/rows/NNNN.md`: one file per backlog row (front matter, then Evidence, Prompt, Requirement, Report); `plan/sheets/*.md`: the other former sheets. A row edit now changes only that file's lines; two people editing different rows no longer conflict.
- `tools/plan-sync/plan_sync.py` reads the folder and gained `show`, `set`, `report`, `new` and `summary` (the old Summary sheet and Roadmap formulas, now over all rows); `export` no longer writes `plan/backlog.csv`. Standard library only (no openpyxl).
- AGENTS.md, guidelines 00, 01, 03-07 and README, the PR template, the workflow doc, ADR sources and the plan pages point at the folder; the manual build workflow runs the plan check.

### Removed
- `plan/backlog.csv`; `plan/PEMS_Backlog_Roadmap.xlsx` moved to `0 - trash/` (history only).

## 2026-10-28 - REST API walking skeleton and first resource (SCRUM-435)

### Added
- `/api/v1` (ADR-0009, guideline chapter 08): `PEMS.Web/Api` with RFC 9457 `application/problem+json` errors carrying an `errors` list, ETag / `If-Match` (412, 428), `Idempotency-Key` on creates, the list contract (`sort`, `filter[field]`, `q`, `fields`, offset paging capped at 10,000 rows), `allowedActions`, permission policies `[ApiPermission(module, action)]` over the permission matrix, 401/403 problems instead of login redirects for `/api`, the antiforgery header `X-CSRF-TOKEN` on every unsafe verb, and the OpenAPI 3.1 document at `/api/v1/openapi.json` (generated by Microsoft.AspNetCore.OpenApi, MIT, signed-in users only).
- Pilot resource `/api/v1/disciplines`: GET list, GET one, POST (201 + `Location`), PUT, PATCH (JSON Merge Patch) and DELETE (409 when other records use the discipline), on the same service as the Discipline master-data page.
- Migration `DisciplineRowVersion`: `Disciplines.RowVersion` (concurrency token).
- Tests: contract tests of the pilot resource, a gate that fails for an API action without a permission policy, and an approved OpenAPI snapshot.

### Changed
- `tools/rest-inventory` skips `PEMS.Web/Api` (the REST controllers are the target of the migration, not part of the map of what still has to move).

## 2026-10-28 - Searchable dropdowns on every form (SCRUM-57)

### Added
- `PEMS.UI` searchable select (`pems-select.js`/`.css`, on the vendored Tom Select), loaded once by the layout: every single `<select class="form-select">` with 8 or more options becomes searchable; `data-pems-select-source="<type>"` searches the permission-aware `/SearchApi` as you type for large lists; `data-pems-select` forces it, `data-pems-select="off"` opts out. Opens in place inside modals and dropdown panels, re-reads options a page replaces, keeps a "-- None --"/"All" choice only where the page has one, RTL and dark theme, fa/en texts from the layout (`Sel_*`).

### Changed
- The user Create/Edit pages no longer load Tom Select themselves (the layout does).

## 2026-10-28 - Automatic numbering of procurement documents (SCRUM-40)

### Added
- Admin > Numbering: the system administrator sets the numbering pattern of each procurement document (MR, procurement package, tender, bid, purchase order, contract): tokens `{YYYY}` `{YY}` (Jalali or Gregorian year), `{PROJECT}`, `{DISC}`, `{SEQ}`, counter digits, yearly or no reset, active, manual entry allowed. Live preview, validation, a version per change (and the generic audit log).
- New table `NumberingSchemes` (migration `NumberingSchemes`); a startup seeder adds an active Jalali yearly default for each type that has none (`MR-1405-0001`, `PP-…`, `TND-…`, `BID-…`, `PO-…`, `CT-…`).

### Changed
- Procurement package, MR, purchase order and contract numbers (also the contract from a winning bid) are assigned automatically on save; tender and bid numbers follow the pattern too. A typed number is kept only when the pattern allows manual entry; with the pattern switched off the form asks for the number as before. The atomic counter is separate per year/project/discipline as the pattern says, a number that already exists is skipped, existing numbers never change, imports keep their numbers.
- The create forms show the next number (or the pattern shape when it depends on the project) with the `DocumentNumberField` view component.

## 2026-10-27 - Procurement & supply chain section in the sidebar (SCRUM-423)

### Changed
- One sidebar section "Procurement & Supply Chain" (fa: تدارکات و زنجیره تأمین), like CMMS: Vendors, then the sub-headings Purchasing (Material Requisition, Procurement Package, Tender, Purchase Orders), Contracts (Contracts, Contract Milestones, Claims) and Warehouse (all former warehouse links). Engineering Management no longer lists the purchasing pages; the Contract Management and Warehouse sections are gone. Both sidebars changed (data-driven `NavigationMenuDefaults` and the classic `_SidebarMenu.cshtml` used in demo, UAT and production). Each link keeps its former gate plus its former section module, so no role sees more or less. Existing databases: the startup sync adds the new menu rows and deactivates the old system rows (not deleted); no migration.

## 2026-10-28 - ADR-0009, ADR-0010 and ADR-0011 accepted

### Changed
- The owner accepted the REST API standard, the metadata registry envelope and the UI definition model. One change: decimals in the API are plain JSON numbers (not strings); fields needing more than about 15 significant digits are declared as strings in OpenAPI.

## 2026-10-28 - Component manifests (SCRUM-433)

### Added
- Every PEMS.UI component now describes itself from its code: `[PemsComponent]` with category and icon, a generated manifest with the JSON Schema of its options, and `ComponentManifestCatalog` to validate stored options JSON (field error list) and convert it to parameters. This is the base for the page and form designers; no page changes. New dependency in PEMS.UI: LateApexEarlySpeed.Json.Schema 4.2.2 (BSD-3-Clause).

## 2026-10-28 - REST inventory of the controllers (SCRUM-432)

### Added
- `tools/rest-inventory/rest_inventory.py` (static scan, `--check` for staleness), `docs/audits/rest-inventory.csv` (every action: verb, kind, permission signal, target resource, wave) and `docs/audits/REST_INVENTORY_2026-10-28.md` (totals, findings, the 30 heaviest controllers classified by hand, target shape of every JSON endpoint). Result: 147 controllers, 1,062 actions, 170 JSON actions in 57 controllers, 269 actions with no permission signal beyond sign-in (a review list), 2 preference changes through GET.

## 2026-10-28 - Metadata registry and UI definition model designed (SCRUM-25, SCRUM-430)

### Added
- `docs/architecture/METADATA_REGISTRY_DESIGN.md`, ADR-0010 (one definition envelope with Draft/Validated/Published/Retired versions, rollback by republish, shipped vs customer definitions, cache stamp) and ADR-0011 (pages, layouts, component instances, data sources and actions as definitions), with a compile-checked C# sketch. Status: proposed, waiting for the owner. Design only; no code or migration.

## 2026-10-28 - REST API standard written (SCRUM-431)

### Added
- ADR-0009 and guideline chapter 08: resource-oriented JSON under `/api/v1`, verbs and status codes, ETag with If-Match, Idempotency-Key, RFC 9457 errors, one list query contract with offset paging for grids and cursor paging for exports and very large tables, OpenAPI 3.1 as the contract. Status: proposed, waiting for the owner to accept. No code yet (the walking skeleton is #435).

## 2026-10-28 - Title row on five pages that showed no heading (SCRUM-425)

### Changed
- Findings (list), Import Center, New Shift Handover, New Criticality Assessment and Verify Barcode now show the shared title row (page title, plus the module label when it differs) above their content; before, they set a title but showed no heading, so it appeared only in the browser tab. The layout still does not render the row; every other page is unchanged.

## 2026-10-28 - Persian digits in the pagination footer (SCRUM-426)

### Changed
- On Persian pages the pagination footer shows Persian digits in the "showing X to Y of Z" text, the page numbers and the rows-per-page buttons (new `IPemsLocale.Digits`, which swaps digits without reformatting). Links, the `page` and `pageSize` parameters and `aria-label` numbers stay Latin; English pages are unchanged byte for byte.

## 2026-10-28 - Page title row moved into PEMS.UI (SCRUM-425)

### Changed
- The page title row is now the `PEMS.UI` partial `_PemsPageHeader` (`PageHeaderModel`: Title, Section, texts as inputs); `_PageHeader` in `PEMS.Web` stays as an adapter that localizes the texts and honours `HidePageTitle`. Output is byte-identical (7 golden cases, en and fa). No page calls it yet: the layout does not render it by owner decision, so adding callers waits for the owner's choice of pages.

## 2026-10-27 - Unified loading, empty and error states (SCRUM-424)

### Added
- Component inputs are now named-property objects (`new ButtonOptions { Label = ... }`) instead of positional arguments, for buttons, badges, the new states and the field/column/view/form descriptors; one shared property-name table is in guideline chapter 02. Rendered output is unchanged (goldens identical).
- `PemsEmptyState`, `PemsErrorState` and `PemsLoadingState` in `PEMS.UI` with a `_PemsState` partial for existing pages: one look, one accessibility contract (status, alert, busy), texts as inputs, registry keys `empty-state`, `error-state`, `loading-state`. No existing page changes yet.

## 2026-10-27 - List page component, wave 0 (SCRUM-337)

### Added
- `PEMS.UI` list-page component: `<pems-list-page>`, `-panel`, `-toolbar`, `-search`, `-tools`, `-filters`, `-kpi-toggle`, `-export`, `-reset-columns`, `-new`, `-kpis`, `-chips`, `-chip`, `-grid`, `-table`, `-footer` tag helpers with the Engineering Documents look; texts are inputs (`PemsListTexts`, `ListPageTexts.From(Localizer)`). `docs/design/LIST_PAGE_COMPONENT.md` (usage, what stays with each page, waves).
- Five generic resource keys (`Lp_Kpis`, `Lp_ApplyFilters`, `Lp_Total`, `Lp_RemoveFilter`, `Lp_ResetAll`).

### Changed
- Engineering Documents and VDR lists are built from the component (same look and behaviour; about 80 lines less each, no page script).
- The list styles and script moved into the component library: `PEMS.Web/wwwroot/css/pems-letter-index.css` -> `PEMS.UI/wwwroot/pems-list.css` (the Letter pages only changed the link), `pems-list-page.js` -> `PEMS.UI/wwwroot/pems-list.js` (now also wires the search autocomplete, column widths and reset-columns for every list page).

## 2026-10-27 - Pagination footer moved into PEMS.UI (SCRUM-418)

### Changed
- The list pagination footer is now the component `_PemsPagination` in `PEMS.UI`; its texts are inputs (`PaginationTexts`). `_Pagination` in `PEMS.Web` stays as a thin adapter, so the 54 list pages are unchanged. The HTML output is byte-identical (8 golden cases, en and fa).

## 2026-10-27 - Persian pages accept decimals and Persian digits (SCRUM-421)

### Fixed
- A decimal such as 12.5 posted by a number input, and Persian or Arabic-Indic digits typed by the user, are now accepted when the page language is Persian; one model binder (`PEMS.UI.Binding`) is registered for numeric and date types. English binding and MVC's error messages are unchanged. Known-issue tests became regression tests; ADR-0008, guideline chapter 02 and manual check M-19 updated.

## 2026-10-27 - Bugs are normal tasks; gate works on Windows (SCRUM-422)

### Changed
- Guideline chapter 00 section 3a: a reported bug gets its own Jira issue and plan row first, a regression test, a PR and QA; chapter 07 and AGENTS.md point to it.

### Fixed
- `LiteralTextGateTests` no longer fails on Windows (CRLF) checkouts (fix merged in atapems-tech/PEMS#44).

## 2026-10-27 - Every module workflow editable in Workflow Management, guarded by module contracts (SCRUM-103)

### Added
- Module contracts on the workflow engine (`IWorkflowModuleContractRegistry`, `PemsWorkflowContracts`): for each of the 13 module workflows, the actions, stages, dynamic-participant hand-overs and BusinessStatus its code relies on. The validator refuses a version that breaks them (`CONTRACT_*` errors), so Validate/Publish cannot break a module.
- Startup seeder `WorkflowBindingBackfillSeeder`: an explicit binding, pinned to today's published version, for every module workflow that had none (same version the legacy path started, so behaviour is unchanged).
- `docs/workflow/WORKFLOW_PLATFORM_MODULE_CONTRACTS.md`.

### Changed
- Admin > Workflow Management: all 13 definitions are editable (was 3 by whitelist); the reason and the designer show which parts the module contract keeps.
- The legacy module action names moved from `Program.cs` to `PemsWorkflowContracts.CreateActionRegistry()` (one list for the app, seeders and tests).

## 2026-10-27 - Component texts are inputs (SCRUM-416)

### Added
- `TranslatableText` (JSON map of language slug to text, fallback chain, completeness check), `IPemsLocale` with the default `PemsLocale` (Jalali dates and Persian digits for Persian cultures, ISO dates otherwise, number formatting, options), `PemsJson`, and a culture parameter on the request-free renderer. ADR-0008.

### Changed
- `PEMS.UI` descriptors and components take `TranslatableText` for every user-visible text and hold none; table rows carry values of any type formatted by the locale. A test fails when a literal word appears in a component. `PEMS.Web` pages are unchanged.

## 2026-10-27 - PEMS.Web consumes PEMS.UI (SCRUM-29, step 1)

### Changed
- `PEMS.Web` references `PEMS.UI` (component registry and renderer registered, `<pems-field>` tag helper available, `_content/PEMS.UI/pems-ui.css` published but not linked, so no page changes). The shared partials `_KpiCard` and `_PemsLoadingOverlay` and `KpiCardViewModel` moved into `PEMS.UI`; their output is byte-identical (golden tests in `PEMS.Tests/Ui`). ADR-0007 accepted.

## 2026-10-27 - Database upgrade from every supported release, pre-update backup (SCRUM-280)

### Added
- `deploy/db/supported-releases.json`: the database states PEMS must upgrade from (2026-10-22 self-installing build, 2026-10-25 demo), each as its exact migration set; `deploy/db/released-migrations.sha256` fixes the shipped migrations.
- `DatabaseUpgradePathSqlTests` (category `DbUpgrade`): each supported release is upgraded with representative data through the real migrator and must equal a fresh install (schema) and keep its rows; also proves the pre-update backup and its restore. Runs in the Migration Chain Gate workflow after the chain script.
- `MigrationCompatibilityRulesTests`: released migrations unchanged, manifest valid, unique ids with Designer files.
- Automatic pre-update backup: `Database__BackupBeforeUpdate` (true in production/uat) and `Database__BackupDirectory` in every `env/*.env`; an update first writes a COPY_ONLY `<db>_preupdate_<utc>.bak` and is not started when that fails. The file is recorded in the run history (migration `DatabaseUpdateRunBackupFile`) and shown on Admin > Database Update.

### Changed
- Admin > Database Update: with the automatic backup on, the manual "backup taken" box is replaced by a notice; the run table shows the backup file.
- `CODE_FIRST_DATABASE.md`: supported releases, compatibility rules (immutable released migrations, expand/contract) and the rollback (restore) procedure; guideline chapter 01 section 3 updated.

## 2026-10-27 - Component library spike (SCRUM-23)

### Added
- `PEMS.UI.Abstractions` (descriptor contract), `PEMS.UI` (Razor class library: button, badge, skeleton, field, table, form, descriptor host, component registry, request-free renderer, `<pems-field>` Tag Helper facade, View Component for comparison) and `PEMS.UI.Tests` with an extension-pack fixture. Standalone: `PEMS.Web` does not reference them yet, so no page changes.
- ADR-0007 (proposed): static Razor components with a Tag Helper facade, with the measured comparison.

## 2026-10-27 - Password history (SCRUM-412)

### Added
- A new password must differ from the current one and from the last N (`Authentication__Password__HistoryCount`, default 5, 0 = off) on every path that sets a password: forced first change, voluntary change, administrator reset, second-administrator reset, recovery code and break-glass. Replaced hashes are kept in the new table `PasswordHistory` (migration `PasswordHistory`, hashes only). Message in fa and en.
- README manual check M-19; `PasswordHistoryTests`.

## 2026-10-27 - Offline PDF viewers and an external-URL check (SCRUM-20)

### Changed
- The PDF viewers of Engineering Documents and VDR load pdf.js 4.0.379 from `wwwroot/lib/pdfjs` through `wwwroot/js/pdfjs-loader.js` instead of cdnjs.cloudflare.com (the product is offline).

### Added
- `OfflineAssetsTests`: no view, component, script or stylesheet may reference an external host (XML namespaces and one placeholder text are allow-listed); `tools/UiAudit/pattern-audit.py` now exits with an error on a CDN reference.
- README manual check M-17.

## 2026-10-27 - Migration chain gate (SCRUM-413)

### Added
- Workflow `migration-chain.yml` and script `scripts/ci/test-migration-chain.sh`: the migration chain is applied to a real SQL Server (empty install, upgrade from `origin/main`, model agrees) and a failure names the migration.
- `AccountSafetyOfMigrationsAndPipelinesTests`: no migration, workflow or deploy script touches accounts or passwords.
- Guideline chapter 01 rules (a model change ships its migration; the gate before staging/demo), `CODE_FIRST_DATABASE.md` section, `DEPLOYMENT_README.md` note, manual check M-15.

## 2026-10-27 - Deploys and updates never reset the administrator password (SCRUM-410)

### Added
- `AdminPasswordSurvivesUpdateTests`: the start-up seeder changes nothing when users exist and the development reset needs Development plus its variable.
- Rule in guideline chapter 01 (security), `DEPLOYMENT_README.md` section 9, a note in `LINUX_VM_DEPLOYMENT.md` and manual check M-14.

## 2026-10-27 - VDR list with the Engineering Documents look (SCRUM-409)

### Added
- VDR list: quick search (document number, description, vendor) and an Excel export of the filtered list (`VDR/Export`, same columns as the table, capped at 20,000 rows).

### Changed
- VDR list: same frame as Engineering Documents - full-page table, one icon toolbar, project/vendor/status filters in a dropdown with a count badge and chips, KPI chips and the vendor delay/risk view hidden until the KPI button is pressed (remembered per browser).

## 2026-10-26 - Architecture decision log (SCRUM-14)

### Added
- `plan/adr`: ADR template, index and six accepted ADRs (hybrid storage, Razor + PEMS.UI library, code-first database, env/secrets files, licensing threat model and VM policy, demo/staging branch policy), linked from the docs that explain them.

## 2026-10-26 - Engineering Documents list with the correspondence look (SCRUM-408)

### Changed
- Engineering Documents list: same frame as the correspondence list - the table fills the window (sticky header, scrolls inside, pager at the bottom), one icon toolbar (title with count, search over the title, filters, KPIs, Excel, reset columns, New), filters in a dropdown with a count badge and chips instead of the side panel, KPI chips hidden by default and shown on demand (remembered per browser).
- `pems-letter-index.css` gained a generic full-page frame `.lp-page` (the cartable frame without the folder column) and `wwwroot/js/pems-list-page.js` (search open/close, KPI toggle) for list pages that follow this look.

## 2026-10-26 - Searchable multi-select for user roles (SCRUM-407)

### Added
- Tom Select 2.6.2 (Apache-2.0) vendored offline in `PEMS.Web/wwwroot/lib/tom-select` (complete build, Bootstrap 5 theme, source maps, licence).
- `wwwroot/js/pems-multiselect.js` + `wwwroot/css/pems-multiselect.css`: any `<select multiple data-pems-multiselect>` becomes a searchable multi-select with removable chips and option groups, in the PEMS themes and in RTL/LTR; the list opens on <body> so cards cannot clip it.

### Changed
- Admin > Users create/edit: the role checkboxes are one grouped multi-select (responsible, expert, custom roles) with search. The posted field (`SelectedRoles`) is unchanged and works without JavaScript. The old `_RoleCheckboxes` partial moved to `legacy-trash/views`.

## 2026-10-26 - Administrator recovery: one-time recovery codes and server break-glass (SCRUM-355, SCRUM-356)

### Added
- One-time recovery codes for administrators (migration `AdminRecoveryCodes`): 10 codes per set, 80 bits each, stored only as PBKDF2 hash + salt, append-only rows (use/revoke recorded once). User menu > Recovery codes shows how many are left and generates a new set (current password required; unused old codes are revoked); the codes are shown once (no-store) with copy, print and download.
- `/AccountRecovery` (link on the sign-in page): user name + recovery code + new password. The code is consumed once, the password is set, MFA is reset for re-enrolment, all sessions are revoked, the event is audited and all administrators are notified. Wrong codes count toward the Identity lockout; a locked account is refused even with a valid code.
- Rate limit for the sign-in-free recovery pages: 5 POSTs per client IP per 15 minutes (`Security:Recovery:RateLimit:*`), answer 429.
- Server break-glass (`/break-glass`): placing `pems-recovery.request` in `Security:BreakGlass:RequestFolder` opens the page for 15 minutes, reachable only from localhost or `Security:BreakGlass:ManagementNetworks` (every X-Forwarded-For/Forwarded hop must be allowed too); anything else is 404. One administrator is reset (temporary password shown once, forced change, MFA reset); the file is deleted after use or on expiry.
- Optional vendor-signed recovery token (ECDSA P-256, at most 24 hours, bound to a machine fingerprint, single use), off by default (`Security:BreakGlass:VendorRecovery:Enabled=false`).

### Changed
- The MFA reset and unlock step of the second-admin reset moved into a shared helper used by all three recovery paths.

### Notes
- The first-run wizard (SCRUM-188) does not exist yet; it will call the same recovery-code service. Until a licence engine exists, the vendor-token machine fingerprint is a setting.

## 2026-10-27 - Branch hygiene and local gates (SCRUM-394)

### Changed
- Guideline: weekly branch audit and rules for In Review/Done branches that are not on `main` (chapter 00 section 4a, chapter 05), no direct Done, restart cloud sessions from `main`, local gates and the verified cloud-session toolchain (SDK, `dotnet-ef --tool-path`, drift gate) in chapter 05; chapter 07 now expects cloud authors to run everything except the SQL Server tests.

## 2026-10-26 - QA check in the UI, merge before In Review (SCRUM-394)

### Changed
- Workflow (owner decision): the PR is merged into `main` right before the issue moves to In Review (label `qa-pending`); In Review means merged and waiting for the QA check; Done means the QA check in the UI passed.
- Entering or re-entering In Review requires a QA checklist comment (how to test by README references) and a Tests paragraph, re-checked and updated after every failed QA (chapter 07 section 1a).
- A failed QA check sends the issue back to To Do (label `qa-failed`, defects in a comment, assignee kept).
- Tests and review are one step for now: the local test run is line 1 of every QA checklist, an issue may move to In Review with tests listed as not run, Done needs the tests green and the QA check passed.
- Manual checks and local tests are documented in the existing READMEs (root `README.md` "Local tests" and "Manual checks in the UI", `env/README.md` "Verifying settings", `docs/deployment/DEPLOYMENT_README.md` section 8); QA checklists refer to them and stay on the Jira issue after Done.
- New guideline chapter `docs/guidelines/07-qa-check-in-the-ui.md` (who, where, "fully in the UI", checklist template, defects, tasks without a screen); chapters 00, 01, 06, README, `AGENTS.md`, `PLAN_TRACKER_WORKFLOW.md` and the PR template updated.

## 2026-10-26 - Configuration constants second pass (SCRUM-335)

### Changed
- New settings in every `env/*.env`: `Hosting__HstsMaxAgeDays` (30), `Authentication__Cookie__SlidingExpiration` (true), `Database__MigrationCommandTimeoutMinutes` (10); values equal the previous behaviour.
- Production password policy: minimum length 12 in `env/production-kangan.env` (other environments stay at 8); the first administrator password must meet it.
- `docs/design/CONFIGURATION_CONSTANTS.md` classifies the remaining literals (setting, policy constant, domain rule, tuning with trigger).

## 2026-10-26 - Secrets audit: no built-in credentials (SCRUM-17)

### Security
- Removed every built-in password found in the audit: users created from an employee now get a random one-time password (`PEMS.Shared/Security/TemporaryPasswordGenerator.cs`); no default administrator password in the guides; the load-test password comes from `LoadTest__Password` in `env/local.secrets.env` or `PEMS_LOADTEST_PASSWORD`; the example administrator password is a placeholder.
- `docker-compose.yml` publishes SQL Server, Ollama and the app on `127.0.0.1` only (a test keeps it so).
- Audit report `docs/audits/SECRETS_AUDIT_2026-10.md` (HEAD plus all 202 commits of all refs), rotation runbook `docs/deployment/CREDENTIAL_ROTATION_RUNBOOK.md` and the read-only `scripts/security/Report-DefaultCredentialExposure.sql`. Environments created before 2026-10-23 still need rotation (plan row #317); the old values remain in git history (held, #374).

### Changed
- Workflow: the SCRUM project has an On Hold status; the Jira report is kept current during the work (Instructions rule 27); existing tasks are studied before a new one is added (rule 28).

## 2026-10-25 - Administrator recovery: audit trail, last-admin guard, second-admin reset (SCRUM-357, SCRUM-354)

### Added
- `SecurityEvents` table (migration `SecurityEventsRecoveryAudit`): append-only record of every administrator recovery attempt (actor, target, method, IP, UTC time, result, fixed failure-reason code); only the SIEM marker `ForwardedToSiemAt` may change. Read-only list at Admin > Security Events (fa/en).
- `IRecoveryEventService`: one service for all recovery paths. A successful recovery revokes all sessions and remember-me cookies of the target (security stamp), writes the audit record, notifies every active SystemAdmin and logs under `PEMS.Security`; a failure only audits.
- Last-admin guard: the last active SystemAdmin cannot be deactivated or removed from the role (checked on the server in the user edit and activate/deactivate actions).
- Second-admin reset (Admin > Users, key button on other administrators): random temporary password shown once and valid for 24 hours, forced password change, lockout cleared, passkeys and authenticator key removed, `MfaEnrollmentRequired` set (migration `AdminRecoveryUserFlags`). Resetting your own account is refused. An expired temporary password is refused at sign-in with the generic message.

### Changed
- A password change of an administrator in the user edit form is audited (method `AdminConsole`) and its Identity result is no longer ignored.

### Notes
- `MfaEnrollmentRequired` is only a flag until MFA at sign-in exists (SCRUM-188 / SCRUM-206).
## 2026-10-25 - Staging environment live

### Added
- Staging deploys from the `staging` branch: run 40208748572 is green, the database installed (HTTP 200, up to date) and only the changed files (33.8 MB) were uploaded. Root causes found on the way: stale migration-chain test, FTP protocol default, SQL login with a wrong user name.

## 2026-10-25 - Faster deploys: no repeated tests, health check shows the real error

### Changed
- The deploy pipeline records `gate-pass/<source tree hash>` after build, drift gate and tests pass and skips them when the same tree is deployed again (for example demo after staging); NuGet packages are cached; `force_tests` runs the gate anyway.
- The post-deploy health check prints the readable error page and, after 20 consecutive 5xx answers, the newest `logs/stdout*` and `logs/pems-*.log` lines read over FTP, then fails.

## 2026-10-25 - EF migrations in their own assembly (SCRUM-371)

### Changed
- New project `PEMS.Migrations` holds the 119 migrations, the model snapshot and the design-time factory; `PEMS.Persistence.dll` shrinks from 29 MB to 6 MB and `PEMS.Migrations.dll` (23 MB) stays byte-identical when only data-layer code changes, so deploys no longer re-upload the migrations.
- `PEMSDbContext` defaults `MigrationsAssembly` to `PEMS.Migrations`; Web and Tests reference the project. Add a migration with `dotnet ef migrations add <Name> --project PEMS.Migrations --startup-project PEMS.Web`; the drift gate, `deploy.ps1`, the Dockerfile and the docs use the new project.
- Tests: the update-run test no longer assumes the last two migrations are the code-first ones; a new database-free test checks that a plain `UseSqlServer` finds the migrations.

## 2026-10-25 - Smaller deployment package

### Changed
- `Directory.Build.props`: the git commit hash is no longer written into assembly versions, so unchanged PEMS assemblies stay byte-identical between commits and the FTP difference upload skips them.
- Environment packages (`-p:PemsEnv=<name>`) drop debug symbols, satellite resources of languages other than en/fa and the x86 native libraries: 285 MB -> 245 MB. `wwwroot/uploads` is excluded from publishes.
- `wwwroot/uploads` (17 runtime files incl. signatures and documents) is no longer tracked: added to `.gitignore`, files stay on disk.
- FTP steps treat an empty `<P>_FTP_PROTOCOL` as `ftps` everywhere; the pipeline checks FTP login, folder and write access before the long build; the migration-chain test no longer requires `FullTextSearch` to be the last migration.

## 2026-10-25 - Pipelines only on demo and staging, staging environment, deployment README

### Changed
- No workflow runs on pushes or pull requests to `main` or working branches: `build.yml` is manual (`workflow_dispatch`).
- The demo pipeline is now a reusable workflow `deploy-site.yml` (target and secrets prefix as inputs); `deploy-demo.yml` (push to `demo`) and the new `deploy-staging.yml` (push to `staging`) call it.

### Added
- `env/staging.env` and `env/staging.secrets.env.example` (same keys as every environment; the environment-files test includes `staging`); secrets `STAGING_*`.
- `docs/deployment/DEPLOYMENT_README.md`: subdomains, databases, FTP, secrets, Actions, manual deploy and manual reset, rollback, new-environment checklist.
- Plan rows #351 (this work), #352 (versioned, hashed, importable data package in the admin UI) and #353 (reset on deploy with compatibility precheck); the two data features are not built yet.
- Branch `staging` (main + demo + dev); branch `dev` retired after merging into `main`.

## 2026-10-24 - Demo pipeline works end to end

### Fixed
- Model-drift gate failed in CI (design-time factory needs a connection string): dummy value for the model-only check.
- FTP upload failed with `550 ... being used by another process` (IIS file locks): `app_offline.htm` is uploaded first and removed after a successful upload.
- FTP `Timeout (control socket)`: 180 s timeout and one automatic retry.
- Health check could not see the app state behind a missing TLS certificate: probe uses `--insecure`; the certificate is reported separately.
- `demo` pushes that only change docs/plan no longer redeploy.

### Added
- Startup output of the demo app is logged to `logs/stdout*`; `docs/deployment/DEMO_DEPLOYMENT.md` records the runs, causes and fixes.
- Result: run 5 on `demo` is green and the runner's check reports `HTTP 200 UpToDate` (demo database installed). Open: TLS certificate (#340).

## 2026-10-24 - Tracker-free plan workbook, Sprint 1, clearer task text

### Changed
- The plan workbook no longer mentions or stores anything tracker-specific (the `Jira Key` column and all Jira wording are gone);
  tracker-specific export lives only in `tools/plan-sync`. `docs/process/PLAN_JIRA_WORKFLOW.md` is now `PLAN_TRACKER_WORKFLOW.md`.
- Backlog columns `Sprint` and `Owner`; new `Sprint 1` sheet (goal, dates, capacity, committed and stretch items).
- Sprint 1 tasks rewritten with an unambiguous *What to do* and *Done when*; new rows #338 (metadata registry design) and #339 (licensing technical design).
- Export: summaries `[#<Plan ID>] <task>`, structured descriptions (why, what to do, done when, dependencies with titles), Sprint and Assignee
  columns (assignees from the git-ignored `plan/members.json`), epics per milestone.

## 2026-10-23 - Component library plan, UI audit, plan/Jira workflow

### Added
- `tools/UiAudit/pattern-audit.py`: static audit of every view (pattern, target components, migration wave, hand-written markup counts);
  results in `docs/design/UI_PATTERN_AUDIT.md` and `docs/design/ui-pattern-audit.csv`.
- `docs/design/COMPONENT_LIBRARY_PLAN.md`: research, decisions, taxonomy, Definition of Done and delivery plan for the PEMS.UI library.
- `docs/process/PLAN_TRACKER_WORKFLOW.md` and `tools/plan-sync/plan_sync.py` (export to Jira CSV, `plan/backlog.csv` mirror, offline check);
  `.github/pull_request_template.md`.
- Plan workbook: backlog #319-#337 (component program, migration waves, Jira workflow), a `Jira Key` column, instructions 25-26.

## 2026-10-23 - Environment settings and secrets files

### Added
- `env/<name>.env` (all non-secret settings, committed) and `env/<name>.secrets.env` (secrets, git-ignored) for
  `local`, `docker`, `demo`, `uat` and `production-kangan`, plus `*.secrets.env.example` templates and `env/README.md`.
- `PEMS_ENV` selects the environment; precedence is env file < secrets file < real environment variables < command line.
  Loader: `PEMS.Shared.Configuration.EnvFiles` and `AddPemsEnvFiles` (fails fast on a missing file or required setting).
- Demo pipeline writes `env/demo.secrets.env` from GitHub secrets (`DEMO_SQL_CONNECTION_STRING`, `DEMO_ADMIN_PASSWORD`)
  and sets `PEMS_ENV=demo` in `web.config`; `dotnet publish -p:PemsEnv=<name>` ships the matching non-secret file.
- Tests: file format, precedence, identical key sets in every environment, no secrets in the committed files.
- Backlog #314: "What's new" panel on the login page (planned).

### Changed
- `appsettings.json` is empty; `appsettings.Development.json` and `appsettings.UAT.json` are removed (moved to env files).
- Hard-coded settings moved out of the code: log level/path/retention, password policy, auth cookie name/lifetime,
  security-stamp interval, WebAuthn domain/name/origins/drift, Ollama URL/models/timeout, default and supported
  cultures, Work Request segregation-of-duties flag, and the first administrator (user name, email, password).
- No first administrator is created unless `Seed:Admin:*` is configured (the built-in default account is gone).
- The design-time EF factory reads the env files and no longer has a hard-coded connection string.
- `docker-compose.yml` reads `env/docker.env` and `env/docker.secrets.env`; the default SQL Server password is gone.
- Linux release package (`deploy/Build-Package.ps1`) ships `env/*.env`; the VM must set `PEMS_ENV`.

## 2026-10-22 / 2026-10-23 - Fully code-first database

### Added
- `IDatabaseUpdateService`: tells a first run (empty database) from an update (pending migrations), reports an
  unmanaged schema (tables without migration history, never touched) and a database newer than the application,
  applies the install/update and records every run in the new `DatabaseUpdateRuns` table.
- Admin > System Monitoring > **Database Update** page (SystemAdmin, backup confirmation) and anonymous
  `GET /health/database` (200 only when every migration is applied).
- Migration `FullTextSearch` (full-text catalog and indexes, non-transactional, idempotent).
- Model-drift gate in `build.yml`; Persian and English UI strings for the new page.
- Plan workbook in the repository: `plan/PEMS_Backlog_Roadmap.xlsx`.

### Changed
- Startup now creates the database if missing and installs/updates it before the seeders run
  (`Database:CreateIfMissing`, `Database:MigrateOnStartup`; set `Database__MigrateOnStartup=false` to keep the
  reviewed-script flow).
- Demo pipeline (`deploy-demo.yml`): drift gate, runtime configuration, FTP upload, then waits for
  `/health/database` to report up to date.

### Removed
- Hand-run schema SQL moved to `legacy-trash/manual-sql/` (kept, not deleted): `InitialCreate.sql`, the full-text
  script, the procurement and TaskManager migration scripts.

## 2026-10-20 / 2026-10-21 - Correspondence, accessibility, themes, KPI
- Formal internal letter compose, approval chain and compliance; letter list filters, bulk actions, export,
  dashboard, response-due tracking, notifications, templates and reminders (schema migrations included).
- Accessibility: skip link, AA-safe status text colours, sidebar menu search, friendly status pages.
- Theme audit (Turquoise, Light, Dark) for contrast and cascade.
- Executive KPI dashboard, permission UI auto-save, Part Catalogue rules and settings, org-chart vacancy views.
- Fix: null-key crash for class-level RCM strategies in the criticality matrix.

## 2026-10-15 / 2026-10-19 - Navigation, task manager, procurement gates, merges
- Data-driven sidebar with per-item permissions, live badges and admin management (enabled in Development).
- Enterprise Task Manager on `TaskItem` (spaces, backlog, board, sprints) and a task IDOR fix.
- Procurement: read-view gates (P0-09) and segregation of duties (P0-10) per owner decisions D-11..D-13.
- Fix: user creation is atomic when role assignment fails; employee/discipline/role-management work merged;
  personal source merged into the company repository.

## 2026-10-08 / 2026-10-14 - Organization, procurement, CMMS audit fixes, deployment kit
- Enterprise organization hierarchy, actor resolution, org chart and test isolation.
- Employee account and authorization panel, role synchronization, discipline master-data UI and gating,
  employee imports rejected without a valid discipline.
- Procurement/inventory: Phase 1 hardening, Phase 2 net demand (P0-P5), part-catalogue duplicate detection,
  contract-creation hardening (P0.4/P0.5); CMMS audit fixes and Work Order section policy; RCM strategy work.
- My Work inbox and a UI repair program.
- Docker Compose deployment kit for the Linux test VM.
- Graphify AST cache no longer versioned.

## 2026-09-28 / 2026-10-07 - RBAC-ABAC, warehouse, maintenance planning
- Part Catalogue Request module, Warehouse area, Role Catalog, notification lifecycle.
- Navigation Visibility architecture with a hierarchical admin UI; RBAC-ABAC phases 3-5 and Work Order governance fixes.
- Work Order scheduling and Maintenance Calendar; dynamic maintenance organization, Work Order discipline scoping.
- Package Procurement contract finalization and IRN receiving.
- Fix: Admin-area ambient route values leaking into application links; sidebar hover-intent delay.

## 2026-09-19 / 2026-09-27 - Workflow platform, Help, UI redesign
- Central Workflow Platform: hardening (phase 1), Work Request migration (phase 2), Work Order lifecycle (phase 3B),
  Workflow Administration and Visual Designer (phase 4, closure audit accepted with documented limitations).
- Bilingual Help system with a knowledge system and standards references; Reliability Analytics audit.
- VDR/Vendor redesign, single Import Center, filtered Engineering Documents export; global compact page header and
  Digital Equipment Passport Work Request history.
- Fixes: MRS import 500-row ceiling and description truncation; VDR duplicate-vendor-key crash on commit.

## 2026-09-13 / 2026-09-18 - Operations, barcode, EDMS lifecycle, UAT readiness
- Operations and Production core with CMMS boundary correction.
- Enterprise Barcode/QR core with Warehouse/Inventory integration.
- Resource Header pilot, Equipment/Functional Location assignment, bulk strategy scope, history import.
- Controlled letter revision lifecycle and Gmail-inspired workspace.
- UAT hosting audit, hardening and an Azure Container Apps runbook.
- Portal shell consistency, search security, authorization wiring.

## 2026-09-08 / 2026-09-12 - CMMS intelligence, reliability, EDMS integrity, file storage
- Maintenance master data and standards taxonomy; Equipment Classification, ISO 14224 failure taxonomy and PM
  template intelligence; hierarchy-aware maintenance intelligence with human-reviewed classification.
- RCM/FMEA/FMECA decision intelligence, Data Quality coverage gate, Reliability Analytics, Failure Pareto, Bad Actors.
- CMMS execution lifecycle closure, operational readiness, engineering criticality assessment, operations dashboard,
  RAM/predictive intelligence, Functional Location master data import.
- EDMS: revision-file binding, revision-scoped client review, transmittal revision and acknowledgement integrity,
  self-approval segregation-of-duties enforcement.
- Enterprise File Storage Management; Quick Setup onboarding.
- RBAC hardening: Team/Crew/Discipline/Master Data authorization, navigation restructure, AI pipeline endpoints.

## 2026-09-05 / 2026-09-07 - Initial import and hardening
- Initial import of the PEMS engineering and CMMS platform.
- Phase 6B hardening waves: authorization remediation, Material Request state machine, WorkOrderTask ownership,
  database-level uniqueness, server-side pagination for the highest-volume grids, final repository audit.
- Engineering Documents: consolidated search and compact density.
