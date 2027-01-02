# 00 - Task lifecycle (read for every task)

How work starts, runs and ends. Jira: https://atapems.atlassian.net, project **`SCRUM`**, cloudId `9290a713-17c1-44bd-99fc-f1b83705cc69`.
Which field belongs to the plan and which to Jira: [PLAN_TRACKER_WORKFLOW.md](../process/PLAN_TRACKER_WORKFLOW.md). Builds and tests: [chapter 05](05-environment-and-commands.md), "Tests". The QA check: [chapter 07](07-qa-check-in-the-ui.md).

## 0. The way of work

### 0.0 Words (2026-12-30)

| Word | Means |
|---|---|
| **issue** | one unit of tracked work: one Jira key, one definition of done |
| **batch** | issues of one area that one shared build can carry and that are usable as a whole |
| **job** | what one agent or person does on one branch, from start to end |
| **shared build** | the one build and light test run of a batch, on the joined branches of its jobs |
| **release** | a tagged version that a customer can install |

Slice, stream, train, wave, family and tier are history. The names ERP 1 to ERP 9 stay where they name existing work. A milestone (M0 to M6) is an epic in Jira; a sprint is the time box of the board.

### 0.1 A go-ahead starts the work

- "Continue", "next", "yes", "go on", a named task or a list is a go-ahead. A question is not.
- Before the first edit: pull `main`, look at what others merged (`git log --oneline <last seen>..origin/main`), choose the batch, state the plan.
- Never plan from an old checkout or from an issue text alone. A checkout with changes you did not make is left alone and reported.
- The first message names the batch, its issues in order, what the look at the backlog changed, and what is blocked by what. The go-ahead approves this plan.

### 0.2 Look at the backlog once per batch (2026-12-30)

