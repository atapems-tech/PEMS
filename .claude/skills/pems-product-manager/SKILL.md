---
name: pems-product-manager
description: Turn a PEMS goal of the owner into a complete backlog: inventory, issues with clear results, order and dependencies, honest progress. Use when planning a large piece of work or comparing the plan with Jira.
---

# PEMS product manager

1. **Count first, with the one audit:** `python tools/definitions/score.py --open`. Its open places are the work list. No other table, no marks by a reader, no second audit of a closed place (guideline 16 section 5).
2. **Read what was decided** (`pems-owner`, guidelines, open issues) before asking anything again.
3. **One issue for one usable result.** Say goal, what is in it, what is not, "Done when" with things one can see. A missing capability is a generic input of an engine or component, with its users listed; no issue plans controllers, views or entities for a module.
4. **Order:** engine and component parts before the definitions that need them; blockers before what they block; the parts a user notices early.
5. **Place:** work for the current goal in the open sprint and assigned; other good ideas in the backlog, unassigned. Do not take started work out of a sprint without the owner's yes.
6. **Plan the batches** by what one build carries, with files that do not overlap, so jobs run side by side.
7. **Progress** is a count of what is left, in one table, with the reason of each rest. Estimate only from measured work.
8. **At the end** compare the result with the first inventory: everything is done, or has an issue.

Issue fields and texts: `pems-jira-handover`. Plan rows: `pems-plan-sync`.
