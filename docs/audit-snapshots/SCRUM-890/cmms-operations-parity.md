# SCRUM-890 CMMS operations dashboard: parity manifest (slice 5)

Audit of 2026-12-02. The comparison sites were down, so the reference was read from its source at `1cb3670a` (`CmmsOperations/Dashboard.cshtml`) and compared with the page definition `cmms-operations.json`. Fixture `rb-fixture-1`; live comparison is an open QA line.

| ID | Baseline item | Current evidence | Translation | Verdict |
|---|---|---|---|---|
| CD-01 | KPI tiles: work requests total and pending, work orders total and overdue | four `kpi-tile` regions | `kpi-tile` | Equivalent |
| CD-02 | Work request and work order counts by status | two `data-grid` regions | `data-grid` | Equivalent |
| CD-03 | PM compliance and maintenance type breakdown | `pm`, `type-summary` record-views, `types` grid | `record-view`, `data-grid` | Equivalent |
| CD-04 | Header buttons: Maintenance Backlog, Work Requests, Work Orders, Maintenance Intelligence | none on the page | `content-blocks` region `links` with four links to `/p/maintenance-backlog`, `/p/work-requests`, `/p/work-orders`, `/p/reliability-intelligence` (same pattern as `work-orders`) | Restored in code (slice 5, build checked, browser check open) |

QA line (open): current site after restart, `/p/cmms-operations`: four links at the top open the four pages.
