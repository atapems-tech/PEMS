# Accounting, Posting and Controls

**Status:** Draft accounting contract for owner and qualified accounting review. This document does not approve statutory compliance or authorize implementation.  
**Date:** 2026-12-01  
**Scope:** Initial single-entity Finance baseline, double-entry posting, subledger integration, inventory valuation, costing, controls, and source validation.  
**Inputs:** `00-implementation-charter-and-document-map.md`; `06-open-decisions-and-traceability.md`; Finance study documents `01`, `02`, `03`, `05`, `06`, `07`, `08`, and the proposed correction register `../12-consolidated-review-and-correction-register.md`.

## 1. Status, boundaries, and source precedence

This is a proposed accounting contract for review. It does not replace the original Finance study, and no policy below is considered approved merely because it appears here. The original Finance documents remain historical inputs until an owner-approved baseline reconciliation.

This draft follows the newer dispositions recorded in COR-03 through COR-07 and the implementation charter:

- Launch for one legal entity. Do not claim multi-company isolation or intercompany accounting. A future second entity requires an approved ownership and composite-key design.
- Support weighted average, FIFO, and specific identification from the initial scope. The valuation data model must support each method before it is baselined.
- Do not call a flow full three-way matching until completed purchase-order lines are available and linked to receipt and invoice lines.
- Keep tax and banking exchange to controlled, audited file export/import. No live external connector is in this baseline.
- Leave official journal numbering, date ordering, backdating, and related legal requirements unresolved pending qualified review and current authoritative evidence.

The earlier study's example account codes are a **candidate chart template**, not a universal or legally approved chart of accounts. Entity type, reporting framework, account mapping, tax treatment, and functional currency require approval before use.

## 2. Accounting and posting invariants

Every approved posting path must satisfy these invariants:

1. A posted journal has at least two lines, and the sum of debit equals the sum of credit in the ledger's approved functional currency at the ledger's stored precision.
2. A line has either a debit or a credit amount, not both; amounts are non-negative. Zero-value lines are rejected unless a separate policy explicitly needs them for traceability.
3. Each journal, subledger item, account, and dimension belongs to the same legal entity. The initial release has one legal entity; future multi-company support must enforce ownership at the database and service boundaries, not only through query filters.
4. Only approved posting accounts can receive journal lines. Required dimensions are validated using the approved chart and account policy. Financial dimensions do not substitute for ownership or authorization checks.
5. A source event can produce no more than one posted accounting result for canonical identity `(legalEntityId, sourceModule, sourceType, sourceId, eventType, sourceEventId)`. `sourceEventId` is immutable and unique to one approved business event; source version is metadata, not part of the uniqueness key. Corrections use a new event ID with explicit linkage/reversal. Retry and replay must be safe even if journal commit succeeds before an Outbox message is acknowledged.
6. Posting requires an open accounting period and an approved posting rule. An Outbox worker must not bypass either control. If a valid source event cannot be posted, it remains visible in a controlled exception queue and is reconciled to its source.
7. Posted journal headers and lines are append-only and cannot be hard-deleted, soft-deleted, or edited. Correction is represented by a new linked journal. The original posted record remains unchanged; a “reversed” display state may be derived from a linked reversal, not by rewriting the original.
8. A posted journal keeps its source reference, actor identities, approval evidence, accounting date, period, posting timestamp, sequence, and immutable audit evidence. The sequence/backdating policy is not finalized; see §12.
9. Subledger totals reconcile to the general ledger for the same entity, period, currency basis, and reporting cut-off. Any generated balance projection must be rebuildable from posted journal lines and must reconcile after rebuild.
10. Amounts, exchange rates, tax values, and rounding follow an approved effective-dated policy. No annual legal rate, tax deadline, withholding, procurement threshold, or statutory calculation is hard-coded or enabled from an unsourced example.

## 3. Account and posting policy matrix

The codes below refer to the candidate chart in `../06-iran-coa-posting-rules-and-deductions.md`. They are examples for traceability only; the business event and account mapping must be approved per entity and policy. `FinPostingRules` should hold reusable, effective-dated mappings and their approval evidence; it must not become a screen-specific exception mechanism.

