# PEMS Finance — QA, Cutover, and Operations Plan

**Status:** Proposed acceptance and operations plan; not an implementation approval or legal/accounting sign-off.  
**Scope:** Finance study documents `01`–`12`, including the correction register in `12-consolidated-review-and-correction-register.md`.  
**Use:** Convert the approved Finance design into testable release gates, rehearsed cutover procedures, and operational controls.  
**Important:** No Finance implementation exists by implication of this plan. Proposed test families below are acceptance requirements, not claims that tests already exist or passed.

## 1. Purpose and release principle

This plan defines the evidence required before a Finance capability can be accepted, loaded with opening data, or released. Accounting correctness, security, integration reliability, reconciliation, and operational recovery are release conditions; a green UI or unit-test run alone is insufficient.

The design pack contains material unresolved decisions and unsupported legal/accounting assertions. A test must not turn an unverified rule into a product fact. Where a rule depends on an authoritative source or qualified professional decision, the affected capability remains blocked until its source, effective dates, calculation basis, and approval are recorded in the legal/accounting rule register required by `COR-13`.

This is a plan only. No tests, builds, migrations, imports, external connections, Jira updates, or changes to the source Finance design are authorized by this document.

## 2. Scope choices and required acceptance scenarios

The following dispositions are recorded in document 12. Reconfirm them at baseline freeze; do not silently revert to conflicting D3/D4 text in document 04 or the README.

| Decision | Recorded direction | Acceptance scenario | Release boundary |
|---|---|---|---|
| Initial legal-entity scope (`COR-03`) | Launch with one legal entity; defer multi-company. | Seed one entity and verify every Finance transaction, report, export, workflow, background job, and source drill-back remains within it. A record without a valid entity context fails closed. An attempted second-entity setup is rejected or unavailable in the first-release configuration. | Do not claim multi-company isolation, intercompany processing, or consolidation in the initial release. Before adding another entity, approve and test an ownership matrix for every source record and read/write/export/background path. |
| Inventory costing (`COR-06`) | Weighted Average, FIFO, and Specific identification from the start. | Run the method-specific golden cases in §4.3, including opening layers, partial issues, returns, landed cost, adjustment, and replay from immutable movements. | Block inventory release until all three methods can reproduce both quantity and value and the applicable accounting policy is approved. |
| Full three-way match (`COR-07`) | Completed PO-line capability is a prerequisite. | Verify PO line → receipt line → invoice line mapping; test partial receipts, multiple invoices, returns, corrections, and exceptions. | No full three-way-match claim or production gate may pass while PO lines or equivalent auditable source data are absent. Separately approve service invoices without goods receipts. |
| Tax/bank connectivity (`COR-14`) | Strict offline export/import for Finance. | Verify the Finance application has no outbound network dependency; export an approved file, hash and retain it, import a response file with validation, and prove malformed/duplicate files cannot alter posted data. | Remove optional online connector behavior from the next baseline. Any later outbound integration requires a separate policy/security decision. |
| Journal numbering/backdating (`COR-04`) | Obtain qualified accounting/legal review first. | Once the review approves one policy, test posting order, effective date, period, sequence allocation, rollback/retry, correction, reversal, and submitted-book behavior against it. | Block production posting and electronic-book export until the policy and evidence are approved. Do not infer the meaning of “without gaps” from the current design text. |

## 3. Evidence model and test data

### 3.1 Evidence required for each release gate

For every accepted capability, retain:

1. The approved requirement and source-policy version, including owner disposition where applicable.
2. The exact test case ID, tested build/commit, environment, database schema version, and result.
3. Expected and actual journal lines, source-document links, control decisions, and reconciliation totals for financial scenarios.
4. Evidence of rejected paths as well as successful paths: authorization decision, stable error code, unchanged source/ledger state, and audit event.
5. Reviewer identity and date. The implementer does not self-approve financial, security, or cutover evidence.

