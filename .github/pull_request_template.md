## What and why
<!-- one or two sentences -->

Jira: SCRUM-___    Plan ID (#): ___

Robust Flexible DEC: layer = data | component | engine; ladder = use | extend (input: ...) | create (candidates: ...); texts fa+en: yes
<!-- what a customer's update needs; write "none" where nothing is needed -->
migration: 
feed: 
definitions: 
engine-change: SCRUM-___

## Checklist (rules: `docs/guidelines/`)
**Before**
- [ ] I read the guideline by its reading map and the related Jira issues; the issue is In Progress and assigned
- [ ] `plan_check.py` ran before the first edit; existing engines, components and definitions were used or extended first

**The change**
- [ ] A module change is only definitions, as files of a model or module (`model/core/<module>.<slug>.json`, `module/core/<module>.json`); no code for one module or one screen (chapter 10 section 0.5)
- [ ] Engines read flags and conditions, no names; a new input is generic, used by a definition here and listed in chapter 15
- [ ] New UI comes from registered `PEMS.UI` components; a component that almost fit was extended, with its test and registry row; no inline style, script or CDN
- [ ] Access and behaviour are as before; each difference is an issue and a line of the QA checklist
- [ ] A platform table changes by a new migration, never an edited one; a new setting is in every `env/*.env`
- [ ] No secret, customer name or personal data
- [ ] What this change replaces is deleted; `file_audit.py --changed` shows no file worse, and `simple.py --check`, `module_code.py --explain` and `guard.py --base origin/main` pass

**Tests** (chapter 05, "Tests")
- [ ] The shared build that contains this change is green, with its light tests; a fixed fault has a check that would have found it
- [ ] Changed snapshots were read line by line; a lowered adoption baseline is in this pull request
- [ ] What did not run is listed here and on the QA checklist, with its command

**Records**
- [ ] Branch, commits and title carry the Jira keys
- [ ] Plan row (`plan_sync.py report <id> "..."`, `plan_sync.py check` passes), Supportability Matrix, CHANGELOG.md
- [ ] Guideline or learnings log updated, or: nothing to add
- [ ] After the merge: In Review with `qa-pending`, QA checklist and "Try it:"; branch and worktree cleaned up
