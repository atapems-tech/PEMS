# SCRUM-891 DCC, MDB, equipment, imports and extraction: parity manifest

Re-audit of 2026-12-02 against `1cb3670a` under the owner rules of 2026-12-01 (restore what the baseline had; take what is really better, otherwise stay close to the baseline). Blocking Bugs SCRUM-895, 896, 903, 905 to 909: fixed in PR #688.

## Environment ledger

| Side | SHA | Build | Address | Database | Fixture | User | Language | Viewport |
|---|---|---|---|---|---|---|---|---|
| Reference | `1cb3670a` | `wt-old` Release | `http://127.0.0.1:5102` (MVC views) | `PEMS_AUDIT_OLD` | `rb-fixture-3` | audit `admin` | en | desktop |
| Current | `main` + the slice branch | `PEMS-wt-rebase` Debug | `http://127.0.0.1:5103` (`/p`, `/f` definitions) | `PEMS_AUDIT_REBASE` | `rb-fixture-3` | audit `admin` | en | desktop |

Method: each baseline view is summarised (texts, actions, fields) and compared with its page or form definition; rows that differ are checked on the audit site.

## Instruments

| ID | Baseline item | Current before | Translation | Verdict |
|---|---|---|---|---|
| IN-01 | List: counts (total, overdue, due soon), search, calibration status filter, export, columns, Passport, Edit, New instrument | counts strip, entity list with search and column filters, export, the same columns, Passport, Edit, activate, create form | none needed | Equivalent |
| IN-02 | Edit: grouped sections (General, Process / signal, Hazardous area / safety, Wiring / location, Calibration) | one two-column field list | `sections` of the form definition | Restored |
| IN-03 | Edit: current status (in service, out of service, under calibration, under maintenance, decommissioned) | missing | select `currentStatus`, mapped to `CurrentStatus` by the entity update | Restored |
| IN-04 | Edit returns to the passport | returned to the list | action redirect `/p/instrument-passport?id={id}` | Restored |
| IN-05 | Passport header: equipment (link), name, manufacturer / model, output signal, power, communication, IP, connections, hazardous area, Ex, zone, gas group, temperature class, fail action, SIL, setpoints, wiring (junction box, marshalling, cable, barrier, I/O card, system cabinet), description | type, loop, system, signal, range, status and calibration only | `Instrument.Head` row gains the fields (optional parameters); record view fields; equipment tag links to the equipment passport | Restored |
| IN-06 | Passport Print | missing | new content-blocks block `command` (`print` / `back`, through pems-actions.js) | Restored |
| IN-07 | Passport: record calibration, add alarm, assign loop, generate calibration work order, raise a work request from a cause and effect | the same forms and actions | none needed | Equivalent |
| IN-08 | Add a cause and effect to an alarm | a bare link to a form that needs an alarm id typed | row action of the alarms table, `?alarmId={id}` pre-fills the alarm | Restored |

## Mechanical equipment

| ID | Baseline item | Current before | Translation | Verdict |
|---|---|---|---|---|
| ME-01 | List: total, search, sub-type filter, columns, Passport, Edit, New | counts (total, rotating, static, unclassified), entity list with search and column filters, Passport, Edit, activate, create form | none needed | Equivalent |
| ME-02 | Edit: general and design data | the same fields | none needed | Equivalent |
| ME-03 | Edit returns to the passport | returned to the list | action redirect `/p/mechanical-equipment-passport?id={id}` | Restored |
| ME-04 | Passport Print; equipment record links to the equipment | missing | `command` block print; `MechanicalEquipment.Head` gains `equipmentId`, the field links to the equipment passport | Restored |
| ME-05 | Classify as rotating or static, shown only while not classified the other way | both links always shown; the service refuses a second classification with the baseline message | none | Equivalent |
| ME-06 | Rotating and static detail tables | the same tables | none needed | Equivalent |

## DCC