Use deterministic fixtures with explicit company, fiscal year/period, currency, rate date/source, vendor/customer, document state, approval actors, and effective-dated policy data. Do not rely on current production rates or real personal, bank, tax, or employee data in automated tests.

### 3.2 Accounting oracle

Every journal assertion must compare the complete expected entry, not only a balanced total:

- debits equal credits in functional/base currency at the defined precision;
- each line has a valid posting account, exactly one debit/credit side unless an approved policy says otherwise, and valid required dimensions;
- the journal, account, period, source document, and all dimensions belong to the same legal-entity scope;
- original and base amounts, exchange rate, rounding, and any FX/price/quantity variance reconcile to the source documents;
- subledger totals and report projections reconcile to posted journal lines;
- a failed or rejected operation leaves no partial journal, subledger, sequence, budget, inventory, or source-document mutation.

The applicable policy decides permitted rounding, balancing adjustments, tax recognition, and account mapping. This plan does not set those accounting policies.

## 4. Layered acceptance tests

Implement test coverage alongside the capability it protects. Use the existing PEMS test-gate selection and release workflow; test class names below are suggested families, not assertions about existing repository tests. SQL Server behavior must be tested with the configured retry strategy where transactions, locking, numbering, migration, or constraints are involved; in-memory persistence is not evidence for those cases.

### 4.1 Domain and accounting invariants

| ID | Scenario | Required result |
|---|---|---|
| GL-01 | Post a valid balanced manual journal in an open period. | One posted journal is created; totals and each line equal the approved fixture; the posting actor satisfies approved SoD rules. |
| GL-02 | Attempt an unbalanced journal, invalid account level, wrong entity/period, missing required dimension, invalid sign, or invalid currency/rate. | Operation is rejected with a stable validation result; no ledger or source mutation occurs. |
| GL-03 | Update, hard-delete, soft-delete, or cascade-delete a posted journal or line through every exposed write path. | All paths reject the mutation; the original posted record and its audit evidence remain queryable. Corrections use a new linked journal. |
| GL-04 | Reverse a posted entry, repeat the same reversal request, and attempt a partial or cross-period reversal. | Exactly the approved reversal behavior occurs once; duplicate or disallowed reversal is rejected. Closed/submitted-period behavior follows the separately approved policy. |
| GL-05 | Exercise numbering under success, validation failure, transaction rollback, process termination, retry-after-commit, and concurrent posting. | Unique sequence behavior and date policy match the qualified review; no duplicate, silent reuse, unexplained gap, or inconsistent export order. This test remains blocked until `COR-04` is closed. |
| GL-06 | Recalculate trial balance, account ledger, financial statements, and balances from posted journal lines. | Each view reconciles exactly under its documented currency, date, and dimension rules; a rebuilt projection equals the live projection. |
| GL-07 | Test close and reopen prerequisites, draft entries, depreciation, FX jobs, outbox failures, and tax-book submission. | Close is blocked until every required reconciliation is complete; reopening or post-submission changes follow approved dual-control and correction rules. |

### 4.2 Workflow, authorization, SoD, and security

- Test every read and write route through the central PEMS access/RLS path: lists, searches, `/f`, `/a`, `/d`, `/x`, APIs, imports/exports, file previews/downloads, workflow callbacks, background jobs, and drill-back. For the one-entity release, missing scope is denied, not treated as unrestricted.
- Test distinct actors for maker, submitter, approver, poster, bank-detail reviewer, security reviewer, and alert resolver according to an approved workflow matrix. Include same person through multiple roles, delegated authority, expired delegation, service account, emergency path, and reactivation.
- Test forbidden permission combinations before and after role assignment; test break-glass reason, expiry, independent review, and immutable audit trail.
- Test payment approval and export with a correct beneficiary, wrong vendor, wrong entity, inactive/suspended/unapproved account, account changed after approval, expired step-up, amount just below/at/above each approved DoA threshold, and split payments intended to evade thresholds.
- Test sensitive alert closure: related employee cannot close their own alert; critical false positives require the approved second actor; no resolution silently erases evidence.
- Test authorization failure at the service layer even when UI controls are directly invoked. Hidden buttons are not a security test.
- Verify HMAC/key claims only after a threat model defines key custody, rotation, historical-key retention, independent root-hash anchoring, restore behavior, and DBA/application-host trust boundaries (`COR-02`, `COR-05` and `SEC-04`).

