# 06 - Knowledge and guideline maintenance (read at the end of every task)

## 1. Where knowledge goes

The memory of an agent is per person and per machine; the team never sees it. What the team needs stands in the repository:

| What you learned | Where it goes |
|---|---|
| A rule for every task | its chapter; a standing rule also in `plan/sheets/instructions.md` (the owner decides) |
| A lesson, a durable fact | its chapter as a rule; until it is one, [learnings-log.md](learnings-log.md) |
| A class of fault found by a build, a test or a review | one numbered line at the end of its group in [13-known-pitfalls.md](13-known-pitfalls.md); never renumber. If a script can find it, add the check too |
| A new engine input | the input catalogue ([chapter 15](15-engine-inputs-wave2.md) says where) |
| A specification, a plan or a report of finished work | the Jira issue, never a chapter |
| A new helper, component, tool or command | chapter 02 (components), 03 (tools) or 05 (commands) |
| A procedure | a skill in `.claude/skills` that links to its chapter |
| A design decision | an ADR in [plan/adr](../../plan/adr/README.md), and its row in the plan |
| What is supported or limited | `plan/sheets/supportability-matrix.md` (rule 21) |
| Scope and evidence of the task | the plan row `plan/rows/<id>.md` (`plan_sync.py report <id>`); the status stays in Jira |
| What changed for users and developers | the subject of the commit: the list of changes of a release is made from it ([chapter 17](17-versions-and-releases.md)) |
| A personal preference | your own agent memory, not the repository |

**Artefacts of every task (rule 22):** guideline or memory (if something was learned), plan row, Supportability Matrix, Instructions (only if a rule changes), commit.

## 2. At the end of every task

Ask: *what would the next person have wanted to know before starting?*

1. A lesson: `YYYY-MM-DD | SCRUM-n | area | lesson | what to do`, two or three lines, appended to the log, in the pull request of the task.
2. **A lesson becomes a rule in its chapter, and its line leaves the log or gets the link** (2026-12-30).
3. A rule that turned out wrong or old: correct it and say why in the pull request. When a check and a guideline disagree, read the engine and correct the wrong one in the same change.
4. Nothing learned: write "guideline: nothing to add" in the end comment.

Never record secrets, personal data, customer names or diaries.

## 3. Changing the guideline

- Everybody may improve it by a pull request. A rule marked as an owner decision changes only by the owner; its date stands in the text.
- **A new decision changes the old paragraph**, and all copies of it (`git grep`), in the same pull request. It is not added below, and never left for "the next pull request".
- **A sentence of the owner about one piece of work ends with that work.** Only what he gives as a rule becomes one.
- **A rule nobody kept for a month is asked about:** kept again, or removed (2026-12-30).
- **Who writes that something is enforced names the check that enforces it** and has run it.
- One home for each rule, links elsewhere. Section numbers that other files name stay, or the references change with them (`git grep -n -E "(guideline|chapter) 0?NN"`).
- Tests and tools read some texts: `GuidelineRegistryTests` reads the component registry of chapter 02; other tests find the root of the repository by `AGENTS.md`.
- A chapter names no status, phase of work or first user. What the code can say (keys, inputs, manifests) is looked up in the code, not copied.
- Raise the version and date in the [README](README.md) when the structure changes. Size and style: README section 4.

## 4. Keeping enforcement alive

Look at the four layers (README section 3) now and then:

- `AGENTS.md` and `CLAUDE.md` still point here, and `AGENTS.md` is still one short page.
- `tools/plan-sync` still writes the *Step 0* line; the pull request template still has its boxes; the two CI checks still run.
- No hook that prints text at every prompt or tool call: it costs more than it saves (measured 2026-11-04).
- What Jira itself does not enforce (epic, title prefix, no direct Done) is checked by the sweep of [chapter 00](00-task-lifecycle.md) section 1 and the weekly audit of section 4a. Changing the workflow or the secrets of the nightly check is the owner's step.
