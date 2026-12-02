# SCRUM-890 KPI dashboards and maintenance calendar: parity manifest (slice 7)

Audit of 2026-12-02, reference source `1cb3670a` (`Kpi/Index`, `Kpi/Executive`, `MaintenanceCalendar/Index`, `MaintenanceCalendar/MyWork`) against the pages `kpi`, `kpi-executive`, `maintenance-calendar`, `calendar-my-work`. Comparison sites were down; live comparison is an open QA line. Fixture `rb-fixture-1`.

| ID | Baseline item | Current evidence | Translation | Verdict | Slice |
|---|---|---|---|---|---|
| KC-01 | KPI page: from/to date filter, KPI values by section (PM compliance, failures, maintenance and labor cost) | `page-filters` fromDate/toDate, `kpi-rows` grid (section, name, value) | `page-filters`, `data-grid` | Equivalent | - |
| KC-02 | KPI page: button to the executive KPI dashboard and link to the full reliability page | none | `content-blocks` region `links`: `/p/kpi-executive`, `/p/reliability` | Restored in code (slice 7, build checked, browser check open) | slice 7 |
| KC-03 | Executive KPI: date filter, tiles with target and status, top equipment by cost, breakdown, targets with edit, link back to the classic page | `kpi-executive`: filters, links (`/p/kpi`, `/f/kpi-target`), tiles grid, two charts, breakdown, targets grid; action `kpi-save-target` | grids, `def:entity-chart`, form | Equivalent | - |
| KC-04 | Calendar filters: team, executor, status, work type, priority; unscheduled work list; links to work orders and my work | `maintenance-calendar`: same five filters, unscheduled table, links | `page-filters`, related-table, `content-blocks` | Equivalent | - |
| KC-05 | Calendar Month view | `data-view` view `calendar` | `data-view` | Equivalent | - |
| KC-06 | Calendar **Week** and **Day** views (buttons Day, Week, Month) | only Month and "Day by day" (timeline of all days); the `data-view` calendar draws a month grid only | needs a generic input on the shared `data-view` component (for example a span of month, week or day) with every calendar consumer checked: a foundation slice | Loss (waits for a foundation slice) | open |
| KC-07 | My work: date navigation, today, conflict mark, empty-day text | `calendar-my-work`: date filter, grid with a conflict column, link back to the calendar | `page-filters`, `data-grid` | Equivalent | - |

QA line (open): current site after restart, `/p/kpi`: the two links at the top open the executive KPI dashboard and the reliability page.
