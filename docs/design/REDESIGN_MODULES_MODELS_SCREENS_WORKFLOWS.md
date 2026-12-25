# PEMS redesign: everything from the database, built on models and flows

Status: proposal for the owner, 2026-12-11. Nothing is built.

## 1. What we decided on 2026-12-09

- First shrink today's definitions, then the redesign. The shrink is done: 5,390 → 3,820 files.
- The redesign has four definition kinds: **Model, Module, Screen, Flow** (in the earlier wording, "Workflows").
- Business data tables stay.
- History, references and grants stay shared, keyed by (kind, key).
- Status-change actions become flow transitions.
- The pilot is the `survey` module.
- The target is about 750–950 definitions in all.

## 2. What main has today (checked 2026-12-11)

| Area | Today |
|---|---|
| Definition store | One generic store already in the DB: `Definition` (kind, key, app, origin, title, published version), `DefinitionVersion` (payload JSON, status, hash, who/when), `DefinitionReference`, `DefinitionGrant`, `DefinitionStamp`. The JSON files only seed it. |
| Definition kinds | 11 kinds, 3,820 files: data-source 1,351, action 924, form 756, page 478, record-type 221, workflow 32, permission-set 20, help-article 16, reference-data 11, module 10, route 1 |
| Business data | Two systems side by side: about 346 EF tables in C# (with 224 `*Operations.cs` and 427 `*Service.cs`), and record types, which are real SQL tables read and written generically (`RecordData`) |
| Workflow | Three places: the `workflow` definition kind, `RecordWorkflow`, and the WorkflowPlatform `WorkflowDefinitions` table |

**The mess, in short:** the store is already generic. The problem is that one business object is spread over 8–10 definitions of different kinds, and that data and logic live in two systems.

## 3. The proposal: four kinds, everything by slug, everything else derived

### 3.1 The four kinds

