# AGENTS.md - read this before any task

The entry point for every AI agent and every developer in PEMS. The rules live in [docs/guidelines/](docs/guidelines/README.md); this page holds only what every session needs.

**The rule for `main`: every code line is generic, everything specific is a definition, and nothing goes backward** ([chapter 10](docs/guidelines/10-module-development-pattern.md) section 0). The pattern is **Robust Flexible DEC: Data -> Engines -> Components**, by the ladder **use -> extend -> create**. Growing an engine or component with a generic input is good work and needs no approval.

## What you never create, and what you do instead

| Never create | Create this instead |
|---|---|
| a file, service, class or method for one module, not even "for now" | a section of the **model** definition (fields, list, form, detail, actions, rules, access, import, pdf) |
| a C# status or approval step | the model's **workflow** (statuses, transitions, guards, effects) |
| an operation, function, query, handler or provider for one module | the engine's own action, source or effect; if it cannot say it, a **generic, optional input** on the closest engine part |
| a definition that calls C# (`operation.*` is only for the platform's own admin pages) | fields, formulas, rollups, sources and actions of the model, through `record.*` |
| the name of a module, model or table in an engine or component | a flag, condition or input that the definition fills |
| an entity class or `DbSet` for a table a model uses | `storage.adopt.table` in the model |
| a page or markup for one screen | a component of `PEMS.UI`, or a new variant or input of one |
| a new kind of definition file, or a new editor page | a section of a model or module; a part of the one workspace |
| the old code moved to another place | the definition, then delete the old code |

**The engine cannot say it?** Extend it generically in the same task ([chapter 10](docs/guidelines/10-module-development-pattern.md) section 4). **Touching old module code?** It ends equal or smaller, without a new name.

## What is known about the code already: read it, do not learn it again

| Need | Take |
|---|---|
| the way of a page, list, form, action, workflow or definition, and where each kind of rule belongs | [find your way](docs/how-to/find-your-way.md), one page |
| the file for some words, a class or an action key; who uses it, its tests, its links in the graph | `python tools/definitions/where.py <words>`, 4 seconds |
| what stands in a file, before you read it | `python tools/definitions/outline.py <class or definition>`: its members or parts with their lines, a tenth of the text; then read only those lines |
| how two parts are connected, over several steps | graphify: `graphify path "<A>" "<B>"`, `graphify explain "<X>"`, with the `--graph` that `python tools/graphify/update.py` prints |
| what is read, right and closed, and which lines changed since | `python tools/definitions/areas.py`; read only the open lines, then `--close <area>` |
| what an engine, component or definition can say | `python tools/definitions/inputs.py <name>` |

Read only the two or three files these name. **What you had to find out and they did not say, you add in the same task**: one line on that page, or a better first line of the file. 

**The graph is updated at the start of a large task only**, 2 to 4 minutes, no tokens, never committed. It finds about 85 of 100 uses, so before you delete or rename something `where.py <Class>` decides, which reads the code itself.

## The order of every task

1. **READ** the [reading map](docs/guidelines/README.md), the chapters it names for your task, and the Jira issue with its neighbours. Say in your first message that you did. Then use what is known about the code already (next section).
2. **PLAN.** Pull `main`, choose the batch, state the plan; the go-ahead approves it ([chapter 00](docs/guidelines/00-task-lifecycle.md) section 0). For a module, definition, engine or component first run `python tools/module-guard/plan_check.py <plan or module key>` and give its answer per need: fits, or generic extension.
3. **START in Jira** before any code: the issue In Progress, assigned, in the open sprint, with a start comment. Never touch an issue that another person or agent holds.
4. **WORK** on one branch per job from fresh `main`. Reuse and modify what exists. **A page, list, component or style is changed by the six steps of [chapter 02](docs/guidelines/02-ui-and-components.md) section 9:** look first, keep every part or say in the commit what you take away, look again on a wide screen and a phone. **One touch, one audit, one job until 100, then closed:** every file you edit ends with no open place (chapter 16 sections 3 and 5), with less and simple code, and is not audited again. No patch, in code or in a plan. Which check before the start and after the end, by kind of task: [chapter 16](docs/guidelines/16-criteria-and-checks.md) section 4; what "good" means and how we go forward: the same chapter. Before every push, after the commit: `python tools/definitions/score.py --ready`, one minute, and a look at the [pitfalls](docs/guidelines/13-known-pitfalls.md).
5. **BUILD AND TEST** once per batch, by the session that joins it ([chapter 05](docs/guidelines/05-environment-and-commands.md), "Tests"). A job builds nothing.
6. **MERGE** right after the green shared build, by pull request, with `module-guard` and `jira-key` green. **Never merge on red:** one fault that comes into `main` makes every later pull request red. Red for a file you did not touch: repair `main` first in its own small pull request, do not push again and again. A red `module-code-lock`: [chapter 10](docs/guidelines/10-module-development-pattern.md) section 4a. Never go around the lock, and never write a `lock-exception` comment: it is the owner's.
7. **CLOSE.** In Review with `qa-pending`, the QA checklist and an end comment with "Try it:"; what did not run is an open line there. Record what you learned ([chapter 06](docs/guidelines/06-knowledge-and-guideline-maintenance.md)). Then go on with the next work of the go-ahead; propose and wait only when all of it is done.

