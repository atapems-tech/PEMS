# 14. Four kinds, sectioned (model, module, workflow, screen)

Read this before you read or write a definition. The pattern and the home of each part stand in [chapter 10](10-module-development-pattern.md) section 0.2a; every input with its description stands in `PEMS.Application/Definitions/definition-catalog.json` (`python tools/definitions/inputs.py`), larger ones in [chapter 15](15-engine-inputs-wave2.md).

## 0. Only four kinds (owner 2026-12-18, 2026-12-28)

| Kind | Holds | Never holds |
|---|---|---|
| **model** | fields, storage, rules, numbering, access, lists, forms, detail, views, print, files, search, reminders, import, its workflows | a page over other models |
| **module** | menu groups, permissions, starting rows, settings, its screens | a list, form or rule of one model |
| **workflow** (`flow` in the files) | statuses, transitions, actors, votes, timers, effects | fields, pages |
| **screen** | one page over several models or none | anything one model can carry |

- **Only models and modules are files** (2026-12-29): `System/model/core/<module>.<slug>.json` and `System/module/core/<module>.json` under `PEMS.Persistence/Definitions`. A workflow stands in `workflows` of its model, a screen in `screens` of its module: `"<module>.<slug>": { title, description, payload }`.
- A held workflow or screen keeps its own kind and key (`core:flow:work.permit`) and its address. It is changed, drafted and published with its holder (`NestedDefinitions.cs`). It does not name its model: the place says it. One that a customer stored as a row of its own stays valid.
- **The editor is one workspace** for a module and its models. A new function goes into it, never onto a new page (2026-12-29).

## 0a. Rules for every new piece of work

1. Start from the model. A screen needs the reason in the pull request why no single model can carry it.
2. What one page or form uses stands in its entry; what several use stands once in `sources` or `actions` of the model. A model has no `pages` and no `forms`.
3. No call into module C#. No new use and no new input of the old `entity` words: records are read and written by `record*` over the model.
4. The pull request lists the engine parts and components the job improved.
5. Everything else (ladder, parity, unused inputs, simple code): chapter 10 sections 0.2 to 0.2e.

## 0b. Quality bar for a new or converted definition (owner 2026-12-18)

**Model**
- Every field is shown with a title in fa and en. A title is written only where it differs from the standard text of its name, a type only where it is not text.
- Storage is an own table, or `adopt` with the table and its columns. No entity class, configuration or migration.
- Who may use it is always said: in the model, by `of`, or by a group of its module. It gives exactly today's access; `everyone` only where every signed-in user has it today.
- The internal number of a record is not shown to users (2026-12-28).

**Workflow**
- Every transition names who may take it: a permission, actors or roles. Separation of duties stays on unless it is off today.
- Guards and conditions are expressions. Success and refusal texts are in fa and en.
- One that replaces a workflow with running approvals has `legacy`; count them before and after.

**Module:** it holds what belongs to no single model, and may be nearly empty.

**Rules over several records**
- "Only one live X for each Y" is a unique rule of the model, tested on SQL Server.
- When two records can stand for one need, store the link when a person connects them; a calculation trusts only linked pairs and shows the others as open.
- One quantity has one rule; a second feature takes it, and an invariant (ordered = received + outstanding) is its test.

**Before the push:** the checks of chapter 10 section 6. **Done:** used in a running main on a converted database; what was not tried is an open QA line. A fault found after the merge gets its check or its line in [chapter 13](13-known-pitfalls.md).

## 1. Rules

- **Envelope:** `kind`, `key`, `appKey` (always `core`), `version`, `title`, `description`, `payload`, at `{kind}/{appKey}/{key}.json`. The key of a model, workflow or screen is `<module>.<slug>`, of a module its slug.
- **Sections:** `payload` is a set of named sections, each of one type. Every section is optional: a missing one means the default, or off. Sections refer to each other by key and never copy.
- **A new section or input** is written once in `definition-catalog.json`, with its description in fa and en; a new section also in this chapter and in the places of [pitfall 115](13-known-pitfalls.md).
- **A key is an address and stays.** A key that must change goes through `moved-keys.json`.
- **Read-only basics (2026-12-27):** `readOnly` in the catalog names what no one changes in a published definition (module, slug, adopted table, the model of a workflow; for platform models also access, search and the type of a field). Publish refuses it and the editor shows it read-only with the reason. Nothing else is locked.
- **Size:** a file is at most 1 MiB and refused by the checks from 70% of it (`convert.py --check`, `SCRUM_1316_no_shipped_container_is_over_70_percent_of_the_store_limit`). It is split by its models.

