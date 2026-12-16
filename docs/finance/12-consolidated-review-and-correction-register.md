# PEMS Finance — Consolidated Review and Proposed Correction Register

**Status:** Review artifact; proposed corrections and owner dispositions are recorded. No implementation approval is implied.  
**Review date:** 2026-12-01  
**Scope:** `docs/finance/01..11` and relevant PEMS architecture guidance/source references.  
**Method:** Independent specialist reviews, cross-review, and an independent red-team pass.

## 1. Purpose and disposition

This document records the corrections recommended after the three-stage review of the Finance study pack. It is an audit companion, not a replacement for the Finance design, a legal opinion, or an approval to implement.

The review used five specialist workstreams covering accounting and tax, business processes, platform and data architecture, later-phase design, and red-team controls. Findings below are classified as:

- **Blocker:** resolve before calling the design implementation-ready.
- **High:** resolve before the affected capability is baselined or built.
- **Medium:** resolve before the related report, control, or enhancement is accepted.
- **Owner decision:** a product or policy choice that must not be inferred from this report.
- **Source validation:** confirm against a current authoritative source and an appropriately qualified finance/legal reviewer.

No source Finance document was edited during this review. D1–D6 are recorded in the study pack as owner-approved; this review did not independently verify their approval history. The proposals in document 11 remain proposals unless the owner explicitly prioritizes them.

## 2. Consolidated correction register

### COR-01 — Make audit closure claims verifiable

**Severity:** High  
**References:** `09-finance-studies-audit.md` §§1–5; `10-taskforce-review-report.md` §§1, 4; `README.md` §§1–2.

**Finding:** The pack reports 98/100 and says all 12 and 24 findings are resolved/applied, but it does not provide a reproducible evidence trail. Document 10 also says the 24 findings were applied while its execution section still lists integrating them as a future step. The README calls the pack version 2.0 while the technical documents show version 1.0.

**Proposed correction:** Replace summary-only status claims with a closure matrix containing each finding ID, original risk, exact target section, correction made, evidence or test needed, current disposition, and reviewer/date. Reconcile the README, document versions, and the remaining-work statement in document 10. Remove the numeric score unless its rubric and evidence are published.

**Acceptance evidence:** Every AUD/TAX/SEC/ENG/PLAT/ERP item has one consistent status and a direct pointer to the design text or an explicit unresolved decision. No item is marked resolved solely because another report says it was applied.

### COR-02 — Align the data model with the actual PEMS base entity and immutable-ledger rules

**Severity:** Blocker  
**References:** `05-phase1-technical-design.md` §§3, 3.2, 4; current source `PEMS.Domain/Common/BaseEntity.cs`.

**Finding:** Document 05 says `BaseEntity` provides `CreatedAt`, `UpdatedAt`, and `IsDeleted`, but the checked-out source provides `CreatedBy`, `ModifiedBy`, `RowVersion`, and `TenantId`. Its proposed SoD comparison also uses `LastUpdatedBy`, which is not the current property, and compares string actor fields with integer employee IDs.

**Proposed correction:** Re-specify audit actors using one documented identity model and actual platform fields. Explicitly prohibit both hard deletion and soft deletion of posted journals and their lines; define reversal as a new linked journal and preserve the original posted record unchanged. Specify cascade behavior, database constraints, service guards, and any privileged database-administrator threat boundary. Do not rely on an inherited soft-delete field that does not exist.

**Acceptance evidence:** The schema and service contract match the actual identity types; tests/constraints cover posted-header and posted-line immutability, reversal linkage, deletion paths, and audit attribution.

### COR-03 — Define company ownership and enforce it across all financial references

**Severity:** High for future multi-company enablement; not a launch blocker under the selected single-entity scope  
**References:** `03-functional-scope-and-modules.md` §§3–4; `05-phase1-technical-design.md` §§3.1–3.3; `07-phase2-technical-design.md` §3; D3 in `04-pems-architecture-and-roadmap.md`.

**Finding:** The current design records D3 as company isolation from day one, while the proposed mapping only names Project, Warehouse, and Department. Ownership for Purchase Orders, IRNs, Contracts, Vendors, Assets, and other source records is not consistently modeled. Several child tables omit explicit company scope, and polymorphic source references do not enforce same-company ownership through ordinary foreign keys. The owner has since selected a single-entity launch with multi-company capability deferred, superseding D3 for the next baseline.

