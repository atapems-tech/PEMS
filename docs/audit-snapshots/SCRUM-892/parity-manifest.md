# SCRUM-892 strategy, RCM/FMEA, failure modes and organization: parity manifest

Re-audit of 2026-12-02 against `1cb3670a` under the owner rules of 2026-12-01 (restore what the baseline had; take what is really better, otherwise stay close to the baseline). The foundation gaps named by the task (SCRUM-820 to 825) are merged and In Review.

## Environment ledger

| Side | SHA | Build | Address | Database | Fixture | User | Language | Viewport |
|---|---|---|---|---|---|---|---|---|
| Reference | `1cb3670a` | `wt-old` Release | `http://127.0.0.1:5102` (MVC views) | `PEMS_AUDIT_OLD` | `rb-fixture-3` | audit `admin` | en | desktop |
| Current | `main` + the slice branch | `PEMS-wt-rebase` Debug | `http://127.0.0.1:5103` | `PEMS_AUDIT_REBASE` | `rb-fixture-3` | audit `admin` | en | desktop |

Method: each baseline view is summarised (texts, actions, fields) and compared with its page or form definition; differing rows are checked on the audit site.

## Rows

| ID | Baseline item | Current before | Translation | Verdict |
|---|---|---|---|---|
| MS-01 | Strategy list: intro (template per class and failure mode, SAE JA1011), filters, New strategy, coverage / catalogue / bulk links, Details, Edit | the list, filters and links; New, Edit and Bulk pointed at the old `/MaintenanceStrategy/...`; no intro | links to `/f/strategy-create`, `/f/strategy-edit/{id}`, `/p/strategy-bulk-assign`; intro text | Restored |
| MS-02 | Strategy details: versions, assigned tags with override request / decision, plans, history, submit / review / activate / retire / new version | the same parts; every action redirected to the old `/MaintenanceStrategy/Details` | redirects to `/p/strategy-details?id=` (submit, review, approve, reject, activate, retire, unassign, overrides) | Restored |
| MS-03 | Strategy edit: one part with a hint, a separate condition-based section | the same fields in one list | form `sections` (strategy with the hint, CBM) | Restored |
| MS-04 | Tag maintenance: assigned strategies (open), plans, open work orders (open) | the same; links to the old `/MaintenanceStrategy` and `/WorkOrder/Details`; the strategy column showed "Maintenance Strategy Id" | current pages; header Strategy | Restored |
| MS-05 | Coverage: intro, figures, by criticality, by class, critical without a strategy, CSV | the same; two headers read "Key"; back link to the old address | intro; headers Criticality / Equipment class; back to `/p/strategy-list` | Restored |
| MS-06 | Bulk assign: filters, select tags, preview conflicts, assign | page filters, selectable candidates, bulk action, intro | none needed | Equivalent |
| RF-01 | RCM / FMEA coverage: intro, readiness counts, class list, details | figures and the class list, no intro | intro text | Restored (intro) |
| RF-02 | Class detail: functional requirements and failures, FMEA drafts / items / submit / approve / reject, RCM drafts / decisions / apply | the same forms and actions; every action redirected to the old `/RcmFmea/ClassDetail` | redirects to `/p/rcm-fmea-class?id=` (15 actions) | Restored |
| FM-01 | Failure mode catalogue: intro, search, class filter, New, Edit, Deactivate | the same, no intro; create / edit / toggle redirected to the old `/FailureModeCatalog/Index` | intro; redirects to `/p/failure-mode-catalog` | Restored |
| FM-02 | Failure mode edit: code, names, class, causes, active | the same fields | none needed | Equivalent |
| TM-01 | Teams: list, new team, organization chart | the same | none needed | Equivalent |
| TM-02 | Team details: sub-team, positions (create, update, assign, move employee, move position, vacate, deactivate), members, deactivate node | the same forms and actions | none needed | Equivalent |
| TM-03 | Organization chart: tree, toolbar (expand, collapse, zoom, fit), filters, staffing summary, legend | registered `org-chart` component | none needed | Equivalent |
| NT-01 | Notifications: list, mark all read, dismiss, dismiss all | the same, plus a read filter and mark one read | none needed | Equivalent |
| HP-01 | Help: search, categories, articles, related, ask AI | the same pages | none needed | Equivalent |