| ID | Baseline item | Current before | Translation | Verdict |
|---|---|---|---|---|
| DC-01 | Dashboard: register incoming, relationship explorer, counts, documents awaiting issue, unlinked and latest incoming letters | the same parts | none needed | Equivalent |
| DC-02 | Dashboard rows open the document and the letter | plain text | column `href` (`/p/eng-doc-details?id={id}`, `/p/letter-details?id={id}`) | Restored |
| DC-03 | Registration in five numbered cards: sender, letter, action, files, links | one flat two-column form | form `sections` with card presentation | Restored |
| DC-04 | Contract of the project | the action passed `contractId` but the form had no field | select `contractId` (search `Contract`) | Restored |
| DC-05 | In reply to: a letter picker | a typed letter id | select with search `Letter` | Restored |
| DC-06 | Links to engineering documents, VDR items, requisitions and transmittals with a search picker | a JSON text box | four multiSelect pickers (search `EngineeringDocument`, `VDRItem`, `MaterialRequisition`; transmittals from `DocumentPage.TransmittalList`); `DccIncoming.Register` adds them to the link list (the JSON list still works) | Restored |
| DC-07 | After registration: the letter; a duplicate names the existing letter | redirect and duplicate hint pointed at the old `/Letter/Details` | `/p/letter-details?id=` in both | Restored |

## MDB

| ID | Baseline item | Current before | Translation | Verdict |
|---|---|---|---|---|
| MB-01 | List with project and vendor filters, New MDB, columns, open | page filters, the same columns, create form | header wording as the baseline (PO, Planned final issue, Index due, Hard / Soft copy) | Equivalent (wording aligned) |
| MB-02 | Open an MDB; after create, the MDB | row action, row link and create redirect pointed at the old `/MDB/Details` | `/p/mdb-details?id=` | Restored |
| MB-03 | Details: status, the four milestone actions, parts A / B / C with add and remove | the same | DVD volume / Not applicable wording | Equivalent |

## Equipment, classification, criticality, functional location assignment

