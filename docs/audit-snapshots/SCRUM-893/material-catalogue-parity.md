# SCRUM-893 warehouses and material catalogue: parity manifest (slice 3)

Audit of 2026-12-02, reference source `1cb3670a` (definitions `warehouses`, `storage-locations`, `spare-parts`, `spare-parts-low-stock`, `material-categories` and their forms, actions and data sources; views `Areas/Warehouse/Views/MaterialItem/Index` and `Details`) against current `main`. Comparison sites were down; live comparison is an open QA line. Fixture `rb-fixture-1`.

Method for the lists that were already definitions at the baseline: every column key, action, url, href, source and field of each baseline definition was compared with the current one by script. The only differences are the create buttons, which moved from a toolbar `button` to the `entity-list` template's `newUrl`, same target.

| ID | Baseline item | Current evidence | Translation | Verdict | Slice |
|---|---|---|---|---|---|
| AD-07 | Warehouses list: code, name, description, active, edit, activate/deactivate, New warehouse | `warehouses` page on the `entity-list` template, same columns, actions and create target | `entity-list` | Equivalent | - |
| AD-08 | Storage locations, spare parts, low-stock spare parts, material categories: lists, forms, actions | same definitions; create buttons now `newUrl` | `entity-list`, forms | Equivalent | - |
| MC-01 | Material list: search, category, low stock only, critical only, totals chip, low-stock chip, new material, details, edit, activate | `material-items`: `page-filters` (search, category, low stock, critical), New and Inventory links, grid with details, edit, toggle; row count in the grid footer | `page-filters`, `data-grid` | Equivalent (the low-stock chip is the low-stock filter) | - |
| MC-02 | Material details: header fields, edit, receive, adjust and transfer stock, stock by warehouse, recent transactions | `material-item-details`: record-view, action links to the edit, receive, adjust and transfer forms, stock and transactions related tables | `record-view`, `content-blocks`, related-table | Equivalent | - |
| MC-03 | Material details, source imports: Open batch per import row | import rows had no link | column `href` `/p/mrs-import-review?batchId={id}` (row id is the batch id) | Restored in code (build and definition tests passed, browser check open) | slice 3 |
| MC-04 | Material details, Barcode tab: active barcode image, symbology, status, prints, created; Print label, Disable, Revoke, Replace; Generate when none | no barcode on the page | the equipment passport's barcode `record-view` and generate link, with target type `MaterialItem` | Restored in code (build and definition tests passed, browser check open) | slice 3 |

| AD-09 | Permission matrix: per role, configured-module count, module search, configured filter, whole-row and whole-column toggles, expand and collapse all, save | `permission-matrix` role list, then the `permission-matrix-edit` form with a `checkboxMatrix` field (plain checkboxes; saving works) | needs optional row and column toggles and a row filter on the shared `checkboxMatrix` field, and a count column: foundation SCRUM-932 | Loss (waits for SCRUM-932) | open |

## Update 2026-12-02 (slice 4): other administration pages, users, print outputs

| ID | Baseline item | Current evidence | Translation | Verdict | Slice |
|---|---|---|---|---|---|
| AD-10 | User details, Access tab: Effective (editable through the role grants), Matrix rows of the user's roles with "Open full matrix", Simulator for this user, SoD, Navigation | `users-details`: effective grid (read only), assignments, navigation, SoD, audit. Slice 4 adds links to the full permission matrix and the access simulator | links: `content-blocks`. The role-scoped matrix, in-page simulator and editing need a data source and actions: SCRUM-933 | Partly restored (links); rest waits for SCRUM-933 | slice 4, open |
| AD-11 | Admin pages: audit log, routing rules and confidence, security events, SoD policies, storage providers (create, edit, delete, default, enable, test), storage routing, numbering (save, preview, VDR), contract approval authority, PO authority, authorization audit, license (request, upload), database update (apply), navigation visibility, organization (chart, positions, assign, end, hierarchy, import), help admin, workflow management | each has a current page, and every baseline controller action has a current action or form of the same name | pages, actions, forms | Equivalent at the action level (column-by-column browser comparison open) | - |
| PR-01 | PDF and print: part catalogue request PDF, barcode label PDF and print (counts the print), bulk barcode label sheet, letter PDF | data sources `pc-request-pdf`, `barcode-label-pdf`, `barcode-label-sheet`, `letter-pdf`, linked from `pc-request-details`, `barcodes` and `barcode-print`, `barcode-bulk-generate`, `letter-details` | data sources of kind file | Equivalent (file content comparison open) | - |

QA lines (open): on the current site after restart, open `/p/material-item-details?id=<a fixture material>`:
- with no barcode, the barcode area shows "No active barcode" and a Generate link that opens the generate form with target type MaterialItem;
- after generating, it shows the image and Print label, Disable, Revoke and Replace;
- the file name of an import row opens the MRS import review of that batch.