- List the open issues (key, title, labels); read in full only those of your area and of its dependency chain. On "continue" nothing is read again when nothing changed.
- Compare each with the **code of today** and give one verdict: go, modify (text and plan row), split, merge into a neighbour, cancel (owner's yes) or blocked (by what).
- Planned work takes the related open Bugs with it and does them first. Bug work takes only related Bugs, no other tasks (2026-11-28).
- In Review, Done and Cancelled count as closed. On Hold counts as closed until related open work needs it; then it is reopened openly.
- The Jira status wins over the plan row. An open issue whose work is partly in `main` is finished, not left waiting (2026-11-19).

### 0.3 Batches, jobs and the merge (2026-12-27, 2026-12-30)

- A batch is as large as one shared build can carry and usable as a whole. One branch per job; the batch joins them for the one build.
- Every shared step (build, merge, clean-up, Jira comment) has one named owner in the plan.
- **Claim before the first commit:** every issue you start goes to In Progress, assigned and in the open sprint. What nobody works on stays To Do.
- **A finished, usable part goes to `main` right after the shared build that contains it**, with green light tests. The session that built it merges it, through a pull request, and waits for no unfinished neighbour. Small pieces ride with the part they belong to.
- **Nothing enters `main` before a green build contains it.** A broken build is repaired before any other work.
- Before a job hands over its branch it reads its change once for compile faults and runs the Python checks ([AGENTS.md](../../AGENTS.md), step 4). What a job runs and what the batch runs: chapter 05, "Tests".
- Unfinished work stays on its branch and In Progress. It is never merged as if it were done.

### 0.4 Go on, decide, ask (2026-12-09, 2026-12-27)

- Go on without asking, batch after batch, inside the work the owner gave. Propose the next tasks and wait only when all of it is done.
- A blocker is not a stop: do it first, build the missing engine part generically, or give it to its owner and go on with the rest (section 4a, "Dependencies").
- Decide small points by your own recommendation and say so.
- **Ask only for:** wider access, customer data, a dropped capability, cancelling an issue, a changed guard or lock file.
- **Ask before:** a push to `staging` or `demo` (both deploy), a force push, a history rewrite, changed secrets or repository settings, bulk deletes, another person's branch or issue.
- **Keep behaviour.** A difference from before becomes a Jira issue (before, now, recommendation) and a line in its own part of the QA checklist. It never holds In Review.

### 0.5 Close the batch

- Near copies among the new tests become one test with several cases; no case is lost (chapter 05).
- Every issue of the batch is In Review, or In Progress with one line that says why.
- The last message says per issue: pull request, what ran and what did not, what comes next. A lesson is recorded ([chapter 06](06-knowledge-and-guideline-maintenance.md)).

## 1. Before you start an issue

1. **Read** this guideline by its reading map ([README](README.md)) and the last entries of the [learnings log](learnings-log.md).
2. **Read the issue** with its comments, parent and dependencies, and its plan row (`python tools/plan-sync/plan_sync.py show <id>`).
   - 2a. **Check its scope against today's code** (2026-11-04): counts, pages and names may have changed since it was written. Go, modify, split, merge or cancel, and say so in the start comment. Never turn a page back to an older form.
   - 2b. **Cancel** only with the owner's yes, with the reason and the evidence in a comment. Cancelled is not Done. Never delete an issue.
3. **Read its neighbours**: open and recently closed issues of the same area, so that no work is done twice and no design contradicts another.
4. **Related issues go together**, but never widen one issue silently to swallow another.
5. The rules for issues:
   - 5a. **Ownership (2026-11-28).** Never start, change, reassign, move or close an issue that another person or agent holds, whatever a plan or a list says; the same holds for files that their started work changes. Comment for its holder, or ask the owner; only his word naming that issue lifts this. An unassigned To Do issue may be taken: assign it in the same step.
   - 5b. **Search before you add (rule 28).** Search Jira and the plan by area, files and words, also in closed issues. If an issue covers the work or can take it in, extend that one and comment what changed. Name the issues you checked.
   - 5c. **Overlap with started work of another person (2026-10-27).** Take a clear part as your own issue, say what stays with the other, ask for the link, use the same files and one pipeline. When theirs merges, narrow your plan to what is left.
   - 5d. **A new issue**: the checklist below.
   - 5e. **Research (2026-12-30).** Look on the internet before a new library, a new engine part or a design, and note the sources, the established name and the licence ([chapter 03](03-libraries-tools-and-research.md) section 3). Otherwise name the existing part you reuse.
6. **Plan** in 3 to 5 lines. A task on a module, definition, engine or component first runs the plan check ([AGENTS.md](../../AGENTS.md), step 2).

**Checklist for a new issue (5d; 2026-10-31).** `plan_sync.py tracker-check` tests epic, labels and title.

1. Its first line is exactly `Step 0: read AGENTS.md and docs/guidelines/README.md first.`, for every type.
2. Then: Why, What to do, Done when, Depends on; for a Bug the evidence of section 3a. Name the issues you checked (5b).
3. `parent` = the epic that fits. No issue without an epic; if none fits, create the epic first.
4. Labels `area-<name>`, `doer-claude` or `doer-user`, `effort-<XS to XL>`, `plan-<key number>`.
5. The title gets the prefix `[#<key number>]` in the same step. The prefix is for Jira titles only; branches, commits and pull requests carry `SCRUM-<n>`.
6. **Sprint and assignee (2026-12-26, 2026-12-27):** an issue for a current goal is created in the open sprint and assigned to the person whose goal it is. Every other finding goes to the backlog, without sprint and assignee. A Bug always goes into the open sprint.
7. The plan row: `plan_sync.py new <key number> "title" area=... group=... milestone=...`, then `check`. Its number is the number of the Jira key; old rows keep theirs.
8. Read the issue back and correct what is missing. No Jira field enforces the list, so sweep the open issues once per session: no parent, no title prefix, missing labels, In Review without a `qa-` label, In Progress without a sprint (`sprint is EMPTY`). Repair such data in the same step, never a status or an assignee that is not yours.

There are no review or test tasks: a check is a line of the QA checklist, a defect is a Bug.

## 2. Starting the issue in Jira

- Before any code the issue is **In Progress**, assigned and in the sprint. No started issue without an assignee, and no code, branch or pull request without the real key of such an issue.
- The sprint is a field of its own (`customfield_10020`, the id stands on any issue of the open sprint). Setting the status does not set it: verify with `sprint in openSprints()`.
- A parent that is still To Do moves to In Progress with its child.
- An issue without the Step 0 line gets it; change no other text.
- **Start comment:** `Agent: <name>`, "Started by <agent or person>", the plan in 3 to 5 lines, the issues done together, what is reused, the sources, the answer of the plan check.

## 3. While you work

- **Reuse before you write.** One implementation of each capability (rule 3): use, extend, create ([chapter 10](10-module-development-pattern.md) section 0).
- **One working branch per job**, from fresh `main`: `feature/SCRUM-123-short-name`, or `fix/`, `docs/`, `refactor/`, `chore/`. `main` is the only long-lived branch for work; `staging` and `demo` deploy. Names of commits and branches: [AGENTS.md](../../AGENTS.md).
- **Stage only your own paths**, never `git add -A` or `.`; look at `git status` before each commit.
- **Jira comments (rule 27):** one at the start, one at the end, and one more only when something blocks, the scope changes or the work stops. Never a secret value: mask to two characters.
- **Repair poor code you pass through**, in the size of the job (rule 15; [chapter 10](10-module-development-pattern.md) section 0.2c). A large or risky repair is its own issue.
- **Stay in scope.** What you find outside it becomes an issue, not a part of the diff.
- Never change the text of an issue to make *Done when* easier.

## 3a. A reported bug is a Bug issue that goes through the normal flow (owner decisions 2026-10-27 and 2026-11-07)

No silent fix, and no fix that is only a comment on another issue. A Bug is a failure of an agreed requirement, rule or supported behaviour; a new wish is a task, and a check that did not run is a QA line.

**Title:** `[#N] <area>: <symptom>`, never the guessed cause or fix. Only in a rebaselining audit it also gets one origin marker with evidence: `[Rebaselining]` (lost by the refactor), `[Pre-Refactor]` (was there before) or `[Origin TBD]` (not proved yet).

**Text:** where (page, action), role and rights, language, data; numbered steps; expected and actual result; effect on the user; evidence (screen, log or test); a testable *Done when*. Say what is proved and what is only supposed.

1. **Create the issue first**, type `Bug`, by the checklist of section 1. One Bug for one cause, with every affected place listed; separate faults are separate Bugs.
2. **It is fixed in the open sprint** (2026-11-08). If the sprint cannot hold it, the owner decides what leaves.
   - 2a. **Fix the cause in its layer** (2026-11-29): engine, component, input of a definition, or setting. Name the layer in the issue. Once for all places, never an exception for one screen, a name in an engine or a definition that works around an engine. Then look at the other users of the changed part, in both languages.
3. **Every fix has a check that would have found the fault**, over all definitions when it can occur in each ([chapter 05](05-environment-and-commands.md), "Tests").
4. One branch `fix/SCRUM-n-...`, a pull request, then In Review with a line for the fault and two for its neighbours.
5. A fault in your own work before its merge is repaired there and named in the comment. A fault found in the QA check follows [chapter 07](07-qa-check-in-the-ui.md) section 4.

## 3b. Defect classes to check before In Review

Each one happened. Look at those your change can touch; numbered faults of the code are in [chapter 13](13-known-pitfalls.md).

1. **A merge dropped lines of a shared file.** Compare each file that had a conflict with both parents; styles, scripts and templates load before the first script that uses them.
2. **A changed component broke something else.** When an element, attribute or input goes or gets a new name, search definitions, scripts and styles for it in the same change. A style belongs to its component.
3. **An unfinished function.** Every action is reachable from a page; a form never clears a field it does not show.
4. **It works only for the administrator.** Try each step of a workflow with the default roles; a list of approvers offers only roles that hold the right.
5. **Missing rules and messages.** Must-fill and unique rules stand in the model and are checked on the server; a refusal always says why.
6. **English text, a Gregorian date picker or a dead link on a Persian page.** Every address that search, menu or a notification gives opens an existing page.
7. **A document says what is not so.** Who writes that something is enforced names the check that enforces it.
8. **The test or the machine, not the product.** A new file type gets its line-ending rule and a new tool folder its ignore entry in the same change; a test that depends on load is run alone before it is called red.
9. **A change that stopped at the first spelling.** Search every spelling of the old thing, in definitions, code and scripts, and end with 0 left or an issue for each rest.

## 4. Finishing the issue

| Level | Jira | Means | Set by |
|---|---|---|---|
| conditional done | **In Review**, label `qa-pending` | every *Done when* item is met and the work is in `main` | the job, right after the merge |
| done | **Done**, label `qa-passed` | the QA check in the UI passed | the tester or the owner, never the author |

- **In Review right after the merge.** What was not run or tried is an open QA line with its command or steps; missing SQL Server or a missing browser holds nothing. An open part of *Done when* is not a QA line: finish it or make it its own issue.
- **The author does not wait for QA** and goes on. An issue merged into `main` counts as done for planning and satisfies a dependency.
- **End comment:** `Agent: <name>`; what changed; the evidence for each *Done when* item; what ran and what did not; pull request; **"Better after this job:"** (engine, component, definition, structure); what is left; and **"Try it:"** with page, click and what you see (2026-12-27).
- The QA checklist and its parts, also "Differences from before": [chapter 07](07-qa-check-in-the-ui.md) sections 1a to 1c.
- **Failed QA:** back to To Do with `qa-failed` and the defects in a comment; assignee and comments stay. The repair is a new branch and pull request.
- **Artefacts (rule 22):** guideline or memory, plan row, Supportability Matrix, Instructions (only when a rule changes), commit (its subject is the line in the list of changes, [chapter 17](17-versions-and-releases.md); [chapter 06](06-knowledge-and-guideline-maintenance.md)).
- A story is Done only when all its sub-tasks are, an epic only when all its issues are.
- **A new rule of the owner goes to `main` at once** in its own small pull request (2026-11-28); tell him chapter and section, and apply it to the open issues it touches. A lesson of a task rides in the pull request of that task.
- **An issue with the heading `## Rebaselining baseline`** follows the skill [pems-rebaselining](../../.claude/skills/pems-rebaselining/SKILL.md): it stays In Progress until the comparison with its reference is complete.

## 4a. Branches, merges and dependencies

- **Merging into `main` needs no extra approval** (2026-10-29); a late merge is a defect. This covers working branches into `main`, not the list "ask before" in section 0.4.
- **`module-guard` and `jira-key` are green at every merge** (2026-12-11). Only `module-code-lock` may be red, by the rule of [chapter 10](10-module-development-pattern.md) section 4a. The first two run on every pull request to `main` (`.github/workflows/module-guard.yml`, `.github/workflows/commit-key-check.yml`); GitHub does not block the merge, this rule does. Both also run on your computer with `score.py --ready`: a red check on GitHub means that this was left out.
- **Take in the newest `main` right before the shared build and again before the merge.** If what came in touches the code of the batch, build again.
- **Conflicts go forward:** keep what both sides meant, never bring an older version back or drop the other side. A true conflict of intent goes to the owner.
- Generated files, the model snapshot and the lists in `docs/audits/files` are made again, never merged by guess. Read the result of every joined shared file.
- **Clean up after the merge:** the owner of the merge deletes the branch (`git branch -d`; GitHub deletes the remote one) and the worktree. Never `main`, `production`, `staging`, `demo`, `update-test`, another person's branch, or work that exists nowhere else. The [test environment of updates](05-environment-and-commands.md#the-test-environment-of-updates) stays whole: its branch, its folder `C:\titan-wt\update-test` and every database whose name starts with `PEMS_NEW_TRY`.
- **Branch audit** at the start of a session and once a week (command in [chapter 05](05-environment-and-commands.md)): a branch with work whose issue is In Review or Done is a fault, bring it into `main`; a branch with nothing ahead is deleted; a branch without a known issue is asked about.
- **After a pause** pull `main`, read the comments of the issue and any merged pull request again, then go on. Merged work is never redone from an old brief.
- If a tool refuses a step, say so and leave the rest in order. Never go around it, and never change your own permissions.
- **Dependencies (2026-10-29):**
  - merged into `main`: satisfied;
  - To Do and free, or yours: do it first, in the same batch;
  - held by someone else: comment there, do the part that does not need it, look again later;
  - cannot be done now: deliver the rest and make the blocked part its own issue with the exact remaining scope, and correct *Done when* and `depends` of both.
- **No direct Done.** The only way is In Review and then the QA check. The Jira workflow still allows the jump, so the weekly audit looks for it.

## 5. When you cannot finish

- Leave the issue In Progress. Comment what is done, what is left, what blocks, and where the branch stands.
- Tell the owner. Work that waits for a decision goes to On Hold with its reason (label `on-hold`), it is not left silently.

## 6. Never

- Never mark In Review before the merge, or because a session ends; never mark Done as the author.
- Never delete or overwrite a QA checklist or result, also not after Done.
- Never commit directly to `main`, `staging` or `demo`, skip hooks, or force-push a shared branch.
- Never set "Confirmed by PM" except to record what the owner just said (rule 19).
- Never claim to a customer what is not Done with evidence (rule 13).

## 7. Working with the owner

- Answer in the language the owner writes in. Code, documents, commits and Jira are English (XML comments of domain entities may be Persian).
- What the owner says in chat wins; say which rule it changes and record it (chapter 06).
- Report honestly: failing tests, skipped steps and what you did not verify are said, not hidden.