| ID | Baseline item | Current before | Translation | Verdict |
|---|---|---|---|---|
| EQ-01 | List: search, project / discipline / type / status filters, counts, columns, documents / VDR / work order counts, New | entity list with search, column filters, discipline pills, saved views, more columns, create form | none needed | Equivalent |
| EQ-02 | Create: tag, name, type, project, discipline, manufacturer, model, serial number, description | the same fields | none needed | Equivalent |
| EQ-03 | Details tabs: overview, instrument, mechanical, condition monitoring, barcode, asset, documents, procurement, maintenance, inspections, quality and change, classification | the passport with the same tabs (Bugs SCRUM-905 to 909 fixed in PR #688) | none needed | Equivalent |
| EQ-04 | Assign functional location / parent equipment | the form `equipment-assign-foundation` existed but nothing opened it | quick link in the passport header, in a dialog | Restored |
| EQ-05 | New inspection; raise a work request from an inspection in alert | the action `inspection-create` had no form; no raise button; both actions redirected to the old `/Equipment/Details` | new form `inspection-create`, link under the inspections table, row action Raise a work request (shown for Alert, row `values`), redirects to the passport | Restored |
| EQ-06 | Reliability figures (MTBF, MTTR, availability, failure count) inside the maintenance tab | Reliability Profile link to the full profile | none | Equivalent (the profile shows the same figures) |
| CL-01 | Classification dashboard, coverage matrix, review queue with accept / reject and status filter | the same three pages | none needed | Equivalent |
| CR-01 | Criticality list with class filter, counts, assess form, intro line | the same, no intro line | text block | Restored (intro) |
| FA-01 | Assignment batches, upload, review with row include / replace, commit, discard | the same | explanation text and Equipment list link | Restored (text) |

## Equipment import, table extraction, barcodes

| ID | Baseline item | Current before | Translation | Verdict |
|---|---|---|---|---|
| IM-01 | Import: upload a workbook, scan a PDF, recent batches, review with include / commit / discard | the same pages and forms | none needed | Equivalent |
| IM-02 | PDF scan result: choose the found tags, discipline, create them | form `equipment-scan-select` with the candidates as checkboxes | none needed | Equivalent |
| IM-03 | After an upload in the dialog, the review of the new batch | lost in the dialog (SCRUM-896) | fixed in PR #688 | Restored |
| TX-01 | Table extraction list, analyse with or without AI, result, stage for review | the same pages | none needed | Equivalent |
| TX-02 | Review: status counts, filter, confirm / reject / link a row, confirm selected | the same, bulk action Confirm selected | none needed | Equivalent |
| BC-01 | Barcode home: resolve, recent barcodes, bulk generate | the same, plus verify, label PDF and print | none needed | Equivalent |
| BC-02 | Bulk generate: filter, tick equipment rows, symbology, generate | filters and a candidates table; generation by typing ids in a separate form | candidates selectable with the bulk action Generate barcodes for the selected (the form's field is `ids`) | Restored |
| BC-03 | Verify and resolve error pages | verify and scan pages with the resolution and its problem | none needed | Equivalent |

Out of scope found on the way: `fl-import-commit` redirects to the old `/FunctionalLocation/Index` (functional locations, not this task's screens).

## Typed Baseline re-audit (2026-12-03, batch R3)

Source: `docs/audit-snapshots/SCRUM-900/screen-drift-audit.md` (27 views, 58 candidate texts, 46 candidate properties), each candidate checked against the baseline view in `wt-old` (`1cb3670a`). The audit sites could not be signed in to in this session, so the browser lines stay open in the QA checklist. The pager and empty texts ("First", "Last", "Rows per page", "Showing {0}-{1} of {2} records", "No results found.") are the shared data grid's, restored by SCRUM-937 (R1), not per screen.

| ID | Baseline item | Current before | Translation | Verdict |
|---|---|---|---|---|
| TB-01 | Equipment list KPI strip: total, active, inactive | none | three `kpi-tile` instances bound to new `entity-aggregate` sources `equipment-count-total`, `-active`, `-inactive` (Equipment grouped by `IsActive`, fixed `where`) | Restored |
| TB-02 | Equipment list KPI: the four largest disciplines as chips | none | SCRUM-944 `each` binding: kpi-tile `k-disciplines` repeated per row of `/d/equipment-discipline-counts` (already sorted by count, largest first), `top: 4`, map label `disciplineName`, value `count` | Restored |
| TB-03 | Equipment list filters: project, discipline, type, status | grid column filters on the same columns | none needed | Equivalent |
| TB-04 | Instrument and mechanical lists: counts as KPI chips | one-row data grids | `kpi-tile` instances bound to the same count sources (instruments: total, overdue in danger tone, due within 30 days; mechanical: total, rotating, static, unclassified) | Restored |
| TB-05 | Passport maintenance tab: reliability card (MTBF, MTTR, availability, failure count) and Failure history | none | `record-view` bound to `rel-equipment` in a `card` titled Reliability (SCRUM-944), hidden with `showWhen: "record.failureCount > 0"` as at the baseline; link to `/p/reliability-equipment?id=` | Restored |
| TB-06 | Passport classification tab: class, confidence and source | a "Maintenance intelligence" table in the maintenance tab | the table moves to the classification tab, titled Classification | Restored |
| TB-07 | Passport classification tab: applicable activities, candidate PM templates, failure modes, standard references | none | four `def:related-table` instances over new operation sources `equipment-intel-*` (`MaintenanceIntelligence` with `path`) | Restored |
| TB-08 | MDB list: hard copy "Shipped" and soft copy "Delivered" as pills | plain text | column `type: badge` | Restored |
| TB-09 | Tag list column "Used on" | "Letters" | header text | Restored |
| TB-10 | DCC register incoming: side panel with file preview and the correspondence thread of the chosen party (two tabs), "Register and next" keeping the sender | none | SCRUM-995 form inputs on `dcc-register-incoming`: layout main 7 / aside 5 (baseline grid), `panelsRegion: aside`, panels `files` (preview of the `files` field) and `thread` (rows of `/d/dcc-party-thread-items?partyId={value}` for `correspondentPartyId`, linked to `/p/letter-details?id={letterId}`); submit action "Register and next" with `next: true`, `keep: [correspondentPartyId]`. The baseline "keep sender" switch becomes always-keep on this button (the plain Register button keeps nothing) | Restored |
| TB-11 | Create and action dialogs (equipment create, assign foundation, new inspection; instrument create; mechanical create, classify rotating / static; tag create) | forms on their own page | owner decision G-12 (SCRUM-939): `"openIn": "dialog"` on `equipment-create`, `equipment-assign-foundation`, `inspection-create`, `instrument-create`, `mechanical-equipment-create`, `mechanical-equipment-classify-rotating`, `mechanical-equipment-classify-static`, `tag-create`. Instrument and mechanical edit stay pages, as at the baseline (Edit views) | Restored |
