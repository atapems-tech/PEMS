# Open Decisions and Traceability

**Status:** Working register for implementation planning; no item below is silently approved by being written here.  
**Date:** 2026-12-01

## A. Owner decisions already received

| ID | Owner answer | Applied requirement | Source |
|---|---|---|---|
| OD-01 | 1A | Finance external exchange is controlled offline export/import only; no live bank/tax API or telemetry. | Owner response; `../12-consolidated-review-and-correction-register.md` COR-14 |
| OD-02 | 2B | Initial release is single legal entity; defer multi-company capability to a later separately designed/approved increment. Supersedes the previous D3 day-one position in the old architecture document. | Owner response; COR-03 |
| OD-03 | 3B | Support weighted average, FIFO, and specific identification from initial scope; data model and tests must support layers/allocations. | Owner response; COR-06 |
| OD-04 | 4A | Completed PO-line capability is prerequisite for full three-way PO/receipt/invoice matching. | Owner response; COR-07 |
| OD-05 | 5A | Seek qualified accounting/legal review before setting official numbering, backdating, and related legal policies. | Owner response; COR-04 and applicable legal/source findings |

## B. Blocking decisions/evidence before implementation baseline

| ID | Decision/evidence needed | Recommended disposition | Why it blocks | Owner / reviewer |
|---|---|---|---|---|
| B-01 | Define product boundary: operational finance + management accounting vs legally recognized full accounting books / ERP replacement. | Start with controlled operational finance capability; do not claim statutory replacement until approved. | Changes scope, reports, controls, integrations and legal obligations. | Owner + CFO/accounting lead |
| B-02 | Approve applicable reporting framework(s), accounting policies and effective periods; document local statutory basis separately. | Effective-dated policy catalog, reviewed by qualified accountant. | Posting and reports cannot be considered compliant based on generic examples. | Qualified accounting reviewer |
| B-03 | Approve chart of accounts, dimensions, account classes, mapping governance and opening balances. | Start with one entity and a versioned CoA/dimension policy. | Required for every journal and reconciliation. | CFO/accounting lead |
| B-04 | Confirm functional currency, transaction/presentation currencies, FX source/rate timing, rounding and revaluation policies. | Configure via effective-dated reference policy; prohibit implicit defaults. | Impacts journals, AP/AR, treasury and statements. | Accounting reviewer |
| B-05 | Approve fiscal calendar, period close/reopen, cut-off, lock, adjustment and correction policy. | Closed periods reject posting; reopening requires independent approval and audit trail. | Needed to prevent unauthorized backdating and incomplete close. | CFO/accounting lead + qualified reviewer |
| B-06 | Establish current official legal/tax source register for each automated Iranian rule, with dates and applicability. | No statutory calculation/filing automation until sourced and reviewed. | Finance study includes rates/deadlines/caps with incomplete sourcing. | Tax/legal reviewer |
| B-07 | Set payment approval matrix/DoA, limits, delegation and emergency/break-glass authority. | One accountable approver per outcome; dual control on payee-bank changes and payment release. | Workflow must enforce actual authority. | Owner + finance/security |
| B-08 | Resolve full permissions and toxic-role/SoD matrix, including service identities and delegated grants. | Test prohibited combinations and independent verification. | Prevents self-approval and conflicts across workflows. | Security + internal audit |
| B-09 | Select exact inventory applicability rules for the three allowed valuation formulas, late costs, returns, serial/lot/project allocations and write-downs. | Apply method consistently by similar nature/use and obtain accounting sign-off. | Required before schema or valuation logic is frozen. | Cost accountant + qualified reviewer |
| B-10 | Complete PO line, receipt line and invoice line contracts, including service invoice path and exceptions. | No “full 3-way match” label until all required source lines and exception paths exist. | Current source design acknowledges PO line gap. | Procurement + Finance product owner |
| B-11 | Confirm scope/semantics of budget reservation, commitment, actuals, tolerance, overrides, and budget period. | Reserve at approved commitment, release on defined terminal events, controlled override. | Impacts purchasing gates and management reports. | Budget owner + CFO |
| B-12 | Confirm opening-balance and historical-data cutover scope, migration owner and reconciliation tolerances. | Load opening balances and open subledger items through controlled, reconciled import. | Production day-one balance integrity. | Finance lead + data migration owner |
| B-13 | Confirm reusable PEMS engines/components and Definition-Only support through inventory. | Use existing capability; extend closest reusable generic engine; create registered generic capability only when no coherent home exists. | No development plan may assume per-screen custom fallback. | Architecture / platform owner |
| B-14 | Confirm backup/restore objectives, RPO/RTO, key custody and offline media handling. | Set targets from business continuity requirements and prove restore in rehearsal. | Finance evidence and transactions require recoverability. | Operations/security + owner |
| B-15 | Confirm report sign-off and authoritative report layouts, including IFRS 18 transition where applicable. | Version report definitions by framework and effective period. | Existing study cites future/varied standards; applicability is not approved. | CFO/accounting reviewer |
| B-16 | Name the authoritative customer master and delivery/service event; approve revenue recognition, contract-asset, credit-loss and AR correction policy. | Do not baseline AR posting/export until source ownership and recognition policy are approved. | The existing Finance scope and Jira snapshot do not define a complete AR contract. | Owner + sales/contracts + accounting reviewer |

