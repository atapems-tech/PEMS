# PEMS Finance — Architecture, Data, and Integration Contracts

**Status:** Proposed implementation contract derived from the reviewed study pack and the owner dispositions recorded in `../12-consolidated-review-and-correction-register.md` §4. It does not authorize implementation or replace the source Finance documents.
**Review baseline:** 2026-12-01
**Scope:** Platform fit, entity rollout gates, ledger and subledger boundaries, data integrity, inventory valuation, internal event and offline file contracts, currency, projections, risks, acceptance criteria, and traceability.

## 1. How to read this document

This document separates four kinds of statements:

- **Owner disposition:** a choice explicitly recorded in correction register §4. It supersedes conflicting study-pack text for the next Finance baseline.
- **Verified platform fact:** present in the checked-out PEMS source or current architecture guidance as of the review date.
- **Proposed contract:** a design rule recommended for the next baseline. It still needs to be accepted through the project process before implementation.
- **Open gate:** evidence or a decision required before a capability can be baselined or enabled.

The review register is a review artifact. Its acceptance criteria are not implemented features. Finance-specific code and schema were not found in the checked-out source during this review.

## 2. Owner dispositions and study-pack conflicts

The next Finance baseline follows these dispositions from `../12-consolidated-review-and-correction-register.md` §4:

| Area | Disposition for the next baseline | Consequence |
|---|---|---|
| Company scope | **Start with one legal entity; add multi-company later.** This supersedes D3 in `../04-pems-architecture-and-roadmap.md` for the next baseline. | The first release is single-entity. Do not claim company isolation, intercompany accounting, or multi-company operation. Keep the migration gate explicit. |
| Tax and bank connectivity | **Strict offline export/import.** | No outbound connector to a tax portal, bank, TSP, or other external service in the Finance baseline. |
| Inventory costing | **Weighted Average, FIFO, and Specific identification from the start.** | The single-row valuation schema in `../05-phase1-technical-design.md` is insufficient and must be replaced before inventory accounting is baselined. |
| Full three-way match | **Completed PO lines are a prerequisite.** | The current total/receipt-line comparison is not to be presented as complete PO/receipt/invoice matching. |
| Official numbering and backdating | **Qualified accounting/legal review first.** | Gapless numbering, posting chronology, backdating, reversals, closed periods, and electronic-book behavior remain open until that review. |

The original documents remain unchanged. In particular, D3 and the optional connector described in document 04 remain visible conflicts; this contract records the newer direction for a future reconciliation. D1, D2, D5, and D6 are present in document 04 as approved decisions, but their approval history was not independently verified in the review register. Treat them as study assumptions until their dispositions are confirmed before implementation planning.

## 3. PEMS platform fit and reusable-capability constraints

### 3.1 Verified platform facts

The checked-out PEMS source/guidance includes:

- Generic definition hosts for pages, forms, actions, and data (`/p`, `/f`, `/a`, `/d`), with registered reusable components and controlled definition inputs. See `docs/guidelines/04-platform-direction.md` §7.
- Multi-write definition actions through `action.steps`, one database transaction, and the shared Step-Up verifier. Workflow content is validated against `PemsWorkflowContracts`.
- `DefinitionGrants`, `PemsWorkflowContracts`, the existing `INumberingService`, and `PEMS.Web/Definitions/PdfLayoutRenderer.cs` with tests. These are platform capabilities to inventory and reuse; their existence does not prove that every Finance-specific policy or layout is already supported.
- `PEMS.Domain.Common.BaseEntity` currently contains `CreatedBy` and `ModifiedBy` as nullable strings, `RowVersion`, and nullable `TenantId`. It does not contain `CreatedAt`, `UpdatedAt`, `LastUpdatedBy`, or `IsDeleted`.
- SQL Server and EF Core are the persistence baseline. Production is offline: no external calls, CDN, or telemetry (`docs/guidelines/01-engineering-standards.md` §5).

The source search for this review did not find Finance journal entities/services, `ILegalEntityScoped`, `FinAccountingOutbox`, or a registered `pems-editable-lines` component. They are proposals, not existing reusable capabilities. The Finance pack references a PDF engine that exists in source, while some older sentences in `docs/guidelines/04-platform-direction.md` still say generic PDF output is not built. Reconcile that stale contradiction and confirm the renderer’s supported blocks, authorization, localization, and file-delivery contract before treating PDF as accepted scope.

