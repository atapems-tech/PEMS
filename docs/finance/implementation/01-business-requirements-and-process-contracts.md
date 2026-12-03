# PEMS Finance — Business Requirements and Process Contracts

**Status:** Draft for owner and qualified finance review. This document does not approve implementation or change the original study baseline.  
**Version:** 0.1  
**Review date:** 2026-12-01  
**Scope:** Business behavior, process boundaries, states, exceptions, and acceptance criteria for a first Finance release and its later capabilities.  
**Language:** English, following the PEMS documentation convention.

## 1. Purpose and authority

This document turns the Finance study pack into reviewable business process contracts. It is an implementation input, not a technical schema, legal opinion, or authorization to begin a Jira work block.

The consolidated correction register (`12-consolidated-review-and-correction-register.md`) and its owner dispositions govern conflicts with earlier study documents. In particular, this draft uses the following selected directions:

1. **Strict offline exchange:** tax, bank, and other external services use controlled export/import files. The Finance product has no outbound connector in this baseline.
2. **Single-entity launch:** the initial release operates for one legal entity. Multi-company isolation and intercompany processing are deferred; the first release must not claim to support them.
3. **Inventory costing from the start:** Weighted Average, FIFO, and Specific Identification are in scope. Their methods must be supported by method-appropriate layers and allocations.
4. **Full three-way match is gated:** PO-line data and ownership must be complete before full PO-line/receipt-line/invoice-line matching is enabled.
5. **Numbering and backdating remain open:** no final rule for official numbering, backdating, or “no gaps” is assumed until qualified accounting/legal review is recorded.

The Finance design remains **draft** until the owner dispositions, correction register, and qualified source reviews have been reconciled into a versioned baseline. Estimates and targets in the study pack are hypotheses unless a measured baseline and acceptance method are supplied.

## 2. Scope and release boundaries

### 2.1 Initial release boundary

The initial release is a single-entity Finance capability that can maintain a chart of accounts, fiscal periods, journals, AP records, and auditable links to procurement and inventory. It must not expose company switching, intercompany accounting, or cross-company reports as supported behavior.

The initial release may provide manual or controlled-file entry where an upstream process is not yet integrated, but each such path must identify its source, actor, evidence, reconciliation, and duplicate-prevention rule. A manual workaround must not be presented as an automated integration.

### 2.2 Capability sequence and gates

| Delivery gate | Capability boundary | Required dependency / exit condition |
|---|---|---|
| **Foundation** | Single-entity ledger, accounting periods, draft and posted journal lifecycle, opening-balance/cutover contract, role and audit controls | Numbering/backdating policy approved; actual PEMS identity, audit, permission, workflow, and definition capabilities inventoried; journal immutability and idempotency contracts accepted |
| **P2P goods** | Budget reservation, PO, receipt, inventory valuation, AP invoice, match, posting, payment settlement | Procurement PO lines exist and are complete; receipt-line links and source ownership are enforced; selected valuation methods are modeled; full match tests pass for partial, return, and retry cases |
| **Treasury and IPC** | Vendor bank verification, payment orders, bank statement import/reconciliation, contractor progress bills and retention releases | Qualified legal/accounting rules are sourced and effective-dated; approval paths and actor separation are approved |
| **Assets, costing, AR and payroll exchange** | CIP and fixed assets, Work Order costing, customer receivables, payroll summary import, FX processing | Asset/project/maintenance source ownership is agreed; tax/reporting policy review is complete; AR customer ownership and payroll import contract are approved |
| **Management controls and reporting** | Executive reports, control alerts, anomaly review, auditor read-only access | Source calculations reconcile to ledgers; alert evidence, false-positive handling, scope filters, and access audit are defined |

The names above are capability gates for this specification. They do not replace the PEMS Jira sprint or milestone vocabulary.

## 3. Actors and proposed source-of-truth boundaries

The following is a **proposed ownership contract for review**, based on the module boundaries already named in the Finance study. It does not claim that the current code already enforces these boundaries.