## 2. Model, `model/<appKey>/<module>.<slug>.json`

| Section | What it is for |
|---|---|
| `model` | `titleField`, `icon`, flags (`singleton`, `system`), `options` (how a value list offers its rows) |
| `shared` | pieces written once and used in several places (2a) |
| `menu` | its place in the menu: `{ in, order }` or `{ links: [places] }` |
| `storage` | own table or `adopt` (11); `indexes`, `system`, `attachments` (13), `follows`, `persons`, `changed` |
| `fields` | slug, title, type, required, unique, default, choices, lookup, formula, rollup, who sees and edits it, help |
| `rules` | `validation`, `unique`, deny, compute |
| `numbering` | pattern and tokens; `numberingScope` counts per parent |
| `access` | `rights`, `permissions`, `rowAccess`, `everyone`, `derived`, `gates`, `grants`, `fixed`, `conditions`, `of` (12) |
| `list`, `detail`, `views`, `form` | its pages and forms, by address (2a) |
| `pdf`, `import`, `search`, `index`, `reminders`, `palette` | print layout; import of a workbook; global search; entry in the knowledge base; reminders; commands of the palette |
| `defaults` | what a new record starts with |
| `workflows` | its workflows, by key (3) |
| `sources`, `actions`, `components` | what several of its entries use, by key |

- **A changed field type makes a new column** and keeps the old values (`storage.changed`, 2026-12-26).
- **A definition names models and fields, never tables**: a lookup has `"target": "organization.employee"` and a `targetLabel` (a field, a template or a field one lookup further).

## 2a. An entry of `list`, `detail`, `views` or `form` (SCRUM-1328)

An entry is one page or form under its address, `/p/<key>` or `/f/<key>`. It says only what the fields do not say already.

```json
"list": { "shop-order": {
  "title": { "fa": "سفارش‌ها", "en": "Orders" },
  "columns": ["code", "unitName", { "key": "due", "width": 90 }], "buttons": ["open", "edit", "toggle"], "new": { "fa": "سفارش تازه", "en": "New order" },
  "rows": { "search": ["code"], "sort": ["-due"], "lookups": { "unitName": "unitId.title" } } } },
"form": { "shop-order": { "create": { "title": { "fa": "سفارش تازه", "en": "New order" } }, "edit": { "title": { "fa": "ویرایش سفارش", "en": "Edit order" } },
  "fields": ["code", { "field": "unit" }, "due"], "save": { "handler": "record.create" } } },
"detail": { "shop-order-details": { "title": { "fa": "جزئیات سفارش", "en": "Order details" }, "record": ["code", "unitName", "due"] } }
```

**An entry**
- **A line is a name, or an object with what differs.** Title, type, size, required and choices come from the field; `null` takes a default away.
- `rows` is the source of the page (key `<key>-grid` unless it says one); `save` the action of a form; `reads` and `actions` what only this entry uses. `parts` are the regions of a page that is no plain list or record. Any other property belongs to the page or form itself (`permission`, `openIn`).
- **A form that makes a record stands in the model of that record**, also when it is opened from another one.
- **A table inside another page** is a list of the model of its rows with `"table": "def:related-table"` (or `data-grid`, `def:entity-list`). A page shows it by `{ "component": "def:<key>", "asked": "?f.workOrderId=eq:{{params.id|url}}" }`. Columns and buttons of a model are never written in a page of another model.
- **A list with a filter or tiles beside it** keeps its `columns`, `buttons` and `rows`; the part `{ "id": "orders", "list": "data-grid" }` says where it stands.
- **An address of the model itself** (`/shop/order`): an entry whose key starts with the model key and a dot (`shop.order.list`, `.form`, `.detail`) arranges what the model derives; with `page`, `actionKey` or `save` it is one of its own.