## C. Traceability to existing plan/Jira

| Existing item | Current recorded scope/status | How this pack uses it | Gap before build |
|---|---|---|---|
| Plan #198 / SCRUM-217 | Shared master data across CMMS, procurement, finance, projects; To Do, unassigned on 2026-12-01; depends on #22. | Vendor, cost code and shared references are prerequisite contracts. | Audit current code and dependency #22; align data ownership and authorization. |
| Plan #212 / SCRUM-231 | Cost, budget and schedule links to work/documents/changes; To Do, unassigned; depends on #198. | Downstream project/cost integration. | Clarify cost/budget semantics and data ownership after #198. |
| Plan #233 / SCRUM-252 | Finance/procurement/warehouse cycle; To Do, unassigned; depends on #90; XL. | Broad business objective, not yet implementation-ready acceptance. | Split into approved slices after dependency audit; add PO line and explicit acceptance flows. |
| SCRUM-91 | Workflow/decision/rule designer, open and relevant in prior audit. | Possible generic approval/workflow substrate. | Verify actual engine capability before choosing it; no assumption that it satisfies every finance control. |

This mapping is a read-only snapshot, not an instruction to start or change any issue. Statuses may have changed since inspection and must be rechecked under `AGENTS.md` when an implementation work block is authorized.

## D. Source conflict register

| Conflict | Resolution for this draft | Required closeout |
|---|---|---|
| Old Finance D3 says multi-company from day one; owner later chose one entity first (2B). | Use single-entity initial baseline; old D3 is superseded for the next baseline. | Reconcile source doc 04/D3 during formal baseline approval; define a future multi-company gate. |
| Old Finance prose implies live TSP/bank connectors; owner chose strict offline (1A). | Remove from initial implementation contract; use audited export/import. | Reconcile docs 04/08 and preserve any later connector as a separate policy decision. |
| Old technical design promises all inventory methods using a single aggregate valuation row. | Do not accept that schema; require layer/issue-allocation model. | Architecture and accounting sign-off before migration design. |
| Finance docs call matching three-way despite missing PO lines. | Restrict claim to partial/two-way until source contracts complete. | Procurement line capability accepted and tested first. |
| Tax/legal rules and official numbering/backdating are not consistently sourced. | Keep these policies unautomated/unfinalized. | Qualified review plus authoritative current source register. |

## E. Change control

When an owner decision changes, update this register, the charter, every affected contract, and the original Finance source only through an explicitly approved baseline-reconciliation change. Keep date, decision, affected requirements, evidence, and reviewer. Any new legal or accounting rule needs a source, effective dates, applicability, test cases, and qualified approval before it becomes executable configuration.
