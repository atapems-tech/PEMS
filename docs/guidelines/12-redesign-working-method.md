# 12. Several jobs at once

How a batch with several jobs runs, and how an old module leaves its C#. The words (issue, batch, job, shared build, release), Jira, the merge and the clean-up stand in [chapter 00](00-task-lifecycle.md); builds and tests in [chapter 05](05-environment-and-commands.md), "Tests"; how many agents in [chapter 09](09-ai-agents-and-token-efficiency.md).

## 1. The batch

**Before the start**
- Finish one batch fully, then begin the next (2026-12-24). Cut it so that each job owns its files.
- **Investigate once**: one list of what the engines lack for the whole batch, then each engine part once, in the job of its first user and shaped for the next, then the definitions, then the deletions.
- **The brief of a job** says: the issue, its files, the parts of the engine it may change, what done means, who merges and who cleans up. It is short enough to start the job again from it.

**While the jobs run**
- **One job owns its files.** A need in a file of another job is a note to that job. A shared method is changed by one job, properly; nobody adds a second method beside it.
- A job runs the Python checks and names its test classes; it builds nothing.
- **Write it right the first time**: read the real signature, look at the [pitfalls](13-known-pitfalls.md), reuse before you write.
- Engine files are changed once in a batch, planned together. A part another job just finished is extended, not rewritten.
- After an outage start the job again, with the note that its folder may hold partial work. Read the state before you repeat a step.

**Review**
- A review is a checklist against the definition of done. Only a lost capability or a security gap is major. There is at most one round of corrections, by the job that wrote it; the rest becomes issues.
- The scope of a tool or test is fixed; a gap found later is an issue. A fault that can come again gets a check, else a line in chapter 13.

**The shared build**
- One session joins the finished branches, builds once, repairs all compile errors together and runs the light tests.
- **Forward only:** a merge never brings an older version of a file over a newer one. Read the result of every conflict in a shared list or registry.
- Known price: between two heavy runs a fault in a class nobody touched can stay unseen. What did not run is an open QA line.
- Then the finished parts go to `main` ([chapter 00](00-task-lifecycle.md) section 0.3). Small pieces ride with the part they belong to.

**Closing a job**
1. Search every deleted class, key and module name in code, comments and definitions. Report what is left, by file, with the reason.
2. Every new engine input has a shipped user and stands in the catalogue.
3. `module_code.py --report` before and after: no module grew.
4. The pull request says what was deleted and which engine parts are better.
5. Leftovers and differences stand in Jira, never only in the text of a pull request.
6. A changed guard file is asked for early, with the exact edits.
7. A stopped job gets its Jira comment too. A decision such as "no new issues" ends with the batch it was said for.
8. Remove a finished worktree in the step that merges it: its build output first, then `git worktree remove <path>` from another folder. Never one with work that exists nowhere else.

## 2. An old module that still has C#

1. **Write down what it does**, from its code: fields, rules, checks and their order, rights, steps, texts, files, imports, messages. Not its classes.
2. **Map each point** to a section of a model or a workflow, or to a generic engine part that is missing. A check that is not mapped is lost behaviour ([pitfall 29](13-known-pitfalls.md)).
3. **Build a missing part once**, generic, then write the definitions from the list, then delete the C#. Old texts are taken word for word.
4. **Compare** old and new on the same database: roles, rows, addresses, totals, messages.
5. "There is no test database" is no stop: run `main` on the kept test copy. Say "converted, not verified" only when that was impossible.
6. It counts when the old code is deleted and the pages work in a running `main` on a converted database.

## 3. Names of the current work (2026-12-25)

- **ERP Phase** is the whole work, **ERP 1 to ERP 9** its parts; ERP 9 is the **Big Test**, the heavy run at the end. After it: Dashboards, Access, Overlaps, Engine Extras, QA. Their state stands in Jira, not here.
- Dashboards start only on the owner's go. Questions of access and of modules that overlap are the owner's.
