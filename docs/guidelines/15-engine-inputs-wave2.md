# 15. Engine inputs added in redesign wave 2 (SCRUM-1250)

Read this before you ask for a new engine part: the input you need may already exist. It is the specification the wave 2 engine parts (P1-P24) were built from, kept as written, with the "as built" sections at the end holding where the code differs. Where they disagree, the "as built" section and the spec tests (`PEMS.Tests/Definitions/*Wave2Tests.cs`, `RecordResolveTests.cs`, `RecordPairsProviderTests.cs`, `FormLoadTests.cs`) are right. P18 (vote participants from the record) is built in the last part (G1, section "Wave 2b as built" at the end).

Inputs added later by the module builders of the same wave (not in the text below):
- form `load.source`: the first row of a grid data source fills an edit form (FormDefinition, FormHostController).
- provider `record-pairs`; field input `mustExist` on an entity lookup; grid inputs `asStored`, `as`, `texts` on computed columns.
- `resolve` on record.create / record.update: a typed text becomes the id of the entity row it names (RecordResolve.cs).
- `note` on record.toggle and record.delete: one more audit row with a text.
- action default `$field:a|b`: the first non-empty of the new row's own fields.
- a gate that names only a permission also gates a create.
- `missing: { fa, en }` on the record.read step.
- a side row without `where` (at most one row per record); `{field}` slots in rule and unique refusal texts; default sort by a field of a looked-up record.

---

## Wave 2 engine parts (Help, Tasks, Vdr) - one specification (SCRUM-1250, hamid, 2026-12-18)

Base: worktree C:/titan-wt/wt-w2, branch feature/SCRUM-1250-wave2-hamid (main 7cb2b8fb + dead-code deletions).
Sources: help-inventory.md, tasks-inventory.md, vdr-inventory.md (this folder) and the engine code read once.
No product code was written for this file. The engine builder builds batch A, then batch B, each ONCE; the three module builders then only use the parts.

