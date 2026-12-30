# 07 - QA check in the UI

Read this when an issue moves to In Review, when you check an issue, and when a sprint is reviewed.

- **In Review** (conditional done): the work is in `main`, checked as far as the session allows, and every open check is a line of its checklist.
- **Done:** a person other than the author saw it work in the real program. Tests and this check are one step; Done needs both.

## 1. Flow

`In Progress` -> merge into `main` -> **`In Review`, `qa-pending`** -> check -> `qa-passed` and **`Done`**, or `qa-failed` and back to **`To Do`**.

- **The author does not wait** and goes on with the next issue (2026-10-27). Whoever checks takes issues from In Review at any time.
- One label at a time: `qa-pending`, `qa-passed` or `qa-failed`. The author sets the first, the tester replaces it.
- A failed issue is repaired forward: new branch, new pull request, In Review again. Nothing is reverted on `main` for it.

## 1a. Entering and re-entering In Review (author's duty)

1. **A comment "QA checklist"** (section 5): first the light run of the batch, then one line for each *Done when*, then the standard lines that fit, with links to steps that already stand somewhere (section 5a).
2. **An honest test note:** what ran with its counts, and what did not run with its command and reason. For documents only: "n/a (docs only)" and the read-through of section 6.
3. **"Try it:"** page, click and what you see (2026-12-27).
4. A new manual check stands in its README (section 5a).
5. **After `qa-failed`:** a new comment "QA checklist - round N" with the failed lines, one line for each Bug, the areas the repair touched and two neighbours. The old comment stays.

If one of these is missing, the tester says so and asks the author.

## 1b. Nothing that was not run lives only in a message (2026-10-27)

- **Everything that did not run is an open line** with its reason and its command or steps. Jira is the only place every tester can read; a sentence in the chat or the pull request is lost.
- Usual open lines: SQL Server tests when the machine cannot run them, the browser check, manual checks of the README. The heavy run is one step at the end of the work ([chapter 05](05-environment-and-commands.md), "Tests"), not a line of each issue.
- The author marks only what really ran: `Pass (author, <date>)` with the counts.

## 1c. A checklist holds checks only; gaps are issues (2026-11-20)

- A line is a command, a check ID or a step in the browser with its expected result. Missing work is an issue; a decision for the owner is an issue or a word in chat.
- **A gap** gets its own issue before the first one goes to In Review, by [chapter 00](00-task-lifecycle.md) section 1. *Done when* not met means: not In Review.
- **"Differences from before" is a part of its own** after the checks (2026-12-24): `[ ] <id> Improvement|Limitation: before ... / now ... / how to see it`. The one list on `main` is [DIFFERENCES_FROM_BEFORE.md](../qa/DIFFERENCES_FROM_BEFORE.md).
  - A difference is also a Jira issue (before, now, recommendation); it never holds In Review (2026-12-25). Differences are as few and small as possible; a limitation is the last way out, after use, extend and create.
  - Someone sees or may do more than before: that is a defect, not a difference.
- **No QA, review or test issues** (2026-11-28): a check is a line on the issue that made the change; a check of many issues is a line on the issue of the engine they use.
- **A Done issue has no open line.** Lines that are still open move to the nearest open issue, and a comment says where.
- **The issue tells it alone:** what was merged, what ran, what is open, and which issues follow.

## 2. Who and where

- **Who:** a person other than the author. An agent may write the checklist and collect evidence in a browser; the verdict comes from a person.
- **Where:** `main` at a commit you write down, on a test database, or `staging` when the owner has promoted it.
- **Accounts:** one for each role the change touches (`tools/TestAccountProvisioner`), never the real administrator. Only made-up data.

## 2a. Tests and the check

- The rules of tests and builds stand in [chapter 05](05-environment-and-commands.md), "Tests". Done needs green tests and the check on the screen.
- A failure from a missing server is no result. A failure from the code is repaired, never skipped or listed away. Read the message to tell them apart.

## 2b. What a session cannot run

- A merge never waits for a test the session cannot run; `python tools/test-gates/gates.py` prints before the run what stays open here.
- **A visible change always has browser lines:** page, action, what must be seen. One list for the batch, kept also when "nothing changed on the screen" is expected.
- A slow tool is not a failed one: read its state before you repeat the call.

## 3. "Fully in the UI"

Every step is done in the browser, as a user or administrator would: no SQL, no command line, no API call. Set-up that has a screen is done there. A step that needs more is a finding [R20], or a named exception for infrastructure.

## 4. Procedure

1. **Prepare:** read the issue, the pull request and the test plan rows. Fresh browser profile, console and network open.
2. **Complete the checklist** with the standard lines.
3. **Go through it** and mark each line Pass, Fail or Blocked with evidence (screenshot, case, address). Standard lines:
   - the golden path, one edge case, one invalid input: send the form, look at the stored record, open it again;
   - a role that may, a role that may not, and the person who made the record;
   - `fa` and `en`, both directions; desktop and 375 px; both themes;
   - reload and back button; keyboard and Escape in dialogs; console, network and log without errors;
   - two neighbouring screens;
   - for a definition: change one field in the editor, publish, refresh, see it, take it back.
