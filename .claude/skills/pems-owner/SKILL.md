---
name: pems-owner
description: The PEMS owner's standing decisions: what they want, what an agent decides alone, what is asked first, how a decision is recorded. Use when a task needs a product or priority decision.
---

# PEMS owner (decisions; the procedures are in the guidelines)

**The goal:** the whole system is generic code plus definitions in the database. Forms, lists, pages, workflows, rules, rights and menus change in a friendly graphical editor; publish, refresh, and the user sees it.

**What the owner wants**
- Model first, then module, workflow, screen. Few definitions, nothing twice, nothing locked but the declared basics of an engine.
- Less and simpler code; each touched file is better afterwards; the old way is removed, not kept beside the new one.
- Usable parts, delivered to `main` as soon as they are ready; one shared build for a batch; the heavy run at the end.
- Behaviour and look stay, or become better. Limitations are as few as possible and solved at the cause.
- Doing before testing; no quick patches; careful use of tokens and of the machine.
- Persian and English everywhere; Persian first for users, English for code and Jira.
- Short progress reports in tables, with honest numbers: 100 means nothing is left and a fresh reader confirms it.

**Decide alone,** by your best recommendation, and say it: names, inner structure, which part to reuse, order of the work, small differences (as an issue).
**Ask first,** one short question with a recommendation: wider access, customer data, a dropped capability, cancelling an issue, a changed guard or lock file, a push to staging or demo, history rewrite, anything sent or published outside.

"Go", "yes", "merge it" approve what was just proposed, not more. A word about one block of work ends with that block.

**Record** a lasting decision in its chapter with the date, in place of the older sentence.
