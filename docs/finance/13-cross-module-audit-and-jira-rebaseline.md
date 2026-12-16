# PEMS Finance Cross-Module Audit and Jira Rebaseline

**Date:** 2026-12-02  
**Status:** Audit disposition and revised implementation-task baseline; owner decisions remain open unless explicitly recorded in `12-consolidated-review-and-correction-register.md`.  
**Scope:** Finance Jira issues SCRUM-910–923, their upstream/downstream links, related procurement, warehouse, project, HR, platform, approval, reporting, and recovery issues.  
**Execution:** Read-only source review followed by documentation and Jira description updates. No code, database, or issue-status changes.

## 1. Workgroup and method

The audit was reviewed through five specialist lenses: process and requirements, architecture and data ownership, accounting and controls, security/operations and dependency sequencing, and independent Red Team challenge. The review compared Jira descriptions and issue links with the Finance implementation documents, relevant upstream issues, and available PEMS source evidence.

The audit did not validate legal/tax source accuracy, run tests, or certify live behavior. An issue marked Done with `qa-pending` is not treated as QA-accepted evidence.

## 2. Executive disposition

The proposed accounting lifecycle is internally coherent: budget commitment and procurement precede accepted receipt/service evidence; invoice posting recognizes AP and clears or updates receipt accrual; payment export is separate from settlement; payroll import is separate from labor absorption; project coding alone does not establish CAPEX.

The implementation backlog needs tighter source ownership, explicit handoff contracts, reliable platform prerequisites, named owners for decisions, and scoped release gates. SCRUM-910–923 remain planning work: all were To Do and unassigned at review time. Do not start posting or statutory automation until its explicit policy and evidence gates are met.

## 3. Findings and required disposition

| ID | Priority | Finding | Required disposition |
|---|---|---|---|
| AUD-01 | High | Register 06 B-01..B-16 names owner groups but not named accountable decision makers. SCRUM-910 has no assignee. | Record a named decision owner, reviewer, evidence and disposition for each blocking decision; keep affected capabilities gated if unresolved. |
| AUD-02 | High | SCRUM-217's acceptance focuses on vendor rename propagation. It does not define authoritative owners/IDs for vendor, project, warehouse, cost code, customer, or legal-entity scope. Existing `TenantId` is not accounting-entity ownership; `Project` has a different ownership shape from vendor/warehouse/material. | Define entity-by-entity source-of-truth, stable identifier, legal-entity resolution, access boundary, correction/version behavior and migration mapping before relevant integrations consume the data. |
| AUD-03 | High | No Finance journal or general Outbox/idempotency implementation was found in the checked source. SCRUM-913 introduces a new cross-module integration foundation. | Define stable source event IDs, version/correction semantics, transactional outbox, uniqueness, atomic posting, retry/replay/dead-letter behavior and source-to-GL reconciliation. Make it a prerequisite for event-driven posting. |
| AUD-04 | High | SCRUM-470/473 are marked Done but carry `qa-pending`. They prove PO/receipt structures exist, not complete invoice matching semantics or accepted QA. | Require QA evidence for the PO-line and receipt-line contracts, imported PO-without-lines exception, partials, returns and corrections. Do not call matching complete until the invoice-line contract is also accepted. |
| AUD-05 | High | IPC/contractor statements, deductions, retention, guarantees and release controls lack a single explicit handoff owner across AP, project controls and treasury. | Keep these in SCRUM-914's expanded scope as a separately gated invoice route; document owner, evidence, approval, accounting mapping and settlement handoff. Statutory/legal rules remain disabled until reviewed. |
| AUD-06 | High | Landed-cost responsibility overlaps between SCRUM-914 and SCRUM-915. | SCRUM-914 owns invoice capture and the allocation input; SCRUM-915 owns valuation layers and allocation of cost between remaining inventory and consumed cost. |
| AUD-07 | High | SCRUM-920 lacks an approved customer/revenue source contract and credit-loss policy (B-16). SCRUM-921 relies on SCRUM-250, whose acceptance does not define payroll export/control totals. | Keep AR posting gated until customer, delivery/service event, revenue recognition, contract asset and credit-loss policy are approved. Define payroll source owner, schema/version, period/entity/currency, control totals, correction/void and labor allocation reconciliation. |
| AUD-08 | High | SCRUM-917 requires dual control, but the issue graph does not block it on SCRUM-918. SCRUM-918's generic dependencies do not prove finance-specific DoA, delegation, emergency, revocation and race controls. | Make Finance approval/SoD acceptance explicit and link SCRUM-918 as a prerequisite to payments. Assess AP exceptions, budget overrides and payroll batches against the same approved policy. |
| AUD-09 | High | SCRUM-923 requires restore/rollback but does not depend on SCRUM-190 backup/restore. SCRUM-195's role as release gate is undefined. | Require platform restore procedure and evidence from SCRUM-190 for production cutover. Treat SCRUM-195 as a release blocker only if the approved deployment architecture requires HA/DR. |
| AUD-10 | Medium | SCRUM-916's prose says coordinate with SCRUM-231/251 while Jira marks both as hard blockers. | Bound each dependency to concrete required deliverables. Keep project cost/change impact integration separate from Finance budget reservation/actual recognition; no duplicate source of truth. |
| AUD-11 | Medium | SCRUM-922/923 hard-block on every subledger while prose says “as applicable”; cutover also overlaps with reporting/close acceptance. | Define the minimum launch capability set; list deferred modules and prove they are disabled. Keep report/close implementation separate from integrated cutover rehearsal. |
| AUD-12 | Medium | Treasury offline files may need common import validation/export capabilities (SCRUM-377, SCRUM-229) and protected upload evidence (SCRUM-202); capability readiness is not established by issue links alone. | SCRUM-911 inventories actual generic capabilities and their QA status first. Add blockers only for capabilities actually required and missing; retain the strict offline boundary. |
| AUD-13 | Medium | Upstream descriptions and Jira links disagree: SCRUM-914 mentions SCRUM-217 without a link; SCRUM-916's link direction is broader than its prose; other upstream chains are incompletely linked. | Normalize each hard dependency against an explicit deliverable. Do not treat prose-only dependencies as enforced or generic coordination as a hard blocker. |
| AUD-14 | Medium | SCRUM-252 overlaps the decomposed issues and has only `Relates` links. Plan rows 0915–0923 were absent. | Keep SCRUM-252 as the umbrella objective and avoid duplicated acceptance. Add missing plan rows and align their dependencies with Jira. |