### 3.2 Definition-only does not mean logic-free

Finance domain behavior—posting, balance validation, period controls, valuation, tax calculations, and subledger reconciliation—may require reusable code-backed domain capabilities. Implement each capability once behind stable services/operations and test its invariants. Definitions select and configure those capabilities; they must not recreate accounting logic in JSON, Razor, controllers, or per-screen handlers.

For every proposed UI or platform capability, follow the mandatory sequence in `docs/guidelines/04-platform-direction.md` §7 and `docs/guidelines/02-ui-and-components.md`: inventory the registry and callers, use a fitting capability, extend the closest reusable capability compatibly, and create a new registered generic capability only when no coherent home exists. A Finance screen-specific controller, view, handler, script, style, or key-based engine exception is not an allowed fallback. If editable lines are needed, assess existing registered components first; a new component must be generic, registered, backward-compatible, tested, and documented.

## 4. Single-entity release and future multi-entity gate

### 4.1 Initial release contract

**Owner disposition:** the initial release operates with one legal entity per Finance installation. There is no company selector, cross-company report, intercompany posting, or multi-company approval path in this release.

**Proposed schema recommendation:** keep a canonical `LegalEntity` record as the Finance installation’s accounting identity and use its stable key on first-party Finance transactions and journal lines, constrained to exactly one active entity at install/activation. This avoids an unscoped ledger and makes a later migration explicit. This physical-key choice is a recommendation, not an additional owner disposition; the implementation baseline must decide and document it before creating migrations. Do not reuse `TenantId` as `LegalEntityId`: tenant/customer isolation and accounting-company ownership are distinct concepts.

If the first-release schema instead omits `LegalEntityId` from a table, the multi-entity gate must include a deterministic backfill rule for every existing row and must prove that no row has ambiguous ownership. No production table may be silently assigned to a company based on the current user or a default filter.

### 4.2 Gate before enabling a second entity

A second entity is a separate capability gate, not a configuration toggle. Before it can be enabled, the design and tests must establish:

1. An ownership matrix for every source record and Finance row, including vendor, PO, receipt, contract, project, warehouse, department, asset, employee/payroll import, payment account, and attachment.
2. Company-consistent keys and references. Use composite keys/foreign keys where the relationship is relational; validate polymorphic references through a typed resolver and explicit ownership check.
3. An authenticated company context enforced on writes, reads, data-source providers, counts, exports, workflows, background jobs, files, drill-back, and administrative operations. Query filters are defense in depth, never the only authorization boundary.
4. A tested policy for shared vendors/reference data, transfers between entities, intercompany balances, consolidation, and company-specific chart of accounts/fiscal periods.
5. A backfill/release plan, rollback strategy, cross-company denial tests, and an independent export/report review.

Do not label the initial release “multi-company ready” until these acceptance items pass. The original D3 row in document 04 must be reconciled in the source baseline before the design is declared implementation-ready.

## 5. Data ownership and ledger/subledger boundaries

### 5.1 Proposed ownership boundaries

The operational module remains the authority for its business event; Finance owns its accounting interpretation, subledger record, and general-ledger result.

| Business area | Proposed operational owner | Finance-owned record/result | Required relationship |
|---|---|---|---|
| Procurement | Requisition, PO, PO lines, approvals, supplier selection | Budget commitment and AP accounting | Stable source event; PO line and vendor ownership validated before matching. |
| Inventory | Receipt, issue, return, adjustment, physical quantity and warehouse state | Cost layers, valuation movements, inventory/expense/CIP postings | Each valuation movement drills back to one approved physical movement; Finance does not create a second quantity ledger. |
| Maintenance | Work order, approved labor/material use, operational status | Cost absorption, expense/CIP allocation, WIP and variance | One labor/material cost source; reconcile payroll and inventory without double-counting. |
| Assets | Asset identity, tag, custody, operational status | Financial/tax books, acquisition cost, depreciation, impairment and disposal postings | One stable asset identifier with explicit capitalization and derecognition events. |
| Projects | Project/WBS/AFE identity and approved work scope | Budget, commitments, actuals, CIP allocation and project cost reports | A stable project/WBS key; ownership must be mapped before the multi-entity gate. |
| Vendors and payment | Vendor master owner to be confirmed; Finance/Security jointly approve the beneficiary account | AP balance, payment order, approved beneficiary snapshot and settlement | Payment must reference the exact approved account belonging to the payee and legal entity. |
| Payroll | `mod.payroll` when available; otherwise controlled external file import | Payroll journal, liability, cost-center distribution and reconciliation | Versioned import package; period and control-total validation; restricted access to employee data. |

