---
name: pems-developer
description: Start of any PEMS coding task: the order of the work, the rules that are always on, and which skill holds which part. Read it before the first edit.
---

# PEMS developer

**The pattern (guideline 10 section 0):** definitions in the database -> generic engines -> registered components. A module is only definitions: the **model** first (fields, lists, forms, detail page, rules, access, workflow), then the **module** (screens over several models, rights, shared parts). For every need: use, extend, create, in this order.

**Order of a task**
1. AGENTS.md, then the chapters it names for your work. Where things are: `docs/how-to/find-your-way.md` and `python tools/definitions/where.py <words, class or action key>`; what stands in a file: `python tools/definitions/outline.py <class or definition>`, then read only those lines. The Jira issue and what blocks it (`pems-jira-handover`).
2. `python tools/module-guard/plan_check.py <plan or module key>`: each need fits a definition, or is a generic input of an engine or component.
3. Branch `feature/SCRUM-n-name-<person>` from the newest `main`.
4. Write. Every file you touch is better afterwards: shorter, one home for each thing, nothing left that is no longer used. A page, list, component or style: the six steps of guideline 02 section 9, so nothing is lost and nothing breaks on another page.
5. Read your change once line by line. After the commit: `python tools/definitions/score.py --ready` (audit and guards). What it calls `TOUCHED` is repaired in this job; then the files are closed (guideline 16).
6. Tests by `pems-test-gates`; one shared build for the batch.
7. Pull request, merge, Jira In Review, a lesson if there is one.

**Always**
- No module, model or table is named in an engine or component; it reads a flag or a condition from the definition.
- No hand-written view, style or script for a page; screens are made of `pems-*` components (guideline 02).
- Every text in fa and en. No external address: the product runs offline.
- Behaviour stays. A difference becomes a Jira issue; wider access is asked first.
- The repository is public: no secret, no customer name, no real person in code, tests or samples.
- Stage files by path. Never stash, reset or switch branches in a shared folder.

**Which skill:** a definition `pems-definition-engineer`; making existing things simpler `pems-refactor`; a fault `pems-bug`; tests `pems-test-gates`; a list `pems-list-page`; texts `pems-localization`; tables `pems-migration-guard`; errors `pems-errors`; the owner's decisions `pems-owner`.