| Record / decision | Proposed authoritative owner | Finance responsibility |
|---|---|---|
| Vendor identity and procurement profile | Shared master data / procurement | Reference vendor identity; own Finance-specific verified bank instruction, payment eligibility, AP subledger, and change audit |
| Purchase request, PO, PO lines, contract, variation order | Procurement | Consume approved revisions; reserve/release budget; match and account for eligible events |
| Physical receipt, inspection, stock quantity, store issue/return | Inventory | Consume immutable source event; value stock and create/reconcile accounting effects |
| Project, WBS, AFE, engineering progress, work order, asset tag | Projects, engineering, maintenance, and assets respectively | Reference stable source identifiers; account for approved cost, CIP, and asset events without duplicating operational ownership |
| Chart of accounts, journals, AP/AR subledgers, budget ledger, treasury, tax-rule versions | Finance | Own financial records, accounting policy configuration, period controls, settlement, and financial reports |
| Payroll employee and payroll calculation | HR/payroll source | Import a balanced, approved payroll summary or controlled detail; reconcile totals and post the Finance entry |
| Customer master | **Open:** existing PEMS owner or Finance | Do not create a second customer master until the owner and shared identity contract are decided |
| External tax/bank exchange files | Finance owns preparation/import; designated operator submits/receives externally | Preserve file hash, period, sequence/range, operator, external receipt/reference, import result, and reconciliation |

Every financial reference must resolve to one authoritative source record and an approved status. A polymorphic `(SourceModule, SourceDocumentType, SourceDocumentId)` reference alone is not proof of ownership, existence, or company scope. Until multi-company is introduced, enforce that the source belongs to the single configured legal entity. Before multi-company work, define and test company ownership for each source and dependent record.

## 4. Cross-cutting process contract

All flows below must use these common rules:

1. **One source event, one accounting result.** Each financial posting has a stable event identity. Creation of the posting result and claim of the event must be atomic or protected by an equivalent uniqueness and concurrency invariant. A retried, replayed, or concurrently delivered event returns the existing result; it never creates another journal.
2. **Accounting approval is not operational approval.** Procurement, receiving, engineering, and quality approvals establish source facts. Finance posting still validates period, account mapping, dimensions, amount, and balancing rules.
3. **Drafts are correctable; posted journals are immutable.** A posted journal is not updated, deleted, or soft-deleted. Correction uses a linked reversal/correction journal with an approved reason and period policy.
4. **No silent state changes.** Every transition records actor identity, timestamp, source/version, reason where applicable, and before/after status. Failed attempts at sensitive transitions are auditable where the security policy requires it.
5. **Explicit period outcome.** If the target period is closed, submitted, or otherwise unavailable, the event is held for authorized resolution. Background retries cannot choose another period, backdate, or post around the period control.
6. **Approved policy versions.** Tax rates, legal thresholds, deductions, tolerances, valuation policies, and approval limits are effective-dated, sourced, and reviewed. Historical transactions use the policy version applicable to their policy date; changing a current rule cannot silently recalculate a posted transaction.
7. **No amount loss from display conversion.** Stored currency, original amount, base amount, applied rate, rate date/source, precision, and rounding adjustment are auditable. Displaying Rial/Toman does not alter stored values.
8. **Offline exchange is controlled.** Export/import produces a reviewable file and preserves file identity/hash, period, source records, row-level errors, accepted/rejected counts, external reference, and reconciliation state. Re-importing the same file is idempotent.
9. **Human approval controls remain authoritative.** AI/OCR, anomaly scores, and automated recommendations may populate a draft or alert. They cannot approve, post, release, or pay a transaction.
10. **One accountable outcome per path.** A workflow path names exactly one Accountable owner. A veto/verification role has an explicit blocking or non-blocking outcome. R/A on a role matrix does not prove separation of individual users; actor eligibility is enforced using stable user identities, effective grants, and delegation.

## 5. Process contracts

### 5.1 Budget request and reservation

**Purpose:** reserve available budget before procurement commits the organization.

**Trigger:** an approved request for goods, services, work, or project expenditure enters the budget-controlled stage.

**Primary owner:** requesting department / project owner for need and coding; Finance owns budget policy and balance; procurement owns buying stages.

**States:** `Draft -> Submitted -> BudgetChecked -> Reserved` or `Warning/ExceptionPending` or `Rejected`; reservation later becomes `Committed`, `PartiallyReleased`, `Released`, or `Consumed/Actual` as source events occur.

**Normal flow:**