### 4.3 Inventory valuation and reconciliation

For all methods, replay an immutable movement history and reconcile beginning quantity/value + receipts + landed cost + returns + adjustments − issues = ending quantity/value. Use fixtures with fractional quantities, multiple receipts at different costs, partial consumption, zero balance, and permitted precision/rounding edges.

| ID | Method-specific scenario | Required result |
|---|---|---|
| INV-WA | Weighted Average: receive at two costs, issue partially, receive landed cost after partial consumption, then return material. | Recomputed average and the split between remaining stock and already-consumed cost follow the approved policy and equal the movement ledger. |
| INV-FIFO | FIFO: receive distinct cost layers, issue across layer boundary, partial return to the originating issue, and replay. | The issue allocation identifies consumed layers; return restores the approved original allocation; replay produces identical layer balances. |
| INV-SI | Specific identification: receive identified/non-interchangeable items, issue a selected item, return it, and reject an unlinked or invalid identity. | Specific cost follows the selected item/lot identity and approved applicability criteria; selection cannot be based only on “high price” or serial number without policy support. |
| INV-OPEN | Load opening quantity and value for each method, then process first-period movements. | Opening layer detail is preserved and subsequent movement valuation is reproducible. |
| INV-CON | Concurrent issue/receipt/return against the same company/warehouse/item or lot. | No lost update, negative quantity/value, duplicate movement, or method-dependent layer corruption; retry behavior is bounded and auditable. |
| INV-REC | Compare inventory valuation to inventory subledger and GL at a period boundary. | Every difference is explained by an approved timing/clearing item; unexplained imbalance blocks close. |

### 4.4 Integration, import/export, and Outbox

- For each source event, verify source state and Outbox record commit atomically in the source transaction, while downstream posting remains retryable and does not block unrelated operational work when Finance is unavailable.
- Run duplicate event delivery, two workers claiming the same event, worker crash before processing, crash after journal commit but before marking processed, timeout-after-commit, poison payload, schema-version upgrade, out-of-order event, replay, and dead-letter repair. One source event must create at most one accounting result; a valid event must never disappear silently.
- Verify closed period or missing posting rule moves the event to a visible, actionable exception without bypassing period/security controls or endlessly retrying.
- Reconcile pending/processed/dead-letter counts and their source documents against expected operational events before period close.
- For strict offline file exchange, test file schema/version, checksum, signing or integrity convention if approved, duplicate import, tampering, malformed encoding, partial batch, rejected rows, re-import, and export-to-response correlation. A rejected file must not partially post unless a documented per-row atomicity policy explicitly allows it.
- Keep all generated tax/bank artifacts local and access-controlled. No network connector, telemetry, or cloud AI path is in this release scope.

### 4.5 Procurement/AP and matching

Do not begin full three-way-match acceptance until PO line data is complete and its identity/ownership contract is approved (`COR-07`). Then test:

- one PO line split across multiple receipt lines and invoices; partial receipt and partial invoice;
- multiple POs/receipts consolidated into one invoice where permitted;
- wrong vendor, item, currency, unit of measure, quantity, unit price, tax, or legal entity;
- duplicate supplier invoice number under the approved uniqueness scope;
- invoice, debit/credit note, return, cancelled receipt, and correction/reversal chain;
- simultaneous invoices consuming the remaining receipt quantity; only one valid reservation/post may win;
- service invoice without goods receipt through a separately approved service path;
- price/quantity tolerance, override authority, evidence, and alerting;
- GR/IR open item creation, partial clearing, late landed cost, and period-end reconciliation.