**Proposed correction:** For the initial release, enforce a single legal entity and avoid claiming multi-company isolation or intercompany support. Keep the one-entity schema and cutover path explicit. Before adding a second entity, define the authoritative company owner for every source entity and financial child table, then add company-scoped composite keys/foreign keys or equivalent enforcement across journals, subledgers, reports, exports, workflows, background jobs, files, and drill-back. Define intercompany cases separately. Treat query filters as defense in depth, not the sole boundary.

**Acceptance evidence:** Initial release is demonstrably single-entity and its data/migration contract can add company ownership later. Before multi-company is enabled, a source-entity ownership matrix and tested cross-company read/write/export/background-job rules exist.

### COR-04 — Resolve official journal numbering, backdating, period close, and reversals

**Severity:** Blocker; **source validation**  
**References:** `05-phase1-technical-design.md` §§3.1–3.2, 4; `01-standards-global-and-iran.md` §3.4.

**Finding:** The design combines posting-time number assignment, date-ordered numbering, a prohibition on posting a date earlier than the latest posted date, and a possible posting into an earlier open period with only an export-time warning. These rules cannot all be true at once. The legal meaning and scope of “without gaps” also need an authoritative, current source.

**Proposed correction:** Document separately the business/effective date, accounting period, posting timestamp, and official sequence. Decide whether backdated postings are prohibited, queued for period finalization, or handled by an approved correction/reversal process. Define behavior for voids, failed transactions, closed periods, submitted tax books, year-end close, and reversals. Select one concurrency-safe numbering algorithm and define how it remains auditable after rollback/retry.

**Acceptance evidence:** One end-to-end sequence policy is internally consistent, legally reviewed for the applicable entity types, and covers concurrency, rollback, backdating, correction, and electronic-book export.

### COR-05 — Make posting idempotent beyond the Outbox row

**Severity:** Blocker  
**References:** `03-functional-scope-and-modules.md` §§3–4; `05-phase1-technical-design.md` §§3.2–3.3, 4; `11-taskforce-upgrade-proposals.md` §5 (`UPG-PLAT-01`).

**Finding:** A unique Outbox key prevents duplicate Outbox rows, but it does not prevent duplicate journals if posting commits and the worker stops before marking the message processed. Concurrent workers, retries, and duplicate inventory movements are not fully specified.

**Proposed correction:** Define a stable source-event identity and enforce one posted accounting result per company/source/event. Specify atomic worker claiming/lease, retry timing and limits, dead-letter handling, ordering, schema versioning, replay, reconciliation, and what happens when the source event is valid but its accounting period is closed or its posting rule is missing. Outbox delivery must not bypass accounting or period controls.

**Acceptance evidence:** A documented failure matrix proves that simultaneous workers, timeout-after-commit, retry, replay, and dead-letter recovery cannot create duplicate postings or silently lose an event.

### COR-06 — Choose valuation structures that support the declared inventory methods

**Severity:** Blocker for FIFO/specific identification; High for inventory accounting generally  
**References:** `05-phase1-technical-design.md` §3.3; `06-iran-coa-posting-rules-and-deductions.md` §2, rules 1–5 and 12; `01-standards-global-and-iran.md` §2.1 (IAS 2).

**Finding:** One unique valuation row per company/warehouse/item stores one quantity and unit cost while the design promises Weighted Average, FIFO, and Specific identification. FIFO/specific methods need receipt/lot layers and issue-to-layer allocations. Returns and late landed costs also need method-specific treatment and allocation between remaining stock and already-consumed cost.

**Owner disposition:** The owner selected support for Weighted Average, FIFO, and Specific identification from the start.

**Proposed correction:** Preserve all three methods in scope and model separate receipt/cost layers, issue-to-layer allocations, returns, landed-cost allocation, adjustments, and opening balances. Select specific identification based on non-interchangeability or project segregation, not price or serial number alone. The current single-row valuation schema must be redesigned before the inventory method scope is baselined.