## 4. Cross-module contract map

| Producer / module | Finance consumer | Required handoff and invariant | Jira anchor |
|---|---|---|---|
| Shared master data | Ledger, AP, inventory, budget, AR, payroll, assets | Stable source IDs, owner, legal-entity resolution, authorized access and correction/version behavior | SCRUM-217 → SCRUM-912/914/915/916/920/921 |
| Procurement | AP | PO header and complete lines, currency/UOM, vendor, approval evidence, contract/change references; imports without lines are explicitly excluded from full matching | SCRUM-470/471 → SCRUM-914 |
| Warehouse/receiving | AP and inventory accounting | Receipt-to-PO line, accepted quantity/value, QC/return/adjustment evidence, stable movement identity and replay-safe corrections | SCRUM-473/586/588/111 → SCRUM-914/915 |
| Finance event pipeline | All posting subledgers | Transactional outbox, stable event identity, atomic journal effect, idempotency, retries, dead-letter recovery and reconciliation | SCRUM-913 → SCRUM-914/915/917/920/921 |
| Project controls | Budget, cost and assets | Authoritative project/WBS/cost-code IDs, approved change link, commitment vs actual semantics, no duplicate budget source | SCRUM-231/251 ↔ SCRUM-916/919 |
| Workflow/security | AP exceptions, payments, budget overrides, payroll | Finance DoA, independent approval, toxic-role prevention, delegation/revocation, break-glass audit | SCRUM-918 → SCRUM-914/916/917/921 |
| HR/payroll source | Labor cost | Versioned export contract, period/entity/currency totals, privacy, corrections/voids, labor allocation and variance clearing | SCRUM-250 → SCRUM-921 |
| Customer/delivery source | AR | Customer owner, invoiceable event, revenue policy, credit-loss policy and correction contract | Decision B-16 → SCRUM-920 |
| PEMS import/export and storage | Treasury and reports | Offline-only file exchange, validation, size/format constraints, hash, actor, audit and duplicate-safe import | SCRUM-911; assess SCRUM-377/229/202/615 |
| Backup/recovery | Finance release | DB/files/logs/licence restore procedure, finance reconciliation after restore, approved RPO/RTO and rollback evidence | SCRUM-190 → SCRUM-923; SCRUM-195 conditional |

## 5. Jira task rebaseline

The following revised issue descriptions are the execution contracts. Keep status, assignee, sprint and parent unchanged during this rebaseline. The task scopes are not approval to code before their named dependencies and decision gates are satisfied.

