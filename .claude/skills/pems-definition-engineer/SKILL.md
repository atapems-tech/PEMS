---
name: pems-definition-engineer
description: Add or change a PEMS page, form, list, action, workflow, rule, menu entry or right as a definition (JSON that lives in the database), with no code. Use for any new screen and any change of an existing one.
---

# PEMS definition engineer (guidelines 10, 14, 15)

**Files.** Only two kinds of files exist: `PEMS.Persistence/Definitions/System/model/core/<module>.<slug>.json` and `.../module/core/<module>.json`. They are the product's package; the database holds what runs, and an admin edits it there.

**Where a thing stands**
- In the **model**: `fields`, `list`, `views`, `detail`, `form`, `rules`, `access`, `workflows`, `actions`, `sources`, `search`, `import`, `reminders`, `menu`, `storage` (its table), `shared` (pieces used several times).
- In the **module**: `screens` (pages over several models), `permissions`, `access`, `menu`, `settings`, `seed`, `shared`.
- A table inside a page belongs to the model of its rows. What two places need stands once in `shared`, or in the model that owns it.

**Steps**
1. Look at a definition that already does the same; copy its shape, not its words.
2. Write only what differs from the default. A default you repeat is noise (`python tools/unify/readable.py`).
3. A save, a step or an import is a list of steps the engine knows; a calculation is a formula; a refusal is a rule with its message in both languages. No code is called by name: `operation.invoke` is only for the platform's own admin pages.
4. The definition cannot say it: look for the closest input in guideline 15 and in the component's manifest, extend it generically with a default that changes nothing, and use it. The engine names no module.
5. A must-fill column has a value or a default. A yes/no field over one says `"default": false`.
6. Every list, form, action and step names its right; a link has a target; a text has two languages.
7. The file is a seed: the installer writes it into the database. Later changes are migrations; never change a database directly (guideline 05, "Seeds and migrations").
8. Never lock a field. Only the basics an engine declares are read-only.

**Check:** `python tools/unify/readable.py --compare <revision>` shows that nothing else changed; the surface snapshot shows what did, and each changed line is meant. Then edit it once in the editor, publish and refresh the page: the change is there.
