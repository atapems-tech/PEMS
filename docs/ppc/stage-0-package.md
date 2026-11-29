# PEMS PPC Stage 0 Package (SCRUM-561, SCRUM-562, SCRUM-563, SCRUM-564)

Date: 2026-11-29
Owner: Saber (`saberahmadi48`)
Branch: `feature/SCRUM-561-ppc-stage0-saber`
Architecture Baseline: PEMS Definition-Only Platform (`main` @ `20eae6fd`)

---

## 1. Pass 1 — Functional & Manufacturing Audit (`SCRUM-561`: Process, Discrete, Hybrid)

### Verified Existing Capabilities (in codebase today)
- **Production Orders (`ProductionOrder`, `ProductionOrderService`)**: Full lifecycle `Draft -> Planned -> Released -> InProgress -> Completed -> Closed` (plus `OnHold`, `Cancelled`), definition pages `production-orders.json`, `production-order-details.json`, and 8 workflow actions/forms.
- **Production Runs & Execution (`ProductionRun`, `ProductionRunService`)**: `Create`, `Start`, `Pause`, `Resume`, `Hold`, `Complete`, `Cancel`, `RecordInput`, `RecordOutput`, `RecordLoss`, `PostInputToInventory`, `PostOutputToInventory`, `LogEvent`, `AdvanceBatch`.
- **Batch Traceability & Quality Gate (`ProductionBatch`, `ProductionInventoryQualityGateTests`, `InventoryBatchTraceabilityTests`)**: `SubmitQC`, `Release`, `Reject`, `Block`, `Unblock` with batch-linked inventory posting and idempotency (`ProductionPostingIdempotencyTests`).
- **Downtime, Targets & Shift Handover**: `ProductionDowntimeEvent`, `ProductionTarget`, `ProductionWorkCenter`, `ShiftDefinition`, `ShiftHandover` with definition pages `production-dashboard`, `shift-handovers`, `shift-handover-details`.

### Verified Functional Gaps (for full ISA-95 / Process + Discrete + Hybrid PPC)
1. **Master Recipe / BOM & Routing**: No `BillOfMaterials` / `ProductionRecipe` / `ProductionRouting` entity yet (inputs/outputs are recorded ad-hoc per run without planned standard ratios or variance calculation).
2. **Master Production Schedule (MPS) & Capacity Planning (CRP)**: `ProductionTarget` tracks targets, and `ProductionWorkCenter` exists, but there is no finite/infinite capacity calendar, work-center load profile, or Gantt/timeline scheduling board.
3. **Material Requirements Planning (MRP) / Shortage Check**: `MaterialStockService` and `ReplenishmentRecommendationService` exist, but there is no automated pre-release material availability check (ATP/shortage) linked to `ProductionOrder` release.
4. **OEE & Plan-vs-Actual Analytics**: `OperationsReportServiceTests` covers basic operations reporting, but standardized OEE (`Availability × Performance × Quality`) by work center / shift / product is not yet exposed as a definition dashboard.

---

## 2. Pass 2 — Architecture, Reuse & Standards Review (`SCRUM-562`)

- **Definition-Only Compliance (100%)**: Every new PPC screen MUST be built strictly via `Page`, `Form`, `Action`, `DataSource`, and `Route` definitions + existing `PEMS.UI` components (`pems-grid`, `pems-record-view`, `pems-stepper`, `pems-tabs`, `pems-chart`, `pems-timeline`). Zero new static Razor views or per-screen controllers.
- **Reuse Map**:
  - **Inventory & Batch**: Reuse `IMaterialStockService` & `ProductionPostingIdempotencyTests` patterns.
  - **Equipment & CMMS**: Link `ProductionWorkCenter` directly to `Equipment` / `FunctionalLocation` and `ProductionDowntimeEvent` to `WorkOrder` (already modeled in `PEMS.Domain`).
  - **Quality & Approvals**: Reuse `WorkflowPlatform` + `ProductionBatch` QC gates (`SubmitQC` / `Release` / `Block`).
  - **Standards Alignment**: ISA-95 Level 3 (MOM/MES: Production Scheduling, Dispatching, Execution, Tracking, Performance Analysis) and ISO 22400 (OEE KPIs).

---

## 3. Pass 3 — Independent Evidence Verification (`SCRUM-563`)

Every claim above was verified directly against `main` (`20eae6fd`) via `graphify` (`47,289` nodes) and filesystem inventory:
- **Domain entities verified (10 production + 4 shift)**: `PEMS.Domain/Entities/Production*.cs`, `Shift*.cs`.
- **Services verified (5)**: `PEMS.Persistence/Servises/ProductionOrderService.cs`, `ProductionRunService.cs`, `ProductionDowntimeService.cs`, `ProductionTargetService.cs`, `ShiftHandoverService.cs`.
- **Definitions verified (7 pages + 25+ actions/forms)**: `PEMS.Persistence/Definitions/System/page/core/production-*.json`, `shift-handover*.json`.
- **Tests verified (8 test classes)**: `ProductionOrderServiceTests`, `ProductionRunServiceTests`, `ProductionDowntimeServiceTests`, `ProductionTargetServiceTests`, `ProductionInventoryQualityGateTests`, `ProductionPostingIdempotencyTests`, `InventoryBatchTraceabilityTests`, `OperationsReportServiceTests`.

---

## 4. Stage 0 Package & Gate Review (`SCRUM-564`)

### Recommended Phased Delivery Roadmap (Definition-Only Slices)
- **Stage 1 (Foundation — BOM/Recipe & Variance)**: Add `ProductionRecipe` / `BomItem` entities (via new EF migration), standard-vs-actual input/output variance on `production-run-details`, and definition pages/forms.
- **Stage 2 (Planning — MPS, Work-Center Capacity & MRP Shortage Check)**: Work-center capacity calendar, pre-release material shortage check against `MaterialStockService`, and visual schedule timeline.
- **Stage 3 (Control — OEE & Shift Analytics)**: ISO 22400 OEE (`Availability × Performance × Quality`) dashboard built purely on `pems-chart` + `pems-grid` definitions.

### Owner Decision Register (Gate Review)
| ID | Decision | Recommended Option |
|---|---|---|
| D1 | Primary manufacturing mode for Stage 1 | Hybrid (Process-first recipe/yield ratios + Discrete BOM support) |
| D2 | Pre-release material shortage behavior | Soft warning with override permission (never hard-block emergency runs) |
| D3 | Stage 1 first vertical slice | `ProductionRecipe` / `BomItem` + planned-vs-actual variance on `production-run-details` |