1. Validate fiscal year, budget line, account/dimension eligibility, requester authority, and request amount/currency.
2. Reserve the requested estimate as a pre-encumbrance using a concurrency-safe conditional update. Return the balance and policy version used.
3. On PO/contract approval, atomically convert the covered reservation to commitment. Any amount difference is separately reserved or released.
4. On approved invoice, receipt/accrual, or IPC posting, record actuals under the approved accounting policy and reduce the related open commitment only by the matched amount.
5. On rejection, cancellation, quantity reduction, or expiry, release only the unused amount with a reason and a reference to the source change.

**Exceptions:** insufficient budget follows the configured `HardBlock`, `Warn`, or `TrackOnly` mode. A warning/override requires a named authority, reason, expiry if temporary, and audit record. Duplicate source events do not reserve twice. Partial PO, invoice, or cancellation changes only their corresponding remaining balances. Closed periods or missing policy versions hold the transaction; they do not silently select another budget year.

**Acceptance criteria:**

- Concurrent requests cannot over-reserve a `HardBlock` line.
- Each budget transaction is append-only and references a source event identity; reversal/release does not erase the original transaction.
- Pre-encumbrance, commitment, actual, and release reconcile to the remaining available balance for full, partial, amended, cancelled, and retried cases.
- Changing a PO/contract amount records the delta and preserves the prior approved amount and approvals.
- Budget approval and source-operation approval are separately attributable.

**Traceability:** docs 01 §2.3; 02 §4.2; 03 §§3.2, 4; 07 §§3.1, 4–5; COR-10, COR-18; Jira SCRUM-252 and SCRUM-231 (see §8).

### 5.2 P2P goods: request to receipt and invoice

**Purpose:** create an auditable connection among approved need, procurement commitment, physical receipt, inventory valuation, supplier invoice, and AP balance.

**Full-match gate:** full three-way matching is unavailable until PO lines, receipt-line links, company/source ownership, and quantities are complete. Before that gate, any interim invoice entry is explicitly a controlled exception/manual path, not “full three-way match”; it cannot claim line-level PO/receipt assurance.

**States:** `RequestApproved -> BudgetReserved -> POApproved -> ReceiptPartiallyAccepted/ReceiptAccepted -> InvoiceDraft -> MatchPending/Matched/Exception -> FinanceApproved -> Posted -> PartiallySettled/Settled`. Source cancellation/return uses linked events; no terminal posted record is erased.

**Normal flow:**

1. Procurement creates and approves PO lines with vendor, item/service classification, quantity, unit, price, currency, delivery terms, tax treatment reference, and revision history.
2. Budget reservation converts to PO/contract commitment at the approved commercial amount.
3. Inventory records received quantities by receipt line and accepted/rejected/inspection disposition. A receipt event is published once with stable source identity.
4. Finance values accepted stock using the selected method: Weighted Average, FIFO, or Specific Identification. Cost layers and issue allocations preserve the source receipt and any landed-cost allocations.
5. AP captures a supplier invoice as a draft. It references vendor, PO/contract, invoice lines, receipt/service acceptance evidence, currency, tax fields, due date, and any original invoice for corrections.
6. Match checks approved PO line, accepted receipt/service evidence, invoice line, remaining billable quantity/value, price/tax/currency tolerances, duplicates, and applicable budget/period status.
7. A matched invoice enters financial approval and posting. Posting creates a balanced AP journal and closes/updates the relevant GR/IR or expense/inventory amount under the approved posting rule.

**Required exception routes:**

- **Partial receipt or invoice:** match only remaining accepted quantities and values; preserve open quantities and GR/IR balance.
- **Service invoice:** use approved service acceptance or milestone evidence; do not require a stock receipt. It is a distinct match profile.
- **Return/rejection:** reverse or reduce receipt/inventory value through a linked return event; update billable balance and any related invoice/credit note without deleting prior events.
- **Price, quantity, currency, or tax variance:** block or warn according to approved, sourced tolerance; route to procurement and Finance for an explicit override or correction.
- **Duplicate invoice:** detect within the approved vendor/entity key and show the matching record; do not auto-merge different legal invoices solely on matching amount/date.
- **Credit/debit note or cancellation:** link to the original invoice, preserve the original, recalculate open AP and tax reconciliation, and post a correction/reversal.
- **Landed costs:** allocate eligible freight, insurance, customs, and handling to receipt cost layers using the approved allocation basis. Amounts attributable to already-consumed stock are separately recognized; do not retroactively alter posted journal lines.
- **Missing rule, closed period, dead-letter event, or inconsistent source:** hold in a visible reconciliation queue with reason, owner, retry/reprocess action, and duplicate-safe behavior.