These boundaries are proposed contracts for review, not claims that the current PEMS modules already expose these events. A source-module inventory must confirm actual entity names, identifiers, statuses, and available cancellation/correction events before implementation.

### 5.2 General ledger and subledgers

- The **general ledger (GL)** is the canonical posted accounting record: a journal header and lines, company identity, fiscal period, business/effective date, source-event identity, currency amounts, dimensions, actor/audit data, and posting timestamp.
- A journal may post only when its required debit/credit totals balance under the approved rounding policy, all required account/dimension mappings exist, the period is open for that journal class, and the user/service identity is authorized.
- Draft and submitted journals may be edited only under their defined workflow. Once posted, both header and lines are append-only. Corrections use a new linked reversal/correction journal; neither hard-delete nor soft-delete may hide or rewrite a posted journal.
- A **subledger** owns the detailed open-item or valuation facts for its domain: AP invoices and allocations, inventory valuation movements/layers, treasury orders/settlements, budget reservations/commitments, fixed-asset book values, and payroll/labor allocations. Posting creates a traceable GL result; the subledger is reconciled to that result and does not maintain a second independent general ledger.
- Each source event has a stable drill-back reference. Reversal, cancellation, credit/debit note, return, and correction paths create explicit linked events and accounting outcomes; they do not erase the origin.
- Finance posting rules map approved event types and states to accounts and dimensions. Rule changes are versioned, authorized, effective-dated, and auditable. A missing or ambiguous rule blocks posting into an exception queue; it never silently drops an event or guesses an account.

## 6. Data integrity contract

The following are proposed invariants for the next Finance baseline:

1. **Identity and audit:** use one actor identity type consistently across created, submitted, approved, posted, and reversed actions. Map application user to employee separately where workflow requires an employee. Match the actual PEMS base fields; do not rely on `CreatedAt`, `LastUpdatedBy`, or `IsDeleted` until they exist in an approved platform contract.
2. **Posted ledger:** enforce append-only behavior in the domain service and persistence path. Define cascade behavior so deleting a parent cannot delete posted lines. Database constraints should protect uniqueness, row ownership, and valid status transitions wherever representable; service checks and tests cover cross-row invariants such as sum of journal lines.
3. **References:** avoid unconstrained integer IDs without an entity discriminator. A typed source reference must carry source module/type/key/version and pass an ownership/existence resolver. Where ordinary foreign keys are possible, prefer relational or composite foreign keys.
4. **Concurrency:** use `RowVersion` for editable drafts and allocation records; reserve quantities and remaining invoice/payment balances atomically. A concurrency conflict must return a visible conflict and require reload/re-evaluation rather than overwrite.
5. **Dates:** distinguish (a) business/effective date, (b) fiscal period, (c) event occurrence instant in UTC, and (d) posting instant in UTC. A SQL `date` is a calendar date, not a UTC instant. Store canonical Gregorian dates/instants and render Jalali in the locale layer; if a Jalali label is persisted for an official artifact, validate it against the canonical date.
6. **Money:** use decimal types only. Preserve original transaction-currency amount and functional-currency amount/rate at the required line/document granularity. Define currency precision, tax precision, conversion direction, rounding point, residual handling, and rate source/date before posting. Displaying Rial/Toman does not change the stored currency or amount.
7. **Period and sequence:** use one approved policy for date, period, sequence assignment, reopening, correction, and electronic-book finalization. Official sequence behavior is blocked on the qualified review recorded in correction register COR-04; do not infer gapless legal numbering from an index or sequence table.
8. **Audit integrity:** HMAC/hash chains may detect some tampering but are not a substitute for access control, immutable retention, key management, protected anchors, backups, or a defined privileged-DBA threat model. Specify key rotation, verification, recovery, and alert handling before describing the ledger as tamper-proof.

## 7. Inventory valuation contract — all three methods

**Owner disposition:** Weighted Average, FIFO, and Specific identification are in scope from the start. The present `FinInventoryValuationLayers` unique key of company/warehouse/item with a single quantity and unit cost cannot represent the full set.

### 7.1 Proposed method-capable model