Each accepted case must show source event, match result, workflow actors, journal, AP settlement/open amount, and correction/reversal path. A PO-total comparison plus receipt-quantity check is not sufficient evidence for full line-level three-way match.

### 4.6 Budget, payments, IPC, assets, and payroll interfaces

- **Budget:** simultaneous reservations at available-limit boundary; amend/transfer/cancel/release; partial receipt/invoice/payment; reversal; hard-block/warn modes; convert commitment to actual without duplication or stranded commitment.
- **Payment:** partial/multiple allocations; excess payment; duplicate bank file; rejected/returned bank item; cancellation before export; failure after export; actual settlement versus file generation; bank reconciliation. State transitions must distinguish approved, exported, bank-accepted, settled, rejected, and reversed where needed.
- **IPC:** cumulative versus current period values, adjustments, materials on site, penalties, back-charges, advance recovery, retention, insurance, tax, VAT, disputes, final bill, certificate/release, and reversals. These scenarios remain blocked until each legal/contract rule is sourced and the recognition policy approved.
- **Fixed assets:** CIP addition, commissioning, componentization, major inspection, replaced-component derecognition, impairment, revaluation, transfer, partial disposal, and full disposal; each event must have evidence, approvals, depreciation treatment, journal, and correction path. Defer tests of unsupported policy to a source-approved ruleset.
- **Payroll/labor:** import control totals, duplicate/replayed file, employee/period mapping, protected personal data, rejected rows, variance between standard work-order labor rates and actual payroll, clearing-account reconciliation, and period accruals. Do not assume the proposed 23%/7% rates or employee-benefit treatment until current qualified review is recorded.

### 4.7 UI, registered components, reports, and close readiness

- Inventory existing `PEMS.UI` registry entries, TagHelpers, grid/list/form/line components, workflow and report/rendering engines before proposing any new capability. Test only registered components and definition inputs; no screen-specific hand-written UI is an acceptable fallback.
- Browser QA for every approved Finance flow: Persian RTL and English, desktop and 375 px; keyboard-only editing/paste for journal lines if supported; accessible errors; no silent rounding; no double submit; safe retry; visible company/period context; permission denial; empty/loading/error states; and no outbound network requests. Checks must identify route, action, and expected result.
- Verify report/export filters and authorization by entity, period, account, currency, and dimensions. Reconcile trial balance, ledger, AP aging, inventory valuation, GR/IR, budget consumption, cash, and financial statement totals to the posting oracle.
- Close cockpit must enumerate unresolved drafts, missing policy/rate, pending Outbox/dead-letter events, unmatched receipts/invoices, inventory/GL differences, incomplete depreciation/FX tasks, unreconciled bank lines, and unresolved critical alerts. It may not report “ready” while any blocking item remains.
- Any performance target in document 11 (for example close under five days, dashboard under 30 ms, OCR reductions) is a hypothesis. Establish baseline, workload, hardware, data volume, measurement, and acceptable percentile before performance acceptance; do not turn a marketing estimate into a release gate.

## 5. Cutover and opening-balance procedure

Cutover is a controlled accounting event, not an ordinary import. Rehearse it against a restored, production-like snapshot with outbound connectivity disabled. Require the Finance owner, accounting reviewer, data owner, and technical operator to sign the reconciliation package before production activation.

### 5.1 Readiness and source inventory

