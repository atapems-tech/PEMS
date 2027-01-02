# 01 - Engineering standards (read for every task)

`R<n>` = rule n of the Instructions, `plan/sheets/instructions.md`.

## 1. Architecture

Dependencies point inward.

| Project | Responsibility |
|---|---|
| `PEMS.Domain` | entities, enums, `BaseEntity`; **no dependencies** |
| `PEMS.Application` | DTOs, interfaces, the parts of the engines that need no database or web |
| `PEMS.Persistence` | `PEMSDbContext`, EF configurations, the shipped definitions, the install and update |
| `PEMS.Migrations` | EF migrations, model snapshot, design-time factory |
| `PEMS.Infrastructure` | files, e-mail, outside integrations |
| `PEMS.AI` | Ollama, OCR, parsing, extraction (local only) |
| `PEMS.Licensing` | the one licence engine |
| `PEMS.UI`, `PEMS.UI.Abstractions` | the component library and its contracts |
| `PEMS.Web` | the generic hosts and engines (`Definitions/`), API, start |
| `PEMS.Shared` | shared helpers |
| `PEMS.Tests`, `PEMS.UI.Tests` | tests |

- **No business logic in controllers or views** (2026-12-16). A controller binds, authorizes, hands the definition to the engine and returns its answer.
- **Engines once** [R3]: forms, workflow, access, row filter, events, reports and licence each have exactly one implementation. No second workflow, permission model or grid.
- **No module code** [R4]: a module is only definitions; what an engine cannot say becomes a generic input ([chapter 10](10-module-development-pattern.md) section 0). An ADR ([plan/adr](../../plan/adr/README.md)) records a decision about the architecture; it is no way around this rule.
- **Extend, do not duplicate.** Look at what exists first, and keep its folders and names.
- **One row filter** [R12]: every way to data (list, search, report, export, API, AI) goes through the central row access. No direct role check.
- **Go forward** [R6]: no compatibility layer unless a live customer needs one.
- **No customer fork** [R17]: differences are the licence, the settings, and packages of definitions.

## 2. Code style

- Match the code around you; read two neighbouring files before you write a new one.
- English identifiers, .NET casing, one type per file. Async all the way, with the `Async` suffix and a `CancellationToken` where there is I/O.
- Entities inherit `BaseEntity` unless a reason is stated. Soft delete by `IsActive` where it is used. **History records (calibration, maintenance, audit) only grow**: never overwritten, never deleted.
- Lists use `PagedResult<T>` and one paging contract on the server. Enums or lookups, not free strings.
- An enum that is compared by size is declared in the order of its severity, with a test of its first value.
- Persian XML comments explain the business rule on domain entities; everything else in the code is English.
- A comment says why, not what. No commented-out code, no TODO without a Jira key.
- Improve poor code you pass through, within the scope [R15].
- **Superseded code and files are deleted in the same change** (2026-12-19); git keeps them. Only the old SQL scripts of R23 lie in `legacy-trash/`, until the owner agrees to delete them.

## 3. Database [R6, R23]

- **Three ways to change a table** (2026-12-23), each applied by the program itself, never by hand-run SQL:
  - a table of the platform (an EF entity): a new migration, `dotnet ef migrations add <Name> --project PEMS.Migrations --startup-project PEMS.Web`,
    then `python tools/migrations/shorten.py` (the file beside it holds a copy of the whole model, slow to compile; a test holds this);
  - a table of a model: its definition (only adds);
  - an old table a model adopts: a guarded migration ([chapter 05](05-environment-and-commands.md), "A restart applies everything").
