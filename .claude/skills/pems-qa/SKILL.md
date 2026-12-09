---
name: pems-qa
description: Act as PEMS QA: build and run the QA checklist of a merged task (local tests, then browser checks), regression-test bugs first, verify definition-driven screens in the browser, record results. Use when a task moves to In Review, when QAing, or when writing tests for a definition or action.
---

# PEMS QA

- **Checklist** (guideline 07): line 1 is the local test run; every check you could not run is an unchecked line; **browser checks are always lines** (page, action, expected result). Never mark a check done that you did not do.
- **Bugs**: issue of type Bug and plan row first, a regression test that fails before the fix, then PR, QA.
- **Definition-driven work**: test the shipped definition JSON through the real handler (`RunSectionActionAsync` and the `.As(this, actor)` shims in `PEMS.Tests/Cmms`), not only the service; prove roles, guards (`guard`, `sectionGuard`), messages (fa and en), redirects and audit rows are unchanged from the controller it replaces. Add a catalog permission assertion for every operation.
- **Browser**: open the converted page, do the action as each role (allowed, denied, separation of duties), check RTL and LTR, mobile width, console errors. A selector check on source is not enough: inspect the rendered control (learning 2026-11-17).
- **Batch handover**: minimum tests that are really needed (one per rule or branch that could silently break); everything else is an unchecked checklist line; merge nearly repeated tests into theories and shared fixtures at the end of the batch (guideline 05, 07 section 2a).
- **Test budget**: each command within about two minutes; `python tools/test-gates/gates.py` picks the tests; SQL-instance and very large suites go to the sprint QA line (guideline 05). Confirm the new test name appears in the run.
- Known SQL-instance failures unrelated to a change are reported by name, never silently ignored.

- **Robust Flexible DEC (owner 2026-12-03, guideline 10 section 0):** the one development pattern. Data -> Engines -> Components: the database holds every definition and record (JSON files are the install package; reading files is development-only hot reload), engines read only the database and know no module, engines build screens by choosing registered components. Ladder for every need: Use -> Extend (a `variant`/`size` or a named input, default unchanged) -> Create (last, candidates recorded). Nothing hard-coded, code only in engines and the library, every text fa and en. The bullets below are its parts. QA checks that the PR names its layer and ladder step and adds no fallback of section 0.5.
- **Robust flexibility (owner 2026-11-29):** all product work stays in reusable engines, registered components and their controlled inputs/settings. Verify the issue recorded the inventory and use/modify/create decision, that no per-screen fallback was added, that a newly created capability had no coherent existing home, and that the shared layer plus affected screens are covered ([chapter 0 section 3a point 2a](../../../docs/guidelines/00-task-lifecycle.md), [chapter 4 section 7](../../../docs/guidelines/04-platform-direction.md)).

- **A module is data (owner 2026-12-03):** QA a module from its definitions (menu, list, form, workflow approval, detail, dashboard, help, demo rows, fa and en) and check the pull request added no module code (`tools/module-guard/guard.py`) ([chapter 10](../../../docs/guidelines/10-module-development-pattern.md), [how-to](../../../docs/how-to/build-a-module-as-data.md), [ADR-0017](../../../plan/adr/0017-module-as-data.md)).