**Acceptance criteria:**

- No invoice line can exceed the remaining accepted receipt/PO-line quantity or approved amount except through an authorized, evidenced exception.
- Weighted Average, FIFO, and Specific Identification can reproduce quantity and value from opening balances, receipts, partial issues, returns, landed costs, and adjustments.
- Concurrent invoice/match operations cannot overbill the same accepted receipt line.
- Reprocessing any source event or export/import file creates no duplicate valuation movement, journal, AP balance, or settlement.
- Match evidence shows each source line and the precise tolerance/version applied.
- The process handles goods, services, partials, rejected receipts, returns, corrections, and unmatched/late invoices with a traceable state and owner.

**Traceability:** docs 01 §2.1, §2.3; 02 §4; 03 §§2.1, 3.1–3.3, 4; 05 §§1, 3.2–3.3, 4; 06 §2 events 1–5 and 12; 12 COR-05–07, COR-18; Jira SCRUM-252 depends on SCRUM-90 and is related to SCRUM-217.

### 5.3 Vendor bank instruction and payment

**Purpose:** pay an approved open liability to the intended beneficiary with dual control and traceable settlement.

**States:** bank instruction `Proposed -> FinanceReview -> SecurityReview -> Active` or `Rejected/Suspended`; payment `Draft -> Submitted -> Approved -> Exported/Issued -> Settled` or `Rejected/Cancelled/ExceptionPending`.

**Normal flow:**

1. A requester proposes a vendor bank instruction. Finance and security review the evidence through distinct actors; the proposer cannot approve either step.
2. An authorized payment request references an eligible posted AP/IPC liability and the exact active bank instruction.
3. Treasury creates a payment order for a bounded amount and allocation. Approval checks open balance, vendor, beneficiary, currency, funding bank account, budget/cash controls, approval tier, and actor separation.
4. After approval, an offline bank file is generated. The file is reviewed and submitted by an authorized operator outside PEMS.
5. The bank result/statement is imported with file hash and external reference; it is matched to the exact order. A successful settlement posts once; rejected/partial results remain reconcilable and retryable without duplicate payment.

**Exceptions:** urgent or out-of-queue payment requires a reason, independent approval, applicable limit, security visibility, and a distinct alert. Bank instruction changes after approval invalidate or require reapproval of an unexecuted order. A bank statement row matched to one payment cannot settle another order. Unmatched statement rows remain open; manual match records user, reason, and evidence.

**Acceptance criteria:**

- Enforced relation proves the selected bank instruction is active and belongs to the same vendor and single entity as the payment order.
- Eligibility is revalidated at file export/execution; the approval records the exact beneficiary instruction/version used.
- Bank-detail approval requires independent review and cannot be self-approved. The proposed two-reviewer or proposer-plus-two-reviewer model remains open under B-07/B-08; no actor count is normative until owner disposition. The payment creator/requester cannot approve the payment.
- Re-import of a bank file or repeated bank event cannot settle twice.
- Partial/rejected payment results update only the allocated open amounts; the remainder remains payable.
- Every urgent, manual, or overridden action includes evidence and an independent reviewer.

**Traceability:** docs 02 §§5, 7; 03 §§2.1, 3.4; 07 §§3.2, 4–5; 12 COR-08, COR-10, COR-14; Jira SCRUM-252; shared vendor identity relates to SCRUM-217.

### 5.4 Contractor progress bill (IPC), deductions, and release

**Purpose:** convert verified contractual progress into a correctly calculated, approved, payable, and auditable liability.

**States:** `Draft -> TechnicalReview -> ContractReview -> FinanceCalculation -> ExceptionReview/Approved -> Posted -> PartiallyPaid/Paid -> RetentionReleasePending -> Released`. Rejected/revised bills remain linked to prior versions; posted entries are corrected through linked journal actions.

**Normal flow:**

