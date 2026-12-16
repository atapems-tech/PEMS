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
