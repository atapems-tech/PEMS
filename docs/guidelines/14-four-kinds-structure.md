# 14. Four kinds, sectioned (module, model, flow, screen)

Owner decision 2026-12-14 (SCRUM-1313). Every definition is one of four kinds: **module**, **model**, **flow**, **screen**. The step that made
them was a mechanical move only: no payload, address, permission name or text changed. This
chapter is its spec, and every later agent reads and writes definitions by it.

## 0. Only four kinds (owner 2026-12-18)

A definition is a **module**, a **model**, a **flow** (workflow) or a **screen**. Nothing else is accepted: no fifth kind of file, store table, C# list or JSON written inside C#.

| Kind | Holds | Never holds |
|---|---|---|
| module | name, order, switch, menu, permissions, seed rows, help, contents of the module | a model's list, form or rules |
| model | fields, storage (own table or adopted), rules, numbering, access, list, form, detail, views, pdf, attachments, search, reminders, import | a page that joins other models |
| flow | statuses, transitions, actors, votes, timers, effects, the cut-over of running approvals (`legacy`) | fields, pages |
| screen | only a page that joins several models or none (home, dashboards, reports across modules) | anything one model can carry |

The other names the engines still know (page, form, data-source, action, route, menu, component, layout, help-article, permission-set, reference-data, record-type) are **member types inside the four kinds**, never their own definitions. `record-type` is only read to convert; nothing new is written as one.

## 0a. Rules for every new piece of work

1. **Start from the model.** If one model can carry it, it goes into that model's sections. A screen is the last choice, and the pull request says why one model cannot carry it.
2. **Improve lightly, reuse, and only then create (owner 2026-12-18).** For each need, first find the closest existing engine part, section, input or component. Improve it lightly (a generic, backwards-compatible input or setting, with its test) so that it fits, and reuse it. Create a new engine part or component only when nothing close exists, and say in the pull request which existing parts were considered. Never write module C#. Never fork a near fit.
3. **No calls into module C#.** New definitions use no `operation.invoke`, `operation`, `operation-options`, `function.call`, `computed` or `computed-options` pointing at a module. The module-code lock refuses them, and its message names the pattern to use.
4. **No new old-style members.** New work adds no `pages`, `forms`, `sources` or `actions` member to a model or module (one that has to stand there is written short, section 2a). It fills `list`, `form`, `detail`, `views`, `pdf`, `rules` and `access` (section 2a says how an entry is written). SCRUM-1328 turned every old page and form of a model into such an entry. A `sources` or `actions` member stays only when a page or form outside the model also uses it, or when code asks for it by name; `tools/unify/old-members.md` lists each one with its reason. A page or form that comes back as a member (an edit by its old key) is turned again by `python tools/unify/readable.py --convert <module>`.
5. **Wire before you build.** An engine input counts only when a shipped definition uses it in the same train. An input with no user is not merged.
6. **Done means deleted and used.** A module job is done when its C# folder, contracts, seeders, texts and menu code are gone and its pages work in a running main on a converted database.
7. **Behaviour stays.** A conversion keeps today's access, steps and texts. A behaviour change is a backlog issue, not part of the conversion.
8. **Each module leaves the engines better.** At the end of a module, its pull request lists the engine parts and components it improved, and the inputs it now uses. The next module starts from them. Engines grow more reusable module by module; they do not grow a part per module.
9. **Touch a piece of code once per module.** Plan all engine changes a module needs first (`plan_check.py <module>`), then make them together, one engine file once, before the definitions. Do not refactor or optimize code that a later step deletes (the old entity engine, the old workflow platform, cut-over code). Do not reopen a part another module just finished unless the new need cannot be carried another way, and then extend it, do not rewrite it.

## 0aa. Principles for every change, new work or modification (owner 2026-12-21)

Each change, by any agent, is measured against these, and nothing goes backward:

1. **Reusable.** A generic engine input or component serves every module; no module, model or table name in an engine or component, no slug condition, no one-off branch.
2. **Editable in the database.** Everything specific is data in the four definitions (inputs, flags, names, fragments), so an administrator changes behaviour without a build.
3. **Simple.** The logic is as simple as it can be and the cores of engines and components stay small: no growing special cases, no second way to do what one input already does.
4. **Flexible UI/UX by components.** A screen need is met by a new or improved component with inputs, never by page code; components stay generic and look-and-behave the same everywhere.
5. **Mostly definitions and generic parts.** Work is adding or editing definitions, making components, improving engines, components and definition structures; module C# and one-off code are the minimum possible.
6. **Every task levels up.** It leaves engines and components more generic and the non-reusable patterns smaller, never larger and never copied into new work. New features use the new pattern only; touching old code that needs a better pattern raises it.
7. **Nothing goes backward.** No capability, access or behaviour is lost (parity), no check is deleted without being mapped to a definition or test, no bypass and no dead or unpatterned code is left; the reviewer reads the diff for 'did the bad pattern shrink and did the core get simpler' before the pull request.

## 0b. Quality bar for a new or converted model, flow and module (owner 2026-12-18)

A new or converted definition is merged only when every line holds. Nothing that broke before may break again: each line below exists because it went wrong once ([chapter 13](13-known-pitfalls.md)).

**Model**
- Key `<module>.<slug>`. Every field has a type and a title in fa and en. `titleField` is set.
- Storage is explicit: an own table for a new model, `adopt` with a column map for an old table. No new EF entity, configuration or migration for a module.
- Rules, numbering, search, reminders and attachments are model sections, not C#.
- `access` is explicit. It gives exactly today's access, no wider and no narrower. `everyone` is used only where every signed-in user has that access today.
- `list`, `form` and `detail` sections carry the pages. No `pages`, `forms`, `sources` or `actions` member is added (rule 4 of section 0a).
- It calls no module C#.

**Flow**
- Uses the statuses and transitions shape. No `stageType`.
- Every transition names who may take it: a permission, actors or roles. Separation of duties stays on unless it is off today.
- Guards and conditions are expressions. Every text, including success and refusal messages, is in fa and en.
- A flow that replaces an old one has a `legacy` block, so running approvals are cut over. Their count before and after is recorded.

**Module**
- Has its menu, permissions, seed rows, help and order.
- Has no folder in `PEMS.Web/Functions`, no seeder, no resource texts and no menu in C#.
- A converted module deletes all of these in the same train.

**Screen**
- Only for a page that joins several models or none. The pull request says why one model cannot carry it.

**Checks before push**
- Run `guard.py`, `module_code.py --explain`, `plan_check.py <module>` and `tools/unify/convert.py --check`. Every JSON file must parse.
- Light spec tests: the definition validates, round-trips and does what the old one did (the surface parity test for a converted page).
- The train builds once. Heavy tests wait for the owner.

**Done**
- The definitions are used in a running main on a converted database, the old C# is deleted, and only then is the issue moved to In Review.
- A new engine input is merged only together with the definition that uses it.

**Keep it from coming back**
- Every bug found in review or after a merge gets a numbered line in [chapter 13](13-known-pitfalls.md). Where a script can check it (guard, lock, convert check), the check is added in the same pull request.

## 0c. Fixing the past (state at main `d7cc7ca9`, 2026-12-18)

| What is not yet in the four-kind target | Count | Fixed by |
|---|---|---|
| Old-style members in screens: pages, forms, sources, actions | 364 / 557 / 839 / 762 | the module conversion of their module: each becomes a model section, or the screen stays for a cross-model page |
| Old-style members in models | 57 / 70 / 266 / 59 | the same, into `list`, `form`, `detail`. Done with SCRUM-1328: 0 / 0, and 665 sources and 263 actions that more than their model uses (`tools/unify/old-members.md`) |
| Old-style members in modules | forms 70, sources 162, actions 100 | the same |
| Models with a `list` section | 40 of 213 | every converted model gets `list`, `form` and `detail` |
| Flows still in the old stage shape | 32 of 46. Done with SCRUM-1399: 0 | `ShippedApprovalFlowsTests` refuses a new one |
| Definitions that call module C# | about 1,400 calls | they go to zero, module by module |
| Component templates and layouts the product brings along | 15 files beside the four kinds. Done with SCRUM-1485: 0 | members of the module `admin` (`components`, `layouts`), changed and upgraded like every other member |
| Old `Definitions` table read as a fallback by the store | 1 fallback | removed when no row is read from it |

