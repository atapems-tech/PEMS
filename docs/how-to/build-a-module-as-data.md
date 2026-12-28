# How to build a PEMS module as data

For module builders (developers and agents). Pattern: **Robust Flexible DEC** (data -> engines -> components; use, extend, create), [guideline chapter 10 section 0](../guidelines/10-module-development-pattern.md#0-robust-flexible-dec-the-one-pattern-owner-2026-12-03-scrum-1038); develop with the files hot reload of section 0.6. Rule: [guideline chapter 10](../guidelines/10-module-development-pattern.md), decision: [ADR-0017](../../plan/adr/0017-module-as-data.md). A module is a set of JSON definitions; you write no C#, Razor, script or style.

## 0. Before you start

1. Pick the **module key**: lowercase letters, digits and `-`, for example `tool-loans`. Every key of the module starts with it, and the key says the module: nobody writes it a second time.
2. Search Jira and `PEMS.Persistence/Definitions/System` for an existing module, list or page that already covers part of it (no overlap with what PEMS has).
3. There are **four kinds of definition and no other**: model, module, flow (the workflow) and screen. Start with the model; what belongs where is [chapter 10 section 0.2a](../guidelines/10-module-development-pattern.md), every section is in [chapter 14](../guidelines/14-four-kinds-structure.md).

## 1. The envelope (every file)

```json
{
  "kind": "model",
  "key": "tool-loans.loan",
  "appKey": "core",
  "version": 1,
  "title": { "fa": "امانت ابزار", "en": "Tool loan" },
  "payload": { }
}
```

The path is `model/core/tool-loans.loan.json`: kind and key. `appKey` stays `core`. Unknown properties are refused; every text has `fa` and `en`, not empty. No script, inline style or external address anywhere.

**Bilingual rule (guideline 10 section 7a):** everything you ship is in fa and en, or the application does not start and the guard fails. Texts in a definition are `{ "fa", "en" }`; texts stored in records are two fields, the second named by `twin`.

## 2. Worked example: a tool loan register

Requirement: staff borrow tools; a loan is requested, approved by the store keeper and closed on return; a list page, a form, a detail page, a menu entry, permissions, a help article and starting rows. It takes three files: a model, its flow and the module. A shipped example of the same size to read beside it: `model/core/supply.annual-plan.json`, `flow/core/supply.annual-plan.json`.

### 2.1 The model: `model/core/tool-loans.loan.json` (payload)

```json
{
  "model": { "module": "tool-loans", "slug": "loan", "titleField": "tool-name" },
  "menu": { "in": "tool-loans", "order": 10, "page": "tool-loans" },
  "fields": [
    { "slug": "code", "title": { "fa": "شماره", "en": "Number" }, "maxLength": 30, "unique": true, "numbering": "TL-{jyyyy}-{seq:4}" },
    { "slug": "tool-name", "title": { "fa": "ابزار", "en": "Tool" }, "maxLength": 200, "required": true },
    { "slug": "borrower", "type": "user", "title": { "fa": "امانت‌گیرنده", "en": "Borrower" }, "required": true },
    { "slug": "due-date", "type": "date", "title": { "fa": "سررسید بازگشت", "en": "Due back" } },
    { "slug": "quantity", "type": "number", "title": { "fa": "تعداد", "en": "Quantity" }, "default": 1, "min": 1 },
    { "slug": "status", "type": "status" }
  ],
  "access": { "permissions": { "read": "ToolLoans.View", "create": "ToolLoans.Create", "edit": "ToolLoans.Create", "delete": "ToolLoans.Approve" }, "derived": "read" },
  "list": {
    "page": "/p/tool-loans",
    "tool-loans": {
      "title": { "fa": "امانت‌ها", "en": "Loans" },
      "permission": "ToolLoans.View",
      "columns": ["code", { "key": "toolName" }, { "key": "borrower" }, { "key": "dueDate" }, { "key": "status" }],
      "buttons": [{ "key": "edit", "url": "/f/tool-loan/{id}" }],
      "args": { "newUrl": "/f/tool-loan" },
      "rows": { "key": "tool-loans-grid", "fields": ["code", "toolName", "borrower", "dueDate", "status"], "search": ["code", "tool-name"], "sort": ["-code"] }
    }
  },
  "form": {
    "tool-loan": {
      "openIn": "dialog",
      "create": { "title": { "fa": "درخواست امانت", "en": "Request a loan" } },
      "edit": { "title": { "fa": "ویرایش امانت", "en": "Edit loan" }, "warnOnLeave": true },
      "fields": ["tool-name", "borrower", "due-date", "quantity"]
    }
  }
}
```

The table `[tool-loans].[loan]` with the system columns is created at start; a new field later adds a column, nothing is ever dropped. The addresses are the keys: `/p/tool-loans`, `/f/tool-loan`, `/f/tool-loan/{id}`; there is no route to write. The rows of a page and the save of a form stand in the page and the form themselves (`rows`, `reads`, `save`, `actions`); `sources` and `actions` of the model are for what several of its entries use. A detail page stands in `detail`, further pages of this model in `views`.

**Numbers and computed values (SCRUM-35).** `"numbering": "TL-{jyyyy}-{seq:4}"` on a text field: when the form leaves it empty, `record.create` writes the next number of that prefix (`TL-1405-0001`, restarting each Jalali year; `{yyyy}` `{mm}` `{jyyyy}` `{jmm}` and fixed letters, digits, `- / . _`, ending with `{seq:N}`), under a lock so two users never get the same number; required is not checked for it. `"compute": "values.likelihood * values.impact"` on a text, number, decimal, date, bool or choice field: worked out on every create and update from the record's values (ADR-0015 expressions, root `values`; a later computed field sees the earlier ones; a posted value is replaced). Use a computed field for a score, a level (`values.score >= 15 ? 'high' : 'low'`) or a total of the record's own values. A computed field that needs a customer value names the settings record type: `"compute": "values.hours * settings.hourRate", "settings": "tool-loans-settings"` reads the newest active row of that type (SCRUM-1027); while there is no such row the field is left empty and the save goes on.

**Totals of child records (SCRUM-35 rollup).** `"rollup": { "recordType": "audit-item", "parent": "auditId", "measure": "sum", "field": "amount", "where": { "isActive": true } }` on a number or decimal field keeps the total of the child rows whose lookup `parent` points to the record; `measure` is `count` (no `field`), `sum`, `min`, `max`, `avg` or `latest` (SCRUM-1206: `field` of the newest child row, the highest optional `order` field such as a period or a date, then the highest id; for a latest reading compared with the parent's own limits). The computed fields of a parent whose total changed are worked out again with it, so a state or flag that reads a rollup follows the child rows. The total is a column like any field, so a grid sorts and filters it, an export carries it, and a rule or a computed field reads it (`values.itemCount`). Only the engine writes it: `record.create`, `record.createFrom`, `record.update`, `record.delete` and `record.toggle` of a child work it out again for the parent before and after the write; a new record starts at 0 for `count` and `sum`; a rollup added to a type that already has rows is worked out at start; a total over a child's own rollup follows up to three levels. A form or an action that maps a value to a rollup field is not set up. A total counts every child row the `where` admits, whatever the reader may see. For a chart or a total that is not kept on the record, read a `record-aggregate`.

### 2.2 The flow: `flow/core/tool-loans.loan.json` (payload)

```json
{
  "flow": { "slug": "approval", "model": "loan" },
  "statuses": [
    { "slug": "requested", "title": { "fa": "درخواست‌شده", "en": "Requested" }, "initial": true },
    { "slug": "on-loan", "title": { "fa": "در امانت", "en": "On loan" } },
    { "slug": "returned", "title": { "fa": "بازگشته", "en": "Returned" }, "final": true },
    { "slug": "rejected", "title": { "fa": "ردشده", "en": "Rejected" }, "final": true, "aside": true }
  ],
  "transitions": [
    { "slug": "approve", "title": { "fa": "تأیید", "en": "Approve" }, "from": ["requested"], "to": "on-loan", "action": "Approve", "roles": ["ToolLoans.StoreKeeper"] },
    { "slug": "reject", "title": { "fa": "رد", "en": "Reject" }, "from": ["requested"], "to": "rejected", "action": "Reject", "roles": ["ToolLoans.StoreKeeper"] },
    { "slug": "return", "title": { "fa": "بازگشت", "en": "Returned" }, "from": ["on-loan"], "to": "returned", "action": "Approve", "roles": ["ToolLoans.StoreKeeper"] }
  ]
}
```

The flow names its model; the model names no flow. The `status` field of the record follows by itself. Separation of duties applies: the requester is never their own approver.

### 2.3 The module: `module/core/tool-loans.json` (payload)

```json
{
  "module": { "slug": "tool-loans", "enabled": true },
  "menu": { "title": { "en": "Tool loans", "fa": "امانت ابزار" }, "icon": "bi-tools", "order": 900 },
  "permissions": {
    "tool-loans-access": {
      "title": { "fa": "امانت ابزار: مجوزها و نقش‌ها", "en": "Tool loans: permissions and roles" },
      "payload": {
        "module": "ToolLoans",
        "permissions": [
          { "name": "ToolLoans.View", "title": { "fa": "مشاهده امانت‌ها", "en": "View loans" } },
          { "name": "ToolLoans.Create", "title": { "fa": "ثبت امانت", "en": "Request a loan" } },
          { "name": "ToolLoans.Approve", "title": { "fa": "تأیید امانت", "en": "Approve a loan" } }
        ],
        "roles": [{ "name": "ToolLoans.StoreKeeper", "title": { "fa": "انباردار ابزار", "en": "Tool store keeper" } }],
        "grants": [{ "roles": ["ToolLoans.StoreKeeper"], "permissions": ["ToolLoans.View", "ToolLoans.Approve"] }]
      }
    }
  }
}
```

A set grants only the permissions it declares, to its own roles or to roles that already exist (for example `Admin`). At start what is missing is added; nothing is renamed or removed, and a grant an administrator switched off stays off. `contents` is written only for a model, flow or screen whose key starts with the name of another module.

**Starting rows** stand in `seed` of the module: a list with `recordType` (the model), `owner` and `rows` (`key`, `values`). Rows of `owner: platform` are updated by later releases while nobody edited them; an edited row, an `application` row and a row the customer added are never overwritten; a row the product stops shipping is made inactive, never deleted. Demo rows say `"sample": true`, are synthetic only, and are applied where `Definitions__Samples__Apply=true`. A lookup value may name the `key` of the target row.

**Help articles** stand in `help` of the module: `code`, `category`, `type`, `title`, `summary` and `body` in fa and en. The body is HTML and is sanitized like an article written in the Help Center. An article the administrator edited is kept; an article you stop shipping is unpublished, not deleted.

### 2.4 A screen, only when no model can hold the page

A dashboard over several models is a screen: `screen/core/tool-loans.dashboard.json` with one page in `pages` and the sources only it uses in that page. Its figures come from `record-aggregate`.

## 3. Check and ship

1. `python tools/unify/convert.py --check` and `python tools/unify/homes.py --check` (sections, one home for everything), `python tools/module-guard/guard.py --base origin/main` (languages, no module code).
2. `python tools/definition-audit/audit.py` shows no new compiled screen.
3. Pull request: title and branch with the Jira key; description with `definitions:` (the files), `migration: none`, `feed:` none or the package; no `engine-change:` (a module needs none).
4. QA in the browser (chapter 7): the menu entry, list, form, approval, detail, dashboard tile, help article and demo rows, in fa and en.

5. To switch the module off in an installation, publish its module definition with `"enabled": false` (chapter 10 section 5a); never delete its files and never use an env setting.

## 4. When something is missing

Write a generic engine or component request (chapter 10 section 4), keep going with the rest, and never add module code. Known open engine items are listed in ADR-0017 "Consequences".

### 4.1 Capability map (2026-12-03): what a process module asks for and where it lives

| Need | Use | Status |
|---|---|---|
| Records with text, number, decimal, Jalali date, choice, lookup, person (`user`), file, status | a model (dates show in Jalali in fa through the date component) | on `main` (SCRUM-34/38) |
| Value lists without C# | `seed` of the module with `recordType` | on `main` (SCRUM-1001) |
| Child rows (lines, actions, controls) | a child model with a `lookup` to the parent; the detail page lists them with a `record` grid filtered by the parent id; quick lines inside one form: `itemRows` field (SCRUM-996) | on `main` |
| Totals of child rows | kept on the parent: field `rollup` (`count`, `sum`, `min`, `max`, `avg` or `latest` by `order` of a child field, with `where`); read on demand: `record-aggregate` filtered by the parent; a total of the record's own values: `compute` | on `main` (rollup: SCRUM-35) |
| Computed fields (score, level, saving) | model field `compute`; a weight, rate or threshold from the settings row with `"settings": "<settings record type>"` and `settings.x` in the expression | on `main` (SCRUM-35 slice 1, SCRUM-1027) |
| Auto-numbering (RSK-1405-0001) | text field `numbering` | on `main` (SCRUM-35 slice 1) |
| Dependent select (list B filtered by A) | form field `dependsOn`, `dependsSource`, `dependsArg` | on `main` |
| Field visible, required or read-only per workflow state or role | form field `visible`, `requiredWhen`, `readOnlyWhen` (roots `values`, `user.roles`; put `status` in the form as a hidden field) and, for enforcement, the action's `deny` rules (roots `row`, `values`, `user`) | on `main`; designer UI and state-scoped validation: #47, #460 |
| Workflow guards, separation of duties | transition `permission`, `condition`, `forbidInitiator`; action `deny` | on `main` (SCRUM-999) |
| Workflow on a detail page: stage stepper, approve/return/reject buttons with a comment, history | a data source `{ "kind": "grid", "provider": "record-workflow", "parameters": { "recordType": "x-item", "workflow": "x-item-approval" } }` and on the `/p/` page `def:entity-workflow` with `url` `/d/x-item-workflow?f.id={{params.id\|url}}`, `action` `/a/x-item-workflow-execute` (a `workflow.execute` action, `objectTypes: ["x-item"]`) and `history` (default true). The parts are rows with `part` = instance, stage, action, history (`f.part=stages\|actions\|history`); bindings `steps`, `workflowActions`, `workflowHistory` feed `stepper`, `workflow-action-bar`, `workflow-history` one by one. Read right and row access of the record type are checked; the engine checks the action again; the bar comes back to the page | on `main` (SCRUM-1012) |
| Stage owner: the requester's manager, or the user in a record field | stage `responsible`: `{ "kind": "requester-manager", "level": 1 }` or `{ "kind": "record-field", "field": "receiver" }`; record facts `record.{field}` in conditions | on `main` (SCRUM-1019) |
| "My rows" filter | data-source `where` with `"$user"` | on `main` |
| Row access by level or own rows for every read and write | `access.rowAccess` of the model: `[ { "roles": ["Administrator"] }, { "roles": ["RiskOfficer"], "where": { "level": { "in": ["public", "internal"] } } }, { "roles": ["Staff"], "where": { "owner": "$user" } } ]`; a rule without `where` sees every row, a role with no rule sees nothing; applied to the record grid and its lookups, record-options, record-aggregate, the form loader, record.createFrom sources, record.update/delete/toggle and workflow.start. Own unit: `"where": { "unitId": "$userDepartment" }` on a lookup or number field holding a department id (the department of the user's employee; no employee = no row). Open default: `{ "default": "all", "rules": [ ... ] }` lets a role no rule names see every row (`"none"` = the array form) | on `main` (SCRUM-1005, SCRUM-1032) |
| Rows found by the global search (command palette, search page) | `search` of the model: `{ "fields": ["title", "titleFa", "keywords"], "label": "title", "subLabel": "code", "where": { "status": "Published" }, "url": "/p/x-view?id={id}", "title": { fa, en } }`; read live by `RecordSearchProvider` (group "Module records"), never copied into an index: the record type's read permission and roles, its `rowAccess`, active rows and `where` apply on every search, so an unpublished, deactivated or confidential row is not found. `url` is a local address with `{id}` | on `main` (SCRUM-1014) |
| Checklist rows generated from a template list | step `record.createFrom` after the parent's `record.create`: `source` (`recordType` of the template list, fixed `where`, `match` of a source field to a value of the step such as the parent's category, `order`), `map` (template field to child field), `parent` (the child lookup, set from the step value `parentId`, e.g. `"values": { "parentId": "step:audit.id" }`), `defaults`, `limit` (at most 500); one transaction, returns `count`; the copied rows are then the record's own | on `main` (SCRUM-1004) |
| Lookup to a platform row (unit, employee, project, equipment ...) | `lookup` with the model as `target`: `"organization.department"`; `"entity:Name"` only for a platform table without a model. A label the user may not read stays empty | on `main` |
| Thresholds as settings; count against a setting | `rules` of the model: `[ { "when": "values.visits < settings.minVisits", "message": { fa, en }, "field": "visits", "settings": "<settings record type>" }, { "when": "counts.open >= settings.maxOpen", "settings": "...", "counts": { "open": { "recordType": "...", "match": { "unit": "unit" }, "where": { ... }, "parent": "<lookup to this record>" } }, "message": ... } ]`; `when` true refuses the save (record.create, record.update, record.createFrom, after the computed fields); `settings` is the newest active row of the settings record type (the customer edits it, no release); a rule whose settings row is missing or empty does not block; a count leaves the record itself out | on `main` (SCRUM-1007) |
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
| Totals, charts and report figures | `record-aggregate` (`recordType`, `groupBy`, `measures`, `where`, `sort`, `maxRows`). `"bucket": "month"` on a date with `"months": 12` gives the last 12 months, the empty ones too; without `groupBy` one row of totals, or with `measureRows` a row per measure. The fields a page may filter are listed in `filterable`; `lookups` label a group | on `main` |
| A figure over child rows of the parents the page filters (the spare cost of the filtered work orders) | `record-aggregate` on the child; its `where` names fields of the parent through the lookup: `"work-order.status": "param:status?"` | on `main` |
| Average days between two dates | a measure with `days` in place of `field`: `{ "name": "avgDays", "fn": "avg", "days": { "from": "created-at", "to": "completion-date" } }`; a row without either date is left out | on `main` |
| Keep or count only the rows that have no related rows | in a `where`: `"notExists": { "model": "vdr.submission", "match": { "item": "id" }, "where": { ... } }`; `exists` for the opposite | on `main` |
| Count only some related rows in a list column | a grid `counts` entry with a `where` of the same words: `{ "name": "overdue", "model": "vdr.item", "parent": "vendor", "where": { "status": { "ne": "Closed" }, "due-date": { "lt": "$now" } } }` | on `main` |
| Show the child rows of each row in one column (the members of each crew) | the `counts` entry with a `text`: `{ "name": "members", "model": "organization.crew-member", "parent": "crew", "text": "{employee} ({role})", "order": "employee" }` | on `main` |
| Save my photo or my drawn signature (protected images) | `image.save`: `{ "field": "file", "source": "file" or "drawn", "folder": "profile-photos" / "signatures" / "letter-images", "row": { "entity": "Employee", "property": "PhotoPath", "owner": "EmployeeId", "user": "employee" }, "maxFileMb": 10, "noRow": { "en": ..., "fa": ... } }`. An upload passes the upload guard (image profile); a drawn PNG data URL must hold PNG bytes. The image goes to the protected image store and its URL is written on the user's own row (owner = the user's employee or user id, never an id from the input). Returns `url` | on `main` (SCRUM-1173) |
| Check references on save, a value only when empty, a tree parent | the model says it: a lookup field refuses a row that does not exist (`requireActive`: or is inactive), a field that points to its own model refuses itself and its descendants; `fallbacks` of `record.create` and `record.update` fill what the form left empty | on `main` |
| Filter by a field of the parent row (members of active crews) | in a `where` the path through the lookup: `"crew.is-active": true`, `"crew.code": { "ne": "C1" }` | on `main` |
| A page or form parameter in a fixed `where` | `"discipline": "param:discipline"`, bound on the server from the filter of that name; a missing one reads no row, and an optional one (`"param:project?"`) drops only its own condition. A condition for "not given": `"$when": [ { "param": "status", "given": false, "where": { ... } } ]` | on `main` |
| "My rows" (my tasks, my profile) | in a `where`: `"employee": "$user.employeeId"`, `"assigned-to": { "ne": "$user.name" }`; resolved on the server, never taken from the address | on `main` |
| Composed label ("Code - Name") in a select, a lookup or a column | a label template `"{code} - {name}"`; a place may go through a lookup (`"{name} ({discipline.name})"`), and an empty place drops itself with the text that joins it | on `main` |
| A select over a subset, newest first or capped | `record-options` with `where`, `order` and `limit`; `keepCurrent` keeps the saved value in the list; `model` with `field` gives the choices of another model's lookup | on `main` |
| Compare two fields of the same row (low stock) | in a `where` the entry `"$expr": "row['on-hand'] - row.reserved <= row['reorder-point']"`; the database runs it | on `main` |
| Child rows seen only through their parent | `access.rows` of the child model, through the lookup to the parent | on `main` |
| A where with "this OR that", or "has no value" ("no related document, or the given one") | in a fixed `where` (grid, options, aggregate, row rule): `"$or": [ { "RelatedDocumentId": { "null": true } }, { "RelatedDocumentId": "param:id" } ]` keeps the rows that pass one of 2 to 10 branches; each branch is a where of the same grammar, ANDed inside, with no `$or` of its own and required parameters only. `{ "null": true }` keeps the rows without a value, `false` the rows with one (a property that can be empty). Checked at load; a branch is read under the same rights | on `main` (SCRUM-1194) |
| A where value read through another record | the path through the lookup, or `exists` with the other model | on `main` |
| A write right that differs per action, or a narrower read for some screens | `access.gates` of the model, named with `"gate"` by the write; a few fields for people without the read right: `access.grants`, used by a source with `"byGrant": true` | on `main` |
| Collect the open rows of other tables into child rows of one record (a handover "prepare") | step `record.createMany` ([guideline 15](../guidelines/15-engine-inputs-wave2.md)) | on `main` |
| A column worked out from the row (available = on hand - reserved, a status text, a flag) | record grid `"computed": [ { "name": "available", "expression": "row['on-hand'] - row.reserved", "texts": { ... } } ]`; a value that fails on a row leaves that cell empty | on `main` |
| An optional exact filter fed by a page parameter (a transaction type select that may be left empty) | url filter `f.transactionType=opt:{{params.transactionType|url}}`: an equality when the value is given (text in any case, numbers and dates by type), no filter at all when it is blank. A blank `eq:`, `ne:` or `in:` keeps its meaning (equals empty, not empty, none), so detail pages keyed by `eq:{{params.id}}` never widen to every row. Plain `f.x=value` stays "contains" for text | SCRUM-1177 (B9) |
| Copy a value from a related record on save, or work a value out | `action.steps`: `record.read` of the related record, `values.compute`, then the write with `"values": { "date": "step:reading.reading-date" }` | on `main` |
| Indicator bank, maturity model, survey | SCRUM-956, SCRUM-954, SCRUM-984 | planned |
| Hierarchy (RBS, OBS, knowledge tree) | record type with a `parentId` lookup to itself; the `record` grid reads it in tree order with `"tree": { "parent": "parentId", "label": "title" }` (children after their parent, siblings in the grid sort, each row with `depth` and `treeLabel`, the label indented by its depth and in the reader's language; a row whose parent is filtered out stands at the top; at most 2000 rows); the list column is `treeLabel` (not sortable or filterable), and "add under this node" is a row action to the create form with the parent prefilled (`/f/{form}?parentId={id}`). Moving a node is editing its parent | on `main` (SCRUM-1034) |
| Time-based reminders and escalations | `reminders` of the model (SCRUM-1210): `[ { "name", "when" (an expression over `values`, `today()`, `diffDays`), "to" (1 to 3 user fields), "title"/"message" (fa and en, `{field}` is the row's value, the Persian twin in Persian), "url" (local, `{field}` allowed), "where" } ]`; a daily run (`RecordReminders:RunAtLocalTime`, 07:00, on unless `Enabled` is false) sends an in-app notification to each person, one active per row and reminder (yesterday's is resolved first); workflow stage `timeoutHours`/`escalationRole` for a stage timeout; a notification designer is #61 | reminders and stage timeout on `main` |
| Report designer, snapshot and export | `file.export`, `pdf`; a snapshot that stays as it was is a child record type filled by a `record.createFrom` step after the report's `record.create` (source = the live register, `where`, `order`, `map`, `parent`, at most 500 rows), with rollup counts on the report (enterprise risk `erm-report-line`); designer #59 | export and snapshot on `main`; #59 planned |
| Help articles and reference procedures | `help` of the module | on `main` (SCRUM-985) |
| Reuse of another module's record | a `lookup` to its record type (same `appKey` core) | on `main` |

## 5. A table without a model (SCRUM-1398)

There is one data engine: the record engine over the models. A table that is already in the database gets a model by `storage.adopt.table` ([guideline 15](../guidelines/15-engine-inputs-wave2.md), "one data engine"); its lists, choices, totals and writes are then `record`, `record-options`, `record-aggregate` and `record.*`.

The words `entity`, `entity.create` and `entity.delete` stay only for the three uses listed under `entityEngine` in `plan/sheets/definition-ratchet.json` (create and delete of a role, the summary of the definition grants); `entity-options` gives the choices of a lookup to an entity. They get no new input, and `DefinitionRatchetTests` refuses a new use.
