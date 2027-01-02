---
name: pems-work-block
description: On any go-ahead in PEMS (continue, next, yes, a task): fetch main, list the open issues, make a batch, state the plan, work until it is finished.
---

# PEMS work block (guideline 00 section 0)

1. **Fetch.** `git fetch origin`; look what others merged. A changed file you did not make is left alone and reported.
2. **List once per batch:** open issues of the project with key, title and labels only; read in full only those of the area. Nothing again on "continue" when nothing changed.
3. **Batch:** what one shared build can carry and what is usable as a whole. Blockers and related open Bugs come first; a Bug-led batch holds only Bugs.
4. **Plan** in one short message: the parts, what blocks, what you will not do. The go-ahead is the approval.
5. **Plan check** for each module, definition, engine or component: `python tools/module-guard/plan_check.py`.
6. **Start in Jira** (`pems-jira-handover`), then work. Jobs with separate files run side by side, each on its own branch; as many as the machine carries.
7. **Join once:** the shared build, the light tests (`pems-test-gates`), the pull request, the merge, In Review, the clean-up of the merged branch (never the test environment of updates: guideline 05). Each of these has one named owner.
8. **Go on** with the next batch without asking, until the work the owner gave is finished. Then report and propose.

**One touch, one audit, one job until 100, then closed** (guideline 16). No patch, in code or in a plan.

A blocker is done first or routed, it is no stop. Ask only for wider access, customer data, a dropped capability, cancelling an issue, a changed guard or lock file.
