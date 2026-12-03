# SCRUM-943 assets, criticality and reliability: parity manifest (Typed Baseline)

Baseline `1cb3670a`. Candidates come from `docs/audit-snapshots/SCRUM-900/screen-drift-audit.md`. Each baseline view was compared statically with the current definition: table headers, actions, modals, tabs, charts and view scripts.

The app could not be run in this session (no build until the owner's go). The browser comparison is therefore a line of the QA checklist for every row.

## Integrated parity result

| ID | Screen | Baseline item | Layer and mapping | Verdict | Slice |
|---|---|---|---|---|---|
| D-943-01 | p/reliability | 5 tabs: Fleet, By Equipment Class, Failure Pareto (modes and causes side by side), Bad Actors, Trend | page engine region tabs; Fleet opens first; no count badges (counters are opt-in since R1 PR #740), as in the baseline | Equivalent | 1 |
| D-943-02 | p/reliability-intelligence | 6 tabs: PM Compliance, Maintenance Type (with the emergency work grid), Repeat Failures, Effectiveness, Criticality Matrix, Criticality × Maintenance/RCM | page engine region tabs | Equivalent | 1 |
| D-943-03 | p/reliability-intelligence | Executive KPI row: PM compliance %, corrective work %, emergency work %, repeat failure groups | `kpi-tile` with a record binding (`first: true`, `map`) on the existing sources rel-pm-compliance, rel-effectiveness and rel-emergency-work | Equivalent (slice 2: kpi-tile `format: percent` and `emptyText` N/A, R1 PR #758) | 1, 2 |
| D-943-04 | p/criticality-assessment-details | 3 tabs: Dimension Scores, Evidence, History | the score fields move from the head record to a second record view in the Dimension Scores tab; the evidence and history related tables become tabs with their counts | Equivalent | 1 |
| D-943-05 | p/reliability-trend | Line chart of the readings | `def:entity-chart`, kind line, over rel-trend-points with the page filters | Equivalent | 1 |
| D-943-06 | p/reliability-condition-monitoring | Raise Finding on a point whose last reading is Warning, Alarm or Critical (raiseFindingModal and its script) | the existing `finding-create-from-reading` action gets its form `f/finding-create-from-reading`; a grid row action with `showWhen` opens it with the reading id | Equivalent (the form has `openIn: dialog` since slice 2) | 1, 2 |
| D-943-07 | p/assets, p/asset-details, p/functional-locations, p/equipment-criticalities, p/criticality-assessment-details | Create/edit/assess dialogs (createAssetModal, editAssetModal, createFlModal, editFlModal, assessModal, scoresModal, evidenceModal) | `"openIn": "dialog"` on asset-create, asset-edit, functional-location-create, functional-location-edit, equipment-criticality-assess, criticality-assessment-set-scores and criticality-assessment-add-evidence | Equivalent | 2 |
| D-943-08 | p/assets, p/functional-locations, p/criticality-assessments, p/equipment-criticalities, p/efla, p/efla-review, p/classification-review-queue, p/relationship-gap-report, p/asset-details | List columns, related tables and row actions | every baseline column is present; several lists have more (functional location, parent, MR, work orders, review status) | Approved improvement (light, keeps every baseline column) | - |
| D-943-09 | the pager texts | baseline pager | the data grid's own pager | Equivalent | - |

Progress: rows 9 | restored or equivalent: 8 | waiting: 0 | improvement: 1.
