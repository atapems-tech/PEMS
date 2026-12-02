# SCRUM-893 settings hub and master data: parity manifest (slice 1)

Audit of 2026-12-02 (owner decisions 2026-12-01: parity rows are pre-approved; do not go very deep).

## Environment ledger

| Side | SHA | Address | Database | Fixture | User | Language | Viewport |
|---|---|---|---|---|---|---|---|
| Reference | `1cb3670a` | `http://localhost:5102` | `PEMS_AUDIT_OLD` | `rb-fixture-1` | audit `admin` | en | desktop |
| Current | main with this slice | `http://127.0.0.1:5103/p/...` | `PEMS_AUDIT_REBASE` | `rb-fixture-1` | audit `admin` | en | desktop |

Evidence: reference pages read over HTTP; current pages read from their page definitions.

## Rows

| ID | Baseline item | Current evidence | Translation | Verdict | Slice |
|---|---|---|---|---|---|
| AD-01 | Settings hub: My Preferences (widgets, language, theme) and System Administration tiles (Users, Employees, Departments, Disciplines, Permission Matrix, Roles, Routing Rules, Audit Log, Storage Providers, Storage Routing) | `settings.json` has the same sections, texts and links | content blocks | Equivalent | - |
| AD-02 | Departments list: code, name, description, employee count linking to the filtered employees list, status, edit and deactivate, export, reset columns | same columns; the count was plain text | `data-grid` column input `href` `/p/employees?departmentId={id}` (employees page already filters by `departmentId`) | Restored in code (slice 1, build checked, browser check open) | slice 1 |
| AD-03 | Disciplines overview with documents, pending, equipment, VDR, open tasks, overdue and Open workspace | page `discipline-workspaces` has the same columns and action; `disciplines` is the master-data list (more fields) | `entity-list` | Equivalent | - |
| AD-04 | Employees list (search, department and discipline filters), Users list (account, contact, roles, status, last login, export, new), Roles list (domain, category, users, authorization, type) | all columns present, current adds fields | `entity-list`, `page-filters`, grids | Equivalent (current has more columns) | - |
| AD-05 | Navigation and grants, part catalogue and warehouse, PDF and print outputs | not audited yet | - | Not comparable yet | open |

## Slice 1 (code effect)

- Page `departments`: the employee count column links to the employees list filtered by department. JSON only.
- QA lines (open): current site after restart, `/p/departments`: click the count of Engineering, expect the employees page with 4 rows filtered to Engineering.
