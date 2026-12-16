# Optimised tests after the redesign waves (SCRUM-1276)

Prepared 2026-12-11 against `origin/main` at `0ea98cba` (#1255). Nothing was built or run for this report; the owner runs the build. Runner: `tools/tests/Run-OptimisedTests.ps1`. Parent: SCRUM-1250.

> **Owner rule, 2026-12-11: light tests only.** Until the redesign is finished, every check runs T0 to T2 only: the build plus light tests. T3 (the heavy families, SQL included) runs once, at the very end of the redesign, after rollout wave R17 (`reports/redesign-rollout-plan-2026-12-11.md`). This replaces the heavy run at each batch end.

## 1. Where we stand

- **Last green build:** #1224 on `b28ee3f4`, which already holds #1222. `dotnet build PEMS.slnx` succeeded and the focused tests passed (360/360).
- **Not built on main:** #1223 to #1255, about 30 PRs. These are the redesign waves 1 to 3 (SCRUM-1251 to 1265), the survey snapshot (SCRUM-1270), and the migrator service (SCRUM-1272, #1255). #1223 was built and tested on its own branch (266/266 UI tests).
- **Size of the change:** 184 files, +20,160 / -342 lines. 19 new test files (about 129 tests) and 9 changed ones have never been compiled. All of them are light: plain unit or in-memory.
- **Size of the suites:**

  | Suite | Test attributes | Notes |
  |---|---|---|
  | `PEMS.Tests` | 4,415 | 536 files |
  | `PEMS.UI.Tests` | 410 | plus 112 golden manifests |
  | Node tests | 7 files | `tools/js-tests` |

  About 56 `PEMS.Tests` classes need SQL Server. The runner finds them by their helpers (`DisposableSqlDatabase`, `ThrowawaySqlServer`, `CreateSqlServerOrThrow`, `UseSqlServer`, `SqlConnection`, `PEMS_TEST_CONNECTION`) or by a file name that contains Sql, LiveDb or RealSql.

**Expected failure (a test failure, not a compile error).** `PEMS.Tests/Definitions/ShippedKinds.cs` does not register the names that the unbuilt PRs added in `Program.cs`:

- the handlers `change-set.ready`, `.send-back`, `.publish`, `.undo`, `.rename`, `.export`, `record.save` and `workflow.transition`;
- the grid providers `change-sets`, `change-set-items` and `change-set-check`;
- `ModelWorkflowProvider`.

`ActionDefinitionKind` and `DataSourceDefinitionKind` refuse an unknown handler or provider when they load. So the classes that load the whole shipped package through `ShippedKinds` will probably fail: `DefinitionCutoverTests`, `ComponentDefinitionTests`, `FileDefinitionStoreTests`, `PageRendererTests`, `PilotPagesTests` and `RecordViewTests`.

#1222 fixed the same failure for `record.import.*`. If it shows up, the fix is to add the names to `ShippedKinds`, in a commit named `SCRUM-1276: fix build of the batch (hamid)`.

## 2. Tiers

`-Tier N` builds once, then runs T1 to TN in order with `--no-build`. A class or namespace that already ran in a lower tier is excluded from the later steps. `-Only` runs tier N alone.

A filter names a class as `FullyQualifiedName~<namespace>.<Class>.`. The trailing dot stops a prefix match, so `SlugTests` does not also run `SlugInputTests`.

The runner applies the guard from guideline 05 (SCRUM-1211):

- one test process on the machine at a time;
- no step starts with less than 1.5 GB of free RAM;
- a step is killed after 20 minutes;
- SQL classes run only with `-IncludeSql`, at most 5 per `dotnet test`.

Anything that did not run goes into `summary.md` as a `not done` line with its exact command.

### T0: build

`dotnet build PEMS.slnx -c Release -nologo -v minimal -m:2 -nodeReuse:false -clp:Summary`

- Warnings are shown on the console and counted in the summary. The log is `T0-build.log`.
- `-m:2 -nodeReuse:false` avoids `MSB4166` when other sessions are building too.
- If the build fails, no test step runs.

### G: the module guard, must pass (SCRUM-1281)

The module-guard check turned red on main twice because pull requests were merged while it was red, and this runner did not run it. Step G now runs, after the build and before T1, at every tier (`-Tier 0` too), the same checks as the "PEMS module guard" pull request workflow plus the controller classification:

| Line | Command (from the repository root) |
|---|---|
| guard self-test | `python tools/module-guard/guard.py --self-test` |
| guard | `python tools/module-guard/guard.py --base origin/main` |
| g3 self-test | `python tools/module-guard/g3_literals.py --self-test` |
| g3 literals | `python tools/module-guard/g3_literals.py` |
| rest-inventory classification | `python tools/rest-inventory/classify.py --check` |

- Each line is a row of `summary.md` (tier `G`) with its exit code and the last line it printed (a line on stderr is named apart, `; stderr: ...`; its output is in `G-<line>.err.log`); the header says `G module guard (must pass): passed (5/5 checks, base origin/main)` or `FAILED`. The output of each line is in `G-<line>.log`.
- A failed line, or Python missing from the PATH (`not done`), fails the run (exit 1). Without `-ContinueOnFailure` the tiers after it are written as `not done`; with it they run, and the run still exits 1.
- A Python installed from the Microsoft Store (under `WindowsApps`) is used when it really runs and no other Python is on the PATH; the Store's placeholder is skipped. Self-test of this and of the G row: `powershell -File tools/tests/Test-RunOptimisedTests.ps1` (no build).
- The guard compares with the local `origin/main`: fetch first (`git -c http.version=HTTP/1.1 fetch origin`), or pass `-GuardBase <ref>`.
- G needs no build, so it runs even when the build failed.

### T1: the focused tests named by the unbuilt PRs

Under two minutes of tests after the build. These are the classes named in the bodies of #1224 to #1255, plus the ones those PRs affect without naming them.

**PEMS.Tests: classes named in the PR bodies**

- `PEMS.Tests.Definitions.SlugTests` (#1227, #1249)
- `PEMS.Tests.Definitions.ModelSchemaTests` (#1229)
- `PEMS.Tests.Definitions.DefinitionKindHarnessTests` (#1229)
- `PEMS.Tests.Definitions.ModuleSwitchTests` (#1229, #1232)
- `PEMS.Tests.Definitions.AdminModuleTests` (#1230, #1234, #1250)
- `PEMS.Tests.Definitions.AdminDefinitionTablesTests` (#1231)
- `PEMS.Tests.Definitions.ModelRecordsTests` (#1233, #1248, #1251)
- `PEMS.Tests.Definitions.ChangeSetTablesTests` (#1234, #1250)
- `PEMS.Tests.Definitions.ChangeSetServiceTests` (#1236)
- `PEMS.Tests.Definitions.KindDesignerTests` (#1235, #1237, #1240, #1247, #1249)
- `PEMS.Tests.Definitions.WorkflowDefinitionKindTests` (#1237, #1250)
- `PEMS.Tests.Definitions.ModelDefaultsTests` (#1238, #1248, #1250, #1251)
- `PEMS.Tests.Definitions.ModelPermissionsTests` (#1239)
- `PEMS.Tests.Definitions.ChangeSetPagesTests` (#1242, #1252, #1255)
- `PEMS.Tests.Definitions.ScreenFieldsTests` (#1245, #1247)
- `PEMS.Tests.Definitions.ModelFieldRuntimeTests` (#1248, #1251)
- `PEMS.Tests.Definitions.RecordViewTests` (#1248)
- `PEMS.Tests.Definitions.ComponentDefinitionTests` (#1248)
- `PEMS.Tests.Definitions.ShippedPageExpansionTests` (#1248)
- `PEMS.Tests.Definitions.FormEngineTests` (#1249)
- `PEMS.Tests.Definitions.ModelWorkflowRuntimeTests` (#1250)
- `PEMS.Tests.Definitions.ChangeManifestCoverageTests` (#1250)
- `PEMS.Tests.Definitions.ModelEnginesTests` (#1251)
- `PEMS.Tests.Definitions.ActionConventionsTests` (#1251)
- `PEMS.Tests.Definitions.RecordRulesTests` (#1251)
- `PEMS.Tests.Definitions.RecordSearchTests` (#1251)
- `PEMS.Tests.Definitions.RecordReminderTests` (#1251; the class name is singular)
- `PEMS.Tests.Definitions.RecordRollupTests` (#1251)
- `PEMS.Tests.Definitions.StagedImportTests` (#1251)
- `PEMS.Tests.Definitions.SetPublishRoutingTests` (#1252)
- `PEMS.Tests.Definitions.DefinitionHistoryTests` (#1255)
- `PEMS.Tests.Definitions.DefinitionsApiControllerTests` (#1255)
- `PEMS.Tests.Definitions.DefinitionCutoverTests` (#1224)
- `PEMS.Tests.Deployment.MigrationPackageTests` (#1255)
- `PEMS.Tests.Deployment.DefinitionPackagesTests` (#1255)
- `PEMS.Tests.Deployment.PackageBuilderTests` (#1255)
- `PEMS.Tests.Deployment.PackageFeedApplierTests` (#1255)

**PEMS.Tests: not named, but affected**

- These build a changed constructor directly:
  - `PEMS.Tests.Definitions.DefinitionPublishGuardTests`
  - `PEMS.Tests.Definitions.DefinitionEditorOperationsTests`
  - `PEMS.Tests.Definitions.DesignerEditorsTests`
- These use `ShippedKinds.Build`:
  - `PEMS.Tests.Definitions.FileDefinitionStoreTests`
  - `PEMS.Tests.Definitions.PageRendererTests`
  - `PEMS.Tests.Definitions.PilotPagesTests`
- These validate the workflow and model kinds:
  - `PEMS.Tests.Definitions.BilingualRuleTests`
  - `PEMS.Tests.Definitions.WorkflowResponsibleTests`

**PEMS.UI.Tests** (#1223, #1228, #1249)

- `PEMS.UI.Tests.DataGridTests`
- `PEMS.UI.Tests.ComponentManifestTests`
- `PEMS.UI.Tests.ComponentSettingsTests`
- `PEMS.UI.Tests.SlugInputTests`
- `PEMS.UI.Tests.FormEngineRenderTests`
- `PEMS.UI.Tests.FieldInputsTests`

**Node** (#1228)

- `node tools/js-tests/pems-slug.test.js`

That is 45 + 6 classes and one node file. None of them needs SQL Server.

### T2: the light families (validators, ratchets, definitions)

All of these are free, source-scan or in-memory. They take a few minutes after the build. The classes T1 already ran are excluded.

**The surface parity (SCRUM-1283), a step of its own (`T2-surface-parity`):**

- `PEMS.Tests.Surface.SurfaceParityTests`: every shipped group's resolved surface (each module, and `platform/<segment>` for the definitions no module owns) equals its golden with its accepted changes. See `docs/testing/SURFACE_PARITY.md`.
- `PEMS.Tests.Surface.SurfaceProofTests`: three losses in survey and five losses and a widening in corp-strategy are each reported as their own change.

They are in memory but take about 15 minutes (168 groups, every known role, three worlds), so they moved from T1 to T2 and run in their own `dotnet test` with their own timeout.

**Namespaces:**

- `PEMS.Tests.Definitions` (932 tests: the definition engines, the ratchets and the guards). Its one SQL class, `AuditTemporaryKeySqlTests`, is excluded.
- `PEMS.Tests.Validation`
- `PEMS.Tests.Expressions`. This spawns node; with `PEMS_REQUIRE_NODE=1` a missing node fails instead of skipping.
- `PEMS.Tests.Plan` (`MigrationClassificationTests`)
- `PEMS.Tests.Api`: conformance, policy gate, pipeline baseline and OpenAPI. The CI hard gate runs this namespace too.

**Ratchet and guard classes outside those namespaces:**

- `PEMS.Tests.Web.LanguagePurityTests`
- `PEMS.Tests.Web.LocalizationKeyCoverageTests`
- `PEMS.Tests.Web.PersianMessagesAndTitlesTests`
- `PEMS.Tests.Web.UiStandardTests`
- `PEMS.Tests.Ui.SharedPartialsGoldenTests`
- `PEMS.Tests.Security.UploadGuardTests`
- `PEMS.Tests.Authorization.RoleCatalogTests`
- `PEMS.Tests.Rcm.RcmCatalogCoverageAndSearchTests`

**Whole projects and files:**

- `PEMS.UI.Tests`, the whole project (410 tests: components, golden manifests, `AdoptionRatchetTests`, `UiRegistryDriftTests`, `GuidelineRegistryTests`, `LiteralTextGateTests`, `DefaultTextsTests`).
- Every `tools/js-tests/*.test.js`.

The ratchets read their baselines from:

- `plan/sheets/definition-ratchet.json`
- `plan/sheets/classification.json`
- `plan/sheets/change-manifest-audit.md`
- `plan/migration-classification.csv`
- `tools/UiAudit/adoption-baseline.json`

All of these are present on main.

### T3: the heavy families, once

Runs only once, at the end of the redesign (after R17); not after the waves.

| Step | What it runs | Expected time |
|---|---|---|
| T3a | `PEMS.Tests.Web`, the whole namespace (280 tests, mostly source scan) | 7 to 11 minutes |
| T3b | The rest of `PEMS.Tests`, without the namespaces and classes already run and without the SQL classes: Cmms, Authorization, Inventory, Procurement, Engineering, Security, PartCatalogue, Rcm, Help, Workflow, Deployment, Organization, Licensing, Cartable and the smaller folders | longest step |
| T3c | `PEMS.UI.Tests`, only if T2 did not run it | short |
| T3d | node tests, only those not run yet | short |
| T3e | With `-IncludeSql` only: the SQL classes, 5 per `dotnet test`, against local SQLEXPRESS or `PEMS_TEST_CONNECTION` | depends on SQL Server |

Without `-IncludeSql`, T3e is written as one `not done` line.

The largest SQL classes:

- `ManualContractCreationSqlTests` (31)
- `ContractCreationAtomicitySqlTests` (23)
- `FilesControllerAccessTests` (12)
- `OrganizationMasterDataReadinessTests` (11)

`-Tier 3 -Only` covers the whole solution without the lower tiers: it is T3a plus everything else.

## 3. Commands

```powershell
# the owner's step: build once, then T1; stop there if T1 fails
./tools/tests/Run-OptimisedTests.ps1 -Tier 1

# build once, then T1 and T2 (T2 skips the classes T1 ran)
./tools/tests/Run-OptimisedTests.ps1 -Tier 2

# build once, then T1, T2 and T3, with the SQL families (SQL Server needed)
./tools/tests/Run-OptimisedTests.ps1 -Tier 3 -IncludeSql

# the build only, or the build and one filter on its own
./tools/tests/Run-OptimisedTests.ps1 -Tier 0
./tools/tests/Run-OptimisedTests.ps1 -Tier 0 -Filter "FullyQualifiedName~PEMS.Tests.Definitions.SlugTests."

# narrow a tier: -Filter is ANDed onto every step
./tools/tests/Run-OptimisedTests.ps1 -Tier 2 -Filter "FullyQualifiedName!~ShippedWorkflowParityTests"
```

Parameters:

| Parameter | Meaning | Default |
|---|---|---|
| `-Only` | run tier N alone | off |
| `-ContinueOnFailure` | go on to the next tier after a failure | stop |
| `-Force` | start even if another `testhost` is running | off |
| `-TimeoutMinutes` | kill a step after this long | 20 |
| `-MinFreeGB` | free RAM a step needs to start | 1.5 |
| `-ResultsRoot` | where the results go | `C:\titan-wt\test-results` |
| `-GuardBase` | the base the module guard (step G) compares with | `origin/main` |

Results go to `C:\titan-wt\test-results\<yyyyMMdd-HHmmss>\`. C: is used because D: has under 5 GB free. Each run writes:

- `T0-build.log`;
- `G-<line>.log` and `.err.log` for each line of the module guard;
- one `.trx`, `.log` and `.err.log` per step;
- `node-*.log`;
- `summary.md`: results per step, the failed test names, and the exact commands of what failed or did not run.

The script exits 0 when the module guard and everything that ran passed, 1 otherwise, and 2 when another test process was running.

Equivalent manual T1 command (`gates.py` uses the same filter form):

```powershell
dotnet build PEMS.slnx -c Release -v minimal -m:2 -nodeReuse:false
dotnet test PEMS.Tests/PEMS.Tests.csproj -c Release --no-build --logger "trx;LogFileName=T1.trx" --filter "FullyQualifiedName~PEMS.Tests.Definitions.SlugTests.|FullyQualifiedName~PEMS.Tests.Definitions.ModelSchemaTests.|..."
dotnet test PEMS.UI.Tests/PEMS.UI.Tests.csproj -c Release --no-build --filter "FullyQualifiedName~PEMS.UI.Tests.DataGridTests.|FullyQualifiedName~PEMS.UI.Tests.SlugInputTests.|..."
node tools/js-tests/pems-slug.test.js
```

## 4. Tests to delete or rewrite: they cover removed code

This is a list only; nothing is deleted in this PR. Each line is a backlog item: unassigned, no sprint.

**Delete (no test, or a vacuous one):**

| Class | Why |
|---|---|
| `PEMS.Tests.Web.CmmsListPagesTests` | 0 tests; its `Pages` list is empty since the CMMS views were deleted. Also remove it from the "list pages" guard in `tools/test-gates/gates.py`, and the "35+ tests, 8 s" row from the guideline 05 table. |
| `PEMS.Tests.Web.DocumentControlListPagesTests` | 0 tests. |
| `PEMS.Tests.Web.ProcurementWarehouseListPagesTests` | 0 tests. |
| `PEMS.Tests.Web.ButtonRoutingRenderTests` | 0 tests. |
| `PEMS.Tests.Web.AdminBaseDataListPagesTests` | Its `Pages` array is empty, so its one fact checks nothing. |
| `PEMS.Tests.UnitTest1` | Empty placeholder fact. |

**Rewrite:**

| Class | Change |
|---|---|
| `PEMS.Tests.Web.BkChartPagesTests` | `ChartStrings_ExistInBothLanguages_AndEveryPageStringIsTranslated` skips `Views/Report/*` and `Kpi/Index`, which no longer exist (`PEMS.Web/Views` now holds only Account, AccountRecovery, BreakGlass, FormHost, PageHost, RecoveryCodes and Shared). Its second half finds nothing. Point it at the chart strings named by the report page definitions, or drop that half. |
| `PEMS.Tests.Cartable.CartableWebTests` | Remove the unused render helpers `Render` and `RenderDetails` (`~/Views/Letter/Index`, `Details`, deleted 2026-11-27, SCRUM-828/830). No fact calls them. |
| `PEMS.Tests.Cartable.ReferralWebTests` | Remove `RenderDetails` (`Letter/Details`). |
| `PEMS.Tests.Web.LetterPhase2ViewTests` | Remove `RenderDashboard` (`Letter/Dashboard`). |
| `PEMS.Tests.Web.LetterPhase3ViewTests` | Remove `RenderDashboard` (`Letter/Dashboard`). |
| `PEMS.Tests.Web.VdrIndexLayoutTests` | Remove `RenderAsync` (`VDR/Index`). These helpers make the host tier look bigger than it is. |

**Review: stand-ins of deleted controllers.** These test-owned copies live in `PEMS.Tests/TestSupport/`, in namespace `PEMS.Web.Controllers`. A test that goes through one tests the copy, not product code. Rewrite each against the record engine and actions (`RecordActions`, `ModelRecordsTests`-style worlds), or delete the facts that only prove the copy:

| Stand-in | Size | Used by |
|---|---|---|
| `LetterController` | 165 lines | Cartable and Referral web tests, `HelpContentSeeder`, `LetterPhase2/3`, `VdrIndexLayout` |
| `WorkOrderController` | 137 lines | the 8 WorkOrder governance tests, `NavigationVisibility`, `Phase8`, `CmmsEndpointSecurity`, `SearchProviderSecurity` |
| `TaskController` | 36 lines | 3 users |
| `TaskManagerController` | 62 lines | 1 user |
| `UsersFacade` | - | 3 users |
| `TestHostController` | - | - |

About 40 test files still name deleted controllers, in doc comments only; tidy them when a file is next touched.

**Stale tooling:**

- `tools/test-gates/classify.py` and `test-classes.md` date from 2026-11-19 and list 4,195 tests. Their rules miss `CreateSqlServerOrThrow`, so they under-count SQL, and `--check` would fail. Regenerate them, or retire them in favour of this runner's SQL detection.
- Keep `PEMS.Tests/TestSupport/SqlFaultInjection.cs`. It looked unreferenced, but its interceptors are used by `WorkRequestNumberingSqlTests`, `ContractCreationAtomicitySqlTests` and `ManualContractCreationSqlTests`.

**Not affected:**

- No production file was deleted since the green build.
- `MigratorCenter.DefinitionsOf` and `PackageJson` were removed, and no test used them.
- The tests that build `PackageBuilder` pass `null!` for the parameter whose type changed, so they still compile.
- Every `OperationCatalog.Get(model, action)` pair the tests name exists, except the synthetic `Test.*` pairs in `OperationTests`.

## 5. Parity test for the redesign rollout

> **The reference is the C# surface test (SCRUM-1283).** `PEMS.Tests.Surface.SurfaceParityTests` reads every shipped module through the real engine (pipeline, model store, renderer,
> executors, route table, appliers, sidebar builder) and compares it with `PEMS.Tests/Surface/Goldens/<module>.json` plus the accepted changes in
> `PEMS.Tests/Surface/Accepted/<module>.json`; it runs in T2. How to read a failure, accept a change and re-record: `docs/testing/SURFACE_PARITY.md`. The proposal below and the
> Python snapshot (`redesign_snapshot.py`) came first; the snapshot stays a quick look at a checkout, but where the two disagree the C# test is right.

**Goal.** When a module moves from the old kinds (record type, page, form, action, data source, permission set, workflow, route) to the four kinds (module, model, screen, workflow), the screens a user gets must not change. The only allowed differences are the ones a decision accepts: minor detail changes are fine, and nothing may be lost.

**Source.** `tools/definition-audit/redesign_snapshot.py` (SCRUM-1270) already writes the resolved shape of a module. The first file is `docs/audit-snapshots/SCRUM-1250/survey-before.json`, with these sections:

- `screens`, `data` (tables and fields)
- `permissions` (set, names, roles, grants) and `access` (per role)
- `workflows`, `addresses`, `menu`, `referenceData`, `redirects`
- `files`, `moduleDefinition`

The same tool writes the `-after` file once the survey pilot has converted.

**Proposed test.** `PEMS.Tests.Definitions.RedesignParityTests` is a free, source-scan test that belongs in T2. It runs for each module that has a `<module>-before.json` golden in `docs/audit-snapshots/SCRUM-1250/`:

1. Resolve the module from the current checkout the way the engine derives it: `ModelDefaults` for the derived list, detail and form screens, the actions, the addresses and the permissions; a written screen wins.
2. Run it through the same normaliser as the snapshot tool: sorted keys, `_file` and `tool` dropped, texts kept as `{en, fa}`.
3. Compare it section by section with the golden.
4. Report each difference as a path, the old value and the new value.

**Allowed differences.** These are listed in `docs/audit-snapshots/SCRUM-1250/<module>-parity-allow.json`. Each entry names a path, the decision that allows it, and why; for example, address `/survey/...` becomes `/m/survey/...` with a redirect kept. Any difference that is not on the list fails. An allow entry that matches nothing also fails, so the list cannot go stale.

**Lifecycle.**

- **Before a conversion:** the test runs against the `before` golden and must pass with no allow entries. This proves the normaliser and the derivation agree.
- **After a conversion:** the same test runs against the converted definitions. Every difference is either fixed or written down as allowed.
- **When the module is done:** record its `after` file as the new golden, so later waves are held to it.

A second test, a ratchet, keeps the `access` section equal per role (`Survey.Manager`, `Survey.Analyst`, `Survey.Respondent`), because a lost grant is the costliest silent regression.

**Cost and scope.** The test needs no SQL and no host; it costs about a second per module. It is not written in this PR: the survey pilot is converting at the same time, and the test needs the derivation entry point that the pilot settles. It is proposed as a follow-up that gets its own issue under SCRUM-1250.
