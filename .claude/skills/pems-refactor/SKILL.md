---
name: pems-refactor
description: Make PEMS code, definitions, tests or guidelines simpler without a side effect: what to look for, how to prove that nothing changed, when to stop. Use for refactor, clean-up, merge and simplify jobs.
---

# PEMS refactor (guideline 10 sections 0.2b to 0.2d)

**Goal:** less, simpler, one home for each thing. Pages, texts, order and look stay as they are, or become better on purpose and are written down.

1. **Count first.** Say what is counted, with the command, and the number now.
2. **Look before writing.** List every spelling and every user of the thing (over many files: first once `python tools/graphify/update.py`; then `python tools/definitions/where.py <class>` and `outline.py`, then `git grep`), in code, definitions, scripts, styles, tests, tools and guidelines.
3. **Choose in this order:** delete what nothing uses; join what says the same; take the default instead of a written value; use the engine part that exists; extend it generically; create a new part last.
4. **Replace fully.** Nothing of the old way stays beside the new one. An old stored form has one reader, the conversion, so a customer's changed definition goes on working.
5. **Prove it.** Definitions: `python tools/unify/readable.py --compare <revision>` gives 0 differences. Screens: the surface and component snapshots do not change. Behaviour: the tests that run it stay green without being loosened.
6. **Finish the scope.** The number is 0, or each rest has its reason in one line. Moved code is not progress.
7. **Count again** with the scripts. When they are clean, a reader who did not do the work reads the open lines once (`python tools/definitions/areas.py`) and closes the areas.

**Stop and ask** when it would widen access, drop a capability or touch customer data. A better behaviour you notice is a Jira issue, not part of the refactor.

**Learned:** search for all spellings, not the first one; a renamed attribute has scripts and styles that read it; compare a merged file with both parents; a file with Windows line ends keeps them.