| Business event | Debit candidate | Credit candidate | Posting gate and accounting policy | Source / open issue |
|---|---|---|---|---|
| Goods received and accepted, invoice not yet posted | Inventory / asset-in-progress or other approved receiving account | GR/IR clearing (`310201` candidate) | Use accepted quantity and the approved receipt valuation basis. Do not assume every receipt is inventory: ownership, destination, condition, and account mapping must be established. | Finance `05` §3.3; `06` §2 rule 1; COR-07 |
| Supplier invoice matched to goods receipt | GR/IR clearing; eligible recoverable input tax only after validated evidence | Supplier AP (`310101`/`310102` candidate) | Match invoice to PO, receipt and invoice lines when PO-line capability is complete. Resolve price differences between remaining stock, consumed cost, and any approved variance account; do not expense or capitalize the full difference by default. | `05` §§1, 3.3–4; `06` §2 rule 2; COR-06/07/13 |
| Supplier service invoice | Approved expense or CIP | Supplier AP | Require evidence of service acceptance. A goods receipt is not a universal prerequisite for services; define a service acceptance/matching path and recognize cost in the appropriate period. | COR-07/18 |
| Landed cost / freight / customs allocation | Inventory remaining and/or consumed-cost/variance destination | Relevant supplier AP or payable | Allocate only eligible costs under the approved inventory policy. If some goods have already been issued, split the allocation between remaining stock and consumed cost. Retain the source invoice, allocation basis, and affected receipt/cost layers. | `01` IAS 2; `06` §2 rule 3; COR-06 |
| Inventory issue to routine maintenance | Maintenance expense / work-order cost | Inventory | Use the item's configured and approved valuation method and a source-linked issue allocation. Do not permit a negative quantity or cost balance. | `06` §2 rule 4; COR-06 |
| Inventory issue to capital project | CIP / project cost, if capitalization policy is met | Inventory | A project code alone does not establish CAPEX eligibility. Require an approved asset/project policy and link the issue to the project/WBS and source movement. | `06` §2 rule 5; COR-16 |
| Supplier payment instruction | No cash journal at draft or approval alone | No cash journal at draft or approval alone | Payment order approval authorizes an instruction; the accounting event must be defined as execution/settlement evidence. If timing differs between instruction and bank settlement, use an approved in-transit/clearing path and reconcile to the bank statement. | `07` §3.2; COR-08/18; B-07 |
| Confirmed payment settlement | Supplier AP / approved liability | Bank, cheque-clearing, or cash-in-transit account | Revalidate payee, bank-account ownership/status, approval, currency, amount, and duplicate guard at execution/export. Define separately when cheque issue and cheque clearance each post. | `06` §2 rule 7; `07` §3.2; COR-08 |
| Contractor progress bill accepted | Approved OPEX, CIP, or other contract-cost destination; eligible input tax after validated evidence | Advance recovery, approved retentions/withholdings, and net contractor AP | Calculate only from contract terms and source-validated legal rules. Separate contractual deductions from statutory deductions. Disputed penalties/back-charges are not posted as final revenue/receivable solely because an IPC is approved. | `06` §2 rule 6; `07` §3.3; COR-11/13/18 |
| Contractor retention / insurance deposit release | Relevant contractor liability | Bank or approved payable/clearing account | Require the applicable contract evidence, legal-source rule where statutory, independent approval, and payment evidence. Support each separately approved release route; do not equate “certificate required” with every possible statutory release route. | `06` §3; `07` §3.3; COR-13 |
| Payroll import | Approved wage/benefit expense or labor-accumulation clearing, per the selected costing policy | Net wages payable, employee/employer liabilities, tax and other approved deductions | Use a versioned import contract, totals and row controls, period and entity checks, duplicate-batch key, source hash, approval, and reconciliation. Exact statutory rates/deductions remain disabled until validated. | `06` §2 rules 11, 13; COR-11/13/18 |
| Labor absorption to work order / CIP | Work-order cost or CIP, when supported by cost policy | The same labor-accumulation clearing or payroll-expense/contra account used by the selected payroll pattern | Reconcile absorbed labor to actual payroll cost and approved labor standards. A complete debit/credit path must prevent duplicate P&L expense and stranded clearing balances. Do not use standard rates as actual payroll without a defined variance treatment. | `06` §2 rule 14; `08` §3.2; COR-11 |
| Asset capitalization from CIP | Fixed asset / component | CIP | Require commissioning/acceptance evidence, cost accumulation, owner/asset assignment, and approved capitalization criteria. Component replacement and major inspection need their own policy and derecognition evidence. | `01` IAS 16; `08` §3.1; COR-16 |
| Depreciation run | Depreciation expense or approved project allocation | Accumulated depreciation | Idempotent by entity, book, asset/component, and period. Retain run inputs, method, life, residual amount, calculation, approval, and journal link. Tax depreciation is a separate schedule unless and until the tax rule register is approved. | `01` IAS 16; `08` §3.1; COR-12/13/16 |
| Customer invoice / revenue recognition | Receivable or contract asset, as applicable | Revenue and applicable output-tax liability | Do not equate invoice creation with revenue recognition. Determine the recognition event under the reporting framework and contract evidence. Require source-validated invoice/tax category and correction links before statutory export. | `01` IFRS 15; `08` §3.3; COR-12/13/18 |
| Customer receipt / settlement | Bank/cash or approved clearing account | Receivable | Match to customer, invoice, currency and bank evidence. Support partial settlement, unapplied cash, refunds, and correction without overwriting posted records. | `08` §3.3; COR-18 |
| FX remeasurement of open items | Receivable/payable or related balance adjustment | Approved FX gain/loss account, or reverse direction as calculated | Revalue only balances classified as monetary under the approved policy. Keep transaction currency, functional currency, rate source/date, and realized/unrealized classification. Qualifying advance consideration follows a separately documented treatment. | `01` IAS 21 / IFRIC 22; `08` §3.3; COR-09/12 |
| Inventory count adjustment / write-down | Approved inventory expense/adjustment or reversal | Inventory or approved allowance, as applicable | Require count evidence, adjustment reason, independent review, method-consistent valuation, and approval threshold. Obsolescence/NRV write-down rules require accounting policy; do not treat an anomaly alert as an accounting conclusion. | `01` IAS 2; `05` §3.3; COR-06/10/13 |

### Posting template governance

Each effective posting template should identify: event key; source module/type/ID; entity; effective interval; debit and credit account-selection rules; currency basis; required dimensions; calculation inputs; tax treatment if approved; approval version; reversibility; and expected subledger reconciliation. Templates are approved by a maker-checker path. A template with missing accounts, ambiguous priority, expired validity, or invalid dimensions blocks posting and creates a visible, source-linked exception.

## 4. Journal lifecycle and reversal policy

| State | Meaning | Permitted action / control |
|---|---|---|
| Draft | Work in progress; no ledger effect | Edit within authorization; keep creator, source, changes and version history. |
| Submitted | Ready for independent review | Freeze submitted content or require a new version on change; validate balance, source, period, dimensions, and duplicate key. |
| Approved | Approval criteria met; still not a posted ledger entry | Check independent actors, approval evidence, period state, mapping version, currency, and source status again at posting. |
| Posted | Authoritative ledger event | Append-only. No edit, delete, soft-delete, or re-post. Unique official sequence policy remains subject to §12 review. |
| Rejected / Cancelled before posting | Workflow ended without ledger effect | Preserve audit trail and reason; no official posted sequence should be consumed unless the qualified numbering decision requires otherwise. |
| Reversal journal | A new journal correcting all or part of an earlier posted entry | Link to original by immutable ID; preserve original exactly; use current open period unless approved policy allows another treatment; record reason, approver, source evidence, and line-level reversal mapping. |