4. **Fail:** each fault becomes a Bug ([chapter 00](00-task-lifecycle.md) section 3a) that is linked to the issue; `qa-failed`, back to To Do. Later test the failed lines and their neighbours again.
5. **Pass:** `qa-passed`, a comment with the result, the test plan row by pull request, then Done.
6. A check that cannot be carried out is a fault of the checklist. Set yourself a time: about half an hour for a small issue, an hour for a middle one.

## 5. Templates

```
QA checklist - <issue key> - commit <hash> - environment <local|staging> - <date>
| # | Check | Result | Evidence |
| 1 | Light run of the batch | Pass (author, <date>) | <counts> |
| 2 | <Done when 1: page, action, expected result> | | <screenshot or case> |
| 3 | Golden path fa and en | | |
| 4 | Role allowed, role denied | | |
| 5 | Desktop and 375 px; console and network clean | | |
| 6 | <did not run: command or steps> | not done - <reason> | |
Differences from before
[ ] <id> Improvement|Limitation: before ... / now ... / how to see it
Try it: <page> - <click> - <what you see>
Verdict: qa-passed | qa-failed - Bugs: <keys>
```

A test that proves a *Done when*, or a proof by a green and a red run, has its own line. The tester runs the cheap ones again.

## 5a. Where the checks live (refer, do not copy)

| What | Where |
|---|---|
| Tests | [chapter 05](05-environment-and-commands.md), "Tests" |
| Screens (M-1, M-2 ...) | [README.md](../../README.md), "Manual checks in the UI" |
| Settings and policies | [env/README.md](../../env/README.md), "Verifying settings (manual checks)" |
| A deployed site | [DEPLOYMENT_README.md](../deployment/DEPLOYMENT_README.md) section 8 |
| Passwords and keys that were exposed | [CREDENTIAL_ROTATION_RUNBOOK.md](../deployment/CREDENTIAL_ROTATION_RUNBOOK.md) |

Write "M-2 (README.md)" in the checklist, not the steps. A new check gets the next free ID in the table it belongs to.

## 6. Issues without a screen (documents, plan, CI, design)

Read the result where it is shown: the rendered file in the pull request, the Jira issue, the run of the workflow. Each *Done when* is found; links and tables work; no secret, internal address or personal data; numbers and names agree with the guideline and between documents.

## 6a. Screen check beside the old version

An issue with a section `## Rebaselining baseline` follows the skill [pems-rebaselining](../../.claude/skills/pems-rebaselining/SKILL.md). For every comparison:

- **Same user, language and data in both.** Two separate environments, each with its own database and port; the old one is never migrated, a working database is never used. Without data a comparison proves only the structure.
- **Open every page, form and action once first,** and read the log: a warning that a part of a page was hidden is a defect.
- **Compare function and layout, not only content:** buttons, tabs and menu; what a click on a row opens; columns, their order and format; filters and counters; empty, loading and error states; both languages.
- **One Bug for one cause**, with every place it touches. The repair is made in the shared engine or component, never hidden in an address, a key or a style of one screen.
- Stop the running program before you build, and check the exit code of the build. Restart after a changed definition file. Snapshots hold no real data.

## 7. Keep the record

Checklists and results stay on the issue after Done. **A posted checklist is never edited or deleted** (2026-10-27); a correction is a new comment that repeats the open lines. Use an old checklist again when its area changes.

## 7a. Sprint review procedure: freeze, audit, sort

1. **Freeze:** what is finished is merged and In Review. Nothing new starts in the sprint.
2. **Audit:** one query lists the issues of the sprint; write down every open line and every "not run". Look at the issues In Review and Done a second time.
3. **Sort:** missing work and other findings become issues by [chapter 00](00-task-lifecycle.md) section 1 (search first); a check goes to its issue; a question goes to the owner.
4. **Close:** an issue is Done when its lines passed or are `N/A` with reason and name. What is not Done moves on with a reason. Lasting lessons go into the guideline.

## 7b. How the check is carried out

- **Each issue is checked for itself;** the review covers what is still open, and the smoke list.
- **The checklist of a review is generated** from the open lines, sorted by area: `docs/qa/SPRINT_<n>_REVIEW_QA.md`. Each area is checked once; a second person repeats a sample, and every line of security, rights and money.
- **Smoke list:** 20 to 30 flows that must always work, in the README "Manual checks in the UI". A Bug in a flow that was missing there adds it.
- **One prepared environment:** a database from a copy, users made by script, mail caught, commit written down. Passwords stay with the tester.
- **Every line in Persian, light, desktop;** English, dark and 375 px on a sample.
- Evidence stands in comments, not in the text of the issue. The heavy run is done once, by one session.

## 8. Related

The test plan page `plan/sheets/test-plan.md` holds the cases and their QA status. What makes an issue ready for this check: [chapter 01](01-engineering-standards.md) section 8.