| Issue | Rewritten scope and acceptance focus |
|---|---|
| SCRUM-910 | Named decision owners, evidence, disposition and qualified review; versioned approved baseline; unresolved statutory/legal capabilities explicitly disabled. |
| SCRUM-911 | Source/registry/graph capability inventory including actual workflow, import/export, upload, report, backup and security readiness; distinguish hard blockers from conditional capabilities. |
| SCRUM-912 | Single-entity ledger, but physical ownership key/schema decision reconciled before migration; balanced immutable journals, reversals, closed-period guards and rebuild. |
| SCRUM-913 | Stable source event contract plus transactional outbox, unique idempotency, atomic post, retry/replay/dead-letter and reconciliation. |
| SCRUM-914 | AP goods/service/IPC routes, matching and exceptions, PO/receipt/invoice line contracts, approval linkage, tax gating, duplicates and AP-to-GL reconciliation. 914 owns invoice inputs; 915 owns inventory allocation. |
| SCRUM-915 | WA/FIFO/Specific identification with policy selection, immutable layers/allocations, opening balances, returns, landed-cost split, negative-stock controls and inventory-to-GL reconciliation. |
| SCRUM-916 | Budget reservation/commitment/actual state machine, explicit receipt/accrual/invoice/IPC conversion and cancellation/partial handling; project link is coordination unless a concrete 231/251 deliverable is required. |
| SCRUM-917 | Strict offline treasury lifecycle; approval is not settlement; revalidate beneficiary, dual control, hashed files, duplicate-safe import, settlement evidence and reconciliation. |
| SCRUM-918 | Executable finance-specific DoA/SoD, delegation, service identity, emergency path, revocation and audit; prove controls for payments and applicable exceptions/overrides/batches. |
| SCRUM-919 | Asset/CIP lifecycle with project source ownership, capitalization/commissioning evidence, depreciation policy, reversals and reconciliation; no project-code-only CAPEX inference. |
| SCRUM-920 | AR only after B-16 decision; customer/source event contract, invoice/correction, collections, aging, GL reconciliation and credit-loss policy or explicitly deferred capability. |
| SCRUM-921 | Payroll import contract, control totals, privacy, corrections/voids, labor distribution, standard/actual variance and clearing reconciliation; HR foundation alone is insufficient. |
| SCRUM-922 | Versioned management/statutory-gated reports, source reconciliations and close controls for approved in-scope capabilities; no hard requirement on deferred modules. |
| SCRUM-923 | Approved launch capability set, opening balance/subledger reconciliation, repeatable end-to-end rehearsal, backup/restore evidence and rollback; optional modules explicitly disabled and documented. |

## 6. Dependency corrections

### Add or make explicit

- SCRUM-217 blocks SCRUM-914 (already required in prose) and only gates the integrations whose reference data contract it actually owns.
- SCRUM-918 blocks SCRUM-917; assess SCRUM-914, SCRUM-916 and SCRUM-921 against their approval use cases.
- SCRUM-923 is blocked by SCRUM-190 for production restore/cutover evidence.
- SCRUM-910 blocks SCRUM-913 explicitly because the posting catalog, dates and policy gates apply to event posting.
- SCRUM-913 remains a blocker for event-driven subledger posting.

### Narrow or resolve

- SCRUM-916 ↔ SCRUM-231/251: retain `Blocks` only for a named upstream contract that is necessary to accept Finance scope; otherwise use `Relates`. Current descriptions need concrete acceptance handoff before keeping hard blockers.
- SCRUM-922/923: reduce blockers to the approved launch capability set; deferred AR/payroll/assets cannot automatically block core launch.
- SCRUM-915: retain SCRUM-586/588/111 only for warehouse source controls required by the accepted inventory flows, not for unrelated migration scope.
- SCRUM-911: its capability inventory is read-only and can proceed without completed SCRUM-217; shared-reference conclusions may be conditional. SCRUM-912 should state exactly which reference contract is required before ledger implementation.
- SCRUM-917 import/export: do not add SCRUM-377/229 as blockers until SCRUM-911 verifies the generic capability gap; SCRUM-202 is evidence to inspect, not automatically a new blocker.
- SCRUM-195 is conditional on deployment architecture; do not make HA/DR a universal launch blocker without an approved RPO/RTO requirement.

The Jira connector used in this work session supports adding links but exposes no operation for deleting an existing issue link. Existing links that require removal or conversion are therefore called out above and in the relevant task descriptions; they remain to be reconciled in Jira's issue-link UI/API. No link direction has been silently misrepresented as fixed.

## 7. Implementation order and gates

1. SCRUM-910 decision and evidence gate, alongside SCRUM-911 platform inventory (the inventory is not blocked by shared-data completion).
2. Resolve shared ownership contracts (SCRUM-217) and reconcile the single-entity schema choice before SCRUM-912 migrations.
3. Implement ledger foundation SCRUM-912, then event/outbox contract SCRUM-913.
4. Validate procurement/warehouse handoffs and their `qa-pending` evidence before enabling AP and inventory posting (SCRUM-914/915).
5. Apply SCRUM-918 controls to the finance approval points; then implement treasury and other approved subledgers.
6. Treat AR, payroll, IPC statutory rules, and optional modules according to their explicit source/policy gates; never infer readiness from a broad upstream module being Done.
7. Build reporting/close for the launch capability set, then cut over only after opening balance reconciliation and SCRUM-190 restore proof. Apply SCRUM-195 only if required by the approved deployment model.

## 8. Evidence and limits

- Source inventory found no Finance journal entities or general Outbox/IdempotencyKey/SourceEventId implementation in the checked PEMS source.
- `PurchaseOrderLine` and nullable `IrnReceiptLine.PurchaseOrderLineId` exist in source; SCRUM-470 and SCRUM-473 are Done but `qa-pending`.
- Current shared `BaseEntity` metadata does not make `TenantId` a legal-entity key; entity shapes are uneven.
- The status snapshot is from 2026-12-02. Recheck Jira before implementation.
- This audit does not certify Iranian legal/tax compliance, run code tests, or authorize implementation. Existing source Finance documents remain unchanged; reconcile them only through the approved baseline process.