**Titles and labels** (`StandardTexts.cs`)
- Without a text: the title of the field it names, else the standard text of the name in `PEMS.UI.Abstractions/default-texts.json` (`columns`; `states` for statuses, steps and choices), else for a choice its value. A page, source or action takes the title of its container; a form and a table keep their own. A decimal without a size has 18 digits, 2 after the point.
- A column with `key` stays as it is; `"header": ""` is a column without a header.
- A list whose rows are only opened has no `buttons`: the first column that always has a value is the link (`"href": "/p/x-details?id={id}"`). `buttons` are for what a user does to a row without opening it. `"buttonsShown": false` hides their column and keeps them in the definition. A list shown as cards keeps its button: a card has no column.
- A new standard text is the plain name of the thing in both languages. Before one changes, the definitions that rely on it get their label back.
- `"labels": "shop.order.state"` of a column and `"options": { "of": "shop.order.state", "only": [...], "any": {...} }` of a filter or field take the choices of a field; `"by": "slug"` posts the slug.

**Forms and steps** (`FormSteps.cs`, `StepShapes.cs`, `AskedField.cs`, `ModelFieldLines.cs`)
- `{ "field": "issue-date" }` fills that field under the name `issueDate` (`employeeId` for the lookup `employee`). `requiredText` is the message of every required field without its own.
- A write of a form needs no `map`: it saves every field the form asks. `"map": ["*", "isActive", { "note": null }]` is those, one more and one less. `writes` lists the fields a step writes.
- A parameter of a handler stands on the step itself (its parameter `values` is written `compute`). A step on the own model names no `model`; one that says no `id` takes the posted one.
- `"values": { "field": ["reason"], "step:v": ["note"] }` is a list by source. A posted value is there anyway: name it only to rename it. `texts` gives texts to `compute`.
- **A form or action that takes a step of the workflow** says `"step": "reject"`, a list (the first that is offered), or `{ "take": "reject", "comment": "reason", "values": {...} }`; `"take": "field:decision"` is the user's choice. The step runs after `save`, under its own permission.
- **The number of a record is no field of a form**: `"record": "id"`, or a list, names what the address brings.
- `"default": "settings['shop.settings']['days']"` starts a field with a setting. A setting always has its value: the default counts while no row is saved.

**Sources and row sets** (`SetShapes.cs`, `PartShapes.cs`, `StageShapes.cs`)
- A source with `stages` is a pipeline, with `measures` an aggregate; neither names a provider. `"opensRows": true` beside `permission`: that right opens the rows too.
- Names that repeat each other are a list: `"fields": ["issueDate"]`, `"map": ["title"]`, `"columns": ["code", { "itemName": "name" }]`, `"on": ["item"]`, `"measures": { "gross": "sum" }`.
- Words of expressions: `pick(row.kind, 'a', 'First', 'Other')`, `if(a, 'x', b, 'y', 'z')`, `given(a, b, '-')`, `dueState(row.due, 30)`, `sameText(a, b)`.

**Parts of a page** (`PartShapes.cs`, `FilteredParts.cs`)
- A part names what it shows: `"table": "/d/..."`, `"grid"`, `"record"`, `"chart"` or `"filters": [fields]`; `blocks` are texts and links, `tiles` figures, each of the `source` of the row or of its own. Any other part names its `component`.
- **What a part says beside its own words is what its component is given**: `{ "id": "open", "component": "button", "label": {...}, "href": "/p/orders" }`. Its own words are `id`, `settings`, `bindings`, `visible`, `tab`, `col`, `row`, `card`, `permission`; only an input with one of these names stands in `inputs`.
- `buttons` are the buttons of the rows, `inputId` is another id of the component.
- `"filtered": true`, or the names of the filters: its addresses follow the filters of the page.
- The record of a part is the row with the `id` of the page; `idField` and `id` say another one. A tab says its label and icon on its first part; the later parts write only its `key`, and `countInTab` where they need it.

**Written once, used in several places** (`SharedPieces.cs`, `ModulePieces.cs`, `BorrowedModelParts.cs`)
- `"shared": { "columns": [...] }` names a piece, `{ "use": "columns" }` stands for it, `{ "use": "module.name" }` for one of a module. What stands beside `use` differs; `more` lets a list go on; `with` fills `{word}`; `{ "each": [...], "part": {...} }` repeats a part; `let` names an expression.
- `access` of a module gives a group of models one access: `"settings": { "models": [...], "permissions": {...} }`. A model no group names is opened to nobody by it.
- `"access": { "of": "shop.order" }` and `"choices": "shop.order.priority"` take a part of another model, only where a change of one must change the other.
- Share what means the same, not what is equal by chance.
- **Simple, consistent, easy to understand: these come before short** (owner 2027-01-01). Take a repeat out when the piece has a clear name and the place still reads by itself. A repeat may stay when sharing it would send the reader from place to place. Repeats need not be identical, they are consistent: the same form, the same word for the same thing and the same order of thought; what differs is what the place really needs.
- **The same thing has one form and one word.** `tools/unify/shorten.py --check` (every form) and `persian_words.py --check` (every word; its list `same` says which of two Persian texts is used) hold that; both are part of `score.py --ready`. A form that is found in two ways becomes a rule there, for all definitions at once. The number of lines is no aim.

