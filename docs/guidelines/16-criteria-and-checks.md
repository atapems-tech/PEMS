# 16. Criteria and checks

What "good" means in PEMS, how it is measured, how we go forward, and which check a task needs. The one home of all four (owner 2027-01-01); the other chapters say how to build, this one says how we know that it is right.

The measure is one script: `python tools/definitions/score.py`. Nobody reports another table, and nobody gives marks.

## 1. The criteria

Six categories, in the order of repair: what users notice comes first. The goal of every criterion is 0 open places. Names in code style are those of the script; "by hand" means that a person looks, and the open lines stand in `docs/audits/score.json`.

### Works: nothing is lost, nothing is broken

| Criterion | What makes it worse | What people notice | What makes it better |
|---|---|---|---|
| `definition-faults` known faults in definitions | a field, list or action changed without its neighbours | a button that refuses, a field that is emptied | repair the definition; `faults.py` says which class |
| `engine-faults` known faults in engines | a failure that is swallowed, a method written twice | nothing happens, and nobody says why | repair the cause in the engine ([pitfalls](13-known-pitfalls.md)) |
| `fields-lost` form fields that nothing saves | a field without the step that reads it | what was typed is gone | read it in the step, or take the field out |
| `reader` findings of a reader, by hand | a change no script can judge | small surprises in daily use | repair it, or the owner decides |
| `test-run` the full test run, by hand | many batches without one | an old function breaks unseen | one full run at the end ([chapter 05](05-environment-and-commands.md), "Tests") |

### Safe: rights and data

| Criterion | What makes it worse | What people notice | What makes it better |
|---|---|---|---|
| `closed-addresses` pages, lists and actions nobody can open | a new condition that refuses everybody | an empty or refused page | repair the condition; a stored snapshot is no proof that it is right |
| `exceptions` accepted exceptions of the fault checks, not read again | "this one is right" said too easily | a real fault hides among them | read it once more; a good reason moves it to `kept`, else repair it |
| `rights` questions about rights, by hand | a right that changed or was never decided | someone sees too much, or too little | the owner decides; then it is built and tested with a refused person |

### Editable: from the database, and it takes effect

| Criterion | What makes it worse | What people notice | What makes it better |
|---|---|---|---|
| `no-place` settings without a place or title in the editor | a new setting added only in the engine | it cannot be found or changed | its line in the catalogue, its title in fa and en |
| `not-allowed` shipped settings the editor would refuse | a definition that is ahead of the catalogue | saving fails | correct the catalogue or the definition |
| `edits` the fixed edits, by hand: edit, save, publish, refresh the page of a user, see it | an engine that keeps the old state | published, and nothing changes | try it, repair the cause |

### Clear: for users, and for who edits

| Criterion | What makes it worse | What people notice | What makes it better |
|---|---|---|---|
| `one-language` texts in one language | a text written in code | Persian text on an English page | both languages |
| `not-translated` texts with the same words in both | a text nobody translated | English words on a Persian page | translate it; a known technical term is kept with its reason |
| `pages` pages nobody looked at since their last change, by hand | many changes in one batch | a broken look | open it, in both languages and themes ([chapter 07](07-qa-check-in-the-ui.md)) |

### Reusable: one engine for everything

| Criterion | What makes it worse | What people notice | What makes it better |
|---|---|---|---|
| `module-lines` code and calls for one module | a service, page or script for one module | every change needs a programmer | a section of its definition ([chapter 10](10-module-development-pattern.md) section 0.3) |
| `module-names` names of a module in generic code | a condition on a name | the next module cannot use the engine | a setting the definition fills (section 0.2e) |
| `repeated-blocks` parts that stand twice | copy and paste | one place is changed, the other forgotten | one shared part, or the default |
| `wrong-home` parts outside their home | a part of a model written in a page | the same thing stands twice | `homes.py --move` |
| `idle-settings` settings no shipped definition uses | a setting made "for later" | a longer editor, with settings nobody tried | use it in this task, or delete it |

### Simple: little code, easy to read

| Criterion | What makes it worse | What people notice | What makes it better |
|---|---|---|---|
| `long-code` methods and files that are too long, deep or packed | everything in one place | a repair takes long and breaks something else | split by what it does; 60 lines a method, 400 a file |
| `repeated-lines` code lines that stand twice | copy and paste | the same fault in two places | one shared method |
| `reads-in-loops` database calls inside a loop | one question for each row | slow pages with many rows | one question for all rows; where a loop over batches is right, keep it with that reason |
| `long-conditions` very long conditions | several rules in one text | nobody dares to change it | rules with names |
| `spare-values` definitions that repeat what the engine has anyway | a default written again | long definitions | `spare.py --write` |
| `other-forms` definitions that write the same thing another way than the rest | written by hand, or from an old example | each place has to be learned again | `tools/unify/shorten.py --write` |

## 2. How it is measured

