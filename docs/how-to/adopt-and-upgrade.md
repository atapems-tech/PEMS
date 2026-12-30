# Old tables, shipped rows, and an upgrade

For who gives a model a table that is already there, ships rows, or changes a field that holds values. Inputs: `python tools/definitions/inputs.py model.adopt`, `model.changed`, `reference-data`, `permission-set`. How the release reaches an installation: [chapter 04](../guidelines/04-platform-direction.md), section 7.

## 1. A model over a table that is there

There is one data engine: the record engine over the models. A table gets a model by `storage.adopt`, then its lists, choices, totals and writes are the usual ones.

- `table` is the name, or `{ name, key, schema, base }`. `base` is the table that holds the other half of the row (one table for each type).
- `columns` maps a field to its column. A field without an entry gets a column of its own, `[x-<slug>]`, empty for the rows there are. So a field that is meant to read an old column has to name it.
- `system` names the columns for active, created and changed. `write` lets the model write; **one** model writes a table.
- `values` of a column: each choice or status to the word the table keeps. Several statuses may share one word. `empty` is the text a column stores for no value.
- `sideRow`, `linkList`: a field that stands in a second table, or a list kept in a link table.
- A model adopts only a user table of the product. A view, a system table or the table of an engine is refused at the check and at the start.
- A column marked secret in the code (a password hash, a token, a key) belongs to no model.
- A table of the platform itself (accounts, roles, logs) has `access.fixed`: its access always comes from the package.

The old handlers and sources over an `entity` are gone; no definition may name them (`DefinitionRatchetTests`).

## 2. A field whose type changes

- Say it in `storage.changed`: `{ "due": { "from": "text", "values": "convert" } }`. `convert` takes over what fits, `empty` starts empty. The entry stays after the publish.
- The editor shows before the change how many values fit and which do not.
- The old values stay: in a table of the model its old column gets another name; a column of an adopted table is never renamed, altered or dropped. A change back fills from them.
- A longer text and a larger decimal need no entry.
- Without the right to alter the table, the check says which right is missing and the publish is refused.

## 3. Rows that ship with the product: `seed`

A list in `seed` names a `model` and `rows` (`key`, `values`).

- The `key` finds the row again at the next version: `keyField`, else the only unique field of the model, else `"keyField": "record-key"` (kept by the system, shown nowhere). A list whose rows have no key writes nothing and is a problem of the install.
- `values` does not repeat the key. A lookup value is the key of the target row. The order of the lists follows from that; do not write it.
- A row somebody edited is kept. A row that left the list is switched off, never deleted.
- `addMissing` only adds. `onlyEmpty` fills a table that has no row. `fillEmpty` fills the named values that are empty.
- `"sample": true` marks invented demo rows; they go in only where samples are switched on.
- A settings model needs no rows: its defaults count until somebody saves it.

## 4. Rights and roles that ship

- A `permission-set` of the module declares its permissions, its roles, and who gets what (`grants`). A right that is declared is asked somewhere; a set that contradicts itself is refused.
- `matrix` gives a role its first rights on a module, `system` marks a base role. Both only fill what is not there.
- **What an administrator changed stays** through every update: a role, a right, a menu entry, a place in the menu, the order.
- The menu never says who sees an entry: the check of its page decides. A page that needs a right gets the right, not its menu entry.

## 5. When something is replaced

- A new shape has one reader of the old one: the conversion at the start. The engine does not read both.
- `replaces` in the head of a screen names the screens it took over: the start retires them, nothing is deleted.
- `enabledFrom` of a module names the old feature switch it replaces, so an installation keeps its choice.
- Approvals that run go on: `legacy` of the flow ([workflows](flows.md), section 10).
- Rows in the old tables stay where they are; the ledger of the start says what was moved and what was not.

## 6. Before you say it is done

- The start on a converted database finds the rows, the statuses and the running approvals, not only on an empty one.
- A second start changes nothing.
- What to run and when: [chapter 05, "Tests"](../guidelines/05-environment-and-commands.md).
