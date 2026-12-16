# SCRUM-890 task manager: parity manifest (slice 3)

Audit of 2026-12-02. The comparison sites were down, so the reference was read from its source at `1cb3670a` (views `TaskManager/Index.cshtml` and `AllWork.cshtml`) and compared with the current page definitions. Fixture `rb-fixture-1`; no live comparison yet.

| ID | Baseline item | Current evidence | Translation | Verdict | Slice |
|---|---|---|---|---|---|
| TM-01 | Space list with role, open items, backlog and board links; My tasks, Assigned by me, All work, Administration | `task-manager` page: links block, head notice with Administration, spaces list with Backlog and Board actions | `content-blocks`, `data-grid`, `def:entity-list` | Equivalent | - |
| TM-02 | All work filters: search, space, assignee, status, priority, include archived | `page-filters` with the same six fields | `page-filters` + `filterOptions` | Equivalent | - |
| TM-03 | All work filter: Type | missing | `typeId` argument on `TaskManagerPage.AllWork` (optional), new option read `AllWorkTypeOptions` (types of every accessible space, labelled with the space key), data source `tm-all-type-options`, filter field `typeId` | Restored (slice 3, built, unit assertion, browser check open) | slice 3 |
| TM-04 | Sort by field and Descending | column sort of the grid | `data-grid` | Equivalent | - |
| TM-05 | Bulk bar on the all-work list | not audited | - | Not comparable yet | open |
| TM-06 | Board, Backlog, Admin, Admin space, task details | not audited in this slice | - | Not comparable yet | open |

QA lines (open): current site after restart, `/p/task-all-work`: the Type filter lists the types with the space key; choosing one narrows the list; Reset clears it.
