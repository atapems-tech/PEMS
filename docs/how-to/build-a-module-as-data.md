# How to build a PEMS module as data

For module builders (developers and agents). Pattern: **Robust Flexible DEC** (data -> engines -> components; use, extend, create), [guideline chapter 10 section 0](../guidelines/10-module-development-pattern.md#0-robust-flexible-dec-the-one-pattern-owner-2026-12-03-scrum-1038); develop with the files hot reload of section 0.6. Rule: [guideline chapter 10](../guidelines/10-module-development-pattern.md), decision: [ADR-0017](../../plan/adr/0017-module-as-data.md). A module is a set of JSON definitions; you write no C#, Razor, script or style.

## 0. Before you start

1. Pick the **module key**: lowercase letters, digits and `-`, for example `tool-loans`. Every file of the module lives in `PEMS.Persistence/Definitions/System/{kind}/core/{module}-{name}.json`: `appKey` stays `core` (the hosts `/p`, `/f`, `/a`, `/d` resolve `core`) and every key starts with `{module}-`.
2. Search Jira and `PEMS.Persistence/Definitions/System` for an existing module, list or page that already covers part of it (no overlap with what PEMS has).
3. Check the kinds you need are on `main`: `record-type` with its providers and handlers (SCRUM-34/38), `permission-set` (SCRUM-1000), `workflow` with `workflow.start` (SCRUM-999) and `reference-data` with `recordType`/`sample` (SCRUM-1001) and `help-article` (SCRUM-985) are there. Until a kind is on `main`, keep its files on your branch: an unknown kind stops the application start.

## 1. The envelope (every file)

```json
{
  "kind": "record-type",
  "key": "tool-loans-loan",
  "appKey": "core",
  "version": 1,
  "title": { "fa": "امانت ابزار", "en": "Tool loan" },
  "description": { "fa": "...", "en": "..." },
  "payload": { }
}
```

The path must be `record-type/core/tool-loans-loan.json`. Unknown envelope properties are refused; every text has `fa` and `en`, not empty. No script, inline style or external address anywhere.

**Bilingual rule (guideline 10 section 7a):** everything you ship is in fa and en, or the application does not start and the guard fails. Texts in a definition are `{ "fa", "en" }` (the `title` too, never a plain string); texts stored in records are twins `x` + `xFa` (a list row fills both); workflow stages have `name` + `nameFa` and a transition `label` comes with `labelFa`; help articles have title, summary and body in both.

## 2. Worked example: a tool loan register

Requirement: staff borrow tools; a loan is requested, approved by the store keeper and closed on return; a list page, a form, a detail page, a dashboard tile, a menu entry, permissions, a help article and demo rows.

### 2.1 Permissions and roles - `permission-set/core/tool-loans-access.json` (payload)

```json
{
  "module": "ToolLoans",
  "permissions": [
    { "name": "ToolLoans.View",    "title": { "fa": "مشاهده امانت‌ها", "en": "View loans" } },
    { "name": "ToolLoans.Create",  "title": { "fa": "ثبت امانت", "en": "Request a loan" } },
    { "name": "ToolLoans.Approve", "title": { "fa": "تایید امانت", "en": "Approve a loan" } }
  ],
  "roles": [ { "name": "ToolLoans.StoreKeeper", "title": { "fa": "انباردار ابزار", "en": "Tool store keeper" } } ],
  "grants": [
    { "permission": "ToolLoans.View",    "roles": ["ToolLoans.StoreKeeper"] },
    { "permission": "ToolLoans.Approve", "roles": ["ToolLoans.StoreKeeper"] }
  ]
}
```

Every permission and role name starts with `module` and a dot. A set grants only the permissions it declares, to its own roles or to roles that already exist (for example `Admin`). At start the permissions, roles and grants that are missing are added; nothing is renamed or removed, and a grant an administrator switched off stays off.

### 2.2 A value list - `reference-data/core/tool-loans-tool-category.json` (payload)

```json
{
  "list": "tool-loans-tool-category",
  "recordType": "tool-loans-tool-category",
  "owner": "platform",
  "rows": [
    { "key": "HAND", "values": { "code": "HAND", "title": "Hand tools", "titleFa": "ابزار دستی" } },
    { "key": "POWER", "values": { "code": "POWER", "title": "Power tools", "titleFa": "ابزار برقی" } }
  ]
}
```

(`tool-loans-tool-category` is itself a small `record-type` with `code`, `title`, `titleFa`: `titleFa` is the Persian twin of `title`, so each row fills both, and a select or list that shows `title` shows `titleFa` to a Persian reader.) The row `key` becomes the record's `RecordKey`. `owner: platform` rows are updated by later releases while nobody edited them; an edited row, an `application` row and a row the customer added are never overwritten; a row the product stops shipping is made inactive, never deleted.

### 2.3 The records - `record-type/core/tool-loans-loan.json` (payload)

```json
{
  "titleField": "toolName",
  "fields": [
    { "name": "code",       "type": "text", "maxLength": 30, "required": true, "unique": true, "title": { "fa": "شماره", "en": "Number" } },
    { "name": "toolName",   "type": "text", "maxLength": 200, "required": true, "title": { "fa": "ابزار", "en": "Tool" } },
    { "name": "categoryId", "type": "lookup", "target": "tool-loans-tool-category", "title": { "fa": "گروه", "en": "Category" } },
    { "name": "borrower",   "type": "user", "required": true, "title": { "fa": "امانت‌گیرنده", "en": "Borrower" } },
    { "name": "dueDate",    "type": "date", "title": { "fa": "سررسید بازگشت", "en": "Due back" } },
    { "name": "quantity",   "type": "number", "default": 1, "min": 1, "title": { "fa": "تعداد", "en": "Quantity" } },
    { "name": "receipt",    "type": "file", "title": { "fa": "رسید", "en": "Receipt" } },
    { "name": "status",     "type": "status", "workflow": "tool-loans-loan-approval", "title": { "fa": "وضعیت", "en": "Status" } }
  ],
  "permissions": { "read": "ToolLoans.View", "create": "ToolLoans.Create", "edit": "ToolLoans.Create", "delete": "ToolLoans.Approve" }
}
```

The table `mod.tool_loans_loan` with the system columns (`Id`, `RecordKey`, `IsActive`, created and updated stamps, `RowVersion`) is created at start; a new field later adds a column, nothing is ever dropped.

**Numbers and computed values (SCRUM-35).** `"numbering": "TL-{jyyyy}-{seq:4}"` on a text field: when the form leaves it empty, `record.create` writes the next number of that prefix (`TL-1405-0001`, restarting each Jalali year; `{yyyy}` `{mm}` `{jyyyy}` `{jmm}` and fixed letters, digits, `- / . _`, ending with `{seq:N}`), under a lock so two users never get the same number; required is not checked for it. `"compute": "values.likelihood * values.impact"` on a text, number, decimal, date, bool or choice field: worked out on every create and update from the record's values (ADR-0015 expressions, root `values`; a later computed field sees the earlier ones; a posted value is replaced). Use a computed field for a score, a level (`values.score >= 15 ? 'high' : 'low'`) or a total of the record's own values. A computed field that needs a customer value names the settings record type: `"compute": "values.hours * settings.hourRate", "settings": "tool-loans-settings"` reads the newest active row of that type (SCRUM-1027); while there is no such row the field is left empty and the save goes on.

**Totals of child records (SCRUM-35 rollup).** `"rollup": { "recordType": "audit-item", "parent": "auditId", "measure": "sum", "field": "amount", "where": { "isActive": true } }` on a number or decimal field keeps the total of the child rows whose lookup `parent` points to the record; `measure` is `count` (no `field`), `sum`, `min`, `max`, `avg` or `latest` (SCRUM-1206: `field` of the newest child row, the highest optional `order` field such as a period or a date, then the highest id; for a latest reading compared with the parent's own limits). The computed fields of a parent whose total changed are worked out again with it, so a state or flag that reads a rollup follows the child rows. The total is a column like any field, so a grid sorts and filters it, an export carries it, and a rule or a computed field reads it (`values.itemCount`). Only the engine writes it: `record.create`, `record.createFrom`, `record.update`, `record.delete` and `record.toggle` of a child work it out again for the parent before and after the write; a new record starts at 0 for `count` and `sum`; a rollup added to a type that already has rows is worked out at start; a total over a child's own rollup follows up to three levels. A form or an action that maps a value to a rollup field is not set up. A total counts every child row the `where` admits, whatever the reader may see. For a chart or a total that is not kept on the record, read a `record-aggregate`.

### 2.4 The process - `workflow/core/tool-loans-loan-approval.json` (payload)

```json
{
  "module": "ToolLoans",
  "context": "LoanApproval",
  "name": "Tool loan approval",
  "stages": [
    { "key": "requested", "name": "Requested", "nameFa": "درخواست شده", "order": 1, "stageType": "Sequential", "responsibleRole": "ToolLoans.StoreKeeper", "approvalStrategy": "FirstResponse", "isMandatory": true },
    { "key": "on-loan",   "name": "On loan",   "nameFa": "در امانت",    "order": 2, "stageType": "Sequential", "responsibleRole": "ToolLoans.StoreKeeper", "approvalStrategy": "FirstResponse", "isMandatory": true }
  ],
  "transitions": [
    { "from": null,        "to": "requested", "action": "Start",   "priority": 0 },
    { "from": "requested", "to": "on-loan",   "action": "Approve", "priority": 0 },
    { "from": "requested", "to": null,        "action": "Reject",  "priority": 0 },
    { "from": "on-loan",   "to": null,        "action": "Approve", "priority": 0 }
  ]
}
```

At start the workflow is shipped like the product's own workflow documents: created and published the first time; a later change is stored as a draft for an administrator to publish. Every stage needs `nameFa`; its `key` becomes the record's `status` value while the record is in that stage (`businessStatus` names another value), `completed` or `rejected` at the end. The record's `status` field follows by itself; no code writes it. Buttons that approve or reject use `workflow.execute` with `"objectTypes": ["tool-loans-loan"]` (the record type key is the business object type).

A stage can name its owner as data instead of a role (SCRUM-1019): `"responsible": { "kind": "requester-manager", "level": 1 }` (the requester's manager; 1 = direct, up to 3) or `"responsible": { "kind": "record-field", "field": "receiver" }` (the user named in a `user` field of the record). At start the shipper gives the stage the stable key `requester-manager-1` or `record-field.receiver` and creates that platform responsibility row once; an administrator may then tune it (selection, scope, permission), and the change is kept. The record's fields are also facts of the workflow (`record.{field}`), so an entry or transition condition can test them. Separation of duties still applies: the requester is never their own approver.

### 2.5 Reads - `data-source/core/tool-loans-grid.json` (payload)

```json
{ "kind": "grid", "provider": "record",
  "parameters": { "recordType": "tool-loans-loan", "fields": ["code", "toolName", "borrower", "dueDate", "status", "isActive"], "search": ["code", "toolName", "borrower"], "sort": ["dueDate"] } }
```

`id` is always returned. `where` fixes filters (`"$user"` is the signed-in user, for "my loans"); `lookups: [ { "name": "categoryName", "field": "categoryId", "label": "title" } ]` adds the label of the row a lookup field points to. The grid's column filters, quick search, sort and paging work on the listed fields. Options for a select: provider `record-options` (`recordType`, `value` default `id`, `label` default the title field, `activeOnly` default true, `where`). Counts and sums for a dashboard: provider `record-aggregate` (`recordType`, `groupBy`, `measures` with `name`, `fn` and `field`, `where`). A field name the record type does not have is reported in the start-up log and the read or write refuses ("not set up").

### 2.6 Writes - `action/core/tool-loans-create.json` (payload)

```json
{
  "kind": "handler", "handler": "action.steps",
  "parameters": { "steps": [
    { "handler": "file.upload", "as": "receipt", "parameters": { "field": "receipt", "profile": "attachment", "folder": "tool-loans" } },
    { "handler": "record.create", "as": "loan", "values": { "receiptKey": "step:receipt.key" }, "parameters": {
        "recordType": "tool-loans-loan",
        "map": { "code": "code", "toolName": "toolName", "categoryId": "categoryId", "dueDate": "dueDate", "quantity": "quantity", "receiptKey": "receipt" },
        "defaults": { "borrower": "$user" },
        "required": ["code", "toolName"],
        "unique": [ { "fields": ["code"], "message": { "fa": "این شماره قبلا ثبت شده است.", "en": "This number already exists." } } ] } },
    { "handler": "workflow.start", "values": { "recordId": "step:loan.id" }, "parameters": { "workflow": "tool-loans-loan-approval", "recordType": "tool-loans-loan" } }
  ] },
  "success": { "fa": "درخواست امانت ثبت شد.", "en": "Loan requested." },
  "redirect": "/p/tool-loans"
}
```

A step's `values` add posted values for that step (`field:name`, `literal:text`, `step:as.key`); `map` then writes posted values to fields. `defaults` (create) take a literal, `$now`, `$utcnow` or `$user` (the signed-in user name). The record's `Id` is returned as `id`. Approve and reject buttons use the existing `workflow.execute` handler (`instanceId`, `actionType`, `comment`). Edit, delete and toggle use `record.update`, `record.delete`, `record.toggle` with the same `map`, `required` and `unique` rules as the `entity.*` handlers (chapter 4 section 7); the posted `id` names the row.

### 2.7 The form - `form/core/tool-loans-create.json` (payload)

```json
{ "id": "tool-loans-create", "openIn": "dialog", "title": { "fa": "درخواست امانت", "en": "Request a loan" }, "submitLabel": { "fa": "ثبت", "en": "Submit" },
  "actionKey": "tool-loans-create", "columns": 2,
  "fields": [
    { "name": "code", "label": { "fa": "شماره", "en": "Number" }, "kind": "text", "maxLength": 30, "required": true },
    { "name": "toolName", "label": { "fa": "ابزار", "en": "Tool" }, "kind": "text", "maxLength": 200, "required": true },
    { "name": "categoryId", "label": { "fa": "گروه", "en": "Category" }, "kind": "select", "optionsFrom": "tool-loans-category-options" },
    { "name": "dueDate", "label": { "fa": "سررسید بازگشت", "en": "Due back" }, "kind": "date" },
    { "name": "quantity", "label": { "fa": "تعداد", "en": "Quantity" }, "kind": "number", "min": 1 },
    { "name": "receipt", "label": { "fa": "رسید", "en": "Receipt" }, "kind": "file", "span": 2 } ] }
```

### 2.8 The page, the address and the menu

`page/core/tool-loans.json` uses the list template exactly like `page/core/departments.json` (layout `list-page`, template `entity-list`, `url` = `/d/tool-loans-grid`, columns, `newUrl` = `/f/tool-loans-create`). A detail page uses layout `detail-page` with the status stepper, tabs and attachments components (SCRUM-600). A dashboard page uses layout `dashboard-page` with tiles fed by a `record-aggregate` data source.

`route/core/tool-loans.json`: `{ "pattern": "ToolLoans/{*rest}", "target": "/p/tool-loans", "permanent": false }` (only when an old address must keep working; `/p/tool-loans` works without a route).

`menu/core/tool-loans-menu.json`:

```json
{ "items": [
  { "key": "tool-loans", "kind": "section", "order": 900, "title": { "fa": "امانت ابزار", "en": "Tool loans" }, "icon": "bi-tools", "rule": "Perm:ToolLoans.View" },
  { "key": "tool-loans-list", "parent": "tool-loans", "kind": "link", "order": 1, "title": { "fa": "امانت‌ها", "en": "Loans" }, "page": "tool-loans", "rule": "Perm:ToolLoans.View" } ] }
```

An item may take `"hidden": true` (SCRUM-1142): the start-up sync inserts it switched off, so it and its children are not shown, and an administrator shows it from the navigation menu page. It applies on the first insert only; after that the row belongs to the administrator and later syncs never switch it on or off. Leave it out (or `false`) for an entry that should show at once. Other optional item inputs: `newTab`, `badge`, `activeControllers` and `activeArea` (the route names and area that mark the entry active).

### 2.9 Help - `help-article/core/tool-loans-procedure.json` (payload)

```json
{ "code": "TL-PROC-01", "category": "tool-loans", "categoryTitle": { "fa": "امانت ابزار", "en": "Tool loans" }, "categoryIcon": "bi-tools",
  "type": "Workflow", "order": 1, "roles": ["ToolLoans.StoreKeeper"],
  "title": { "fa": "روش اجرایی امانت ابزار", "en": "Tool loan procedure" },
  "summary": { "fa": "...", "en": "..." },
  "body": { "fa": "<h2>هدف</h2><p>...</p>", "en": "<h2>Purpose</h2><p>...</p>" },
  "keywords": { "fa": "امانت، ابزار", "en": "loan, tool" }, "related": ["TL-PROC-02"] }
```

`code` is the stable key (letters, digits, `.`, `_`, `-`); `type` is one of the Help Center types `Module`, `Page`, `Field`, `Action`, `Workflow` (a procedure or work instruction), `Faq`, `Glossary`, `Troubleshooting`, `RoleGuide`, `Concept`, `DisciplineGuide`, `StandardReference`; `title`, `summary` and `body` are required in **both** fa and en (a missing language stops the start). The body is HTML and is sanitized like an article written in the Help Center. A missing category is created from `categoryTitle`/`categoryIcon`. `related` adds links to other article codes (never removes one). An article the administrator edited is kept; an article you stop shipping is unpublished, not deleted.

### 2.10 Demo rows - `reference-data/core/tool-loans-sample-loans.json` (payload)

```json
{ "list": "tool-loans-sample-loans", "recordType": "tool-loans-loan", "owner": "application", "sample": true,
  "rows": [ { "key": "DEMO-001", "values": { "code": "DEMO-001", "toolName": "Torque wrench 40-200 Nm", "borrower": "demo.user", "quantity": 1 } } ] }
```

Synthetic only. Applied where `Definitions__Samples__Apply=true` (demo, UAT, local). A lookup value may name the target row's key (`"categoryId": "HAND"`); it is stored as that row's id. Value lists are applied before sample lists.

## 3. Check and ship

1. `python tools/module-guard/guard.py --base origin/main` (envelope, kinds, languages, no module code).
2. `python tools/definition-audit/audit.py` shows no new compiled screen.
3. Pull request: title and branch with the Jira key; description with `definitions:` (the files), `migration: none`, `feed:` none or the package; no `engine-change:` (a module needs none).
4. QA in the browser (chapter 7): the menu entry, list, form, approval, detail, dashboard tile, help article and demo rows, in fa and en.

5. Ship the switch of the module: `module/core/{module}.json` with `"enabled": true` (SCRUM-1030). To switch the module off in an installation, publish its module definition with `"enabled": false` (chapter 10 section 5a); never delete its files and never use an env setting.

## 4. When something is missing

Write a generic engine or component request (chapter 10 section 4), keep going with the rest, and never add module code. Known open engine items are listed in ADR-0017 "Consequences".

### 4.1 Capability map (2026-12-03): what a process module asks for and where it lives

| Need | Use | Status |
|---|---|---|
| Records with text, number, decimal, Jalali date, choice, lookup, person (`user`), file, status | `record-type` (dates show in Jalali in fa through the date component) | on `main` (SCRUM-34/38) |
| Value lists without C# | `reference-data` with `recordType` (twins `name`/`nameFa`) | on `main` (SCRUM-1001) |
| Child rows (lines, actions, controls) | a child `record-type` with a `lookup` to the parent; the detail page lists them with a `record` grid filtered by the parent id; quick lines inside one form: `itemRows` field (SCRUM-996) | on `main` |
| Totals of child rows | kept on the parent: field `rollup` (`count`, `sum`, `min`, `max`, `avg` or `latest` by `order` of a child field, with `where`); read on demand: `record-aggregate` filtered by the parent; a total of the record's own values: `compute` | on `main` (rollup: SCRUM-35) |
| Computed fields (score, level, saving) | record-type field `compute`; a weight, rate or threshold from the settings row with `"settings": "<settings record type>"` and `settings.x` in the expression | on `main` (SCRUM-35 slice 1, SCRUM-1027) |
| Auto-numbering (RSK-1405-0001) | record-type text field `numbering` | on `main` (SCRUM-35 slice 1) |
| Dependent select (list B filtered by A) | form field `dependsOn`, `dependsSource`, `dependsArg` | on `main` |
| Field visible, required or read-only per workflow state or role | form field `visible`, `requiredWhen`, `readOnlyWhen` (roots `values`, `user.roles`; put `status` in the form as a hidden field) and, for enforcement, the action's `deny` rules (roots `row`, `values`, `user`) | on `main`; designer UI and state-scoped validation: #47, #460 |
| Workflow guards, separation of duties | transition `permission`, `condition`, `forbidInitiator`; action `deny` | on `main` (SCRUM-999) |
| Workflow on a detail page: stage stepper, approve/return/reject buttons with a comment, history | a data source `{ "kind": "grid", "provider": "record-workflow", "parameters": { "recordType": "x-item", "workflow": "x-item-approval" } }` and on the `/p/` page `def:entity-workflow` with `url` `/d/x-item-workflow?f.id={{params.id\|url}}`, `action` `/a/x-item-workflow-execute` (a `workflow.execute` action, `objectTypes: ["x-item"]`) and `history` (default true). The parts are rows with `part` = instance, stage, action, history (`f.part=stages\|actions\|history`); bindings `steps`, `workflowActions`, `workflowHistory` feed `stepper`, `workflow-action-bar`, `workflow-history` one by one. Read right and row access of the record type are checked; the engine checks the action again; the bar comes back to the page | on `main` (SCRUM-1012) |
| Stage owner: the requester's manager, or the user in a record field | stage `responsible`: `{ "kind": "requester-manager", "level": 1 }` or `{ "kind": "record-field", "field": "receiver" }`; record facts `record.{field}` in conditions | on `main` (SCRUM-1019) |
| "My rows" filter | data-source `where` with `"$user"` | on `main` |
| Row access by level or own rows for every read and write | record-type `rowAccess`: `[ { "roles": ["Administrator"] }, { "roles": ["RiskOfficer"], "where": { "level": { "in": ["public", "internal"] } } }, { "roles": ["Staff"], "where": { "owner": "$user" } } ]`; a rule without `where` sees every row, a role with no rule sees nothing; applied to the record grid and its lookups, record-options, record-aggregate, the form loader, record.createFrom sources, record.update/delete/toggle and workflow.start. Own unit: `"where": { "unitId": "$userDepartment" }` on a lookup or number field holding a department id (the department of the user's employee; no employee = no row). Open default: `{ "default": "all", "rules": [ ... ] }` lets a role no rule names see every row (`"none"` = the array form) | on `main` (SCRUM-1005, SCRUM-1032) |
| Rows found by the global search (command palette, search page) | record-type `search`: `{ "fields": ["title", "titleFa", "keywords"], "label": "title", "subLabel": "code", "where": { "status": "Published" }, "url": "/p/x-view?id={id}", "title": { fa, en } }`; read live by `RecordSearchProvider` (group "Module records"), never copied into an index: the record type's read permission and roles, its `rowAccess`, active rows and `where` apply on every search, so an unpublished, deactivated or confidential row is not found. `url` is a local address with `{id}` | on `main` (SCRUM-1014) |
| Checklist rows generated from a template list | step `record.createFrom` after the parent's `record.create`: `source` (`recordType` of the template list, fixed `where`, `match` of a source field to a value of the step such as the parent's category, `order`), `map` (template field to child field), `parent` (the child lookup, set from the step value `parentId`, e.g. `"values": { "parentId": "step:audit.id" }`), `defaults`, `limit` (at most 500); one transaction, returns `count`; the copied rows are then the record's own | on `main` (SCRUM-1004) |
| Lookup to a platform entity (unit, employee, project, equipment ...) | `lookup` with `target: "entity:Department"` (an entity of the catalog with a whole-number key); a grid `lookups` label is a readable property such as `Name` or a label template such as `"{Code} - {Name}"` (with an optional `labelFallback` property), read with the entity's own read rights (empty when the user may not read every property it names); a select uses `entity-options`. An entity that is not in the catalog is registered there first (Meeting is, since SCRUM-1100) | on `main` (SCRUM-1006) |
| Thresholds as settings; count against a setting | record-type `rules`: `[ { "when": "values.visits < settings.minVisits", "message": { fa, en }, "field": "visits", "settings": "<settings record type>" }, { "when": "counts.open >= settings.maxOpen", "settings": "...", "counts": { "open": { "recordType": "...", "match": { "unit": "unit" }, "where": { ... }, "parent": "<lookup to this record>" } }, "message": ... } ]`; `when` true refuses the save (record.create, record.update, record.createFrom, after the computed fields); `settings` is the newest active row of the settings record type (the customer edits it, no release); a rule whose settings row is missing or empty does not block; a count leaves the record itself out | on `main` (SCRUM-1007) |
| Quota or limit per group, category or unit (a field of the looked-up row) | a rule's `"lookups": { "group": "personGroupId" }` gives `lookups.group.quota` (the row the lookup field points to), with a count matched on the same field: `"when": "counts.mine >= lookups.group.quota"`; a rule whose looked-up row is missing does not apply | on `main` (SCRUM-1027) |
| Fixed filter by a value-list row | a text in a fixed `where` on a lookup field is the target row's key (`RecordKey`, as in reference data): `"where": { "groupId": "STAFF" }`; a number stays an id; no such row matches nothing | on `main` (SCRUM-1027) |
| Scoring grid, weekday matrix (editable) | `matrix` component (SCRUM-782, SCRUM-932) | on `main` |
| 5 by 5 heat map, matrix from records | `def:entity-matrix` over a `record-aggregate` with `groupBy: ["likelihood", "impact"]`, `variant: "heatmap"` (SCRUM-1024), `bands: [ { "from": 15, "tone": "danger" }, ... ]` (theme tones), `bandBy: "product"` for a score from row times column, fixed `rows`/`columns` for the 1 to 5 scale, `cellUrl` with `{row}` and `{column}` to the filtered list | on `main` (SCRUM-1008) |
| Lookup value of a shipped or sample row | the target row's `key` as plain text (`"categoryId": "HAND"`); the referenced list must sort before the referencing one | on `main` (SCRUM-1001) |
| Labels in the reader's language in selects and grids | label field `title` with its twin `titleFa` | on `main` (SCRUM-1003) |
| Band, capped percentage, status from thresholds on one record | `compute` with `if`, `?:`, `min`, `max`, `round` | on `main` (SCRUM-35 slice 1) |
| Two group fields, share of total, weighted average (ratio of two sums), option order, totals without grouping, a dependent select from a grid | `record-aggregate` `groupBy` list (`["likelihood", "impact"]`) or none (one row of totals), measures `{ "fn": "share", "of": "n" }` and `{ "fn": "ratio", "of": "weighted", "by": "weights" }` (null on zero); `record-options` `order`; `record` grid `value` and `label` | on `main` (SCRUM-1009) |
| A report column worked out from the other measures of its group (weight x rating, a weighted mix of two shares) | `record-aggregate` measure `{ "name": "score", "fn": "expr", "expr": "round(measures.weight * measures.rating, 2)", "settings": "x-settings" }`: an expression (ADR-0015) over `measures` (the group's values and the measures before it) and, with `settings`, the newest active row of that record type; null when it does not work out or the settings row is missing | on `main` (SCRUM-1209) |
| Names (not ids) of the groups of a chart or matrix grouped by a lookup field | `record-aggregate` `"lookups": [ { "name": "categoryName", "field": "categoryId", "label": "title" } ]`, the same shape as the record grid; `field` is one of the `groupBy` fields, each group row gets the label column (read with the target's rights and row access; a platform entity `entity:...` through the catalog) (SCRUM-1028) | on `main` |
| Readable choice and status values in a grid, chart or matrix (not codes such as `C4`, `charter-review`) | a `lookups` entry on the choice or status field, `label` optional: `"lookups": [ { "name": "statusName", "field": "status" }, { "name": "criterionName", "field": "criterion" } ]` on a `record` grid or a `record-aggregate` (the field one of its `groupBy`); a choice gives the title (or `label`) of the option row of its value list whose `code` is the value, a status the stage `name`/`nameFa` of its workflow (`completed`, `rejected` have engine texts); a Persian reader gets the Persian twin; a value without a label shows itself. Chart `labelField` = the lookup `name` | on `main` (SCRUM-1203) |
| Totals of one record's children on its detail page (values of one indicator by period, rows of one assessment by level) | `record-aggregate` with `"filterable": ["indicatorId"]` and the chart `url` `/d/x-by-period?f.indicatorId={{params.id\|url}}`; the page filters use the record grid operators on the named fields only, any other is refused; without `filterable` no request filter applies | on `main` (SCRUM-1204) |
| Cause-and-effect map (boxes in layers with arrows) | `def:entity-layered-diagram` with `layers` `[ { "key", "title": { fa, en } } ]`, the boxes from `url` (`layerField`, `labelField`, `idField`, `toneField` with `tones` value to theme tone, `nodeUrl` with `{field}`) and the arrows from `linksUrl` (`fromField`, `toField`, `linkLabelField`); or component `layered-diagram` with `bindings.diagram { nodes, links }` | on `main` (SCRUM-1010) |
| User picker for a `user` field; lookup to Department | a `user` field with options `{ "kind": "provider", "provider": "user-options", "parameters": { "activeOnly": true } }` (value the user name, label the full name); `entity:Department` lookup | on `main` (SCRUM-1006) |
| KPI strip, dashboard, monthly report page | `kpi-tile`, `stat-grid`, `chart` with `record-aggregate`; `file.export`, `pdf` | on `main` |
| Totals, charts and report figures over a platform table (a legacy family on approach (a)) | `entity-aggregate` (`entity`, `groupBy`, `measures`, `where`, `maxRows`). The page's filters reach it as grid filters (`/d/x?f.status=in:Open,Closed&f.createdDate=gte:{{params.fromDate\|url}}`, the grid operators eq, ne, contains, startsWith, endsWith, gt, gte, lt, lte, in, range) on readable properties only; any other field is refused. `where` takes an operator object too: `"Status": { "notIn": ["Closed", "Completed"] }`, `"DueDate": { "lt": "$now" }` (operators eq, ne, gt, gte, lt, lte, in, notIn). Without `groupBy`: one row of totals (counts 0 when nothing matches). The database groups, over every row the reader may see; `maxRows` is the most groups (more are refused, never cut). `"bucket": "month"` on a date `groupBy`, with `"months": 12` for the last 12 months including empty ones. A measure `where` counts or sums a subset: `{ "name": "open", "fn": "count", "where": { "Status": "Open" } }`. The grammar is the shared `EntityFilters` helper, which every entity provider uses. `lookups` label the group key, in the grid's lookup shape: `[ { "name": "disciplineName", "entity": "Discipline", "foreignKey": "DisciplineId", "label": "Name" } ]`. The foreign key is the `groupBy` property (not with a month bucket). Labels are read for the groups of the page, so sort by the key or a measure, not by the label. A user who may not read the looked-up entity gets an empty label | on `main` (SCRUM-1104) |
| A figure over child rows of the parents the page filters (the spare cost of the filtered work orders) | `entity-aggregate` on the child with `"through": "WorkOrder"`, a reference of the child to a registered parent whose key is readable on the child (checked at load): `{ "entity": "MaintenanceSpareUsage", "through": "WorkOrder", "where": { "IsActive": true }, "measures": [ { "name": "spareCost", "fn": "sum", "property": "TotalCost" } ] }`. The page's filters (`f.status=eq:Open`) apply to the parent; the reader needs the parent's full read, and only child rows whose parent the reader may see under the parent's row scope count. The fixed where names the parent as a path (`"WorkOrder.Priority": "Critical"`) | on `main` (SCRUM-1158) |
| Average days between two dates (days to complete a work order, days to approve a document) | an `entity-aggregate` measure with `days` in place of `property`: `{ "name": "avgCompletionDays", "fn": "avg", "days": { "from": "CreatedDate", "to": "CompletionDate" } }` (also `sum`, `min`, `max`). The value is to minus from in days, with the fraction (to the minute); a row without either date is skipped. Both must be readable date properties of one type (checked at load, `not-date`); a measure takes `property` or `days`, not both. The measure `where` still applies | on `main` (SCRUM-1161) |
| Keep or count only the rows that have no related rows (a VDR item never submitted) | in a fixed `where` of the shared `EntityFilters` grammar (the `entity-aggregate` `where` and measure `where` today): `"Submissions": { "none": true }` on a list navigation, or `{ "none": { "ReviewCategory": "A" } }` for no related row that matches. The related entity must be registered; its conditions take the same operators over its readable properties only; `none` stands alone in its object and is not a grid address operator. With `"WorkflowStatus": { "ne": "Closed" }` and `"PlannedFirstIssueDate": { "lt": "$now" }` it is the vendor's overdue VDR items | on `main` (SCRUM-1051) |
| Count only some related rows in a list column (open items, overdue VDR items of each vendor) | a grid `counts` entry with `where` in the same `EntityFilters` grammar as the grid `where`: `{ "name": "overdueVdrItems", "entity": "VDRItem", "foreignKey": "VendorId", "where": { "WorkflowStatus": { "ne": "Closed" }, "PlannedFirstIssueDate": { "lt": "$now" }, "Submissions": { "none": true } } }`. A plain value is equality as before; operators, `none`, `$now`, `$user.*`, a path and `$expr` are checked at load; no `param:`. The count reads under the related entity's rights: a field outside the user's read grant gives an empty column; under a grant a one-step path or a `none` test counts when its key is in the grant and the next entity's own rights (full read or grant) cover what it reads (for `none`: its conditions and the key back, e.g. `VDRSubmission.VDRItemId`), the rule of a related label; otherwise the column is empty | on `main` (SCRUM-1051) |
| Show the child rows of each row in one column (the active members of each crew with their names) | entity grid `"joins": [{ "name": "members", "entity": "CrewMember", "foreignKey": "CrewId", "where": { "IsActive": true }, "sort": "-EmployeeId", "text": "{employee} ({RoleId})", "lookups": [{ "name": "employee", "entity": "Employee", "foreignKey": "EmployeeId", "label": "{FirstName} {LastName}" }], "separator": ", ", "limit": 20 }]`. One query per join (and per lookup) for the page; `text` is a child property or a template of its readable properties and lookup names; the child and every looked-up entity are read under their own rights, else the column is empty | on `main` (SCRUM-1153) |
| Save my photo or my drawn signature (protected images) | `image.save`: `{ "field": "file", "source": "file" or "drawn", "folder": "profile-photos" / "signatures" / "letter-images", "row": { "entity": "Employee", "property": "PhotoPath", "owner": "EmployeeId", "user": "employee" }, "maxFileMb": 10, "noRow": { "en": ..., "fa": ... } }`. An upload passes the upload guard (image profile); a drawn PNG data URL must hold PNG bytes. The image goes to the protected image store and its URL is written on the user's own row (owner = the user's employee or user id, never an id from the input). Returns `url` | on `main` (SCRUM-1173) |
| Show a message when a record binding finds no row (my-profile with no linked employee) | page part `"bindings": { "record": { "source": "/d/...", "first": true, "map": { ... }, "empty": { "value": { "en": "No employee is linked to your account.", "fa": "..." } } } }`: with no row, each input of `empty` is set (a fa/en text in the request language, or a plain value). A computed text column such as "First Last" is the entity grid `labels` template | on `main` (SCRUM-1185) |
| Check references on save, a value only when empty, a tree parent (maintenance groups) | `entity.create` / `entity.update`: `"exists": [{ "field": "DisciplineId", "entity": "Discipline", "active": "IsActive", "message": { "en": ..., "fa": ... } }]` (the referenced row exists, and is active; refused on that field), `"fallbacks": { "EffectiveFrom": "$today", "Description": "-" }` (set only when empty after the form; also `"$now"` and the user values of `defaults`), `"tree": { "parent": "ParentMaintenanceGroupId" }` (the parent exists, is not the row itself nor one of its descendants). A grid lookup with `"labelAccess": "grid"` reads only its label under the grid's permission | on `main` (SCRUM-1155) |
| Filter by a field of the parent row (crew members of active crews) | in a fixed `where` of the shared `EntityFilters` grammar a path through a reference, `"Crew.IsActive": true` on `CrewMember` or `"Crew.Code": { "ne": "C1" }`. The navigation's key (`CrewId`) must be readable on the entity and the field readable on the registered related entity; anything else is refused. In `entity-aggregate` and the `entity` grid's fixed `where`. The `entity` grid's default `sort` takes the same path (`"sort": ["Crew.Name"]`, SCRUM-1190): refused at load when it is not one, refused under a read grant, and unauthorized when the user may not read the related entity | on `main` (SCRUM-1177, SCRUM-1190) |
| A page or form parameter in a fixed `where` (the documents of this discipline, the revisions of this document) | `"DisciplineId": "param:disciplineId"` in the `where` of an `entity` grid or `entity-options`: bound on the server from the url filter of the same name (`/d/x?f.disciplineId={{params.id\|url}}`) or the options query; a missing one reads no row (SCRUM-1191, B11). `"ProjectId": "param:projectId?"` is optional: bound when given, and when missing or blank only that condition is dropped (the entry, the operator, or the whole `in` list), so "the project when one is chosen" keeps its place under a grid `limit`. A row rule refuses both | on `main` (SCRUM-1191; optional: SCRUM-1105) |
| "My rows" over a platform table (my tasks, my profile) | in a fixed `where` of the shared `EntityFilters` grammar: `"EmployeeId": "$user.employeeId"` or `"AssignedTo": { "ne": "$user.name" }` (plain, `eq` or `ne`; the employee id on a whole-number property, the user name on a text one; `"$user.id"`, the application user id, on a whole-number property such as `AssignedByApplicationUserId`, SCRUM-1054). Resolved on the server by `SignedInUser` (one resolver, reused by write sources); never taken from the address, and an address filter only narrows. A user without the value matches nothing (`eq`) or every row (`ne`). In `entity-aggregate` and the `entity` grid's fixed `where` | on `main` (SCRUM-1177) |
| Composed label ("Code - Name", "First Last") in a select, a grid lookup or a grid column | a label template: `entity-options` `"label": "{Code} - {Name}"` and a grid lookup's `label` the same way, each with an optional `labelFallback` property shown when the template comes out empty; a grid column `"labels": [ { "name": "fullName", "template": "{FirstName} {LastName}" } ]` composed from the grid's own `fields`. An empty placeholder drops itself and the text that joins it to its neighbour (`"{Code} - {Name}"` without a code reads the name). Every placeholder must be readable, and a read grant must cover it (otherwise no options, an empty lookup) | on `main` (SCRUM-1054) |
| A select over a subset of an entity, newest first or capped (draft requisitions, packages without a requisition) | `entity-options` `where` (the entity grid's fixed `where`: plain values are equality, operators, a path, `$user.*`, `$expr` go through the shared `EntityFilters` grammar), `orderBy` (a property or a list, `"-"` for descending; without it the options read by label) and `limit` (1 to 2000, the default); every property named must be readable and covered by a read grant | on `main` (SCRUM-1054) |
| Compare two fields of the same row (low stock: available at or below the reorder point) | in a fixed `where` of the shared `EntityFilters` grammar the entry `"$expr"`, an expression over the readable properties: `"$expr": "OnHandQuantity - ReservedQuantity <= ReorderPoint"`; `"Crew.$expr"` compares fields of the related row. The database runs it through `CompiledExpression.ToLinq`, with the answer the expression engine gives (null runs through arithmetic, an ordering with a null side is false). Literals, fields (numbers, texts, yes/no, dates), `+ - * /` (a division by a number other than zero), a minus, `== != < <= > >=` (ordering of numbers, or of dates), `and or not`, `coalesce`, `abs`, `min`, `max` (up to 4 values), `today()` and `addDays(date, n)` with a whole number `n`. A date is its day (the time of day never counts, as the expression engine reads a date as `yyyy-MM-dd`); it compares with another date or with a literal day such as `'2026-11-16'`; `today()` is the server's day when the request runs (`"$expr": "NextDueDate <= addDays(today(), 30)"`). Anything else is refused when the definition is checked (`not-translatable`). In `entity-aggregate` and the `entity` grid's fixed `where` | on `main` (SCRUM-1177) |
| Child rows seen only through their parent (the tags and referrals of a letter the user may see) | in the `rows` of the entity (`entities` of a permission set) a related-row scope: `.Rows(s => s.Through<Letter>("LetterId"))`. A child row is visible (and writable by id) when the parent row it points at is visible under the parent's own row scope, for the same user, roles and read or write context; the parent's bypass carries through; a parent without a row scope shows its children to the readers of the parent only; no parent read, an unknown user or a parent scope that lets nothing through: no row. The parent is registered before the child and its key has the foreign key's type (checked when the catalog is built) | on `main` (SCRUM-1188) |
| A where with "this OR that", or "has no value" ("no related document, or the given one") | in a fixed `where` (grid, options, aggregate, row rule): `"$or": [ { "RelatedDocumentId": { "null": true } }, { "RelatedDocumentId": "param:id" } ]` keeps the rows that pass one of 2 to 10 branches; each branch is a where of the same grammar, ANDed inside, with no `$or` of its own and required parameters only. `{ "null": true }` keeps the rows without a value, `false` the rows with one (a property that can be empty). Checked at load; a branch is read under the same rights | on `main` (SCRUM-1194) |
| A where value read through another entity ("the documents of the MDB's project", when the form gives only the MDB id) | in the where of an entity grid or options list: `"ProjectId": { "eq": { "entity": "MasterDocumentRegister", "key": "param:mdbId", "property": "ProjectId" } }` (or `ne`). The row is read with that entity's own read right (or a read grant that covers the key and the property) and row scope; no row, no right or no value reads no row. The key is a required parameter or a key value; the property must be readable there and of the same type. Refused in row rules and aggregates. A recursive chain (a class and all its parents) is not covered | on `main` (SCRUM-1194) |
| A write gate that differs per action, or a narrower read for some screens (edit only by the assignee, an action only for the space Lead, the detail reads of a team by discipline) | in the entity's registration a named row scope `e.RowsFor("edit", s => ...)` from the usual rule kinds and its own `Bypass`; the definition names it with `"rows": "edit"` in `entity.update`, `entity.toggle`, `entity.delete` (and the record the form loads) or in an `entity` grid, `entity-options` or `entity-aggregate`. It applies in addition to the entity's own row scope and the permission; without `rows` nothing changes; an unknown name is refused at load and lets no row through at run time | on `main` (SCRUM-1184) |
| Collect the open rows of other tables into child rows of one record (a handover "prepare") | action `entity.createMany` (alone or as a step of `action.steps`, so the parent's status change commits with it): `{ "entity": "HandoverItem", "sources": [ { "entity": "WorkPermit", "where": { "Status": "Open" }, "sort": "-PermitNumber", "map": { "HandoverId": { "input": "id" }, "ItemType": { "value": "Permit" }, "ReferenceId": { "from": "WorkPermitId" }, "Description": { "template": "{PermitNumber} - {Title}" } } } ], "limit": 500 }`. Create on the child and the full read of every source; only the source rows the user may see are copied; more than `limit` refuses the step; returns `count` | on `main` (SCRUM-1152) |
| Preview a text template with sample values (a letter template's subject and body) | entity grid `"template": { "fields": ["Subject", "Body"], "html": ["Body"], "values": { "UserName": { "en": "Sample User", "fa": "کاربر نمونه" }, "Date": "$today", "LetterType": { "field": "LetterType", "default": "Outgoing" } } }`. Each `{{name}}` token (letters only, any case) of the listed text fields gets its value: a text, a fa/en text in the request's language, `"$today"`, or another field of the row with a default; a field in `html` gets the values HTML-encoded; a token without a value stays. Checked at load (the fields are text fields of the data source) | on `main` (SCRUM-1146) |
| Label of a select that shows a related row's name ("Group (Discipline)") | in `entity-options` a placeholder may go one reference away: `"label": "{Name} ({Discipline.Name})"`. The reference must lead to a registered entity whose key (`DisciplineId`) is readable here, the property must be readable there, and the related entity must have no row scope (checked at load). At read time the key is read under this entity's rights (a read grant must hold it) and the related property under the related entity's own rights (its full read or a grant); a related part the reader may not see drops with its joining text. The grid's lookups and label columns keep to the row's own properties | on `main` (SCRUM-1177) |
| A column worked out from the row (available = on hand - reserved, a status text, a flag) | entity grid `"computed": [ { "name": "available", "expression": "OnHandQuantity - ReservedQuantity", "sortable": true } ]`: an expression of the expression language over the grid's own `fields` (any case, any function: `if`, `coalesce`, text joins ...), worked out per row; a value that fails on a row (division by zero) leaves that cell empty. `sortable: true` needs an expression the database can run (the `$expr` rules, `not-translatable` at load otherwise); the column is then sorted and filtered like a field (`sort=available`, `f.available=gt:3`) and the default `sort` may name it. The name may not be a field's key | on `main` (SCRUM-1177) |
| An optional exact filter fed by a page parameter (a transaction type select that may be left empty) | url filter `f.transactionType=opt:{{params.transactionType|url}}`: an equality when the value is given (text in any case, numbers and dates by type), no filter at all when it is blank. A blank `eq:`, `ne:` or `in:` keeps its meaning (equals empty, not empty, none), so detail pages keyed by `eq:{{params.id}}` never widen to every row. Plain `f.x=value` stays "contains" for text | SCRUM-1177 (B9) |
| Copy a value from a related record on save (a finding takes the equipment and date of its reading), or work a value out of the form and the row | `entity.create` / `entity.update` `transform` steps: `{ "kind": "copyFrom", "entity": "ConditionReading", "key": "reading", "property": "ReadingDate" }`, through a nested source as `key` (`{ "entity": "ConditionReading", "key": "reading", "property": "ConditionMonitoringPointId" }`) for a related row's related row, and `{ "kind": "compute", "expression": "lower(row.Code) + ' unit'" }` over `row`, `values`, `user`; `whenBlank: true` makes a step a fallback | on `main` (SCRUM-1083) |
| Indicator bank, maturity model, survey | SCRUM-956, SCRUM-954, SCRUM-984 | planned |
| Hierarchy (RBS, OBS, knowledge tree) | record type with a `parentId` lookup to itself; the `record` grid reads it in tree order with `"tree": { "parent": "parentId", "label": "title" }` (children after their parent, siblings in the grid sort, each row with `depth` and `treeLabel`, the label indented by its depth and in the reader's language; a row whose parent is filtered out stands at the top; at most 2000 rows); the list column is `treeLabel` (not sortable or filterable), and "add under this node" is a row action to the create form with the parent prefilled (`/f/{form}?parentId={id}`). Moving a node is editing its parent | on `main` (SCRUM-1034) |
| Time-based reminders and escalations | record-type `reminders` (SCRUM-1210): `[ { "name", "when" (an expression over `values`, `today()`, `diffDays`), "to" (1 to 3 user fields), "title"/"message" (fa and en, `{field}` is the row's value, the Persian twin in Persian), "url" (local, `{field}` allowed), "where" } ]`; a daily run (`RecordReminders:RunAtLocalTime`, 07:00, on unless `Enabled` is false) sends an in-app notification to each person, one active per row and reminder (yesterday's is resolved first); workflow stage `timeoutHours`/`escalationRole` for a stage timeout; a notification designer is #61 | reminders and stage timeout on `main` |
| Report designer, snapshot and export | `file.export`, `pdf`; a snapshot that stays as it was is a child record type filled by a `record.createFrom` step after the report's `record.create` (source = the live register, `where`, `order`, `map`, `parent`, at most 500 rows), with rollup counts on the report (enterprise risk `erm-report-line`); designer #59 | export and snapshot on `main`; #59 planned |
| Help articles and reference procedures | `help-article` | on `main` (SCRUM-985) |
| Reuse of another module's record | a `lookup` to its record type (same `appKey` core) | on `main` |

## 5. Converting a legacy family to Robust Flexible DEC: approach (a) (SCRUM-1096)

> **Replaced as a working order (owner 2026-12-16, [chapter 10 section 0.2a](../guidelines/10-module-development-pattern.md)).** Approach (a) changes one layer (where the data comes from) and leaves the rest. A module is now converted completely in one go: its tables become models with their forms and lists, its life cycles become flows, and its old code is deleted. The mapping tables below are still useful for that.

A **legacy family** is a definition-key prefix under `PEMS.Persistence/Definitions/System` (`meeting`, `letter`, `work`, ...) whose screens are already definitions, but whose reads and writes still call hand-written `[PemsOperation]` methods: provider `operation` / `operation-options` / `operation-file`, handler `operation.invoke` (audit SCRUM-1038, gap G1). Approach (a) changes **only where the data comes from**: the same tables, the same rights, the same behaviour, no data move. It is technical only: a domain question (an overlap, a better rule) becomes a backlog issue labelled `domain-decision`, and the conversion goes on as is.

### 5.1 The steps, per family

0. **Inventory.** Run `python tools/definition-audit/service_inventory.py --family <family>` (SCRUM-1097). It lists the family's definitions, the operations they call (model, action, interface, implementing class), the operations nothing calls any more, and the seeders that name the family's entities. One Jira issue and one plan row per family (unit).
1. **Point the definitions at the generic providers and handlers** over the existing tables (ladder: **Use**):

   | Legacy | Generic | Notes |
   |---|---|---|
   | grid `provider: operation` | grid `provider: entity` (`entity`, `fields`, `search`, `sort`, `where`, `lookups`, `counts`, `presets`, `apply`, `labels`) | column keys are the camel-cased property names (`MeetingDate` -> `meetingDate`); the key property is always returned |
   | `operation-options` | `entity-options` (`entity`, `value`, `label`, `active`, `labelFallback`, `where`, `orderBy`, `limit`) | `label` may be a template (`"{Code} - {Name}"`) |
   | a total or a chart | `entity-aggregate` | |
   | child rows of a detail page (`args: { "id": "param:id" }`) | the same `entity` grid with the parent key in `fields`; the page filters it: `/d/<key>?f.<parentKey>=eq:{{params.id\|url}}` | the record-view binding filters by `idField` itself |
   | `operation.invoke` that inserts a row | handler `entity.create` (`entity`, `map` form field -> property, `required`, `defaults`, `unique`, `deny`, `redirect`) | properties not in `map` keep the entity's own initial values (`Status = "Scheduled"`, `CreatedDate = DateTime.Now`) |
   | `operation.invoke` that changes a row | handler `entity.update` (row id is the form's route id: `/f/<form>/{id}`) | the form loads the row through the action's `map`; drop the form `load` operation |
   | `operation.invoke` that deletes | handler `entity.delete` | |
   | several writes in one go | `action.steps` with `entity.*` steps | |

   If the entity is not in the `entities` of a permission set yet (section `permissions` of its module), **add it there** with the permission and roles the old operation or controller checked (none = any signed-in user), `Readable` = what the screens show, `Writable` = what the forms write. New registrations need no lock: append them at the end in a block commented with the batch and the Jira key, and rebase right before merging. Check each lookup and count target's read rule against the old audience: when the target is narrower (an `Employee` name on a page every signed-in user opened), keep that one read on its operation rather than hide data or widen access.
2. **Move the rules** into the definitions: a check before a write becomes the action's `deny` (`row`, `values`, `user`) or `unique`; a "must exist" becomes `required`; a fixed filter becomes `where` or a preset. A rule with no generic home is an engine gap (step 6).
3. **Texts fa+en**: every title, label, message and option in both languages. A hard-coded Persian message of the service disappears with the service; one that stays in C# becomes `TranslatableText.Of(("en", ...), ("fa", ...))` (the G3 check refuses a new Persian-only literal, SCRUM-1099).
4. **Delete the service** when nothing calls it: the `*Operations.cs` class or the `I*Service`, its interface in `PEMS.Application/Interfaces`, its DTO rows and its `Program.cs` registration. Grep first: other services, controllers, AI tools and tests may still use it. Keep only the methods something still calls.
5. **Seeders**: list the family's `*Seeder.cs` files (the inventory prints them). A value list becomes `reference-data`, demo rows become `reference-data` with `sample: true`, then delete the seeder and its call. A family with no seeder says so in its issue.
6. **Engine gaps**: when no generic input expresses a read or a write (a computed column, a side effect such as a notification), climb the ladder: **Extend** the closest provider or handler with an optional, backwards-compatible input under the engine lock, or keep that one operation and open a generic engine issue under SCRUM-7 ("a grid column computed from an expression", never "the meeting page needs ..."). Never write a family-specific branch in an engine.
7. **Check and ship** (no build): `python tools/module-guard/guard.py --base origin/main`, `python tools/definition-audit/audit.py`, `python tools/plan-sync/plan_sync.py check`, a grep that the deleted types have no caller. Tests that need a build go into the QA checklist for the final build; update the tests that named the old operations. The PR body carries `Robust Flexible DEC: layer = data; ladder = use; texts fa+en: yes` (with `engine-change: SCRUM-n` for an engine slice).

### 5.2 Worked example: the `meeting` pilot (SCRUM-1100)

Before: 4 data sources and 5 actions call `Meeting.*` on `IMeetingService` and `IMeetingInspectionOperations`. The tables are `Meetings` and `MeetingAttendees`; action items are `TaskItems` with `RelatedType = "Meeting"`.

**Registration** (in the `entities` of the module's permission set; since SCRUM-1348 there is no C# list): the operations had no permission, so the registrations have none either.

```csharp
.Add<Meeting>("MeetingId", e => e
    .Readable("Title", "MeetingDate", "Location", "OrganizerName", "ProjectId", "Agenda", "MinutesNotes", "Status", "IsActive", "CreatedDate")
    .Writable("Title", "MeetingDate", "Location", "OrganizerName", "ProjectId", "Agenda", "MinutesNotes", "Status"))
.Add<MeetingAttendee>("MeetingAttendeeId", e => e
    .Readable("MeetingId", "EmployeeId", "ExternalName", "IsRequired", "Attended")
    .Writable("MeetingId", "EmployeeId", "ExternalName", "IsRequired", "Attended"))
.Add<TaskItem>("TaskItemId", e => e.Readable("RelatedType", "RelatedId"))   // read only: the action-item count of the list
```

**The list** (`data-source/core/meeting-list.json`), before and after:

```json
{ "kind": "grid", "provider": "operation", "parameters": { "model": "Meeting", "action": "List" } }
```

```json
{ "kind": "grid", "provider": "entity", "parameters": {
    "entity": "Meeting",
    "fields": ["Title", "MeetingDate", "Location", "OrganizerName", "ProjectId", "Status"],
    "search": ["Title", "Location", "OrganizerName"],
    "sort": ["-MeetingDate"],
    "where": { "IsActive": true },
    "lookups": [ { "name": "projectName", "entity": "Project", "foreignKey": "ProjectId", "label": "ProjectName" } ],
    "counts": [
      { "name": "attendeeCount", "entity": "MeetingAttendee", "foreignKey": "MeetingId" },
      { "name": "actionItemCount", "entity": "TaskItem", "foreignKey": "RelatedId", "where": { "RelatedType": "Meeting" } } ] } }
```

The page `meetings.json` keeps its layout; only the column keys follow the new row: `organizer` -> `organizerName`, `project` -> `projectName` (`meetingId`, `title`, `meetingDate`, `status`, `attendeeCount` and `actionItemCount` stay).

**A child grid that stays** (`meeting-attendees`): an entity grid would expose the parent key (`"fields": ["MeetingId", ...]`) and the page would filter it (`/d/meeting-attendees?f.meetingId=eq:{{params.id|url}}`). Here it does not, because the attendee name is the employee's full name, which the meeting page showed to every signed-in user. An entity lookup honours the target's own read rule, and `Employee` is readable only by the organization roles, so the names would go blank for everyone else. A conversion never changes who sees what: the `Meeting.Attendees` operation stays (rewritten over the context, without the service), and the question of who may read an employee's name is a backlog decision. Check every lookup target's read rule against the old audience before converting a list.

**A create** (`meeting-create`): the map is the form's fields; `Status`, `IsActive` and `CreatedDate` keep the entity's initial values, exactly as the service set them.

```json
{ "kind": "handler", "handler": "entity.create", "parameters": {
    "entity": "Meeting",
    "map": { "title": "Title", "meetingDate": "MeetingDate", "location": "Location", "organizerName": "OrganizerName", "projectId": "ProjectId", "agenda": "Agenda" },
    "required": ["Title", "MeetingDate"] },
  "success": { "en": "Meeting scheduled.", "fa": "جلسه برنامه‌ریزی شد." }, "redirect": "/p/meetings" }
```

**An update** (`meeting-update-minutes`): the form opens as `/f/meeting-update-minutes/{{params.id}}`, so the form host loads the row through the action's `map` and posts the id; the form's `load` operation goes.

```json
{ "kind": "handler", "handler": "entity.update", "parameters": {
    "entity": "Meeting", "map": { "minutesNotes": "MinutesNotes", "status": "Status" } } }
```

**What stays, and why.** Adding an action item calls `ITaskService.CreateAsync`, which also notifies the assignee and records who assigned it; the action-item list shows a computed "overdue" flag. No generic step sends a notification and no entity grid column is computed, so these two `Meeting.*` operations stay (on the task service, the task family's code) and the gap is a generic engine issue. The attendees stay for the read rule above. Everything else of `IMeetingService` and `MeetingService` is deleted, `MeetingDtos.cs` too. `meeting` has no seeder.

**PR line:** `Robust Flexible DEC: layer = data; ladder = use (entity, entity.create, entity.update); texts fa+en: yes`.