The original study uses `Status = Reversed`. This draft does **not** endorse mutating a posted row to that status. The user-visible state should be derived from the presence and amount of linked reversal journals, or handled by an explicitly approved non-mutating status projection. Reversal policy must specify full versus partial reversal, currency/rate treatment, dimensions, tax-document linkage, and whether rebooking is a separate new journal.

Automated postings follow the same invariants as manual journals. Their actor identity identifies the system/service principal, while source event, triggering user, rule version, approval evidence, and retry history remain auditable. A technical service account is not a substitute for human approval where policy requires an independent approver.

## 5. Subledger and end-to-end flows

### 5.1 Procure-to-pay and accounts payable

1. **Request and budget reservation:** record budget pre-encumbrance/commitment as a controlled budget subledger event. Do not present a budget reservation as a posted GL expense or liability unless the approved accounting policy says otherwise.
2. **Purchase order:** record approved commitment with source entity, vendor, currency, contract/project, line identifiers, quantities, price basis and approved tolerance. The full line-level match is blocked until PO lines exist.
3. **Receipt or service acceptance:** goods receipts create traceable quantity/value events; service acceptance uses an explicit acceptance source. A received-but-uninvoiced balance is reconciled through GR/IR.
4. **Invoice capture and validation:** store vendor invoice identity, currency, tax fields, line mapping, duplicate key, source file/hash and corrections. Validate against PO/receipt/service acceptance, then route mismatches for independent review.
5. **Invoice posting:** create AP and linked journal atomically under the approved event key. Credit/debit notes reference the original invoice and preserve prior posted data. Partial receipts/invoices, returns, landed costs, tax variance and price variance have explicit exception rules.
6. **Payment:** payment order approval, bank-file generation, execution confirmation, bank-statement import and AP settlement are distinct states. Decide the precise accounting event for each payment method. Reconcile one payment allocation to its target invoices/IPC and prevent over-settlement.
7. **Close and reconciliation:** reconcile AP aging + GR/IR + payment allocations + bank clearing to GL. List aged unmatched receipts, invoices without receipt/service evidence, payment orders without bank evidence, and debit balances in AP for review.

### 5.2 Accounts receivable and revenue

1. Identify customer/counterparty, contract, project, currency, line and revenue policy. Determine whether the right to consideration is a receivable or contract asset under the approved accounting framework.
2. Record the revenue-recognition event and its evidence separately from invoice issuance when those events differ. The exact obligation, timing and measure require contract-specific accounting review.
3. Tax classification, invoice schema and submission state are controlled by the approved source register. Until sources are validated, tax fields may be captured for review but must not be used to claim statutory compliance or produce an authoritative filing.
4. Import/export stays offline and auditable: source/response files, hashes, entity, invoice range, portal reference, timestamps, operator, validation outcome, and duplicate/replay controls are retained.
5. Credit notes, debit notes, cancellation and sales return link to the original invoice. Refunds, partial receipts, short-payments, disputed balances, write-offs and unapplied cash each have a separate state and approval trail.
6. Reconcile customer subledger, contract assets/liabilities, tax control accounts and bank receipts to GL; review aging and credit exposure under approved policy. Expected-credit-loss requirements are an open accounting-policy review item, not assumed complete by this draft.

### 5.3 Treasury, bank accounts and cheques

- Maintain entity-owned bank/cash accounts linked to approved GL accounts, currency, authorized users and reconciliation rules.
- Vendor beneficiary details have independent change control. Before payment export and again before execution, verify that the beneficiary, legal entity, IBAN/account, status and approvals still match the approved payment order. Snapshot the approved beneficiary data on the order; changes after approval invalidate or re-route the order.
- Separate payment instruction, bank file export, accepted/rejected bank response, actual settlement, cheque issue, cheque presentation/clearance, bounce/return and void. The accounting point for each event must be approved; a draft payment order does not itself prove cash movement.
- Statement imports require stable source-row identity or file hash, duplicate detection, controlled matching, suspense handling, independent manual-match approval, and an auditable reconciliation. A duplicate import must not produce duplicate settlement journals.
- Checkbooks and cheque identifiers require sequence controls and physical custody evidence. The precise legal/operational fields and current Saayad workflow require source validation before being treated as compliance rules.
- Cash forecast, payment prioritization, and urgency flags are management controls; they do not post cash or authorize payment without the established approval workflow.

### 5.4 Tax and legal calculation boundary

Tax rules, rates, thresholds, contract deductions, deadlines, eligibility tests, invoice fields and reporting formats are **disabled by default until the validation register in §10 is complete**. The design may capture source data and prepare a reviewable draft, but it must not label outputs compliant or submit/file them as authoritative on the basis of unverified study examples.

For all tax and legal calculations:

- separate contractual terms from statutory rules;
- preserve the governing rule ID/version on every calculation and journal;
- apply rules only to matching entity type, transaction class, contract class, territory, tax period and effective date;
- retain source documents and calculation inputs;
- support rejected, corrected, amended, expired and superseded rules without rewriting historical results;
- require qualified reviewer approval for rule activation and changes;
- keep all rates and deadlines in effective-dated data with a named update owner and review cadence;
- use offline export/import only in the initial baseline, with file integrity, duplicate checks, response matching and reconciliation.

No statutory percentage or legal deadline in the source study is reproduced here as an approved current rule. In particular, VAT rates/categories, taxpayer-system response windows, tax withholding, Article 38 release paths and social-insurance coefficients, procurement thresholds, environmental levies, depreciation tables, electronic-book numbering, and contract variation caps require a current official source and qualified review.

### 5.5 Inventory accounting and valuation

#### Shared inventory controls

Each stock movement is immutable and source-linked: entity, warehouse, item, lot/serial/project where relevant, movement type, quantity and unit, transaction date, accounting period, source document/event, valuation method version, valuation allocations, journal link and actor/evidence. Maintain both a materialized on-hand view and an immutable movement/allocation history; rebuild the view deterministically from the movements.