| Kind | What it holds | What it replaces |
|---|---|---|
| **Model** | Fields (type, size, required, default, lookup to another model, computed formula); rules (unique, validation); read and write roles; the table it lives in; its list of choices (reference data inside the model) | record-type, reference-data, entity catalog defaults (C#), option and lookup data sources, field lists in forms |
| **Flow** | Statuses, transitions (from, to, who, condition), and the effects of each transition: set a field, create a record, notify | workflow kind, status-change actions, `RecordWorkflow`, WorkflowPlatform definitions |
| **Screen** | Written only when a screen must differ from the default: the columns of a list, the sections of a form, a dashboard or a custom component | form, page, grid data sources, layouts |
| **Module** | Its models, flows and screens; the menu; permission sets; help; settings; licence key | module, permission-set, help-article, route, menu |

### 3.1a No overlap between Screen and Model

**The model owns every fact about the data.** That is:
- the type, size, label (fa+en), help text and required flag;
- the default, the validation, the choices and the lookups;
- the formulas, and who may read or write.

**The screen owns only the arrangement.** That is:
- which fields it shows, and in what order;
- the sections, tabs and columns;
- the width, the sort order and the filters shown;
- the component it uses.

**How the two meet:**
- A screen names fields only by key. It can also follow a lookup, for example `project.code`.
- The validator rejects a screen that names an unknown field.
- The validator also rejects a screen property that belongs to the model, such as a type, label, required flag or rule.
- So a field changed in the model changes on every screen at once, and no screen can disagree with its model.

Most models have no screen at all, because the default comes from the model.

### 3.2 Derived by the engine (no definition)

Each of these comes from the model with no definition of its own:
- the list, detail, create and edit screens;
- the save, delete and export actions;
- the option data sources;
- the address `/<module-slug>/<model-slug>` (see §3.4d);
- the menu entry;
- the standard texts.

A Screen definition exists only where the default is not good enough.

### 3.3 One store, not four tables (my recommendation)

I recommend keeping the existing store as it is and allowing only four kinds in it, instead of four new tables. This keeps the shared history, references and grants exactly as decided, with no new schema and no migration of history. The editor, preview, publish, the migrator package and the Definition Studio keep working, because they already work by (kind, key).

If you want four physical tables after all, they can be thin heads over the same version, reference and grant tables. They cost one migration and give no new capability.

### 3.4 Business data: one data engine

- A Model names its table. The generic data engine, which today serves record types, reads and writes every model the same way. That covers permissions, rules, history and import.
- **New fields from the UI.** Publishing a model generates the additive schema change, such as adding or widening a column, and the migrator applies it. Removing or renaming a column waits for a release.
  - This changes the code-first DB decision of 2026-10-22, for model tables only. You need to decide this.
- **Schema rule (to settle before starting).** Main already does part of this under ADR-0017 / SCRUM-38: record tables live in SQL schema `mod`, and `RecordSchemaApplier` creates missing tables and adds missing nullable columns. It never drops or alters anything. It runs at start and after a migrator package, but not when a definition is published in the editor. The proposed rule:
  1. **Ownership.** EF code-first owns `dbo` only. The model engine owns every module schema, `admin` included (§3.4c, §3.4d), and these replace today's `mod`. Neither touches the other's schemas.
  2. **Allowed live, on publish.** Creating a table, adding a nullable column, adding an index, and widening a column (a longer text, or more digits). The preview shows the planned SQL, and if the SQL fails, the publish fails.
  3. **Never live.** Narrowing a column, changing its type, renaming it or dropping it.
     - A rename is a label change only: the key stays.
     - A removal retires the field in the model, which hides it, while its column and data stay.
     - A release script drops retired columns after a backup.
  4. **Required.** "Required" is checked by the engine; database columns stay nullable.
  5. **Ledger.** Every schema change is recorded with the model key and version, who made it, when, and the SQL. The migrator replays the same changes on other sites.
  6. **Existing EF tables.** A model may *adopt* a `dbo` table to read and write it, but it cannot change that table's schema. Its table moves to the module's schema in a release, when the module leaves EF.
- **EF tables.** They stay while their C# handlers exist. Each module moves to the data engine when its handlers are gone, and its EF entity is deleted at the same time.

### 3.4a Publishing from the UI: the change set

**What main has today:**
- Each definition is published on its own, with an impact pre-check, through `DefinitionPublishGuard` and the workbench.
- Editing needs `Definitions.Edit`; publishing needs `Definitions.Approve`.
- Workflows have a separate publish path in the workflow administration.
- Schema changes are not applied on publish, and there is no unit that groups related changes.

**Proposal.** One unit of publishing, the **change set** (fa: «بستهٔ تغییر»). Every edit in the Studio goes into an open change set as drafts. A change set can hold a model field plus the screen that shows it plus the flow step that uses it.

| Step in the UI | What happens | Permission |
|---|---|---|
| 1. Edit | Drafts are saved into the open change set, which is named and has an owner | Definitions.Edit |
| 2. Check | Shows four things in one page: validation of every draft together, the impact report (who uses what), a preview of the effective screens, and the planned SQL | Definitions.Edit |
| 3. Publish | One transaction: all versions published, schema changes applied (§3.4 rule), ledger written, caches cleared. If any part fails, nothing is published | Definitions.Approve |
| 4. Undo | Publishes the previous versions of everything in the set. Added columns stay but are hidden; no data is lost | Definitions.Approve |
| 5. Export / Import | A published change set downloads as a migrator package. On another site, the import goes through the same Check and Publish steps | Definitions.Approve |

**Who publishes (owner, 2026-12-11).**
- Only an administrator publishes, undoes or exports. That is, `Definitions.Approve` belongs to the admin role.
- An administrator may publish a change set they edited themselves, so there is no two-person rule.
- A non-admin editor can edit and check, then sends the set to the administrators ("ready to publish").

**Option (a setting, off by default):** a publish window, so publishing is allowed only at set hours.

The separate workflow publish path folds into this one, because a flow is just a kind.

### 3.4b Everything from the UI: what exists and what is missing (main, 2026-12-11)

| Task | In the UI today | Missing for the redesign |
|---|---|---|
| Edit a definition | Workbench (`/p/definition-workbench`) and editor, the generic designer (any part by pointer), designers for form, page, menu, actions and workflow | A **model designer** (fields as a list, with type, label, required, choices and lookup), a **flow designer** on the new kind, a **module page** (its models, flows, screens, menu) |
| Check | Validate per definition, impact pre-check, preview `/preview/definition` | Check a **whole change set** at once; show the **planned SQL** |
| Publish | Per definition (Definitions.Approve) | **Change set** publish in one transaction, with the schema applied |
| Undo | Rollback per definition (`definition-rollback`) | Undo a whole change set |
| Move to another site | Export and import of one definition; migrator center (run a package, history) | Export a **change set** as one package |
| Who may publish | Definitions.Edit / Definitions.Approve exist | Give Approve to the admin role only; add a **"ready to publish" queue** for admins |
| Translations, grants, history, storage | Pages exist (`definition-translations`, `-grants`, `-history`, `-storage`) | Point them at the new tables |
| Schema of model tables | Applied at start and after a package only | Applied on publish; a ledger page |

**Conclusion:** every task can be done from the UI once these 8 gaps are built. None of them needs a build when it is used, only when it is first made.

### 3.4c The `admin` schema and the four tables (owner, 2026-12-11)

The owner asked for an `admin` SQL schema with four tables, one per definition kind. This replaces §3.3 for now.

**Schemas and their owners (owner, 2026-12-11):**
- `admin`: how the system is defined (definitions, versions, change sets, ledger).
- **One schema per module, named by the module slug.** It holds the business data of that module's models: table `[<module-slug>].[<model-slug>]`.
- `dbo`: the old EF tables, until each module leaves EF.

**`admin` is a module like any other (owner, 2026-12-11).**
- `admin` is its module slug, and its tables are its models, named by slug: `[admin].[module]`, `[admin].[model]`, `[admin].[screen]`, `[admin].[workflow]`.
- The same naming rule holds for every table in the system, with no PascalCase and no plurals.
- Its models are shipped definitions, and the same schema applier that makes every module's tables makes them. So there is no EF migration and no special code for definition tables.
- At start, the engine reads the admin module's own models from the shipped files (a bootstrap). It reads everything else from `[admin].[...]`.

**The four definition tables.** Each holds one row per slug with the current published definition. The columns are slugs too:
- `[id]`, `[slug]`, `[module]` (the module slug; a module's own row has `[module]` = its `[slug]`)
- `[title]` (fa and en)
- `[origin]` (system or customer), `[is-customized]`
- `[payload]` (the published content), `[version]`
- system columns: `[is-active]`, `[created-at]`, `[created-by]`, `[updated-at]`, `[updated-by]`, `[row-version]`

Their own columns, used for lookups and checks:

| Table | Its own columns |
|---|---|
| `[admin].[model]` | `[workflow]` (no table name: the table is always `[module].[slug]`). Unique (`[module]`, `[slug]`) |
| `[admin].[workflow]` | `[model]` (required). **One workflow per model, for now.** Unique (`[module]`, `[model]`) |
| `[admin].[screen]` | `[model]` (empty for a module screen), `[purpose]` (list, detail, form, dashboard, custom). Unique (`[module]`, `[model]`, `[slug]`) |
| `[admin].[module]` | `[order]`, `[is-enabled]`, `[license]`. Unique (`[slug]`) |

**Shared tables, keyed by (kind, module, model, slug):**
- `[admin].[definition-version]`: every draft and published version, with its payload, hash, status, change set, who and when. This is the history and the undo.
- `[admin].[definition-reference]`: who uses what, for the impact report.
- `[admin].[definition-grant]`: who may open or change a definition.
- `[admin].[change-set]`: name, owner, status (open, ready to publish, published, undone), who published and when.
- `[admin].[schema-ledger]`: each schema change with its change set, model, version, SQL, who, when and result.

### 3.4d Everything by slug (owner, 2026-12-11)

Every definition has a slug, and every name in the system is built from slugs only. So an engine needs nothing but the slugs to find anything, and no engine knows any module.

**What is built from the slugs.** Below, `m` is the module slug, `x` is the model slug and `f` is the field slug.

| What | Built as |
|---|---|
| SQL schema of a module | `[m]` |
| Business table of a model | `[m].[x]` |
| Column of a field | `[f]` |
| List, new, detail and edit pages | `/m/x`, `/m/x/new`, `/m/x/{id}`, `/m/x/{id}/edit` |
| A screen of a model | `/m/x/<screen>` |
| A module screen or dashboard | `/m/<screen>` |
| The API | `/api/m/x` |
| Permissions | `m.x.read`, `m.x.write`, `m.x.<transition>` |
| Text keys (fa/en) | `m.x.f` |
| The address of any definition | its parent's address, then `.<slug>`, for example `m`, `m.x`, `m.x.f` |

**Slug rules (owner, 2026-12-11).**
1. **Format.** Lowercase letters, digits and `-` only, starting with a letter, with no double or trailing dash, at most 60 characters. There are no underscores.
   - Slugs are used for everything: schemas, tables, columns, addresses, permissions and keys.
   - In SQL a slug is always in brackets: `[work-orders].[work-order].[due-date]`.
2. **Made from the name, automatically.** Every form that names something (a module, model, field, screen, workflow, status, transition or choice) shows a read-only **Slug** field next to the name.
   - It is made from the English name: lowercase it, turn every run of other characters into one `-`, trim the dashes, put a letter first if it starts with a digit, and cut it to 60 characters.
   - The English name is required, because a Persian name cannot be turned into a reliable slug.
3. **Unique only among its siblings.** The form checks the slug while the name is typed. If the slug is taken, it adds `-2`, `-3` and so on, and shows it.

   | Object | Unique within |
   |---|---|
   | module | all modules |
   | model | the models of its module |
   | screen of a model | the screens of that model |
   | module screen (dashboard) | the module's screens **and** its models, because both live at `/m/<slug>` |
   | field | the fields of its model (`models.fields`) only |
   | workflow | its model (see below) |
   | status, transition | the statuses, or the transitions, of its workflow |
   | choice | the choices of its field |

   A field may have the same slug as a screen or a status of the same model: they never meet in one name.
4. **Fixed once published.**
   - While the object is a draft, the slug follows the name.
   - Once it is published, the slug is frozen, because the schema, table, column, addresses and permissions hang on it. Renaming afterwards changes only the title (fa/en).
5. **Reserved.**
   - **Module slugs:** `admin`, `dbo`, `sys`, `guest`, `information-schema`, `api`, `account`, `preview`, and today's address prefixes `p`, `f`, `d`, `a`.
   - **Model slugs:** `new`, `edit` and the slugs of the module's screens.
   - **Field slugs:** the system columns of every table, which are slugs too: `id`, `is-active`, `created-at`, `created-by`, `updated-at`, `updated-by`, `row-version`.

**Is a workflow part of a model?** Yes. A workflow is the status lifecycle of one model's records:
- Every workflow has exactly one model.
- A model has at most one workflow.
- Its statuses are the values of the model's status column.

It stays in its own table, `admin.Workflows`, keyed by (module, model), so it can be versioned, published and undone on its own and an admin can change a flow without touching the fields. Its permissions are `m.x.<transition>`. One workflow per model is the simplest rule; we can allow more later if a model ever needs two lifecycles.

**Publishing a module** creates its schema. Publishing a model creates its table in that schema (§3.4 rule).
- The app's database login needs the right to create schemas. Today it only creates tables in `mod`.

**Today's `mod` tables.** Each moves to its module's schema with `ALTER SCHEMA … TRANSFER`.
- This only changes metadata: no data is copied.
- It runs in a release, one module at a time, when that module is converted.

**Transition:**
- Today's `Definition…` tables stay readable while modules are converted. The engine reads the four new tables first.
- The `admin` tables are made by the schema applier from the admin module's shipped models (§3.4c), not by an EF migration.

### 3.5 Logic

- Most logic becomes model rules and formulas, or flow effects.
- What really needs code becomes a small **named function**. Functions are registered in one list, and a flow calls them by name. This is the only escape hatch, and it is what the 224 `*Operations` and 427 `*Service` files shrink into.

## 4. The way there (no big bang), in waves of parallel sessions

**Wave 1 (two sessions, no shared files):**
- **W1-A, admin foundation:**
  - the slug library: format, generation from the English name, reserved lists, sibling uniqueness;
  - the schema applier made general: `[module].[model]`, always bracketed, dash slugs, system columns as slugs, the ledger, and schemas created on module publish;
  - the shipped `admin` module with its models, made by that applier;
  - the definition store reading `[admin].[...]` first, with the old `Definition…` tables as a fallback.
- **W1-B, slug input:** a read-only slug field in `pems-field` (FieldDescriptor inputs) that:
  - follows a named source field;
  - checks uniqueness among siblings through a data source;
  - freezes once the item is published.

  This is PEMS.UI only. The server-side uniqueness check is W1-A's.

**Wave 2 (three sessions, after wave 1 is merged):**
- **W2-A, change sets and publishing:**
  - Check, Publish (one transaction, with the schema applied), Undo, and Export as a package;
  - the admin-only publish, and the "ready to publish" queue.
- **W2-B, designers:** the model designer (a field list using the slug input), the workflow designer for one model, and the module page.
- **W2-C, slug addresses and derivation:**
  - the `/m/x...` routes and `/api/m/x`;
  - the default list, detail and form screens, and the save, delete and export actions;
  - the permissions `m.x.*` and the text keys `m.x.f`.

**Wave 3:** the pilot `survey`. Convert it, move its tables from `mod` to `[survey]`, compare the resolved screens with the old ones, then delete the old definitions.

**Then:** the other modules, one per PR. Close out by dropping the old kinds and the stored rows, `RecordWorkflow` and the WorkflowPlatform definitions.

## 5. Decisions (owner, 2026-12-11)

1. **Tables.** Four definition tables in `admin`, named by slug: `[admin].[module]`, `[admin].[model]`, `[admin].[screen]`, `[admin].[workflow]`. Shared versions, references, grants, change sets and a ledger sit alongside them. `admin` is a module itself.
2. **Schemas.** One SQL schema per module, named by its slug. Every name is built from slugs: dashes, no underscores, always in brackets.
3. **Slugs.** Each slug is made from the English name in a read-only field, is unique among its siblings only, and is frozen once published.
4. **Workflows.** A workflow belongs to one model, one per model for now.
5. **Publishing.** Publishing from the UI goes through change sets. Only an admin publishes, and an admin may publish their own edits.
6. **Schema changes from the UI (confirmed by the owner, 2026-12-11).** Additive changes and widening are applied live on publish: create a schema or table, add a nullable column, add an index, widen a column. Narrowing, a type change, a rename or a drop never run live. A rename changes the title only, and a removal retires the field (hidden, data kept). A release script, after a backup, drops retired columns and moves tables from `mod` or `dbo` to `[module]`.
7. **Closed (SCRUM-766):** there is no named function any more; every need became a definition or a part of an engine. The question was: is the named function the only escape hatch for code, and is `survey` the pilot? Both are assumed as yes.
8. **Module overlaps (owner, 2026-12-11).** For now the rollout uses the module slugs proposed in the rollout plan. SCRUM-1271 audits and proposes improvements separately, at low priority.
9. **Export and import (owner, 2026-12-11).** One migrator service builds and reads packages. The change-set export and the migrator center both use it. Importing a package puts its definitions into the importer's open change set, so they go through the same check and admin publish.
   - *Built (SCRUM-1272):* `IDefinitionPackages` is the service. The package is the migrator zip with a new kind, `definitions`, which may be unsigned and is still checksummed. The change-set export, the export of one version, `/f/definition-import`, the vendor packager and the migrator center all use the service. The older `pems.definitions/1` JSON file still imports. The definitions of any migrator package become drafts in the runner's open change set. The schema update and the data feed keep their path. Publishing a menu, permission set, record type, reference data or help article now applies it at once; before, the migrator did this after shipping.

## 6. Expected result

- About 3,820 definitions become about 750–950, as estimated on 2026-12-09.
- The 11 kinds become 4.
- The three workflow systems become one.
- The two data systems become one, step by step.