**Acceptance evidence:** For every supported method, the model can reproduce quantity and value from immutable movements, returns, landed cost, partial consumption, and opening balance; policy consistency by similar inventory nature/use is specified.

### COR-07 — Scope three-way matching honestly and complete the P2P exception paths

**Severity:** High  
**References:** `03-functional-scope-and-modules.md` §§2.1, 3.3–3.4; `05-phase1-technical-design.md` §§1, 3.3–4; `02-stakeholder-perspectives.md` §4.

**Finding:** The technical design acknowledges that `PurchaseOrderLine` is absent and describes a two-mode comparison of PO totals and receipt-line quantities. This does not yet provide full line-level PO/receipt/invoice matching. Service invoices without receipts, partial receipts, multiple PO/receipt invoices, returns, credit/debit notes, price/tax/currency variance, and landed cost are not completely traced through the primary process.

**Owner disposition:** The owner selected completed PO lines as a prerequisite for full three-way matching.

**Proposed correction:** Add/complete procurement line capability and its ownership/integration before enabling full PO/receipt/invoice matching. Also specify separate paths for services, partials, returns, corrections, and landed costs. Add concurrency-safe quantity reservation/over-billing enforcement and explicit override approval evidence.

**Acceptance evidence:** Each invoice class has a source document, matching rule, exception workflow, journal result, and reversal/correction path. No design claim says “three-way match” for a path that lacks the required source data.

### COR-08 — Enforce vendor-bank ownership at payment time

**Severity:** High  
**References:** `07-phase2-technical-design.md` §3.2 (`FinVendorBankAccounts`, `FinPaymentOrders`) and §4.3.

**Finding:** The proposed composite relationship does not clearly prove that the selected `VendorBankAccountId` belongs to the same legal entity and payee vendor on the payment order. Account status could also change between approval and bank export.

**Proposed correction:** Specify a company/vendor/account-level unique key and foreign key, or an equivalent enforced invariant. Snapshot the approved beneficiary details used by the order, revalidate status and approvals at export/execution, and define what happens if the source account changes after approval.

**Acceptance evidence:** Database and operation rules reject cross-company, wrong-vendor, inactive, suspended, or unapproved accounts, including races between approval and execution.

### COR-09 — Make multi-currency balances and reporting projections complete

**Severity:** High  
**References:** `03-functional-scope-and-modules.md` §3.1; `05-phase1-technical-design.md` §§3.1–3.2.

**Finding:** The design needs explicit transaction/functional/presentation currency roles, rounding and FX-difference rules, and a multidimensional balance key. `FinAccountPeriodBalances` currently names only a primary cost-center dimension despite promising multidimensional reporting; no rebuild/reconciliation strategy is shown.

**Proposed correction:** Specify currency and rate-date semantics at line/document level, rounding policy and permitted balancing adjustments, and how monetary/non-monetary treatment is determined for advances. Define the balance projection key for all reportable dimensions, its transactional update method, reconciliation to journal lines, and deterministic rebuild procedure.

**Acceptance evidence:** Trial balance and subledger reports reconcile to posted journal lines across currencies, dimensions, and rebuilds.

### COR-10 — Make RACI, SoD, and exception authority executable

**Severity:** High; **owner decision** for approval policy  
**References:** `02-stakeholder-perspectives.md` §7; `03-functional-scope-and-modules.md` §2.2; `07-phase2-technical-design.md` §§3–5.

**Finding:** Several activities name multiple Accountable roles or combine `R/A`. The golden SoD rule is not mapped to real user identities, delegation, service accounts, emergency payments, or the meaning and effect of `Veto/Verify`.

**Proposed correction:** For each workflow path, define exactly one accountable outcome owner, distinct actors required at each sensitive transition, toxic role combinations across effective grants/delegations, an auditable break-glass path, and the blocking effect of a veto. Define dual control for payment, vendor-bank changes, manual journals, period reopen, and alert closure.

**Acceptance evidence:** A workflow/role matrix lists actor constraints and denial cases; exceptions require reason, expiry, independent approval, and audit evidence.

### COR-11 — Reconcile payroll, labor absorption, contractor deductions, and accruals

