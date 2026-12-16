# Finance Implementation Pack

**Status:** Draft implementation baseline for owner review; not authorization to start coding or to treat legal/tax policy as approved.  
**Date:** 2026-12-01  
**Source of truth:** This implementation overlay plus owner dispositions in `../12-consolidated-review-and-correction-register.md`; detailed study documents `../01..11` remain historical study inputs until reconciled.  
**Language:** English, per PEMS documentation guidelines.

## Purpose

This pack translates the Finance study into draft implementation contracts: scope, workflows, data and integration invariants, accounting controls, security/operations, and acceptance/cutover evidence. It does not replace PEMS Jira/plan workflow, the Finance study, or qualified accounting/legal approval.

## Workgroup and review ownership

| Workstream | Deliverable | Review lens |
|---|---|---|
| Process and requirements | [01 Business requirements and process contracts](01-business-requirements-and-process-contracts.md) | End-to-end flows, exceptions, states, user outcomes |
| Architecture and data | [02 Architecture, data and integration contracts](02-architecture-data-and-integration-contracts.md) | Definition-Only fit, data ownership, invariants, integration |
| Accounting and controls | [03 Accounting, posting and controls](03-accounting-posting-and-controls.md) | Double entry, subledgers, costing, policies, SoD |
| Security and operations | [04 Security, authorization and operations](04-security-authorization-and-operations.md) | Access, approvals, offline boundary, deployment and recovery |
| Independent QA and cutover | [05 QA, cutover and operations plan](05-qa-cutover-and-operations-plan.md) | Failure cases, reconciliation, acceptance and release gates |
| Integration/owner decisions | This charter and [open decision register](06-open-decisions-and-traceability.md) | Scope, sequencing, evidence and approvals |

This is a document review workgroup. It does not represent 17 deployed autonomous agents or named employees. The five specialist reviewers cover the major implementation disciplines; owner decisions and qualified external reviews remain explicit gates.

## Owner dispositions applied

| Decision | Implementation baseline |
|---|---|
| 1A | Strict offline boundary: controlled export/import only. No live bank/tax connector or telemetry. |
| 2B | Launch for one legal entity. Multi-company isolation/intercompany is deferred and requires a separately approved design before entity two. |
| 3B | Weighted average, FIFO, and specific identification are in initial scope. The model must support cost layers/allocations before the baseline is accepted. Apply a consistent method to inventory of similar nature and use, subject to accounting review. |
| 4A | Complete PO line data is a prerequisite to claiming or enabling full line-level three-way match. Earlier flows must be labeled partial/two-way and constrained accordingly. |
| 5A | Official document numbering, backdating, and related legal/accounting policies remain blocked pending qualified review and current authoritative evidence. |

## Implementation readiness gates

1. **Baseline reconciliation:** resolve conflicts between this overlay and old Finance docs; confirm source-of-truth/version and approve scope, legal entity, chart-of-accounts policy, period policy, currencies and costing policy.
2. **Platform fit:** inventory reusable PEMS engines/components and Definition-Only support. The implementation must follow the project’s generic capability rules; no screen-specific UI/controller/handler exceptions.
3. **Accounting contract:** approve posting catalog, subledger reconciliation, dimensions, FX/rounding, inventory layers, and immutable reversal rules. Legal/tax automation remains off until sourced rules are reviewed.
4. **Process and control contract:** approve approval limits/DoA, SoD actors, delegation and emergency paths, exception owners, and payment controls.
5. **Build authorization:** only after the above, reconcile this pack to the existing plan/Jira items and approve a bounded batch under `AGENTS.md`. This document pack itself does not move issues or authorize implementation.
6. **Acceptance and cutover:** pass the QA evidence in document 05, reconcile opening balances and subledgers, complete dry run, and obtain owner/accounting sign-off before production use.

## Sequencing constraints

- Shared reference data is a prerequisite for consistent vendor, cost code, project and procurement references (existing plan row #198 / SCRUM-217).
- PEMS relationship/security prerequisites for shared master data must be checked against its dependency (#22) before that work is scheduled.
- Finance/procurement/warehouse scope in plan row #233 / SCRUM-252 depends on procurement/warehouse #90; it is currently a broad XL story and must be decomposed into approved slices before implementation.
- Cost/budget/schedule links in plan row #212 / SCRUM-231 depend on shared master data (#198).
- The current Jira records for SCRUM-217, SCRUM-231, and SCRUM-252 are To Do and unassigned as of 2026-12-01. This pack does not change their status, owner, or scope.
- Full three-way matching cannot precede completed PO lines and receipt/invoice line contracts.
- All three selected inventory valuation methods require a layer-capable inventory model before schema or migration work.
- Production Finance stays offline; integration means controlled files, validation, duplicate detection, reconciliation, and audited import/export.

## Scope boundary

The initial Finance module is an operational accounting capability within PEMS, with a double-entry ledger and controlled subledgers. Whether it is a complete statutory accounting/ERP replacement, the legally recognized books, and any tax filing automation are **not established** by this pack. Those are decision gates requiring evidence and qualified review.

## Current readiness assessment

**Design translation: in progress until all linked documents and cross-review are complete. Implementation readiness: not yet approved.** Known blockers include reconciliation of source documents with COR-01..18, current legal/tax source validation, approved accounting policies and posting catalog, finalized user/role/DoA matrix, PO line prerequisite, layer-based inventory model, and platform capability inventory. See [06 Open decisions and traceability](06-open-decisions-and-traceability.md).

## Authoritative and research references

- PEMS: `AGENTS.md`; `docs/guidelines/README.md` and required chapters 00, 01, 03, 04, 06, 09; `docs/guidelines/07-qa-check-in-the-ui.md` for QA/release checks.
- Finance study: `../01-standards-global-and-iran.md` through `../12-consolidated-review-and-correction-register.md`.
- Existing planning context: `plan/rows/0198.md`, `plan/rows/0212.md`, `plan/rows/0233.md`; Jira SCRUM-217, SCRUM-231, SCRUM-252 (read-only review, status To Do at review time).
- IFRS Foundation, IAS 2 Inventories: https://www.ifrs.org/issued-standards/list-of-standards/ias-2-inventories/ (specific identification for non-interchangeable items; FIFO/weighted average for interchangeable items; consistency by similar nature/use).
- IFRS Foundation, IAS 21: https://www.ifrs.org/issued-standards/list-of-standards/ias-21-the-effects-of-changes-in-foreign-exchange-rates/ (currency translation and exchange differences; applicability requires accounting policy review).
- IFRS Foundation, IFRS 18: https://www.ifrs.org/issued-standards/list-of-standards/ifrs-18-presentation-and-disclosure-in-financial-statements/ (effective for annual reporting periods beginning on/after 2027-01-01; confirm reporting-framework applicability and transition policy).

Research links above are not a substitute for licensed/current standards text, Iranian legal sources, or professional advice. No Iran-specific statutory rule is approved by citation to this pack alone.
