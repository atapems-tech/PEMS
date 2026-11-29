---
name: pems-rebaselining
description: Restore product fidelity after a large refactor by translating a declared pre-refactor baseline through PEMS robust flexibility. Use only when an issue contains `## Rebaselining baseline` or the owner explicitly asks to rebaseline; not for ordinary feature work, QA or small regressions.
---

# PEMS rebaselining

Rebaselining is a temporary recovery workflow for the current definition-only refactor, and a reusable workflow for another project after a similarly large architectural refactor. It is not the normal development lifecycle. The permanent architecture is **robust flexibility** in guideline 04 section 7.

## Outcome

Translate the declared reference product into today's architecture: preserve all baseline functionality and information relationships, minimize material layout/visual distance, and keep only owner-approved improvements. Do not restore the old implementation.

## Start

1. Read the issue's `## Rebaselining baseline` section, AGENTS.md, guideline 04 section 7 and guideline 07 section 6a. The issue description owns the reference hash, scope, environments, scenarios and allowed improvements.
2. Keep the issue In Progress until its complete parity manifest has no `Loss` or `Not comparable`. A linked Bug being merged or In Review is not acceptance.
3. Create the environment ledger and parity manifest from [references/parity-manifest.md](references/parity-manifest.md). Do not write credentials in either.

## Reuse the comparison environments

- Keep the reference source and build immutable. Reuse the build while the declared baseline hash is unchanged; never migrate its database with current code.
- Rebuild current code for every relevant slice. Reuse its dedicated seeded rebaseline database only while its schema version and fixture integrity are known; record both. Recreate it from the recorded seed when uncertain.
- Keep reference and current ports, databases, fixture identities, roles, languages and viewports separate and stable so later rebaselining tasks do not repeat setup.
- Before a comparison, prove that both sides use the intended SHA, database, role, language, viewport and equivalent data. Otherwise the verdict is `Not comparable`.

## Work one bounded corner at a time

1. Select a small but representative region or workflow.
2. Inventory its baseline regions, controls, actions, states, layout relationships and responsive behavior before editing current code.
3. Map every item to an engine, registered component, input or setting.
4. Apply robust flexibility in order: use an existing capability; modify the closest reusable capability; create a new registered generic capability only when the need has no coherent existing home. Record candidates and the reason before creating. Never add a per-screen fallback.
5. Add shared-layer tests, registry/catalog entries, samples and documentation. Then change the screen input/setting.
6. Compare the integrated corner beside the reference using the same scenario. Save old, new-before and new-after evidence and update every manifest verdict.
7. Merge each safe generic slice immediately, pull merged `main`, and continue from it. The parent remains In Progress until its full matrix passes.

## Learn without making the workflow heavy

After each corner, record setup time, comparison time, missing evidence, repeated commands and false comparisons. Automate only repeated deterministic work. Update this skill and the guidelines from observed failures or savings, not hypothetical cases.

Stop and ask the owner when the baseline is missing or contradictory, a proposed improvement materially changes product behavior/information hierarchy, or the required capability cannot fit robust flexibility without changing the architecture.
