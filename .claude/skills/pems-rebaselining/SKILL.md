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
4. Rebaselining Tasks may be created from a portfolio audit, but never batch, claim or implement them together. Start one Task at a time, pull current `main`, and re-audit its declared scope against the reference before relying on earlier findings.

## Two owner gates before implementation

The proposal is a two-stage decision packet. Read-only setup, audit and evidence capture are allowed before approval; code, definitions, migrations and component manifests are not.

1. Give every observed, suspected or missing comparison a stable difference ID. Present the complete challenge register with old/current evidence, affected capability or information relationship, confidence and missing evidence.
2. Get an explicit owner disposition for every ID: `Parity required`, `Approved improvement`, `Owner-approved exception`, `Not a difference`, or `Evidence missing / recheck`. Record the reason/date for an exception. Silence is not approval; missing evidence remains `Not comparable`.
3. After all rows are classified, present a complete solution plan for the rows requiring work: existing candidates, use/modify/create decision, controlling input/setting, affected consumers, backward-compatible default, external-library decision, dependencies, side effects, tests/evidence, effort and proposed order.
4. Ask the owner to complete, change and prioritize the solutions. Implement only after the owner explicitly approves the final scope and order. A new difference returns to step 1; a materially changed solution or architecture returns to step 3.

## Reuse the comparison environments

- Keep the reference source and build immutable. Reuse the build while the declared baseline hash is unchanged; never migrate its database with current code.
- Rebuild current code for every relevant slice. Reuse its dedicated seeded rebaseline database only while its schema version and fixture integrity are known; record both. Recreate it from the recorded seed when uncertain.
- Keep reference and current ports, databases, fixture identities, roles, languages and viewports separate and stable so later rebaselining tasks do not repeat setup.
- Before a comparison, prove that both sides use the intended SHA, database, role, language, viewport and equivalent data. Otherwise the verdict is `Not comparable`.

## Work one bounded corner at a time

1. Select a small but representative region or workflow.
2. Inventory its baseline regions, controls, actions, states, layout relationships and responsive behavior before editing current code.
3. Audit the reference's external libraries and any custom rebuild in current code first. A suitable reference library is restored unmodified behind one PEMS-owned interface or registered wrapper component; product callers never use it directly. An unsuitable library goes to the owner solution gate with alternatives. Library recovery has priority over visual polish and ordinary gaps.
4. Run the two owner gates above. Do not infer approval from the issue, an earlier task or a partial reply.
5. Map each approved item to an engine, registered component, input or setting.
6. Apply robust flexibility in order: use an existing capability; modify the closest reusable capability; create a new registered generic capability only when the need has no coherent existing home. A new or apparently screen-specific type/state is first a named controlling input on the closest component, with a backward-compatible default and conditional internal behavior. Never add a route/key/consumer exception or specialized fork.
7. Add shared-layer tests, registry/catalog entries, samples and documentation. Then change the screen input/setting.
8. Compare the integrated corner beside the reference using the same scenario. Save old, new-before and new-after evidence and update every manifest verdict.
9. Merge each safe generic slice immediately, pull merged `main`, and continue from it. The parent remains In Progress until its full matrix passes.

## Learn without making the workflow heavy

After each corner, record setup time, comparison time, missing evidence, repeated commands and false comparisons. Automate only repeated deterministic work. Update this skill and the guidelines from observed failures or savings, not hypothetical cases.

Stop and ask the owner when the baseline is missing or contradictory, a proposed improvement materially changes product behavior/information hierarchy, or the required capability cannot fit robust flexibility without changing the architecture.
