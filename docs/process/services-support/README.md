# Services and support: reference procedures

Status: reference text for SCRUM-987 (plan #987), 2026-12-03. Generic and neutral: no organization, site, person, code prefix
or real record. Sample data in `fixtures/` is **synthetic**. These procedures are the source for the in-app Help content (#985)
and for the template pack of the process issues #970, #980, #981, #982 and #983.

## Files

| File | Content |
|---|---|
| [01-services-and-support.md](01-services-and-support.md) | Umbrella procedure: model, roles, request intake, records, indicators, review |
| [02-travel-and-vehicle.md](02-travel-and-vehicle.md) | Vehicle requests, handover, taxi requests, travel cost, flight requests and quota, shuttle |
| [03-catering.md](03-catering.md) | Menu plan, daily meal count, kitchen and dining-hall inspection, survey |
| [04-accommodation-and-quota.md](04-accommodation-and-quota.md) | Monthly consumables quota, accommodation inspection |
| [05-general-services.md](05-general-services.md) | Cleaning and pantry checklists, stationery, day labour, staff evaluation and survey |
| [06-grounds-and-facilities.md](06-grounds-and-facilities.md) | Grounds daily log, facility breakdowns, periodic service |
| [07-sport-and-welfare.md](07-sport-and-welfare.md) | Sport and welfare activities, registrations |
| [fixtures/](fixtures/) | Synthetic lookups and sample records (reference-data shape) |

## Overlap with PEMS (main, 2026-12-03)

Verdicts: **covered** (reuse, nothing new), **partial** (reuse plus a small addition in the named issue), **new** (new issue),
**other process** (belongs to another process's work), **out of product** (organizational document, not a product function).

| Source part | PEMS today | Verdict | Issue |
|---|---|---|---|
| Umbrella procedure, process card, process map | Help and knowledge base exist, content is code-seeded | new (reference text) | #987 now, Help shipping #985 |
| Database workbook (record structure) | No user-built entity store yet (#338, #12, #45 not started) | new | #970, #980-#983 |
| Master plan and status report of the process | - | out of product | - |
| Process maturity assessment | Not in PEMS | other process (generic maturity model, productivity process) | consumer |
| Process indicators (about 20) | `KpiTarget` covers system KPIs only | other process (generic indicator bank, productivity process) | consumer |
| Vehicle request, handover, taxi request, travel cost, flight register and quota, shuttle log | Absent ("fleet" in PEMS is the equipment fleet) | new | #970 |
| Menu plan, daily meal count, kitchen inspection | Absent | new | #980 |
| Restaurant survey, service-staff survey | No survey engine | new (generic engine) | #984 |
| Monthly consumables quota, accommodation inspection | Absent | new | #981 |
| Cleaning and pantry checklists, day-labour request, monthly staff evaluation | Absent (inspection and PM checklists are equipment-bound) | new | #982 |
| Stationery request | `StoreRequisition` (stock issue to a unit) | covered | - |
| Service-staff work schedule | `ShiftDefinition` is time bands only; attendance is plan #231 | covered by plan | #231 |
| Grounds daily activity log | Absent | new | #982 |
| Facility breakdown request | `WorkRequest` / `WorkOrder` | covered | - |
| Facility periodic service | Maintenance plans, PM templates, job plans, calendar | covered | - |
| Facility objects (pumps, tanks, heating and cooling) | `FunctionalLocation`, equipment | covered | - |
| Sport activity plan and log, registrations | Absent | new | #983 |
| General purchasing: request, quotation, order, receipt and QC | `MaterialRequisition`, quotation, tender, bid evaluation, `PurchaseOrder` by amount, `IrnReceipt`, QC | covered | - |
| Purchasing gaps: deal type by amount, selection minutes, bid-opening minutes, petty-cash statement | Partial | other process (procurement) | - |
| Supplier qualification | `Vendor` status, `VendorQualificationHistory` | covered | - |
| Supplier performance, levels, level reduction, blocked list, inspection, survey | Partial (heuristic `VendorRiskService` only) | other process (procurement; survey via #984) | - |

## Rules for this folder

- Roles are generic (services manager, services officer, vehicle officer...). Replace them with the customer's own titles at implementation.
- Numbers in the procedures (quotas, thresholds, frequencies) are **settings**, shown only as examples.
- Fixtures are synthetic. Never copy a customer's real records here.