1. Engineering or the contractor submits a progress bill linked to the active contract, revision, project/WBS, period, BoQ lines, and evidence of measured progress.
2. Engineering confirms quantities/progress and any required discipline sign-offs. Procurement confirms contract ceiling, approved variations, new work, escalation, and prior cumulative billings.
3. Finance calculates gross work, tax components, advance recovery, retention, social-security holdback, withholding, penalties/back-charges (if recognized), and net payable using effective-dated rules applicable to the contract and bill period.
4. Finance review verifies calculation provenance, account mapping, VAT evidence, funding/payment eligibility, and accounting classification (OPEX/CIP).
5. Authorized approval posts the balanced journal and creates the payable/retention subledger balances. Payment allocates to this exact liability.
6. Retention and Article 38 amounts remain separately trackable. Release requires its documented trigger, required certificate/evidence or qualified alternative route, independent approval, and a linked settlement/posting.

**Exceptions:** disputed quantity or price returns to technical/contract review; changed BoQ or contract limit requires an approved variation before recalculation; invalid/missing tax policy or certificate blocks the affected calculation/release; partial payment or release leaves an open balance; correction produces a new version and journal, not an overwrite. Penalty and back-charge recognition remain disabled until policy defines enforceability, dispute state, evidence, and recognition timing.

**Acceptance criteria:**

- Each bill can be recomputed from approved lines, rule version, deductions, and prior cumulative bill history.
- No bill exceeds the approved contract/variation bounds unless the legally reviewed rule and an authorized exception explicitly allow it.
- Technical acceptance, procurement check, financial calculation, and payment approval are separately attributable; no single actor can satisfy conflicting duties.
- Advance, retention, insurance, tax, VAT, penalty, and back-charge balances reconcile from gross bill to net payable and each release.
- No statutory percentage, threshold, or release rule is enabled without an official-source reference, effective dates, applicability, qualified review, and test cases.
- Disputed amounts and pending certificates block only the relevant payment/release scope and remain visible for follow-up.

**Traceability:** docs 01 §§3.2, 3.6–3.7; 02 §§6.2, 7; 03 §§2.2, 3.3; 06 §§2–3; 07 §§1, 3.3–5; 12 COR-10–13, COR-16, COR-18; Jira SCRUM-252 and SCRUM-251 (engineering/project process boundary).

### 5.5 Inventory issue/return and costing

**Purpose:** preserve the connection between physical quantity, inventory valuation, operational consumption, and financial postings.

**Normal flow:** an approved store issue/return is an inventory-owned event. Finance receives it once, calculates the valuation movement according to the item policy, allocates cost to the authorized work order/project/cost center, and creates the accounting result. The inventory record remains authoritative for quantity; the Finance valuation subledger remains authoritative for financial value and reconciliation to the GL.

**Exceptions:** negative stock is rejected unless a separately approved policy and accounting treatment exist. A return references the originating issue or an approved return basis. Cost adjustments to prior periods follow the unresolved period policy and never mutate posted journal lines. Missing work-order/project mapping holds the cost assignment for resolution rather than dropping the cost.

**Acceptance criteria:**

- Each movement has a unique source-event identity and reconciles quantity and value across inventory, valuation subledger, and GL.
- The three selected costing methods preserve layers/allocations and apply consistently to inventory of similar nature and use.
- Returns, partial issues, landed costs, stock adjustments, and opening balances have deterministic method-specific outcomes.
- The same movement cannot create duplicate cost entries or journals under concurrent processing/retry.

**Traceability:** docs 01 §2.1; 03 §§2.3, 3.1, 4; 05 §3.3; 06 §2 events 3–5, 12; 12 COR-05, COR-06, COR-18; Jira SCRUM-252.

### 5.6 Project cost, CIP, fixed assets, and Work Order costing

**Purpose:** capture approved material, labor, and contractor cost; distinguish operational expense from capitalizable project cost; carry approved CIP into an asset record when ready for use.

**Normal flow:**

1. Project/engineering owns WBS/AFE, technical progress, commissioning evidence, and asset identity; maintenance owns work-order operations; inventory owns physical issues; Finance owns cost classification and postings.
2. Finance collects each approved source cost once and links it to Work Order, project/WBS, asset, cost center, and source event as applicable.
3. Capitalization decisions use an approved, effective-dated policy and required evidence. Until approved for use, capitalizable costs remain in CIP. On commissioning approval, Finance transfers the supported balance into the fixed-asset book and starts the applicable depreciation process.
4. Repairs that do not meet approved capitalization policy remain OPEX. Component replacement, major inspections, impairment, transfer, partial disposal, and asset retirement each require an explicit event, evidence, approval, posting, and correction route.

