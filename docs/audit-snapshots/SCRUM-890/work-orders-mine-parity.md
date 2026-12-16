# SCRUM-890 work orders assigned to me: parity manifest (slice 6)

Audit of 2026-12-02, reference source `1cb3670a` (`WorkOrder/Index.cshtml`, the list with the "Assigned to me" mode) against the page `work-orders-mine`. Comparison sites were down; live comparison is an open QA line. Fixture `rb-fixture-1`.

| ID | Baseline item | Current evidence | Translation | Verdict |
|---|---|---|---|---|
| WM-01 | The list in "Assigned to me" mode keeps the filter panel (Equipment, Status, Reset, Apply) | page `work-orders-mine` had no filter controls; its data source already takes `status` and `equipmentId` | `page-filters` region `filters` copied from `work-orders` (resetUrl `/p/work-orders-mine`) | Restored in code (slice 6, build checked, browser check open) |
| WM-02 | KPI strip, columns, rows per page, new work order | counts grid, list with the same columns | `data-grid`, `def:entity-list` | Equivalent |

QA line (open): current site after restart, `/p/work-orders-mine`: Status "In progress" then Show narrows the list; Reset clears; Equipment choices list the equipment.
