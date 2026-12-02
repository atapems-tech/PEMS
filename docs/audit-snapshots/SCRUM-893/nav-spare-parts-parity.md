# SCRUM-893 navigation menu and spare parts: parity manifest (slice 2)

Audit of 2026-12-02. Environment: reference `1cb3670a` on `http://127.0.0.1:5102`, current main plus this slice on `http://127.0.0.1:5103`, databases `PEMS_AUDIT_OLD` and `PEMS_AUDIT_REBASE`, fixture `rb-fixture-1`, audit `admin`, English, desktop. Slice 1 manifest (settings hub, departments, disciplines, employees, users, roles) is in PR #676.

| ID | Baseline item | Current evidence | Translation | Verdict | Slice |
|---|---|---|---|---|---|
| AD-05 | Navigation menu list: Item, Route, Visibility rule, Badge, Status, move up/down, Add link | list had title, kind, route, active, system, no-permission signal; visibility rule and badge missing | `NavigationMenuRowDto` gets optional `VisibilityRule` and `Badge`; two columns on the `navigation-menu` page | Restored in code (build checked, browser check open) | slice 2 |
| AD-06 | Spare parts: "Low stock only" filter and "Low stock parts" KPI link | separate page `spare-parts-low-stock` with no entry from the list | toolbar `button` region linking to `/p/spare-parts-low-stock` (same pattern as the departments import button) | Restored in code (build checked, browser check open) | slice 2 |
| AD-07 | Warehouses list | current list has code, name, description, active | `entity-list` | Not comparable yet (reference page not read) | open |

QA lines (open): current site after restart: `/p/navigation-menu` shows Visibility rule and Badge (Dashboard: Always; My Work: a badge); `/p/spare-parts` shows the Low stock parts button opening `/p/spare-parts-low-stock`.