**Severity:** High  
**References:** `06-iran-coa-posting-rules-and-deductions.md` §2, rules 6, 11, 13, 14; `02-stakeholder-perspectives.md` §6; `07-phase2-technical-design.md` §3.3.

**Finding:** Payroll expense and Work Order labor absorption can both debit expense/CIP without a stated clearing/reconciliation path. IPC deductions, disputed penalties, back-charges, and release conditions also need accounting recognition policies rather than automatic posting assumptions.

**Proposed correction:** Define payroll source contract and period controls; reconcile standard labor rates and actual payroll cost through an explicit clearing/variance method; state the treatment of unused leave, bonuses, and severance by applicable employee-benefit policy. Post penalties/back-charges only after defined contractual evidence, approval, dispute state, and recognition criteria. Split liability accounts where reporting/tax reconciliation needs it.

**Acceptance evidence:** Journal examples balance and reconcile to payroll, work-order cost, contractor settlement, and subledger balances without duplicate expense or stranded clearing balances.

### COR-12 — Correct and version accounting standards by reporting period

**Severity:** High; **source validation**  
**References:** `01-standards-global-and-iran.md` §§2.1–2.2; `05-phase1-technical-design.md` §3.1; `06-iran-coa-posting-rules-and-deductions.md`.

**Finding:** The long-range design cites IAS 1 without a transition to IFRS 18. It groups future overhaul provisions too broadly under IAS 37, and uses IAS 37 as a generic home for employee benefit accruals. IAS 2 specific identification is described with a “high-priced or serialized” heuristic. Monetary/non-monetary classification is linked to IFRIC 22 without distinguishing IAS 21 remeasurement from IFRIC 22’s advance-consideration exchange-rate guidance.

**Proposed correction:** Version financial-statement layouts and account mappings by reporting framework and effective period. Separate IAS 37 present-obligation cases, IAS 16 inspection/component accounting, and employee benefits under the applicable employee-benefit standard. Apply IAS 2 method criteria and consistency requirements. Separate IAS 21 monetary-item remeasurement from IFRIC 22 treatment of qualifying non-monetary advance consideration.

**Acceptance evidence:** An accounting policy matrix records standard, applicability, effective period, required data, posting, comparative reporting, and reviewer sign-off.

### COR-13 — Put Iranian legal/tax rules behind sourced, effective-dated policy data

**Severity:** High; **source validation**  
**References:** `01-standards-global-and-iran.md` §§3–4; `06-iran-coa-posting-rules-and-deductions.md` §3; `07-phase2-technical-design.md` §§3–4; `08-phase3-phase4-technical-design.md` §3.3.

**Finding:** Numerous rates, thresholds, deadlines, invoice fields, contract caps, and release rules are presented without a per-rule official source, publication/effective date, applicability by entity/contract type, or evidence of expert review. Article 104 is called repealed in one place but still appears in the source list. Annual VAT and taxpayer-system deadlines can change, so fixed examples must not become permanent rules. The Article 38 workflow omits a separate release route described in the available text of the law; confirm the exact current procedure before automating it.

**Proposed correction:** Create a legal-rule register with rule ID, jurisdiction, official source URL/document number, publication date, effective range, affected entity/transaction, calculation basis, update owner, test cases, and approval evidence. Keep annual amounts/rates/deadlines in effective-dated reference data. Correct or mark historical citations. Obtain qualified Iranian tax/accounting/legal review for rules before posting or filing automation.

**Acceptance evidence:** Every executable legal rule traces to a current source and a versioned test; stale and superseded rules can be identified and retained for historical periods.

### COR-14 — Resolve the production offline policy conflict

**Severity:** Blocker; **owner disposition recorded**  
**References:** `docs/guidelines/01-engineering-standards.md` §5; `04-pems-architecture-and-roadmap.md` §2 and D4; `08-phase3-phase4-technical-design.md` §§1, 3.3.

**Finding:** PEMS production policy states there are no external calls or telemetry. Finance D4 and later designs permit an optional online connector to TSP/banks. The owner selected strict offline export/import for Finance, consistent with the production policy.

**Proposed correction:** Keep Finance interactions with tax/bank services to controlled export/import. Remove the optional outbound connector from the next baseline. Any later request for external connectivity must go through a separate explicit policy decision and security review.