Skills (`.claude/skills`): `pems-developer` (start), `pems-definition-engineer`, `pems-refactor`, `pems-bug`, `pems-test-gates`, `pems-jira-handover`, `pems-work-block`, `pems-qa`, `pems-owner`, `pems-product-manager`, `pems-scrum-master`; by topic `pems-errors`, `pems-list-page`, `pems-localization`, `pems-migration-guard`, `pems-plan-sync`, `pems-rebaselining`. Charts and dashboards: [chapter 11](docs/guidelines/11-bklit-ui.md).

## Creating a Jira issue

Search first; extend a fitting issue instead of adding one. Every issue has the first line `Step 0: read AGENTS.md and docs/guidelines/README.md first.`, a **parent epic**, the labels `area-*`, `doer-*`, `effort-*`, `plan-<key number>`, the title `[#<key number>] ...` and a plan row (`plan_sync.py new`, then `check`). A defect is always of type **Bug**. For a current goal: open sprint, assigned; everything else: backlog. Whole checklist: [chapter 00](docs/guidelines/00-task-lifecycle.md) section 1, item 5d.

## Five rules you must never forget

1. **Jira:** no code before the issue is In Progress and assigned; never In Review before the merge; never Done by the author. Say exactly what did not run.
2. **A module is only definitions** ([ADR-0017](plan/adr/0017-module-as-data.md), [chapter 14](docs/guidelines/14-four-kinds-structure.md)): `PEMS.Persistence/Definitions/System/model/core/<module>.<slug>.json` and `module/core/<module>.json`; a workflow stands in its model, a screen in its module. Every text in fa and en. New UI only from registered components ([chapter 02](docs/guidelines/02-ui-and-components.md)); no inline style or script, no logic in controllers.
3. **Offline and clean:** no CDN, outside call or telemetry. Settings only in `env/*.env`, secrets only in `*.secrets.env`. **The repository is public:** no secret, customer name or personal data in code, documents, tests or samples.
4. **Database:** platform tables change only by a new migration, never an edited one; the tables of a model come from its definition. **Never change a database directly:** the definition files are seeds, every change after them is a migration, and the restart of the server applies it ([chapter 05](docs/guidelines/05-environment-and-commands.md), "Seeds and migrations"). Stage only your own files (`git add <path>`, never `-A`).
5. **A library before own code**, with its licence recorded; research before a library, an engine part or a design.

## Names: who did the work

- **Branch** `feature/SCRUM-123-short-name` (or `fix/`, `docs/`, ...); **pull request title and every commit subject** `SCRUM-123: short summary`. `commit-key-check.yml` refuses others, also `scrum-123` in small letters. So the order is: issue, then branch, then commit; `score.py --ready` checks all three before the push. A plan or document change needs an issue too. The prefix `[#123]` is for Jira titles only.
- The shared GitHub account `atapems-tech` does not show who asked for the work. When it is used, end the branch name with `-<short name>` and the subject with `(<short name>)` of that person, as earlier commits do. If it is not clear who it is, ask once before the first commit (2026-10-27).
- **Agents** (2026-11-28): every Jira comment starts with `Agent: <agent name>`; every commit ends with a `Co-authored-by:` line for each agent that did a real part, for example `Co-authored-by: Claude <noreply@anthropic.com>` or `Co-authored-by: Codex <codex@openai.com>`.

What the user says in chat wins over this page: say which rule it changes and offer to record it.
