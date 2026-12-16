# SCRUM-890 work order details: parity manifest (slice 2)

Audit of 2026-12-02 (owner decisions 2026-12-01: parity rows are pre-approved; translate through existing engines; do not go very deep).

## Environment ledger

| Side | SHA | Address | Database | Fixture | User | Language | Viewport |
|---|---|---|---|---|---|---|---|
| Reference | `1cb3670a` | `http://localhost:5102/WorkOrder/Details/9001` | `PEMS_AUDIT_OLD` | `rb-fixture-1` | audit `admin` | en | desktop |
| Current | main with this slice | `http://127.0.0.1:5103/p/work-order-details?id=9001` | `PEMS_AUDIT_REBASE` | `rb-fixture-1` | audit `admin` | en | desktop |

Evidence: reference page text and form inventory over HTTP (work order 9001, status Open); current page read from the page definition.

## Rows

| ID | Baseline item | Current evidence | Translation | Verdict | Slice |
|---|---|---|---|---|---|
| WD-01 | Equipment identity strip: tag (link), name, class (ISO 14224), area / unit, criticality | head shows tag and name only | `record-view` fields `equipmentClass`, `areaUnit`, `criticality` fed by `IStrategyAssignmentService.GetEquipmentIdentityAsync` (the identity read the strategy, plan and tag pages use) | Restored in code (slice 2, build checked, browser check open) | slice 2 |
| WD-02 | Status flow Open, Assigned, In progress, Completed, Closed | `stepper` region | `stepper` | Equivalent | - |
| WD-03 | Advance (team + reason), Reject, Cancel | `workflow-actions` table with forms `work-order-wf*`, `work-order-advance*`, `work-order-reject`, `work-order-cancel` | actions + forms | Equivalent | - |
| WD-04 | Equipment link, status, schedule (planned, started, completed), description | head fields | `record-view` | Equivalent | - |
| WD-05 | Multi-discipline review: request, per-discipline responses | `review` and `findings` tables, forms `work-order-request-review`, `work-order-respond-discipline-review` | related-table + forms | Equivalent | - |
| WD-06 | Actual labor and spare parts (not available before execution) | `labor` and `spares` tables, forms, return action | related-table + forms | Equivalent | - |
| WD-07 | Required skills and materials: add, remove, supply code | `skills` and `materials` tables, forms | related-table + forms | Equivalent | - |
| WD-08 | Extra in current: status history, workflow history, tasks, crews, intake, costs | present | - | Approved improvement candidate (adds, removes nothing) | - |

## Slice 2 (code effect)

- Operation row `WorkOrderHeadRow` gets three optional fields (`EquipmentClass`, `AreaUnit`, `Criticality`, default null: backward compatible); `WorkOrderDetailsOperations.HeadAsync` fills them; the page `work-order-details` shows them.
- `PEMS.Tests` builds; the filtered tests are listed in the Jira comment. QA lines: open `/p/work-order-details?id=9001`, expect class "Pump", area/unit "-", criticality "Not rated"; Persian labels.