1. Freeze the approved first-release scope: one legal entity, approved fiscal year/period model, approved chart of accounts, strict offline exchange, and only source integrations whose ownership and matching contracts are complete.
2. Inventory every balance and open item to migrate: GL trial balance, AP invoices/credits and settlements, GR/IR, inventory quantities and cost layers by method, bank/cash, budgets/commitments where in scope, advances/retentions/guarantees where in scope, and any approved YTD movement required for reporting.
3. Record source system, extraction timestamp, filters, row counts, amount totals, control totals, currency, date basis, mapping version, and owner of each dataset. Identify duplicates, missing keys, inactive vendors, unmatched receipt/PO data, unsupported units, and unmapped accounts before loading.
4. Confirm period/sequence policy has passed `COR-04` legal/accounting review. If the required approval is missing, stop before production cutover.
5. Establish approved opening cutover date, transaction freeze window, authorized operators, reviewer separation, rollback owner, recovery objectives, and an incident contact path. RPO/RTO values are owner decisions and must be recorded before release; do not invent them here.

### 5.2 Repeatable dry runs

Perform at least two complete rehearsals using separate disposable databases and the same versioned import files/scripts planned for production. A rehearsal is not complete if it uses hand-corrected data without recording the correction and regenerating the source file.

For every rehearsal:

- restore from the defined backup and prove schema/migration version;
- import into the single entity only, validate row counts and rejected rows, and prove idempotent rerun behavior;
- reconcile opening trial balance by account and currency to the source; opening debits must equal credits;
- reconcile AP open items and payment allocations to AP control accounts;
- reconcile receipts without invoices to GR/IR; inventory quantity and value by warehouse/item/method to the source; bank/cash balances to statements; and each other in-scope subledger to its control account;
- load inventory opening layers sufficiently to preserve Weighted Average, FIFO, and Specific method replay; a single aggregate quantity/cost row is not acceptable for FIFO/specific where layer identity is required;
- prove the cutover-clearing account (including proposed `999901` only if approved in the final baseline) returns to zero or has a documented, approved exception;
- verify sample drill-back from report → journal → opening/import row → source evidence;
- close and reopen only the rehearsal database to verify controls and no duplicate postings;
- retain signed totals, hashes, reject logs, elapsed times, exceptions, and resolved defect references.

Any unexplained difference, nonzero clearing balance, unreproducible layer, duplicate posting, or missing source trace is a no-go. Do not use a materiality threshold to waive a mismatch unless the accounting owner approves the rule and its treatment in advance.

### 5.3 Production cutover sequence

1. Announce and start the approved source-system freeze; capture final source extracts and control totals.
2. Take and verify the pre-cutover database backup. Verify a restore to an isolated database before proceeding. Protect signing/HMAC keys and backup-encryption keys separately under the approved key-custody process.
3. Apply the approved migration path; verify schema, application version, environment settings, and offline network policy. Never edit an applied migration to force cutover.
4. Load reference/master data and opening records in the approved order with a unique cutover batch ID and deterministic idempotency key. Do not create live postings until validation passes.
5. Run all reconciliations in §5.2 against the final source extract. A second authorized reviewer compares source totals, loaded totals, rejected rows, and any approved corrections.
6. Obtain signed go/no-go from the accounting owner and release owner. Record build/commit, database version, cutover batch, source-extract hashes, reconciliation evidence, open exceptions, and explicit acceptance.
7. Release operational posting in a controlled window. Reconcile the first day’s posting, Outbox, payments, and inventory movements before normal operations resume.

Do not renumber or silently rewrite historical documents during cutover. The permitted treatment of imported legacy numbers, opening journals, backdating, and electronic-book sequence must be defined by the qualified review under `COR-04` before cutover.

## 6. Rollback, backup, restore, and recovery

### 6.1 Before go-live

- A failed rehearsal is discarded and repeated from a known clean snapshot; preserve logs and root cause but never patch test data without recording the transformation.
- If production cutover fails before users post live transactions, stop Finance writes, preserve the failed database and evidence, restore the verified pre-cutover backup to the approved recovery point, and reconcile the restored source snapshot before retry.
- Never “rollback” a schema or accounting state by deleting posted entries or editing an applied migration. Use a forward migration and approved compensating accounting entries where appropriate.

### 6.2 After go-live

