# 15 Engine inputs

What a definition can say is the list of inputs of the engines. That list has one home, `PEMS.Application/Definitions/definition-catalog.json`: the editor shows it, the check of a definition uses it, and it holds the type, the default and the meaning of every input in fa and en. This chapter says how to look an input up, the rules for using them, and how to add one.

## 1. Look an input up

```
python tools/definitions/inputs.py action:record.save     # an action, with all its inputs and a shipped example
python tools/definitions/inputs.py source:record          # a source of rows
python tools/definitions/inputs.py flow.vote              # a part inside another one
python tools/definitions/inputs.py badge                  # a component
python tools/definitions/inputs.py numbering              # a word: everything that holds it
python tools/definitions/inputs.py                        # every key
```

- **Do this before you ask for a new engine part.** Search with two or three words, the general one too ("lines", "group", "once").
- In the editor (`/p/definition-studio`) the same inputs stand beside the part you work on.
- The answer of the tool is what the engine takes. When a text of a page says something else, the page is wrong: correct it.

Which part to choose for a need, with the traps:

| Subject | Page |
|---|---|
| A module from start to end | [Build a module as data](../how-to/build-a-module-as-data.md) |
| Lists, choices, totals, conditions, who may read | [Reading rows](../how-to/read-rows.md) |
| Saves, rules, numbers, steps, refusals, quantities, mail | [Writing records](../how-to/write-records.md) |
| Statuses, moves, votes, persons, gates | [Workflows](../how-to/flows.md) |
| Files, exports, imports, reading a file | [Files and imports](../how-to/files-and-import.md) |
| Old tables, a type that changes, shipped rows, rights, upgrade | [Old tables and upgrade](../how-to/adopt-and-upgrade.md) |

Where each section of a definition stands: [chapter 14](14-four-kinds-structure.md). Components: [chapter 02](02-ui-and-components.md).

## 2. Rules of use

**Rows and rights**
- The rows of another module are read under a permission named on the source, lookup, count or step. Never add that permission to `rowAccess` of the model.
- `allRows` needs a permission and a required parameter or a `$user` value (`AllRowsGuardTests`). `openCounts` gives numbers only.
- A model that shows a role only its own records and has an approval also names the approver (`candidate`).
- What the reader may not read is empty in texts, lists, labels and exports.
- Every search asks one rule: the read right, the row access, active, and `search.where`. The parents of a row are written once, in `index.parents`.
- The menu never says who sees an entry; the check of its page decides. A right belongs to the page, not to the entry.
- A right that is declared is asked somewhere (`PermissionSetTests`).

**Sizes**
- More rows than a limit is a refusal, never a cut. A limit is not raised for a table that grows: put the condition first.
- No `limit` on a source a list shows.

**Values and texts**
- Choices, statuses and their titles stand once, in the model or its workflow. Forms, filters, sources, formulas and effects take them from there.
- The stored word of a choice never changes once rows hold it. A published choice is retired, not removed.
- A limit, weight or threshold an administrator may change stands in a settings model, never as a number in an expression.
- A text that is stored is written in the language of the user who takes the step.
- A text with a slot also reads well when the slot is empty.
- A condition that cannot be worked out is a fault: it is logged and refused, never taken as "no" (`BrokenConditionsTests`).

**Writing**
- One model writes a table. A posting reads the balance under a lock; several rows for one key are refused.
- The number and the row are one transaction; two saves never get one number.
- An action that moves a record and an approval beside it moves the approval first. A move only the program takes says `"by": "step"`.
- An index or a mail that fails never refuses the write.

**What customers changed**
- What an administrator changed (menu, role, right, order, workflow, article) stays through an update.
- Only the declared basics are locked: `readOnly` of the catalog, each with its reason. A new one is one line there; nothing else is locked (2026-12-26).
- The module of a definition is the one its key starts with, unless `contents` of another module lists it; no engine works it out in another way (`ModuleContentsShippedTests`).
- A model adopts only a user table of the product. A column marked `[Secret]` belongs to no definition.
- A preview shows sample rows and reads no table.

## 3. Use, extend, create

1. **Use** what the tool finds. Two inputs together often say it.
2. **Extend** the closest engine part with one input. Take the general word for what it does (`keepsHistory`, `ownRowsOf`), not for who asks.
3. **Create** a new handler or source only when no part can be extended. Say in the Jira issue which parts you looked at.

Engines read flags and conditions, never names: no module, table, model, screen or choice stands in engine code. The ladder and its reasons: [chapter 10 section 0](10-module-development-pattern.md).

- An input may be changed or renamed when every definition that uses it is changed in the same pull request. An old name has one reader, the conversion at the start; the engine does not read both.
- An input no definition uses any more goes, with its code and its line in the catalog.

## 4. Add an input

1. **One entry in the catalog:** name, `type`, `default`, `enum` or limits, and `description` in en and fa. The Persian text uses natural words.
   - An action has the key `action:<handler>`, a source `source:<provider>`.
   - An object inside another one gets a key of its own, and the input points to it with `$ref`.
   - Inputs several entries share stand in one entry the others name in `include`.
   - `of` names what the value is chosen from (`fields`, `models`, `statuses`, `roles`, `permissions`), so the editor offers a list. `short` on a list names the property a plain text stands for.
2. **The code that reads it,** in the engine part. It is optional: without it the engine does what it did. An engine keeps no list of names of its own; it asks the catalog (`CatalogInputs.Of`), and its own `Check` says only what the catalog cannot: what goes together, whether an expression can be read.
3. **A definition that uses it,** in the same pull request. An input nobody uses is not added.
4. **What a wrong value does:** an unknown name or a wrong type is refused when the definition is saved, with the place and what is allowed.
5. **The page by subject** gets a line only when somebody has to choose between two parts or can fall into a trap. The meaning stands in the catalog, nowhere else.

`DefinitionCatalogInputsTests` checks that every line has both languages, that an engine reads every declared input, and that shipped definitions name only declared ones. What to run: [chapter 05, "Tests"](05-environment-and-commands.md).
