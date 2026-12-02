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
