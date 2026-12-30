# Build a module as data

For who builds or changes a module. A module is only definitions, no C#, Razor, script or style: the pattern is in [chapter 10](../guidelines/10-module-development-pattern.md#0-robust-flexible-dec-the-one-pattern-owner-2026-12-03-scrum-1038), every section of a definition in [chapter 14](../guidelines/14-four-kinds-structure.md). This page is one worked example. By subject:

| Subject | Page |
|---|---|
| Lists, choices, totals, conditions | [Reading rows](read-rows.md) |
| Saves, rules, numbers, steps | [Writing records](write-records.md) |
| Statuses, moves, votes, persons | [Workflows](flows.md) |
| Files, exports, imports | [Files and imports](files-and-import.md) |
| Old tables, shipped rows, upgrade | [Old tables and upgrade](adopt-and-upgrade.md) |
| One input: type, default, meaning, example | `python tools/definitions/inputs.py <key or word>` |

## 0. Before you start

1. Search Jira and `PEMS.Persistence/Definitions/System` for a module, list or page that already covers part of it.
2. Choose the **module key**: lowercase letters, digits and `-`, for example `tool-loans`.
3. There are two kinds of file: `model/core/<module>.<slug>.json` for each kind of record, `module/core/<module>.json` for the module. The workflow of a record stands in its model, a page over several models in `screens` of the module (2026-12-29).
4. Start with the model. Most modules need nothing else but the rights.

## 1. The envelope of a file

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

The path is the kind and the key. An unknown property is refused. Every text has fa and en, neither empty (rule: [chapter 01](../guidelines/01-engineering-standards.md)). No script, inline style or outside address.

## 2. Worked example: a tool loan register

People borrow tools; a loan is asked for, approved by the store keeper and closed on return. It takes one model and one module. A shipped example of the same size: `model/core/supply.annual-plan.json`.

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

- The table with its system columns is made at the start; a new field adds a column. Nothing is dropped.
- The addresses are the keys: `/p/tool-loans`, `/f/tool-loan`, `/f/tool-loan/{id}`. There is no route to write.
- A page and a form carry their own rows and save. `sources` and `actions` of the model are only for what several of its entries use.
- A page about one record stands in `detail`, further pages of the model in `views`.
- Write only what differs: the engine works out the rest from the fields. A piece used more than once stands in `shared` and is named with `use`.
- A number, a computed field, a total of child rows, a rule: [writing records](write-records.md), sections 2 and 3.

### 2.2 The workflow, in the same file

```json
"workflows": {
  "tool-loans.loan": {
    "title": { "fa": "تأیید امانت", "en": "Loan approval" },
    "payload": {
      "flow": { "slug": "approval" },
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
  }
}
```

The field `status` follows the workflow by itself. Who asked for the loan never approves it. More: [workflows](flows.md).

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

- A set grants only the rights it declares, to its own roles or to roles that are there. What an administrator changed stays.
- `contents` is written only for a definition whose key starts with the name of another module.
- **Starting rows** stand in `seed`: a list with `model` and `rows` (`key`, `values`). Rules: [old tables and upgrade](adopt-and-upgrade.md), section 3.
- **Help articles** are starting rows too: a list in `seed` that says `"use": "help.articles-of-a-module"` (see `erm-help` in `module/core/erm.json`), texts in fa and en. An article an administrator edited is kept.

### 2.4 A page over several models

Only when no model can hold the page, for example a dashboard: an entry in `screens` of the module, with its page in `pages` and the sources only it uses in that page. Its figures come from `record-aggregate`.

## 3. Which part gives what

| Need | Use |
|---|---|
| Lines of a record | a model with a `lookup` to the parent; in the form the field `itemRows` |
| A list B that depends on A | `dependsOn`, `dependsSource`, `dependsArg` of the form field |
| A field that is shown, required or read-only by status or role | `visible`, `requiredWhen`, `readOnlyWhen` of the form field, and a rule or gate that enforces it: hiding is not protecting |
| Who sees which records | `access.rowAccess` of the model |
| Found by the search on top of the page | `search` of the model |
| Found by meaning, or by the assistant | `index` of the model |
| Messages at a time | `reminders` of the model |
| A tree | a `lookup` of the model to itself and `tree` of the list |
| A matrix, a heat map | the component `matrix`; over records `def:entity-matrix` |
| Boxes in layers with arrows | the component `layered-diagram` |
| Figures and charts | the components `kpi-tile` and `chart` over `record-aggregate` |
| A record of another module | a `lookup` to its model; its rows are read under a right named on the part |
| A page, a list or a form of the module printed | `pdf` of the model |

Which component does what: [chapter 02](../guidelines/02-ui-and-components.md).

## 4. Check and ship

1. `python tools/unify/convert.py --check` and `python tools/unify/homes.py --check` (sections, one home for everything), `python tools/module-guard/guard.py --base origin/main` (languages, no module code).
2. Builds and tests: [chapter 05, "Tests"](../guidelines/05-environment-and-commands.md). A module of definitions brings no test of its own; the shared checks read every definition.
3. The pull request, Jira and the browser check: [chapter 00](../guidelines/00-task-lifecycle.md) and [chapter 07](../guidelines/07-qa-check-in-the-ui.md).
4. To switch a module off in an installation, publish its module with `"enabled": false`. Never delete its files.

## 5. When something is missing

Look it up first (`inputs.py`), then use, extend or create as [chapter 15](../guidelines/15-engine-inputs-wave2.md) says. Never add code for the module.
