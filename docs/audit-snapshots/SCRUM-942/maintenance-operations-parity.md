# SCRUM-942 maintenance operations: parity manifest (Typed Baseline)

Baseline `1cb3670a`. Candidates come from `docs/audit-snapshots/SCRUM-900/screen-drift-audit.md`. Each baseline view was compared statically: the view's table headers, actions, modals and tabs against the current definition's grids, links and tabs.

The app could not be run in this session (no build until the owner's go). The browser comparison is therefore a line of the QA checklist for every row.

## Environment ledger

| Side | SHA | Worktree/build | Database | Language |
|---|---|---|---|---|
| Reference | `1cb3670a` | `wt-old` (not run) | - | en, fa |
| Current | `main` at the slice merge | `wt-r5-hamid` (not run) | - | en, fa |

## Integrated parity result

| ID | Screen | Baseline item | Layer and mapping | Verdict | Slice |
|---|---|---|---|---|---|
| D-942-01 | p/maintenance-master-data | 13 tabs (Groups ... Priority Mapping) with icons and row-count badges; Groups open first | page engine region tabs: `tab.key/label/icon/default`; the limits grid of profiles has `countInTab: false` | Equivalent | 1 |
| D-942-02 | p/maintenance-master-data | 12 create forms opened as pop-up dialogs | G-12 per-form open setting (R1, PR #745): `"openIn": "dialog"` on the 12 forms (`mmd-create-*`, `mmd-add-evaluation-limit`) | Equivalent | 2 |
| D-942-03 | p/inspections | Raise Work Request on Alert rows | data-grid row action, `post /a/inspection-raise-work-request`, `showWhen: row.conditionStatus == 'Alert'` (same action as the equipment passport) | Equivalent | 1 |
| D-942-04 | p/inspections | Condition and due-status pills; headers Tag number, Next due, Due status | data-grid column `type: badge`; headers back to baseline | Equivalent (tone follows the grid's keyword tones; Alert/Normal/DueSoon have no tone yet, see D-942-05) | 1 |
| D-942-05 | p/inspections, p/permits | Pill colour per status value (Alert danger, Normal success, Due soon warning, Approved/Issued current) | data-grid badge `tones` (R1, PR #758): condition Alert danger, Normal success; due Overdue danger, DueSoon warning, OK success; permit statuses as in the baseline StatusTone | Equivalent | 2 |
| D-942-06 | p/permits | Waiting for my approval: Current stage and Waiting since columns | `PermitRow.CurrentStage/WaitingSince` (filled only in that mode from the workflow queue); grid columns | Equivalent (the relative "waiting 2d 3h" text is shown as a date and time) | 1 |
| D-942-07 | p/permits | Permit no. header; status pill | header text; `type: badge` | Equivalent | 1 |
| D-942-08 | p/job-plans, p/crews, p/spare-parts, p/meetings, p/import-center | Create/edit dialogs (createJobPlanModal, createCrewModal, createPartModal, editPartModal, icModal) | `"openIn": "dialog"` on job-plan-create, job-plan-edit, crew-create, spare-parts-create, spare-parts-edit, meeting-create, moc-reject, technical-query-reopen and the three direct imports (instrument-import, departments-import, employee-import) | Equivalent | 2 |
| D-942-09 | p/job-plans, p/mocs, p/technical-queries, p/shift-handovers, p/work-requests, p/meetings, p/findings, p/maintenance-plans | List columns and row actions | current grids have every baseline column (several more: equipment class, LOTO, KPIs, overdue) | Approved improvement (light, keeps every baseline column) | - |
| D-942-10 | p/reading-import-review, p/history-import-review | Approve toggle column, Commit approved rows, Discard | `Included` column with `toggle` row action; commit and discard links | Equivalent | - |
| D-942-11 | p/work-request-details, p/permit-details, p/moc-details, p/technical-query-details | Detail fields flagged as missing properties | the head record views carry the same values under renamed keys; permit step-up signing stays in the action definitions | Equivalent (browser check) | - |
| D-942-12 | the pager texts (First, Last, Rows per page, Showing ...) | baseline pager | the data grid's own pager | Equivalent | - |

Progress: rows 12 | restored or equivalent: 11 | waiting: 0 | improvement: 1.
