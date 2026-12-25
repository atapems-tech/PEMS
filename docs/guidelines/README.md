# PEMS Development Guideline

Status: **v1.7 - 2026-12-16.** Owner: PM. Applies to every developer and every AI agent working in this repository.

**Our Developing Pattern is Robust Flexible DEC** (owner 2026-12-03, SCRUM-1038; named our Developing Pattern 2026-12-09), the one development pattern: **D**ata -> **E**ngines -> **C**omponents, made robust by the ladder **Use -> Extend -> Create**. The database holds every definition and record (JSON files are only the install package; reading files is development-only hot reload), the engines read only the database and know no module, they build every screen by choosing registered components, nothing is hard-coded, code grows only in the engines and the component library, and every text is in fa and en. Since 2026-12-16 it is **model first**: forms, lists and every other possible part are inside the model definition, the life cycle is in its workflow, no module code stays outside the engines, and work goes module by module (chapter 10 section 0.2a). Canonical text: [chapter 10 section 0](10-module-development-pattern.md#0-robust-flexible-dec-the-one-pattern-owner-2026-12-03-scrum-1038). The definition-only model, robust flexibility, Typed Baseline, a module is data and rebaselining are its parts.

## 1. Purpose

One place that says *how we build PEMS*: the workflow around a task, the coding standards, how to use tools and libraries,
how to reuse components, how to research, and how the knowledge gathered while working flows back. It consolidates:

- the standing **Instructions** (rules 1-26) in `plan/sheets/instructions.md`;
- the Jira workflow and the plan/Jira field ownership ([PLAN_TRACKER_WORKFLOW.md](../process/PLAN_TRACKER_WORKFLOW.md));
- the architecture and conventions that were scattered in `README.md`, `.claude/CLAUDE.md` and `docs/design/*`;
- the owner's working preferences (reuse before build, research first, batch similar tasks with approval).

The plan files stay the source of truth for **what** to build; this guideline is the source of truth for **how**.
When they disagree, the Instructions page wins for rules 1-26 and this guideline must be corrected in the same pull request.

## 2. Reading map - what to read for which task

Every task: chapters **0, 1 (section "Definition of done"), 6**. Then add by task type:

| Chapter | Read it when |
|---|---|
| [00 Task lifecycle](00-task-lifecycle.md) | **every task** - **the words we use for grouping work (milestone, sprint, issue, work block, batch, slice, wave, family, part, pattern, step, phase, tier, follow-up: section 0.0)**, Jira workflow, research, batching, closing; **section 0 on every go-ahead**: pull main, audit the whole backlog, batch related tasks, state the plan |
| [01 Engineering standards](01-engineering-standards.md) | **every task** - architecture, code, database, settings, security, tests, done |
| [02 UI and components](02-ui-and-components.md) | any view, page, CSS, JS, form, table, modal, dashboard |
| [03 Libraries, tools and research](03-libraries-tools-and-research.md) | adding/changing a package, tool, script; any new capability; design decisions |
| [04 Platform direction](04-platform-direction.md) | anything near metadata, forms, workflow, licensing, deploy, demo, versions (the commercial/BPMS direction); **section 7: the definition-only model (no code, build or deploy to change a form or page)** |
| [05 Environment and commands](05-environment-and-commands.md) | first time in the repo, build/test/migrate/run, CI, deploy |
| [06 Knowledge and guideline maintenance](06-knowledge-and-guideline-maintenance.md) | **every task, at the end** - what to record where; how to change this guideline |
| [07 QA check in the UI](07-qa-check-in-the-ui.md) | **when a task is merged and moves to In Review**, and whenever you QA a task - the independent check in the browser before Done; **section 7a: the sprint review procedure (first sprint: two identical QA tasks; later sprints: section 7b, Bugs in the active sprint, then Done and sprint complete)** |
| [08 REST API standard](08-rest-api-standard.md) | adding or changing anything under `/api` or a JSON endpoint; designing a designer or integration call |
| [10 Robust Flexible DEC - the development pattern](10-module-development-pattern.md) | **every task that changes product behaviour: section 0, the pattern (rules, where a need goes, the ladder, never-list, development hot reload, PR line)**; **any new module or process**, and any change to an engine or the component library - a module is data (definitions shipped into the database), code only in engines and the library, the CI module guard, the how-to `docs/how-to/build-a-module-as-data.md` |
| [11 Bklit UI](11-bklit-ui.md) | **any dashboard, analytics page, KPI/stat card, chart, graph or visualization** - every agent uses the project-local Bklit UI skill before changing the surface |
| [09 AI agents and token efficiency](09-ai-agents-and-token-efficiency.md) | **every agent session** - what costs tokens (Jira calls, tests, skills), how to read, search and report cheaply, the project skills `.claude/skills/pems-*`, recommended tools |
| [12 Redesign working method](12-redesign-working-method.md) | **any redesign work (SCRUM-1250)** - streams (one agent per set of files), the merge train (one build, PRs merged in order by the main session), acceptance and reviews, learn once; **section 11 (temporary): the ERP Phase and its parts ERP 1 to ERP 9, and the names of the work after it** |
| [13 Known pitfalls](13-known-pitfalls.md) | **before every push in the redesign** - the numbered list of known bug classes; add one line after every train failure or review finding |
| [14 Four kinds, sectioned](14-four-kinds-structure.md) | **before reading or writing any definition** - the four kinds (module, model, flow, screen), their sections, the mapping of the old kinds, the ownership rules and the converter (SCRUM-1313) |
| [15 Engine inputs, wave 2](15-engine-inputs-wave2.md) | **before asking for a new engine part** - the record, flow, access and numbering inputs added in wave 2 (P1-P24), so nothing is built twice |
| [Learnings log](learnings-log.md) | skim the last entries at the start; append at the end |

## 3. How this guideline reaches every task (enforcement layers)

No single layer is reliable, so there are four:

1. **`AGENTS.md` / `CLAUDE.md` at the repo root** - loaded automatically by agents at session start; they force "read the guideline first".
2. **The Jira issue** - `tools/plan-sync` writes a *Step 0* line into every generated issue description pointing here.
3. **The pull request template** - the author ticks "guideline read, guideline updated or nothing to add".
4. **CI / hooks (optional, see chapter 6)** - `commit-key-check.yml` fails a PR whose title, branch or commit subjects lack the Jira key (chapter 5, [PLAN_TRACKER_WORKFLOW.md](../process/PLAN_TRACKER_WORKFLOW.md) section 4); a further check can fail a PR whose template boxes are unticked.

If you are an agent and the user's prompt names a Jira issue, do all of chapter 0 before touching code, even if the prompt does not say so.

## 4. Conventions of this guideline

- Language: English. Product UI is Persian-first (rule 5), but code, docs, plan, commits and Jira are English.
- "MUST" = a rule that needs the owner's decision to break; "SHOULD" = default, deviate with a stated reason in the task comment.
- Every rule carries its origin (rule number, decision date or learnings-log entry) so a reader can judge whether it is still valid.
- Small and factual. If a chapter exceeds ~300 lines, split it and update the table above.