- Do not restore an older database merely to erase valid transactions posted after the backup. First isolate affected workflows, preserve the current database/logs/Outbox evidence, assess the last consistent recovery point, and obtain accounting and incident-owner approval.
- Recover committed accounting events through the idempotent Outbox/reconciliation process. Correct posted records with linked reversal/correction entries under the approved numbering/period policy; never overwrite the posted source journal.
- A database restore requires a documented reconciliation of transactions after the recovery point from source systems, Outbox, bank statements, exports/imports, and user evidence before service resumes.
- Recovery objectives (RPO/RTO), backup frequency/retention, encryption, immutable/offline copy, restore-test cadence, key recovery, and access separation are unresolved operational values. They are release inputs, not assumed defaults.

### 6.3 Operational monitoring and runbooks

Provide operator procedures and alerts for:

- failed, delayed, duplicate, or dead-letter Outbox events; stuck worker leases; posting-rule gaps; period-closed exceptions; manual replay and reconciliation;
- ledger sequence contention/failure and integrity/HMAC verification failure; key rotation/retention and independent root-hash validation;
- inventory negative-quantity/value prevention, method-layer drift, unallocated landed cost, and subledger-to-GL variance;
- payment file generation, export integrity, bank response import, duplicate/rejected/returned payment, beneficiary change, and statement reconciliation;
- period close blockers, stale reference-data policy, failed import/export, storage exhaustion, and backup/restore test failure;
- privacy-safe audit logs, access reviews, and incident preservation. Logs must not contain secrets, full account credentials, or unnecessary personal data.

Document who can acknowledge, retry, repair, approve, and close each incident. No operator repair may bypass accounting approval, permission checks, or an audit record.

## 7. Legal and accounting claims requiring validation

The Finance pack is not a legal opinion. Before executable policy data, calculations, forms, or filing exports are approved, each rule must have the official source identifier/URL, publication and effective dates, affected entity and transaction type, calculation base, update owner, test cases, and qualified reviewer sign-off (`COR-13`). The correction register explicitly states that some references are non-authoritative or unverified. The following claims must therefore remain marked **unverified/blocking for automation** until documented:

| Claim family in Finance docs | Required evidence before acceptance |
|---|---|
| Electronic commercial books: 1404 applicability, continuous/no-gap numbering, date ordering, required file fields, reporting intervals, correction/reversal rules (`01` §3.4; `04`; `05`; `COR-04`) | Current official regulation/schema and qualified interpretation for the applicable entity/type; approved policy for date, posting time, period, sequence, gaps, cancellation, rollback, and submitted books. |
| VAT: standard rate examples, special oil/petrochemical treatment under Article 26, exports/zero rating/refund, Article 27 pollution levy and rate, Article 6 sales limit, portal deadlines and buyer response window, invoice types/patterns/codes (`01` §§3.3–3.4; `06`; `08`; `COR-13`) | Current official law/bylaw/tax-portal schema and effective dates; applicability by product, service, export and taxpayer; exact calculation and reporting obligations. No sample rate/deadline is a production default without dated evidence. |
| Tax deductions and exports: Articles 53/86/107/141, Articles 147/148/149, depreciation tables, foreign-exchange repatriation condition, repeal/history of Article 104 (`01` §3.2; `06`; `08`; `COR-12/13`) | Current official text and qualified tax reviewer approval; historical rules must remain versioned for prior periods; remove contradictory or obsolete references from the baseline. |
| Contractor rules: Article 38 deposit/last installment and release path, direct remittance, rates/coefficients by contract type, Article 35 retention percentages/releases, Article 29(c) variations/new work cap, escalation/adjustment and materials-on-site rules, VAT/withholding bases (`01` §3.6; `06` §3; `07`; `COR-13`) | Current official Social Security/contract conditions and the actual executed contract terms. The correction register notes an unverified separate Article 38 release route; do not automate release until confirmed. |
| Payroll, employee benefits, pension/leave/accrual percentages and employee versus employer deductions (`02`; `06`; `07`; `COR-11/12`) | Current labor, tax, social-security, and applicable accounting policy source; approved employee-benefit recognition and reconciliation with payroll source data. The example 23%/7% split is not an approved universal rule. |
| IFRS/Iran GAAP presentation and recognition: IAS 1 transition to IFRS 18, IAS 2 inventory method eligibility/consistency, IAS 16 components/major inspections/derecognition, IAS 19 employee benefits, IAS 21 monetary remeasurement versus IFRIC 22 advance-consideration exchange-rate date, IAS 37 provisions, IAS 12 deferred tax, IFRS 15 revenue (`01`; `06`; `08`; `COR-12`) | Applicable framework, reporting period, authoritative standard text, effective date, entity adoption status, accounting policy, and qualified reviewer approval. IFRIC 22 must not be used as a substitute for the wider IAS 21 monetary-item policy. |