**Acceptance evidence:** The Finance spec and PEMS offline policy agree; no deployment enables external traffic without an approved policy and controlled configuration.

### COR-15 — Separate reusable domain engines from definition-only screens

**Severity:** High  
**References:** `04-pems-architecture-and-roadmap.md` §§1, 3; `05-phase1-technical-design.md` §§5–7; `docs/guidelines/04-platform-direction.md` §7.

**Finding:** The design sometimes implies database-only change for the module while proposing new finance domain operations, while also proposing a new editable-lines component. Finance logic can be reusable platform/module capability code and the screens can remain definitions; these boundaries and the mandatory inventory/use/extend/create sequence are not stated together.

**Proposed correction:** State that accounting engines, posting controls, and domain operations are implemented once as reusable capabilities; forms, pages, actions, and workflows use registered definitions. Before proposing a new UI component or operation extension, inventory existing PEMS.UI, TagHelpers, operation invocation, workflow, and PDF capabilities; record why each near-fit cannot meet the need. State which capabilities are common platform infrastructure versus Finance module logic.

**Acceptance evidence:** Each proposed component/engine has a reuse assessment, registry and compatibility plan, and a clear boundary between generic infrastructure and finance-specific rules.

### COR-16 — Complete fixed-asset lifecycle and capitalize only by policy

**Severity:** High  
**References:** `01-standards-global-and-iran.md` §§2.1, 2.2; `03-functional-scope-and-modules.md` §§1, 3.5; `08-phase3-phase4-technical-design.md` §§3.1–3.2.

**Finding:** The design names impairment and disposal but does not fully define impairment measurement, partial disposal, component split/merge, major inspection, transfer, CIP capitalization criteria, and prior component derecognition. Automatically sending a replaced component’s net book value to a single fixed account is too broad without policy and evidence.

**Proposed correction:** Define an asset-event lifecycle, approval and evidence requirements, accounting policy for each event, and links between engineering change, project/WBS, CIP, commissioning, component, and ledger. Make replaced-component derecognition conditional on identification and measured carrying amount.

**Acceptance evidence:** Each event has entry criteria, required evidence, approval path, posting, and reversal/correction path.

### COR-17 — Mark unvalidated performance and AI claims as hypotheses

**Severity:** Medium  
**References:** `11-taskforce-upgrade-proposals.md` §§1–6.

**Finding:** Targets such as monthly close under five days, VAT refund under 60 days, OCR reducing manual entry by 60–80%, and CEO dashboard response under 30 ms have no baseline or pilot evidence. Benford/ML scores and OCR extraction are not proof of fraud or accuracy.

**Proposed correction:** Label each metric as a hypothesis, record baseline and measurement method, define a pilot acceptance threshold, and require human review, explainable evidence, false-positive tracking, and privacy boundaries for anomaly/OCR/AI proposals.

**Acceptance evidence:** Each proposed capability has a measurable pilot plan and its model output cannot approve or post a transaction without the established human controls.

### COR-18 — Complete process and exception coverage before backlog conversion

**Severity:** High  
**References:** `02-stakeholder-perspectives.md` §§4, 6–7; `03-functional-scope-and-modules.md` §§2–4; `07-phase2-technical-design.md` §3.3.

**Finding:** Process models emphasize happy paths. Budget reserve/change/cancel/release, partial payments, service invoices, matching exceptions, invoice corrections, retention releases, dispute handling, AR collection/credit notes, and Payroll import controls need complete end-to-end behavior.

**Proposed correction:** For each process, add the source event, owner, states, accounting event, control, exception, reversal, and reconciliation. Define budget reservations and commitment-to-actual conversion so concurrent requests and partial/cancelled orders do not overstate or strand commitments. Add AR acceptance criteria and an explicit payroll integration contract.

**Acceptance evidence:** The process matrix covers normal, partial, duplicate, rejected, cancelled, corrected, late, and retry cases across modules and companies.

## 3. Recommended sequence before an implementation backlog

