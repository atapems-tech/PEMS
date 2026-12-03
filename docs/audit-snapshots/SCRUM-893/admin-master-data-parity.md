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
| AD-05 | Navigation and grants, part catalogue and warehouse, PDF and print outputs | split into AD-05a..AD-05f (audit 2026-12-03, static: baseline Areas/Admin views against the current definitions) | - | see rows below | R3 |
| AD-05a | Navigation menu (Admin/NavigationMenu): item tree, route, rule, badge, status, edit, move up and down, delete, create; the rule note | `navigation-menu` list has the same columns and actions (plus add child) | content-blocks alert with the baseline rule note; page tabs Items (the list) and Tree: `data-view` `view: "tree"` over `/d/navigation-menu-rows` (id `key`, parent `parentKey`, title, route, kind), item link `/f/navigation-menu-edit/{id}` | Restored (the indentation of the baseline table is the Tree tab) | R3 |
| AD-05b | Navigation visibility by role (Admin/NavigationVisibility): the intro text, By Role / By User switch, per-role force visible / hidden / clear | roles list with "Edit overrides" (checkbox matrix form `navigation-visibility-edit`) | intro text and By Role / Sidebar of a role / By User links; a "Sidebar of this role" row action to `/p/navigation-visibility-role?roleName=` | Restored (the matrix form is Equivalent to the force buttons) | R3 |
| AD-05c | Sidebar of a role | the role had to be typed exactly in a column filter | `page-filters` select of roles (`/d/navigation-visibility-roles`), grid `?f.roleName=eq:{{params.roleName|url}}` | Restored | R3 |
| AD-05d | Effective sidebar of a user (Admin/NavigationVisibility/EffectiveUser): user select, read-only preview, the "visualization only" note | the user id had to be typed in a column filter | `page-filters` select of users (`/d/users-grid`, label userName), grid `?f.userId=eq:{{params.userId|url}}`, the baseline intro and note | Restored (rows instead of the sidebar look: Equivalent) | R3 |
| AD-05e | Definition grants | no baseline screen | - | Kept (addition, L-02) | - |
| AD-05f | Part catalogue (Warehouse area) and letter print (`_LetterPrint`) | - | belong to SCRUM-947 (warehouse) and the correspondence Task | Out of scope of 893 | - |
| AD-06 | Effective access by role / by user (Admin/Authorization/EffectiveRole, EffectiveUser): intro, By Role / By User, a role or user select, "SystemAdmin bypasses" note, the user's roles and scope | the role or user id typed in a column filter | `page-filters` select of roles (`/d/navigation-visibility-roles`) or users (`/d/users-grid`), grid `?f.roleName=` / `?f.userId=` from the page, the baseline intro, note and links; "Roles and scope" related table over `/d/authorization-user-assignments-grid`. The allowed / total count line is not shown (the Allowed column filters it) | Restored | R3 |
| AD-07 | Database update (Admin/DatabaseUpdate): intro, state and summary, migrations applied / known, last applied, latest known, pending list, recent runs | runs list and preflight only | new data source `database-update-status` (operation DatabaseUpdate Status, one row); a `record-view` card with the state fields; link to `/p/database-update-pending`; the baseline intro | Restored | R3 |
| AD-08 | Roles list (users, authorization, system / custom), storage routing provider, workflow management columns, security events forwarded | the same values under other column keys (`users`, `permissions`, `isSystemRole`, `provider`, ...) | - | Equivalent (screen-drift candidates were key-name differences) | - |

## Slice 1 (code effect)

- Page `departments`: the employee count column links to the employees list filtered by department. JSON only.
- QA lines (open): current site after restart, `/p/departments`: click the count of Engineering, expect the employees page with 4 rows filtered to Engineering.

## Typed Baseline re-audit (2026-12-03, batch R3)

Source: `docs/audit-snapshots/SCRUM-900/screen-drift-audit.md` (25 views, 150 candidate texts, 79 candidate properties), each candidate checked against the baseline view in `wt-old` (`1cb3670a`). Warehouse, inventory and part catalogue moved to SCRUM-947. The audit sites could not be signed in to in this session, so the browser lines stay open.

| ID | Baseline item | Current before | Translation | Verdict |
|---|---|---|---|---|
| TB-01 | User details tabs: Overview, Organization, Roles, Access & Authorization, Audit | every part stacked on one page, no tabs | `tab` on every part; the user record split into an overview view and an organization view over the same `users-summary` binding; Roles has the role list, the note "Role assignment itself is changed from the Edit page." with the Edit link, and the assignments; headings above the access grids | Restored |
| TB-02 | User details access: editable effective permissions, the role's matrix rows, the in-page simulator | read-only grid and a link to the generic simulator | SCRUM-933 (PR 730, In Review): role matrix rows, "Edit permissions" per assignment, the in-page simulator; see `docs/audit-snapshots/SCRUM-933/parity-manifest.md` | Restored |
| TB-03 | Numbering: entry to the VDR document numbers tool | the `numbering-vdr` page existed but nothing linked it | link above the scheme list | Restored |
| TB-04 | Navigation menu: add link, edit, move up / down, hide, badges | the same actions and forms | none needed | Equivalent |
| TB-05 | Permission matrix: module search, configured filter, toggle a whole row or column | matrix page | SCRUM-932 (R1, PR 754): checkbox matrix `rowFilter`, `rowToggles`, `columnToggles` on `permission-matrix-edit`; configured-module count on the role list | Restored |
| TB-05b | Permission matrix: one collapsible section per role (Expand all / Collapse all, "n/m modules configured"), each tick saved at once | one edit form per role with Save | role sections: Equivalent (the role list shows the configured-module count, SCRUM-932, and opens one role's matrix); autosave: SCRUM-893 `autoSave.onChange` (R1, PR 833) on `permission-matrix-edit` through the submit action `save-now`, with the baseline texts "All changes saved" / "Could not save." | Restored |
| TB-06 | Create dialogs (employees, employee details: profile, skill, qualification, certification, rate) | forms on their own page | owner decision G-12 (SCRUM-939): `"openIn": "dialog"` on `employee-create`, `employee-edit`, `employee-skill-add`, `employee-qualification-add`, `employee-certification-add`, `employee-labor-rate`. User create stays a page, as at the baseline (Users/Create view) | Restored |