- **A count is a fact:** a place is open or it is not. `score.py --open` names each one with its file; that list is the work list.
- **The percentage says how much of the work is done.** It is calculated: `1 - work left / work at the start`. Each criterion has an estimate of the tokens one place costs; more than 50 places of one kind count as 50, because a script repairs them. 100% appears only when nothing is open.
- **The start** is the same script on the state of 26 December 2026, the day of the first audit. It was counted once and stays. A place found later raises the start, so a new finding lowers the percentage honestly. Checks made for today's form of the definitions count a little too much on the old one.
- **Hours** come from the tokens by one number in the script (`SECONDS`), without builds and test runs. After a batch compare tokens and time with the estimate; when they differ by more than a third, correct the numbers between two batches and say so in the report.
- **Kept places:** a place that is right as it is goes into `kept` of `docs/audits/score.json`, with a reason that says what would be worse without it. The check refuses one that is not there any more.
- **The criteria are fixed** until all are at 100 (owner 2027-01-01): nobody looks for a new kind of finding in between. Afterwards a new one needs a fault a user had, a count a script can make, a line in the script and a row here; it is repaired everywhere in the change that adds it.

## 3. How we go forward

1. **What a task touches it finishes, and then it is closed** (owner 2027-01-01). Every criterion is at 0 in the files of the change before it is merged (`score.py --ready`: `TOUCHED`). A closed file is not audited again. It opens again for two reasons only: somebody reports a fault, or a task changes it.
1. **Nothing goes backward.** A pull request whose counts are above the stored ones is red (`tool-tests`). Lower counts are stored in the same pull request: `score.py --update`.
2. **The order:** Works and Safe, then Editable and Clear, then Reusable and Simple. Inside a category first what closes a whole criterion.
3. **A batch is a slice of the work list,** about 50 to 70 places that one build can carry. It ends with the table before and after.
4. **The tokens go to the work,** at least four fifths of a batch. Reading, checks and Jira share the rest: one issue per job, written at its start and at its end.
5. **A repair is for all places of its kind,** at the cause. A fault that came twice becomes a class in `faults.py` or a criterion, so that nobody has to look for it again.
6. **A table at 100% is the start of daily work, not its end:** new work keeps it there. What no script can count stays with the reader and the fixed edits.

## 4. Before and after a task: which check, when

Take the first row that fits; nothing more is asked.

| Task | Before the start | After the end |
|---|---|---|
| **Small:** a fault, a text, one setting | `where.py <words>` | `score.py --ready` |
| **A model, module, workflow or screen,** new or changed | `where.py`, then `plan_check.py <module>`: does it fit what exists? | `score.py --ready`; try it once in the program: change it in the editor, publish, refresh the page of a user |
| **A page, a list or a style:** how it looks or what stands on it | open it, wide and on a phone; note what a user can do there ([chapter 02](02-ui-and-components.md) section 9) | `score.py --ready` (it names what was taken away); `tools/UiAudit/look.js` on the pages that use it, English and Persian |
| **An engine or component,** new or changed | `where.py <Class>`: who uses it, which tests | `score.py --ready`; name its test classes; open one page that uses it |
| **Large:** a refactor over many files, a new engine, something renamed or deleted everywhere | `score.py`, so the start is known; the graph once (`tools/graphify/update.py`) | all of the above, and one reader (below) |
| **The end of the whole work, a release** | the owner's go | every test (`gates.py --all --run`), the fixed edits and pages in `docs/audits/score.json` |

`where.py` and `score.py` stand in `tools/definitions`, `plan_check.py` in `tools/module-guard`. `--ready` runs the audit and the guards at the same time, in about a minute, after the commit and before the push.

**A reader** comes once, at the end of a large task, and did not do the work.
- Reads only the lines `areas.py` shows as open, at most about 60 000 tokens, then closes the area. Nobody reads the whole code again.
- Answers five questions, each with yes, or no with file and line: Can a user still do everything from before? Does it open for exactly the roles that should have it? Is every part there only once? Can an administrator change it in the editor? Does a refusal say what is wrong?
- A finding is a line under `reader` (or `rights`) in `docs/audits/score.json`, and its `found` goes up by one.

## 5. How to audit: what the audits of December 2026 taught us

Many audits gave many numbers and few repairs. These ten rules are the result; they bind every agent.

1. **One touch, one audit, one job until 100, then closed.** The audit of a place and its repair are one job. No audit without the repair, no second audit of a closed place.
2. **The question comes before the reading.** The criteria, what counts as a place and what closes it are written down first. Who reads without a question always finds something else.
3. **A script counts, a person never gives marks.** Two readers gave the same code very different percentages. A reader says yes, or no with file and line.
4. **A finding is proven or it is none:** the file and line, what a person does, what goes wrong, seen in the code path or in the program. "Could be better" is no finding.
5. **Doubt the tool first.** 27 "untranslated texts" were 0, and files that only moved raised four counts. Look at ten hits of a new check before you report its number.
6. **Repair the cause, everywhere, at once.** All places of the kind in the same change; a fault that came twice becomes a check.
7. **Read only what changed** (`areas.py`), once, at the end of a large task, by someone who did not do the work.
8. **What users see is tried, not read:** change, publish, refresh the page. A stored snapshot proves that nothing moved, not that it is right.
9. **A place that stays needs its reason,** in `kept`, once. With the reason it is closed like a repaired one.
10. **Report one table, before and after, and what was not checked.** A number that changed because the rule changed is said so.
