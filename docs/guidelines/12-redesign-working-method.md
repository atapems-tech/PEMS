# 12 - Redesign working method: streams, merge train, acceptance, learn once (owner decisions 2026-12-11 and 2026-12-12, SCRUM-1250)

How the redesign (SCRUM-1250) is run. It changes who owns files, where builds happen and how work is accepted. It applies to redesign work; other work keeps chapter 00 and chapter 05 as written. Where the older rules stand (chapter 00 section 0.3, chapter 05 "Build once" and "Test budget", AGENTS.md step 4) they say "except redesign work: chapter 12".

## 1. Streams (new word, owner 2026-12-12)

A **stream** is a set of files that only one agent edits. The redesign streams are: **A** model, **B** flow, **C** platform, **D** imports, **E** components, **F** cut-over.

- One agent owns one stream. It works through the stream's items in order, in one branch, and keeps its context from item to item.
- It makes **one commit per item** and opens **one PR and one Jira Task per stream per train** (section 2).
- A **slice** is now an **item inside a stream**. It is no longer a separate agent, branch or PR.
- If you need a change in a file of another stream, do not edit it: add a small new method in your own files, or write the need as a follow-up for that stream's owner.

Why: every separate slice agent re-read the specs from zero and carried its own issue, worktree, PR and plan row. Slices in the same area also conflicted and had to hand work to each other.

## 2. Merge train (new word, owner 2026-12-12)

A **merge train** is one integration worktree that merges all ready stream (or slice) branches and checks them together.

1. The train builds **once** and runs the light tiers **once**: T1, T2, the surface parity test, node tests and UI tests.
2. A failure is traced to the branch that caused it, and that branch's agent fixes it (section 3: at most one round).
3. Then the PRs merge **in order**. **The main session merges; agents never merge.**
4. **Branches never build and never run `dotnet test`.** A branch runs only the Python module guard (`tools/module-guard/guard.py`) and the node tests.
5. Work that depends on PRs of a running train branches from the pushed train branch `origin/train/<n>`, not from `main`.
6. Machine limit: 11.7 GB RAM. Five parallel builds crashed it, so **every** build or test goes through `C:/titan-wt/scratch/with-build-lock.ps1` (2 slots). Worktrees, build output and scratch live on `D:` (see the heavy-files rule) when `C:` is short.

### 2a. One shared build, light tests per batch, the heavy run once at the end (owner, 2026-12-24)

Owner: "heavy tests, heavy builds, heavy compiles should be done at the end of all these tasks" and "Focus on doing tasks, not test them. Make the tests more batch-wise." Until the last conversion batch is on main:

1. **Job sessions run no build and no test.** They write definitions, engine parts and spec tests, delete the C#, run the Python guards, push, and list the branch as ready with its commit, its Jira keys and its new and changed test classes.
2. **One session runs the train and is the only one that builds:** merge the ready branches, build once, collect all compile errors and fix them together.
3. **Light tests once:** the test classes the branches added or changed, the tests of a touched engine file, and the definition checks (`ShippedContainerDraftsTests`, `DefinitionGuardTests`, the definition catalog tests). No SQL Server test, no surface test, no golden recording. This replaces the tiers of point 1 above.
4. **One fix round,** then only the failed classes run again. A branch that still fails leaves the train and rides with the next one.
5. **The heavy run comes once, at the end:** clean build, full test suite, surface and goldens, SQL Server tests, a running main on a converted database, the browser. Until then these are open lines on the QA checklists ("not done - heavy run at the end") and do not hold In Review.
6. **Known price:** between trains a break in a class nobody changed can stay unseen until the heavy run.

This replaces, for the redesign, "merge each finished slice into `main` immediately" (chapter 00 section 0.3, AGENTS.md step 4) and "each slice runs its own full gate" (chapter 05). The forward-only rule of chapter 00 still holds: a train never restores an older implementation over a newer one.

## 3. Acceptance and reviews (owner 2026-12-12)

- The **acceptance check** is the spec's own tests, plus the module guard and the surface parity test. Nothing else is required to accept a stream.
- There is **no open-ended review**. When a review is needed it is a **checklist against the spec**, and only a **loss** (a capability or text that the baseline had) or a **security gap** counts as major.
- **At most one fix round**, done by the agent that wrote the work.
- **Minors go to Jira** as issues in the sprint and never start a fix round.
- A tool or test has a **frozen scope**. A gap found later becomes an issue; it does not widen the tool.