Do not treat one row per company/warehouse/item as a cost layer. That row can be a balance projection only. Method-capable data needs separate receipt/cost layers and issue allocations. Enforce concurrency-safe available quantity/value, no negative stock under the approved policy, duplicate-source protection, and reconciliation from quantity/value subledger to inventory GL.

#### Method rules

| Method | Required valuation records | Issue / return policy | Key acceptance evidence |
|---|---|---|---|
| Weighted average | Balance projection plus immutable receipts, issues, returns, landed-cost allocations and adjustments; retain calculated moving or periodic average according to approved policy. | Issue at the approved average at the accounting event. A source-linked return reverses the original issue value where identifiable; otherwise apply an approved fallback and disclose it. | Recompute closing quantity/value from movements; reconcile average after partial issues, late costs, returns and opening balances. |
| FIFO | Individual receipt/cost layers with original quantity, remaining quantity, unit cost, date/sequence, source and cost adjustments; issue-to-layer allocation rows. | Consume oldest eligible layer first under a deterministic tie-breaker. A return restores the original issue allocation/layer when linked; do not substitute current average. | Reproduce layer depletion and remaining stock from dated receipts/issues; prove partial issue, return, late cost and rollback/retry behavior. |
| Specific identification | Traceable identity for a non-interchangeable item or items segregated for a particular project; source cost, ownership, location and status. Serial/lot tags are useful evidence but are not by themselves the accounting eligibility criterion. | Issue the identified unit/lot/project cost. Return restores the identified source unit/layer when possible. | Trace the specific item from receipt/opening balance to issue, return, transfer and disposal; policy consistency for similar items. |

The chosen cost formula must be consistent for inventories of similar nature and use under the reporting framework. Specific identification should not be selected merely because an item is expensive or has a serial number. This method distinction follows the IAS 2 criteria listed in COR-06/12; qualified review determines the applicable framework and policy.

#### Inventory events and accounting

- **Opening stock:** load approved count, owner, quantity, cost, currency, item identity, method/layers and source evidence. Keep opening valuation distinct from new receipts; reconcile inventory subledger to the opening GL balance before go-live.
- **Receipt:** create a receipt layer or weighted-average movement only after acceptance/ownership evidence and the approved cost basis. Link GR/IR and the source receipt. Duplicate receipt events are rejected by stable identity.
- **Issue:** allocate quantity and cost to work order, project, asset or expense destination under the selected method. Prevent over-issue under concurrent requests; failed journal posting leaves a visible pending event, not an untracked stock movement.
- **Return:** reference the original issue and restore the original valuation allocation when identifiable. A no-reference return uses a separately approved method fallback and reason code; it cannot silently use weighted average for a FIFO/specific item.
- **Landed cost:** identify the eligible receipt/layers and allocation basis. Allocate between remaining inventory and already consumed/issued cost using an approved method; retain the calculation and source invoices.
- **Adjustment/count:** record physical evidence, reason, independent approval, affected layers, resulting valuation and journal. Separate count quantity differences from impairment/obsolescence valuation changes.
- **Write-down/impairment:** use the approved accounting policy, evidence and reversal rules. An alert or AI suggestion is not an accounting measurement or approval.

### 5.6 Cost accounting, work orders and projects

Cost entries from material, labor, contractor, service and approved overhead have one stable source identity, entity, period, cost element, cost object and journal/subledger reference. A work order or project may collect costs; it does not by itself prove capitalization.

| Cost element | Actual source | Destination | Required control |
|---|---|---|---|
| Material | Inventory issue and valuation allocation | Work-order cost; approved expense or CIP | Match to source movement; no duplicate source event; apply inventory method and CAPEX/OPEX policy. |
| Internal labor | Approved payroll/labor feed, employee hours and rate policy | Work-order cost, expense or eligible CIP | Reconcile absorbed cost to payroll actuals through a named clearing account and variance process; prevent counting both payroll expense and a second absorbed expense. |
| Contractor/service | Approved IPC or service invoice line | Work-order cost, expense or eligible CIP | Match to approved contract/work evidence; account for disputed amounts separately; no direct double posting from invoice and IPC. |
| Overhead | Approved allocation driver and cost pool | Cost object or eligible CIP | Version driver, period, pool, allocation base and review; no arbitrary plug or unsupported capitalization. |

Project budget movements distinguish original budget, approved amendment/transfer, pre-encumbrance, commitment, actual, release and cancellation. The transition from PO/contract commitment to actual cost must not leave the full commitment plus full actual amount counted as available budget. Partial receipt, partial invoice, change order, cancellation and return must reduce/reclassify commitments exactly once.

CAPEX/OPEX determination requires an approved policy and evidence tied to scope, asset/component, project/WBS and commissioning. Do not capitalize a repair, overhaul, labor hour or contractor bill solely because a project code exists. CIP capitalization requires approved readiness/commissioning evidence; component replacement requires identification and supported derecognition value. The detailed asset-event policy remains linked to COR-16 and the qualified accounting review.

### 5.7 Budget and commitment controls

Budget is a controlled management subledger with immutable transaction history. For each line, expose approved budget, approved revisions, pre-encumbrance, commitment, actual, released amount and available balance using an agreed formula. A hard-block operation must atomically compare-and-update available budget; warn/track modes must still record the decision and actor.

Define the source event that creates each reservation, the owner who can override, the precise amount base (currency, tax, option, contingency), the conversion to commitment and actual, and the release event for rejected, expired, reduced or cancelled orders. Budget reports reconcile to source documents and posted actuals; budget transactions are not mislabeled as GL journals unless the accounting policy explicitly requires one.

## 6. Foreign currency, remeasurement, and rounding

### Currency data contract

Store transaction currency and amount, approved functional currency and amount, rate, rate direction, rate source, rate date/time, method/purpose, document date, accounting date, period and rule version. A separate presentation/reporting currency is a report translation, not a second transaction amount. The initial entity's functional currency must be explicitly approved; the `IRR` value in the study schema is not treated as an approved default.