- **Never edit an applied migration;** add one. What EF cannot model goes into `migrationBuilder.Sql`.
- **Entity or mapping, migration and snapshot go in one pull request** (2026-10-27). `dotnet ef migrations has-pending-model-changes` must be clean.
- After taking in `main`, your unmerged migration must be the newest: delete it, take the snapshot of `main`, add it again. Never `--no-build` right after adding a migration: the old build gives an empty one.
- **Released migrations never change** (`deploy/db/released-migrations.sha256`, `MigrationCompatibilityRulesTests`). A breaking change goes over two releases: add and copy, switch the code, drop later. A NOT NULL column on a filled table needs a default or a data step. Rules and rollback: [CODE_FIRST_DATABASE.md](../deployment/CODE_FIRST_DATABASE.md).
- **A new migration that loses or rewrites data says so** (`python tools/definitions/migrations.py`, in `score.py --ready`): dropping a table or a column, making one narrower or
  required, a required column without a default, deleting rows, an UPDATE without WHERE. In C# `// data-loss-approved: SCRUM-n why, and where the data went`; in a migration file of the
  definitions the field `dataLossApproved` with the same words. `TableFingerprints` proves the rest: the rows of each table and a checksum of each column before and after the update.
- **A new migration only adds** (SCRUM-1592, the same check): a new column may be empty or has a default of the database; renaming, narrowing and taking away wait for the version after. So the version before still opens the
  database and a client can go back for some days without a loss. Where it cannot be done: `// no-way-back: SCRUM-n why` in C#, `noWayBack` in a file of the definitions.
- **Upgrade from every supported release**, at least the last two: `DatabaseUpgradePathSqlTests` upgrades each with data and compares it with a fresh install. A new release goes into `deploy/db/supported-releases.json` with its set of migrations (not only the last name) and its checksums.
- **The migration chain** (`.github/workflows/migration-chain.yml`: empty install, then upgrade from `main`, on a real SQL Server) passes before a change goes to `staging` or `demo`. A failing migration is repaired by a new one.
- Environments with real data take a backup (copy only) before each update and stop when it fails (`Database__BackupBeforeUpdate=true`); it is the way back. Take one yourself before you update a database with real data.
- **A transaction you open runs inside the execution strategy** (`Database.CreateExecutionStrategy()`), because the program connects with retry on; in memory nobody sees the fault. Save with `acceptAllChangesOnSuccess: false` and accept after the commit. Prove it on SQL Server with retry on, like `RecordTransactionTests`.
- **A migration may change the form of users' data and brings no records** (SCRUM-1594). Rows go only to the lists in `shipped-content.json`.
- A step that writes starting rows can run again without harm. Value lists and starting rows are definitions (`seed` of a module), not seeders or migrations.
- **Document numbers come from the numbering** of the model or `INumberingService`, by the administrator's pattern, in one atomic step; never `Count()+1`. A typed number counts only when the pattern allows it. Existing numbers never change; an import keeps the number of the source.
- Read the key of a new row after the save, never before.
- Do not join catalogue views of SQL Server in SQL (their collations differ): read them apart and join in C#.
- **Decided, not built yet** (2026-10-27); a reviewer checks it by hand until then:
  - a deploy proves that its newest migration is applied, and a failed start shows a maintenance page with 503 (SCRUM-415).

## 4. Settings and secrets [R24, R10]

- Every setting stands in `env/<name>.env` of **every** environment and is read with `Required*`. A test keeps the keys of the files equal and looks for secrets.
- Secrets stand only in `env/<name>.secrets.env` (ignored by git) or in environment variables; add the key to the `.example` file.
- No value that depends on the environment (address, credential, port, lifetime, culture, policy flag) stands in code. `appsettings.json` stays empty.
- No real secret, key or connection string in the repository, a package, a log, Jira or chat. The licence signing key never touches a development machine.
- **The repository is public** (2026-12-17): no customer name, personal data or private path either, in code, documents, tests, issues or pull requests.
- Before you move a literal into the settings, classify it ([CONFIGURATION_CONSTANTS.md](../design/CONFIGURATION_CONSTANTS.md)): policy constants and domain rules stay in code.
- A new gate that can refuse work ships switched off in every environment file, a test proves that it then does nothing, and switching it on is its own task. (Not a bypass: licence checks of a release follow rule 11.)

## 5. Offline product [R1]

- Production has no internet: no CDN, outside call, telemetry or online licence check. Assets come from `wwwroot`. Only the website and the demo are online, and they are separate deployables [R18].
- `OfflineAssetsTests` and `tools/UiAudit/pattern-audit.py` fail on an outside address.
- How a library is taken in: [chapter 03](03-libraries-tools-and-research.md) section 1.

