# Robust DEC audit of main - 2026-12-03 (SCRUM-1038)

Snapshot of `main` at `8049d174` against **Robust DEC** ([guideline 10 section 0](../../guidelines/10-module-development-pattern.md#0-robust-flexible-dec-the-one-pattern-owner-2026-12-03-scrum-1038)): Data -> Engines -> Components, ladder Use -> Extend -> Create, nothing hard-coded, code only in engines and the library, every text in fa and en.

Method: read-only. `git ls-tree` and `git grep` on `origin/main`, and the module guard's strict definition check (`tools/module-guard/guard.py`, `check_definitions` with content checks on) over every shipped definition. Nothing was built or run against a database (no SQL Server in this session). The counts are a picture of the code, not of a running installation.

## 1. What already follows the pattern

| Rule | Evidence on main |
|---|---|
| 1 Data holds the definitions | Every kind is owned by `database` (`DefinitionOwnership.Defaults`); `SystemDefinitionSeeder` ships 5,196 shipped definitions into the tables at every start |
| 2 Engines know no module | No `key == "..."`, `case "<module>"` or `StartsWith("<module>-")` was found in `PEMS.Web/Definitions`, `PEMS.Application/Definitions` or `PEMS.UI` |
| 3 Engines choose components | Pages and forms render through `PageHost` and `FormHost` with registered `PEMS.UI` components; 16 controllers are hosts or infrastructure (account, recovery, WebAuthn, culture, theme, files, search, badges) |
| 5 Ladder for looks | Typed Baseline: every component instance takes `variant` and `size` |
| 6 Modules have no code | The eight module keys (corp-strategy, erm, km, productivity, maturity, indicators, services, supply: 1,919 definitions) use only generic providers (`record`, `record-options`, `record-aggregate`, `record-workflow`, `user-options`, `entity-options`) and handlers (`record.*`, `workflow.*`, `file.*`, `action.steps`) |
| 7 fa and en in definitions | The strict guard check finds **0 problems in all 5,196 definitions** (envelope, path, kind, fa/en texts, record twins, no script, inline style or external address) |
| Engine messages | Engine texts in `PEMS.Web/Definitions` are `TranslatableText.Of(("en", ...), ("fa", ...))` |

## 2. Where main does not follow it yet

| # | Gap | Rule | Size on main | How it closes (Robust DEC step) |
|---|---|---|---|---|
| G1 | **Legacy screens run on hand-written services.** Their UI is definitions, but their reads and writes call `[PemsOperation]` methods through provider `operation` / `operation-options` / `operation-file` and handler `operation.invoke` | 1, 4, 6 | 3,277 legacy definitions; **1,773** of them call a hand-written operation (1,052 data sources, 721 actions); 114 `PEMS.Web/Services/*Operations.cs` with 113 interfaces in `PEMS.Application/Interfaces` | Per domain family: move the table to a `record-type` (or register the entity for the generic `entity` provider), the rules to record-type `rules`/`rowAccess`, the process to `workflow`; switch the definitions to `record`/`entity` providers and `record.*`/`entity.*` handlers; delete the service. Extend the record engine where a service rule has no generic home |
| G2 | **Static domain model** | 1, 4 | 279 entity classes in `PEMS.Domain/Entities`, 346 `DbSet` lines in `PEMSDbContext` | Follows G1 family by family; an entity stays only as a platform table (identity, audit, definitions, files) |
| G3 | **One-language text hard-coded in services** | 4, 7 | about 1,381 Persian-only string lines in `PEMS.Persistence/Servises` (results such as `return (false, "...")`, `Error = "..."`), more in `PEMS.Web/Services`, `PEMS.WorkflowPlatform/Services`, `PEMS.Web/Security` | Each message becomes `TranslatableText` with fa and en (or a resource key with both); a check that fails on a Persian-only string literal outside comments |
| G4 | **C# seeders that write rows directly** | 1, 4 | 61 seeders; 12 go through definitions (`ReferenceDataCatalog`, `ShippedWorkflowCatalog`); 49 still write rows or texts in code (help content, equipment classes, permissions, ...) | Convert each to `reference-data`, `help-article`, `permission-set` or `workflow` definitions (Data); the seeder keeps one line |
| G5 | **Per-screen scripts and styles left behind** | 0.5 never-list | `PEMS.Web/wwwroot/js/views`: 37 scripts, **28 not referenced by file name** (letter, equipment, work order, warehouse, admin screens); 15 styles and 14 scripts under `css/` and `js/` not referenced by file name (`pems-letter-details.css`, `pems-team-details.js`, `dcc-register.*`, ...) | Confirm no dynamic loader uses them, then delete; a live per-screen behaviour moves into the registered component that renders it (Extend) |
| G6 | **Razor views outside the library** | 3, 0.5 | 21 in `PEMS.Web/Views/Shared` (layout, sidebar, partials), 11 in account/recovery/break-glass, 2 view start/imports, 4 in `Areas` (view imports and starts), 2 hosts; ratchet baseline holds 40 views and 19 controller actions | Layout, sidebar and partials become components of the library (Extend or Create); account screens stay host/infrastructure (listed in `classification.json`) |
| G7 | **Stray projects in the tree** | 0.5 | `WebApplication1/` (template Razor Pages app, 7 pages) and `legacy-trash/`: 88 files | Delete after the owner's yes; they are not product |
| G8 | **No refusal of `files` ownership outside development** | 1 | `DefinitionOwnership` accepts `Definitions:Ownership:{kind}=files` in any environment; nothing in `Program.cs` checks the environment | Engine Extend: refuse the start when a kind is owned by `files` and the environment is not Development (log the kinds) |
| G9 | **A module list outside its prefix** | 5a switch | `reference-data/core/risk-indicators.json` belongs to `erm` but has no `erm-` prefix, so switching `erm` off does not hide it | Rename to `erm-risk-indicators` with a route for any old address (Data) |
| G10 | **Menu tree in code** | 4 | `PEMS.Web/Security/NavigationVisibilityTree.cs` builds navigation nodes in code next to the `menu` definition kind | Check whether it only evaluates the synced sidebar; if it adds items, move them to `menu` definitions |

## 3. Development loop (rule 0.6)

The files hot reload exists (`FileDefinitionStore` watches `Definitions:Files:Folder`; `Definitions__Ownership__{kind}=files`), so a developer can edit a JSON definition and reload the browser without a build. G8 is the only missing guard of that loop.

## 4. Backlog proposal (not created, waits for the owner)

One issue per gap class under epic SCRUM-7, worded generically, G1 split per domain family (letter, work, equipment, production, pc, tm, vdr, eng, ...) after `python tools/definition-audit/audit.py --write`. G7 needs the owner's yes before deletion. G3 and G5 add a check that fails for the next instance, so the numbers only go down.