**Rules, grants, rows, files**
- A unique rule with `"whenChanged": true` is asked in an update only when one of its fields changes; with `"set": "form"` only by writes that say `"rules": "form"`; with `"own": true` only for a row its `where` holds.
- One grant may name several `roles` and `permissions`. `"stages": ["planned"]` in `legacy` lists stages that kept their name; `"views": ["orders"]` names views by key.
- Starting rows as a table: `"columns": ["key", "name"], "rows": [["PUMP", "Pump"]]`; a row of another length is refused.
- **Nothing shown is lost:** publish refuses a form field no step reads and a part in a region the layout does not have. **Nothing spare:** what the engine takes anyway is left out.
- What fits in 170 characters stands on one line. `tools/unify/shorten.py --write` writes all these forms, only where the definition stays the same; `spare`, `shared_pieces` and `named_choices` find the rest. Prove it with `readable.py --compare <revision>`.

## 3. Workflow, in `workflows` of its model

| Section | What it is for |
|---|---|
| `flow` | name, slug, description, start; `of` when it stands beside the model's own workflow |
| `shared` | its own pieces |
| `facts`, `rows` | named values its conditions read; for a workflow whose statuses and transitions are rows of two models |
| `statuses`, `transitions` | the life cycle; a `title` in fa and en each |
| `actors`, `timers`, `effects` | who, when, what follows |
| `legacy` | only for approvals that ran before it: old key and stage map |

- A vote may be `perRole` (one vote for each role of a user) and `eachVote` (its effects run with every vote).
- `"lifecycle": "flow"` or `"legacy"` on a transition: only for a record started here, or only for one carried over.

## 4. Screen, in `screens` of its module

Sections: `screen` (purpose, route, permission, `openIn`), `shared`, `menu`, `pages`, `forms`, `sources`, `actions`, `components`. A screen is one page. A dashboard is a screen; a list, form or detail page of one model never is. What belongs to no page stands in the module.

## 5. Module, `module/<appKey>/<slug>.json`

| Section | What it is for |
|---|---|
| `module` | `slug`, `enabled`, `order`, icon, licence (switch: chapter 10 section 5a) |
| `release` | its version, the product versions it fits, what is new ([chapter 17](17-versions-and-releases.md)) |
| `contents` | only the models, workflows and screens whose key starts with another module |
| `access`, `permissions` | who uses its models, by group; permissions, roles, grants, separation of duties |
| `menu` | its submenus, each once, with `items` for headings and links. A menu row an administrator changed keeps winning |
| `screens` | its pages over several models or none (4) |
| `settings` | what the shell and the engines read of a module (`ModuleSettings.cs`) |
| `seed` | the starting rows of its models, written in their order |
| `shared`, `forms`, `sources`, `actions`, `components` | what several models of the module use |
| `layouts` | page layouts; the product keeps its own in `admin` |

The module `core` holds what belongs to no module of its own.

## 6. Parts and heads

- **Part:** an entry by key of `pages`, `forms`, `sources`, `actions`, `components`, `layouts`, `permissions` or `seed`. **Head:** all the other sections; the engines ask for it by the kind.
- **A filled place nothing reads** gets a problem in fa and en at save (`unread-section`, `unknown-property`). What was published before is only named at the start.

## 7. The home of a part

The rule stands in [chapter 10](10-module-development-pattern.md) section 0.2a. `python tools/unify/homes.py --move <module>` moves a source or action and proves that the engines are given the same.

## 8. The tools

`convert.py --check` proves: every file is a model or a module at its path, with known sections; every part, workflow and screen is held once; every definition is in one module; nothing is said twice; menus are sound; no file is too large. The other checks: chapter 10 section 6. The tools' own test: `cd tools/unify && python -m unittest discover -p "test_*.py"`.

## 10. Storage and updates (SCRUM-1315)

