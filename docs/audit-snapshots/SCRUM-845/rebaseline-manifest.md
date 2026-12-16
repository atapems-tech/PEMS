# SCRUM-845 rebaselining manifest

## Environment ledger

| Side | SHA | Worktree/build | Port | Database | Schema/migration | Seed/fixture version | Role/user | Language | Viewport |
|---|---|---|---:|---|---|---|---|---|---|
| Reference | `1cb3670a8d9f48ef40f68bbd988eaf87aa20f510` | `wt-old`; reusable Release build | 5102 | `PEMS_AUDIT_OLD` | immutable; never migrated by current code | existing SCRUM-845 audit fixture; validation pending before next comparison | audit administrator | fa/en | 1366 px and 375 px |
| Current before pilot | `20eae6fdf2d4aa1711bc52ca462e937333845482` | `PEMS-wt-845`; rebuild for the pilot comparison | 5103 | `PEMS_AUDIT_REBASE` | current migration/version validation pending | recreate from the recorded audit seed if fixture integrity cannot be proved | same logical role and fixture identity as reference | fa/en | 1366 px and 375 px |

The reference source, build and database remain immutable while the declared reference SHA is unchanged. The current build is disposable. The current database may be reused only after its schema version and fixture integrity are recorded; otherwise it is recreated without touching `PEMS_AUDIT_OLD`. No credentials belong in this file.

## Pilot parity manifest

| Screen/scenario | Baseline item | Semantic, functional and layout contract | Old evidence | Current evidence | Layer and capability mapping | Decision | Verdict | Issue/PR | After evidence |
|---|---|---|---|---|---|---|---|---|---|
| Letter compose, populated, fa desktop | Main/sidebar composition | Primary authoring regions form the fluid main column; details, response and approval form a narrower aside; columns stack at the reference breakpoint. | `compose-old-fa-desktop.jpg` | `compose-new-fa-desktop.jpg` | form engine + existing registered `row`/`col` components + region/span descriptor inputs | modify `PemsForm` and `FormDefinition`; use `PemsRow` and `PemsCol` | Restored | SCRUM-845 (PR #667, #673, #680) | checked 2026-12-02 on the audit site (fa desktop, reply to RB-INT-002): main column and aside, card sections, two-column sender and details |
| Letter compose, populated, fa desktop | Card-like form sections | Every semantic region has a visible surface, border, radius, spacing and heading relationship; the converted form must not flatten sections into one long field stream. | `compose-old-fa-desktop.jpg` | `compose-new-fa-desktop.jpg` | registered `form-section` composed with existing registered `content-card`; presentation input | modify `PemsFormSection` options; use `PemsContentCard` | Restored | SCRUM-845 (PR #667, #673, #680) | checked 2026-12-02 on the audit site (fa desktop, reply to RB-INT-002): main column and aside, card sections, two-column sender and details |
| Letter compose, populated, fa desktop | Section placement | Sender, recipients and message belong to the main authoring flow; details and workflow controls belong to the aside. | `compose-old-fa-desktop.jpg` | `compose-new-fa-desktop.jpg` | section `region` input resolved by the form engine | modify section descriptor and engine | Restored | SCRUM-845 (PR #667, #673, #680) | checked 2026-12-02 on the audit site (fa desktop, reply to RB-INT-002): main column and aside, card sections, two-column sender and details |
| Letter compose, populated, fa desktop | Section field density | Each section can choose one or two field columns without changing the whole form or adding screen CSS. | `compose-old-fa-desktop.jpg` | `compose-new-fa-desktop.jpg` | section `columns` input passed to the existing registered `form-section` | modify section descriptor and component input | Restored | SCRUM-845 (PR #667, #673, #680) | checked 2026-12-02 on the audit site (fa desktop, reply to RB-INT-002): main column and aside, card sections, two-column sender and details |
| Letter compose, fa/en mobile | Responsive stacking and direction | Regions stack into one readable column at phone width and preserve logical RTL/LTR order without physical left/right CSS. | `compose-old-fa-mobile.jpg`, `compose-old-en-mobile.jpg` | `compose-new-fa-mobile.jpg`, `compose-new-en-mobile.jpg` | existing `col` breakpoint behavior and logical component CSS | use existing capability after region mapping | Equivalent | SCRUM-845 | checked 2026-12-02 at 375 px, fa: one column, rtl, no sideways scroll (en desktop checked in the same run) |
| Letter compose, populated | Sticky actions | Save, preview, cancel and submit remain visible and functional at the viewport edge. | `compose-old-fa-desktop.jpg` | `compose-new-fa-desktop.jpg` | existing `stickyActions` form input and action-bar rendering | use existing capability | Restored | SCRUM-845 | checked 2026-12-02: all buttons in the bar; at 375 px the bar wrapped to three rows and fields painted over it, fixed in the shared `pems-actionbar--sticky` style (z-index) |

## Capability decision

- Existing candidates: `form`, `form-section`, `content-card`, `row`, `col`.
- Reuse: `content-card`, `row` and `col` already own the required generic surface and responsive layout behavior.
- Modify: the form descriptor and `form` engine need named regions; `form-section` needs optional card presentation and per-section columns.
- Create: no new registered component is justified for this pilot.
- Backward compatibility: absent new inputs must render the existing stack/plain-section output unchanged.

## Corner learning note

- Corner and why it was representative: letter compose combines long forms, semantic sections, asymmetric desktop composition, RTL/LTR and responsive stacking.
- Setup reused: immutable `wt-old`, reference SHA/build, existing old/new-before snapshots and isolated audit database names.
- Time spent on setup / inventory / implementation / comparison: existing reference assets and snapshots were reused; the first generic implementation plus focused build/tests completed in this work block; integrated comparison pending.
- Existing capabilities reused: registered `row`, `col`, `content-card`, `form`, `form-section`, sticky actions.
- Capabilities modified: form descriptor/validator, registered form engine and registered form-section options; defaults remain backward-compatible.
- Capabilities created and why no existing home was coherent: none.
- Repeated deterministic work worth automating: manifest recording rewrites every approved snapshot; keep the existing cleanup step that retains only semantically changed manifests.
- Guideline or skill correction supported by evidence: pending after the integrated comparison.
