# Procurement and supply - reference procedures

Status: reference text (SCRUM-993). Shipping into the in-app Help knowledge base is SCRUM-994.

These files describe a generic procurement and supply process: one top-level procedure and seven work instructions. Each step names the PEMS capability that already covers it, or the open issue that will. The text is neutral. It was written from an external process package used only as a source: no organisation, plant, person, logo, code prefix, address, signature or real data was carried over, and all sample values are synthetic (`samples/procurement-sample-data.json`).

| File | Content |
|---|---|
| [00-procurement-and-supply-procedure.md](00-procurement-and-supply-procedure.md) | Top-level procedure: scope, roles, sub-processes, records, indicators |
| [01-supplier-evaluation.md](01-supplier-evaluation.md) | Supplier identification, qualification, levels, performance evaluation, blocked list, survey, audit |
| [02-purchase-request-review.md](02-purchase-request-review.md) | Request registration, review, deal level and buying route, purchase models, purchase file structure |
| [03-minor-and-medium-purchase.md](03-minor-and-medium-purchase.md) | Quotations, price comparison, sealed opening for medium deals, selection, petty-cash purchase |
| [04-tender-and-major-deals.md](04-tender-and-major-deals.md) | Budget approval, method proposal, invitation, technical-commercial evaluation, opening, award |
| [05-award-order-and-contract.md](05-award-order-and-contract.md) | Award notification, purchase order, guarantees, kick-off meeting, payment requests, financial status |
| [06-expediting-inspection-and-delivery.md](06-expediting-inspection-and-delivery.md) | Periodic status, weighted progress, inspection notice, receipt, unloading check, close-out |
| [07-procurement-planning.md](07-procurement-planning.md) | Annual demand, plan packages, reverse scheduling, approval, monitoring |
| [samples/procurement-sample-data.json](samples/procurement-sample-data.json) | Synthetic sample data for demos and future seeds |

## Where reference procedures live in PEMS (decision)

PEMS has two places for reference material:

- **The in-app bilingual Help knowledge system.** This is the product home: `HelpArticle` with `ArticleType` Workflow, Concept or StandardReference, fa/en `HelpArticleTranslation`, and the Help Center pages `help` and `help-admin`.
- **`docs/`.** This holds the team's working documents.

Help content is currently seeded by C# seeders (`HelpKnowledgeSeeder`), so a new article needs code and a build. That conflicts with the definition-only goal (guideline chapter 4 section 7). So:

1. The procedure text is kept here now, as the reviewed source (SCRUM-993).
2. SCRUM-994 makes Help articles shippable as definitions and then ships these eight files as Workflow articles in a Procurement help category.

## Overlap with PEMS (2026-12-03)

Verdicts: **covered** (skip), **partial** (an existing issue was extended), **new** (new issue).

| Process element | PEMS today | Verdict | Issue |
|---|---|---|---|
| Supplier register, qualification, risk | `Vendor`, `VendorQualificationHistory`, `VendorRiskService`, vendor pages | covered | #763 |
| Interim and end-of-order performance evaluation, levels, level reduction, blocked list, survey, supplier audit | none | new | SCRUM-979 |
| Purchase request / indent | `MaterialRequisition`, `StoreRequisition`, pages `material-requisitions`, `store-requisitions` | covered | #428, #664 |
| Request review, deal level, buying route, purchase models, split-deal check | PO approval by amount only (`PurchaseOrderAuthorityRule`) | new | SCRUM-986 |
| Quotations and price comparison | `MaterialRequisitionQuotation`, `Tender`, `Bid` | covered | #429 |
| Petty-cash purchase | none | new (route); payment in finance | SCRUM-986, SCRUM-914 |
| Tender: invitation, bids, evaluation, negotiation, winner | `Tender`, `TenderInvitedVendor`, `Bid`, `BidEvaluation`, `BidNegotiation`, tender actions | covered | #759, #817 |
| Sealed opening minutes, committee minutes, award record, award letter | none | new | SCRUM-988 |
| Purchase order and approval by authority | `PurchaseOrder`, `PurchaseOrderLine`, `PurchaseOrderAuthorityRule` | covered | SCRUM-470 |
| Contract, kick-off meeting | `Contract`, `contract-schedule-kickoff`, `contract-kickoffs` | covered | #676 |
| Guarantees register | none | new | SCRUM-989 |
| Payment requests to finance, package financial status | finance issues planned | partial (scope comment added) | SCRUM-914 |
| Expediting: periodic status, weighted progress, bottleneck, history, inspection notice | none (only expeditor names on `VDRItem`) | new | SCRUM-990 |
| Inspection plans and records | `InspectionTestPlan`, `InspectionRecord` | covered (link to PO lines is in SCRUM-990) | #707 |
| Goods receipt, inspection release, OS&D, warehouse intake | `IrnReceipt`, pages `irn-receipts`, `irn-osd`, `warehouse-intake` | covered | #473, #655 |
| Annual procurement plan and unit annual demand | none (pre-procurement is shortage-driven) | new | SCRUM-991 |
| Process indicators and dashboard | procurement reports exist, not these indicators | new | SCRUM-992 |
| Purchase file folder structure | package record with communications and documents | covered | #736 |
| Reference procedures (this folder) | Help knowledge system, seeded by code | new | SCRUM-993, SCRUM-994 |
| Process map, maturity assessment, process status report, improvement plan | organisation management artefacts, not product features | out of scope | - |

Every new issue waits for the engine part it needs:

- user-built entity storage: SCRUM-34 and SCRUM-38;
- reference-data bindings for new lists.

None of them is built the old static way.

## Source handling

- The source documents were only read; nothing in them was changed.
- No company-identifying text is used here.
- No real records, supplier names, amounts, dates or indicator values are used here.
- Thresholds, weights, bands and lead times in the samples are invented and must be set by each customer.