Rate sources mentioned in the study (`Official_Nima`, `CenterExchange`, `Agreed`) are candidate labels only. The entity and qualified reviewer must approve source, purpose, date selection, fallback and evidence. In this offline baseline, rates arrive through controlled import or manually approved source records; the application does not call an external rate service.

IAS 21 monetary-item remeasurement and IFRIC 22 advance-consideration exchange-rate guidance are distinct policy topics. For qualifying advances, preserve each advance's amount and transaction date/rate; do not classify all account balances only by account code where the balance can mix monetary and non-monetary items. Validate the specific contract/settlement terms and reporting framework. At period end, remeasurement applies only to balances classified as monetary under the approved policy. Identify realized and unrealized FX differences and their linked open-item/source references.

### Rounding policy

The source technical design proposes `decimal(18,4)` monetary fields and `decimal(18,6)` exchange rates. These are storage proposals, not a final rounding policy. Before implementation, approve:

- source precision and rounding mode per currency and legal/reporting document;
- whether to round per line, tax component, document, or posting batch;
- how base-currency line totals reconcile to a rounded document total;
- the maximum permitted rounding residual and its approved account/actor;
- exchange-rate precision and whether an inverse rate is allowed;
- whether amounts below ledger precision are retained in a higher-precision source field;
- how correction/reversal uses the original rounded values without re-calculating history.

Never silently alter a line or add an unexplained balancing line. A permitted rounding adjustment is an explicit generated line with rule version, reason, source amount, residual, approver and configured threshold. Debit/credit equality is checked on the actual stored posted lines after rounding.

### Illustrative FX example (not a policy or Iran rate)

Assume a foreign-currency payable is recognized at **USD 1,000 × 500,000 IRR/USD = IRR 500,000,000**. If an approved reporting-date rate is **510,000 IRR/USD**, the open monetary payable's remeasured base amount is **IRR 510,000,000**, producing a **IRR 10,000,000** exchange difference. The journal direction depends on whether the balance is a receivable or payable and the approved gain/loss mapping. This arithmetic example does not identify a lawful Iranian exchange-rate source, approve an FX policy, or apply to a non-monetary advance.

## 7. Segregation of duties and control matrix

The matrix names control outcomes, not approved PEMS role IDs. One accountable outcome owner and real user/service identity model must be established before workflow configuration. No role name or proposed RACI row overrides the approved DoA, delegation, access policy, or source validation.

| Sensitive action / risk | Initiator | Independent check / approver | System gate and evidence | Exception / recovery |
|---|---|---|---|---|
| Create/change chart or posting rule; hidden misposting | Finance configuration maker | Independent finance/accounting approver; source review for tax rules | Versioned effective dates; dry-run sample; maker-checker; actor, before/after and approval evidence | Suspend affected rule; post a linked correction; do not rewrite posted journals. |
| Manual journal; self-approved or unsupported entry | Journal preparer | Independent authorized poster | Balanced lines; period, source, dimensions and attachment checks; preparer and poster are distinct under approved identity semantics | Reject/return with reason; emergency path has expiry, independent retrospective review, and evidence. |
| Vendor bank change / diverted payment | Authorized vendor-data requester | Independent Finance and Security reviewers as policy requires | Verify ownership/payee, document evidence and account status; changes invalidate any prior order approval; audit old/new values | Freeze beneficiary and payments; investigate alert; release only after new approval. |
| Payment release/export; duplicate or wrong payee | Payment preparer | Independent DoA approver(s); required step-up per approved policy | Revalidate entity/payee/bank/currency/amount, invoice allocation, duplicate guard, budget/liquidity and approvals at export/execution | Hold or cancel before settlement; if settled, use bank-confirmed reversal/recovery path, not journal edit. |
| AP/IPC override; overbilling or unauthorized deduction | AP/IPC reviewer | Independent Finance + procurement/engineering authority per approved workflow | Line-level match, tolerance, quantities, tax status, contract terms, evidence and reason; record override actor and amount | Keep dispute state separate; do not auto-recognize disputed penalty/back-charge as final. |
| Inventory count, cost override, negative stock | Stock/operations initiator | Independent warehouse/cost-accounting reviewer | Lock/compare available quantity; count evidence; item/layer; method; approval threshold; unique source event | Block negative stock; controlled adjustment/reversal with full traceability. |
| Payroll upload / labor absorption | HR/payroll source owner or importer | Finance reviewer independent of source preparation | Entity/period/batch hash, totals, row validation, duplicate control, hours/rate reconciliation and clearing balance | Quarantine bad batch; correct/re-import with a new version; never silently overwrite prior batch. |
| Period close/reopen and backdated entry | Finance close preparer | Independent finance owner and qualified reviewer if required | Pre-close checks, unresolved event queue, subledger reconciliation, depreciation/FX readiness, source-date policy and logged approval | Reopen only through approved policy and with complete before/after reports; numbering policy remains open. |
| Tax rule activation/export | Tax rule maker | Qualified tax reviewer and designated owner | Current official source, applicability, effective period, calculation tests, sample reconciliation and sign-off; offline export/import only | Disable rule on stale/uncertain source; retain impacted documents for review; do not auto-file. |
| Security alert closure / false positive | Investigator | Independent reviewer; dual approval for severity threshold set by policy | Preserve evidence, alert history and actor identity; no subject of alert can resolve it | Reopen when new evidence appears; confirmed incident follows response procedure. |

For each sensitive operation, acceptance requires a denial case for self-approval and every prohibited role combination, an audit record for successful/failed attempts, and an explicit fallback when the independent approver is unavailable. Break-glass is time-limited, reasoned, independently approved or reviewed, and cannot suppress the immutable audit trail.

## 8. Worked journal examples

All examples are arithmetic illustrations only. Account names/codes, amounts, tax rules and rates must be approved before implementation.

### Example A — Receipt and supplier invoice, excluding unvalidated tax

Assume accepted stock of 10 units at the approved receipt cost of 100 currency units per unit; invoice later agrees. No tax is included in this example.

