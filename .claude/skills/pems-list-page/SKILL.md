---
name: pems-list-page
description: Add or change a PEMS record list (columns, filters, search, buttons, export) in the model definition; never a hand-written view.
---

# PEMS list (guideline 14; examples: any model under `PEMS.Persistence/Definitions/System/model`)

A list is the `list` section of its **model**, drawn by the list engine. There is no list view, controller or script to write.

1. Open the model. Columns, their order and width, search, sort, filters, buttons and row actions are entries of its `list` section; titles, types and choices come from the fields.
2. A column of another record is a lookup path of a field, not a new query. A list over several models is a **screen** definition.
3. The list cannot say what you need: add a generic, optional input to the closest engine part or component (guideline 10 section 0), then use it. No module name in the engine.
4. Rights come from the `access` section; the list never decides them.

**Rules learned:** a filter that must always be one of N has no "all" entry; status colours are tones (success, neutral, danger, info, warning, dark), not CSS; every text is written in fa and en in the definition.

**Change an existing list by the six steps of guideline 02 section 9:** note its links, buttons, questions, filters and columns first; afterwards `python tools/definitions/taken_away.py` names what is gone.

**Checks:** the definition tests of the touched classes and the surface snapshot; `tools/UiAudit/look.js` for the page, fa and en, wide and phone; both themes are a QA line.