Use immutable quantity/value movements as the reconciliation source, plus method-specific structures:

- **Inventory movement:** source event, warehouse/item, quantity delta, movement date, event version, reason, and valuation/posting status. Corrections and returns are new linked movements.
- **Receipt/cost layer:** opening balance or receipt quantity and unit cost, remaining quantity/cost, source receipt, cost currency/rate, and layer status. FIFO consumes eligible layers in the selected order. Specific identification carries the assigned item/lot/project identity and consumes that exact layer.
- **Issue-to-layer allocation:** each issue quantity/value is allocated to one or more receipt layers for FIFO, or to the identified layer for Specific. Allocations are immutable and can be reversed by a linked return/correction.
- **Weighted-average position:** a rebuildable projection of on-hand quantity and carrying value by the approved valuation scope. Receipt and issue calculations update atomically with movements; define periodic versus moving average and the averaging boundary before selection.
- **Landed-cost allocation:** link cost invoices to eligible receipt layers. Allocate between remaining inventory and quantities already consumed using a documented rule; post any consumed portion to the appropriate expense/CIP account. Late adjustments must preserve the audit trail and never rewrite an already posted source event.
- **Opening balance and return:** opening layers preserve source quantity/value evidence. A return references the originating issue/receipt when available and reverses the original cost allocation; define fallback treatment when no source layer can be identified.
- **Write-downs and adjustments:** net realizable value write-down, count variance, and correction are distinct valuation events and posting reasons, not a mutation of the original receipt layer.

### 7.2 Accounting-method selection and acceptance

- Specific identification is for inventory items that are not ordinarily interchangeable or goods segregated for a specific project. High price or serialization alone is not sufficient. For interchangeable items, use FIFO or weighted average and apply the chosen formula consistently to inventories of similar nature and use.
- The installation/company policy selects the applicable formula by an approved inventory group with effective dates. Changing a method requires accounting review, prospective/transition treatment, and a traceable opening/revaluation process; users cannot change method per issue to influence cost.
- Before baseline: demonstrate each method through opening balance, multiple receipts at different costs, partial issue, return, landed cost before and after issue, adjustment, and period close. For every case, prove quantity and value from immutable movements, layer allocations, subledger, and posted GL.

## 8. Source-event and outbox contract

### 8.1 Event envelope

The following envelope is proposed for internal module-to-Finance events and controlled import batches. Keep payloads minimal; never include unrelated personal or confidential fields.

| Field | Contract |
|---|---|
| `eventId` | Stable UUID assigned once by the producer/import batch. Re-delivery retains it. |
| `eventType` | Registered domain event name; not a UI or screen key. |
| `schemaVersion` | Explicit payload contract version; consumers reject unsupported breaking versions. |
| `sourceModule`, `sourceType`, `sourceId`, `sourceVersion` | Typed source identity and version for drill-back, replay, and uniqueness. |
| `legalEntityId` | Required singleton identity for first release if the chosen schema recommendation is accepted; later becomes ownership-validated at the multi-entity gate. |
| `businessDate`, `occurredAtUtc` | Separate effective calendar date and event instant. |
| `actorId` | Stable authenticated user/service identity; not display name. |
| `correlationId`, `causationId` | Link related commands/events across a business process. |
| `payloadHash` | Hash of canonical serialized payload for integrity and import duplicate detection; not a signature or authorization. |
| `payload` | Minimum validated fields needed to calculate/reconcile accounting; amount, currency, quantity, dimensions, approvals, and source references as applicable. |

### 8.2 Delivery and idempotency

- Persist the source change and its outbox event in the same SQL transaction. Delivery may be at least once; accounting effect must be idempotent.
- Enforce one canonical posting identity: `(legalEntityId, sourceModule, sourceType, sourceId, eventType, sourceEventId)`, where `sourceEventId` is immutable and unique for one approved business event. `sourceVersion` is metadata and is not part of the uniqueness key. Redelivery of the same event returns the existing outcome; a corrected business event receives a new `sourceEventId` and must explicitly link to/reverse or replace the prior event as policy requires. Preserve event ID and payload hash across retries; detect source-ID collisions across modules/types.
- Outbox workers claim events with a lease/claim token and bounded retry policy. Record attempts, last error code, next-attempt time, processed journal ID, and dead-letter/recovery status. Two workers, a timeout after journal commit, replay, or retry must not create another journal.
- A closed period, missing posting rule, invalid dimension, or accounting mismatch moves the event to a visible blocked/dead-letter state with a reason and owner. No worker bypasses period controls or writes partial journal lines. A controlled reprocess requires the blocking condition to be resolved and is audited.
- Reconciliation compares source event counts/value totals, outbox states, subledger results, and GL postings by period. Include a deterministic replay/rebuild procedure and never treat successful queue delivery as proof of balanced accounting.

