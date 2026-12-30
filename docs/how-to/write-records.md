# Writing records: saves, rules, steps

For who writes the save of a form or a button. Every input: `python tools/definitions/inputs.py action:record.save` (or another key).

## 1. Choose the action

| You need | Use |
|---|---|
| A form that makes or changes a record | nothing: the form of a model saves by itself; `save` says only what differs |
| Make, change, delete, switch active | `record.create`, `record.update`, `record.delete`, `record.toggle` |
| Make it, or change the one with the same key | `record.save` with `key` (`keyWhere` narrows where it looks) |
| One value in many rows | `record.update-where` |
| The lines of a form | `record.create-rows`, or `lines` of the save |
| Child rows from a template or a register | `record.createFrom` |
| The open rows of several tables as children of one record | `record.createMany` |
| The same action for the selected rows, or for every row of a source | `record.bulk` |
| A quantity in and out of a balance | `record.post` |
| Several of these together | `action.steps` |
| A long piece of work after the save | `action.queue` |

## 2. What the model says once

What holds for the record stands in the model, not in each save.

- **Choices** of a field: `choices`, each with a title. A form, a filter and a total take them from there. `value` is the word an old table keeps; it never changes once rows hold it. A choice no longer offered is retired, not removed. On a text field `choices` are offered and not enforced.
- **Worked out from the record:** `compute`. **From its child rows:** `rollup` (`sum`, `count`, `min`, `max`, `avg`, `latest`). Only the engine writes them.
- **A limit an administrator may change** is a field of a settings model (a `singleton` with a `default` on every field), read as `settings['field']` in a rule or a computed field that names the model in `settings`, and as `settings['m.x']['field']` in a source or an action. Never a number in an expression.
- **Refusals:** `rules` with `when` and `message`. `when` true refuses. They read `values` (what is saved), `row` (what is stored), `lookups`, `counts` and `settings`. A rule in a `set` is asked only by a write that names the set.
- **No two alike:** `unique` on the field, or a `unique` rule over several fields. When one of the fields holds a list in one text (`"normalize": [{ "list": "," }]`), a rule on one field with `separator` and `against` compares its entries, either way round: the list with the codes, or a code with the lists.
- **Is the value one of the choices:** `values.kind in choices['shop.order.kind']`, never a list of your own.

## 3. The number of a record

- `"numbering": "TL-{jyyyy}-{seq:4}"` on a text field: the next number of that prefix when the form leaves it empty. `numberingScope` counts for each parent, `numberingWhen` gives another pattern by case.
- Other parts: `{yyyy} {mm} {jyyyy} {jmm}`, `{field:path}`, `{user:department.Code}`, `{counter:Type:scope}`, `{code:matcher}`, `{random:16}` (not to be guessed). A pattern with `{counter:...}` has no `{seq:...}`.
- The number and the row are one transaction: a refused save uses no number, two saves never get the same one.
- An active numbering scheme of an administrator goes first (`numberingScheme`).
- A number given later by a button: `record.number`; `require` names what must be filled first.

## 4. `action.steps`

All steps are one transaction: a refusal undoes everything.

```json
{ "handler": "action.steps", "steps": [
  { "as": "order", "handler": "record.read", "gate": "lines", "missing": { "fa": "...", "en": "..." } },
  { "as": "v", "handler": "values.compute", "values": { "left": "step:order.left" },
    "refuse": [ { "when": "number(values.left) <= 0", "message": { "fa": "...", "en": "..." } } ] },
  { "handler": "record.create", "model": "shop.delivery", "map": ["quantity"], "values": { "order": "field:id", "quantity": "field:quantity" } }
] }
```

- **Order:** the right, then reading with the gate, then refusals, then writes, then notices.
- **Values of a step:** `field:name` (posted), `step:name.value`, `param:name`, `literal:text`, `text:` with `{name}` slots, `context:employeeId`, `userId`, `userName`, `ip`.
- **`when`** passes a step over. A condition that cannot be worked out refuses the action; it never counts as "no".
- **`record.read`** finds one row by `id` or `match`: `optional` goes on without it (`found` is false), `missing` refuses, `agree` wants one value in all matched rows, `flowStep` also gives the open step.
- **`rows.read`** reads a source: `first`, `count`, `counts`, `texts`. `optional` lets a source the user may not read give no rows.
- **`values.compute`** works out values, `texts` in the language of the user, `refuse` and the final `message`. The values of one step cannot read each other: use two steps.
- **`changes`** on a create or an update gives the lines "label: old -> new" for a log row.
- **`afterRefusal`** marks the step that writes the log row of a refusal after everything was undone.
- **`failure`** is the text when the database itself could not save.
- **Values the user may not post** are not asked in the form; `takes` drops a posted value unless a right or a condition holds.
- A typed text that names a row: `resolve`; with `create` the row is made when it is missing.
- **Every row, however many:** `"all": true` on a narrow condition. Otherwise a step refuses more than its number, which stops a condition that is too wide.

## 5. Texts of a refusal

- `{name}` is a field of the record, `{root.name}` a value the condition reads, `{= expression}` is worked out. Statuses and choices show their title.
- Say what is wrong with the values: "Order {number} is {status}: {counts.open} open lines".
- Every broken rule of the model is told, each at its field. In `deny` and `refuse` the first that holds stops: put the one that explains the others first.
- When a later refusal would tell more than the user should know, ask the right first: `not hasPermission('Module.Action')`.

## 6. Quantities

- **`record.post`** (or the effect `post` of a flow): each of its `legs` finds one balance row by `key` and changes it (`add`, `set`), may refuse on `after`, and writes a `ledger` row. The balance is read under a lock. Several rows for one key are refused, never added up.
- **Held for a request:** the effects `allocate`, `consume`, `release`; `settle` lands the record in the status its lines say.
- One model writes a balance. No other step changes it.

## 7. Mail, notices and work after the save

- Notices to people are effects of a flow or `notify` of the action; a link opens the record.
- Mail with a state per message: a model holds one row per message. `mail.check` first, then the rows, then `record.mail` with the narrow `where` of these rows, then `record.note` for the audit line.
- `action.queue` runs another action after the commit as the same user; `failed` names the action that runs when it breaks, `tries` how often it is started. Set the state in the action that queues, check it in the action that runs.
- An index or a mail that fails never refuses the save.

## 8. Expressions

- One language for conditions, computed values and texts, with the same result on server and browser. The functions stand in `PEMS.Application/Expressions/ExpressionFunctions.cs`, those the database can run (`$expr`, a column a user sorts by) in `ExpressionSql.cs`.
- Ask for a missing value before you count with it: `coalesce(number(posted.quantity), 0)`.
- The words of a list are never repeated in an expression: `choices['shop.order.kind']`, `"texts": "shop.order.status"`.

## 9. Traps

- An object whose keys all have two or three letters and hold texts is read as a text in several languages. Name one key longer.
- An expression nests at most 32 levels: write a long chain of cases without brackets.
- `diffDays(a, b)` is a minus b.
- `text()` of a list fails: join it first.