**Labor contract:** payroll is the source of actual payroll cost. Standard labor rates may support estimates or allocation, but cannot create extra cost. Any labor absorption must specify the source cost pool, rate-effective period, credit/clearing account, variance treatment, and reconciliation so payroll expense is not duplicated or left in an unexplained clearing balance.

**Acceptance criteria:**

- Every cost entry has one operational source, one valuation basis, and at most one GL posting.
- Capitalization/expense classification is supported by policy version, approver, engineering evidence, and linked WBS/asset/work order.
- CIP balance and transfer to asset reconcile; useful life, component structure, depreciation book, and in-service date are explicit.
- Labor absorption reconciles to payroll costs and leaves no unexplained clearing balance.
- Asset disposal/replacement does not automatically derecognize a component until the replaced component and carrying amount are evidenced and policy permits it.

**Traceability:** docs 01 §§2.1, 2.3; 02 §6; 03 §§2.3, 3.5, 4; 06 §2 events 5, 8–9, 14; 08 §§3.1–3.2; 12 COR-11, COR-16; Jira SCRUM-231 and SCRUM-251; shared master data relates to SCRUM-217.

### 5.7 AR, customer billing, and collection

**Purpose:** create a traceable receivable from an approved delivery or service event, apply correction/return documents, and settle collections.

**Status:** business scope is identified in the Finance study, but the complete AR source event, customer-master owner, revenue-recognition policy, and acceptance scenarios are still open. Therefore this contract is a minimum draft and must not be treated as an approved sales process.

**Proposed states:** `Draft -> SourceValidated -> TaxReview/ExportReady -> Approved -> Posted -> PartiallyCollected/Collected`; correction, cancellation, or sales return is a linked document with separate approval and posting.

**Minimum acceptance criteria before AR is baselined:**

- Owner of customer identity and authoritative delivery/service event is named.
- Invoice eligibility is checked against contract, delivery/performance evidence, period, currency, price, tax rule version, and applicable revenue-recognition policy.
- Credit note, correction, cancellation, sales return, partial collection, dispute, write-off, and refund each have a linked state and journal path.
- Offline tax-file export/import is repeatable and records payload hash, response, rejection details, and reconciliation.
- Aging is derived from open receivable allocations, not invoice status labels alone.
- No receivable is recognized solely because an export file was generated.

**Traceability:** docs 01 §§2.1 and 3.3; 02 §§3.2–3.3; 03 §§1, 3.3; 04 D2/D4; 08 §§1, 3.3; 12 COR-14, COR-18; current Jira references do not establish complete AR acceptance (see §8).

### 5.8 Payroll summary import

**Purpose:** record approved payroll totals in Finance before any native Payroll module is available, without making Finance the source of employee payroll calculations.

**Proposed states:** `FileReceived -> Validated -> ReconciliationPending/Accepted -> Approved -> Posted`; rejected/duplicate files remain auditable and cannot post.

**Minimum import contract:** legal entity (single-entity in first release), payroll period, source file ID/hash, source system/version, currency, control totals, debit/credit totals, cost-center/account allocation, payroll liabilities, deductions, tax/insurance totals, run identifier, approver, and correction/reversal reference. Employee-level details are excluded unless separately approved for a defined need and access policy.

**Acceptance criteria:**

- Import rejects wrong entity/period, duplicate run/file, unbalanced totals, unknown accounts/cost centers, and unsupported currency.
- Accepted summary ties to source payroll control totals and produces a balanced, idempotent journal.
- Corrections/re-runs are linked and do not overwrite a posted payroll journal.
- Permissions and audit prevent users without payroll access from seeing sensitive details.
- Payroll accruals and labor absorption use a defined accounting policy and reconcile without duplicate wages or stranded balances.

**Traceability:** docs 01 §3.6; 04 D1; 06 §2 events 11, 13–14; 12 COR-11; Jira SCRUM-250 (HR/payroll ownership boundary).

## 6. State, exception, and recovery contract