Until these evidence gates are met, tests may validate data shape, effective-dating, configuration integrity, and rejection of missing policy; they must not assert an unverified rate, deadline, statutory entitlement, or accounting recognition as correct.

## 8. Release gates and stop conditions

### Gate A — Design baseline

- Reconcile document 04, README, and documents 09–12 so “resolved,” “applied,” “proposed,” and “owner-approved” have one evidence-backed meaning (`COR-01`).
- Reconfirm recorded owner choices and correct D3/D4 statements in the next baseline; the old documents are not silently changed by this plan.
- Close or formally disposition every blocker in the correction register. At minimum: `COR-02` identity/immutability, `COR-04` numbering, `COR-05` idempotency, `COR-06` valuation schema, and `COR-14` offline policy.
- Complete official-source and qualified-review evidence for every automated legal/accounting rule (`COR-12`, `COR-13`).

### Gate B — Build and technical acceptance

- Approved model, migrations, services, definitions, access/RLS, registered UI components, and source integrations match the accepted baseline and existing PEMS architecture.
- Required SQL Server tests cover transaction retries, constraints, concurrency, migration path, idempotency, and reconciliation. Test on a database isolated from developer, UAT, and production data.
- No unexplained failed, skipped, or absent tests. Apply the PEMS test budget and owner-input rules; never claim an unrun test as passed.
- UI changes have independent browser evidence for the approved flows and both locales; report, export, and permissions are checked in the actual registered UI path.
- Offline network checks prove no Finance outbound dependency.

### Gate C — Cutover readiness

- Two complete successful dry runs from verified backups, with identical repeatable output and signed reconciliation evidence.
- Opening GL, AP, GR/IR, inventory by method, bank/cash, and all in-scope subledgers tie to source and to each other; the approved cutover-clearing account is zero or an explicitly approved exception.
- Numbering/backdating policy is legally/accountingly approved; source extracts and import package are hashed; rejects are resolved or explicitly excluded by an approved rule.
- Backup restore has been proven; recovery roles, RPO/RTO, key custody, rollback boundary, and incident contacts are recorded.
- Accounting owner, security/control owner, data owner, and release owner provide documented go/no-go.

### Gate D — Controlled release and post-release verification

- Release is private/on-premises and strict offline; no external endpoint is enabled.
- First-day journal, Outbox, AP, inventory, and bank/export/import events reconcile to the source event register.
- Close remains blocked by unresolved accounting differences, dead-letter events, unmatched source events, policy expiry, or critical control alerts.
- No production acceptance based solely on a claimed score, a report summary, or a successful happy path.

**Immediate stop conditions:** unexplained debit/credit or subledger mismatch; duplicate posting; missing source trace; unexplained numbering behavior; bypassable company/access check; unapproved beneficiary; negative inventory; stale/unknown legal rule; unrecoverable backup/key; unauthorized external traffic; or any posted record that can be silently changed or hidden.

## 9. Minimum scenario catalog for future test plans