| Event | Debit | Credit | Amount |
|---|---|---|---:|
| Accepted receipt | Inventory | GR/IR clearing | 1,000 |
| Matched invoice | GR/IR clearing | Supplier AP | 1,000 |

After matching, GR/IR for this source is zero. A receipt without invoice remains an aged, traceable GR/IR item; a duplicate invoice or invoice exceeding accepted quantity is blocked or routed to an independent exception workflow.

### Example B — Partial FIFO issue, return, and late freight

Assume FIFO layers of 5 units at 100 and 5 units at 120; total 10 units and cost 1,100. An issue of 6 units consumes 5 × 100 and 1 × 120, total 620. Four units remain at cost 480. If one issued unit from the second layer is returned, the linked return restores 1 × 120; remaining quantity is 5 and value is 600. A later freight cost of 50 allocated equally across all 10 original units adds 5 per unit. The system must allocate that cost between units still held and units already consumed under the approved cost policy; it must not debit the full 50 to remaining inventory automatically.

This example tests layer allocation and source-linked return. It does not prescribe the allocation basis for a real contract or shipment.

### Example C — Labor absorption reconciliation

Assume actual payroll cost for a defined labor pool is 1,000. A work order has 8 approved hours at a planning rate of 120, or 960 absorbed cost. One coherent **clearing-first** pattern is:

| Event | Debit | Credit | Amount |
|---|---|---|---:|
| Payroll import | Labor-accumulation clearing | Payroll liabilities | 1,000 |
| Work-order absorption | Work-order OPEX or eligible CIP | Labor-accumulation clearing | 960 |
| Period variance allocation | Under-absorbed labor expense | Labor-accumulation clearing | 40 |

The clearing account reconciles to zero for this pool and period. If the business chooses instead to expense payroll first, the absorption credit must offset the same payroll-expense pool (or an approved contra account), and the residual 40 must remain visible as an expense variance. These are alternative policy patterns; they must not both be applied to the same payroll batch. Capitalization of the 960 is conditional on the approved asset/project policy. This example highlights the missing clearing/variance contract in COR-11.

### Example D — Journal reversal

If a posted journal incorrectly debited inventory 500 and credited GR/IR 500, preserve it unchanged. In an authorized open correction period, create a new linked journal debiting GR/IR 500 and crediting inventory 500, with the original journal ID, reason, approval and evidence. If a corrected receipt/invoice should be posted, create a separate new source-linked journal. Do not overwrite the original account, amount, date, actor, sequence or hash.

## 9. Exceptions, reconciliation, and period close

Each accounting flow must define a visible owner and terminal/recovery path for: duplicate, late, partial, rejected, cancelled, corrected, over-tolerance, missing-account, missing-dimension, closed-period, invalid-tax-status, unmatched bank, unmatched receipt, negative stock attempt, failed posting, Outbox retry/dead-letter, and source-record reversal.

Close checks must include, at minimum:

- posted journals balanced from lines, sequence gaps/ordering status once policy is finalized, and unposted drafts/submissions identified;
- AP, AR, GR/IR, inventory, bank, cheque, tax-control, budget-actual, payroll, contractor-retention and asset subledgers reconciled to GL;
- aged unmatched or failed Outbox events investigated and source-to-journal completeness reconciled;
- inventory quantity/value roll-forward rebuilt or verified by valuation method;
- eligible fixed-asset depreciation and period-end monetary-item FX runs complete under approved policies;
- period close/reopen approvals, change log, export files/hashes and source portal/bank references retained;
- any suspense, clearing or rounding account has an owner, age threshold, supporting item list and resolution plan.

Closing a period cannot erase an unposted source event. Policy must choose whether the event is held, queued for a later accounting period, or corrected through an approved adjustment. Outbox retry must not silently post into a different period or bypass closed-period controls.

## 10. Legal, tax, and accounting source-validation register

No Iranian legal/tax/contract rule becomes executable configuration until it has a current authoritative source, an applicability statement, a qualified review and tested examples. A link to a secondary legal website, a prior study, or a remembered percentage is not enough.

### Required register fields

| Field | Requirement |
|---|---|
| Rule ID / title | Stable identifier (for example `TAX-01`); never reuse an ID for a different rule. |
| Rule class | Accounting standard, statute, regulation, annual budget, official circular, contract clause, customer policy, or management estimate. |
| Issuing authority / jurisdiction | Exact authority and affected jurisdiction; identify public/private or other entity applicability where relevant. |
| Primary source | Official URL or publication/document number, exact article/clause/table/page, retrieved copy/hash, and language. If no authoritative source is available, mark `Unverified` and keep automation disabled. |
| Publication and effective dates | Publication/approval date, effective-from/to dates, transition rule, and historical version retained for prior periods. |
| Scope and calculation basis | Entity type, counterparty type, goods/services, contract class, invoice/event type, currency, tax period, and base amount. Record inclusions/exclusions and boundary cases. |
| Interpretation | Plain-language rule plus formula, units, rounding, edge cases, examples, and dependencies. Separate legal text from system interpretation. |
| Configuration and provenance | Reference-data key, approved values, effective interval, rule version, posting/report references, and who loaded/approved it. |
| Review and approval | Named qualified reviewer role, evidence of review, owner disposition, review date, expiry/recheck cadence, and activation approver. |
| Test/reconciliation evidence | Positive, negative, boundary, prior-version and correction scenarios; independently recalculated examples; expected journals/files/reports. |
| Change and incident handling | Supersedes/superseded-by, impacted periods/transactions, recalculation policy, affected-party workflow, rollback/disable process, and incident owner. |

### Initial source-review backlog

The following register rows are **requests for validation**, not assertions of current law:

