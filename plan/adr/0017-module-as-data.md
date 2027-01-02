# ADR-0017: A module is data - definitions shipped into the database, code only in engines and the library

- **Status:** Accepted
- **Date:** 2026-12-03
- **Decided by:** Hamid Maleki (owner), chat of 2026-12-03: "building a new module is only JSON files or database rows for its forms, process and permissions; a new component only in the library when needed, engines are modified; otherwise no hand-written code. The JSON ends in the database, so new creations become seed or migration files plus extensions of components and engines."
- **Plan rows:** #997 (this ADR, guideline chapter 10, how-to), #998 (CI guardrail), #10/SCRUM-34 and #14/SCRUM-38 (record types), #999 (workflow kind), #1000 (permission sets), #1001 (lists and sample records), #985 (help articles)
- **Builds on:** ADR-0001 (real tables for user-built entities), ADR-0010 (definition envelope), ADR-0011 (UI definition model), ADR-0013 (component registry), ADR-0014 (definition files shipped into the tables), ADR-0016 (field ownership)

## Context

- Since the ADR-0014 cutover (SCRUM-579) the engines read definitions from the database; the files under `PEMS.Persistence/Definitions/System` are the package the `SystemDefinitionSeeder` installs at every start.
- Forms, pages, layouts, routes, menus, actions, data sources, components and reference data are already definition kinds. What a new module still needed as code: its **tables** (domain entity, DbSet, EF migration, entity catalog line), its **process** (embedded workflow document plus a C# seeder call), its **permissions and roles** (C# seeders), its **help and reference procedures** (C# help seeders) and the **binding of its value lists** (one line per list in `ReferenceDataCatalog`).
- The owner decided on 2026-12-03 that this is no longer acceptable: a module is data, the engines and the component library are the only code that grows.

## Decision

1. **A module is a folder of definitions.** Every definition of a module lives in `PEMS.Persistence/Definitions/System/{kind}/core/{module}-{name}.json`: `appKey` stays `core` (the page, form, action, data and file hosts resolve `core`) and the **module key** (lowercase letters, digits and `-`, for example `strategy`) is the prefix of every key, so `{module}-` names the module's files, addresses (`/p/{module}-...`) and record types, with the ADR-0014 envelope. Nothing else is created for a module.
2. **How a definition reaches the database.** The build copies the folder next to the application as `definitions-system`; at every start the `SystemDefinitionSeeder` ships it into the definition tables (new ones created, unchanged ones upgraded, customised ones kept). After the ship, the **appliers** of the data-bearing kinds run in this order: record schema (tables and columns), permission sets, reference data and sample records, workflows, help articles. A customer who does not take a new release receives the same files as a signed **migrator package** (feed, SCRUM-581/583). So every new creation ends as a seed (the shipped definition) or a migration (the package); there is no third way.
3. **The kinds of a module** (one owner per kind, ADR-0014 ownership list):

| Concern | Kind (payload) | Engine that applies it | State |
|---|---|---|---|
| Records (tables) | `record-type`: fields with type, size, required, unique, lookup target, default; title field; permissions | record schema applier (additive DDL in schema `mod`), record providers and actions | on `main` (SCRUM-34 + SCRUM-38) |
| Value lists and synthetic sample records | `reference-data` with `recordType` (rows go to a record type, no catalog line) and `sample: true` (applied only where samples are on) | reference-data applier | on `main`, SCRUM-1001 |
| Lists, details, dashboards, text pages | `page` (+ `layout`, `view`) | page engine | exists |
| Forms | `form` | form engine | exists |
| Reads | `data-source` with providers `record`, `record-options`, `record-aggregate` (and the existing `entity*` for platform tables) | data engine | `record*` on `main`, SCRUM-34 |
| Writes | `action` with `record.create`, `record.update`, `record.delete`, `action.steps`, `file.upload`, `file.export`, `pdf` | action engine | `record.*` on `main`, SCRUM-34 |
| Address | `route` | route table | exists |
| Menu | `menu` | sidebar sync | exists |
| Process (states, approvals) | `workflow` (the shipped workflow document) + action steps `workflow.start` and `workflow.execute` | workflow engine (`WorkflowShipper`, runtime) | kind, `workflow.start` and status sync on `main`, SCRUM-999 |
| Permissions and roles | `permission-set` (permissions, roles, default grants) + `DefinitionGrants` rows | permission-set applier | on `main`, SCRUM-1000 |
| Help and reference procedures | `help-article` (category, code, type, fa/en title, summary and body, related articles, standard reference) | help applier | on `main`, SCRUM-985 |
| Reports and KPIs | `data-source` `record-aggregate`, dashboard pages, `file.export`, `pdf` | data, page, file and PDF engines | exists (on record types with SCRUM-34) |
| Attachments | `file.upload` step writing a `file` field of a record type | file engine | exists |

4. **Record types (ADR-0001 applied).** A `record-type` is a real table `mod.{key}` (the key with `-` as `_`, for example `mod.strategy_objective`) (identifiers checked, at most 128 characters) with system columns `Id` (identity key), `RecordKey` (stable key of a shipped row), `IsActive`, `CreatedAtUtc`, `CreatedBy`, `UpdatedAtUtc`, `UpdatedBy`, `RowVersion`, plus one column per field. Field types: `text` (`maxLength`, default 200, `multiline`), `number` (int), `decimal` (`precision`, `scale`), `date`, `datetime`, `bool`, `choice` (a value of a `reference-data` list), `lookup` (the `Id` of another record type, `target` = its key), `user` (a user name), `file` (the stored file key), `status` (the workflow stage key). A text field may carry `numbering` (the next number of a pattern, SCRUM-35) and any field but lookup, file, status and user may carry `compute` (an expression over `values`, SCRUM-35). The schema applier is **additive only**: it creates a missing table and adds a missing column; a removed field stays in the table, a changed type or size is reported as a problem and waits for the schema-change planner (#13); it never drops or alters data. Reads and writes go through the record providers and actions with the permissions and roles the record type declares, always parameterised.
5. **The only code that may grow** is the component library (`PEMS.UI`, `PEMS.UI.Abstractions`) and the engines (`PEMS.Web/Definitions`, `PEMS.Web/Navigation`, `PEMS.WorkflowPlatform`, `PEMS.Persistence/Definitions`, `PEMS.Persistence/Workflow`, `PEMS.Application/Definitions`, generic hosts, their migrations for engine tables). A change there is generic (no module name, key or screen in the code), backwards compatible, tested, and declared in the pull request as `engine-change: SCRUM-n`. Order of the robust-flexibility rule: use an existing capability, modify the closest one, create a new generic one only when nothing fits.
6. **Never in a module:** a controller, a Razor view or page, a static script or style, a domain entity class or DbSet, an EF migration for a module table, a C# seeder, a module service or handler, a resx key for a definition text, a hard-coded menu item, a key-based exception inside an engine. When a module needs something the engines cannot express, the module builder asks for an engine or component change (a Jira issue under the engine epic, generic wording) and waits or continues with the parts that can be expressed.
7. **Guardrails.** `tools/module-guard/guard.py` (SCRUM-998) runs on every pull request: it refuses new module code (point 6), asks for `engine-change: SCRUM-n` when engine or library code is added, and checks every shipped definition (envelope, path, known kind, both languages, no script, inline style or external address). The ratchet test (SCRUM-611) and `tools/definition-audit/audit.py` stay.
8. **Data rules.** Sample records are synthetic (never customer or partner data, no real names, logos, codes or addresses); they stand in `Definitions/Samples`, carry `sample: true`, are in no release (SCRUM-1594) and are applied only when `Definitions:Samples:Apply` is on (demo, UAT, development). Reference procedures are neutral (no organisation identity).

## Alternatives considered

| Option | Why not |
|---|---|
| Keep entities as C# classes and EF migrations per module | Every module needs code, a build and a deploy; the owner's decision rules it out. |
| One generic record table with a JSON column (ADR-0001 option b) | ADR-0001 chose real tables for user-built entities: filtering, sorting, reporting and row-level security stay plain SQL. |
| Slot columns (Text01..Text20) in one table | Hides the meaning of columns, limits the number of fields, makes reports unreadable. |
| A module designer first | The designers (#56, #439) write the same definitions later; the path must exist before the designer. |

## Consequences

- Good: a module is reviewable as JSON, ships by the same seeder and package as every other definition, and an administrator can see, grant, customise and roll it back like the rest; the engines become richer for every module.
- Cost: the record engine (SCRUM-34/38) and the three new kinds must land before the first module can be merged; until then module builders author their definitions on their branches and merge them once the kinds are on `main` (a definition of an unknown kind stops the start).
- Follow-up: schema-change planner (#13), field type catalog (SCRUM-35), generic attachments and comments panel (SCRUM-43), module wizard (SCRUM-77) and access designer (SCRUM-81) build on these kinds.
