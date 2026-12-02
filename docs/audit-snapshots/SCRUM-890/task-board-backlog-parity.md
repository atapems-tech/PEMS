# SCRUM-890 task board, backlog, bulk actions and task details: parity manifest (slice 4, audit only)

Audit of 2026-12-02. The comparison sites were down, so the reference was read from its source at `1cb3670a` (views `TaskManager/Board`, `Backlog`, `_BulkBar`, `_ItemTable`, `_SpaceHeader`, `Task/Details`) and compared with the current page definitions, actions and forms. Fixture `rb-fixture-1`. No live comparison yet: every verdict below rests on the definitions, so the browser comparison stays an open QA line.

| ID | Baseline item | Current evidence | Translation | Verdict |
|---|---|---|---|---|
| TB-01 | Board: columns by status, empty column text, move card to a status (transition rules, row version), no-sprint hint | `task-board` page: head, tools (Backlog, filter, Create, Spaces), `data-view` board; actions `tm-move`, `tm-transition` | `data-view` + actions | Equivalent |
| TB-02 | Backlog: sprints (create, edit, start, complete with "move unfinished to"), item list by bucket, rank up/down and reorder | `task-backlog` page: sprints related-table with start, complete, edit; tools with New sprint; items with open, up, down, sprint; actions `tm-create-sprint`, `tm-start-sprint`, `tm-complete-sprint`, `tm-rank-*`, `tm-reorder` | related-table + data-grid + forms | Equivalent |
| TB-03 | Bulk bar: change status, assign, move to sprint, archive, selected count | `bulkActions` status, assign, sprint, archive on the backlog and the all-work grids, forms `tm-bulk-*` and `tm-all-bulk-*` | `data-grid` `selectable` + `bulkActions` | Equivalent |
| TB-04 | Space header: All work, Backlog, Board, Create, role badge | `tools` grids of both pages | `data-grid` | Equivalent |
| TB-05 | Task details: reporter, assigned by, sprint, points, dates, related letter and meeting, watchers, completion note | `task-details` record-view fields | `record-view` | Equivalent |
| TB-06 | Task details actions: edit, change status, assign, comment, link, subtask, watch, archive and restore | `tools` actions edit, status, assign, comment, link, subtask, watch, archive, related | actions + forms | Equivalent |
| TB-07 | Subtasks, links (remove), comments (delete), history | related-tables `task-subtasks`, `task-links`, `task-comments`, `task-history` | related-table | Equivalent |
| TB-08 | Task admin and space admin (spaces, members, statuses, transitions, types) | data sources `task-admin-*`, pages `task-admin`, `task-admin-space` | entity-list + forms | Not compared field by field yet |

No code change in this slice. Open QA lines (browser, current site on the merged build): `/p/task-board?key=MNT` drag or move a card; `/p/task-backlog?key=MNT` start and complete a sprint; select two rows and run a bulk action; open `/p/task-details?id=...` and use watch and comment.

## Update 2026-12-02 (slice 8)

- TB-08: task administration (`task-admin`: spaces list with department, members, open items, active, Open, Create space `/f/tm-create-space`) and space administration (`task-admin-space`: edit space, members with role change and add, types with active toggle and add, statuses with edit and add, transitions matrix) compared with `TaskManager/Admin.cshtml` and `AdminSpace.cshtml`: **Equivalent**.