- **One row for each file.** The engines read parts, workflows and screens from an index of the published rows (`DefinitionSectionIndex`), rebuilt at a publish. No part of a definition is read from program files at run time (`code_faults.py`, class h); the files are seeds ([chapter 05](05-environment-and-commands.md), "Seeds and migrations").
- **An update works part by part** (`DefinitionMembers.Upgrade`). The parts a customer changed or removed stay; all others are new. A changed head still gets what the product adds (`DefinitionAdditions`); a changed `access` stays whole.
- **A part that moved takes the customer's change with it** (`MovedMembers`); what cannot be carried is named in the log.
- **A definition no longer shipped is archived** only when it is the product's, untouched, without a draft, and serves nothing any more.
- **One check** for validate, publish and change set (`CheckDraftAsync`); the two-person rule holds for parts too.
- **One lookup** finds the holder of a key for editor, history, export and preview (`ServedDefinitions`): what is shown is what is changed. Save, discard, roll back and reset of a part change only that part. A short entry a customer changes by its key is written out in full, and an update keeps it.
- **What follows a publish is told once, after it is final** (`IDefinitionsChanged`).
- The conversion of an older database: chapter 10 section 0.2a rule 5.

## 11. Adopted tables (SCRUM-1323)

- **`"adopt": { "table": { "name", "key" }, "columns": {...}, "system": [...] }`**: a field is the column of its own name (`OrderDate` of `order-date`); `columns` names only the others, `own` the fields added later. No C# list of tables exists.
- **One writer for each table.** Columns every model shares belong to one model; a second module adds its own row rule and gates to it ([pitfall 113](13-known-pitfalls.md)).
- `system` lists the system columns the table has; one with other names maps each, `null` where it is missing.
- **Stored old values stay:** `"status": { "column": "Status", "values": { "under-review": "UnderReview" } }`. Reads give the slug, writes store the listed value.
- **Every write leaves an audit row in its transaction** (`RecordAudit`), with the actor or `system`. A field with read roles of its own shows `[changed]`. An adopted table keeps local time, an own table UTC.

## 12. Access of a model and small inputs (SCRUM-1250)

- **`everyone`**: `read`, `create`, `edit`, `steps` for every signed-in user; row rules, field roles and the workflow still decide, a deny wins. Delete is never opened this way.
- **`derived`**: what the engine derives: `"none"`, one verb or a list (`read`, `create`, `edit`, `delete`, `export`, `toggle`, `transition`). Without it: everything. `derivedOff` is only read.
- **`fixed`**: access that comes with the product and that no stored change replaces. **`grants`**: who may read a few named fields without the read right. **`gates`**: named write rights by permission, membership or a condition of `conditions`.
- **`"labelWith": "model"`** on a lookup: its label is read with the right of the model that has the field.
- Numbering `{field:project.id}` counts per looked-up row. `search.project` and a list in `search.subLabel` narrow and describe a hit. A field default `"$employee"` is the user's employee. `as` of a grid gives a column a second name. A `where` takes `{ "status": { "notIn": [...] } }`.

## 13. The files of a record

- **`storage.attachments`**: `{ "link": "OrderId", "folder": "shop", "profile": "attachment", "maxFileMb": 20 }`; `link` is the column of the platform's one file table that holds the record's id.
- **List:** the provider `record-attachments`. **Upload:** the handler `record.attach`; it asks in this order: a file, the limit, the upload guard, the record and its row access, then it stores.
- **Download:** a file opens for whoever may read its record. **A file no published model opens is closed.** Several models on one column must all allow it. A removed record shows and takes no files.
- **`access` in `attachments`** decides alone, in the words of `rowAccess`. Where one table is the base of several kinds, each kind declares it, never the model of the base table.

## The editor meets the catalog (SCRUM-1547)

The one screen of the editor draws everything from `definition-catalog.json`, so a new input is in the editor as soon as its line is right:

- a `description` in `en` and `fa`, a name in `default-texts.json` (`inputName.*`) and, for each value of an `enum`, a `choiceName.*`;
- a section says its `tab`; `of` (`fields`, `models`, `statuses`, `permissions`, `roles`) offers the names there are; `names` does it for the names of a map: `"fields"` offers them, `"address"` makes an address of what is typed, a text in `en` and `fa` explains them;
- `for` (`{ "kind": ["notify"] }`) keeps an input to the parts it says something in; `asText` gives the reason why a part is only edited as text.

`python tools/definitions/editor_places.py` names an input without a place; `--shipped` names what a shipped definition says and the catalog does not know. Both stay at 0.