| Condition | Required system outcome | Business owner |
|---|---|---|
| Duplicate event/file or concurrent retry | Return existing result; retain attempt audit; no second posting | Finance operations / platform operations |
| Missing source mapping or posting rule | Hold with actionable error; no default account or silent skip | Finance policy owner |
| Closed or submitted period | Hold for authorized, policy-based resolution; never auto-backdate or choose a new period | Controller / qualified accounting policy owner |
| Source canceled/revised after downstream use | Create linked reversal/delta and route approvals; preserve original history | Owning source module plus Finance |
| Out-of-tolerance match | Block or route to approved exception; capture exact variance and override authority | Procurement + Finance |
| Invalid/expired legal rule version | Block affected tax/contract calculation or export; show source/version gap | Finance tax owner |
| Bank export rejected or partially paid | Keep order/open balance reconcilable; import status and allocate only confirmed amounts | Treasury |
| Dead-lettered accounting event | Visible queue, error category, retry limits, safe replay, and final reconciliation; no user-created duplicate workaround | Finance operations |
| SoD conflict or expired delegation | Deny transition; log attempt; route to independent eligible actor | Control owner / security |
| False-positive alert | Keep evidence; require reviewer disposition and reason; never erase alert | Security / internal control |

## 7. Internal control and RACI requirements

Before a workflow is approved, its process contract must name: (a) requester/source actor, (b) technical/operational approver where relevant, (c) Finance checker/poster, (d) payment/release approver, (e) security verifier/veto scope, and (f) independent auditor/read-only access.

Minimum distinct-actor controls:

- Vendor bank change: proposer, Finance approver, and Security approver are distinct actors.
- Journal: creator/submittor and poster are distinct; posted record can only be corrected by linked reversal/correction.
- Invoice/IPC: source or technical approver cannot alone approve financial posting and payment.
- Payment: requester/creator cannot approve; beneficiary and source account are revalidated at execution/export.
- Period reopen, manual posting-rule change, critical alert clearance, and retention release require maker-checker and explicit reason. Reopen/numbering behavior remains constrained by §1 and COR-04.
- Break-glass is not a bypass: it requires reason, narrow scope, expiry, independent retrospective review, and immutable audit.

Every RACI row has one `A` for the actual execution path. If approval changes by threshold, the paths are separate and have their own single `A`. `V` is defined per rule as either a blocking verification or a non-blocking observer; it cannot be left undefined.

## 8. Jira and plan traceability

Status snapshot checked on 2026-12-01. It is reference context, not a Jira update or claim of current implementation readiness.