Keep the following cases traceable from requirement to code, test, and QA evidence. A failed case blocks the capability it covers; do not downgrade it to a warning without owner/accounting approval.

| Capability | Positive case | Negative/concurrent/recovery case | Reconciliation target |
|---|---|---|---|
| GL and numbering | balanced journal in valid period | duplicate/retry, rollback, backdate, reverse, submitted period | GL lines ↔ account period balance ↔ report/export |
| AP/P2P | invoice matched to complete PO and receipt lines | overbilling race, wrong company/vendor, duplicate invoice, return/credit note | AP open item ↔ GR/IR ↔ receipt and invoice ↔ GL |
| Inventory | all three methods with opening layers and movements | concurrent issues, method switch, return without source, late landed cost | movement replay ↔ stock layer ↔ inventory subledger ↔ GL |
| Budget | approved reservation and conversion to actual | concurrent overrun, cancellation, partial fulfillment, duplicate release | budget transactions ↔ available balance ↔ PO/invoice/actual |
| Treasury | approved payment to verified beneficiary | changed bank details, split threshold, duplicate export, bank rejection | payment allocations ↔ AP ↔ bank statement ↔ GL |
| IPC | approved measured work with approved policy inputs | disputed quantity/deduction, unauthorized release, final certificate missing | contract cumulative ↔ retention/insurance/tax subledgers ↔ AP ↔ GL |
| Fixed assets | capitalize eligible CIP and run approved depreciation | unsupported capitalization, component replacement, duplicate run, partial disposal | asset book ↔ depreciation run ↔ GL ↔ tax schedule |
| Offline exchange | validate/export/import approved version | tampered/duplicate/partial/malformed file, unavailable operator | source batch ↔ export hash ↔ import response ↔ posted result |
| Security/RLS | authorized scoped read and maker-checker action | cross-scope route, direct operation, delegated toxic role, alert self-close | access decision ↔ immutable audit evidence |
| Cutover/restore | repeatable opening load and restore | repeat import, missing row, source drift, restore after live postings | source extract ↔ opening balances ↔ clearing ↔ subledgers |

## 10. Review checklist for the next design baseline

- [ ] Documents 04 and README reflect single-entity-first and strict-offline choices; no stale claim is left as current policy.
- [ ] Inventory schema and examples support Weighted Average, FIFO, and Specific identification with immutable layers and allocations.
- [ ] PO-line dependency is explicit and full-match claims are withheld until that source capability exists.
- [ ] Numbering/backdating/reversal/period-close policy has qualified evidence and one coherent sequence contract.
- [ ] Every legal/accounting configuration rule points to a dated authoritative source and signed review.
- [ ] Outbox idempotency, worker claim/lease, timeout-after-commit, replay, dead-letter and reconciliation are specified.
- [ ] Posted-record immutability covers soft-delete, line changes, cascade, imports, raw SQL threat assumptions, and key/recovery controls.
- [ ] Company scoping and bank-beneficiary relationships are enforced for all accepted routes and events.
- [ ] Test IDs and exact future commands are attached to the implementation issue/QA checklist; browser checks name route, action, and expected result.
- [ ] Cutover rehearsal, source control totals, opening balance reconciliation, backup restore, rollback boundary, RPO/RTO, and sign-offs are recorded.

## References within PEMS

- `docs/finance/01-standards-global-and-iran.md` through `12-consolidated-review-and-correction-register.md`.
- `docs/guidelines/01-engineering-standards.md` (architecture, RLS, migrations, offline policy, tests, backup-before-update).
- `docs/guidelines/05-environment-and-commands.md` (test budget, SQL Server requirements, migration and environment commands).
- `docs/guidelines/07-qa-check-in-the-ui.md` (independent browser QA and evidence rules).
- `docs/guidelines/06-knowledge-and-guideline-maintenance.md` and `09-ai-agents-and-token-efficiency.md`.

