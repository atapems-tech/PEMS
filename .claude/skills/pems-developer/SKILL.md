---
name: pems-developer
description: PEMS developer entry: where the rules are, the always-on constraints (no hand-written UI markup, no logic in controllers, offline, migrations only, specific git add), and the order of a task. Use at the start of any coding task.
---

# PEMS developer

Order: read AGENTS.md and docs/guidelines/README.md (chapters 0, 1, 6 always) -> Jira issue and dependencies -> plan row -> branch `feature/SCRUM-n-name-<person>` -> code -> `python tools/test-gates/gates.py` -> PR (title and commit `SCRUM-n: summary (<person>)`, trailers per the session attribution) -> merge (squash, delete branch) -> Jira In Review plus QA checklist -> guideline update if durable.

Always: components from `PEMS.UI` only; no controller logic (services plus definitions, skill `pems-definition-engineer`); schema only by new migrations (skill `pems-migration-guard`); offline (no CDN or telemetry); settings in `env/*.env`, secrets in `*.secrets.env`; `git add <path>`; research and library before hand-written code; Persian-first strings via resources or TranslatableText (skill `pems-localization`).

Roles: owner decisions `pems-owner`; planning `pems-product-manager`; board and review `pems-scrum-master`; checks `pems-qa`; definitions `pems-definition-engineer`.

- **Robust Flexible DEC (owner 2026-12-03, guideline 10 section 0):** the one development pattern. Data -> Engines -> Components: the database holds every definition and record (JSON files are the install package; reading files is development-only hot reload), engines read only the database and know no module, engines build screens by choosing registered components. Ladder for every need: Use -> Extend (a `variant`/`size` or a named input, default unchanged) -> Create (last, candidates recorded). Nothing hard-coded, code only in engines and the library, every text fa and en. The bullets below are its parts. Every PR carries the line `Robust Flexible DEC: layer = ...; ladder = ...; texts fa+en: yes`.
- **Robust flexibility (owner 2026-11-29):** all product work stays in reusable engines, registered components and their controlled inputs/settings. Inventory, use an existing capability, safely modify the closest one, then create a new registered generic capability only when the need has no coherent existing home; never add a per-screen fallback. Name the layer and reuse/modify/create decision in the issue, fix it once for every screen, and regression-test that layer ([chapter 0 section 3a point 2a](../../../docs/guidelines/00-task-lifecycle.md), [chapter 4 section 7](../../../docs/guidelines/04-platform-direction.md)).

- **A module is data (owner 2026-12-03):** a module is only definitions shipped into the database (record types, lists, forms, pages, data sources, actions, routes, menu, workflow, permission sets, help). You write engine or library code only when no definition can express the need, generically, declared `engine-change: SCRUM-n`; run `python tools/module-guard/guard.py --base origin/main` before every push ([chapter 10](../../../docs/guidelines/10-module-development-pattern.md), [how-to](../../../docs/how-to/build-a-module-as-data.md), [ADR-0017](../../../plan/adr/0017-module-as-data.md)).