Why: open-ended reviews always found something, widened the scope (the surface test grew from 11 modules to 168 groups), and the fix rounds cost more than the work.

## 4. Learn once (owner 2026-12-12)

Spend the effort on writing it right the first time, not on testing and fixing afterwards.

- Every known bug class is written down in [chapter 13](13-known-pitfalls.md), numbered. **Check your work against every pitfall before you push**; briefs cite "pitfall N".
- After every train failure or review finding, the main session adds **one line** to chapter 13, so the same bug class is not produced again. Do not renumber: add new lines at the end of their group with the next free number.
- A new bug class is acceptable only in a genuinely new situation.

## 5. Module by module (owner 2026-12-16)

The redesign no longer runs in waves over one layer of all modules. It goes module by module ([chapter 10 section 0.2a](10-module-development-pattern.md)):

- **Plan first, then do.** No module is converted before the owner has approved the plan.
- **One builder takes one module from start to finish**: model, flow, menu, roles, texts, and the deletion of its old code, in one branch.
- **An engine part is built with the first module that needs it**, only as far as that module needs it, and shaped so that the next ones can use it.
- **The pull request says what it deleted**: the module code lines before and after. A pull request that only moves module code is not accepted.
- Merge trains, the one fix round and the light tests of the sections above stay as they are. The heavy tests still run once at the end, on the owner's go.

## 6. Two steps: definitions first, deep improvements last (owner 2026-12-18)

The redesign has two steps. Step 1 brings every module onto definitions in the database as fast as the pattern allows. Step 2, planned after the last module, improves the engines and the definitions in depth.

**Step 1 (now), per module job:**

- The job is finished when the module's C# is deleted and `main` runs the module from its definitions. Finishing it in a way that does not harm the pattern is enough; it need not be elegant.
- **Light improvement only**: improve the closest engine part or component once, with the one input this module needs ([chapter 10](10-module-development-pattern.md) section 0.2 rule 5), and move on. A special behaviour goes into the engine as chapter 10 section 0.2a rule 4 says.
- A model may sit on the module's existing table. Moving data, renaming tables and shrinking definitions wait for step 2.
- **The engine change rides in the module's pull request**, declared with `engine-change: SCRUM-n`. This replaces, for step 1, "its own branch and pull request" (chapter 10 section 4 point 5) and the separate Jira issue per gap (section 4 point 3): one line in the pull request names the gap and its input.
- **One build and one light test run per wave**, at its end, with the before/after scenario run on the test copy. A module job runs only the Python guards. This replaces "once per train" in section 2 for step 1.
- Behaviour stays as it is. A difference is listed for the owner; a wanted change is a backlog issue.

**Still refused in step 1** (this harms the pattern): a definition that calls module C#, module code outside the engines, components and controllers, and old module C# moved under a new name.

**Step 2 (after all modules), not before:** merging duplicate engines, splitting large engine files, merging renderers, normalising and shrinking definitions, moving old tables to model tables, removing unused engine parts, making special behaviours standard. A builder who sees such a need in step 1 adds one line to the step 2 list and continues.

## 7. Refactoring by translating (owner 2026-12-19)

This is one type of work: moving an existing module off its C# onto the four definition kinds (module, model, flow, screen) and deleting the old code. It is the method for the rest of step 1 (section 6). It does not change the other types of work: rebaselining (restore what drifted from the baseline), creating a new definition or module (guideline 10 and 14), bug fixes, and step 2 deep improvements each keep their own rules. If a job is not "an old module leaves C#", this section does not apply.

**Why.** Wave 2 converted operation by operation. That copied the shape of the old code into the definitions (one model of 2,992 lines), produced many narrow engine inputs (24 parts for three small modules), and builders stopped half-way at each missing part: Help was converted, Tasks reached 18 of 61 operations, Vdr 4 of 18.

**The steps.**
1. **Extract.** Read-only, for all remaining modules at once: one translation sheet per module that says what the module does, not how its C# is cut. Sections: models and fields, lists and reads, forms and writes, flow, special logic, addresses, used by / uses, and a mapping of each item to a definition kind and the engine input that covers it, or GAP.
2. **One gap list.** All sheets are merged into one list of missing engine inputs, checked against guideline 15, with one conversion order: a module comes after the modules it calls.
3. **Build a gap once.** A gap is built with the first module that needs it, as a generic optional input with a spec test, and added to guideline 15.
4. **Rebuild from the sheet.** The module's definitions are written from its sheet, model first. The sheet is also the test list.
5. **Delete the old.** When the lists, forms and flow of the sheet work on the running test copy, the module C# is deleted from main in the same PR. Git history keeps the old code; nothing is archived in the tree.

