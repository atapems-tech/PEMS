# PEMS Development Guideline

Status: **v2.0 - 2026-12-30.** Owner: PM. Applies to every developer and every AI agent working in this repository.

**Our Developing Pattern is Robust Flexible DEC**: **D**ata -> **E**ngines -> **C**omponents, by the ladder **use -> extend -> create**. Definitions are data in the database, of four kinds only, model first; generic engines read them and know no module; registered components show them; every text is in fa and en. The whole text: [chapter 10 section 0](10-module-development-pattern.md#0-robust-flexible-dec-the-one-pattern-owner-2026-12-03-scrum-1038).

## 1. Purpose and precedence

One place that says *how we build PEMS*. The plan files and Jira say *what* to build. The standing Instructions (rules 1-28) are in `plan/sheets/instructions.md`; the chapters name them as `R<n>`.

**The newest dated owner decision wins, wherever it stands; who finds the older text corrects it in the same pull request. A new decision changes the old paragraph, it is never added below it.** (2026-12-30)

## 2. Reading map - what to read for which task

Every task: [AGENTS.md](../../AGENTS.md), chapters **00**, **01** (section 8, Definition of done), **16** (section 4) and, at the end, **06**. Then by task:

| Chapter | Read it when |
|---|---|
| [00 Task lifecycle](00-task-lifecycle.md) | **every task**: words, batches, Jira, bugs, merge, finishing |
| [01 Engineering standards](01-engineering-standards.md) | **every task**: architecture, code, database, settings, security, done |
| [02 UI and components](02-ui-and-components.md) | any page, form, list, style, script or component |
| [03 Libraries, tools and research](03-libraries-tools-and-research.md) | a new package or tool; a new engine part; a design |
| [04 Platform direction](04-platform-direction.md) | licensing, versions, deploy, demo; section 7: definitions, publish and packages |
| [05 Environment and commands](05-environment-and-commands.md) | **before any build or test ("Tests")**; first time in the repository; migrate, run, CI, deploy |
| [06 Knowledge and guideline maintenance](06-knowledge-and-guideline-maintenance.md) | **every task, at the end**: what to record where |
| [07 QA check in the UI](07-qa-check-in-the-ui.md) | a task moves to In Review; you check a task; a sprint is reviewed |
| [08 REST API standard](08-rest-api-standard.md) | anything under `/api` or a JSON endpoint |
| [09 AI agents and token efficiency](09-ai-agents-and-token-efficiency.md) | **every agent session**: reading, Jira calls, parallel agents, skills |
| [10 Robust Flexible DEC](10-module-development-pattern.md) | **every change of product behaviour** (section 0); any module, engine or component; the lock (section 4a) |
| [11 Bklit UI](11-bklit-ui.md) | **any dashboard, chart, KPI or other visualization** |
| [12 Redesign working method](12-redesign-working-method.md) | an old module leaves its C#; the names ERP 1 to ERP 9 |
| [13 Known pitfalls](13-known-pitfalls.md) | **before every push** |
| [14 Four kinds, sectioned](14-four-kinds-structure.md) | **before reading or writing any definition**: kinds, sections, home of each part |
| [15 Engine inputs](15-engine-inputs-wave2.md) | **before asking for a new engine part**: look up what exists with `python tools/definitions/inputs.py` |
| [16 Criteria and checks](16-criteria-and-checks.md) | **every task**: what good means, which check before and after, the score table |
| [17 Versions and releases](17-versions-and-releases.md) | a number goes up; a release, a repair of an older version, the end of a version |
| [Find your way in the code](../how-to/find-your-way.md) | **at the start of every code task**: the way of a request, which file does what, `python tools/definitions/where.py` |
| [Learnings log](learnings-log.md) | skim the last entries at the start |

## 3. How this guideline reaches every task (enforcement layers)

1. **`AGENTS.md` and `CLAUDE.md`** at the root are loaded at the start of every agent session.
2. **The Jira issue**: its first line is the *Step 0* line (`tools/plan-sync` writes it, `tracker-check` tests the rest).
3. **The pull request template**: the author ticks what was read and recorded.
4. **CI**: two checks run on every pull request to `main`, the Jira key (`.github/workflows/commit-key-check.yml`) and the module guard with the module code lock (`.github/workflows/module-guard.yml`).

An agent whose prompt names a Jira issue does chapter 00 before touching code, also when the prompt does not say so.

## 4. Conventions of this guideline

- English. The product is Persian first; code, documents, plan, commits and Jira are English.
- "MUST" needs the owner's decision to break; "SHOULD" is the default, a deviation gets its reason in the issue.
- One rule = one bullet of at most 3 lines in one home; every other place links to it. It carries its date, and the check that enforces it where one exists.
- Small and factual, no stories. A chapter is at most about 25 KB; the component registry in 02 and chapter 14 may be longer.
