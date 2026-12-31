# Reading rows: lists, choices, totals

For who writes a source of a model, a module or a page. Every input with its type and limits: `python tools/definitions/inputs.py source:record` (or any other key below). This page says which part to choose and what goes wrong.

## 1. Choose the source

| You need | Use |
|---|---|
| The rows of one model, as a list a user pages through | `record` |
| The choices of a field | nothing: a lookup and a choice field have theirs; `record-options` for a narrower list, `rows-options` when the choices are rows of another source |
| Totals, groups, a chart | `record-aggregate`; it groups in the database |
| A few figures of several lists side by side | `figures` |
| Two or more lists shown as one | `rows-union` |
| A tree as a list | `tree` of `record`; `rows-tree` over another source |
| What one query cannot say: running shares, joins of sources, several steps | `rows-pipeline` |
| One record as an object for a page or a print | `record-object` |
| The history of a record | `record-audit`; the running approval: `workflow-rows` |
| One record judged by a list of checks | `record-checks`; the page and the refusal of the action read the same list |
| An Excel file of several sheets, a PDF | `workbook`, `pdf` ([files and import](files-and-import.md)) |

Take the first line that fits. A source several pages use stands in `sources` of its model, a source of one page in the page.

## 2. Which rows: the words of `where`

One grammar for lists, choices, totals, gates, row access, steps and effects. All entries must hold.

- A value (`"status": "open"`), a list (`"status": ["open", "late"]`), or an operator: `eq ne gt gte lt lte in notIn null`. `{ "null": false }` keeps the rows with a value.
- A field of the row a lookup points to: `"crew.is-active": true`.
- The signed-in user: `$user` in a person field, `$userId`, `$userEmployee`, `$userDepartment`, `$userDisciplines`. The server fills them; nothing of the address can change them.
- Time: `$today`, `$now`, `$today-90d`. For a date and time use `afterDayStart` and `beforeDayEnd`, so that the last day counts whole; for a report `range` (from, to, days, max).
- A value of the request: `param:name`. Missing, it reads **no** row. `param:name?` is optional: missing, only its own condition goes.
- `"in": "param:ids"` takes a list of any length.
- Either, or: `"$or": [ { ... }, { ... } ]`, 2 to 10 branches.
- A condition only while the request asks for it: `$when` (`param` with `equals`, `without`, `with` or `given`). One field with another condition per value: `byParam`.
- Rows of another model: `exists` and `notExists` with `match` (their field: our field) and `where`. Without `match` it asks whether such a row exists at all. For a row a lookup of ours points to: `"<lookup>.exists"`. Their `where` takes plain values; a condition with a formula (`today()`, two fields) stands beside it in `expr`.
- The rows of another source: `inRows`.
- Two fields of one row: `"$expr": "row['on-hand'] <= row['reorder-point']"`. The database runs it, so only the functions it knows are taken; another one is refused at the check.
- A tree: `"unit": { "tree": { "of": "param:unit", "side": "down" } }`. A conversation of letters: `thread`.
- What waits for me: `"candidate": true`, the records whose open step the reader may take.

`$when`, `byParam` and `tree` stand at the top level only.

## 3. Columns

- **From a lookup:** the label comes by itself. `lookups` gives more fields of that row, `via` a row two steps away, `path` the place in a tree. The right to read the other row counts: without it the cell is empty.
- **From child rows:** `counts` with `parent` (the lookup to this row) and `measure`: `count`, `sum`, `min`, `max`, `list` (texts of the rows in one cell) or `running` (what the rows before it used). `everyRow` counts also what the reader may not open; say it only for a number that must be right for all.
- **From another source:** `sourceCounts`.
- **Worked out:** `computed`, an expression over `row` and `user`, with `texts` for the shown words. `{ "name": "canRemove", "gate": "lines" }` tells whether the reader passes a gate for that row.
- **Words, not codes:** `"texts": "shop.order.status"` takes the titles of the choices or statuses from the model. Never write that list again.
- **Colour of a badge:** `tones` of the column; `toneField` names the raw column when the shown one is a text.
- Every column can be sorted and filtered by its name. One the database cannot work out (a gate, `matches`, `replace`, `localTime`, a count of another source, a source with `limit`) only while the list has at most 5,000 rows: do not give such a column to users who sort a large list.
- A column renamed by `as` must be one of `fields`.

## 4. Totals

- `record-aggregate` with `groupBy` and `measures`: `count`, `sum`, `avg`, `min`, `max`, `share`, `ratio`, `expr` over the measures before it, `days` between two dates. Without `groupBy` one row of totals, or with `measureRows` one row per measure.
- `bucket: "month"` with `months: 12` gives the empty months too.
- A page may filter only by the fields in `filterable`. Any other filter is refused.
- `maxRows` is the most groups. More are refused, not cut: group by something coarser, do not raise the number for a table that grows.
- `openCounts` gives numbers for the tiles of a start page to people without the read right. Only counts, never a list.
- A total that every list, rule and export needs is a field of the parent with `rollup`, not a source ([writing](write-records.md)).

## 5. `rows-pipeline`

Stages run in their order: `where`, `compute`, `select`, `texts`, `join`, `union`, `group`, `split`, `unpivot`, `window`, `ancestors`, `simulate`, `limit`, and `stages` (the stages of another source, for an ending many lists share).

- Put `where` first and do not sort what the source sorts already: the first stages run page by page and only what they leave is held.
- `maxRows` counts the rows held (5,000 when left out). More is refused.
- A `join` with a large source asks only for what it needs: `"args": { "itemId": "rows:itemId" }`. `many` gives a row for each match and drops the rows without one.
- `needs` names the parameters without which nothing is read: for a search over a large table.
- The pipeline hands its `permission` to the sources it reads, unless a source names its own.

## 6. Who may read

- Every source asks the read right of the model, its `rowAccess`, the roles of a field, and its own `permission`.
- **The rows of another module:** name the permission on the part that reads (`permission` of the source, the lookup, the count or the step). Never add it to `rowAccess` of the model: that opens its lists, its search and every lookup to it as well.
- **A few fields for people without the read right:** `access.grants` of the model, and `byGrant` on the source.
- `allRows` needs a permission and a required `param:name` or a `$user` value.
- A role that sees only its own records and has to approve others: `"$or": [ { "requester": "$user" }, { "candidate": true } ]` in its rule.
- What the reader may not read is empty in texts, labels, lists and exports. Write a text so that it also reads well with an empty value.

## 7. Large tables

- No `limit` on a source a list shows: it is taken before the reader's own filters, so the rows beyond it can never be found. It is only for "the latest five".
- A choice out of a table that grows says `"searched": true`, on a form field and on a page filter: the choices come 20 at a time while the user types. A field that also says `dependsOn` and `dependsArg` gives its source the value of the other field.
- A list in a dialog or a card needs the filter that makes it small (`param:id`), not a limit.
- More rows than a part takes is a refusal with a text, never a cut list.
