# SCRUM-890 work order list: parity manifest (slice 1)

Audit of 2026-12-02 (owner decisions 2026-12-01: parity rows are pre-approved; translate through existing engines; do not go very deep).

## Environment ledger

| Side | SHA | Address | Database | Fixture | User | Language | Viewport |
|---|---|---|---|---|---|---|---|
| Reference | `1cb3670a` | `http://localhost:5102/WorkOrder` | `PEMS_AUDIT_OLD` | `rb-fixture-1` | audit `admin` | en | desktop |
| Current | main with this slice | `http://127.0.0.1:5103/p/work-orders` | `PEMS_AUDIT_REBASE` | `rb-fixture-1` | audit `admin` | en | desktop |

Evidence: reference page text and form inventory read over HTTP; current page read from the page definition (`work-orders.json`), the grids render client side.

## Rows

| ID | Baseline item | Current evidence | Translation | Verdict | Slice |
|---|---|---|---|---|---|
| WO-01 | Filter panel: Equipment (search), Status (All/Open/Assigned/In progress/Completed/Closed), Reset, Apply | no filter controls; only the address (`?status=`, `?equipmentId=`) filtered the list | `page-filters` region `filters`: select `status`, select `equipmentId` (choices from `/d/equipment-options` through `bindings.filterOptions`); submit and reset come from the component | Restored in code (slice 1, not yet built) | slice 1 |
| WO-02 | "Assigned to me" checkbox | page `work-orders-mine` and a link block "Work orders assigned to me" | existing page and link | Equivalent (dedicated page, same rows) | - |
| WO-03 | KPI strip: Open, In progress, Completed, Critical open (links to the status filter) | `data-grid` `work-order-counts`, linked cells | `data-grid` | Equivalent | - |
| WO-04 | Table columns: WO No, Equipment, Type, Priority, Assigned to, Status, Created | same plus Team and Employee | `def:entity-list` | Equivalent (current has two more columns) | - |
| WO-05 | New work order button | `newUrl` `/f/work-order-create` | `def:entity-list` | Equivalent | - |
| WO-06 | Summary counts and Reset columns buttons | list views (`viewsKey`) | `def:entity-list` | Not comparable yet (needs a browser check of the toolbar) | open |
| WO-07 | Rows per page 20/50/100 | grid pager | `data-grid` | Equivalent | - |

## Slice 1 (code effect)

- Page `work-orders`: filter bar region before the counts. JSON only, no component or engine change.
- **Not built, not tested yet** (owner rule 2026-11-20). QA lines: restart the current site; open `/p/work-orders`, choose Status "In progress" and Show, expect one row (RB-WO-002); choose equipment RB-P-101A, expect RB-WO-001; Reset returns all three; check Persian labels.

## Update 2026-12-02 (slice 8)

- WO-06 Reset columns: the shared `data-grid` keeps each user's layout and has no reset; the baseline had Reset columns on every list. **Loss, waits for the foundation SCRUM-929.** Summary counts: the current page always shows the counts grid, so the baseline toggle has nothing to hide: **Equivalent**.
- KC-06 calendar Day and Week views (`kpi-calendar-parity.md`) waits for the foundation **SCRUM-927**.