**Limits.**
- Only work that brings a module closer to "runs on definitions, C# deleted" is done.
- Overall look and function must be right. A small difference (an extra column, a changed refusal text, a 500 that became a 400) is listed in one line and not chased.
- Light engine improvement in each step; deep improvements wait for step 2 and the owner's go.
- One builder at a time for code, builds through the lock, each module committed only when it builds and works. A part that cannot be finished is reported, not left half-done in the tree.
- What stays as code on purpose (a seeder with outside addresses, a piece owned by a module not yet converted) is named in the PR.

Three checks for every translating job (wave 2 audit, 2026-12-20):

- Never re-record goldens blind: read the diff, and fix or accept (with a reason) every role, row or address change.
- Map every check in a service before deleting it: eligibility, row filters, validation, refusals, normalize, limits. Each one becomes a definition rule or an engine input, and a spec test on the shipped definition shows it.
- Replace deleted tests with spec tests on the shipped actions: at least refusal for a user without rights, and row visibility.

## 8. Closing sweep of a wave (SCRUM-1250, 2026-12-21)
Before a wave is reported, run these and put the output in the report (a number you did not measure is "converted, not verified"):
- `python tools/module-guard/guard.py --base origin/main`, `python tools/module-guard/g3_literals.py`, `python tools/module-guard/module_code.py --base origin/main --report` (its `engine-names` lines: every new item is a module name a wave put into an engine), and `module_code.py --places` for the converted modules.
- grep every deleted class, interface, DTO and key under `PEMS.*` for `*.cs`, `*.cshtml`, `*.razor`, `*.js`, `*.css`, `*.json`; only docs, `.claude`, `.github` and the changelog may still name it.
- grep the module's name, its entity types and its tables in C# (case-insensitive) and list what is left, by file and why: "what remains" is part of the report, never rounded to zero.
- every new engine input has a shipped definition that uses it and a line in guideline 15; every trap found has an entry in guideline 13.
- the lock files (`tools/module-guard/`, `.github/workflows/`, `.github/CODEOWNERS`) change only with the owner's yes (in chat, or his own `lock-exception` comment; never written by an agent); list them in the pull request text, do not edit them in an ordinary slice.

## 9. Jira audit at the end of a wave (SCRUM-1250, 2026-12-21)

When a wave finishes, audit Jira once, before the report:

1. List the open-sprint issues that are not Done and not In Review, and the backlog issues of the same area. Mark each as done by this wave, partly done, stale (old wording, superseded by translating) or unrelated.
2. Comment on the done and partly done ones with what moved and where (branch or PR). Change a status only after the PR is merged and the result is checked on a running main.
3. Put every accepted difference and every part left out into one new issue in the open sprint, assigned to the person who asked for the work, named "<wave> follow-ups". Do not leave them only in the PR body.
4. Tell the owner which stale issues could be closed; the owner decides.

### 9a. Every job starts in Jira and ends in Jira (2026-12-23, owner)

This is not a new rule. Chapter 00 (sections 0 and 1) and AGENTS.md already say it: no code before the issue is In Progress, every issue of a block ends In Review with `qa-pending`. It was followed until 2026-12-15 (each stream had its own issue, SCRUM-1318 to SCRUM-1341). It stopped on 2026-12-16: the owner said "finish the open jobs, start no new issue" for that replanning moment, and the agent kept it as a standing rule, so about 125 commits in seven days (the MOC pilot, waves 2 and 3) went under the umbrella key SCRUM-1250 with no issue of their own, no start step and no In Review step; the builder briefs never named Jira. "No new issue" ends with the block it was said for. For the redesign waves:

1. **Before the first builder starts:** the wave (or round) has its own issue in the open sprint, made with the chapter 00 checklist (Step 0 line, `[#n]` title, labels, Why / What to do / Done when / Depends on), assigned and **In Progress**. One issue per train; its description lists the jobs. A start comment names the jobs, the base commit and the branches.
2. **Every brief carries the issue key.** Commits and the pull request use that key (not only the umbrella key).
3. **When a job ends**, a comment on the issue, starting "Agent: Claude Code": the branch and commit, the C# deleted, the engine inputs added, what is left (file and why), the differences. A builder that has the Atlassian tools writes it itself; otherwise the parent session writes it from the hand-over note, on the same day.
4. **When the pull request merges:** comment with the PR, the checks run and what is not verified; move the issue to **In Review** with `qa-pending` (Done is the owner's). Leftovers go to one "follow-ups" issue (section 9 point 3), never only in the PR text.
5. **A stopped or failed job** also gets its comment: what is in the worktree and who continues.

A wave report is not complete until the Jira comments of its jobs exist.

## 10. Findings of wave 2 (Vdr, Tasks, Help) for the next waves (SCRUM-1250, 2026-12-21)

What made wave 2 slow, and what to do the next time:

1. **Plan the order once:** logic sheet, then the generic engine parts, then the definitions, then delete the C#, then the closing run. Builders that were told "convert" before the parts existed stopped on "engine part missing". Brief them to build the part in the same job.
2. **"Needs a database" is not a stop.** This machine has no SQLEXPRESS and the disposable-database guard must stay. Verify by running main on PEMS_MAIN_TRY (start from the worktree, stop by process id) and compare old and new on the same database back to back. Say "converted, not verified" only when that was impossible.
3. **Find the leftovers with four greps before the report:** deleted class names, module slugs and entity names in engine and catalog files and comments, adoption names such as `"entity": "X"` in JSON, and literal keys (`vdr.item`) used from C#. The last one is the "JSON called from C#" pattern in reverse; it was the biggest hidden leftover.
4. **Every new engine input** needs a shipped definition user and an entry in guideline 15 on the same day (`everyRow` had neither).
5. **Lock files:** a wave that adds a check or changes `tools/module-guard` needs the owner's chat yes for `module-code-lock`. Plan the request for the end, list the exact edits (stale strings, accepted-legacy entries) in the report.
6. **Cost of a closing run:** build about 9 minutes under the lock, light suite about 55 minutes. Run it once per train, in the background, after the last builder.
7. **Parallel work:** a session started by another session cannot start sessions under Remote Control. Use a Workflow with one git worktree per builder, cut from the train tip, disjoint files, merged by the parent. Three builders at a time at most (11.7 GB machine).
8. **API outages kill all running agents.** Relaunch with a note that the worktree may hold partial uncommitted work, and keep the brief short enough to restart.
9. **Record a wave's accepted differences in Jira** (one "follow-ups" issue in the open sprint) and in the PR body; the Accepted golden files are emptied by the recorder.
10. **Where growth hides:** module folders that grow during another wave's work (see `module_code.py --report`). Check the report before and after every builder.
11. **Clean up a worktree the moment its work is finished** (2026-12-22, owner). A worktree is finished when its branch is merged, or its pull request is merged or closed, or all its commits are on a remote branch and nothing is uncommitted. Then, in this order: (a) delete its `bin`, `obj` and the `--artifacts-path` folder on `D:`; (b) from another worktree (never from inside it) run `git worktree remove --force <path>`, then `git worktree prune`; (c) keep the branch (it is the record), delete it only after the merge. Never remove a worktree with uncommitted files or commits that exist nowhere else, and never remove `wt-main-run` (it holds the running-main environment). The step that merges a pull request owns the cleanup of every worktree that fed it: the parent session lists `git worktree list` before its closing report and removes the finished ones; a builder removes only its own `bin`/`obj` and says "worktree finished" in its hand-over note. A wave is not closed while finished worktrees remain.
12. **Merge a finished part to `main` at once; do not hold it for a train** (2026-12-23, owner). A part is mergeable when it is a whole unit of real size (a service with its pages deleted and running on definitions, a finished engine part with its users, a finished job such as the editor or the start-up audit), it builds, its own tests and the guards pass, and it leaves nothing half-converted. Then open its pull request to `main`, merge it when the checks are green, write the Jira end comment and clean up its worktree (rule 11) in the same step. Do not wait for sibling jobs of the round; they merge `main` into their branch and go on. Size matters: prefer large tasks and large merges. A few lines, one helper or one renamed input is not a part of its own; it rides with the unit it belongs to. A red `module-code-lock` does not stop the merge by itself (owner 2026-12-23: "you check the guidelines instead of the lock check"): the merging agent checks the part against the guidelines instead, and merges when all of these hold: (a) the part adds no hard-coded module code (no new module C#, no module name or slug condition in an engine or component); (b) everything specific is in the four definition kinds; (c) the replaced C# is deleted; (d) `module-guard` and `jira-key` are green; (e) the lock's red reason is one of: a recount of code that was not added, a place counted under another name, an engine part that grew for a generic input, or a lock file listing deleted code. The agent writes the lock's reason and this check into the pull request and the Jira comment. If the lock is red because module code really grew, or a lock file was edited, the pull request waits and the owner is asked.
    **Why it did not happen before:** nobody owned it. Builder briefs said "delete bin/obj" but never "the worktree is finished"; a worktree cannot remove itself while a shell stands in it (the removal failed with "Permission denied"); and the merge came later, in another session, whose closing report did not list worktrees. About 25 worktrees from waves 0 to 2 (about 30 GB on `C:` and `D:`) stayed until the disk was full.

## 11. TEMPORARY: the ERP Phase and the names of the work (owner 2026-12-25, SCRUM-1250)

**The ERP Phase** is the whole work of now: everything the application is made of stands as a definition in the database, readable and editable there, and no module code is left. It covers the conversion of all modules, the menus, the readable definitions, the way of the definitions into the database and the definition editor. It ends with the Big Test. "The ERP Phase" means all nine parts; "ERP 6" or "Readable" means one part. In Jira: label `erp-phase`. The state of an issue stands in Jira, not here.

| Name | What it is | Issues | Order |
|---|---|---|---|
| **ERP 1 Core** | purchase, stock, item master, production, quality, maintenance, assets, organization on definitions; their C# deleted | SCRUM-1350 and the issues of batches B1 to B3 | in `main` |
| **ERP 2 Rest** | letters, reliability, workspace, permits, documents, AI, indicators, barcode, imports, engine catalog | batches B4 to B10 | in `main` |
| **ERP 3 Clean** | limitations removed, flags instead of names, side menu from definitions, accepted pages as definitions, simpler code | SCRUM-1370, 1378, 1379, 1382 to 1387 | in `main` |
| **ERP 4 Cutover** | everything the old way left behind is deleted; every definition reads, writes and approves through the model, not through the two old engines | SCRUM-766, 1398, 1399 | first half in `main`; 1398 beside 6 and 7, then 1399 |
| **ERP 5 Dead Lines** | code, component tags, settings and scripts nothing uses | SCRUM-1396 | beside 6 and 7 |
| **ERP 6 Readable** | a model reads as fields, form, list, detail, access and rules, not as old pages and sources | SCRUM-1328, 1240, 1274 | beside 5 and 7 |
| **ERP 7 Database** | one recorded install step brings all definitions into the database; packages carry every change; base roles as definitions | SCRUM-1397, 1151, 1223, 1224, 1267, 1273 | beside 5 and 6 |
| **ERP 8 Editor** | models, forms, lists, flows, menus and rights changed on the screen, with checks and a rendered preview | SCRUM-1226, 1266, 1268, 1269; what is still missing of the designers SCRUM-65, 78, 81, 88 | after ERP 6 |
| **ERP 9 Big Test** | SQL Server tests, the install on the converted test database, a running `main`, the browser, once for all parts | gets its issue at the start; the rehearsal SCRUM-767 needs the owner's go for the demo site | last |

**Until ERP 9 no wide test run** (owner 2026-12-25): a train runs the compile, the test classes it adds or changes, the classes of the files it touches and those that failed, about 10 minutes. What needs more is written on the list for ERP 9.

After the ERP Phase, or beside it on the owner's word:

| Name | What it is | Issues | Starts |
|---|---|---|---|
| **Dashboards** | measures, formula editor, dashboard engine and editor, the old dashboards moved | SCRUM-1388 to 1394 | only on the owner's go |
| **Access** | who may see or do what: rights questions and gaps found on the way | SCRUM-1140, 1149, 1179, 1193, 1322, 1326, 1332, 1333, 1337, 1338, 1347, 1380, 1395 | each needs the owner's answer |
| **Overlaps** | modules that do the same thing twice: one or two of them stay | SCRUM-1043 to 1050, 1271 | owner decisions |
| **Engine Extras** | engine inputs no page needs today, and the clean-up of old rows and tables | SCRUM-1159, 1160, 1187, 1216, 1227 to 1229, 1234, 1243, 1244, 1275, 1314 | when a job needs one |
| **QA** | the owner's check of what is In Review, with the QA checklist and the list of differences | everything In Review with `qa-pending` | best after ERP 9 |

**Delete this section** when ERP 9 has passed and each other name is done or has its own Epic. A new issue that belongs to a name is added to its row by the pull request that needs it.