The internal Outbox is an application integration mechanism; it is not an outbound network connector. UPG-PLAT-01 in `../11-taskforce-upgrade-proposals.md` is a proposal; COR-05 requires the idempotency contract before it can be considered sufficient.

## 9. Offline file exchange contract

**Owner disposition:** use strict export/import for tax and bank interaction. The baseline has no external API/connector, callback, telemetry, or online lookup.

- Export packages use an explicit schema/version and canonical values: ISO currency codes, unformatted decimal values, Gregorian business dates, stable document/source IDs, required tax/bank fields, and a documented encoding. Include the relevant period, legal-entity identity, export timestamp, record count, and a file hash/manifest.
- Import first creates a staged batch, then validates file type/size, schema version, required fields, duplicate identity, totals, period status, and source ownership. Show a preview with row-level errors before commit. Commit is atomic for the chosen batch scope; no silent partial import.
- Import idempotency uses an import-batch ID plus canonical content hash and record-level source identity. Re-importing the same package returns the prior outcome; a changed file with the same business identities is a conflict needing explicit resolution.
- Keep an immutable import/export audit record, actor, file key/hash, schema version, row counts, validation outcome, and related journal IDs. Restrict access to sensitive vendor, bank, payroll, and tax data; apply export authorization and retention rules.
- Use existing `file.export` and PDF capabilities where their current contracts fit. Do not create a Finance-only export controller or report renderer. Any format demanded by an external authority requires its current official schema/version and a reviewed mapping before it is treated as compliant.

## 10. Currency and reporting projections

### 10.1 Currency contract

- Distinguish transaction currency, functional/base currency for the legal entity, and presentation/reporting currency. Functional currency is an accounting policy, not merely a display preference.
- Preserve transaction amount/currency, exchange rate, rate type/source, rate date, and functional amount at the transaction line where accounting requires it. Record advances as non-monetary when the applicable policy requires; determine monetary-item remeasurement under IAS 21 and apply IFRIC 22 only to qualifying advance-consideration exchange-rate dates.
- Define realized and unrealized exchange differences, closing-rate source, non-exchangeability treatment, rounding and residual accounts, and comparative reporting before enabling multi-currency posting.
- A report in a third presentation currency is a controlled translation with a versioned rate set and method; it must not rewrite source transaction or functional amounts.

### 10.2 Projections and balances

`FinAccountPeriodBalances`, executive snapshots, AP aging summaries, and dashboard aggregates are derived projections, not the accounting source of truth.

A projection contract must define a unique key across all reportable dimensions (including account, period, entity scope, cost center, project, party, contract, asset, work order, and currency as applicable), its update/replay strategy, version/watermark, and reconciliation to immutable journal lines/subledger entries. A “primary cost center” column alone is insufficient for multidimensional reporting. Any projection can be rebuilt deterministically from the source ledger/events, and reports reconcile after rebuild.

## 11. Decision, risk, and release gates

| Gate | Required disposition/evidence | Blocks |
|---|---|---|
| G0 — Baseline authority | Reconcile source D3/D4 and confirm which D1/D2/D5/D6 are approved for the next baseline. Keep 2B single-entity, strict offline, three methods, full-PO-line prerequisite, and numbering review as recorded in correction register §4. | Declaring the pack implementation-ready. |
| G1 — Platform inventory | Verify generic page/form/action/data/workflow/file/PDF capabilities and component registry/callers; map each proposed Finance capability to reuse/extend/create with rationale. | New Finance UI handlers/components/definitions. |
| G2 — Ownership and source contracts | Validate source module owners, actual source IDs/states, event/version/correction coverage, actor mapping, and opening-balance evidence. | AP, integration, and multi-entity data model. |
| G3 — Accounting policy | Approve chart/posted-event rules, rounding, fiscal calendar, sequence/backdating/correction, IAS 2 selection, FX, tax and contractor deductions with qualified review. | Journal posting and compliance exports. |
| G4 — Transaction integrity | Demonstrate balanced immutable journals, idempotency, duplicate/retry recovery, atomic allocations, reconciliation, and no lost/dead-lettered events. | Production posting/outbox. |
| G5 — Inventory costing | Pass all three method scenarios in §7.2, including returns and late landed cost. | Inventory valuation and stock-issue posting. |
| G6 — Single-entity go-live | Prove exactly one active entity per installation; no cross-entity UI/API/export path; all posting and imports scoped to it. | Initial production Finance release. |
| G7 — Multi-entity enablement | Pass all requirements in §4.2, including ownership mapping, relational integrity, access isolation, workflows, exports, report/rebuild checks, migration/rollback, and independent security review. | Adding the second legal entity. |