| Rule family / study references | Review questions before activation | Required source/reviewer |
|---|---|---|
| Iranian accounting standards and reporting framework (`01`, `06`; COR-12) | Which standards and versions apply to each target entity and reporting period? Which reports are statutory, management, or IFRS? | Current official standards issued by the competent Iranian standard setter; qualified accountant. |
| IFRS presentation, inventory, asset, employee benefit, tax, FX and revenue policies (`01`; COR-12) | Effective dates, transition, policy choices, disclosure data and recognition criteria; distinguish IAS 21 from IFRIC 22, IAS 16 from IAS 37, and employee benefits from general provisions. | IFRS Foundation issued standards and licensed current text; qualified reporting accountant. |
| VAT and electronic invoice rules (`01` §3.3; `06` §3; `08` §3.3; COR-13) | Applicable annual rate/category, exemptions/zero-rating, invoice schema and types, credit eligibility, deadlines, correction and export rules by entity/transaction. | Current official legislation, annual budget, tax authority instruction/schema and published effective dates; qualified tax reviewer. |
| Direct tax and tax depreciation (`01` §§3.2–3.3; `08` §3.1; COR-12/13) | Current articles, rate/table versions, deductible/non-deductible amounts, deferred tax and amendment history. Confirm historical or deleted article references before retaining them. | Official current law, amendments and tax-authority instructions; qualified Iranian tax reviewer. |
| Social security and contractor deductions (`01` §3.6; `06` §3; `07` §3.3; COR-11/13) | Contract classification, withholding basis, timely-paid contribution release route, clearance evidence, release approval and whether each rule applies to this entity/contract. | Current Social Security Organization official text/circular/guidance and contract terms; qualified labor/social-insurance reviewer. |
| Payroll, employment benefits, payroll tax and insurance (`01` §3.6; `06` §2; COR-11/12/13) | Integration boundary, employee/employer components, benefits/accrual policy, tax effective period, eligibility and reconciliation to payroll source. | Current official law and standards plus approved payroll source contract; qualified accountant/payroll/tax reviewer. |
| Procurement thresholds, contract variation and tender path (`01` §3.7; `07` §§3.3–4; COR-13/18) | Applicability by ownership/entity type and transaction; annual threshold date; contract cap and exceptions; authority/delegation. | Current official legislation, annual resolution, contract and customer procurement policy; qualified procurement/legal reviewer. |
| Cheques, guarantees, electronic books, document sequence and backdating (`01` §§3.4–3.5; `05` §4; COR-04/13) | Which entities/books are in scope; exact sequence, gaps, cancellation, correction, period reopening, retention, file schema and submission rules. | Current official law, regulation and portal technical documentation; qualified legal/accounting reviewer. |
| Environmental levies, export, currency repatriation, withholding and special industry rules (`01` §§3.3–3.7; `06`; `08` §3.3; COR-13) | Entity/product/transaction scope; current base/rate; exemptions; timing and evidence; annual change. | Current official legislation and agency instruction; qualified tax/legal reviewer. |

For each row, record `Not started`, `Source found`, `Interpretation reviewed`, `Tests approved`, `Owner approved`, `Active`, `Superseded`, or `Rejected`. Only `Active` rules may drive automatic legal calculations; an owner decision does not replace qualified source review.

## 11. Acceptance criteria

The accounting/posting design is ready for baseline approval only when all applicable criteria below have evidence and reviewer disposition:

1. **Policy:** entity scope, chart, dimensions, accounting framework, functional currency, period calendar, costing methods, tax boundary, and CAPEX/OPEX rules are approved or explicitly marked out of scope.
2. **Balanced ledger:** representative journals pass line-level balancing, account/dimension, period, entity, source, actor and approval validation; failed post leaves no partial ledger effect.
3. **Immutable history:** posted header and lines cannot be updated, hard-deleted or soft-deleted; full/partial reversal is a new linked journal; original data and audit evidence remain unchanged.
4. **Idempotency:** duplicate and concurrent source events, worker crash after ledger commit, retry, replay, and dead-letter recovery produce at most one posted result and no silent loss.
5. **AP/AR/treasury:** accepted, partial, disputed, duplicate, corrected, cancelled and paid/unpaid cases reconcile between subledgers, GL, bank/portal evidence and control accounts.
6. **Matching:** full three-way matching is enabled only after PO lines exist; service and exception flows are separately defined; overbilling is blocked under concurrent requests.
7. **Inventory methods:** weighted average, FIFO and specific identification each reproduce quantity and value from source-linked movements, cost layers, issue allocations, returns, landed cost, adjustment, opening balance and partial consumption; method consistency is reviewed.
8. **Cost/project:** payroll actuals, labor absorption, contractor cost, material issues, overhead, project budgets, commitment releases and CIP reconcile without duplicate costs or stranded balances.
9. **FX/rounding:** functional/transaction/presentation currency roles, approved rate provenance, effective period, rounding mode/residual, monetary-item treatment and report translation are specified and tested.
10. **Controls:** maker/checker identities, payment and beneficiary dual control, period reopen, rule changes, inventory adjustments and alert closure deny prohibited combinations and retain evidence.
11. **Legal/tax sources:** every enabled statutory rule has the complete §10 register, qualified reviewer approval, test evidence, effective-dated version and historical behavior. Unvalidated rates/deadlines remain inactive.
12. **Numbering:** no numbering/backdating requirement is represented as finalized until qualified accounting/legal review resolves COR-04 and documents the end-to-end sequence, failed transactions, corrections, periods and export behavior.
13. **Traceability:** each accepted policy and control points to the source-study section, COR ID, disposition, evidence and reviewer. Unresolved CORs remain visible as blockers or open questions; this draft cannot mark them closed.

## 12. Open accounting and control questions

