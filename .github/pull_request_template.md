## What and why
<!-- one or two sentences -->

Jira: SCRUM-___    Plan ID (#): ___

## Checklist (Instructions rules 7, 22, 25)
- [ ] I read `docs/guidelines/` (README reading map) and the related Jira issues before starting
- [ ] Existing code/components were reused or modified; any new component was added to the library first
- [ ] Guideline updated (`docs/guidelines/learnings-log.md` or a chapter), or: nothing to add
- [ ] One branch for this task or approved batch; branch, commits and this title start with the Jira key (all batch keys listed here); the branch is deleted automatically after merge
- [ ] Plan row file `plan/rows/NNNN.md` updated (Status via Jira; Evidence/Report written if closing; `plan_sync.py report <id> "..."` does it) and `python tools/plan-sync/plan_sync.py check` passes
- [ ] Supportability Matrix row added or changed
- [ ] CHANGELOG.md entry
- [ ] Tests added or updated; the affected groups pass - or this PR lists the commands I could not run (they become line 1 of the QA checklist)
- [ ] I ran only the touched pieces (`gates.py --base <start> --run`), one test process at a time, SQL classes at most 5 per run, stopped under 1.5 GB free RAM or after 20 minutes; no whole namespace, SQL family or `PEMS.slnx` unless the owner asked (guideline 05, SCRUM-1211)
- [ ] Schema change has a migration (never edit an applied one); new settings are in every `env/*.env` file
- [ ] **Change manifest** (SCRUM-585): this PR declares, in its description, what a customer's update needs: `migration:` (new migration or none), `feed:` (data the migrator feeds or none), `definitions:` (definitions shipped, as files under `PEMS.Persistence/Definitions/System`, or none)
- [ ] **Robust Flexible DEC** (guideline 10 section 0): the description carries `Robust Flexible DEC: layer = data | component | engine; ladder = use | extend (input: ...) | create (candidates: ...); texts fa+en: yes`, and the change adds none of the fallbacks of section 0.5
- [ ] **Definition-only** (guideline 04 section 7): a new or changed form, page, menu, action, data source or permission is a definition (no new controller, view, handler or inline script); `python tools/definition-audit/audit.py` shows no new compiled screen
- [ ] **Plan check** (SCRUM-1250): before coding I ran `python tools/module-guard/plan_check.py <plan>` and followed its pattern (an engine extension where it said so); `python tools/module-guard/module_code.py --explain` shows no refusal
- [ ] **Module as data** (ADR-0017, guideline 10): a module change is only definitions under `PEMS.Persistence/Definitions/System/{kind}/core/{module}-*.json` (no controller, view, script, style, entity, module migration, seeder or service); an engine or library change is generic and declared here as `engine-change: SCRUM-n`; `python tools/module-guard/guard.py --base origin/main` passes
- [ ] New UI uses PEMS.UI components only (no new raw form/table/modal/badge/button/card markup, inline styles or CDN references); I searched the registry and `PEMS.UI/TagHelpers` first, and a component that almost fit was modified (default output unchanged, tests, registry row), not copied
- [ ] `dotnet test PEMS.UI.Tests --filter AdoptionRatchet` passes; if this PR replaced hand-written markup by a component, the baseline `tools/UiAudit/adoption-baseline.json` was lowered in the same PR (`PEMS_RATCHET_RECORD=1 dotnet test PEMS.UI.Tests --filter AdoptionRatchet`)
- [ ] After the merge I move the issue to In Review with the label `qa-pending`; the QA check in the UI (guideline chapter 07) decides Done
- [ ] Before the move to In Review (and again after every failed QA) the Jira issue has the QA checklist comment and the Tests paragraph, checked against this change (guideline chapter 07 section 1a)
