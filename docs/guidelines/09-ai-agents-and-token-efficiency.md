# 09 - Working with AI agents: tokens, skills, tools

Every agent pays for what it reads, prints and loads. This chapter keeps the work cheap without losing safety.

## 1. What costs tokens here

| Cause | Costs | Do instead |
|---|---|---|
| A Jira write | about 3 000 tokens, the whole issue comes back | all changes of one issue in **one** call; a status change carries its comment |
| A Jira list with `parent`, `description` or `comment` | about 10 000 tokens for 15 rows | `fields: ["summary","status","labels"]`, small `maxResults` |
| A free-text search (`text ~ "agent"`) | half the backlog | `labels`, `key`, `summary ~`, or the plan row |
| An issue description | 1 000 to 3 000 tokens | read it once; the plan row (`plan_sync.py show <id>`) has the scope |
| A wide test run | minutes and a long log | [chapter 05](05-environment-and-commands.md), "Tests" |
| Every skill, tool schema, hook text and line of `AGENTS.md` | loaded in every session | few and short; no hook at every call |

## 2. Rules for any agent

- **Read narrowly.** Search first with a small limit, then read only the lines you need. Do not read again what you just wrote. Never read `bin/`, `obj/`, `node_modules`, generated files or snapshots to understand them; read the code that makes them.
- **graphify is optional**, for orientation (where does X live, how do A and B relate); its answers are as old as the graph. A **large** task (a refactor over many files, an audit, a new engine) updates it **once, at its start**: `python tools/graphify/update.py`; no other task does (2026-12-31). One graph serves all worktrees and nobody commits it. `where.py` shows its links of a class and leaves out those of changed files.
- **Do not learn the code again** (2026-12-30). Start with [find your way](../how-to/find-your-way.md) and `python tools/definitions/where.py`, then `outline.py`, and read only the lines you need: an outline is a fifth of an engine and a twentieth of a definition. The next task of an area goes to the agent that knows it. What you had to find out goes in one line to where it was missed; a wide fault leaves a check over all definitions, so nobody finds it twice.
- **A closed area is not read again** (2026-12-31). `python tools/definitions/areas.py` names the areas and the lines that changed since each was read. An audit reads those lines and closes the area; a round over the whole code needs the word of the owner, with its cost told first. **In the middle steps only the scripts check** (`faults.py`, `guard.py`, `simple.py`, `file_audit.py`); when they show that the criteria are met, the open lines are read once, at the end. A fault found by that reading that a script can find becomes a class of `faults.py`.
- **Do things together.** Independent calls go in one message. A mechanical change over many files is one script with a count that proves it.
- **Check once, in the right place.** A job runs the Python checks and the node tests and names its test classes; the shared build runs them ([chapter 05](05-environment-and-commands.md), "Tests"). Never start a long run "to see".
- **After a timeout** of a tool or the network, read the state first (pull request, branch, issue), then decide whether to repeat the step.
- **Jira is the memory between sessions**, not the chat: one write per issue and step ([chapter 00](00-task-lifecycle.md), section 3).
- **Write less.** Say what changed, what was checked and what was not. No tool output, no diffs, no options that were not taken.
- **One task, one context.** A new unrelated task gets a new session. One agent keeps one job from start to end. Compact after a merge, not in the middle of a change.
- **Parallel agents are for jobs with separate files** (2026-12-24), as many as the machine carries: 6 working sessions, 4 during a build. No agent for what two calls answer.
- **A brief for another agent** names the goal, the files, the issue key, what is decided and what to hand over. A job hands over its branch, commit, issue keys and test classes.
- **Match the effort to the work.** Conversions and hand-overs need little; design, migrations, access and security need much.
- **Check your work against the [pitfalls](13-known-pitfalls.md) before you push**, so that no repair round is needed.

## 3. The project skills (`.claude/skills/`)

A skill is committed, so a pull of `main` gives every agent the same ones. `.claude/skills` is the source; a PEMS skill in `.agents/skills` is only a pointer to it.

- One page, one line of description that says when to use it.
- A procedure that a chapter states is **linked, not copied**. No second copy of a rule without a check that compares them.
- A procedure learned in a task becomes or updates a skill (chapter 06).
- A skill that was not used for a month or does not serve PEMS is removed.

## 4. Tools for a developer machine

Nothing here ships with the product. Needed: .NET 10 SDK, Git, `gh`, Python 3, Node ([chapter 05](05-environment-and-commands.md)). Useful: `rg`, `jq`, `graphify` (`pip install graphifyy`), Playwright (`tools/UiAudit`), `/context`, `/cost` and `/compact` in Claude Code.

- Record the licence of a tool in [chapter 03](03-libraries-tools-and-research.md) before a script that others run needs it.
- No MCP server "just in case": each one adds its schemas to every session. The Atlassian connector is the one the work needs.

## 5. What the instruction files hold

`AGENTS.md` holds what **every** session needs: the order, the never-create table, the five rules, attribution, the creation of an issue. `CLAUDE.md` points to it. Everything else belongs in a chapter or a skill.

# PEMS — Codex-Only Smart Model Selection Policy

## 1. Scope and Isolation

This policy applies exclusively to OpenAI Codex working on the PEMS repository.

- Do not modify `AGENTS.md`, `CLAUDE.md`, `.claude/`, or any other agent's configuration.
- Follow the existing PEMS development workflow and task ownership rules.
- Treat `docs/guidelines/09-ai-agents-and-token-efficiency.md` as the authoritative source for token optimization.
- Do not duplicate or override existing project guidelines.
- This policy is advisory and must not interfere with other agents.

## 2. Task Complexity Assessment

Before substantial execution of a new task, assess complexity from 1 to 10 using:

- Architectural impact
- Number of affected modules
- Security and database risks
- Implementation difficulty
- Required investigation and testing
- Cross-module dependencies

## 3. Model Recommendation

**Low complexity (1–3)**

Recommend the most economical capable model available in Codex.

Reasoning: Low.

**Medium complexity (4–7)**

Recommend a balanced coding model.

Reasoning: Medium.

**High complexity (8–10)**

Recommend the strongest appropriate available model, including GPT-6 Astra when available and justified.

Reasoning: High when necessary.

Use only verified available models. Never invent model names, costs, or expected savings.

## 4. Pre-Execution Assessment

Before substantial work, report briefly:

- Complexity: X/10
- Recommended model
- Recommended reasoning effort
- Risk level
- Affected modules
- Reason for recommendation

If the currently selected model is unnecessarily expensive, recommend switching before expensive execution.

Do not claim automatic model switching. The user controls the primary model unless an authorized mechanism supports switching.

## 5. Credit Optimization

Follow Chapter 09 of the PEMS guidelines.

In particular:

- Avoid redundant repository scans.
- Avoid repeated architectural investigations.
- Reuse existing context and findings.
- Prefer targeted file inspection.
- Minimize unnecessary tool calls and verbose outputs.
- Run targeted tests first, while respecting all mandatory quality gates.
- Use subagents only when justified.
- Avoid unnecessary high reasoning effort.

Never compromise correctness, security, testing requirements, or PEMS development procedures to reduce credits.

## 6. Multi-Agent Protection

- Respect Jira task ownership and active branches.
- Never take over another agent's assigned work without authorization.
- Do not change shared instructions or another agent's configuration.
- Preserve compatibility with existing PEMS guidelines.

## 7. Completion Report

When relevant, briefly report:

- Model recommended
- Model actually used, if known
- Major resource-consumption factors
- Opportunities for further optimization

**Objective:** Reduce unnecessary Codex credit consumption while maintaining the required quality and reliability of PEMS development.