| ID | Question | Current disposition / owner needed | Traceability |
|---|---|---|---|
| AC-01 | Is Finance operational accounting/management control or a complete statutory-book replacement for any target customer? | Open; owner + CFO and legal review. | Charter B-01; COR-13 |
| AC-02 | Which accounting framework and reporting standards apply by customer/entity and effective period, including IFRS 18 transition where applicable? | Open; qualified accounting review. | Charter B-02/B-15; COR-12 |
| AC-03 | Which CoA, dimensions, local account mappings and opening balance rules are approved for the first entity? | Open; CFO/accounting lead. | Charter B-03; `06` candidate chart; COR-09 |
| AC-04 | What are the exact transaction, functional and presentation currencies, rate sources/dates, and monetary/non-monetary item rules? | Open; qualified accounting review. | Charter B-04; COR-09/12 |
| AC-05 | What line/document rounding method, residual threshold, precision and treatment of historical reversals apply? | Open; qualified accounting review. | COR-09 |
| AC-06 | What is the employee payroll source contract and the balancing/variance path for work-order labor absorption? | Open; Finance + HR/payroll + cost accountant. | COR-11/18 |
| AC-07 | What criteria govern revenue recognition, contract assets, credit losses, penalties, back-charges and disputed claims? | Open; contract/accounting review. | COR-11/12/18 |
| AC-08 | Which payment event posts cash for transfers, cheques and bank rejections, and what clearing/in-transit accounts are used? | Open; treasury/accounting policy. | COR-08/18 |
| AC-09 | What are the official sources, scope and effective dates for each Iranian tax, social-security, procurement, cheque and electronic-book rule? | Open; qualified Iranian tax/legal reviewers. | COR-04/13; §10 |
| AC-10 | Are FIFO/specific/weighted average assigned by inventory class, warehouse, entity or another approved policy boundary? | Open; cost accountant; all three methods remain selected for initial scope. | Charter B-09; COR-06 |
| AC-11 | What is the approved policy for late landed cost after issue, no-reference stock return, write-down and count variance? | Open; cost accountant + qualified accounting review. | COR-06 |
| AC-12 | What actors, limits, delegation and emergency procedures constitute the approved DoA/SoD matrix? | Open; owner + Finance + Security/Internal Audit. | Charter B-07/B-08; COR-10 |
| AC-13 | What is the official journal numbering, date ordering, backdating, period-close and correction policy? | Blocked pending qualified review; do not infer. | Owner disposition 5A; COR-04 |
| AC-14 | What company ownership and data migration rules are required before a second legal entity is introduced? | Deferred; complete before multi-company enablement. | Owner disposition 2B; COR-03 |

## 13. Traceability to study and correction register

| This document | Study inputs | Correction-register traceability |
|---|---|---|
| §§2–4 journal invariants, lifecycle and reversal | `05` §§3.2, 4; `06` §2; `09` AUD-09/10 | COR-02, COR-04, COR-05 |
| §3 account/posting matrix | `01` §§2–3; `03` §§2–4; `06` §§1–3; `07` §§3–5; `08` §§3–5 | COR-06–09, COR-11–13, COR-16, COR-18 |
| §5.1 AP/P2P | `03` §§2–4; `05` §§1, 3.3–4; `06` §2; `07` §3.3 | COR-05, COR-07, COR-13, COR-18 |
| §§5.2–5.4 AR, treasury and tax boundary | `01` §3; `07` §3.2; `08` §3.3; `11` tax proposals | COR-08, COR-11, COR-13, COR-14, COR-18 |
| §5.5 inventory valuation | `01` IAS 2; `05` §3.3; `06` §2 | COR-06, COR-07 |
| §§5.6–5.7 costing and budget | `02` §§4, 6–7; `03` §§2–4; `06` §2; `07` §§3.1, 3.3 | COR-10, COR-11, COR-16, COR-18 |
| §§6–8 FX, rounding and examples | `01` §§2–3; `05` §§3.1–3.2; `06` §2; `08` §§3.1–3.3 | COR-09, COR-12, COR-13 |
| §§7, 9 controls and close | `02` §7; `03` §2.2; `05` §4; `07` §4 | COR-02, COR-04, COR-05, COR-08, COR-10, COR-18 |
| §10 source validation register | `01` §§3–4; `06` §3; `07` §§3–4; `08` §3.3 | COR-04, COR-12, COR-13 |
| §§11–12 acceptance and open questions | All study docs `01`–`12`; owner dispositions in COR register | COR-01 through COR-18, as referenced above |

## 14. Reference sources and limitations

- Finance study and review documents in the input list above are design inputs, not authority to treat every proposed rule as approved or current.
- IFRS Foundation, IAS 2 Inventories: https://www.ifrs.org/issued-standards/list-of-standards/ias-2-inventories/ — method criteria and consistency require framework applicability review.
- IFRS Foundation, IAS 16 Property, Plant and Equipment: https://www.ifrs.org/issued-standards/list-of-standards/ias-16-property-plant-and-equipment/ — capitalization, major inspections and component derecognition require policy application.
- IFRS Foundation, IAS 19 Employee Benefits: https://www.ifrs.org/issued-standards/list-of-standards/ias-19-employee-benefits/ — employee-benefit accounting is not generalized as an IAS 37 provision.
- IFRS Foundation, IAS 21 The Effects of Changes in Foreign Exchange Rates: https://www.ifrs.org/issued-standards/list-of-standards/ias-21-the-effects-of-changes-in-foreign-exchange-rates/.
- IFRS Foundation, IFRIC 22 Foreign Currency Transactions and Advance Consideration: https://www.ifrs.org/issued-standards/list-of-standards/ifric-22-foreign-currency-transactions-and-advance-consideration/.
- IFRS Foundation, IAS 37 Provisions, Contingent Liabilities and Contingent Assets: https://www.ifrs.org/issued-standards/list-of-standards/ias-37-provisions-contingent-liabilities-and-contingent-assets/.
- IFRS Foundation, IFRS 18 Presentation and Disclosure in Financial Statements: https://www.ifrs.org/issued-standards/list-of-standards/ifrs-18-presentation-and-disclosure-in-financial-statements/ — effective-date and applicability review required.

This document does not certify Iranian legal, tax, social-security, procurement, banking, or electronic-book compliance. Secondary reproductions and historical design notes are insufficient to activate such rules. The source register and qualified review in §10 are mandatory gates. No code, database, configuration, Jira, or original Finance study document is changed by this accounting contract.