## Typed Baseline re-audit (2026-12-03, batch R3)

Source: `docs/audit-snapshots/SCRUM-900/screen-drift-audit.md` (31 views, 170 candidate texts, 68 candidate properties), each candidate checked against the baseline view in `wt-old` (`1cb3670a`). The audit sites could not be signed in to in this session, so the browser lines stay open in the QA checklist. Pager and empty texts are the shared grid's (SCRUM-937, R1).

| ID | Baseline item | Current before | Translation | Verdict |
|---|---|---|---|---|
| TB-01 | RCM / FMEA class: tabs Functional requirements, FMEA, RCM, each with its own "New" actions | all tables in one column, all links in one block | `tab` on every part; the links split into one block per tab; new grid source `rcm-fmea-functional-requirements` lists the requirements of the class | Restored |
| TB-02 | Organization diagnostics: one page with master data readiness counts, structure issues, requests waiting, employee / position consistency, legacy position link | five separate list pages; the diagnostics address showed the issues only | `organization-issues` composes them again: readiness as `kpi-tile`s over `organization-readiness-rows`, the issues list, three `def:related-table`s, the intro text and the links; the separate pages stay for their links | Restored |
| TB-03 | Organization structure: links to Organization Chart, Diagnostics, Import, Discipline Master Data; the Team Supervisor note | list only | content-blocks links and text above the list | Restored |
| TB-04 | Organization structure: Positions / Tree tabs (tree with expand and collapse) | positions grid only | page tabs Positions (the list) and Tree: registered `data-view` with `view: "tree"` over `/d/organization-positions-rows` (id `positionId`, parent `parentPositionId`, title, holder, lifecycle badge), item link `/f/organization-position-edit/{id}` | Restored |
| TB-05 | Organization chart (Admin): position chart with expand, collapse, zoom, fit, vacant and secondary marks, issue marks | a flat grid of chart rows | SCRUM-1016 (R1, PR 842) `org-chart` input `rows` over `/d/organization-chart-rows` (id, parentId, positionTitle, holder `employeeName`: empty shows Vacant, lifecycle badge), `backUrl` the positions list as the baseline manage link; page tabs Chart and Rows (the former grid). Issue marks are on the diagnostics page (`/p/organization-issues`) | Restored |
| TB-06 | Help create / edit: English and Persian tabs | one form with both languages | SCRUM-1015 (R1, PR 841) `"presentation": "tab"`: `help-article-create/-edit` get sections General, English (tab), فارسی (tab), Related articles; `help-standard-create/-edit` get Standard reference, Help article, English (tab), فارسی (tab), Related articles, as the baseline Help/StandardCreate. Help visual forms had no tabs at the baseline and stay as they are | Restored |
| TB-07 | Strategy and organization import: preview with rows read, accepted, rejected, the row messages, then Commit valid rows | validate and write in one step with a message | SCRUM-948: generic import preview. `ImportPreview.Validate` (kind `strategies`, `assignments` or `organization`, each with the old controller's permission) keeps the file and result under a user-bound token for 30 minutes and opens `/p/import-preview?token=`: KPI tiles (stage, rows read, accepted, rejected, organization counts), a row grid (#, reference, status, messages), Commit valid rows (`/f/import-preview-commit`, shown only when a commit is allowed) and the error report (`/f/import-preview-errors`); the commit keeps the saved result under a new token | Restored |
| TB-08 | Strategy details: assign tag, bulk assign, submit, review, override request and decision, unassign | the same as row actions and forms | the override request was a dialog at the baseline: `strategy-override-request` sets `"openIn": "dialog"` (G-12, SCRUM-939) | Equivalent |
| TB-09 | Dialogs of teams, departments and RCM/FMEA (new team, sub-team, position create / assign / update / move / move employee; department create / edit; functional requirement, functional failure, apply RCM decision) | forms on their own page | `"openIn": "dialog"` (G-12, SCRUM-939) on `team-create`, `team-sub-create`, `team-position-create`, `team-position-assign`, `team-position-update`, `team-position-move`, `team-position-move-employee`, `departments-create`, `departments-edit`, `rcm-functional-requirement-create`, `rcm-functional-failure-create`, `rcm-decision-apply` | Restored |
