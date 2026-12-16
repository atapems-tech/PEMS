---
name: pems-rebaselining
description: Restore product fidelity after a large refactor by translating a declared pre-refactor baseline through PEMS robust flexibility. Use only when an issue contains `## Rebaselining baseline` or the owner explicitly asks to rebaseline; not for ordinary feature work, QA or small regressions.
---

# PEMS rebaselining

Rebaselining is a temporary recovery workflow for the current definition-only refactor, and a reusable workflow for another project after a similarly large architectural refactor. It is not the normal development lifecycle. The permanent architecture is **Robust Flexible DEC** (guideline 10 section 0: data -> engines -> components, ladder use -> extend -> create); its ladder is **robust flexibility** in guideline 04 section 7, and Typed Baseline is its Extend step for a look.

## Outcome

Translate the declared reference product into today's architecture: preserve all baseline functionality and information relationships, minimize material layout/visual distance, and keep only owner-approved improvements. Do not restore the old implementation.

## Start

1. Read the issue's `## Rebaselining baseline` section, AGENTS.md, guideline 04 section 7, guideline 07 section 6a and [references/translation-map.md](references/translation-map.md) (how each baseline construct is written today). The issue description owns the reference hash, scope, environments, scenarios and allowed improvements.
2. Keep the issue In Progress until its complete parity manifest has no `Loss` or `Not comparable`. A linked Bug being merged or In Review is not acceptance.
3. Create the environment ledger and parity manifest from [references/parity-manifest.md](references/parity-manifest.md). Do not write credentials in either.
4. Build or refresh the cross-screen capability matrix before further implementation. Classify valid generic work already on `main` as a foundation candidate; do not undo it because it was delivered under a screen issue.
5. Rebaselining has two dependency layers: shared component/engine/interface foundation slices, then screen/workflow integration. A screen issue is blocked **row by row, not as a whole**: rows whose translation already exists (translation map, existing inputs) are integrated now; only rows that need a missing foundation wait for it (owner decision 2026-12-01).
5a. **Audit scope (owner decision 2026-12-02):** compare the baseline commit with current `main` for every minor or major change, in shared components and engines as well as screens. Fixes made before the rebaselining concept (for example the SCRUM-842..868 Bugs and SCRUM-846) are re-audited, never assumed right. The component audit lives in `docs/audit-snapshots/SCRUM-900/typed-baseline-component-audit.md`.
6. Never batch, claim or implement screen rebaselining Tasks together. Start one issue at a time, pull current `main`, and re-audit its declared capability or screen scope against the reference before relying on earlier findings.

## Progress and code effect (owner decision 2026-12-01)

A rebaselining Task must change the product, not only produce reports. Keep this section current in the issue description (and the plan row Report), updated with every merged slice:

```
## Rebaselining progress
Manifest rows: <total> | Parity restored: <n> | In work: <n> | Waiting for owner: <n> | Not comparable: <n>
Merged slices (code effect): PR #<n> <what changed: definition/component/engine/input> -> rows D-xxx
Open blockers: SCRUM-<n> <foundation gap>
```

- Every slice ends in a merged PR that changes definitions, registered components, engines, inputs or settings and closes manifest rows; an audit-only slice is allowed once at the start (manifest and translation of the scope) and must list the rows it found.
- A rebaselining Task moves to In Review only when its progress line shows no open row except owner-approved exceptions; until then it stays In Progress and its progress line shows the movement. Developers read code effect from the merged-slices list, not from the Task status.
- A Bug found during rebaselining links its Task and names its manifest rows; when the Bug merges, the Task's progress line is updated in the same step.

## Build the capability backlog first

1. Audit all declared rebaselining scopes read-only and map each reference capability to the closest component, engine, interface, input, setting or external-library wrapper.
2. Keep one matrix row per stable evidence ID with all consuming screens, current capability, gap, proposed foundation issue, dependencies and collision surface (shared files, registry, schema, contract and manifests).
3. Create or extend one foundation issue per coherent shared capability. It owns generic backward-compatible inputs/settings and acceptance across every known consumer, never a private screen exception.
4. Link foundation dependencies with Jira `blocks` relationships and plan dependencies. Do not run foundation issues concurrently when their collision surfaces overlap.
5. Link every screen/workflow issue to the foundation issues its rows need. Integrate the rows that do not need them at once; a row that needs a foundation waits for that foundation's merged slice.
6. During screen integration, change definitions/inputs/settings and collect parity evidence. If shared code must change, do it as a foundation slice (own commit and tests, generic input with a backward-compatible default, every known consumer checked), merge it, pull `main`, and continue the screen. The same agent may deliver the foundation slice and the screen rows; what matters is that the shared change is generic and tested on its own.

## Standing owner decision: parity is pre-approved (owner decision 2026-12-01)

The owner's standing instruction is: **get back every feature and capability of the baseline, except where the current product is already better, by translating the baseline into the current engines, registered components, inputs and settings.** Code changes stay inside robust flexibility (guideline 04 section 7): components, engines, settings and inputs may grow; no screen-specific code, no restored old implementation.

So the two owner gates are **exception gates, not start gates**:

1. Give every observed, suspected or missing comparison a stable difference ID in the parity manifest (old/current evidence, affected capability, confidence).
2. **Default disposition: `Parity required`.** A row that restores baseline behaviour, information or layout is approved by the standing decision and is implemented without waiting. Only these rows wait for an explicit owner disposition: a proposed `Approved improvement` that changes behaviour or information hierarchy, a proposed `Owner-approved exception` (dropping a baseline capability), and a row whose evidence is missing (`Not comparable` until rechecked).
3. **Default solution: the translation map.** A solution that uses a row of [references/translation-map.md](references/translation-map.md), or adds an optional backward-compatible input to the closest existing capability, is approved. Only these solutions wait for the owner: creating a new registered capability that changes the architecture, restoring an external library, or a change with a material side effect on other consumers. Creating a new generic component/engine input that fits the architecture is reported in the Jira comment, not waited on.
4. Work in priority order: (a) lost functions and data (actions, workflows, validations, links, exports), (b) lost information relationships (tabs, related tables, KPIs, details), (c) layout and visual distance. A new difference found later is added to the manifest with the same defaults; it never stops the work already approved.

## Reuse the comparison environments

- Keep the reference source and build immutable. Reuse the build while the declared baseline hash is unchanged; never migrate its database with current code.
- Rebuild current code for every relevant slice. Reuse its dedicated seeded rebaseline database only while its schema version and fixture integrity are known; record both. Recreate it from the recorded seed when uncertain.
- Keep reference and current ports, databases, fixture identities, roles, languages and viewports separate and stable so later rebaselining tasks do not repeat setup.
- **One environment per session (SCRUM-931).** Start the comparison from your own worktree with `npm run rebaseline:local`. Your session (the worktree folder name, or `-Session`) gets:
  - its own ports;
  - its own current database `PEMS_AUDIT_REBASE_<SESSION>`;
  - its own state and logs;
  - its own host names `<session>-old.localhost` and `<session>-new.localhost`. Open these, not `127.0.0.1`, so the two sign-ins do not push each other out.

  Stop it with `npm run rebaseline:stop` from the same worktree: it stops only your apps. Never stop or reuse another session's apps, ports or database. Details are in `tools/rebaseline/README.md`.
- Before a comparison, prove that both sides use the intended SHA, database, role, language, viewport and equivalent data. Otherwise the verdict is `Not comparable`.

## Work one bounded capability or integration corner at a time

1. Select a small but representative region or workflow.
2. Inventory its baseline regions, controls, actions, states, layout relationships and responsive behavior before editing current code.
3. Audit the reference's external libraries and any custom rebuild in current code first. A suitable reference library is restored unmodified behind one PEMS-owned interface or registered wrapper component; product callers never use it directly. An unsuitable library goes to the owner solution gate with alternatives. Library recovery has priority over visual polish and ordinary gaps.
4. Apply the standing owner decision above: parity rows and translation-map solutions go ahead; only improvements, exceptions, missing evidence and architecture changes wait for the owner.
5. Map each item to an engine, registered component, interface, input or setting with the translation map. A shared-code change is always its own foundation slice (own commit, tests, every consumer), never hidden inside a definition change.
6. In a foundation slice, apply robust flexibility in order: use an existing capability; modify the closest reusable capability; create a new registered generic capability only when the need has no coherent existing home. A new or apparently screen-specific type/state is first a named controlling input on the closest component, with a backward-compatible default and conditional internal behavior. Never add a route/key/consumer exception or specialized fork. The one exception is the **screen mode** (step 6a).
6a. **Typed Baseline (owner decision 2026-12-02, guideline 02 section 1).** The component's default goes back to its baseline look and behaviour (improvements made since the baseline are kept). Where the baseline showed the same component differently on different screens, the screen sets the component's `variant` (and, for scale or density, a `size`) with a **general** name (`default`, `plain`, `minimal`, `outline`, `solid`, `compact`, `card`, `pills`, `underline`, `icons`, `toolbar`, `collapsible`, `strip`, `buttons`, `heatmap`; sizes `sm`, `md`, `lg`), never a screen name; no variant, or `default`, is the baseline (SCRUM-1024: the look input was called `type` before). This is how every look gap between a component and a screen is closed: an existing variant first; when none fits, add a general-named variant to the component (safely extend). The screen sets it in its definition; the component maps it in one variant table and scopes its CSS with `[data-pems-variant]`/`[data-pems-size]`. Missing tabs, sections, KPIs and actions are restored with the engines, not with variants.
7. Add shared-layer tests, registry/catalog entries, samples and documentation for all known consumers. Merge the safe foundation slice immediately and pull merged `main`.
8. **Side-effect check** after every slice that changed a component: grep the definitions for every other consumer of that component, check the manifest/golden output is unchanged for them, and spot-check one other consumer in the browser beside its own baseline. A side effect found is put behind a type, or the default is corrected to the baseline, before anything else.
9. With the needed foundation slices merged, change the screen's definitions/inputs/settings. Compare the integrated corner beside the reference using the same scenario; save old, new-before and new-after evidence and update every manifest verdict.
10. If integration reveals another shared gap, deliver it as a foundation slice (step 6 of the capability backlog) or record a foundation issue when it is large; continue the other rows meanwhile. The screen stays In Progress until its full matrix passes.

## Learn without making the workflow heavy

After each corner, record setup time, comparison time, missing evidence, repeated commands and false comparisons. Automate only repeated deterministic work. Update this skill and the guidelines from observed failures or savings, not hypothetical cases.

Stop and ask the owner when the baseline is missing or contradictory, a proposed improvement materially changes product behavior/information hierarchy, or the required capability cannot fit robust flexibility without changing the architecture.