## 6. Security

**Input and output**
- **One validator:** forms, API and imports check a field with `FieldValidator` and answer with the stable codes of [FIELD_VALIDATION_CATALOG.md](../architecture/FIELD_VALIDATION_CATALOG.md) in one error list. A new constraint is a code, a case and a row of the catalogue (a test keeps them in step), never a check in a controller.
- Validate on the server. Encode output: never `Html.Raw` on user data, and never `PemsJson` text (it is for storage) in HTML without encoding. Antiforgery on every request that changes something, `fetch` too.
- No SQL built from strings.

**Access**
- Authorize in the service or policy, not only by hiding. Check the row access of every new query.
- A right, scope or upload policy that a new part can forget has **no default**: leaving it out is refused, and one test finds it.
- An address without sign-in has a named rate limit. A value that may be used once is a concurrency token.
- "Local only" checks the address of the connection and every forwarded hop.

**Files**
- Every action that takes a file carries `[UploadPolicy(...)]`; `UploadGuardFilter` checks type, size and content before it runs (`UploadGuardTests` finds a missing one). A new file type goes into `UploadPolicy`.
- Never write into `wwwroot`. Store through `IFileStorageService`, serve through `FilesController`, so that the safe headers are added.

**Accounts and passwords**
- **A deploy, update or migration never creates, resets or changes an account or password** (2026-10-27). The first administrator is made only on an empty user table. `AdminPasswordSurvivesUpdateTests` and `AccountSafetyOfMigrationsAndPipelinesTests` guard it.
- A new password differs from the current one and the last N (`Authentication__Password__HistoryCount`), on every path. Set passwords only through `UserManager` (`PasswordHistoryTests`).
- Every path that recovers an account or gives administrator rights writes a security event with a fixed code and renews the security stamp.
- **Decided, not built yet** (2026-10-27, SCRUM-411): on an empty user table every request goes to `/setup`, where the administrator is created as the last install step with a one-time code from the server; the page is gone once one exists; a password from a secrets file must be changed at first sign-in; a client build never holds one.

**Data that leaves**
- No secret or personal data in a log; structured logging with Serilog. AI runs on the premises.
- A search for secrets looks for names as well as values, and over the complete history, never a shallow clone.

## 7. Localization [R5]

- Persian and right-to-left by default. Dates are shown in Jalali and stored in Gregorian UTC. Every screen works in `fa` and `en`.
- **The text of a definition stands in it, in fa and en** ([chapter 10](10-module-development-pattern.md) section 7a). Resource keys are only for the texts of the program itself; each needs its Persian entry (`LocalizationKeyCoverageTests`). No visible text is written into a view or script.

## 8. Tests and Definition of done

Tests and builds: [chapter 05](05-environment-and-commands.md), "Tests", the one home of all their rules.

**In Review** needs:
1. every *Done when* item is met and shown with evidence: file and line, commit, test or screenshot [R13];
2. new behaviour of an engine has a test, a repaired bug has the check that would have found it, and the light run of the batch is green;
3. sections 3 to 7 hold: migration, settings, offline, access and rows, both languages;
4. the six artefacts [R22] are up to date ([chapter 06](06-knowledge-and-guideline-maintenance.md)), with the Supportability Matrix [R21];
5. what was not run or tried stands as an open line on the QA checklist ([chapter 07](07-qa-check-in-the-ui.md)).

**Done** needs the QA check of chapter 07. A Done row whose test plan says "Needs QA" is not trustworthy [R14]: add or correct the case.

## 9. Git

- Names of branches, commits and pull requests: [AGENTS.md](../../AGENTS.md). Life of a branch: [chapter 00](00-task-lifecycle.md).
- One logical change per commit. Stage named files only, and read `git status` before each commit.
- Versions: the system is `YYYY.MM.PATCH`, components are SemVer [R9]; plan files have none.
- Plan files (`plan/rows`, `plan/sheets`) change by pull request; then `python tools/plan-sync/plan_sync.py check`.
