# Typed Baseline: rebaselining batch plan

Owner decision 2026-12-02 (**Typed Baseline**, guideline 02 section 1). Baseline `1cb3670a8d9f48ef40f68bbd988eaf87aa20f510`.

The plan uses two inputs:

* The component audit, `typed-baseline-component-audit.md`. It covers every shared UI change since the baseline.
* The static screen audit, `screen-drift-audit.md` and `.json`, made by `tools/rebaseline/screen-audit.py`. It found 322 baseline views, and 298 of them map to a current definition.

The screen audit compares the following, per view:

* the baseline Localizer texts (labels, columns, actions, messages)
* the model properties
* tabs, dialogs, charts and view scripts

Its counts are **candidates**. Each Task confirms them in the browser before it implements anything.

## Rules for every batch

* **One Task at a time.** Each Task is re-audited against current `main` when it starts.
* **Foundations first.** A change to a shared component or engine is its own foundation slice, with a side-effect check on the other consumers.
* **Screens are definition-only** where possible: JSON definitions that set `type`, `size` and other controlling inputs.
* **Merge each slice at once.** The Task's `## Rebaselining progress` line is updated with every slice.
* **When a Task stays In Progress.** It stays there until its parity manifest has no unapproved loss.
* **Tests.** Light tests run per slice. The heavy test families run once at the end of the batch, and only with the owner's go.

## Batches

| Batch | Issues | Content |
|---|---|---|
| R1 Foundations | SCRUM-937, SCRUM-938, SCRUM-939, SCRUM-927, SCRUM-929, SCRUM-932; Bugs SCRUM-894, SCRUM-931 | See below. |
| R2 Documents and letters | SCRUM-889, then SCRUM-845, then SCRUM-890 | Engineering documents, VDR and transmittals; letters; work orders, CMMS and tasks. The screens that already have parity manifests are reopened against the full audit. |
| R3 Engineering data and administration | SCRUM-891, SCRUM-892, SCRUM-893, SCRUM-933 | DCC, MDB and equipment; strategy, RCM and organization; administration, settings and permissions (warehouse moved to SCRUM-947); user access tabs. |
| R4 Supply chain | SCRUM-940, SCRUM-941, SCRUM-947 | Procurement; production and QC (with Bug SCRUM-897); warehouse and part catalogue. |
| R5 Maintenance and reliability | SCRUM-942, SCRUM-943 | Maintenance operations (master data lost 13 tabs); assets, criticality and reliability (lost tabs 5, 6 and 3). |
| R6 Insight and platform | SCRUM-944, SCRUM-945, SCRUM-946 | Reports, KPIs and dashboards (7 charts, Home); AI and document intelligence; security and platform administration. |

R1 in detail:

* SCRUM-937: the data grid goes back to its baseline look. The SCRUM-846 looks become types, and the id exceptions become inputs.
* SCRUM-938: tabs, KPI strips, surfaces and the stepper go back to their baseline look. The minimal restyle becomes a type.
* SCRUM-939: the select search threshold goes back to 8, and the dialog chrome is restored.
* SCRUM-927 (calendar Week and Day spans), SCRUM-929 (Reset columns) and SCRUM-932 (matrix toggles).
* Bugs SCRUM-894 (summary actions lose the document) and SCRUM-931 (shared audit environment).

## Owner decisions (answered 2026-12-03)

* **G-12.** Where a form opens is a setting of every form: `"openIn": "page"` (a new page, the default, as at the baseline) or `"openIn": "dialog"` (the shared form dialog). The owner's words: "should be a settings in every form settings, both new window, and pop up can be selevtable, but default be new window as baseline." Done in SCRUM-939: `FormDefinition.OpenIn`, the layout lists the dialog forms, and the grid script opens the dialog only for them or for a link with its own modal flag. The split primary action itself stays, as an addition (L-02 rule).
* **L-02.** The industrial login page stays. The owner's words: "yes, and all new changes that are improved, or add something, stay but tranlate to new pattern. np anti pattern." So an improvement or an addition made since the baseline is kept, but it is translated into the current pattern (engines, registered components, types and inputs). An anti-pattern is never kept.

## Status of the earlier rebaselining Tasks

| Task | Jira status | Verdict after the re-audit |
|---|---|---|
| SCRUM-845 Letters | In Review | **Reopen**: the audit shows 184 candidate missing texts and 25 missing properties across 12 views. |
| SCRUM-889 Engineering documents | In Progress | Continue: 120 texts and 100 properties remain across 20 views. |
| SCRUM-890 Work orders, CMMS, tasks | In Progress | Continue: 89 texts and 69 properties across 17 views. |
| SCRUM-891 DCC, MDB, equipment | In Review | **Reopen**: 58 texts and 46 properties across 27 views. |
| SCRUM-892 Strategy, RCM, organization | In Review | **Reopen**: 170 texts and 68 properties across 31 views. |
| SCRUM-893 Administration, settings | In Progress | Continue with a narrower scope: 150 texts and 79 properties across 25 views; warehouse moves to SCRUM-947. |