### Principal risks to retain in the register

- Treating a query filter as complete company security, or enabling entity two before source ownership and compound references are proven.
- Duplicate journals after an outbox retry or a timeout after commit.
- Incorrect balances from a one-row inventory structure, incomplete method logic, late landed cost, or non-atomic issue allocations.
- Unbalanced or hidden posted records because actor types, deletion behavior, or line-level invariants do not match actual PEMS entities.
- Lost/misdated postings caused by conflating business date, fiscal period, UTC event time, and official sequence.
- False assurance from HMAC, performance targets, unverified annual rules, or exported files labeled compliant without authoritative schema validation.

## 12. Traceability to review register and study pack

| Contract area | Review register | Source Finance design | PEMS guidance/source |
|---|---|---|---|
| Single-entity first; later company gate | COR-03; owner disposition 2B | `../04-pems-architecture-and-roadmap.md` D3; `../05-phase1-technical-design.md` §§1, 3 | `docs/guidelines/04-platform-direction.md` §7; `BaseEntity.cs` |
| Reuse and definition-only boundary | COR-15 | `../04-pems-architecture-and-roadmap.md` §1; `../05-phase1-technical-design.md` §§5–6; `../07-phase2-technical-design.md` §6 | `docs/guidelines/02-ui-and-components.md`; `04-platform-direction.md` §7; registered `PEMS.UI`, `action.steps`, `PemsWorkflowContracts` |
| Ledger immutability and actor model | COR-02 | `../05-phase1-technical-design.md` §§3–4 | `PEMS.Domain/Common/BaseEntity.cs` |
| Numbering, dates, period close | COR-04 | `../05-phase1-technical-design.md` §§3–4; `../06-iran-coa-posting-rules-and-deductions.md` §2 | `docs/guidelines/08-rest-api-standard.md` for external API date/decimal contracts where relevant |
| Idempotency and offline integration | COR-05, COR-14 | `../04-pems-architecture-and-roadmap.md` D4; `../11-taskforce-upgrade-proposals.md` UPG-PLAT-01; `../05-phase1-technical-design.md` §5 | `docs/guidelines/01-engineering-standards.md` §5; `docs/guidelines/08-rest-api-standard.md` rules 7, 11, 13, 16 |
| Inventory layers and all methods | COR-06 | `../05-phase1-technical-design.md` §3.3; `../06-iran-coa-posting-rules-and-deductions.md` rules 1–5, 12 | IAS 2 source register in `../12-consolidated-review-and-correction-register.md` §5 |
| PO-line matching prerequisite | COR-07 | `../05-phase1-technical-design.md` §§1, 3.3–4 | Source inventory and integration tests required at G2/G4 |
| Vendor account/payment relation | COR-08 | `../07-phase2-technical-design.md` §§3–4 | Existing authorization and workflow contracts; verify current registry at G1 |
| Currency and projections | COR-09, COR-12 | `../01-standards-global-and-iran.md` §2; `../05-phase1-technical-design.md` §§3.1–3.2 | IAS 21 / IFRIC 22 references in register §5 |
| Accounting, tax and Article 38 | COR-11–13 | `../06-iran-coa-posting-rules-and-deductions.md` §§2–3; `../07-phase2-technical-design.md` §3.3 | Current authoritative sources and qualified review required before automation |

## 13. Implementation boundary

This is a proposed architecture contract for review. It does not create a Jira issue, approve a backlog batch, authorize database migrations, or establish that a legal/accounting control is complete. Before converting it into implementation work, re-audit current `main`, inventory existing capabilities, resolve open gates, reconcile the source study pack, then follow the PEMS issue and batch workflow.