The order is the module order of the plan. A module is not "partly fixed": all its rows above go to zero in one train.

## 1. Rules

- **Model first** (owner 2026-12-16, [chapter 10 section 0.2a](10-module-development-pattern.md)): the architecture is based on the model and its flow. Forms, lists, the
  detail page, actions, rules, access, print layout, import and texts are sections of the model. A screen is only for a page that joins several
  models or none. The member sections `pages`, `forms`, `sources` and `actions` hold old payloads. A finished model has no
  `pages` and no `forms`; a `sources` or `actions` member needs its reason (rule 4 of section 0a). New work fills `list`, `form`, `detail`, `views`, `pdf`, `rules` and `access`, and adds no new old-style member.

- **Envelope:** each file keeps the envelope `kind`, `key`, `appKey`, `version`, `title`, `description`, `payload`, at
  `PEMS.Persistence/Definitions/System/{kind}/{appKey}/{key}.json` (the module guard's path rule). The key of a model, flow or screen is
  `<module>.<slug>`; the key of a module is its slug.
- **Sections:** `payload` is a set of named sections, each of ONE object type. Never merge different types into one section.
- **Optional:** every section is optional. A missing section means the default, or off. Engines skip it and never fail on it.
- **References:** sections refer to each other by slug or key and never copy each other.
- **Texts:** texts are `{ "en", "fa" }`.
- **Extensible:** a new section or property may be added when a later step needs it. Add it to this chapter (and to the spec brief) in the
  same commit; the converter refuses a payload property it has no row for (`HEAD_MAP`), so a new one is added there too.
  SCRUM-1358: the section names live in `PEMS.Application/Definitions/definition-catalog.json` (the engines' section table and the definition
  editor read it); a new section, and a new input of a section, is written there with its description in en and fa (chapter 15, last section).
- **Old payloads move unchanged** into their section, keyed by their old key. Every old address keeps working: `/p/{key}`, `/f/{key}`,
  `/d/{key}` and `/a/{key}` resolve to the section that now holds that key (the section loader of SCRUM-1313 indexes the sections).
- **One container per old file.** Every old file lands in exactly one container. `python tools/unify/convert.py --check` proves it (SCRUM-1318:
  on the containers as they are, so it holds after every later edit).
- **Size:** a container is at most 1 MiB (`DefinitionLimits.MaxPayloadBytes`, the module guard). The converter reports a larger one as an
  exception, and an agent moves members out by hand (section 6). SCRUM-1316: a container over 70% of that limit (734003 bytes) is a problem
  of `convert.py --check` and fails the light test `SCRUM_1316_no_shipped_container_is_over_70_percent_of_the_store_limit`; move members to
  another container (an area module or screen, section 7) before it grows near the limit.

## 2. Model, `model/<appKey>/<module>.<slug>.json` (old record-type and model)

| Section | Contains |
|---|---|
| `model` | `module`, `slug`, `titleField`, `icon`, flags (`singleton`, `system`), `workflow` (the slug of its flow), `legacy` (old `recordType` or entity key; a converted model's table move; a deny stored for the old record type or its choice lists still closes the model), `origin` |
| `storage` | own table, or `adopt` (entity + column map); `changed` (what a changed type does with the values, chapter 15); `indexes`; `system` columns; `attachments` (the files of a record, section 12); `follows` (a row for every row of a platform table) |
| `fields` | list: slug, title, type, component, required, unique, default, choices (`slug`, `title`, and `value` when an old table keeps another word), lookup, formula, rollup, file profile, view/edit (roles + statuses), help |
| `rules` | `validation` (old `rules`), `unique` combinations, deny, compute |
| `numbering` | pattern and tokens |
| `access` | `rights`, `permissions` (old record-type `permissions`; on a model it names the permissions of its module for read, create, edit and delete in place of its own, without `rights`), `rowAccess`, `everyone` and `derivedOff` (SCRUM-1250, section 12), `phaseAccess`, `grants` and `fixed` (guideline 15) |
| `list` | the list pages by address (section 2a); `page` (old `listPage`): the address of a list that stands elsewhere |
| `form` | the forms by key, each with the action it saves with (section 2a) |
| `detail` | the pages of one record by address (section 2a); `page` (old model `detailPage`, SCRUM-1250: the page with `{id}` a record's links open) |
| `views` | the other pages of the model by address: dashboard, board, calendar, report (section 2a) |
| `pdf` | template, paper, header/footer, sections of field slugs |
| `reminders` | old `reminders` |
| `search` | old `search` |
| `index` | `{ target: knowledge-base, type, text: [fields], plain: [fields with HTML] }`: the entry a written record leaves in the knowledge base (SCRUM-1250 wave 2f; guideline 15) |
| `defaults` | old record-type `defaults` |
| `seed` | shipped rows (old reference-data whose target is this model or record type), by old key |
| `pages` | old page payloads owned by this model, by old key |
| `forms` | old form payloads owned by this model, by old key |
| `sources` | old data-source payloads owned by this model, by old key |
| `actions` | old action payloads owned by this model, by old key |

## 2a. An entry of `list`, `detail`, `views` or `form` (SCRUM-1328)

An entry is one page or form under its address: `/p/<key>` or `/f/<key>`. It says only what the fields of the model do not already say. `ModelSections.cs` gives the engines the page, form, sources and actions from it; every input is in the catalog (`model.page`, `model.form`, `model.rows`, `model.action`).

```json
"list": {
  "shop-order": {
    "title": { "fa": "سفارش‌ها", "en": "Orders" },
    "columns": ["code", "unitName", { "key": "due", "width": 90 }, "isActive"], "width": 120, "buttons": ["open", "edit", "toggle"], "new": { "fa": "سفارش تازه", "en": "New order" },
    "rows": { "search": ["code"], "sort": ["-due"], "lookups": { "unitName": "unitId.title" } }
  }
},
"form": { "shop-order": { "create": { "title": { "fa": "سفارش تازه", "en": "New order" } }, "edit": { "title": { "fa": "ویرایش سفارش", "en": "Edit order" } }, "fields": ["code", "unitId", "due"] } },
"detail": { "shop-order-details": { "title": { "fa": "جزئیات سفارش", "en": "Order details" }, "record": ["code", "unitName", "due", "isActive"] } }
```

- **A line is a name, or an object with what differs.** Title, type, size, required and choices come from the field. A property written as `null` takes a default away.
- **`rows`** is the source of the page, `<key>-grid` unless it says another `key`. Without more words it reads every field of the model.
- **`save`** (in the form, or in its `create` and `edit`) is the action the form saves with. The buttons `open`, `edit`, `toggle` and `delete` need only their name.
- **`reads`** and **`actions`** hold the other sources and actions that only this entry uses, by key. One that another container uses too is a member of the model.
- **Any other property** of an entry is a property of the page or form itself (`permission`, `openIn`, ...). `parts` are the regions of a page that is not a plain list or record.
- **A table inside another page** (SCRUM-1428), such as the tasks on the page of a work order, is a list of the model of its rows with one property more: `"table": "def:related-table"` (or `data-grid`, `def:entity-list`),
  the component it is shown with; `settings` are that component's settings. It is no page. Any page shows it with `{ "id": "tasks", "component": "def:work-order-tasks", "inputs": { "asked": "?f.workOrderId=eq:{{params.id|url}}" } }`:
  `asked` is the query added to the address of its rows, left out when it shows every row. The part keeps what belongs to the page (`tab`, `col`, `card`, `visible`, `permission`). Its source has the key of the
  table when `rows` names none. The columns and buttons of a model are never written in a page of another model.
- **A list with a filter, tiles or links beside it** keeps its `columns`, `buttons` and `rows` like any list; the part `{ "id": "orders", "list": "data-grid" }` says where it stands and which component shows it (`def:entity-list` or `data-grid`). The List tab of the designer edits both kinds alike. A list never hides its columns inside a part.
- **One home (rules 1 to 3 of section 7).** `tools/unify/readable.py --convert <module>` moves a page into the model its list shows, a form into the one model it saves, and a source or action into the only model that names it; `--compare <revision>` proves that no address, page, form, source or action changed. A form that makes a record stands in the model of that record, also when it is opened from another one: the notice to proceed of a contract is a form of `supply.contract-ntp` (SCRUM-1430). There the tab Form of the designer can give it a new field; of several records a form makes, the one of its own model gets the field.
- **An edit by an old key** (the page designer, a customer's change) writes the entry out as members and takes it away, so a definition stands in one place. An upgrade keeps that member and brings the rest.

### The short form everywhere (SCRUM-1429)

```json
"form": {
  "employee-certification-add": {
    "title": { "fa": "افزودن گواهینامه", "en": "Add a certification" },
    "requiredText": { "en": "{label} is required.", "fa": "{label} الزامی است." },
    "fields": [{ "field": "employee" }, { "field": "issue-date" }],
    "save": { "steps": [{ "handler": "record.create", "writes": ["employee", "issue-date"] }] }
  }
}
```

- **A short member.** An entry of `pages`, `forms`, `sources` or `actions` of any container without a `payload` is written like an entry of the model: its properties stand beside `title`; `version` is 1 and the description is the title when they say nothing else. A page names its `layout` itself. One with a `payload`, or with an `appKey`, stays the whole document, and both kinds may stand beside each other.
- **`{ "field": "issue-date" }`** in a form fills that field of the model under a name of its own: `issueDate`, or `employeeId` for the lookup `employee`. Label, kind, size and `required` come from the field.
- **`requiredText`** is the message of every required field that has none of its own.
- **A write of a form says no `map`** (`AskedField.cs`): `"save": { "handler": "record.create" }`, or a step of it on the rows of the model, saves every field of the model the form asks. An update leaves out a line that
  is `readOnly`, a mode what it takes away. `"map": ["*", "isActive", { "note": null }]` is those, one more, and one less.
- **The values of a step from one source are a list** (`StepShapes.cs`): `"values": { "field": ["reason"], "step:v": ["note"] }` is `"reason": "field:reason", "note": "step:v.note"`.
  A step has every posted value anyway: name one only to give it another name, or to empty the field of an update when it was not posted.
- **A text of `values.compute`** is in `values` for the conditions and values of the same step: `"texts": { "none": {...} }, "compute": { "comment": "given(values.comment, values.none)" }`.
- **A row set says a name once** (`SetShapes.cs`): `"fields": ["id", "workOrder"]`, `"on": ["item"]`, `"by": { "order": "orders" }`, `"measures": { "gross": "sum", "lines": "count" }`,
  `"codes": { "blocking": ["row.issues", { "Missing": "isEmpty(stock)" }] }`. `tools/unify/step_shapes.py --write` writes them.
- **`"opensRows": true`** beside the `permission` of a source: the same permission opens the rows it reads.
- **A value list says in its model how it offers its rows**: `"model": { "options": { "value": "code", "order": "display-order" } }` is what `module.model.options` answers (the id by the title field when nothing is
  said); a choice field names the model as its `list`. The old `<record-type>-options` answers with the same by itself.
- **The choices of a field are not written again** (`ChoicesHydrator.cs`): `"labels": "warehouse.irn.state"` of a column, `"options": { "of": "warehouse.irn.state", "only": ["submitted", "draft"], "any": { "fa": "همه", "en": "All" } }`
  of a filter or a form field, with the titles of the model or its flow and the word the table keeps. `tools/unify/named_choices.py --write <module>` names those that say the same.
- **A field of a `record`** has the title and the type of the field of the model its rows give under that name (`startDate` of `start-date`).
- **`writes`** in a step lists the fields the step writes from the form fields that fill them; `map` and `values` say only what differs. A step on the rows of the own model (`record.create`, `record.read`, `record.update`, `record.delete`) does not name the model.
- **A part without `component`** is texts and links (`{ "id": "back", "blocks": [...] }`) or a row of figures of one source (`{ "source": "/d/team?f.id={{params.id}}", "tiles": [{ "id": "code", "value": "code", "label": {...} }] }`).
- **`storage.adopt.same`** lists the fields whose column has their own name (`OrderDate` of `order-date`, `SupplierId` of the lookup `supplier`); `columns` names only the others.
- **Default labels (SCRUM-1443).** A label is written only where it says something else than its name does. In a database it may still stand everywhere, and what is written wins:
  - A field of a model without `title`, and a form line, a filter or a shown field without `label`, has the title of the field it names, else the standard text of its name: `columns` of
    `PEMS.UI.Abstractions/default-texts.json`, where `status`, `statusText` and `status-id` are one name. A choice or an option without a text shows its `value`.
  - A column of a table among other parts is a name or `{ "field": "due", "width": 90 }`: title and type come from the model when its source (`/d/<key>`) stands in the same container and reads the rows of that model.
    A column with `key` stays as it is; the grid heads it with the standard text of exactly that key, else with the key. Write `"header": ""` for a column that shall have no header; a header left out is not an empty one.
  - A column, a shown field or a filter that nothing nearer names (its rows come from another source, the value is worked out) has the title of the field of the own model it is the camel case of.
  - A page, a source or an action without `title` has the title of its container, a page with its description too. A form and a table keep their own title.
  - A new standard text must be the plain name of the thing in both languages. Before one is changed or taken away, the definitions that rely on it get their label back (`tools/unify`).
- **Short steps (SCRUM-1444, `StepShapes.cs`, `tools/unify/step_shapes.py`).** A parameter of the handler stands on the step itself, without `parameters` (its parameter `values` is written `compute` there, because `values` are what
  the step is given). A step on the rows of the model it stands in names no `recordType`. `id` is the value `id`, and a step that works on one record and says none takes the posted one.
- **Names that repeat each other are a list** (`ModelFieldLines.cs`, `tools/unify/name_lists.py`). A name in camel case stands for the field of that name: `issueDate` is `issue-date`, `supplierId` the lookup
  `supplier` of the model. `"fields": ["issueDate"]` of a source reads the field under that name (a source without `fields` says it in `"as": ["issueDate"]`), and `"map": ["issueDate", "title"]` of a write fills
  both. `"columns": ["code"]` of a join or a union takes the column under its own name. An object in the list holds the names that say something else: `["code", { "itemName": "name" }]`.
  `"first": ["failed"]` of `rows.read` is such a list too.
- **The record of a part** (`"bindings": { "record": { "source": "/d/order" } }`) is the row with the `id` of the page; `idField` and `id` say another one.
- **Old names of a converted model**: `legacy.columns` names only the old names that are not the camel case of the field (`LegacyShapes.cs`). `recordType`, and `workflow` of a flow,
  is written only when the old name was not `shop-order` for `shop.order`; `"legacy": true` says that nothing else changed. A view is its key (`"views": ["orders"]`), and `"stages": ["planned"]` of a flow lists the stages that kept their name.
- **A form that takes a step of the flow** (`FormSteps.cs`, `tools/unify/form_steps.py`) says `"step": "reject"`, or a list of which the first step that is offered is taken. The step runs after those written in `save`, on the posted record,
  and gets every field of the form under its own name. An object says what differs: `{ "take": "reject", "comment": "reason", "values": { "note": null } }`; `"take": "field:decision"` is the step the user chose in that field.
  Such a form says only its own words: `"order-close": { "title": …, "step": "close", "success": …, "fields": ["reason"] }`. What follows the step (`success`, `redirect`, `redirectBack`,
  `confirm`, `stepUp`, `roles`) stands beside it; without a line for the record there is a hidden one. It has
  one column (`columns`), its title on the button (`submitLabel`), saves under the `permission` of the step and goes back to the page of the record (`redirect`, the first page of `detail`); `null` leaves a default out.
- **An action that takes a step of the flow** says it the same way: `"letter-issue": { "title": …, "step": "issue" }`. The step runs after its own `steps`; the posted field with the reason is named in `comment`. It does not stand beside a `handler`.
- **A form field that starts with a setting** names it as an expression does: `"default": "settings['documents.settings']['answer-days']"`. The whole text is one setting; without a value the field starts empty.
- **The number of a record is no field of a form** (`FormSteps.cs`). `"record": "id"` names the record the form works on, a list several (`["id", "lineId"]`): a field of the model that the form fills (`"record": "work-order"`
  is posted as `workOrderId`), or a name of its own. Each comes with the address of the form (`/f/order-hold?id=12`) as a hidden, required number. A form with a `step` carries the record of the step by itself.
- **A part that follows the filters of its page** (`FilteredParts.cs`, `tools/unify/filtered_parts.py`) says `"filtered": true`, or names the filters it follows; each address of rows (`/d/...`) in it then asks `f.<name>` with the value of the page.
  The `args` of a list page say it the same way for its `url` and its `exportUrl`, and a table that is `asked` something writes `"asked": "?"`.
- **Written once, used in several places** (`SharedPieces.cs`, `tools/unify/shared_pieces.py`), in every kind of container:
  - the section `shared` gives a piece a name, `"shared": { "columns": [ ... ] }`, and `{ "use": "columns" }` stands for it. A piece that is a list goes into the list it is used in;
  - what stands beside `use` is what differs: an object goes into the object of the piece, any other value takes its place, `null` takes a line away;
  - `"more": { "fields": ["note"] }` beside `use` lets that list of the piece go on with these entries, also deeper in it: `"more": { "save": { "steps": [ ... ] } }`;
  - `"with": { "word": value }` fills `{word}` in the piece;
  - `{ "each": [ { "id": "ncrs", "title": {...} } ], "part": { ... } }` in a list is the part once per entry, with `{id}` and `{title}` of the entry;
  - `"let": { "due": "expression" }` names an expression, read as `let.due` in the object that says it and in all it holds. A later name may use an earlier one.
  - `shared_pieces.py --blocks 20` lists what stands in several places, `--share <file> <name> <pointer> <pointer>` writes it once and keeps what the container says.
  - `{ "use": "module.name" }` is a piece of the section `shared` of that module, for every model, flow and screen (`ModulePieces.cs`). Inside such a piece another one is named with its module too. A change of the piece
    reaches all of them at publish; a piece that is still used cannot be taken away. `shared_pieces.py --module <module> <name> <file>:<pointer> [...]` writes it. Use it for what means the same, not for what is equal by chance.
- **Who may use the models of a module, written once** (`ModulePieces.cs`, `shared_pieces.py --access <module> <group> <model> [...]`): the section `access` of the module,
  `"access": { "settings": { "models": ["shop.unit", "shop.kind"], "permissions": { ... }, "derived": "read" } }`. A model named there that writes no `access` has that one; `"access": {}` in the model is an
  access of its own. A model no group names keeps what it has without an access, so a new model is never opened by it. Pages, forms and actions keep their `permission`: without one the rights of the model decide.
- **What a model takes from another of its module** (`BorrowedModelParts.cs`, `tools/unify/borrowed_parts.py`): `"access": { "of": "shop.order" }` is the rows, rights, gates and conditions of that model, and what stands
  beside `of` comes before them; the grants, phases and fixed access stay with each model. `"choices": "shop.order.priority"` is the choices of that field. Use it only where a change of one must change the other.
  A model that is not there gives no access, and a change that breaks a model which takes the part is refused before it is published.
- **Pick a value by a word**: `pick(row.kind, 'a', 'First', 'b', 'Second', 'Other')` in place of an `if` in an `if`; without a last value it is null.
  `if(a, 'x', b, 'y', 'z')` does the same for conditions, and `given(row.name, row.code, '-')` is the first value that is not empty (`coalesce` takes an empty text for a value), else the last one.
- **State of a due date**: `dueState(row.due, 30)` is `Unknown` (no date), `Overdue`, `DueSoon` (within these days) or `OK`.
- **Same text**: `sameText(values.author, user.name)` compares without spaces at the ends and without case; an empty text is the same as none.
- **A setting always has its value**: a required field with a default gives the default while no row is saved, and where a row was saved before the field came. `settings['shop.settings']['days']` stands in a flow too.
- **A unique rule with `"whenChanged": true`** is asked in an update only when one of its fields changes, so an old pair of equal rows does not stop another change. One with `"set": "form"` is asked only by the
  writes that say `"rules": "form"`, as a rule of a set is; so a check that one page makes and another way in does not make still stands in the model.
  The `where` of a rule says which other rows count; with `"own": true` the rule is asked only for a row that holds it itself ("one active primary position per employee").
- **A short part of a page** (SCRUM-1446). In place of `component`, a part names what it shows: `"table": "/d/order-lines"`, `"grid": "/d/..."`, `"record": "/d/..."` or `"filters": [fields]`. Every other property (columns, fields, title) is an input of the component; `buttons` are the buttons of the rows, `inputId` the id the component is given when it is not the id of the part. A field of the filters names in `source` the address of its choices. `null` leaves a default out. The parts in `page.regions` of a screen and in `instances` of a component are written the same way (SCRUM-1474).
- **No provider** (SCRUM-1446): a source with `stages` is a pipeline, one with `measures` an aggregate.
- **One grant for the same roles** (SCRUM-1446): `{ "roles": [...], "permissions": [ "a", "b" ] }` is a grant of each.
- **Starting rows as a table** (SCRUM-1492). `"columns": ["key", "name", "links.classes"], "rows": [ ["PUMP", "Pump", ["ROTATING"]] ]`: the names once, a row the list of its values, `null` for no value. Without `key` the key is the value of `table.matchBy`, `keyField` or the first of `addMissing`. A row of another length is refused. `python tools/unify/seed_rows.py --write` writes them.
- **Nothing shown is lost** (SCRUM-1467, SCRUM-1465). Publish refuses a form field the user fills in and no step of the action reads, and a part in a region the layout does not have; what is lost today too, in the published version or where the form is served now, is not refused: the start tells it in its report, as it tells what nothing reads. `python tools/unify/lost_parts.py` and `convert.py --check` say the same for the shipped files.
- `part_shapes.py` and `grant_shapes.py` in `tools/unify` write these forms (`--write <module>`), each only when it gives back the same definitions.
- **A field without a `type` is a text; a decimal without `precision` and `scale` has 18 digits, 2 after the point** (SCRUM-1446, `StandardTexts.cs`). The designers show both and write them only where they differ.
- **The column of the buttons of a row** among the `columns` of a part is `{ "actions": [...] }`: without a `key` it is neither sorted nor filtered. A block of `blocks` without a `type` is a link when it has an `href`, a heading when it has a `level`, else a text.
- **A tab** says its label, icon and flags on its first part; the later parts of the same tab write `"tab": { "key": "files" }`, and `countInTab` where they need it.
- **Nothing spare**: a property that holds what the engine takes without it is left out. `python tools/unify/spare.py --write` does so; its table names each default and where the engine gives it, and `--check` finds what came back.
- **One layout of a file**: what fits in 170 characters stands on one line. `python tools/unify/shorten.py <module>` writes a module short and in this layout; it keeps a short version only when it gives back the same definition. `--check` says which files of the modules in `shortened.json` are not.

**The screens at the address of the model (`/shop/order`, SCRUM-1424).** An entry whose key starts with the key of its own model and a dot gives a screen (`shop.order.list`), not a page under `/p`. `ModelArrangements.cs` gives the engines the same screen as a file of the kind screen did; `tools/unify/arrangements.py` moves such files (`--convert <module>`) and proves it (`--compare <revision>`). The inputs are in the catalog (`model.arrangement`). A new list, form or detail page of one model is written here, never as a screen.

```json
"list": { "shop.order.list": { "title": { "fa": "سفارش‌ها", "en": "Orders" }, "sort": "-due", "buttons": ["new", "edit"], "columns": ["code", { "key": "due", "width": 90 }] } },
"form": { "shop.order.form": { "create": { "title": { "fa": "سفارش تازه", "en": "New order" } }, "edit": { "title": { "fa": "ویرایش سفارش", "en": "Edit order" } }, "fields": ["code", "unit", "due"] } },
"detail": { "shop.order.detail": { "title": { "fa": "سفارش", "en": "Order" }, "parts": { "content": [] } } }
```

- **A list** arranges the list the model derives. With `page` (what the page says besides, `{}` for nothing) it is a page of its own: every column and button of it is written.
- **A form** with `create` and `edit`, or with `actionKey` or `save` (one way), is a form of its own; it saves with `<model>.save` unless it says so. Without them it arranges the derived form.
- **A detail page** has `parts`. A dashboard, and a page over several models, stay a screen.
- **An edit by the key of the screen** writes the whole document into the entry (`screen`). A screen a customer changed before the move is carried into the entry at start.

## 3. Flow, `flow/<appKey>/<module>.<slug>.json` (old workflow)

| Section | Contains |
|---|---|
| `flow` | `module`, `model` or `context`, `name`, `slug`, `description`, initial status, `origin` |
| `facts` | named values the conditions and routes of the flow read: a field of the record or of the row a lookup points to |
| `statuses` | old `stages` (a record workflow: each stage unchanged, its `key` is the status slug), or the model flow's `statuses` |
| `transitions` | old `transitions`, unchanged |
| `actors` | responsible, chains, votes |
| `timers` | timers |
| `effects` | effects |
| `legacy` | old workflow key and stage map: `{ "workflow", "recordType", "stages": { "<stage key>": "<status slug>" } }`; a model flow cut over by C2 also has `completed`, `rejected`, `returned`, `cancelled` (`CutoverLegacy`, `ModelFlowCutover`) |

A record workflow keeps its old shape inside the sections (stages with `key`, `name`, `nameFa`, `stageType`; transitions with `from`, `to`,
`action`), so the record workflow engine reads it as before; its `legacy` block maps each stage key to the same slug. A model flow keeps
R1's slug shape (`SlugWorkflowShape`). An old workflow that a model flow replaced (R1 kept it for the C2 cut-over until R17) has its own
container; its default key is taken by the model flow, so its key is `<module>.<old key>`.

## 4. Screen, `screen/<appKey>/<module>.<slug>.json` (old screen, and custom pages owned by no model)

| Section | Contains |
|---|---|
| `screen` | `module`, `slug`, purpose, route, permission, openIn (old screen header and properties, unchanged), `origin` |
| `pages` | old page payloads, by old key (layout, regions, parts unchanged) |
| `forms` | old form payloads, by old key |
| `sources` | old data-source payloads, by old key |
| `actions` | old action payloads, by old key |
| `help` | old help-article payloads read on this screen, by old key (added 2026-12-14: the platform help articles, see section 6) |

A page owned by no model heads its own screen: the section `screen` holds only `module` and `slug`, and the page itself is in `pages`,
with its route and permission unchanged.

## 5. Module, `module/<appKey>/<slug>.json`

| Section | Contains |
|---|---|
| `module` | `slug`, `enabled`, `order`, icon, licence, `origin` |
| `contents` | lists of its `models`, `flows` and `screens` (container keys) |
| `access` | who may use its models, by group: `{ models, ...access }` (section 2a) |
| `menu` | the submenus of the module, each once (SCRUM-1387): `order`, `title`, `icon`, `badge`, `hidden` of its own submenu, `items` for further subheadings and links (`key`, `parent`, `kind`, `order`, `title`, `icon`, `page`, `form`, `model`, `screen`, `url`, `newTab`, `badge`, `hidden`, `permission`, `roles`), `menuTitle`, `servedAs`. Served as the menu definition `<slug>-menu`. A model or a screen writes its place in its own section `menu`: `{ "in": "<submenu>", "order": 10 }`, or `{ "links": [ places ] }`; who sees it is worked out (guideline 15). A menu row an administrator changed keeps winning. `titleKey`, `rule`, `linkSuffix`, `activeControllers`, `activeArea` are read for a customized menu only |
| `permissions` | old permission-set payloads, by old key (permissions, roles, grants, separationOfDuties, replaces) |
| `help` | old help-article payloads, by old key |
| `settings` | module settings (SCRUM-1250 wave 2f: the groups and what reads them stand in `ModuleSettings.cs`: `context`, `topbarLinks`, `linkTargets`, `codeMatchers`, `numberingTypes`, `permissionMatrix`, `documentTargets`, `paletteActions`, see guideline 15) |
| `routes` | old route payloads, by old key, plus legacy redirects |
| `layouts` | the page layouts (which regions a page has and where), by key; the product keeps its six in the module `admin`, beside the components every module uses (`components`) |
| `seed` | old reference-data whose targets are not one model, by old key |
| `pages`, `forms`, `sources`, `actions`, `components` | old payloads shared across models of the module, by old key |

The module `core` (the appKey) holds what belongs to no module of its own: the shared definitions of the platform, the legacy redirects,
the platform permission sets.

## 6. Members, heads and `origin`

- **Members.** A member section (`pages`, `forms`, `sources`, `actions`, `components`, `layouts`, `permissions`, `help`, `routes`, `seed`) is an object keyed by the
  old key. Each entry is the old document without `kind` and `key` (and without `appKey` when it equals the container's):
  `{ "version", "title", "description", "payload" }`. The old kind of a member is its section: pages page, forms form, sources data-source,
  actions action, permissions permission-set, help help-article, routes route, seed reference-data.
- **Heads.** The old file a container was made from (record type, model, workflow, screen, module) is spread over the sections by the
  mapping table below; the container's envelope (`appKey`, `version`, `title`, `description`) is the head's.
- **`origin`** (in the head section `model`, `flow`, `screen` or `module`): `{ "kind": "<old kind>", "key": "<old key>", "props": [...] }`,
  `props` being the old payload's property names in their order. It is how the old document is given back: for each name in `props`, take
  the value from its section by the table. What the converter added and `props` does not name (`module`, `slug`, a record type's
  `model.legacy`, a record workflow's `legacy`) is not part of the old document. A container without `origin` is its own kind's document
  under its own key, which is what nearly all are, so it is written only where the old kind or key differs (SCRUM-1446).
- **Unread places (SCRUM-1250).** A filled section that no row of the table (for the head's old kind) and no member section reads, and a
  property inside a read section that its row does not read (in a module `menu`, a property the menu does not read; in `contents`, a list
  other than `models`, `flows`, `screens`), has no effect. Saving or validating a container that adds one gets a problem in fa and en
  (`unread-section`, `unknown-property`); a value already published the same way is not refused again, and a stored row is only named in a
  log warning at start, never a reason not to run. No shipped container has one (`DefinitionSectionsTests`).

### Mapping table (old payload property -> section)

| Old kind | Property | Section (`.property`) |
|---|---|---|
| record-type | `titleField` | `model.titleField` |
| record-type | `fields` | `fields` |
| record-type | `permissions` | `access.permissions` |
| record-type | `listPage` | `list.page` |
| record-type | `unique` | `rules.unique` |
| record-type | `rules` | `rules.validation` |
| record-type | `rowAccess` | `access.rowAccess` |
| record-type | `defaults` | `defaults` |
| record-type | `reminders` | `reminders` |
| record-type | `search` | `search` |
| record-type | (added) | `model.legacy` = `{ "recordType": "<old key>" }` |
| model | `titleField`, `legacy`, `workflow`, `system` | `model.<same>` |
| model | `fields` | `fields` |
| model | `indexes` | `storage.indexes` |
| model | `adopt` | `storage.adopt` (SCRUM-1323: an adopted EF table, entity + column map; see section 11) |
| model | `changed` | `storage.changed` (SCRUM-1418: the fields whose type changed after they were published; chapter 15) |
| model | `attachments` | `storage.attachments` (SCRUM-1250 E7: the files of a record; see section 12) |
| model | `follows` | `storage.follows` (SCRUM-1130: a row for every active row of a platform table, added at start) |
| model | `persons` | `storage.persons` (SCRUM-1415: the rows name the responsible persons of a kind or a scope; chapter 15) |
| model | `link`, `palette` | `link`, `palette` (SCRUM-1250 wave 3: the page of a record by document type, the command palette actions; chapter 15) |
| model | (no old property) | `import`: gives the six staged import actions `<key>-stage` ... `-errors` (SCRUM-1250 wave 3; chapter 15) |
| model | `unique` | `rules.unique` |
| model | `rules` | `rules.validation` |
| model | `rowAccess`, `rights`, `permissions` | `access.<same>` |
| model | `listPage` | `list.page` (SCRUM-1420: the list of a model that stands on another page) |
| model | `singleton` | `model.singleton` (SCRUM-1250) |
| model | `reminders` | `reminders` (SCRUM-1250) |
| model | `search` | `search` (SCRUM-1250: a model's own search, as a record type's) |
| model | `index` | `index` (SCRUM-1250 wave 2f: the knowledge-base entry of a record) |
| model | `everyone`, `derived`, `derivedOff` | `access.<same>` (SCRUM-1250, section 12) |
| model | `gates`, `conditions` | `access.<same>` (SCRUM-1250 wave 2, P19: named row gates) |
| model | `phaseAccess` | `access.phaseAccess` (SCRUM-1250 ERP round 1: what each phase of a record lets a user do with its parts) |
| model | `grants`, `fixed` | `access.<same>` (SCRUM-1398: who reads a few fields without the read right; an access that comes with the product) |
| model | `detailPage` | `detail.page` (SCRUM-1250 T3: the page My Work, the search and the reminders open for a record, `/p/x-details?id={id}`) |
| workflow | `module`, `context`, `name`, `description`, `slug`, `model` | `flow.<same>` |
| workflow | `stages` | `statuses` |
| workflow | `statuses` | `statuses` |
| workflow | `transitions` | `transitions` |
| workflow | `legacy` | `legacy` |
| workflow | `timers` | `timers` (SCRUM-1250) |
| workflow | `facts` | `facts` (SCRUM-1069) |
| workflow | `rows` | `rows` (SCRUM-1250) |
| workflow | (added, record workflows) | `legacy` = `{ "workflow", "recordType" (when one record type names it), "stages": { key: key } }` |
| screen | every property | `screen.<same>` |
| module | `enabled`, `enabledFrom`, `order`, `license` | `module.<same>` |
| page | the whole page | `pages.<old key>` of its model or of its own screen |
| form, data-source, action | the whole document | `forms` / `sources` / `actions` `.<old key>` of its owner |
| permission-set | the whole document | `permissions.<old key>` of its module |
| help-article | the whole document | `help.<old key>` of its module (or screen, by hand) |
| route | the whole document | `routes.<old key>` of the module `core` |
| reference-data | the whole document | `seed.<old key>` of its one target model, else of its module |

## 7. Ownership (the converter decides, in this order)

1. A form, data-source or action whose parameters name a record type (`recordType`, or via `actionKey` to such an action) belongs to that
   record type's model. A `recordType` may name a model key. An action key with no file that has the convention shape `{recordType}-{verb}`
   or `{module}.{model}.{verb}` (`ActionConventions.TryParse`) is that record type's derived action; a stored action of kind `convention`
   names its record type by its key.
2. A page whose sources or forms (by `/d/` and `/f/` addresses) all belong to one model belongs to that model. Every other page heads its
   own screen.
3. Otherwise a form, data source or action belongs to the one container whose documents reference it (by address `/f/ /d/ /a/`, or by
   `actionKey`, `optionsFrom`, `dependsSource`, `dataSource`, a page part's `action`), repeated until nothing changes; in a cycle (a form
   posts to an action that redirects back to the form) the referrers already placed decide.
4. Otherwise it belongs to the module that its key prefix, permission names (a permission set: its `module`) or `appKey` (`core`) name, in
   the module's shared sections. Reference data goes to the seed of its one target model, else of that module.
5. Otherwise it stands in the shared sections of the module its users belong to; a screen without a page (`core.shared-<area>`) or a module
   without a head (`{ "module": { "slug": "<key>" } }`) may hold members no other container owns.

## 8. The tools

```
python tools/unify/convert.py --check                                    # the checks that hold forever, on the containers on disk
python tools/unify/test_convert.py                                       # the self-test
```

`--check` (SCRUM-1318, W0-3) reads the containers as they are and proves: each file is a container of the four kinds at its path, with only
the sections of this chapter and member sections of old documents by old key; each head gives back its old document by `origin.props`; each
old (kind, key) is held by exactly one container; each module menu is well formed (SCRUM-1250: the menu section is the runtime source, so
`--check` reads it as the engine does: no property it does not read, no key twice, no link without a title whose page no container holds);
no file is over the size guard.
It no longer regenerates from the frozen source ref and compares, which failed at the first container edit after the conversion. The
one-shot conversion is kept for history (and for a re-run of the area split): it converts the old files at the source ref, self-checks and
writes every container, so a container edited since must be put back by hand (`git checkout` of that file) after such a re-run.

The self-check of the conversion unpacks every container (`convert.unpack`) and proves that each old file comes back exactly once, identical to the old
document (envelope and payload) after JSON normalisation. The module guard uses the same `unpack` to keep the bilingual rules of the old
kinds (record-type twins, workflow stage names, help texts, reference rows) on the payloads inside the containers.

## 9. Counts of the conversion (2026-12-14, source `a340c6c4`)

| Old kind | Files in |
|---|---|
| action | 921 |
| data-source | 1267 |
| form | 697 |
| help-article | 16 |
| model | 85 |
| module | 11 |
| page | 421 |
| permission-set | 21 |
| record-type | 127 |
| reference-data | 10 |
| route | 1 |
| screen | 157 |
| workflow | 46 |
| **total** | **3780** |

| New kind | Containers out |
|---|---|
| model | 212 (85 models, 127 record types) |
| flow | 46 |
| screen | 521 (157 screens, 364 pages owned by no model) |
| module | 12 (11 modules and `core`) |
| **total** | **791** |

SCRUM-1316 added the ten area screens of the module `core` (section 7): screen 531, total 801. SCRUM-1318 moved eight of them into module
containers and added twenty modules (section 7): module 32, screen 523, total 813.

Exceptions: one (the module `core` over 1 MiB), placed by hand as above; no file unplaced.

## 10. Storage (SCRUM-1315)

- **One store, four kinds.** The definition tables (`Definitions`, `DefinitionVersions`, `DefinitionReferences`) keep their shape. The
  seeder stores every file as it is: one row per container, of kind `model`, `flow`, `screen` or `module`, with its sections as the
  payload (`SystemDefinitionSeeder.LoadContainers`). A container is checked as its file is: its sections, then each definition it gives
  by its old kind (`DefinitionMembers.ContainerErrors`, and the keyed checks in `DefinitionMembers.KeyedErrorsAsync`), each finding at the
  member's place; the store and the definition editor's problems ask this one check (SCRUM-1317). Its references are those of the definitions
  it gives.
- **Old keys answer from the containers.** `DefinitionSectionIndex` is built from the published container rows by the section loader
  (`DefinitionSections.Expand`). The database store answers every old (kind, key) from it first (`DefinitionStore.SectionsAsync`), then
  the `[admin]` tables, then a row of its own; a container is never served as itself. The index is rebuilt when a container kind's
  stamp moves (a publish), and a cached entry of any kind is checked against its own stamp plus the four container kinds' stamps.
- **Old rows are archived, never deleted.** At start, after the containers shipped, every published old row that a stored container
  holds (record-type, workflow, page, form, data-source, action, permission-set, help-article, route, reference-data, and model, screen
  and module rows of the old shape under a key another container gives) gets its published version `Retired` and no published version
  (`DefinitionService.ArchiveHeldAsync`). `Retired` already means "kept, not served". The rows, their history and their grants stay.
  A second run finds nothing. A customized or customer row archived this way is logged by name; its version stays in the history.
  Deleting them is SCRUM-1314, only on the owner's go.
- **Containers the product no longer ships are archived too (SCRUM-1318 follow-up).** A container row an earlier version shipped and the package no
  longer has (the shared screens of `core`, whose members the module containers took over) is archived the same way
  (`DefinitionService.ArchiveUnshippedAsync`), only when it is the product's (`Origin` System), not customized, and serves nothing any more: other
  published containers serve every definition it holds. Any other one stays published, and the seeder logs its name. A row with an open draft stays published too.
- **Customization per member (SCRUM-1316).** A container holds many old definitions, so a customer's change of one of them does not stop
  the product upgrades of the others. A unit of a container is a member (an entry of a member section, by its old key) or the head (every
  section that is not a member section). A unit is customized when the published container differs in it from the version shipped before.
  A product upgrade of a customized container publishes the new shipped container with only the customized units kept as the customer has
  them (a member the customer removed stays removed); a change the product now ships the same is not customized any more (`DefinitionMembers.Upgrade`). The new shipped
  version stays in the history beside it, and the seeder logs each kept member. With no unit kept, the upgrade is an ordinary one.
  SCRUM-1415: a customized head gets what the product **adds** to it (a new section or property, a new field by its slug), so a new input such as `storage.attachments` reaches every
  installation (`DefinitionAdditions`). What the customer changed or removed stays; an object the customer changed a plain value of, or the product took something out of, stays whole. An `access` the customer changed anywhere stays whole too. If the
  result is not valid, the head stays as it is.
- **A definition that moved keeps the customer's change (SCRUM-1397).** When the package holds a page, a form or another member in another container than the row a customer changed it in, the
  change is put into the new container as a change of the customer there, by the rule above (`DefinitionService.CarryMovedAsync`, `MovedMembers`), before the old rows are archived. The old row
  loses what moved, and is archived when nothing else is left in it. Not carried, but logged by name with the reason, are a change of the same definition in the new container, a removal
  and what the new container's check refuses; the version stays in the history.
- **Same-key rows.** A model, screen or module whose head kept its old key is the same row as its container: the shipped container is a
  new version of it, and the old flat version stays in its history. A customized one keeps its flat version published (the shipped
  container waits beside it as a retired version) until it is reset to the shipped version.
- **The old-key edit path.** A publish or rollback of an old row a container holds is put back into the container
  (`DefinitionSections.Replace`) and the container gets a new published version in the same save. A draft of an archived old row opens
  from what the container holds now. The designers (`KindDesigner`, `DefinitionDesigner`) edit an old key inside its container
  (`DefinitionSections.Edit`), and read it as its old document.
- **The `[admin]` tables** list what the store serves under the old kind and key: the container's head (flat), else the row itself. A container that is not served as itself (a screen headed by a
  page, a model headed by a record type, a module without settings) has its version and references in `definition-version` and `definition-reference`, and no row in its kind's table
  (`AdminDefinitionTables.WriteVersionAsync`, SCRUM-767), so its change set can be undone and exported.
- **A flat version of a same-key row (SCRUM-1316).** A same-key row never publishes the old flat shape again, so the container's members are
  never left to their archived old rows: a flat payload (one customized before the move, met at the next start; a rollback to a version of
  before the move; a flat draft) goes into the head of the row's container (its published version, else its shipped one), and the container
  is published with it (`DefinitionService.IntoContainer`, the seeder's repair of a customized flat row).
- **The tools read through the index (SCRUM-1316).** The workbench's translations grid and kind counts, the definition editor (its payload,
  problems and schema grids, and the schema's examples) and the impact check enumerate definitions as the engines are served them
  (`DefinitionStore.PublishedOfKindsAsync`): the ones the stored containers give, by their old kind and key, then the rows of their own. An
  old key held by a container opens in the editor from its container (`ServedDefinitions`), and its difference from
  the shipped version is that of the member inside the container (`GetHeldUpstreamAsync`, SCRUM-1317). A container's references
  are its members' (`DefinitionMembers.References`): the impact check names the member that uses a target, and compares a container draft
  with the published container member by member (`DefinitionMembers.Compatibility`), each finding at the member's place.
  SCRUM-767: what the engines derive at run time counts as there (`IDerivedDefinitions`), so does what the draft or another draft of its set gives, and a member the draft takes out is
  reported: refused while something outside the draft uses it or when it is a form, else a warning.
- **One check for validate, publish and the change set (SCRUM-767).** `IDefinitionService.CheckDraftAsync` says what a publish of the draft would refuse and writes nothing; the check of a
  change set asks it and has no rules of its own. The two-person rule of a held definition holds as for a row of its own.
- **One lookup by the old key (SCRUM-767).** `ServedDefinitions` says where `appKey:kind:key` is stored (a container that holds it, else its own row; an archived old row while it has an open draft and its container
  has none) and is the only way the editor, the designers, the workbench, the history, the export and the preview find a definition, so what is shown is what is changed. A change is put back at its place in the
  container; a container never gets a flat document. A container that is its own head is shown and edited as that old document.
- **What a member's buttons do (SCRUM-767).** Save, discard, roll back and reset of a held definition change only it (`DefinitionMembers.WithMember`, `IDefinitionService.RollbackHeldAsync`); the last two make one new
  version of the container and are refused while it has an open draft. Validate and publish take the container's whole draft, and the answer names what it changes. The history of a member is the container's versions that
  changed it, its export is an item of its old kind, and the list has one row per definition. The container's own reference still means its whole row for discard, roll back and reset.
- **What follows a publish (SCRUM-767).** `IDefinitionsChanged` is told once with the definitions that really differ, by their old kinds, after the publish is final: by the definition service for a publish of its own, by the
  change set after its transaction committed (never inside it, never for a set that failed). The module data appliers and the sidebar sync hang on it. After a set, committed or not, the definition cache forgets everything
  (`DefinitionStore.Forget`).

## 11. Adopted tables and two lifecycles (SCRUM-1323, fast wave W2-M)

- **`storage.adopt`** holds the old model property `adopt` (F1 of the fast waves: an EF table is adopted, never moved): `{ "entity", "columns", "system", "write" }`, the shape of
  `ModelAdoption.cs`. **A model you write or convert names its table itself: `"table": { "name", "key" }` next to `columns`. It needs no entity class, no `DbSet` and no EntityCatalog row** (SCRUM-1250 wave 2f, 34 shipped models; `"entity"` is then only the label of the audit trail). Only an old adoption without `table` reads its entity from the EntityCatalog; do not add a row for it, give it a `table`. A writable adoption may not adopt an entity the catalog writes (one writer per table, F2).
- **G-WA, a table without every system column.** A writable adoption names every system column, each mapped to a property or to `null` when the table has no such column:
  `"system": { "is-active": "IsActive", "created-at": "CreatedDate", "created-by": "CreatedBy", "updated-at": null, "updated-by": "ModifiedBy" }`. `is-active` and `created-at` are always
  properties. A write stamps only the columns the table has (`ModelAdoptions.Stamp`, `HasSystem`); a name left out is still refused (the definition says what the table lacks).
- **Audit and stamps of the record engine (SCRUM-1250).** Every write of the record engine leaves the same row in the audit log as a write through EF, in its transaction (`RecordAudit.cs`):
  an adopted table under the name of its entity and properties, a model or record type under its key and field names. The stamps of an adopted table are local time, as the old services
  write them; the engine's own tables keep UTC. A field with read roles of its own shows `[changed]`, never its value. New SQL that writes a record goes through `RecordAudit`.
- **G-WA, the entity's own stored values.** A field (a status, a choice) may keep the values the entity's services and readers store, while the model, its flow and its screens see slugs:
  `"columns": { "status": { "column": "Status", "values": { "under-review": "UnderReview", "approved": "Approved" } } }`. A read gives the slug of a listed stored value (an unlisted one as
  stored); every write (record writes, a flow move, a skip, both cut-overs) stores the listed value of a slug (an unlisted one as given). So no reader of the old column changes, and the
  flow's `legacy.values` of such a field is the identity map (`"approved": "approved"`).
- **G-2LEG, one flow from two old lifecycles.** A transition may say `"lifecycle": "flow"` (only a record started in this flow: it has a start row, the start or a step marked `start`; a
  governed record of the old platform gets its Start row from the cut-over) or `"lifecycle": "legacy"` (only a record carried over without one: the old service moved it without an
  instance); no `lifecycle` is every record. A step of the other lifecycle is not offered (`ModelFlows.CheckAsync`, first check, as the old service refused it before any other). The
  first step of the governed lifecycle (the old `Submit` that started the instance) is marked `"start": true`, so a record that takes it is of the `flow` lifecycle from then on. The inbox
  and the board decide by rights and conditions only (they read no history per row), so they may list a record whose step is then refused by the move.

## 12. Inputs of the MOC pilot (SCRUM-1250)

Generic model inputs, so a module whose pages any signed-in user opens today converts without a wider or narrower access, and without a search provider of its own:

- **`access.everyone`**: `["read", "create", "edit", "steps"]` (any of them, once each). The listed verbs need no permission: the model's read, create and edit permissions are none, the
  derived parts name none, a flow step needs no `m.x.{transition}` (a step with `requirePermission` keeps it). Definition grants (a deny wins), field roles, `rowAccess` and the flow's roles,
  candidates, separation of duties, conditions and guards still decide. Delete is never opened this way (`ModelOpenAccess`).
- **`access.derived`** says what the engine derives from the model: `"none"`, one verb (`"read"`), or a list of `read`, `create`, `edit`, `delete`, `export`, `toggle`, `transition`. Without it everything is derived.
  New definitions write this word; `derivedOff` lists the opposite, is still read, and never stands beside it (`tools/unify/derived_words.py`).
- **`access.derivedOff`**: `["create", "edit", "delete", "export", "toggle"]`. The derived parts offer none of them: no derived delete, export or toggle action (`DELETE /api/m/x/{id}` and
  `GET /api/m/x/export` answer 404), no derived save or form mode (POST or PUT `/api/m/x` is refused), no button on the derived list and detail pages. Stored definitions are not touched
  (`ModelDerivedOff`). **`"transition"`** turns off the derived step action `m.x.transition` (and `POST /api/m/x/{id}/{transition}`) and the step buttons of the derived detail page, so the
  flow moves only through the model's own actions with their writes and checks (moc.change).
- **A lookup names a model**: `"target": "organization.employee"`, and `targetLabel` a field of it, a template (`"{first-name} {last-name}"`) or a field one lookup further (`{employee-id.job-title}`);
  without `targetLabel` the title of the target. A definition never names a table or its columns; one of an earlier version is read as the model over that table (`OldTargets.cs`, `old-targets.json`).
- **A field's `"labelWith": "model"`**, on a lookup with `targetLabel`: that one label and the derived choices `m.x.f.options` are read with the read right of the model that has the field, not of the
  target (`ModelLabelWith`). A target with fixed access gives only the fields it lists in `access.fixed.labels`. A count takes `"labelAccess": "grid"` for the looked-up fields in its `text`.
- **Numbering `{field:x.id}`**: the id of the looked-up row (the lookup's own value), for a lookup: `MOC-{field:project.id}-{seq:4}` counts per project.
- **`search.project`** (a lookup or number field the search's project narrows by) and **`search.subLabel` as a list** of up to 5 fields (joined by ` — `, a choice or status by its title).
- **A record-aggregate measure's `where`** (and any record `where`) takes the operator form of the entity grammar: `{ "status": { "notIn": ["closed", "rejected"] } }`.
- **A record grid's `as`**: `{ "mocNumber": "moc-number", "mocId": "id" }` copies a field, `id` or a lookup name to a second column name; sort and filters may use the second name.
- **A field default `"$employee"`**: the signed-in user's employee id, on a number or lookup field (read only when asked).
- **A vote's `perRole`** (a user with several participant roles casts one vote for each, the old line per role) and **`eachVote`** (the approve or reject step's effects run with every vote
  cast, not once when decided). The entity cut-over carries the old parallel stage's lines over as votes.

## 13. The files of a record (SCRUM-1250 E7)

- **`storage.attachments`** (flat model: `attachments`) makes the files of a record a part of its model: `{ "link": "MOCId", "folder": "moc", "profile": "attachment", "maxFileMb": 20 }`.
  The files stay in the platform's one file table, `DocumentAttachments`; `link` is its nullable whole-number column that holds the record's id (not `AttachmentId` or
  `UploadedById`), `folder` the storage folder, `profile` an upload profile (default `attachment`), `maxFileMb` 1 to 500 (none: the setting's). `ModelAttachments.cs` reads it.
- **List**: a data source `{ "kind": "grid", "provider": "record-attachments", "parameters": { "recordType": "m.x" } }`, asked as `/d/{key}?f.id={id}`; rows `attachmentId`, `fileName`,
  `fileSize`, `uploadDate`, oldest first. Gate: the model's read right; a record the user does not see (row access) or that does not exist has no files.
- **Upload**: an action `{ "kind": "handler", "handler": "record.attach", "parameters": { "recordType": "m.x", "id": "<posted id field>", "file": "file", "nameField": "<posted name field>" } }`
  with its own `success` and `redirect`. Order: a file, the model's limit, the upload guard with the model's profile, then the record exists and is readable, then the storage provider
  (the model's folder) and the row (link column, the user's employee, local time, AI status `NotApplicable`). The refusals are the old upload path's texts.
- **Download**: `/Files/Download/{id}` and `/Files/Preview/{id}` ask `ModelAttachmentAccess` first: a file whose link column a published model declares opens for whoever may read that
  record (read right, then row access), else 403; several models on one column must all allow it. A removed record (`is-active` false) shows and opens no files and takes no new one.
  A model on that column that has no such record does not judge the file, but one of them must have it.
- **A rule of its own (SCRUM-1415)**: `"access"` in `attachments`, in the words of `rowAccess`, decides alone who opens a file; the read right of the model is not asked. For files that more
  people may open than the page of the record, or fewer: `"access": { "rules": [ { "permission": "Shop.ViewAllBranches" }, { "everyone": true, "where": { "branch": "$userDepartment" } } ] }`.
  Where one table is the base of several kinds, each kind declares it, never the model of the base table: that one holds the records of every kind and would open what a kind closes.
- **A file opens only through a published model** (SCRUM-1417) that links it, holds its number in a field (`"fields": ["main-file"]`) or is the model of the files itself (`"own": ["IntakeProjectId"]`: the link columns whose files it judges). A file no model opens is closed; the controller knows no column.

## 14. Engines name no module (owner 2026-12-20, lock `engine-names` since 2026-12-21)
The four kinds name the module: the module definition holds its slug, menu, permissions and settings; models hold their tables (`adopt.table`), columns, rules and search; screens hold their sources. An engine or component C# file therefore holds no module slug (`vdr.item`, `help-article-view`), no module table name and no module entity type. `python tools/module-guard/module_code.py --base origin/main --report` lists each new one as `engine-names`; existing ones (mostly the entity catalog `EntityCatalogDefaults`, the old menu registrations and `ReferenceDataApplier`) only go down.