Conventions for every part
- Every input is optional; without it the engine does exactly what it does today.
- No module key, table name or screen name in engine code, and no slug condition (owner 2026-12-20: nothing module- or model-specific in engines or components). A one-off is an optional input that only that definition sets.
- Every refusal text is fa and en; ported texts are copied word for word from the cited C#.
- Each part has a spec test class next to the existing tests of the file it extends (pure where possible; no *Sql* / *LiveDb* test is run).
- Pitfalls to hold: 4 (add a small method, do not rewrite a shared body), 5 (register through `EngineRegistrations.*.cs`), 6 (catch only 207/208), 7 (gate = the run's check), 11 (order of checks), 18 (registries in the same commit), 22 (an input ships only with the definition that uses it: the engine commits and the module commits go in one train).
- Names: a model's JSON is sectioned (`storage.adopt`, `fields`, `rules`, `access`, `actions`, `sources` ...), chapter 14.

What already exists and is USED, not rebuilt (checked in code)
- Writable adoption with value maps and null system stamps: `ModelAdoption.cs` (G-WA). Audit rows of engine writes: `RecordAudit.cs`.
- `rowAccess` with `exists` over a model or an entity, `$user`, `$userId`, `$userEmployee`, `$userDepartment`, `$userDisciplines`, `permission`, `everyone`, `notIn`: `RecordRowAccess.cs`.
- Rank with scope, `gate.exists` and `scopeTargets`; handlers `rank.up`, `rank.down`, `rank.reorder`, `rank.set-scope`: `RecordRanks.cs` (written from TaskManagerService.MoveRankAsync / ReorderAsync / SetSprintAsync).
- Numbering `{field:lookup.field}` and `{field:x.id}` + `{seq:N}`: `RecordNumbering` in `RecordTypes.cs`.
- `action.steps` (one transaction, `step:{as}.id`): `StepActions.cs`. `record.create/update/delete/toggle/createFrom/save` with `map`, `required`, `defaults`, `unique`, `deny` (roots row, values, user with roles): `RecordActions.cs`.
- Save rules with `settings`, `counts`, `lookups`: `RecordRules.cs`. Stored rollups: `RecordRollups.cs`. Stored computed fields: `compute`.
- Flow: statuses, transitions, `roles`, `condition`, `guards`, `check`, `lifecycle`, `forbidInitiator`, vote (`participants` roles | field | function, `strategy`, `perRole`, `eachVote`), effects `set-field`, `create-record`, `update-records`, `clone-record`, `notify` (roles): `SlugWorkflowShape.cs`, `ModelWorkflowRuntime.cs`, `ModelFlowActors.cs`. History and offered steps of a record: provider `model-workflow`.
- Record files (`storage.attachments`, `record-attachments`, `record.attach`): `ModelAttachments.cs`.
- Entity grid vocabulary that the record grid takes over in P5/P6: `counts`, `labels` (template `{A} {B}`), `computed`, `limit`, `param:`, `$or` (`EntityDefinitions.cs`, `EntityFilters.cs`).
- Rich-text cleaning of a posted RichText form field: `FormValueSanitizer.cs` (form pipeline).

---------------------------------------------------------------------------------------------------

## Batch A - storage and read (11 parts)

### P1. Adoption of a two-table entity (table per type)  [size L]  used by: Vdr
Extends: `PEMS.Web/Definitions/ModelAdoption.cs` (`ModelAdoption`, `AdoptedTable`, `ModelAdoptions.Validate/Register/WriteColumns/Stamp`), `ModelSchema.cs` (`ModelSchemaPlanner`, line 360 and 586: an adopted model plans no DDL), `RecordAudit.cs` (`UpdateAsync`, `DeleteAsync`), `RecordWrites.cs` (`InsertAsync`, line 350).
Why: `Register` resolves each property with `efType.FindProperty(p).GetColumnName(StoreObjectIdentifier.Table(tableName))`; an inherited property (VDRItem : Document, both `ToTable`, `DocumentCoreConfigurations.cs:16,153`) has no column in the child table, so `is-active` and `created-at` cannot be mapped. `RecordSql.Quoted` is one name in about 70 statements.

JSON (model):
```json
"storage": { "adopt": { "entity": "VDRItem", "base": "Document", "write": true,
  "columns": { "document-no": "DocumentNo", "title": "Title", "vendor": "VendorId", "workflow-status": { "column": "WorkflowStatus", "values": { "under-review": "UnderReview" } } },
  "system": { "is-active": "IsActive", "created-at": "CreatedDate", "created-by": null, "updated-at": "ModifiedDate", "updated-by": null } } }
```
- `base` (text, default none): the catalog/EF entity that is the mapped base type of `entity`. Without it nothing changes.

Design (real, decided once):
1. READ = one SQL view. `Register` resolves each property against the table that holds it (`property.DeclaringEntityType`, `StoreObjectIdentifier.Table(childTable)` then `Table(baseTable)`) and records in `AdoptedTable`: `Table` = the view `[<module>].[<slug>]` (the name `ModelSql.Table(module, model)` gives), new `Parts` = `{ Child: [dbo].[VDRItems], Base: [dbo].[Documents], Key: child key column, BaseKey: base key column }` and new `Owner`: bracketed column -> `Child|Base`. `ModelSchemaPlanner` plans for such a model one statement `CREATE OR ALTER VIEW [m].[x] AS SELECT c.<mapped child columns>, b.<mapped base columns> FROM child c INNER JOIN base b ON b.key = c.key` (only the mapped columns and the key; column names unchanged, so `Columns` stays `[Name]`). The view is re-planned when the column map changes (compare `sys.sql_modules.definition` hash or always `CREATE OR ALTER`). Every read keeps `FROM {Quoted}` untouched (aliases `c`, `g_t`, `v`, hints `WITH (UPDLOCK, HOLDLOCK)` work on a view).
2. WRITE = the real tables, never through the view. 
   - `RecordAudit.UpdateAsync(db, type, set, where, ...)`: for a type with `Parts`, split `set` at top-level commas (new pure helper `RecordSql.SplitSet`, aware of parentheses and N'..' literals; each item is `<column> = <expr>`), group the items by `Owner` of the column, then inside `TogetherAsync`: first `SELECT id FROM view WITH (UPDLOCK) WHERE {where}` (the ids met), then one `UPDATE <real table> SET <group> OUTPUT ... WHERE key IN (ids)` per group; the audit `Summary` of the two outputs is merged into ONE audit row per id (entity name = `adopt.Entity`, as EF wrote one row for the VDRItem). Returns the count of ids met. The stamp (`ModelAdoptions.Stamp`) lands in the group of its column (ModifiedDate is on Documents).
   - `RecordAudit.RunAsync` callers with their own SQL (`RecordRollups.RefreshSql`) and the direct UPDATEs (`EntityFlowCutover.cs:536,554`, `ModelFlowCutover.cs:313`, `RecordWorkflow.cs:161`) take the table from a new `RecordSql.WriteTable(type, column)` (the owner's real table; `Quoted` for every other type).
   - `RecordWrites.InsertAsync`: with `Parts`, split `columns/values` by owner; `INSERT base (...) OUTPUT INSERTED.key`, then `INSERT child (key, ...) VALUES (@id, ...)`; `is-active` = 1 and `created-at` go to their owner; a numbered field's `NextSql` reads the view; one audit row. Both in the audit transaction.
   - `RecordAudit.DeleteAsync`: child row first, then base row.
3. `Validate`: `base` is the EF base type of `entity` and is in the catalog; `write: true` still refused when the catalog writes `entity` (one writer per table); every mapped property exists on the CLR type (already so, reflection sees inherited ones).

Rules and edge cases (from the C# it replaces)
- A new VDR item sets the base columns the service sets (`VDRService.CreateManualAsync`, `Functions/Vdr/VDRService.cs:205-240`): DocumentNo, Title (= description, else the number), DocumentType, Status, PlannedDate, `DocumentKind = Vendor`. These are model fields with defaults/compute; the engine adds no fixed value itself.
- A base column that is NOT NULL without a default and is not mapped makes the insert fail: `Register` reports it at start (`model x: adopt: base column 'C' is required and not mapped`).
- Stamps are local time (`ModelAdoptions.Now`), as the service's `DateTime.Now`.
- In-memory test worlds skip the view (pitfall 16): list it as a skipped start-up step.

Spec tests: `Register` of a TPT entity gives the view name, both real tables and the owner of each column; `SplitSet` (commas inside CASE/CAST/literals); the planned view SQL; update split (child-only, base-only, mixed, with stamp) produces the expected statements and ONE audit summary; insert order and key hand-over; delete order; `base` naming a non-base type is refused; a model without `base` produces byte-identical SQL to today.
Used by: Vdr every operation on vdr.item (Create, UpdateDetails, Deactivate, Head, list, dashboard, flow status writes).

### P2. Adoption of a table without `is-active` (and without `created-at`)  [size S]  used by: Help, Vdr, Tasks
Extends: `ModelAdoption.cs` (`ModelAdoptions.Required`, `Validate` line 266-276, `Register`, `HasSystem`), `RecordWrites.InsertAsync` (line 369: adds is-active = 1), `RecordActions.cs` (toggle line 457, deactivate line 416), `ModelDefaults` (derived toggle/delete).

JSON: `"system": { "is-active": null, "created-at": "CreatedDate", ... }` or `"created-at": null`. Today both must be properties; default stays "must be named" (a name left out is still refused, the definition says what the table lacks).
Design: a system slug mapped to `null` gets a constant read column in `AdoptedTable.Columns`: `is-active` -> `CAST(1 AS bit)`, `created-at` -> `CAST(NULL AS datetime2)`; `HasSystem` answers false for it. `InsertAsync` adds `is-active`/`created-at` only when `HasSystem`. `record.toggle` of `isActive` and `record.delete` with `deactivate: true` are refused at definition check for such a model (`not-applicable`), the derived toggle is not offered (`ModelDerivedOff` rule), a hard `record.delete` is allowed. Sorting by a null `created-at` falls back to `id`.
Edge cases: `Stamp` already skips missing columns; audit `Columns` already uses `HasSystem`.
Spec tests: validate accepts null for both, still refuses a missing name; read SQL of a list has no unknown column; insert without the columns; toggle/deactivate refused with fa/en text; a model that maps both is unchanged.
Used by: Help `HelpVisual`, `HelpStandardReference`; Vdr `VDRSubmission` (CreatedDate only), `DocumentIdcReferral`; Tasks `WorkItemWatcher`, `WorkItemLink`, `WorkItemComment` (its `IsDeleted` is an ordinary bool field), `WorkItemStatusTransition`.

### P3. Child-row fields: a field stored in a side table  [size M]  used by: Help
Extends: `ModelAdoption.cs` (a third object form of a `columns` entry beside `{id,type,types}` and `{column,values}`; `AdoptedTable` gets `Children`), `ModelAdoptions.WriteColumns`, `RecordWrites.cs` (insert/update), `RecordAudit.cs`.

JSON:
```json
"columns": { "title":    { "child": "HelpArticleTranslation", "key": "HelpArticleId", "where": { "LanguageCode": "en" }, "column": "Title" },
             "title-fa": { "child": "HelpArticleTranslation", "key": "HelpArticleId", "where": { "LanguageCode": "fa" }, "column": "Title" } }
```
`child` a mapped EF entity (not required in the catalog; resolved from the EF model like the `exists.entity` of row access), `key` its property holding the parent's id, `where` fixed property values that pick the one row, `column` the property read and written.
Design
- READ: `Columns[slug]` = `(SELECT TOP (1) c.[v] FROM (SELECT [HelpArticleId] AS [k], [LanguageCode] AS [w0], [Title] AS [v] FROM [dbo].[HelpArticleTranslations]) c WHERE c.[k] = <parent key column> AND c.[w0] = N'en')`. The inner select renames its columns so the unqualified parent key binds to the outer table also under an alias. Literals are escaped as `ModelAdoptions.Literal` does. Works in SELECT, WHERE, ORDER BY and LIKE search.
- WRITE: fields of the same (`child`, `key`, `where`) are one group: after the parent's INSERT/UPDATE, in the same transaction, `UPDATE child SET cols WHERE key = @id AND where`; when 0 rows, `INSERT child (key, where columns, cols)`. Audit: a row under the child entity's name with the child row's own key, as EF wrote it (HelpPageService.HistoryAsync reads `HelpArticleTranslation` rows).
- Not allowed (definition check): a child-row field as rollup target, rank, numbering, unique, lookup/reference, `values` map, measure of an aggregate, or the field a `through`/`parent` names.
- Language twin: add the optional field property `"twin": "title-fa"` (see P6) so a Persian reader sees the fa text.
Rules (HelpService.cs:300-360): read gives the translation of the reader's language, else the first one (`ToSummaryDto`, `ToDetailDto`); both languages are required on save (`ValidateBilingualCompleteness`, texts line 327-333: model `required` + the two messages as `rules`), so the fallback only matters for old rows: en reader gets en, fa reader gets fa else en. LISTED difference: an en reader of a row that has only fa gets empty where today he gets the fa text (0 such rows expected; the Help builder counts them in PEMS_MAIN_TRY).
Spec tests: read SQL; create writes parent then two child rows; update upserts (row present, row missing); audit rows; refusals of the not-allowed uses; search over a child-row field.
Used by: Help Articles, Article, AdminArticles, ArticleOf, StandardMatrix, StandardOf, SaveArticle, SaveStandard, search.

### P4. Link-list field: the values of a join table  [size M]  used by: Help, Vdr
Extends: `ModelAdoption.cs` (fourth object form `{ links }`), `RecordWrites.cs`, `RecordData.cs` (`RecordFilter.Operators`).

JSON:
```json
"fields":  [ { "slug": "related", "type": "text", "title": { "fa": "...", "en": "..." } } ],
"columns": { "related": { "links": "HelpRelatedArticle", "key": "HelpArticleId", "value": "RelatedHelpArticleId", "exceptSelf": true, "set": { } } }
```
`links` a mapped EF entity (its own key not needed: HelpRelatedArticles has none), `key` the property with this record's id, `value` the property with the linked id, `exceptSelf` (default false) drops the record's own id, `set` fixed values of other NOT NULL columns of a new link row.
Design
- READ: the field reads as a comma list of ids in ascending order: `(SELECT STRING_AGG(CAST(l.[v] AS nvarchar(20)), N',') WITHIN GROUP (ORDER BY l.[v]) FROM (SELECT [HelpArticleId] AS [k], [RelatedHelpArticleId] AS [v] FROM [dbo].[HelpRelatedArticles]) l WHERE l.[k] = <key column>)` (the form field `relatedArticleIds` is this text today: `HelpPageService.ArticleOfAsync`, `Ids()`).
- WRITE (create and update, only when the field is among the written values): parse the text (split on `,`, trim, whole numbers > 0, distinct, minus own id when `exceptSelf`), `DELETE links WHERE key = @id`, insert one row per value. Same transaction. No audit row (EF audit wrote Insert/Delete rows for the link entity: keep them, entity name of the link, key = empty as EF wrote for a keyless... the builder checks one existing AuditLogs row of `HelpRelatedArticle` read-only and writes the same or none).
- WHERE operator on `id` for lists of the linked rows: `"where": { "id": { "linkedFrom": { "model": "help.article", "field": "related", "id": "param:id" } } }` -> `id IN (SELECT value FROM links WHERE key = @id)`; `"linkedTo"` is the reverse (`key` where `value = @id`). `id` may also be `{ "match": { "code": "param:code" } }` (the source row found by a unique field).
Rules: `SyncRelatedArticlesAsync` (HelpService.cs:362-375: replace all, distinct, never itself). Related list shows only published targets (`ToDetailDto`: `r.IsPublished`): the source's ordinary `where`. Vdr: `DocumentIdcReferrals` of a submit are replaced by the chosen disciplines (`VdrWorkflowService.cs:70-95`; `set` carries the submission/referral columns the service fills; the builder reads lines 70-95 for the exact columns).
Spec tests: read SQL; parse rules (blank, duplicates, self, non-numbers); replace-all statements; `linkedFrom`/`linkedTo` SQL with a parameter; field not posted = links untouched.
Used by: Help Related, ArticleOf, SaveArticle, SaveStandard, DeleteArticle (with P12); Vdr SubmitForReview (chosen disciplines), Review, P18.

### P5. Record grid: read-time columns (`computed`, `counts`, `labels`, `limit`)  [size L]  used by: Tasks, Vdr, Help
Extends: `RecordData.cs` `RecordGridProvider` (`ValidateParameters`, `QueryAsync`), reusing the grammar and the code of the entity grid (`EntityDefinitions.cs:945-950, 1002, 1051, 1089, 1133-1190`, `EntityLabel` line 778) and `CompiledExpression`; also `RecordOptionsProvider` and `RecordAggregateProvider` for `computed` used in `where`.

JSON (data source `provider: record`):
```json
"parameters": { "recordType": "tasks.item", "fields": ["title", "due-date", "status", "work-space"],
  "counts":   [ { "name": "subtaskCount", "recordType": "tasks.item", "parent": "parent", "where": { "is-active": true } },
                { "name": "latestRevision", "recordType": "vdr.submission", "parent": "vdr-item", "measure": "max", "field": "revision-no" },
                { "name": "latestCategory", "recordType": "vdr.submission", "parent": "vdr-item", "measure": "latest", "field": "review-category", "order": "revision-no" } ],
  "labels":   [ { "name": "assigneeName", "template": "{assigneeFirst} {assigneeLast}" } ],
  "computed": [ { "name": "isOverdue", "expression": "row['due-date'] != null && row['due-date'] < today() && row.statusCategory != 'Done' && row['is-active']", "sortable": false },
                { "name": "canMove", "gate": "transition" } ],
  "limit": 20 }
```
- `counts` = a read-time rollup per row (same words as the stored rollup of `RecordRollups.cs`: `recordType`, `parent`, `where`, `measure` count (default) | sum | min | max | latest, `field`, `order`). One grouped query for the page's ids (never per row), under the child's read right and row access (a child model the reader may not read gives 0 / null). Needed because an adopted table has no column for a stored rollup.
- `labels` = `EntityLabel` template over the row's own columns (fields, lookup names, counts).
- `computed` = an expression over `row` (fields, lookup names, counts, labels), `user` (name, roles, employee, department, id) and the functions of P10; evaluated per row after the read; `sortable: true` only when `CompiledExpression.ToLinq`-style SQL translation exists for it, else refused at check. `"gate": "<name>"` (instead of `expression`) is the answer of the model's named row gate of P19 for that row (bool), asked in ONE batched query per gate.
- `limit` 1 to 5000 caps the reachable rows (the entity grid's rule).
- Sort and filter: a `counts`/`labels`/non-sortable `computed` column is not sortable/filterable (`not-exposed`), as the entity grid.
Rules to port (cite when writing the definitions): overdue = due date before today, status category not Done, active (`TaskManagerService.cs:267`); status category of a legacy row from the text status (`:260-265`); open item count per space (`:62`), member count (`:61`), sprint item/done counts (`:117-125`); VDR `IsOverdue` (`VDRService.cs:320-328`: not Closed, planned date set, no submission, planned date before now), latest revision/category (`:20`, `:99`), submission due texts (`VdrDetails.cs:91-92`); Help category label "Name (count of published articles)" (`Help.cs` CategoriesAsync).
Spec tests: parameter checks (unknown child, measure without field, name clash with a field); count/latest SQL for a page of ids; a hidden field (`HiddenFrom`) used in a template or expression reads empty; computed over counts; gate column batched; limit; a source without the inputs returns the same rows and SQL as today.
Used by: Tasks AllWork, BacklogItems, BacklogSprints, BoardCards, BoardGroups, Spaces, Head, TaskHead, TaskSubtasks, TaskLinks, Admin*, tasks.action-items, tasks.follow-up; Vdr Head, VdrList, Submissions, Files, VdrDashboard rows, VdrVendorsAtRisk; Help Categories, StandardMatrix.

### P6. Lookup labels: template, second language, visible flag  [size S]  used by: Tasks, Help, Vdr
Extends: `RecordLookups.cs` (`Check`, the label read line 191-205), `RecordEntityLookups.cs`, `RecordTypes.cs` (`RecordType.Twin` line 192, `FieldProperties` line 205), `ModelOpenAccess.cs` (`ModelLabelWith`).

JSON
- a grid lookup or a field's `targetLabel` may be a template: `{ "name": "assigneeName", "field": "assigned-to", "label": "{FirstName} {LastName}" }` (entity target: `EntityLabel`, the properties must be readable or covered by `labelWith: model`), `"{key} - {title}"` (model target: its fields).
- a lookup may read more than one column of the target: `"columns": { "statusCategory": "category", "statusNameFa": "name-fa" }` (each a field of the target; read with the target's rights).
- field property `"twin": "name-fa"` on a text field of a MODEL: `RecordType.Twin` returns that field, so `RecordFields.Shown` gives a Persian reader the twin when it is not empty. Default none (today a model has no twin: the `{name}Fa` rule cannot match a slug). Entity targets with two name columns use `"label": { "fa": "{NameFa}", "en": "{NameEn}" }`.
- `"visibleAs": "otherVisible"` on a lookup adds a bool column: false when the target row exists but the reader may not see it (row access of the target); its label and `columns` then read null. Today such a label is already empty (`RecordLookups.cs:205`, `{visible}`); only the flag is new.
Rules: employee label "First Last" (`TaskManagerPages.cs` options and rows; `EntityCatalogDefaults.cs:107-118` already lets other modules read FirstName/LastName: Tasks uses `labelWith: model`, no catalog edit); status label = the space status name (fa twin) else the legacy text (P5 computed `coalesce`); category name by language (`HelpService.cs:306`); masked link side (`TaskManagerService.cs:340-360`: `OtherVisible`, key and title null).
Spec tests: template on entity and model targets; unreadable property refused; twin read for fa and en; `visibleAs` true/false/absent target; plain property label unchanged.
Used by: Tasks every list with people and statuses, TaskLinks (masking), tasks.assignee-options; Help Articles/Categories; Vdr Head (vendor, project, equipment tag), SubmissionOptions.

### P7. Record options: first option, template label/value, anti-join  [size M]  used by: Tasks, Help, Vdr
Extends: `RecordData.cs` `RecordOptionsProvider` (line 517-572), `EntityDefinitions.cs` `EntityOptionsProvider` (line 1547) for the same two inputs `first` and `exclude`.

JSON:
```json
{ "kind": "provider", "provider": "record-options", "parameters": { "recordType": "tasks.sprint",
  "value": "id", "label": "{name} ({state})", "order": "start-date",
  "first": [ { "value": "", "label": { "fa": "بک‌لاگ", "en": "Backlog" } } ],
  "where": { "work-space": "param:id", "state": { "notIn": ["Closed"] } } } }
{ "provider": "entity-options", "parameters": { "entity": "Employee", "value": "EmployeeId", "label": "{FirstName} {LastName}", "active": "IsActive",
  "exclude": { "model": "tasks.member", "match": { "employee": "EmployeeId" }, "where": { "work-space": "param:id" } } } }
```
- `first`: 1 to 5 fixed options put before the rows (value text, label fa/en).
- `label` / `value`: a template over the row's fields (`value: "{module}|{category}"` gives a composite value; default stays the field name).
- `exclude`: rows for which a row of the named model (or `entity`) exists with `match` (member field = this row's field/property) and the fixed `where` are left out (NOT EXISTS). P8's `notExists` is the same thing inside `where`; `exclude` is its short form on the two options providers.
- `distinct: true` on record-options: one option per distinct (`value`, `label`) pair (the workflow source list below).
Rules: TaskManagerPages.cs options: SprintOptions/FutureSprintOptions (open sprints, a leading "no sprint"), AssigneeOptions (members of the space when it has active members, else every active employee: `TaskManagerService.cs:390-420` - two sources chosen by a P5-style condition is NOT needed: one source with `where: { "$or": [ membership, "space has no members" ] }` through P8), NewMemberOptions (active employees not yet members, `WorkSpaceService`), AllWork*Options (leading "all"), TaskTransitionOptions (statuses the row may move to: P17's provider), DepartmentOptions. Help WorkflowSourceOptions (`HelpPageService.cs`: value `module|category`, label `module / category (name)`, from the flows: `record-options` cannot read definitions, so this one is the existing engine part `ModelFlowDiagram.FindAsync`'s list exposed as provider `flow-options` (new small provider in `ModelFlowDiagram.cs`: one option per published model flow and per old workflow row, same value/label format). Vdr SubmissionOptions (label "Rev N - transmittal").
Spec tests: `first` order and languages; template label/value; `exclude` SQL (model and entity), with a `param:`; limit unchanged (2000); no input = same options as today.
Used by: Tasks all 15 option operations; Help WorkflowSourceOptions, categories-opts; Vdr SubmissionOptions.

### P8. Record `where`: request parameters, `$or`, membership, today  [size M]  used by: Tasks, Vdr, Help
Extends: `RecordData.cs` `RecordFilter.Fixed` / `Operators` (line 113), reusing `EntityFilters.cs` (`ParamPrefix` line 110, `BindParams`, `$or` line 40) and `RecordRowAccess.ExistsCondition`.

JSON (any record `where`: grid, options, aggregate measure, `counts`, rules `counts`, `exclude`):
```json
"where": { "work-space": "param:id", "sprint": "param:sprintId?",
           "due-date": { "lt": "$today" }, "assigned-to": "$userEmployee",
           "$or": [ { "sprint": null }, { "exists": { "model": "tasks.member", "match": { "work-space": "work-space" }, "employee": "employee" } } ],
           "notExists": { "model": "vdr.submission", "match": { "vdr-item": "id" } },
           "work-space.owner-department": "$userDepartment" }
```
- `"param:name"` / `"param:name?"`: the request's parameter, bound on the server exactly as the entity grid (`EntityFilters.BindParams`); optional and missing = the condition is dropped; required and missing = no row.
- `$or`: 2 to 10 groups. `exists` / `notExists`: the membership sub-select of row access (model or entity; user column `user` | `userId` | `employee`, or none for a plain existence).
- values `$today`, `$now`, `$userEmployee`, `$userId`, `$userDepartment` (the row-access words, resolved once per read).
- a one-level path `lookup.field` on the left side: the field of the row a lookup to a MODEL points to (`IN (SELECT id FROM target WHERE field = value)`), under the target's table only (no rights widening: it filters, it shows nothing).
Rules: these replace the query shapes of `TaskManagerService.QueryAsync` (`:171-210`: space, assignee, reporter, type, sprint, status category, text, archived), `TaskAccess.Visible` (P19), VDR list filters (`VDRService.cs:40-100`: project, vendor, status, search), Help admin filters (`HelpService.GetAllForAdminAsync`).
Spec tests: each operator's SQL and parameters; missing optional/required parameter; `$or` with `exists`; path on a lookup; unknown field refused as today; an old `where` unchanged.
Used by: every converted read of the three modules.

### P9. Audit history as a record source  [size S]  used by: Help, Tasks
Extends: `RecordAudit.cs` (new read side) + a provider registered in `EngineRegistrations.Model.cs`: `RecordAuditProvider : IGridDataProvider, IAccessGate<GridDataRequest>`, key `record-audit`.

JSON: `{ "kind": "grid", "provider": "record-audit", "parameters": { "recordType": "help.article", "also": ["HelpArticleTranslation"], "limit": 100, "roles": ["SystemAdmin", "HelpAuthor"] } }`, asked as `/d/{key}?f.id={id}`.
Rows (newest first, then highest AuditLogId): `timestamp`, `entityName`, `action`, `changes` (ChangedFieldsSummary), `userName`, `id`. Reads `[dbo].[AuditLogs]` where `EntityName` = `RecordAudit.EntityOf(type)` or one of `also`, and `EntityKeyValue` = the id. `limit` 1 to 500 (default 100).
Gate: the model's read right, then the record exists and passes row access (a row the reader may not see has no history: not found), then `roles` when given.
Rules: Help `HelpPageService.HistoryAsync` (entity names `HelpArticle` and `HelpArticleTranslation` with the ARTICLE id as key, take 100; today the catalog gives it to SystemAdmin only: `roles` keeps that; pitfall 10: an audit log that feeds no authorization, read only). Tasks `TaskManagerService.GetHistoryAsync` (`:376-389`: entity `TaskItem`, take 200, gate CanView = read gate + row access).
Spec tests: SQL and parameters; gate order (no read right, hidden row, role); `also` names; masked `[changed]` values pass through untouched.
Used by: Help History; Tasks TaskHistory.

### P10. Expression functions  [size S]  used by: Vdr, Help, Tasks
Extends: `PEMS.Application/Expressions/Expression.cs` (the `case` list at line 490-540; SQL side only where trivial).
New functions (pure, culture-invariant, null in = null out unless said):
- `addWorkingDays(date, n)`: `WorkingDayCalculator.AddWorkingDays` (`PEMS.Domain/Common/WorkingDayCalculator.cs`: every day but Friday counts). The weekly day off is read from the function's optional third argument (default `'friday'`), so it is data.
- `now()`: date and time of the evaluation (ISO), beside `today()`.
- `left(text, n)`, `right(text, n)`, `padLeft(text, n, char)`, `digits(text)` (only the digits), `collapse(text)` (trim + inner whitespace runs to one space: `HelpStandardReferenceService.NormalizeIdentifier` line 251), `before(text, sep)`, `after(text, sep)` (first separator), `matches(text, pattern)` (anchored regex, 100 ms timeout, pattern max 200 chars), `isUrl(text)` (absolute http/https, `HelpStandardReferenceService.cs:238-239`), `hasRole(name)`, `hasPermission('X.Y')` (answered from the permissions the caller resolved for the user; an expression's permission names are collected at parse so they are asked once).
Rules they carry: VDR due dates = issued + 10 working days, comment date + 15 (`VDRSubmission.cs:80-96`), overdue = now after the due date and the answer date empty; Tasks space key `^[A-Z][A-Z0-9]{1,9}$`, icon `^bi-[a-z0-9-]{1,40}$` (`WorkSpaceService.cs:18-19`); VDR text cut (`VDRService.Clean`, `:199-203`), upper-case discipline code (`:165`); Help visual source `module|category` split (`HelpPageService.SaveVisualAsync`).
Spec tests: one table-driven test per function incl. nulls, Friday roll-over, regex timeout, non-http URL.
Used by: Vdr Submissions/Files/Dashboard/UpdateDetails; Help SaveStandard/SaveVisual; Tasks SaveSpace/AddType.

### P11. Numbering: platform counter and composed tokens, number on demand  [size M]  used by: Vdr, Tasks
Extends: `RecordTypes.cs` `RecordNumbering` (`ModelPattern` line 447, `Tokens`, `Prefix`), `RecordWrites.InsertAsync` (tokens), `PEMS.Application/Numbering/` (new `NumberTokens.cs`: named token parts), handler `record.number` in `RecordActions.cs`.

JSON
```json
"numbering": { "pattern": "{field:work-space.key}-{counter:WorkItem:{field:work-space.key}}" }
"actions": { "vdr-contractor-number": { "kind": "handler", "handler": "record.number", "parameters": { "recordType": "vdr.item", "id": "id", "into": ["document-number", "document-no"],
   "pattern": "{field:project.PlantCode}-{field:project.UnitCode}-{field:vendor.VendorCode}-{code:discipline}-{code:document-type}-{field:material-code}-{tail:mr.MRNumber:4:digits}-{counter:VdrDocument:VDRItem:{id}}-{field:revision-no:int}",
   "require": { "mr": { "fa": "...", "en": "..." }, "project.PlantCode": { "fa": "...", "en": "..." } } } } }
```
- `{counter:<Type>:<scope>}`: the next value of the platform sequence (`NumberingSequences`, through `INumberingService.GetNextSequenceAsync`, `NumberingService.cs:79`), unpadded unless `:N`; the row is made when missing as `TaskManagerService.NewSequence` / `EnsureSequenceAsync` (`TaskManagerService.cs:543`) do. Keeps today's counters, so a number never repeats after the cut-over. (`{seq:N}` by MAX over the prefix stays for new models.)
- `{field:lookup.Property}` also for a lookup to a platform ENTITY (today only `.id`); `{field:x:int}` reads a text as a whole number when it is one (`VdrDocumentNumberingService`: revision "0" default).
- `{tail:path:N:digits|upper}`: the last N characters (of the digits only, or upper-cased), left-padded with `0`; empty = N zeros.
- `{code:<matcher>}`: the code of the row of a code list that a NAMED matcher finds for the record: matchers are registered parts (`INumberCodeMatcher` in `PEMS.Application/Numbering`, keys `discipline`, `document-type`, `typology`) that wrap the existing `DisciplineMatcher`, `DocumentTypeMatcher`, `VendorDocumentTypologyMatcher` (`PEMS.Persistence/Servises/`, shared with other modules; they stay where they are).
- `record.number`: works the pattern out for one existing row, writes it into the `into` fields (audit row), answers it as `number` for the success text (`{number}`); `require` maps a token path to the refusal shown when it is empty. Gate: the model's edit right + row access.
Rules: `VdrDocumentNumberingService.cs` (every refusal text, the order of checks, MR last four digits, equipment last six upper, sequence part, revision), `NumberingPageService.cs:40-75` (the posted codes are written to vendor/project/item first: `action.steps` with `entity.update` steps before `record.number`; success texts lines 55 and 73). The Persian-only refusals get an English text (rule 7): LISTED.
Spec tests: pattern check accepts/refuses each token; `tail` and `int` cases; a missing required path gives its text; counter scope text; matcher registry; an old `{seq:N}` pattern unchanged.
Used by: Vdr GenerateContractorNumber, GenerateVendorNumber (deletes VdrDocumentNumberingService); Tasks CreateItem (`ItemKey = {space.Key}-{n}`, `TaskManagerService.cs:512-522`), SaveSpace (sequence row).

---------------------------------------------------------------------------------------------------

## Batch B - write, flow and access (13 parts)

### P12. Delete with cascade  [size S]  used by: Help, Tasks
Extends: `RecordActions.cs` `RecordDeleteAction` (line 400-430, the "is referenced" check at 426), `RecordAudit.DeleteAsync`.
JSON: `"parameters": { "recordType": "help.article", "deactivate": false, "missing": "ok", "cascade": [ { "links": "related" }, { "linksTo": "related" }, { "children": "HelpArticleTranslation" }, { "recordType": "help.visual", "parent": "article" }, { "lookup": "article" } ] }`
- `cascade`, in order, in the delete's transaction before the row: `links` (this record's link rows of a P4 field), `linksTo` (link rows of that field pointing AT this record), `children` (the rows of a P3 child entity of this record), `recordType`+`parent` (rows of a child model: each deleted through the record engine with its audit row), `lookup` (the row a lookup of THIS record points to is deleted after it: the standard's article).
- `missing: "ok"`: an id that does not exist answers success (default: not found).
Rules: `HelpService.DeleteArticleAsync` (`:278-293`: incoming links, own links, translations, article; a missing article is no error), `HelpStandardReferenceService.DeleteAsync` (`:196-206`), `HelpVisualService.DeleteAsync`, Tasks `RemoveLink` (`:870-885`).
Spec tests: order of statements; rollback on a failing step; `missing`; a delete without `cascade` unchanged (still refused when referenced).
Used by: Help DeleteArticle, DeleteStandard, DeleteVisual; Tasks RemoveLink, Watch (remove), SetTransition (allowed = false).

### P13. Upsert, seeded children, next order, rules over the stored row  [size M]  used by: Tasks, Vdr
Extends: `RecordActions.cs` (`RecordSaveAction` line 341, create), `RecordWrites.cs`, `RecordRules.cs`, `RecordTypes.cs` (field `default`).
JSON
- upsert: `"handler": "record.save", "parameters": { "recordType": "tasks.member", "key": ["work-space", "employee"], "map": { ... }, "onExisting": "update" }`: with `key` and no posted id, the row whose key fields equal the posted values is updated (`onExisting`: `update` default | `keep` (success, nothing written) | `refuse`), else created. `"remove": "field:allowed=false"` (an expression over the posted values): when true the matching row is deleted instead (toggle of a pair).
- seeded children: `"seed": [ { "recordType": "tasks.status", "parent": "work-space", "as": "todo", "values": { "name": "To Do", "name-fa": "برای انجام", "category": "ToDo", "sort-order": 1 } }, { "recordType": "tasks.transition", "parent": "work-space", "values": { "from-status": "seed:todo", "to-status": "seed:doing" } } ]` on `record.create` (and the create branch of `record.save`): rows written after the record in its transaction through the record engine (rules, audit); `seed:<as>` is the id of an earlier seeded row. `"seedPairs": { "recordType": "tasks.transition", "parent": "work-space", "of": ["todo", "doing", "review", "done"], "from": "from-status", "to": "to-status" }` writes every ordered pair (12 rows for 4).
- next order: field `"default": { "next": { "scope": ["work-space"] } }`: max of the field among the rows with the same scope values + 1 (1 when none), read under `UPDLOCK` in the insert.
- rules/deny get the root `row` (the stored record before the save; empty on create) beside `values`, `settings`, `counts`, `lookups`; a rule may be `"on": "update" | "create"`.
- `"clamp": [0, 999]` is `min`/`max` on the field (exists) with `"clampInsteadOfRefuse": true`.
Rules: `WorkSpaceService.cs` SaveSpace (`:91-128`: key trimmed upper, pattern, unique, sequence row, `SeedDefaultsAsync` `:132-153` 4 statuses, all transitions, 5 types), AddMember (`:156-175`: existing row is reactivated with the new role), SetMember, AddStatus (`:189-200`: name unique in the space, sort order max+1), UpdateStatus (`:203-228`: `Tm_Err_StatusInUse` when an ACTIVE item has the status and it is deactivated or its category changes; `Tm_Err_NoInitialStatus` when no other active ToDo status remains; sort order clamped 0..999), SetTransition (`:230-243`: from != to, both statuses of the space), AddType (`:245-257`), SetTypeActive (`:260-270`: `Tm_Err_LastType`), sprints (`:289-374`); every one refuses a non-SystemAdmin with `Tm_Err_NotAuthorized` FIRST (`deny` with `!hasRole('SystemAdmin')` as the first rule; pitfall 11 order). Watch (`TaskManagerService.cs:888-900`: toggle a watcher row, `Tm_Err_NoEmployee`), AddWatcher idempotent (`:572-578`). Vdr SubmitForReview makes the submission row (`VdrWorkflowService.cs:57-68`: revision unique per item -> `unique`).
Spec tests: upsert three `onExisting` modes and `remove`; seed order, `seed:` references, pairs, rollback; `next` SQL and first value; rule with `row`; unchanged create without the inputs.
Used by: Tasks SaveSpace, AddMember, SetMember, AddStatus, EditStatus, SetTransition, AddType, SetTypeActive, Watch, CreateItem (watchers), Comment (watcher); Vdr SubmitForReview (submission row).

### P14. Steps: the saved row to the next step, conditional step  [size S]  used by: Help, Vdr, Tasks
Extends: `StepActions.cs` (step result and value sources), `RecordActions.cs` (the outcome of create/update/save).
JSON: in `action.steps`, a step may have `"when": "<expression over values and steps>"` (false = skipped, not a refusal), and a later step reads `step:{as}.<field>` for ANY field of the row a record step wrote or loaded (today only `id`); new read step `record.read` (`{ recordType, id }`: loads one row under read right + row access, not found refuses) so an update of two models finds the second id (`step:std.article`).
Rules: Help SaveStandard (`HelpStandardReferenceService.cs:123-186`: create = article then standard with its id; update = standard, then its article; SetPublished/Delete act on the standard's article), Vdr LeadReview/ReturnToVendor (`VdrWorkflowService.cs:129-160, 172-183`: the flow step, then the latest submission row is updated: `record.read` with `where`+`sort` picks it), Tasks board move (transition, then `rank.reorder`).
Spec tests: `when` true/false; `step:x.field`; `record.read` not found/hidden; steps without the inputs unchanged.
Used by: Help SaveStandard, StandardSetPublished, DeleteStandard; Vdr LeadReview, ReturnToVendor, SubmitForReview; Tasks Transition from the board, CreateItem.

### P15. Field codec: a stored form different from the edited text (named part)  [size S]  used by: Help
Extends: `RecordTypes.cs` (field property `codec`), `RecordWrites.cs` (encode on write), `RecordData.cs` / form loader (decode on read when the source asks `"decode": ["definition"]`), new `PEMS.Web/Definitions/FieldCodecs.cs` (`IFieldCodec { Key; Encode(text) -> (stored | refusal fa/en); Decode(stored) -> text }`, registered in `EngineRegistrations.Model.cs`).
JSON: `{ "slug": "definition", "type": "text", "multiline": true, "codec": "node-edge-lines" }`.
First codec `node-edge-lines` (generic: a small graph as text lines): `NODE|id|labelEn|labelFa[|icon]`, `EDGE|from|toOrEmpty|labelEn|labelFa|kind` <-> JSON `{ Nodes: [...], Edges: [...] }`.
Rules (`HelpVisualService.cs:231-316`): lines trimmed, blank and unknown lines skipped; at least one valid NODE (text line 271); an EDGE must name existing nodes, `to` may be empty (text line 278); decode writes `NODE|id|en|fa|icon` and `EDGE|...` lines; an empty stored value decodes to empty. The JSON property names stay as the stored rows have them (the builder reads one row read-only).
Spec tests: round trip; each refusal; unknown codec key refused at definition check; a field without `codec` unchanged.
Used by: Help VisualOf, SaveVisual.

### P16. Field write normalisation and server-side cleaning  [size S]  used by: Help, Vdr, Tasks
Extends: `RecordTypes.cs` (field property `normalize`, `sanitize`), `RecordWrites.cs` (applied to every written value before rules and unique checks; the place `RecordValues.Convert` is called).
JSON: `{ "slug": "code", "type": "text", "normalize": ["trim", "emptyNull"] }`, `["trim", "upper", { "cut": 50 }]`, `["collapse"]`; `{ "slug": "content", "type": "text", "multiline": true, "sanitize": "rich-text" }` (`IRichTextSanitizerService.Sanitize` on every write, whatever the form).
Steps: `trim`, `upper`, `lower`, `collapse`, `emptyNull` (blank -> null), `{ "cut": n }` (silently keep the first n chars).
Rules: Help code/title/summary trimmed, HelpKey blank -> null, content cleaned (`HelpService.cs:222-236, 336-358`), captions trimmed (`HelpVisualService.cs:144-149`), identifier collapsed (`HelpStandardReferenceService.cs:251`); Vdr `Clean(value, max)` and upper discipline code (`VDRService.cs:145-203`); Tasks names trimmed, key upper (`WorkSpaceService.cs:113`), completion note trimmed.
Spec tests: each step, order, null; sanitize strips a script tag; unique check sees the normalised value.
Used by: Help SaveArticle/SaveVisual/SaveStandard; Vdr Create/UpdateDetails; Tasks SaveSpace, AddStatus, AddType, CreateItem, UpdateItem, Comment.

### P17. Flow whose statuses and transitions are rows (a workflow per scope)  [size L]  used by: Tasks
Extends: `SlugWorkflowShape.cs` (`Validate`, root property set line 29), `ModelWorkflowRuntime.cs` (`ModelFlow` line 159, parse line 170-230, `ModelFlows.CheckAsync`, the move at line 645-680), `ModelFlowActors.cs` untouched.
JSON (flow `tasks.item`):
```json
{ "slug": "item", "model": "item",
  "rows": { "scope": "work-space",
            "statuses":    { "model": "tasks.status", "match": { "work-space": "work-space" }, "title": "name", "active": "is-active", "order": "sort-order",
                             "category": "category", "initial": { "category": "ToDo" }, "final": { "category": "Done" } },
            "transitions": { "model": "tasks.transition", "match": { "work-space": "work-space" }, "from": "from-status", "to": "to-status" },
            "field": "work-item-status",
            "mirror": { "field": "status", "by": "category", "values": { "ToDo": "Pending", "InProgress": "InProgress", "Done": "Completed" } },
            "onFinal": [ { "kind": "set-field", "field": "completed-date", "value": "now" } ], "onReopen": [ { "kind": "set-field", "field": "completed-date", "value": null } ],
            "gate": "transition" },
  "statuses": [ ...the fixed statuses for a record whose scope field is empty (Pending, InProgress, Completed, Cancelled)... ], "transitions": [ ... ] }
```
Design: `ModelFlows` gets ONE new seam `ResolveAsync(flow, type, record)`: a record whose `rows.scope` field is empty gets the flow's fixed `statuses/transitions` (today's path, unchanged); one with a scope gets a `ModelFlow` built from the rows of that scope (status slug `s<id>`, transition slug `s<from>-s<to>`, title from the row and its twin, retired = inactive). Everything after the resolve (check, move, history row, audit, effects) is the existing code; the stored status is the row id in the lookup `rows.field`, and `mirror` writes the legacy text in the same UPDATE. Restrictions checked at definition time for the rows part: no vote, no responsible, no timers, no legacy cut-over; the inbox skips rows-driven records (they are not approvals: Tasks has no inbox row today).
- `workflow.transition` takes `to` (a status row id) instead of a transition slug for such a record; a provider answer `model-workflow` lists the allowed target statuses (TaskTransitionOptions).
- `gate`: the row gate of P19 that every step needs (CanTransition).
Rules: `TaskManagerService.TransitionAsync` (`:682-722`): order = load, `CanTransition` (`Tm_Err_NotAuthorized`), note length 2000 (`Tm_Err_NoteTooLong`), target status active and of the space, transition row exists (`Tm_Err_InvalidTransition`), status = legacy text of the category, closed -> `CompletedDate = now` + completion note (kept when blank), reopened -> `CompletedDate = null`, then notify (P21). Personal tasks: `TaskItemStatuses.IsAllowed` matrix (`:703-705`) = the fixed part. Create picks the first active ToDo status by sort order (`:482-484`, `Tm_Err_NoInitialStatus`). `tasks.update-task-status` (TaskItems.cs) is the same step for legacy rows. Row-version check `Tm_Err_Concurrency` = the update's expected version (`row-version` system slug, exists).
Spec tests: resolve with and without scope; allowed / missing transition row / inactive target; mirror values; onFinal/onReopen; a flow without `rows` parses and runs byte-identically (existing flow tests stay green).
Used by: Tasks Transition, tasks.update-task-status, CreateItem (initial status), Bulk (transition), TaskTransitionOptions, StatusOptionsByKey, BoardGroups, AdminStatuses/AdminTransitions (plain grids of the two models).

### P18. Vote participants from the record's values, one voter group per value  [size M]  used by: Vdr
Extends: `SlugWorkflowShape.cs` (`Vote` line 238, `VoteProperties` line 229), `ModelWorkflowRuntime.cs` (`FlowVote` line 50, the vote path line 645), `ModelFlowActors.cs` (who may cast), `EntityFlowCutover.cs` (parallel lines carried over).
JSON (status `discipline-review`):
```json
"vote": { "participants": { "each": "review-disciplines", "voters": { "entity": "Employee", "match": "DisciplineId", "active": "IsActive" },
                            "title": { "entity": "Discipline", "label": "Name" }, "legacyRole": "Discipline:{value}" },
          "strategy": "all", "approve": "to-lead", "reject": "to-lead", "empty": "approve",
          "choices": ["approve", "comment", "reject"] }
```
- `each`: a P4 link-list (or comma list) field of the record: one vote line per value, opened on entry to the status. `voters`: who may cast the line of a value: an employee whose property equals it. `title`: the line's label for the review list. `legacyRole`: the old line's role name so the cut-over maps running lines.
- `empty`: `approve` takes the approve step at once when the list is empty (the old non-mandatory parallel stage with no participant was skipped), default `refuse`.
- `choices`: the decisions a voter may record; `comment` counts as a response that does not reject (the old `Comment` action); default `["approve", "reject"]`.
- The provider `model-workflow` answers the lines: `value`, `title`, `status`, `by`, `at` (the review list).
Rules: `VdrWorkflowService.cs` SubmitForReview (`:42-108`: transmittal number required, not already under review, revision not repeated, held or inactive refused `:296-299`, participants = `Discipline:{id}` roles `:96`, WorkflowStatus/Status UnderReview, RevisionNo, ActualDate), DisciplineRespond (`:111-127`: decision one of three, actor's discipline), GetDisciplineReviewStatusAsync (`:227-275`), flow stages (`flow/core/vdr.vendor-document-review.json`: discipline-review Parallel AllApprovalsRequired not mandatory; Approve and Reject both go to lead-review; lead AP/NC/AC/CO/RE; Issue). Old refusals answer HTTP 500 with the exception text (vdr-inventory section 3): the flow's refusals keep the texts; the status code difference (a normal refusal instead of 500) is LISTED.
Spec tests: lines opened per value; wrong-discipline voter refused; all/any strategy; empty list; comment choice; cut-over maps `Discipline:12` lines; a role vote unchanged.
Used by: Vdr SubmitForReview, DisciplineRespond, Review, Stages, History, Head flags.

### P19. Named row gates: write rights by membership, involvement and role  [size L]  used by: Tasks, Vdr
Extends: `RecordRowAccess.cs` (rule grammar reused; new `Gates`), `RecordActions.cs` / `RecordWrites.cs` (the gate before a write by id, where `RecordRowAccess` is asked today), `RecordRanks.cs` (`gate` may name one), `ModelRights.cs` / model `access`.
JSON:
```json
"access": { "rowAccess": { "default": "none", "rules": [
      { "permission": "Task.View", "where": { "exists": { "model": "tasks.member", "match": { "work-space": "work-space" }, "employee": "employee", "where": { "is-active": true }, "activeEmployee": true } } },
      { "permission": "Task.View", "where": { "work-space.owner-department": "$userDepartment", "work-space.is-active": true }, "activeEmployee": true },
      { "permission": "Task.View", "where": { "$or": [ { "assigned-to": "$userEmployee" }, { "reporter": "$userEmployee" }, { "assigned-by-user": "$userId" } ] } },
      { "permission": "Task.View", "where": { "exists": { "model": "tasks.watcher", "match": { "task": "id" }, "employee": "employee" } } } ] },
  "gates": { "edit":   { "permission": "Task.Edit", "where": { "is-active": true }, "any": [ "involved", "lead" ], "message": { "fa": "...", "en": "..." } },
             "assign": { "permission": "Task.Edit", "where": { "is-active": true }, "any": [ "owner", "lead" ] },
             "archive": { "permission": "Task.Edit", "any": [ "owner", "lead" ] },
             "comment": { "permission": "Task.Edit" },
             "rank":   { "permission": "Task.Edit", "any": [ "lead" ] } },
  "conditions": { "involved": { "$or": [ { "assigned-to": "$userEmployee" }, { "reporter": "$userEmployee" }, { "assigned-by-user": "$userId" } ] },
                  "owner":    { "$or": [ { "reporter": "$userEmployee" }, { "assigned-by-user": "$userId" } ] },
                  "lead":     { "exists": { "model": "tasks.member", "match": { "work-space": "work-space" }, "employee": "employee", "where": { "role": "Lead", "is-active": true } } } } }
```
- `gates`: a named write gate = a permission, a fixed `where` and `any` of named `conditions` (P8 grammar). A record action names it: `"gate": "assign"`; the flow names it (`rows.gate`, a transition's `"gate"`); a rank names it; a grid asks it per row (P5). Order: the row is found under row access (else NOT FOUND), then the gate (else its `message`, default the engine's forbidden text). No gate named = today's behaviour.
- `activeEmployee: true` on a rule: the rule holds only while the user's employee is active (`TaskAccess.LoadAsync`: memberships count only for an active employee; involvement rules do not need it).
- a create gate over the posted values: `"gates": { "create": { "permission": "Task.Create", "values": { "exists": { ... match on the POSTED work-space ... } } } }`, named by `record.create` (`CanCreateIn`).
Rules: `TaskAccess.cs` whole file (Visible, CanView, CanEdit, CanTransition, CanAssign, CanArchive, CanComment, CanCreateIn, CanRank, memberships incl. the implicit department membership of ACTIVE spaces), the refusals `Tm_Err_NotFound` vs `Tm_Err_NotAuthorized` in `TaskManagerService.cs` (`:595-606` LoadForWrite, `:816-817` comment, `:841-845` delete comment: only its author with Task.Edit), sprints by the space Lead (`WorkSpaceService.cs:289-300`, `IsLeadAsync`). Vdr: the page flags canEdit/canHold/canRespond/canLead (`VdrDetails.cs:40-60`) are gates of permission + flow status (`where: { "workflow-status": ... }`); "a discipline engineer may edit, hold and submit but not release, deactivate or create" stays as the permissions say (vdr-inventory section 3). Pitfall 7: the P5 gate column and the action call the same `Gates.AllowsAsync`. Pitfall 8: no gate may be wider than `TaskAccess`.
Spec tests: every TaskAccess method as a table (member, lead, involved, owner, watcher, inactive employee, department member, none) against the gate SQL; not-found before not-authorized; create gate over values; rank with a named gate; a model without `gates` unchanged.
Used by: Tasks every write and every `can*` column, Rank/Reorder/SetSprint, sprint actions; Vdr Head flags, UpdateDetails, Deactivate.

### P20. Bulk action over selected rows  [size M]  used by: Tasks
Extends: `StepActions.cs` neighbourhood: new handler `record.bulk` in `RecordActions.cs`, registered in `EngineRegistrations.Model.cs`.
JSON: `{ "kind": "handler", "handler": "record.bulk", "parameters": { "ids": "ids", "max": 200, "choose": "action", "actions": { "transition": "tm-transition", "assign": "tm-assign", "archive": "tm-archive", "sprint": "tm-set-sprint" }, "pass": { "value": "value" }, "label": { "recordType": "tasks.item", "field": "item-key" }, "result": { "fa": "{done} انجام شد، {failed} ناموفق: {failedLabels}", "en": "{done} done, {failed} failed: {failedLabels}" }, "unknown": { "fa": "...", "en": "..." } } }`
Runs the chosen action definition once per id (its own gate, checks and transaction: one failing row does not stop the others), counts done and failed, lists the labels of the failed rows; an unknown choice answers `unknown`; more than `max` ids or none is refused.
Rules: `TaskManagerService.BulkAsync` (`:781-810`: the action names, `Tm_Err_InvalidAction`, the failed keys list, `BulkTransitionAsync` value parse), the answer shape `BulkResultDto` (the screen reads done/failed/keys).
Spec tests: mixed success; unknown action; id limit; each row gated by the inner action; result text in both languages.
Used by: Tasks Bulk.

### P21. Notify targets: an employee field, the members of a list, from record actions too  [size S]  used by: Tasks
Extends: `ModelWorkflowRuntime.cs` (`FlowEffect` line 89, `NotifyAsync` line 920), `SlugWorkflowShape.cs` (`Effect` property set line 34), `RecordActions.cs` (an `after` list on create/update/save that runs the same effect code).
JSON: `{ "kind": "notify", "to": [ { "employee": "assigned-to" }, { "members": { "model": "tasks.watcher", "match": { "task": "id" }, "employee": "employee" } }, { "roles": ["X"] } ], "exceptActor": true, "when": "values['assigned-to'] != row['assigned-to']", "title": { "fa": "...", "en": "..." }, "text": { ... }, "link": "/TaskManager/Details/{id}" }` in a transition's `effects`, in `rows.onFinal` (P17) or in an action's `"after": [ ... ]`.
- `to` entries are united, users found through `Users.EmployeeId`, only active users, at most `MaxNotified`, the actor left out with `exceptActor`.
- `title` (default the transition title) and `link` (default the model's detail address) are new; `roles` alone keeps today's effect.
Rules: `TaskManagerService.NotifyEmployeesAsync` (find it below `:540`; the title is ONE string "fa / en": keep it word for word as both languages of `title`), create (`:524-531`: watchers = actor + assignee, notify the assignee unless he is the actor), assign (`:675-679`), transition (`:713-721`: on close, reporter/assigner; else the interested), comment (`:828-835`: the watchers except the author), `tasks.create-task` (TaskItems.cs).
Spec tests: target union and de-duplication; actor left out; inactive user skipped; `when`; an old `{ roles, text }` effect unchanged.
Used by: Tasks CreateItem, tasks.create-task, Assign, Transition, Comment.

### P22. Two-sided link rows shown from either side  [size S]  used by: Tasks
Extends: nothing new in code beyond P5, P6 (`visibleAs`) and P8 (`$or`): this part is the PATTERN the Tasks builder uses, with one small input in `RecordData.cs`: a grid `"other": { "name": "other", "of": ["source", "target"], "self": "param:id" }` gives each row the id of the side that is not `self` in column `other` and a `direction` (`out` | `in`), so one lookup (`field: "other"`) labels the other item.
Rules: `TaskManagerService.cs:340-362` (links where the item is source or target; type label by direction; the other side masked when not visible), AddLink (`:851-870`: `Tm_Err_InvalidLinkType`, target by key or id `Tm_Err_LinkTargetNotFound` also when not visible, `Tm_Err_SelfLink`, `Tm_Err_LinkExists` in either direction -> `unique` with `"symmetric": ["source", "target"]`, a small addition to the `unique` rule in `RecordWrites.cs:336`), RemoveLink (`:872-885`: may edit the source OR the target -> gate with `any` over both lookups: `conditions` may use the path `target.<condition>`? No: it is a slug condition-free rule `"anyOf": ["edit", { "on": "target", "gate": "edit" }]` in P19's gate grammar).
Spec tests: `other`/`direction`; symmetric unique; gate on the looked-up row.
Used by: Tasks TaskLinks, AddLink, RemoveLink.

### P23. AI answer as a named part of the AI engine  [size M]  used by: Help
Extends: `PEMS.AI/` (new `AiNamedParts`: `IAiPart { Key; RunAsync(context, input, culture, userId) }`), handler `ai.ask` in `PEMS.Web/Definitions/` (new file `AiActions.cs`, registered in `EngineRegistrations.Platform.cs`).
JSON: `{ "kind": "handler", "handler": "ai.ask", "parameters": { "part": "grounded-answer", "context": { "recordType": "help.article", "match": { "code": "articleCode" }, "fields": ["title", "summary", "content"], "where": { "is-published": true } }, "question": "question", "maxQuestion": 1000, "prompt": { "fa": "...", "en": "..." }, "empty": { "fa": "...", "en": "..." }, "answer": { "title": {..}, "label": {..}, "note": {..}, "backLabel": {..}, "back": "/p/help-article-view?code={articleCode}" } } }`
The named part `grounded-answer` answers a question only from the given record text (model, temperature and limits are settings data, not code). The context row is read under the model's read right and row access.
Rules: `HelpAiExplainerService.cs` (whole file, 103 lines: prompt wording, language, the no-article case, the failure text, audit/usage record with the user id) and `HelpPages.cs` AskAsync (empty question -> "Write a question."; the answer texts are English only today: fa texts are added, LISTED; back link to the article or `/p/help`).
Spec tests: part registry; empty question; missing/hidden article; prompt built from the fields; failure answer; with a fake AI client.
Used by: Help Ask.

### P24. One record as a JSON object for a client (page context)  [size M]  used by: Help
Extends: `RecordData.cs`: new provider `record-object` (`IDataSourceProvider`), served by the existing file/JSON endpoint that `operation-file` uses (`/x/{key}`), registered in `EngineRegistrations.Model.cs`.
JSON: `{ "kind": "provider", "provider": "record-object", "parameters": { "recordType": "help.article", "where": { "help-key": "param:key", "is-published": true }, "sort": [ { "first": { "article-type": "Page" } }, "display-order" ],
  "fields": { "code": "code", "title": "title", "summary": "summary", "content": "content" }, "add": { "url": "/Help/Article?code={code|url}", "languageCode": "$language" },
  "lists": { "related": { "linkedFrom": "related", "where": { "is-published": true }, "fields": { "code": "code", "title": "title" } } }, "flags": { "hasVisual": { "recordType": "help.visual", "parent": "article", "where": { "is-published": true } } },
  "found": "found", "blank": { "key": "param:key" } } }`
Answers ONE JSON object: `{ "found": false }` when the parameter is blank or no row matches, else `found: true`, the mapped fields (language twin applied), the `add` texts, each `lists` entry as an array and each `flags` entry as a bool. The property names are exactly the client's (`HelpContextAnswer`: found, code, title, summary, content, languageCode, related[{code,title}], url, hasVisual: the builder copies the record's JSON names from `PEMS.Application` and the drawer's JS).
Rules: `HelpPages.cs` ContextAsync and `HelpService.GetArticleByContextAsync` (`:95-110`: published, type `Page` first, then display order; related only published). Gate: the model's read right (Help is open to every signed-in user today: `access.everyone: ["read"]`).
Spec tests: blank key; not found; sort preference; lists and flags; names and casing of the JSON.
Used by: Help Context (`/x/help-context`).

---------------------------------------------------------------------------------------------------

## Out of scope for this wave (they convert with their own modules)
- The VDR outgoing letter of ReturnToVendor (`VdrWorkflowService.cs:200-225`, `ILetterService`, numbering/register/confidentiality of Correspondence): converts with Correspondence (vdr E4).
- Hold / release hold (`IDocumentHoldService`) and comments, pins, comment actions (`IDocumentCommentService`): Documents services (vdr E5, E6). Vdr operations Hold, ReleaseHold, SetCommentAction, AddPin, Comments, Preview/Pins, VdrFiles.AddComment/RecordCommentResponse stay.
- FTP upload of a submission file (`VdrFiles.UploadToFtp`, Functions/Documents/DocumentFile.cs): outside service, with Documents (vdr E8).
- The VDR Excel import (`VDRImportService`, core.vdr-import, core.vdr-import-review): Imports (vdr E10).
- The VDR report service (`VDRReportService`, core.report-vdr, executive dashboard): Workspace; converted in wave 2f (E6, see "Wave 2f, report and dashboard parts" below), the service is deleted.
- VdrItemSearchProvider (Functions/Workspace): becomes the model's `search` section when Workspace search converts; the Vdr builder adds `search` to vdr.item and leaves the provider.

## Open points the module builders must know (not engine parts)
1. Vdr ReturnToVendor has three writes: the flow step and the latest submission (convert now: P14, P18) and the outgoing letter (out of scope). Until Correspondence converts, the letter is the ONE remaining Vdr operation: keep a narrowed `VdrWorkflow.ReturnLetter` operation (only lines 200-225) called as the last step of the action, listed in the wave report as remaining C# with this reason. If the lock refuses it, it needs the owner's yes in chat (lock exceptions in chat).
2. Outside callers that must be moved to record reads before the services can be deleted: Tasks `PEMS.Web/Functions/Work/MeetingInspection.cs`, `Functions/Workspace/MyWork.cs`, `Navigation/NavigationBadges.cs`, `Program.cs` registrations; Vdr `Functions/Documents/DocumentPages.cs` (VdrList, VdrDashboard, VdrVendorsAtRisk, VdrStatuses, VdrExport), `Services/NumberingPageService.cs`, `Program.cs`. `RecordRanks.cs` and `EntityCatalogDefaults.cs` only mention TaskAccess in comments.
3. Help visuals and standards have ONE writer per table today (inventory): with P2 the model becomes the writer and SaveVisual/VisualSetPublished/DeleteVisual convert together in one commit (never half: one writer per table).
4. Entities a model adopts must be in the EntityCatalog (register through `EngineRegistrations.*.cs`, pitfall 5), without catalog write rights.
5. Step 2 wishes (one line each, not done): merge the entity grid and record grid read-time columns into one implementation; move `TaskItem.Status` text out (only the status lookup); move VDR status duplication (`Status` = `WorkflowStatus`) to one column; replace the P1 view with one table when Documents is redesigned; make `Comment` votes a standard choice list.

## Table: module operation -> parts -> definition kind

### Help (24 operations, all convert; C# to delete: Functions/Help 1064 lines + IHelp* interfaces + Help DTOs)
| Operation | Parts | Becomes |
|---|---|---|
| Articles (list, category filter, search 20 rows) | P3, P6, P8, P5 (`limit`) | model help.article: `sources` record grid (+ `search`) |
| Categories (label with published count) | P5 (`counts`, `labels`), P6 (twin) | model help.category: `sources` record grid + record-options |
| Article (by code) | P3, P6, P8 | model help.article: source |
| Related | P4 (`linkedFrom`), P3 | model help.article: source |
| AdminArticles | P3, P6, P8 | model help.article: `list` |
| ArticleOf (edit load) | P3, P4 | model help.article: `form` load |
| Visuals, VisualOf | P2, P15, P8 | model help.visual: `list`, `form` load |
| StandardMatrix, StandardOf | P2, P3 (titles through the article lookup, P6 `columns`), P14 | model help.standard: `list`, `form` load |
| History | P9 | model help.article: source `record-audit` (roles SystemAdmin) |
| WorkflowSourceOptions | P7 (`flow-options`) | module help: source |
| SaveArticle | P3, P4, P16, rules (exists) | model help.article: action `record.save` |
| ArticleSetPublished | exists (`record.update` with `set`) | model help.article: action |
| DeleteArticle | P12 | model help.article: action `record.delete` |
| SaveVisual | P2, P15, P16, P10 (`before`/`after`), rules | model help.visual: action `record.save` |
| VisualSetPublished, DeleteVisual | P2, P12 | model help.visual: actions |
| SaveStandard | P14, P16, P10 (`collapse`, `isUrl`), P3, P4 | model help.standard: action `action.steps` |
| StandardSetPublished | P14 (`record.read` + update of the article) | model help.standard: action |
| DeleteStandard | P12 (`lookup` cascade) | model help.standard: action |
| Context (`/x/help-context`) | P24, P4, P6 | model help.article: source `record-object` (route row kept) |
| Ask | P23 | model help.article: action `ai.ask` |
| CategoryOptions | - | dead, deleted |
No flow. Screens core.help, core.help-article-view, core.help-admin, core.help-visuals, core.help-standards, core.help-history become pages of their models (help.article, help.visual, help.standard); module help keeps menu, permissions, routes.

### Vdr (in scope: Functions/Vdr 790, VdrWorkflow operations 32, DTOs 213, Interfaces 62, VdrDocumentNumberingService 111, Helpers 109)
| Operation | Parts | Becomes |
|---|---|---|
| VdrItem.Create | P1, P16, defaults/compute (exists) | model vdr.item: action `record.create` |
| VdrItem.UpdateDetails | P1, P16, P10, P19, rules with `row` (P13) | model vdr.item: action `record.update` (equipment by tag: lookup by unique field + `sort` project first through `record.read`, P14) |
| VdrItem.Deactivate | P1, P19, rules (`counts` running review) | model vdr.item: action (reason required, audit text) |
| VdrDetail.Head | P1, P5, P6, P19 (flags) | model vdr.item: `detail` source |
| VdrDetail.Stages, History | exists (`model-workflow`), P18 | flow vdr.item + model source |
| VdrDetail.Review | P18 (vote lines) | model source `model-workflow` |
| VdrDetail.Submissions, Files | P2, P5, P10 (`addWorkingDays`, `now`), files (exists: `storage.attachments` or three file fields) | model vdr.submission: sources |
| VdrDetail.SubmissionOptions | P7 | model vdr.submission: record-options |
| VdrDetail.Letters | P8 (record source on correspondence.letter, read with VDR.View: `labelWith`-style read gate is NOT enough -> the builder keeps today's gate by a source `permission` VDR.View on a read-only adoption; if the letter model's own gate is narrower, LIST it) | screen source over correspondence.letter |
| VdrWorkflow.SubmitForReview | P4, P13 (submission row, unique revision), P14, P18, P1 | flow vdr.item transition `submit` (start) + action `action.steps` |
| VdrWorkflow.DisciplineRespond | P18 (`choices`) | flow vote |
| VdrWorkflow.LeadReview | P14, P2, flow (exists: 5 transitions AP/NC/AC/CO/RE or one with a `set-field`) | flow transition + action steps |
| VdrWorkflow.ReturnToVendor | P14, flow effects `set-field` (status by category) | flow transition + action steps; the letter stays (open point 1) |
| IVDRService.GetPagedAsync / GetAllMatchingAsync (DocumentPage.VdrList, VdrExport, Numbering.VdrSearch) | P1, P5, P6, P8 | model vdr.item: `list` + derived export (old route `VDR/Export` kept by a route row) |
| IVDRService.GetDashboardAsync (VdrDashboard, VdrVendorsAtRisk, VdrStatuses) | P1, P5, P8, record-aggregate (exists) + P10 | screen core.vdr (cross-model: items + submissions): sources |
| GenerateContractorNumber, GenerateVendorNumber | P11 | model vdr.item: actions `action.steps` + `record.number` |
| Flow cut-over of running `vdr-vendor-document-review` instances | P18 (`legacyRole`), EntityFlowCutover (exists) | flow vdr.item `legacy` block (count before/after recorded) |
| Hold, ReleaseHold, SetCommentAction, AddPin, Comments, Preview/Pins, file comment actions, FTP, import, report, search provider | - | out of scope (stay) |
| GetAllAsync, dashboard dead members, VdrUi tones, VdrFiles.Kinds/Selected | - | dead, deleted |
Models: vdr.item (VDRItem + base Document, P1), vdr.submission (VDRSubmission, P2). Flow: vdr.item (replaces vdr.vendor-document-review). Screen core.vdr stays a screen (dashboard joins two models); core.numbering-vdr stays a screen of Numbering using vdr.item actions.

### Tasks (61 operations + 5 named; C# to delete: Functions/Tasks 2028 lines, TaskManagerDtos 312, ITaskManagerService 72, rows 39, TaskAccess 108, TaskManagerUi 57; WorkSpace.cs entities stay until step 2)
Models (all adopt, P2 where the table lacks columns): tasks.work-space, tasks.member, tasks.status, tasks.transition, tasks.type, tasks.sprint, tasks.item, tasks.comment, tasks.link, tasks.watcher. Flows: tasks.item (P17), tasks.sprint (fixed statuses Planned/Active/Closed).
| Operation | Parts | Becomes |
|---|---|---|
| TaskManager.CreateItem, tasks.create-task | P11 (key), P13 (watchers seed, `next` rank), P17 (initial status), P19 (create gate), P21, P16, rules (type of the space, subtask needs parent, parent in the space and visible with no cycle: `RecordTrees` exists, sprint open, assignee eligible) | model tasks.item: action `action.steps` / `record.create` |
| TaskManager.UpdateItem | P19 (`edit`), P16, rules with `row` (P13) | model tasks.item: action `record.update` |
| TaskManager.Assign | P19 (`assign`), P13 (watcher upsert), P21 | model tasks.item: action steps |
| TaskManager.Transition, tasks.update-task-status | P17, P19, P21 | flow tasks.item + action `workflow.transition` (board: + `rank.reorder`, P14) |
| TaskManager.Archive | P19 (`archive`) | model tasks.item: action `record.toggle` |
| TaskManager.Rank, Reorder, SetSprint | exists (`rank.*`), P19 (named gate) | model tasks.item: rank field + actions |
| TaskManager.Bulk | P20 | model tasks.item: action `record.bulk` |
| TaskManager.Comment, DeleteComment | P19 (`comment`; author-only delete as `deny`), P13 (watcher), P21, P16 | model tasks.comment: actions |
| TaskManager.Watch | P13 (upsert with `remove`) | model tasks.watcher: action |
| TaskManager.AddLink, RemoveLink | P22, P19, P12 | model tasks.link: actions |
| TaskManager.SaveSpace | P13 (seed, seedPairs), P11 (sequence), P16, P10 (`matches`), deny SystemAdmin | model tasks.work-space: action `record.save` |
| TaskManager.AddMember, SetMember | P13 (upsert), deny SystemAdmin | model tasks.member: actions |
| TaskManager.AddStatus, EditStatus | P13 (`next`, rules with `row` and `counts`), deny SystemAdmin | model tasks.status: actions |
| TaskManager.SetTransition | P13 (upsert with `remove`), P12 | model tasks.transition: action |
| TaskManager.AddType, SetTypeActive | P13, P10, rules `counts` (last type) | model tasks.type: actions |
| TaskManager.CreateSprint, UpdateSprint | P19 (lead gate through the space), rules (dates) | model tasks.sprint: actions |
| TaskManager.StartSprint, CompleteSprint | P19, rules `counts` (one active sprint), effect `update-records` (exists: open items back to the backlog / next sprint) | flow tasks.sprint |
| TaskManagerPage.AllWork, BacklogItems, BoardCards, TaskSubtasks, tasks.action-items, tasks.follow-up | P5, P6, P8, P19 (row access + `gate` columns) | model tasks.item: `list` / sources |
| TaskManagerPage.TaskHead | P5, P6, P19 | model tasks.item: `detail` source |
| TaskManagerPage.TaskComments | P6, P8 | model tasks.comment: source |
| TaskManagerPage.TaskLinks | P22, P6 (`visibleAs`) | model tasks.link: source |
| TaskManagerPage.TaskHistory | P9 | model tasks.item: source `record-audit` (limit 200) |
| TaskManagerPage.Spaces, Head, AdminSpaces, AdminSpaceHead, BoardHead, BacklogHead | P5 (`counts`), P6, P8, P19 | model tasks.work-space: `list`, `detail` sources |
| TaskManagerPage.AdminMembers, AdminTypes, AdminStatuses, AdminTransitions | P6, P8 | models tasks.member / type / status / transition: sources (matrix component reads the two grids) |
| TaskManagerPage.BacklogSprints, BoardGroups | P5 (`counts`), P8, P17 (statuses of the space) | models tasks.sprint / tasks.status: sources |
| Option operations (TypeOptions, AllWorkTypeOptions, TaskTypeOptions, AssigneeOptions, AssigneeOptionsByKey, AllWorkAssigneeOptions, TaskAssigneeOptions, tasks.assignee-options, DepartmentOptions, SpaceOptions, SprintOptions, SprintOptionsByKey, FutureSprintOptions, StatusOptionsByKey, NewMemberOptions) | P7, P6, P8 | record-options / entity-options sources of the owning model |
| TaskManagerPage.TaskTransitionOptions | P17 (allowed targets) | flow tasks.item: source `model-workflow` |
Screens: core.task-board, core.task-backlog, core.task-manager, core.task-all-work stay screens only where they join item + sprint + status rows (board, backlog); task-details, task-admin, task-admin-space, task-actions, task-followup become pages of their models.

## Build batches (similar size)
- Batch A (storage and read): P1 L, P2 S, P3 M, P4 M, P5 L, P6 S, P7 M, P8 M, P9 S, P10 S, P11 M. Order: P2, P1, P3, P4, P8, P6, P5, P7, P9, P10, P11 (P5 needs P8 and P6; P4's where operator needs P8's operator switch).
- Batch B (write, flow, access): P16 S, P13 M, P12 S, P14 S, P15 S, P19 L, P17 L, P18 M, P21 S, P20 M, P22 S, P23 M, P24 M. Order as listed (P17 and P22 name gates of P19; P20 runs the actions the others make).
Each batch: one build through the lock, the spec tests of the touched classes with a `--filter`, registries of pitfall 18 in the same commit.

## Differences from today that cannot be avoided (LISTED, none silent)
1. P3: an en reader of a help article that has only a fa translation reads empty title/summary (today: the fa text). Expected 0 rows; the Help builder counts them.
2. P11: the Persian-only refusals of the VDR number generation get an English text for English readers.
3. P18 / Vdr flow: refusals of the review steps answer as normal refusals with the same text, not HTTP 500.
4. P23: the fixed English texts of the Ask answer ("Ask PEMS AI", "Answer", ...) get Persian texts.
5. P4: whether an audit row is written for link rows follows what one existing `HelpRelatedArticle` audit row shows (builder checks read-only).

---
## Batch A as built (P1..P11) - changes to the text above (builder of batch A, 2026-12-18)
Where this section and a part above differ, this section is what the engine does.

- **P1** The view is made by `ModelAdoptions.ViewSql`, executed in `RecordSchemaApplier.ApplyAsync` (not in `ModelSchemaPlanner`). `AdoptedTable.BaseColumns` says which columns live in the base table (no owner map). The single-column UPDATE sites are unchanged (SQL Server updates one base table through the view). A required base column that is not mapped is reported at start-up; the model still registers.
- **P2** The constants are `(SELECT CAST(1 AS bit))` and `(SELECT CAST(NULL AS datetime2))` (a plain CAST fails in ORDER BY, error 408). A toggle/deactivate on a model without is-active is a start-up problem (`RecordSchemaApplier.NotApplicable`) and a runtime refusal (`ModelAdoptions.NoActive`).
- **P3** A new side row fills its other required columns from a fresh entity instance. Its audit row uses the side row's own key. A side-row field is refused in: unique, numbering, rollup, rank, compute, filter, tree, unique rules.
- **P4** Link rows are not audited.
- **P5** A `"gate"` column is refused at the check (`not-available`): it needs P19 of batch B. `sortable: true` on a computed column is refused (no SQL form of an expression in record reads). `computed` inside the `where` of options/aggregate is not built. Count measures: count, sum, min, max, latest (no avg). A count's `where` takes `param:` values from the request. The `user` root has name, roles, id, employee, department, discipline. `limit` is `FROM (SELECT TOP (n) * ... ORDER BY default sort) AS [capped]`.
- **P6** A template `targetLabel` only on entity lookups (a model-target field has no targetLabel; a grid lookup `label` template works for a model target). A `{fa,en}` label only on grid lookups. `labelWith: model` covers any subset of the properties the field's `targetLabel` reads. `visibleAs` for an entity target is false when the reader may not read the entity (no entity row rule); no target gives true. A field takes `twin` (the other field of a pair).
- **P7** Entity-options `exclude` is one pair whose own side is the options' `value`, applied after the read (inside `limit`); a missing required param or unknown member gives no options; `exclude` together with a `notExists` in `where` is refused. `distinct` orders by the selected columns only. A row whose value equals a `first` value is dropped. `flow-options` takes no parameter: modules with exactly one published model flow (value `module|model`, label `module / model`), then the old workflow rows (`Module|Category`, `Module / Category (Name)`); old rows of a module that has a model flow are left out.
- **P8** The entity of an `exists` is resolved from a static EF model (`RecordWhere.UseModel`). Paths only in provider reads. `$now` is left to the existing code.
- **P9** Rows carry `id` = the record id. `also` names are matched with the record id as key (today's Help behaviour). Entity name pattern: letters, digits, dot, dash.
- **P10** The functions are also in the browser engine (`pems-expr.js`) with shared cases. `matches` uses ECMAScript regex (ASCII `\d`, `\w`), anchored, at most 200 characters, 100 ms (timeout code `limit-steps`). `hasPermission` needs a literal name and is answered from `ExpressionContext.Permissions` or `user.permissions`. `now()` uses the context clock.
- **P11**
  - `numbering` stays a TEXT (as today), not an object: `"numbering": "{field:work-space.key}-{counter:WorkItem:{field:work-space.key}}"`.
  - A pattern that ends with `{seq:N}` is today's pattern, unchanged (its `{field:x.y}` reads a model, `.id` any lookup). Any other pattern is a COMPOSED pattern (`PEMS.Application/Numbering/NumberTokens.cs`, engine `PEMS.Web/Definitions/RecordNumbers.cs`): fixed text (letters, digits, `- / . _ : |`), `{yyyy} {mm} {jyyyy} {jmm}`, `{id}`, `{field:path[:int]}`, `{tail:path:N:digits|upper}`, `{counter:Type:scope[:N]}`, `{code:matcher[:path|path..]}`. No `{seq:N}` in a composed pattern. At most 400 characters, 30 parts.
  - The counter is `INumberingService.GetNextValueAsync(Type, scope)` (there is no `GetNextSequenceAsync`): `Type` must be one the numbering service knows (WorkItem, VdrDocument, ...); the row is made when missing by the service itself. The scope holds fixed text, `{id}` and `{field:..}`. Today's VDR sequence part is 3 digits, so the VDR pattern is `{counter:VdrDocument:VDRItem:{id}:3}`.
  - `{code:matcher}` reads the own field named as the matcher; `{code:matcher:path}` another path; `path|path` (up to 4) takes the first that has a value (VDR: `{code:discipline:discipline.Code|discipline-code-raw}`). A code that no row fits refuses with a fa/en text.
  - A plain `{field:path}` that is empty refuses ("the number needs a value of ..."); `{field:path:int}` reads empty as 0; a tail of an empty text is N zeros.
  - `record.number`: the id is the posted `id` value (no `id` parameter). `require` is asked in its order before any counter is used, and may name a path the pattern does not read (a lookup that must be set, such as `mr`). Counter and write are one transaction (a refused number uses no counter value). `{id}` is refused in a model's own numbering pattern (a new record has no id yet).
  - A composed pattern on a model's numbered field is worked out in the save's numbering step, before the insert; an active admin numbering scheme for the model key still wins, as today.
  - The matchers are the module data `settings.codeMatchers` (wave 2g, below), one engine `CodeListMatcher` registered in `EngineRegistrations.Model.cs`; the classes per list (`NumberCodeMatchers.cs`, `DisciplineMatcher`, `DocumentTypeMatcher`, `VendorDocumentTypologyMatcher`) are deleted.

### Batch B as built (SCRUM-1250, engine builder; where the code differs from the text above, this section holds)
- P12 `record.delete`: `"cascade": [ { "links": f } | { "linksTo": f } | { "children": "<side entity of a P3 field>" } | { "recordType": "m.x", "parent": lookup } | { "lookup": name } ]`, `"missing": "ok"`. `children` names the side ENTITY of a P3 field (not the field). Rows of a child model are deleted through the engine and refused when themselves in use. Not allowed with `deactivate`.
- P13 `record.save` upsert: `key: [fields]`, `onExisting: update|keep|refuse`, `existsMessage`, `remove`: an EXPRESSION over root `values` (e.g. `values.allowed == 'false'`), the delete goes through `record.delete` (needs the delete right; `missing: ok`). `record.create`: `seed: [ { recordType, parent, as, values } ]` (`"seed:<as>"` refers to an earlier seeded row) and `seedPairs: { recordType, parent, of: [as...], from, to }` (every ordered pair); seeded rows are written under the create right of the parent, in the create's transaction.
- P14 `action.steps`: a step takes `"when"` (expression, roots `values` and `steps`; `steps.<name>.<key>`; one that cannot be worked out skips the step). `record.update` returns the saved row's readable fields. New handler `record.read` (`recordType`, `match: { field: postedName }`, `where`, `order`, `desc`; posted `id` without match).
- P15 field `codec` (`node-edge-lines` registered as IFieldCodec), P16 `normalize`, `sanitize`, `clampToRange`, `next`: as specified.
- P19 gates: model `access.gates` / `access.conditions` (flat `gates`, `conditions`); a gate is `{ permission?, where?, anyOf?: [ "condition" | { "on": lookup, "gate": name } ], message? }`; actions take `"gate": "name"` (create: the gate over the posted values); `rank.reorder` takes `"gate": "name"`; a grid computed column `{ "name", "gate" }` answers the gate per row (P5). A fixed-flow transition does not take `gate` (only the rows part of P17 does): step 2 wish.
- P20 `record.bulk`: `ids`, `max`, `choose`, `actions: { posted value: action key }`, `pass: { inner name: posted name }`, `result` (`{done} {failed} {failedLabels}`), `unknown`. Each row runs the named action through the action executor (app `core`) in its own scope; `id` cannot be passed.
- P21 notify: `to: [ { employee: field } | { members: { model, match, employee, where } } | { roles: [...] } ]`, `exceptActor`, `when` (roots `row` = before, `values` = after), `title`, `link`. On a record action: `"after": [ notify effects ]` (only kind notify, title required). A flow notify with the new inputs reads the record after the step.
- P22: unique rule `"symmetric": true` on exactly two fields (asked both ways round); grid `"other": { "name", "of": [lookupA, lookupB], "self": "param:id" }` adds the columns `<name>` (a lookup of the same target, usable by `lookups`) and `direction` (`out` / `in`); a gate on the looked-up row is `anyOf: [ { "on": lookup, "gate": name } ]`.
- P23: the handler key is `answer.ask` (NOT `ai.ask`: `ai.` is a module key and the module-code guard refuses a module-named handler). Part `grounded-answer` (PEMS.AI `IAiPart`, `GroundedAnswerPart`). Parameters: `part`, `question`, `maxQuestion`, `context: { recordType, match: { field: postedName }, where, text ("{field}" slots, tags stripped), missing, none }`, `prompt` (with `{context}`, `{question}`, `{language}`), `temperature`, `maxTokens`, `empty`, `noAnswer`, `failure` (`{detail}`), `answer: { title, label, note, backLabel, back, backNone }`. The answer is shown as the action's revealed value. One record is the context (the model's own fields: a P3 side field gives a translation per language).
- P24 provider `record-object` (data source, served by `/x/{key}`): `recordType`, `require: [param names]` (instead of `blank`), `where`, `sort` (field, `-field`, `{ first: { field: value } }`), `fields: { jsonName: field }`, `add: { jsonName: "text {field} {field|url}" | "$language" }`, `lists: { name: { linkedFrom: P4 field, where, fields, limit } }`, `flags: { name: { recordType, parent, where } }`, `found: jsonName`.
- P17 flow `rows`: as specified, with these details: statuses take optional `active`, `order`, `final`; status slug `s<id>`, transition slug `s<from>-s<to>` titled as its target; `workflow.transition` takes `to` (a status row id; `s<id>` and `s<from>-s<to>` also work) when no `transition` is posted; `mirror.values` keys are compared without case; a step needs only the rows' `gate` (no role or permission of the fixed part); a flow with rows has no vote, responsible, timers or legacy; a scoped record gets no task; create picks the first active `initial` row (refusal "The scope has no active initial status."); a plain update of `rows.field` is refused as a status change; the comment limit is the flow's 4000 (the old 2000 of Tasks is a field rule of the form).
- P18: NOT built (see the builder's report).

### Wave 2b as built (SCRUM-1250, last part; G1 to G8; spec tests `PEMS.Tests/Definitions/EngineGapsWave2bTests.cs`)
- **G1 (= P18)** vote `participants: { "each": field, "voters": { "entity", "match", "active"? }, "title": { "entity", "label" }?, "legacyRole": "Discipline:{value}"? }`, vote `empty: "approve"|"refuse"`, vote `choices: [approve, comment, reject]`. `each` is a field of the record read as a comma list (a P4 link list does); one pending vote `each:{value}` per value on entry. An actor may cast the line of the value that equals the `match` property of the employee of the actor (an active one when `active` is named; read live, not at open time). `empty: approve` takes the approve step at once on an empty list (as an auto-skip with history row); default refuses. `choices`: the approve step with a posted `decision=comment` records `Comment` (counts as a response that does not reject, the old Decide rule); a posted decision outside the choices, or one that does not fit the step, is refused. Provider `model-workflow` has the part `votes` (`/d/m.x.workflow?f.id=..&f.part=votes`): rows `value`, `title` (label of the title entity row with that key), `status`, `by`, `at` of the lines of the newest task of the flow's first vote status (open or closed, as the old review list kept them). Cut-over: `legacyRole` maps an old line of role `Discipline:12` to `each:12`. The entity and its properties are read through the database model; an unknown one gives no voter (fail closed). Definition checks: shape, `each` is a field of the model.
- **G2** a transition of a fixed flow takes `"gate": "<gate of the model's access>"`: asked in `ModelFlows.CheckAsync` after the role/permission part (so a flow with `access` open to all steps is gate-only), the same code for the screen and the move; refusal text is the gate's message. Checked: the gate exists in the model.
- **G3** row access rule `{ "roles"|"permission"|"everyone", "from": "<lookup>" }` (alone or with a `where`, both hold): the rows whose lookup points to a row the user may see by the target model's own row access (one level; the target is bound with the type; unbound: no row). Checked: `from` is a lookup to another model.
- **G4** `update-records` `match` value `"param:name"`: the target row field equals the value the step's request posted under `name` (converted to the field; none or not fitting: no row). `id` may be the matched field.
- **G5** record grid `"searchParam": "q"` (the grid search text is that request parameter when the grid's own search is empty) and `search` entries `"lookup.Property"` (a property of the entity row, or a text field of the model row, the lookup points to; read with the target's rights).
- **G6** where key `"$expr": "<expression over row>"` (all record wheres: grids, options, aggregates, a measure's `where`, gates): the expression of a computed column, run in the database. `ExpressionCompiler` `CompiledExpression.ToSql` translates the subset: literals, null, `row['f']`/`row.f`, not, minus, and, or, ==, !=, < <= > >=, + - * /, ?:, if, coalesce, today, now, isEmpty, len, lower, upper, abs, year, month, day, addDays; anything else is refused at the definition check (`not-translatable`). A grid computed column itself is still worked out after the read (so it is not sortable); `$expr` repeats its text in the where, there is no reference by column name.
- **G7** record grid `"rowsFrom": { "columns": [fields], "name": "column", "value": "value", "skipEmpty": false }`: each record row becomes one row per column with `name` (the field) and `value`; page and total count record rows.
- **G8** record grid `fields` entries may be `{ "name": "helper", "hidden": true }` (also for any field list read by `EntityJson.Names`): read for lookups, aliases, computed columns and `rowsFrom`, removed from the rows before they are sent.

- **update-records `set` from a posted value (wave 2b, tasks sprints)**: a `set` value of an update-records effect (and of create-record `values`) may be `"param:name"`: the value the step's request posted under `name` (blank = none, a value that does not fit the field refuses). Used by a sprint's completion to move the unfinished tasks to the posted sprint. A flow step reads the row under the row access of the type bound to the user (`from` and grants work for a flow step too).

### Tasks (SCRUM-1250, hamid; spec tests `PEMS.Tests/Definitions/TasksInputsWave2Tests.cs`)
- Rule `"missing": true` (with `lookups`): the rule holds when a named lookup field has a value but its row is not there (a typo of an id is a refusal, not a database error); the `when` is not read (use `"true"`). Without it a missing row still does not apply the rule.
- Create gate branch `{ "blank": "field" }` inside `values` / `$or`: holds when the posted value of the field is empty (a record without the scope the other branches name, like a personal task).
- Step value sources `context:employeeId` and `context:userId` in `action.steps` `values`: the signed-in user's employee id / user id (a key of a `record.save` that is the actor).
- Membership `exists` with a user word in its `where` (`$userEmployee`, `$userId`, `$userDepartment`) needs no `user` field: the member row is picked by the user's own value (a space whose owner department is the user's).
- Field default `$userId` (a number or lookup field takes the user id); `access.everyone` may list `delete` (the delete permission is then not asked).
- `record.update` `version` (the posted name of the row version the page was built on) and `stale` (the refusal text of a changed row); `rank.set-scope` reads a posted `0` as none; `record.bulk` needs no `recordType`.
- Flow effect `{ "kind": "resolve-notifications", "types": [...] }` and `set-field` value `"param:name"` (the posted value, blank = unchanged); flow `rows` takes `notify` (notify effects after a move) and `resolve` (related types whose notifications are resolved when the move closes the record).
- Flow container section `rows` (the P17 rows part sits in the flow file as its own section, beside `statuses` and `transitions`).
- **Wave 2b, Vdr (SCRUM-1250, hamid)**: record grid `rowsFrom.with` = `{ "fileName": ["mainName", "commentName", "replyName"] }` (one read column per `columns` entry; each new row carries the one at its own position under the given name: a lookup name, count or computed column of the record row; this is how the Files list of a submission names its three files). `file.export` `dateSeparator` (`-` default, or `_`) = the character between the file name and its date (VDR keeps `VDR_20261219.xlsx`). Grid `searchParam` reads the plain request parameter (`?search=`), not `f.search`.
- **Wave 2c, Tasks (SCRUM-1250, hamid)**: record grid `inactiveParam` (a request parameter; unless it is `true` the grid reads active rows only, so an archive toggle needs no or-group) and `versionAs` (a column with the hex row version of each row, for a board that posts it back; needs `row-version` mapped in the model's `storage.adopt.system`).
- Where entry `{ "byParam": "name", "map": { value: condition }, "other": condition, "missing": condition }` (top level only, not in `$or`): the condition of the field is chosen by the request parameter `name`; blank gives `missing` (default none), a mapped value its condition (a plain value, an operator form or `$userEmployee`), else `other` (default equals the value).
- Record grid `counts` `on` (the child's parent lookup matches this own field instead of the row id) and measure `list` (the child values of `field`, comma separated, ordered; `order` allowed): the allowed targets of a board card come from the transitions of its own status.
- Data source provider `transition-options` (`recordType`; query `f.id`): the moves a record may make now as options; value is the target status id for a rows flow, else the step name; label the target status.
- Record grid `searchParam`: the url filter `f.{name}` of the search parameter is the search text and no column filter (it was refused as an unknown filter); `exists` / `notExists` `where` and `match` read a member column that is an expression (an adopted status stored under another name) as it is.
- Code outside the engine reads a data source and runs an action through `IDefinedReads` (`RowsAsync<T>` binds a row to a record by its constructor's names, `CountAsync`, `RunAsync`), as the signed-in user with the rights, row scope and refusals of the definition; a module keeps no service for what a definition says (sidebar count, a meeting's tasks, a new task from a meeting).

### Wave 2c as built (SCRUM-1250, hamid; Vdr leftovers; spec tests `PEMS.Tests/Definitions/EngineGapsWave2cTests.cs`)
- **addWorkingDays in SQL**: the expression subset of `$expr` (G6) and `exists.expr` also has `addWorkingDays(date, n[, 'day'])`; the day off is a fixed day name (default friday), the count may be any number expression (negative gives null). Worked out as full weeks of six working days plus the rest from the position of the day off, the same dates as `WorkingDayCalculator` (spec test compares 21 start days x 41 counts).
- **`exists` / `notExists` `expr`**: `"expr": "<expression over the member row>"` (columns of the member model or entity by slug or property name, the SQL subset) is one more condition of the member row. Checked at the definition: it must compile and have a SQL form.
- **`with` (child pick) of `record-aggregate`**: `"with": { "alias": { "model", "match": { childField: ownField }, "pick": "min"|"max", "order": field, "field": field } }` is one value of a child row (the first or last by `order`), read as a sub-select; the child is read as an `exists` reads its member (not under the child's row access). An alias may be named wherever a measure names a date field of the row.
- **measure `days`**: `{ "name", "fn": "sum|avg|min|max", "days": { "from": dateField|alias, "to": dateField|alias } }`: the days (with the fraction) from one date to the other, worked out by the database; rows where either is empty are left out.
- **measure `countDistinct`**: `{ "fn": "countDistinct", "field": f }`: the number of different non-empty values of any field (not only a number field).
- **aggregate `sort` and `limit`**: `"sort": ["-overdue", "name"]` is the order when the request asks for none (group or measure names, `-` descending), `"limit": n` keeps the first n groups after the sort.
- **entity write `permission`**: `entity.create|update|delete|toggle` takes `"permission": "Module.Edit"`: this permission stands for the entity's own write roles and write permission in this step (a step of another module's form, e.g. the codes a numbering form writes on the vendor and the project under VDR.Edit). Row scope and the other checks stay.
- Vdr: dashboard and vendors at risk are the sources `vdr-dashboard` and `vdr-vendors-at-risk` of `vdr.item`; the two numbering generators are the module actions `numbering-vdr-official` / `numbering-vdr-vendor` (steps: read the item, entity.update of Vendor / Project by `when` (blank = untouched), record.update of the item code, record.number); `VdrDocumentNumberingService`, `IVdrDocumentNumberingService`, `GenerateContractorNumber`, `GenerateVendorNumber`, `VdrDashboard`, `VdrVendorsAtRisk`, `GetDashboardAsync` are deleted.

## Wave 2d as built (builder a, vdr.item review flow, 2026-12-20)
- **Flow effect expressions read `posted`.** The `values` of `create-record` and the `set` expressions of `update-records` may read `posted.<name>`: the text the step's request posted (none = empty), next to `record` and `user`. `ValueRoots` in `SlugWorkflowShape`; `ModelWorkflowRuntime.Worked`.
- **`update-records` `first`:** `"first": { "order": "<field of the matched model>", "desc": true }` changes only the first matched row in that order (the id breaks a tie). Without it every matched row changes, as before. VDR: the latest submission (highest revision) takes the review category / the reply sheet.
- **`create-record` `lookups`:** `"lookups": [ { "name": "vendorName", "field": "vendor", "label": "Name" } ]` (1 to 5) makes the label of the row a lookup field of the record points to readable as `record.vendorName` in the `values`. VDR: the receiver of the outgoing letter is the vendor's name.
- Spec tests: `PEMS.Tests/Definitions/VdrReviewFlowInputsTests.cs`.
- Storage of the six steps: column `VDRItems.ReviewStep` (EF migration `Scrum1250VdrReviewStep`, which also maps a running instance's stage, else `Closed` / `PendingResubmission`, else `planned`); model field `review-step` (status), link-list field `review-disciplines` (`DocumentIdcReferral`, defaults `Status = 'Pending'`, `CreatedDate = GETDATE()` in the database as the link list writes the key and the value only).

### Wave 2d, Vdr rest (SCRUM-1250, hamid, builder b; spec tests `PEMS.Tests/Definitions/VdrInputsWave2dTests.cs`)
- **`file.upload` returns `extension`** (the extension of the stored name, with the dot; empty when no file came): the step after it writes a file row (`vdr.file`, the model that adopts DocumentAttachments) with it.
- **`file.ftp`** (handler, `FtpUploadAction` in `FileActions.cs`): sends the posted file of the form field `field` to the FTP server the platform is configured with (`IFtpUploadService`, the `Ftp` settings), after the same upload checks as `file.upload` (`profile`, `maxFileMb`); the remote folder is the step value `folder`; returns `remotePath` and `fileName`; `required` (refuse without a file), `failed` ({ fa, en }: the refusal when the server is not set up or refuses). No file and not required: nothing is sent. No module key, no table: Vdr makes the folder in an earlier step (`record.number` into the item's folder field, pattern `{field:project.ProjectCode}/{field:vendor.Name}/{field:document-number}`) and writes the returned path on the submission.
- **Models on shared tables (adoption, no engine change)**: `vdr.comment` (DocumentComments: add, reply, action status, pin, the two sources `vdr-comments` and `vdr-pins`), `vdr.hold-cycle` (DocumentHolds: one row per cycle), `vdr.file` (DocumentAttachments: the stored file the upload steps write). `vdr.submission` is writable (the file and FTP actions) and `vdr.item` has the hold and release actions and the FTP folder. The catalog got `DocumentComment` and `DocumentHold` (admin read, the models are the writers).
- Date stamps of these actions are field `formula`s over the saved row (`ReleaseDate`, `ResponseDate`, `ClosedDate`, `FtpUploadedDate`): the date of the first save that fills the matching text, date only.

- **Rule count over an entity (wave 2d, Tasks)**: a `counts` entry of a model rule may name `"entity": "Employee"` instead of `recordType`: `match` is entity property to a field of this record, `where` is entity property to a plain value or to `"lookups.name.field"` (a field of a row the rule's `lookups` found; empty or not found counts 0). Tasks uses it for the assignee gate (an active employee who is a member of the space or in its owner department): a refusal on the field, not a database error.
- **Create gate anyOf { on, gate } (wave 2d, Tasks)**: a create gate (no row yet) may name `anyOf` entries `{ "on": lookup, "gate": name }`: the row the posted lookup value points to must pass that gate of its model (alone, or together with `values`). Tasks: the link `add` gate is the `edit` gate of the source task (involved or space lead), as the old service.

### Wave 2e, Vdr services (SCRUM-1250, hamid; spec tests `PEMS.Tests/Definitions/VdrServicesGoneShippedTests.cs`)
- **Model `search.fields` and `search.subLabel` take `lookup.property`** (`"vendor.Name"`): the property of the row a lookup field points to (an entity property, or a text field of a model the reader may read) is searched, and shown in the sub-label, as a record grid's `search` already did. The SQL of the property is the one of the grid (`RecordGridProvider.SearchViaSqlAsync`, now shared). The check at load: the part before the dot is a lookup field of the model.
- **Model `search.weights`**: one number above 0 (up to 10) per entry of `fields`, same order. With it the score of a hit is the best of the weighted matches of those fields (`SearchScoring.ComputeWeightedScore`), so a document number outranks a vendor name; without it the score comes from the label and the sub-label as before. Checked at load (count and range).
- **Step `record.measure`** (`RecordMeasure.cs`): `{ "measures": [ { "name", "recordType", "where" } ] }` (1 to 12): counts the rows each `where` keeps (the P8 grammar: operators, `$now`, `exists` / `notExists`, `param:name`) and returns each count as `step:{as}.{name}`. `param:name` is a value the step was given by `values` or the post; a missing one counts 0. It reads no row to the user: the right is that of the write step the action also runs. User: the vendor risk action (`vendor-recalculate-risk`: five counts, then `entity.update` of the vendor with `compute` transforms for the score, the level and the date; the formula and the level bands are the expressions of the definition). The entity catalog lets that action write `RiskLevel`, `RiskScore`, `RiskAssessedDate` of the vendor (`Vendors.Edit`).
- **Existing inputs only**: the related letters of an item (`vdr-letters`) are a record grid over `correspondence.letter` (`where` `related-document` = `param:id`, `allRows`, source `permission` `VDR.View`, `sort` `-letter-date`).
- **Not done (listed)**: the item search has no full-text `CONTAINS` path and no "500 newest" fuzzy pool (the search is `LIKE` over the fields), and it applies the model's row access (`VDR.View`) where the old provider was open to every signed-in user.

### Wave 2e, Tasks platform leftovers (SCRUM-1250, hamid)
- **Menu item `badge`: `source:<data-source slug>`** (`NavigationBadges.SourcePrefix`): the sidebar counts the published data source for the signed-in user (`IDefinedReads.CountAsync`, the `count` column of the first row); the source states its own permission and filters, the slug is a plain slug (`^[a-z0-9][a-z0-9-]{0,50}$`). The closed badge list keeps only platform badges. Used by: the menu section of module `tasks` (`proj.tasks`, source `task-open-count`).
- **KPI tile bound to any source**: a screen tile may bind `/d/<slug>` of a source of another screen (`map: { value: "count" }`), so a summary operation carries no module count. Used by: `core.my-work` tile `kpi-action-items` (source `task-open-count`); `MyWork.Summary` has no open-items field any more.
- **Counter `{counter:<type>:<scope>}` made on first use** (`NumberingService.GetNextValueAsync`): a counter type that has no entry in the numbering defaults gets its row in the counters table on first use (prefix = type), so a definition names a new counter with no C# entry. Used by: `record.number` of module `tasks` (`WorkItem` per space key).
- **Menu entries of a module in the module**: the sidebar items of a module under a section the product registry owns are items of the module's `menu` block with their own `key` and `parent` (module `tasks`: `proj.tasks`, `proj.taskmanager` under `sec.projctrl`; the module's own section is `hidden`).

### Wave 2e, Help leftovers (SCRUM-1250, hamid; spec tests `PEMS.Tests/Definitions/HelpShippedTests.cs`, `PEMS.UI.Tests/ContextComponentTests.cs`)
- **Model `search.label` and `search.subLabel` take one field per language**: `"label": { "fa": "title-fa", "en": "title" }` (also `subLabel`): a hit shows the field of the reader's language (a model with one column per language). Used by: `help.article`.
- **Model `search.icon`**: a bootstrap-icons class (`bi-...`) shown beside the hits of that model in the command palette (`GlobalSearchResultItemDto.Icon`, else the icon of the group). Used by: `help.article`.
- **Model `search.url` takes `{field}` and `{field|url}`** besides `{id}` (the same slots as record-object `add`): the text of that field of the row, escaped for an address with `|url`; a slot must name a field of the model. Used by: `help.article` (`/p/help-article-view?code={code|url}`). The article search also uses the existing `weights`, `where` and the model's `rowAccess`.
- **Page member `context`**: a key (up to 100 characters); the page host puts it in `ViewData["ContextKey"]` and the layout shows the topbar context button (`<pems-context-button>`), which opens the context drawer (`<pems-context-drawer context-url article-url index-url>`, `{code}` in `article-url`). The two components replace the module-named help button and help drawer (registry keys `context-button`, `context-drawer`; script `shared-context-drawer.js`; templates `context-*`). Used by: page `departments` (`"context": "Departments.Index"`).
- **Menu and routes in the module**: the administration menu entry `admin.help` and the six old Help addresses are the `menu` and `routes` sections of the module `help` (no engine change).
- **Not done in 2e**: done in wave 2f (next section).

### Wave 2f, staged import parts for the VDR register (SCRUM-1250, hamid; spec tests `PEMS.Tests/Definitions/StagedImportGroupsTests.cs`; used by: action `vdr-import-stage` of model `vdr.item`)
All are optional properties of the `record.import.stage` profile (the parameters of the stage action); without them the engine does what it did. No module, table or model name is in the engine.
- **`groups`** (`StagedImportGroups.cs`): repeated column blocks of one data row become child rows. `{ name: { recordType, link, replace, start: { header, match: starts-with|equals|contains, skip }, lead, fields: [ { field, type: text|date|int, header: { is, startsWith, contains, all, not }, normalize, also } ], emptyWhen, indexField, fallback, unique: { field, prefer }, lookups, links, lenient } }`. A block starts at each column whose normalised header (spaces, dots, dashes, underscores out, lower case) matches `start`; the first `skip` matches are not blocks; a block ends before the next start. In a block each column goes to the first still-free field whose `header` rule matches, in the order of `fields`. `lead`: the field of the row that reads the column just before the first block. `emptyWhen`: a block whose listed fields are all empty is dropped. `indexField`: the field that takes the block position when empty. `fallback`: field to field copy when empty. `unique`: blocks of one `field` value merge, keeping the one with most of `prefer` filled. The child rows travel in the staged row (`payloadJson.$groups`) and the commit writes them through the same write path as a form (`RecordWrites.CreateRowAsync`), linked by `link`; `replace: true` deletes the old child rows of an updated row first.
- **`links`** (in a group): `{ entity, when, unique, values }` makes one row of a catalog entity per child row (for example the link between a transmittal and a document), only when the `when` field has a value and no row holds the `unique` properties' values; `values` are templates over the child row and the parent (`{field}`, `{parent.id}`, `{field:00}`, `{now}`).
- **Lookup `missing: create`** with `create: { requires, values }`, **`whenBlank`**, **`scope`**, **`else: first`**, match way **`loose`**: a lookup to a platform entity (`entity:Name`) is resolved at stage by the entity's catalog Readable properties (`code`, `name`, `aliases`, `parent` name entity properties; `scope` is entity property to a field of the row, so a match is inside a project). No hit with `create` keeps the text; the commit finds or creates the row once for the whole file (`StagedImportEntities.cs`), inside the commit transaction, in the order the lookups are declared, and sets only Writable properties of the catalog. `whenBlank` is the text used when the cell is empty (a warning). `else: first` takes the first active row when there is no text or no hit. `loose`: the text starts with the code or holds / is held by the name.
- **`derive`** (list): fields worked out at stage from the child rows or other fields. `{ field, group, from, pick: latest|last-filled, order, keep, ifGroup }`, `{ field, from, cases: { text: result }, blank, else }`, `{ field, copy }`. They are in the row's payload, so an update writes them.
- **`lenient`** (list of fields; also in a group): a value that does not fit the field becomes a warning and the field is left empty, not an error.
- **`values` key `"*"`**: the new text of every text that no other key names. **`sheets.prefer`**: in mode `first`, a sheet whose name holds one of the words is read before the first sheet. **Normalizer `trim-end:<chars>`**.
- **Rights decision**: the stage runs with `permissions.stage` and reads catalog entities only through their Readable properties; the commit runs with `permissions.commit` and creates catalog entities only through their Writable properties (Vendor, PurchaseOrder, MaterialRequisition, Transmittal, TransmittalItem got Writable for this; none has a create permission, so no generic form can write them). The old import did the same under VDR.Create (stage) and VDR.Approve (commit).
- **Vendor ambiguity** moved from the commit to the stage: two active vendors of one name (case and spaces ignored) make the row Ambiguous (error) at stage, so the review shows it before anything is written.
- **Not done (listed)**: staged batches of the old service left in status Staged are not converted (they hold names, not platform keys); the document class is not checked against 1, 2, 3 any more; the MDR import still runs on its own service (it shares the transmittal helper, not the staged tables).

### Wave 2f, report and dashboard parts (SCRUM-1250, E6, hamid; spec tests `PEMS.Tests/Definitions/VdrReportShippedTests.cs`)
No module, table or model name is in the engine or the frontend. Each input is used by a shipped definition.
- **`bucket: "month"` and `months: n` on `record-aggregate`** (the entity aggregate already had them, now the same words on a model): the one `groupBy` field must be a date; its group value is the month (`yyyy-MM`), rows without a date are left out, and with `months` only the last n months up to the current one are kept, each present (a month without rows counts 0, other functions null), oldest first. Checked at the definition (`/bucket`: only `"month"`, exactly one group field; `/months`: 1 to 120 and needs `bucket`) and at the read (the field is a date). Derived measures (share, ratio, expr) are worked out over the filled months. Used by: source `report-vdr-chart-submissions-by-month` of `core.report-vdr`.
- **Parent-filtered aggregates need no new input**: the path where of P8 (`"vdr-item.project": "param:projectId?"`, `"vdr-item.created-at": { "gte": "param:fromDate?", "lte": "param:toDate?" }`) filters the rows of a child model by the row its lookup points to, so a child count follows the parent's filters. Used by: `report-vdr-submission-totals`, `report-vdr-chart-submissions-by-month`, `report-vdr-chart-by-review-category`.
- **Island value `sections`** (screen `core.executive-dashboard`, script-island `values.sections`, JSON text; read by `frontend/dashboards`): the dashboard sections a definition declares, each `{ key, title, subtitle, defaultLabel, showWhen, totals: [ { source, fields: { number: column } } ], series: { source, label, value, labelPrefix }, attention: [ { key, severity, number } ], stats: [ { label, number } ] }`. The frontend asks `/d/{source}?f.projectId=` for each source (the user's own rights: a section whose source is refused is left out, a failed one is named in the unavailable note), shows a donut card (`SectionCard`), adds the attention rows to the server's list in the same order (severity, then count) and the stats to the side card. The texts are `Exec_*` keys of the same island. Used by: section `Vdr`.
- **Home widget as a data source**: a widget key the home code does not know reads the count of the data source `widget-<key in lower case>` (`IDefinedReads.CountAsync`, the column `count`); no source, 0 as before. Used by: `widget-vdrsummary` of model `vdr.item`.
- **Access note**: the report sources are read with the model's row access (rule `VDR.View`) and carry `permission: VDR.View`; before, the report operation had no permission of its own. A user without `VDR.View` now gets the refusal of the source instead of the numbers.
- **Not done (listed)**: `HomeFunctions.Widgets` and `UserDashboardService.Catalog` still list the widget keys of the other modules; the catalog row `VDRSummary` stays because saved user layouts hold the key.

## Wave 2f (E0): a model adopts a table by name

- **`adopt.table`** (`storage.adopt`): `{ "entity": "WorkSpace" (the audit label only), "table": { "name": "WorkSpaces", "key": "WorkSpaceId", "schema": "dbo" }, "columns": { "key": "Key" }, "system": { ... }, "write": true }`. No CLR entity, no catalog row, no EF configuration or DbSet is needed: the table, the key and every column are the definition's own plain identifiers (letters, digits, underscore; checked at the definition and again before they are bracketed, never free SQL) and the field types are the model's. A column map keeps the same shapes as the entity form (`values`, `id`/`type` references, side-row `child` and `links`; the side tables still resolve by the EF entity name, so a field stored in a side row needs that entity in the model). Every shipped record path reads it through `RecordSql` as before (`ModelAdoptions.RegisterTable`).
- **Table-per-type**: `"table": { "name": "VDRItems", "key": "DocumentId", "base": { "name": "Documents", "key": "DocumentId", "columns": [ "Title", "Status" ] } }`; the base columns are the ones the base table owns (the rest are the child's). The model reads the view `[module].[model]` over both and writes each column to the table that owns it, exactly as with `"base": "Document"` of an entity (which is refused beside `table`).
- **What is not checked any more**: the CLR type of a column against the field type, a required base column that is not mapped (an insert fails at the database instead of at start). Say the column in `columns`, or make the database default it.
- **Forget a deleted entity**: when the last C# user of an adopted entity is gone, delete the class, its configuration, DbSet and catalog row, then add an EF migration whose Up and Down are empty (comment only) so the snapshot moves and no table, index or foreign key is dropped. Used by: the migration `20261220233515_Scrum1250ForgetTaskTables` (the six task space tables `Sprints`, `WorkItemTypes`, `WorkItemStatuses`, `WorkItemStatusTransitions`, `WorkItemComments`, `WorkItemLinks`).
- Used by: every shipped model of `tasks.*` and `vdr.item`, `vdr.submission`, `vdr.comment`, `vdr.hold-cycle`, `vdr.file` (`adopt.table`; the base join by `vdr.item`).
- **Not done (listed)**: the catalog entities `WorkSpace`, `WorkSpaceMember`, `WorkItemWatcher` and `TaskItem` stay because the row scope of `TaskItem` (`Member<...>`) and several readers are EF/LINQ over those classes; `VDRItem`, `VDRSubmission`, `DocumentComment`, `DocumentHold` stay because the Documents, Equipment, Relationship, Correspondence, AI intake, Discipline workspace and Purchase order services still read them (see the PR notes).

## Wave 2f (E5, letters): index section, user number part, takes, record creator

- **Model section `index`**: `"index": { "target": "knowledge-base", "type": "Letter", "text": ["letter-number", "subject", "body"], "plain": ["body"] }`. After a create or an update the engine puts the values of the text fields (non-blank ones, joined by one space; a `plain` field first loses its tags) into the knowledge base as an entry of `type` for the row (`IKnowledgeBaseService.IndexAsync`). Best effort: a refused or failing index never refuses the write (as the old letter index did). The step `index` is last in `RecordWrites.CreateSteps` and `UpdateSteps`, and only present when the model has the section. Rules: target `knowledge-base` only, 1 to 10 text fields of type text, `plain` a subset of `text`, type 1 to 50 characters. Used by: model `correspondence.letter`.
- **Number part `{user:department.Code}` or `{user:department.Code:GEN}`**: the code of the department of the signed-in user's employee (upper-case A-Z and 0-9, at most 10 characters; the fallback when there is none or the code is not such text; no fallback and no code = the number is refused as not set up). It may be used in the pattern and inside the scope of a counter, and a counter scope may now hold the date parts (`{yyyy}`): `{user:department.Code:GEN}-{yyyy}-{counter:Letter:{user:department.Code:GEN}-{yyyy}:5}`. Used by: field `letter-number` of `correspondence.letter`, which makes ENG-2026-00042 as `LetterNumberingService` did.
- **Action input `takes`**: `"takes": { "letterNumber": { "when": "values.useManualNumber == 'true'", "permission": "Correspondence.ManualNumber" } }`. A posted value is dropped (as if it was not posted) unless the user holds the permission and the `when` expression holds; the field is then filled by its default or its number pattern. At least one of `when` and `permission` is needed. Used by: action `letter-register-incoming` (a typed letter number only for a holder of the manual number permission; the response due date only when a response is required).
- **`IRecordCreator.CreateAsync(recordType, values, userName, roles)`**: the record write pipeline for server code that has to make a record of a model (the Documents workflow makes its delivery and rejection letters so). It runs in the caller's scope and database context, with no gate, and answers `RecordCreateResult(Id, Refusal)`. It is not an HTTP address.
- **Shared counter**: the department number of a letter comes from the platform counter `Letter` (scope `DEPT-year`) whether `LetterNumberingService` (compose and reply) or the model (register incoming) makes it, so the two never repeat a number. The migration `Scrum1250LetterCounters` copies the old `LetterNumberSequences` once. The `-IN` incoming register keeps its own table.
- **Not done (listed)**: `LetterNumberingService`, `LetterComposeService` and the reply path still make letters in C#; `LetterService.IndexLetterForSemanticSearchAsync` stays for the reply path; `DocumentWorkflowService` still names the model `correspondence.letter` by slug.

### Wave 2f, Help seed and module settings (SCRUM-1250, hamid; spec tests `PEMS.Tests/Definitions/HelpSeedTests.cs`; used by: modules `help`, `corp-strategy`, `erm`, `km`, `productivity`, `services`, `supply`, models `help.article`, `help.category`, `help.visual`)
- **Seed list inputs** (a `reference-data` list whose `recordType` is a model): `retire` `{ field, value }` (a row that left the shipped list gets that field set instead of the model's active flag), `defaults` (values of a new row only, never of an update), `ensure` `[{ recordType, key, values }]` (rows of another model made before the list, found by `key`; an existing row is left as it is), `legacy` `{ list, names, keys }` (rows owned under an old list key and an old value shape move to this list; an unedited row keeps the product's ownership, an edited one stays edited; `names` maps new value names to old ones, `keys` the fields that were keys), `addMissing` `[field...]` (rows with no key: a row is added when no row of the model has the same values for these fields; never updated or retired).
- **Seed row inputs**: `fill` (values written only to fields that are empty, no ownership kept) and `links` `{ field: [keys] }` (side-row link lists of the adopted model; only missing links are added, none removed, after all rows of the run exist). A list that has a model target and `values` for fields of side rows (`child`) writes them through the record side-row engine.
- **Adopted side tables by name**: a `child` of `storage.adopt` takes `table`, `rowKey` (its key column) and `new` (fixed values of a new row, `{now}` is the time); `links` takes `table`. No entity, catalog row or configuration is needed. Pitfall 40 in guideline 13.
- **Module `settings` section** (was reserved): group `context` `{ contextUrl, articleUrl ({code}), indexUrl, icon, buttonIcon, texts { title, label, hint, noContent, browse, diagram, related, open, error } }` and group `topbarLinks` `[{ url, icon, title { fa, en } }]`. The layout reads them (`ModuleSettings`) for the topbar context button, the drawer and the topbar links; the command palette offers the topbar links as actions. With no settings the shell shows no button, drawer or link. `ContextOptions` defaults are neutral (`bi-info-circle`, "Details"). Used by: module `help` (Help drawer, Help Center link).
- **Deleted**: `HelpArticleKind`, `HelpArticleApplier`, the six Help entities and configurations, their DbSets and catalog rows, the `help` section of the module, the palette action `Help` and its texts; the module `help` data now live in `seed` lists.
- **Behaviour changes (listed)**: an article taken out of the product in an earlier version and not in the new list is not retired by the first run; `code` of help articles is unique; hit counts and the impact check of related-article codes are no longer tracked.

### Wave 2f, closing (SCRUM-1250, hamid; spec tests `PEMS.Tests/Web/DynamicSidebarTests.cs`, tools/module-guard self-test)
- **Navigation badge `source:<slug>`** counts only a key that an active menu item declares in `badge` (`NavigationBadgeService`, which now takes `INavigationMenuService`): the badge endpoint no longer counts any source a client names. Used by: menu items with a `badge` source (tasks, vdr).
- **`search.url`**: a raw `{field}` slot may not be the first part of the address (checked at load); `{id}` and `{field|url}` are fine anywhere. Used by: the shipped `search` sections with `{code|url}` and `{id}`.
- **Lock check `engine-names`** (`tools/module-guard/module_code.py`): a module slug, a module table name (a `ToTable` of the persistence configurations whose name starts with a module key or module word) or a module entity type (a class of `PEMS.Domain/Entities`) in a string or identifier of an engine or component C# file is refused when it is new; the numbered items `file :: kind token #n` of the base commit may only go down. It is a change of the lock: it needs a lock-exception comment of an admin on the pull request.
- Pitfalls 41 to 48 of guideline 13 belong to this wave (counter on first use, `lookup.property`, `search.weights`, record search, `search.url`, badges, `record.measure` rights, engine names).

## Wave 2g, Task Manager (SCRUM-1250, hamid; spec tests `PEMS.Tests/Definitions/TasksWave2gTests.cs`, `ModelAdoptionTableTests`)

- **Permission set input `matrix`**: `"matrix": [ { "role": "DisciplineEngineer", "module": "Task", "create": true, "edit": true } ]` (flags, each true or false: view, create, edit, delete, approve, manualNumber, freeze, unfreeze, hold, releaseHold; a new row always has view on). A set may hold only a `matrix`. The applier adds a role-permission row only when the role has no row for that module yet, so an administrator's edit is never overwritten and a rerun adds nothing. Runs with the other module data appliers, before the permission seed. Used by: module `tasks` (set `task-defaults`, the eight roles the C# seed gave Task).
- **Module setting group `linkTargets`**: `{ "Permit": "/Permit/Details/{id}", ... }`, a map from a business object type to a local address with `{id}` once (names letters and digits, at most 200 entries). `ModuleSettings.MapAsync(store, group)` merges the maps of all modules (module key order, the first wins). Used by: module `core` (the 16 types My Work approvals opened by a C# switch), read by `WorkflowTaskLinks.TryGetPath`.
- **`IDefinedCounts.CountFilteredAsync(key, filters)`** (Application): the count of an aggregate source asked with filters, for services below Web (Persistence cannot see `IDefinedReads`). Used by: `LetterComposeService` (source `task-overdue-count`, `allRows` on `tasks.item`, where bound by `param:employee`, so the unscoped read of the old `TaskItems` query keeps its access).
- **`counts` with `on`, parent a number field**: the parent of a count with `on` may be a number field (not only a lookup), so a child row that names its parent by a plain id (a task related to a meeting: `related-id` with `related-type` in `where`) is totalled per row. Used by: screen `core.meetings` (`actionItemCount`).
- **Table-only models for the meetings**: `tasks.meeting` (table `Meetings`) and `tasks.attendee` (table `MeetingAttendees`) adopt by name; the meeting list, head, attendees, action items, the attendee add and mark, the minutes update, the KM meeting options and the contract kick-off list are record sources and actions on them. Kick-off scheduling is the action `contract-kickoff-schedule`, run by `ContractWorkflowService` through `IDefinedReads.RunAsync`; the kick-off status of a contract is the source `contract-kickoff-status`, read by `RelationshipService` and `ProcurementReportService`.
- **Deleted**: the entities `TaskItem`, `WorkSpace`, `WorkSpaceMember`, `WorkItemWatcher`, `Meeting`, `MeetingAttendee`, their configurations, DbSets and catalog rows (the `Member<>` row scope of `TaskItem` is the model `access` block of `tasks.item`), the `MeetingInspection` meeting operations, `ContractPage.Kickoffs`, the Task seed of `PermissionService`, the link switch of `WorkflowTaskLinks`. The migration `Scrum1250ForgetMeetingAndTaskItemTables` is empty on purpose.
- **Not done (listed)**: the `VDRItem` link of `WorkflowTaskLinks` is a data entry of the VDR module (now a `linkTargets` value); the contract status check of the kick-off stays in C#; the entity-catalog mechanism tests that used the task entities (membership, owner and path scopes) were removed with them, the same mechanisms stay covered by the tests that name other entities.

## Wave 2g, generic parts for Vdr (SCRUM-1250, hamid; spec tests `PEMS.Tests/Definitions/Wave2gGenericPartsTests.cs`, `PEMS.Tests/Web/DocumentLinksTests.cs`, `PEMS.Tests/Search/CommandPaletteAccessTests.cs`)

- **Module setting group `codeMatchers`** (replaces the matcher classes per list and the three registrations): `{ "discipline": { "entity": "Discipline", "code": "Code", "name": "Name", "aliases": "ImportAliases", "active": "IsActive", "steps": ["code", "alias", "name", "near"] } }`. `entity` is the name of an entity type of the product, the other values its properties (plain names); `steps` are tried in order on the trimmed, upper-cased text and the first row (by key) that fits wins: `code` (the code, without case), `alias` (one of the comma-separated aliases), `name` (the whole name), `near` (the text starts with the code, or the name holds the text, or the text holds the name) and `contains` (the name holds the text); only rows whose `active` property is true are read, once per scope. A matcher whose entity or property does not exist is simply not defined (a pattern that names it is "not set up"; a match answers null). `ICodeListMatcher` (`MatchAsync(key, raw)` gives key and code, `IsDefinedAsync(key)`) serves the number pattern part `{code:key[:path|path]}` (`RecordNumbers`) and the imports. Used by: module `core` (keys `discipline`, `document-type`, `typology`); `MDRImportService`, `EquipmentImportService`, `MrsImportService` (`discipline`), `DocumentNumberingService` (`document-type`), the numbering patterns of `vdr.item` (`discipline`, `typology`). Behaviour as before; the rows are read in key order (the old reads had no order, the table's clustered key).
- **`resolve` entry input `create`** (createWhenMissing; `record.create`, `record.update`): `"create": { "values": { "Name": "{text}", "RiskLevel": "Unknown", "IsActive": true, "CreatedDate": "{now}" }, "permission": "Vendors.Create" }`. When no row of the entity fits the typed text (`by`), the row is made with the find-or-create of the staged import (`StagedImportEntities.EnsureAsync`: only Writable properties of the entity catalog, `{text}` the typed text, `{now}` the time, any other `{name}` a posted value; the typed text is matched without case and with runs of spaces made one) and its id is posted under the entry's name. `permission` (optional, `Module.Action`) is a right the user must hold, else the step is refused; without it the right of the action stands for the new row (the rule of the staged import). Used by: action `vdr-intake-create` of `vdr.item` (vendor by name).
- **Seed value `field:name`** (`seed` of `record.create`): the posted value of the action named `name`, converted to the child field (a file or a text the child row carries). Used by: `vdr-intake-create` (the submission row takes `main-file` from `attachmentId`, `vendor-issued-date` is `$now`, `revision-no` 0). With the two inputs above the intake of a file is one definition action: the item, its vendor made when missing, and its first submission.
- **Module setting group `documentTargets`**: `{ "MaintenanceDocument": [ { "address": "/WorkOrder/Details/{id}", "id": "WorkOrderId", "when": "WorkOrderId" }, { "address": "/Equipment/Details/{id}", "id": "EquipmentId" } ] }`, the page of a document by the name of its type: one entry or a list tried in order; `address` (local, `{id}` once) or `model` (`module.slug`, the model's record page `/module/slug/{id}`); `id` the property of the document that gives the id (its own id when omitted); `when` a property that must have a value. `DocumentLinks.Target(document, targets)` walks from the document's type up to `Document`; no entry gives null (no link is guessed). Used by: module `core` (the four document types), `ShellFunctions.OpenDocumentAsync`. The task link registry `linkTargets` (wave 2g, Task Manager) and the model address of `WorkflowTaskLinks` stay as they are; the VDRItem entry there is data.
- **Module setting group `paletteActions`**: `[ { "url": "/VDR/Create", "icon": "bi-journal-plus", "title": { "fa": "...", "en": "..." }, "permission": "VDR.Create" } ]`: an action of the command palette; `permission` (optional) is the right its page needs, checked as the other actions are (`IGlobalSearchService.IsAllowedAsync`), without it every user sees it. Used by: module `vdr` (New VDR item, was the palette row `NewVdr` and its texts; the action now follows the built-in actions in the list).
- **Permission set `matrix` for the VDR rows**: the set `vdr-defaults` of module `vdr` holds the five default rows of the VDR matrix that `PermissionService.SeedDefaultsAsync` seeded (EngineeringManager, EngineeringSupervisor, DocumentController, DisciplineEngineer, Viewer); same rule as pitfall 49.
- **Deleted**: `NumberCodeMatchers.cs`, `DisciplineMatcher`, `DocumentTypeMatcher`, `VendorDocumentTypologyMatcher`, `INumberCodeMatcher`, the palette row `NewVdr`, the VDR seed of `PermissionService`, the controller-name switch of `DocumentLinks`.
- **Not done (listed)**: `IntakeService` still creates the VDR item and its submission in C# (the action `vdr-intake-create` is the definition that replaces it; the call is not rewired because the item's `Area` has no adopted column and the intake stages differ, an owner decision); the `Area` of a VDR item written by the intake is therefore not in the action.

## Wave 2g, the vendor document entities leave the EF model (SCRUM-1250, hamid; spec tests `PEMS.Tests/Definitions/Wave2gVdrTests.cs`, `PEMS.Tests/Engineering/*`, `PEMS.Tests/Web/DocumentLinksTests.cs`)

- **`IRecordRows`** (Application; `RecordRows` in Web; fake `FakeRecordRows` in the tests): the rows of a model read and changed by server code that still runs a step of its own, by the model's field names (slugs): `RowsAsync(recordType, fields, where, sort, take, search)`, `RowsByAsync(recordType, fields, field, values)` (any number of ids, read in groups of 40), `CountAsync`, `CountByAsync(recordType, field, values, where)` (one grouped count) and `UpdateAsync(recordType, id, changes)` (the write steps of the model, so its formulas and rules run). The caller is trusted, as the direct table read it replaces was: no permission and no row access of the model are asked, so an old reader's access stays as it was; `where` is the where grammar of a definition (equal, `in`, `ne`, `null`, `$or`, `exists`/`notExists`). New rows are made with `IRecordCreator`. Used by: `DocumentCommentService`, `DocumentHoldService`, `EngineeringDocumentIntelligenceService`, `EngineeringDocumentFunctions` (a revision answering a comment), `IntakeService`, `EngineeringCopilotService`, `EquipmentService`, `IncomingCorrespondenceService`, `DisciplineWorkspaceReads`, `PurchaseOrderService`, `RelationshipService`.
- **Entity grid `counts[].model`** (instead of `entity`): `{ "name": "overdueVdrItems", "model": "vdr.item", "foreignKey": "vendor", "where": { "workflow-status": { "ne": "Closed" }, "planned-first-issue-date": { "lt": "$now" }, "notExists": { "model": "vdr.submission", "match": { "vdr-item": "id" } } } }`: the count over the rows of a model for the rows of this page, one grouped query (`IRecordRows.CountByAsync`). `foreignKey` is a field of the model, `where` the record where; `parentKey` as before. The access is the read permission of the source that holds it (the count is not scoped again), which is what the vendor screens had: the old catalog grant gave the count to every `Vendors.View` reader. Used by: screens `core.vendors`, `core.vendor-details` (they replace the entity counts of `VDRItem`).
- **`documentTargets` key `kind:<DocumentKind>`**: a document whose subtype is no entity of the product (the table is adopted by a model, so the row is read as the plain `Document`) is found by its kind column: `"kind:Vendor": { "address": "/VDR/Details/{id}" }`. The CLR type names are tried first. Used by: module `core` (`kind:Vendor` replaces `VDRItem`).
- **New model fields** (the old services wrote them): `vdr.item` `area`, `vdr.comment` `triggered-revision` (lookup to the revision entity), `vdr.hold-cycle` `responsible-discipline` (lookup to the discipline entity).
- **Deleted**: the entities `VDRItem`, `VDRSubmission`, `DocumentComment`, `DocumentHold` with their configurations, DbSets, navigation lists (`Document.Holds`, `Document.Comments`, `Vendor.VDRItems`, `PurchaseOrder.VDRItems`) and the four catalog rows; migration `Scrum1250ForgetVdrTables` (empty Up and Down: the tables stay).
- **Behaviour kept on purpose**: the comment number of `DocumentCommentService` stays `C-001` per document (the model's own numbering counts the table, so the service gives the number); a comment of the intelligence service now gets the model's number (it had none); the hold, comment and equipment changes of one call are separate writes (they were one `SaveChanges`).
- **Not done (listed)**: the staged VDR import batches of the old import tables are not carried over (the old rows hold names, the new stage keeps keys; upload the workbook again), as the migration of wave 2f says.

## Wave 2g, clean-up and closing (SCRUM-1250, hamid)

- No new engine input. Engine comments and examples no longer name a module (the ticket and the wave only); the model of the hold cycles is `vdr.hold-cycle` (was `vdr.hold`, which collided with the matrix row `VDR`/`Hold` in the permission spelling check, pitfall 60); the help and step-list rules left `site.css` (pitfall 62); the filter test fixtures are `ParentRow` and `ChildRow`.
- Shipped tests updated to the shipped state, each with its reason in a comment: the search provider URL scan counts 13 (the help and vendor document providers are deleted), the layout test expects the context tags with the inputs the module settings give, the open-writes test reads a staged import row action through its record type.

## Record grid count `everyRow` (SCRUM-1250, wave 2 final, hamid)

- **`counts[].everyRow`** (record grid, `RecordReadColumns`): `"everyRow": true` on a count makes the total cover every child row under its `where`, not only the rows the reader may see (the child's row access is skipped, the child's read right is still asked, and only the number is shown, never a row). Default false. Shipped users: `tasks.work-space` (`openItems` and `members` counts: how many open tasks and members a space has, for who administers the spaces and sees none of the tasks). Spec tests: `RecordPairsProviderTests`, `TasksInputsWave2cTests`.