1. **Owner and policy gate:** Reconcile the current design's D3 with the owner's newer single-entity-first decision; confirm the remaining D1–D6 entries and target legal-entity/customer types. Strict offline export/import and the three inventory methods are now selected directions.
2. **Accounting and legal source gate:** Build the effective-dated policy/source register and obtain qualified review for posting/tax/contract rules.
3. **Data and transaction gate:** Complete the company-ownership matrix, subledger-to-GL contracts, journal numbering/reversal policy, inventory valuation model, and idempotent event contract.
4. **Process gate:** Complete the process × data owner × source event × journal × control × exception × phase matrix.
5. **Evidence gate:** Reconcile the AUD and 24 taskforce findings with exact corrections and evidence; fix version/status inconsistencies and remove unsupported scoring.
6. **Backlog gate:** Only after the above, re-audit current code and platform capabilities, then translate approved design gaps into Jira/plan work using the PEMS work-block rules.

## 4. Owner dispositions received

The owner selected the following options after the review. These choices update the correction register; the original architecture documents remain unchanged until the owner requests a baseline reconciliation.

| Decision | Owner disposition | Required document/design follow-up |
|---|---|---|
| Production connectivity for tax/bank services | **1A — strict offline export/import** | Reconcile D4 and remove the optional outbound connector from the next Finance baseline. |
| Multi-company scope | **2B — start with one entity; add multi-company later** | Supersedes the current D3 entry for the next baseline. Re-scope Phase 1 and specify the migration path before multi-company is introduced. |
| Inventory costing methods | **3B — Weighted Average, FIFO, and Specific from the start** | Replace the single valuation-row design with method-appropriate layers and allocation structures before baselining. |
| Full three-way match | **4A — complete PO lines are a prerequisite** | Make procurement line data and its company/source ownership an upstream dependency for full PO/receipt/invoice matching. |
| Official numbering and backdating | **5A — obtain qualified accounting/legal review first** | Do not finalize the numbering/backdating rule until current authoritative requirements and accounting policy are confirmed. |

## 5. External references checked

Primary IFRS Foundation material was checked on 2026-12-01 for the standards-related findings above:

- [IFRS 18 — Presentation and Disclosure in Financial Statements](https://www.ifrs.org/issued-standards/list-of-standards/ifrs-18-presentation-and-disclosure-in-financial-statements/) — replaces IAS 1 and is effective for annual periods beginning on or after 2027-01-01.
- [IAS 37 — Provisions, Contingent Liabilities and Contingent Assets](https://www.ifrs.org/issued-standards/list-of-standards/ias-37-provisions-contingent-liabilities-and-contingent-assets/) and [IFRIC Update, March 2024](https://www.ifrs.org/news-and-events/updates/ifric/2024/ifric-update-march-2024/) — present-obligation requirements and future operating/maintenance costs.
- [IAS 2 — Inventories](https://www.ifrs.org/issued-standards/list-of-standards/ias-2-inventories/) — specific identification versus FIFO/weighted-average cost formulas.
- [IFRIC 22 — Foreign Currency Transactions and Advance Consideration](https://www.ifrs.org/issued-standards/list-of-standards/ifric-22-foreign-currency-transactions-and-advance-consideration/) — exchange-rate date for qualifying advance consideration.
- [IAS 19 — Employee Benefits](https://www.ifrs.org/issued-standards/list-of-standards/ias-19-employee-benefits/) — employee-benefit recognition.
- [IAS 16 — Property, Plant and Equipment](https://www.ifrs.org/issued-standards/list-of-standards/ias-16-property-plant-and-equipment/) — asset recognition, major inspections, and derecognition of replaced components.

For Article 38, the review found a Persian-text reproduction at [Hoghogh.ai](https://hoghogh.ai/laws/%D9%82%D8%A7%D9%86%D9%88%D9%86-%D8%AA%D8%A3%D9%85%DB%8C%D9%86-%D8%A7%D8%AC%D8%AA%D9%85%D8%A7%D8%B9%DB%8C/38). This is not treated as an authoritative government source; the release workflow remains subject to verification against current official Social Security Organization guidance and qualified review.

## 6. Boundaries of this review

- This register records design review findings; it does not implement corrections or approve new Finance scope.
- Iranian tax, social-security, procurement, and electronic-book rules require current authoritative-source verification and qualified professional review before they become executable rules.
- No code, database, configuration, Jira, or original Finance design document was changed. The Finance README index was updated only to link this register.