| Jira item | Snapshot / relationship | Process-contract coverage |
|---|---|---|
| [SCRUM-252](https://atapems.atlassian.net/browse/SCRUM-252), plan #233 | To Do, unassigned, M6; broad finance/procurement/warehouse scope; depends on SCRUM-90 | Main P2P and cost-accounting trace. Existing “purchase-to-payment-record” acceptance is broader/less precise than the flows above; this document does not change it. |
| [SCRUM-90](https://atapems.atlassian.net/browse/SCRUM-90), plan #69 | To Do; workflow version governance; depends on SCRUM-67 | Finance workflow definitions must follow published-version and in-flight-instance governance before operational approval. |
| [SCRUM-217](https://atapems.atlassian.net/browse/SCRUM-217), plan #198 | To Do, unassigned; shared master data across CMMS, procurement, Finance, and projects; depends on SCRUM-22 | Vendor, cost code, project, asset, and source identity boundaries. |
| [SCRUM-231](https://atapems.atlassian.net/browse/SCRUM-231), plan #212 | To Do, unassigned; cost/budget/schedule links; depends on SCRUM-217 | Project budget, WBS/AFE, and change-impact linkages. |
| [SCRUM-250](https://atapems.atlassian.net/browse/SCRUM-250), plan #231 | To Do, unassigned; HR and employee services | HR/payroll master and payroll-import boundary. |
| [SCRUM-251](https://atapems.atlassian.net/browse/SCRUM-251), plan #232 | To Do, unassigned; project control and dynamic operational processes | Engineering progress, variations, work orders, and technical acceptance boundary. |

The plan row [0233.md](../../../plan/rows/0233.md) and Jira SCRUM-252 remain unchanged. No issue was claimed, created, or edited for this specification. After owner review, the Finance scope should be reconciled with the relevant plan rows and Jira descriptions using the normal PEMS workflow; do not treat this draft as a substitute for that step.

## 9. Traceability to study pack and correction register

| Requirement area | Study pack references | Correction register |
|---|---|---|
| Reporting principles, inventory, asset, currency, controls, Iran policy | `01-standards-global-and-iran.md` | COR-04, COR-06, COR-12, COR-13, COR-14, COR-16 |
| Stakeholders, P2P, SoD, project/maintenance duties | `02-stakeholder-perspectives.md` | COR-10, COR-18 |
| Module boundaries, process maps, source references | `03-functional-scope-and-modules.md` | COR-03, COR-05, COR-07, COR-08, COR-09, COR-18 |
| Platform and delivery boundaries; D1–D5 | `04-pems-architecture-and-roadmap.md` | COR-03, COR-14, COR-15 |
| Ledger/AP data and event contract | `05-phase1-technical-design.md` | COR-02, COR-04, COR-05, COR-06, COR-07, COR-09 |
| Chart of accounts and accounting examples | `06-iran-coa-posting-rules-and-deductions.md` | COR-11, COR-12, COR-13 |
| Budget, treasury, payments, IPC | `07-phase2-technical-design.md` | COR-08, COR-10, COR-11, COR-13, COR-18 |
| Assets, costing, AR, tax exchange, alerts | `08-phase3-phase4-technical-design.md` | COR-11–18 |
| Earlier audit findings and dispositions | `09-finance-studies-audit.md`; `10-taskforce-review-report.md` | COR-01 reconciles closure evidence; do not rely on summary scores/status alone |
| Enhancement proposals | `11-taskforce-upgrade-proposals.md` | COR-17; proposals remain proposals until prioritized |
| Consolidated findings and owner choices | `12-consolidated-review-and-correction-register.md` | COR-01–18; controlling dispositions listed in §1 |

## 10. Assumptions and open decisions

The following remain explicit review items; this draft does not decide them:

1. **Official numbering and backdating:** qualified accounting/legal review must decide sequence scope, dates, gaps/voids, rollback, correction, period close, and electronic-book behavior before any official-number acceptance criterion is finalized.
2. **Single-entity launch mechanics:** identify the one entity and migration/cutover contract; determine how the schema evolves to multi-company without claiming the deferred behavior.
3. **Customer master and revenue source:** identify authoritative customer, delivery/performance evidence, contract, credit, revenue recognition, and AR correction ownership.
4. **Legal/tax policy register:** validate each executable rule against current authoritative sources, applicability, effective dates, and qualified review; examples and rates in study docs are not implementation constants.
5. **PO line readiness:** confirm the upstream Jira/plan dependency and acceptance criteria for PO lines, source company ownership, and partial/return/multiple-invoice relationships.
6. **Workflow capability:** confirm published version governance, maker-checker, delegation expiry, and emergency path in actual PEMS capabilities before relying on named engines.
7. **Payroll interface:** approve source file contract, whether detail is ever needed, period controls, privacy permissions, and accrual/labor-costing policy.
8. **Posting policy:** approve source event, posting-rule, currency, rounding, closed-period, reversal, and reconciliation behavior per transaction class.
9. **D1–D6 and document status:** document 12 notes dispositions and advises the original documents remain unchanged until baseline reconciliation; verify which decisions are current and which earlier statements are superseded before calling any design frozen.

## 11. Completion criteria for this specification

This draft is ready to be reviewed when:

- Owner-reviewed scope and all open decisions in §10 have explicit dispositions or are clearly blocked from the affected capability.
- Every in-scope process has a named source of truth, triggering event, states, approvals, accounting outcome, exceptions, reversal/correction, and reconciliation.
- Acceptance cases cover normal, partial, duplicate, rejected, cancelled, corrected, late, concurrent, and retry outcomes where applicable.
- Legal/tax rules used by posting or export trace to current authoritative sources and qualified review; unresolved rules remain disabled or manual-review-only.
- Data-owner and Jira/plan dependencies are accurate at implementation start; the relevant issue is then re-audited and handled under `AGENTS.md`.
- The implementation plan inventories existing PEMS capabilities and follows the definition-only and reuse-before-create rules.

## 12. Change control

Changes to this draft should update the affected process contract and its traceability row together. Owner decisions are recorded as decisions with date and evidence; proposals remain labeled as proposals. Changes to implementation scope must be reconciled with Jira and the plan before the associated work block starts.
