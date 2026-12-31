# Files, exports and imports

Inputs: `python tools/definitions/inputs.py import.profile`, `action:record.import`, `action:file.upload`, `action:file.export`, `source:workbook`, `source:pdf`, `source:file-analysis`.

## 1. Files

- A file of a record is a field of the type file with an upload `profile`. The profile says which kinds are taken; the file is checked by its content. No file input of your own.
- Many files at one record: `storage.attachments` of the model.
- `file.upload` as a step returns `storageKey`, `fileName`, `extension` and `hash`; the next step writes them into the record.
- `file.download` opens a stored file under the rights of its record. A file never has a public address.
- A model with a file field has the action `m.x.file` by itself: `/a/m.x.file?id={id}` opens the file for who reads the record. A detail page that names the
  field shows the link; in a list write the button `{ "key": "file", "url": "/a/m.x.file?id={id}", "showWhen": "!isEmpty(row.evidence)" }`.
- `record.create` and `record.update` store the file of a file field themselves: name the field in `map`, with no `file.upload` before it.
- `image.save` is for the user's own photo or drawn signature.

## 2. Out: exports, workbooks, PDF

| You need | Use |
|---|---|
| The rows of a list as csv or xlsx | `file.export` over the source of the list |
| Several sheets, or a shipped form with cells filled in | source `workbook` |
| A document to print or sign | source `pdf`, layouts in `pdf` of the model |

- An export writes every row the reader may see, page by page. A `pdf` takes at most 5,000 rows, a dataset of a workbook 50,000; more is refused.
- What the reader may not read is empty in the file too.
- A Persian PDF needs no font setting: a page from right to left is drawn with the font that ships with the program.

## 3. In: which import

| The file | Use |
|---|---|
| A short reference list; one row is one record; nobody has to look at it first | `record.import` |
| Everything else | the section `import` of the model: read, reviewed, then committed |

### 3.1 `record.import`

The columns stand in the order of the sheet, `-` is a column that is not read, `key` finds the row. `existing`: `update`, `fill` (only empty fields) or `keep`. `lookups` find a row by its code, name or other names; exactly one must fit. Nothing is ever deleted. Name a `gate`: the import asks no right beyond the create right of the model.

### 3.2 The import with a review

Three steps: **stage** reads the file into lines and says of each line what will happen, the **review** page lets a person include, leave out or replace, **commit** writes. Nothing reaches the model before the commit.

1. **The sheet:** `sheets` (which), `header` (where the head row is, merged heads), `columns` (head to field), `skipRowWhen`.
2. **The values:** `normalizers` clean a text, `values` map the words of the file to choices, `derive` works a field out, `defaults` and `onCreate` fill what the file leaves empty, `transient` keeps a text only for the rules.
3. **Rows it points to:** `lookups` by code, name, aliases, inside a `scope`. `missing` says what happens when there is none: an error, `create`, `ignore`, or `file` (another line of the same file). Two rows that fit are an error in the review, never a guess. `find` looks for a row by several cells in a source.
4. **Which record is it:** `identityKey`. `existing`: `skip`, `update`, `fill-blanks`, `confirm` (a person decides), `use` (the record stays as it is and the line only posts). `inFileDuplicate`: the same key twice in the file.
5. **Child rows:** `groups` for blocks of columns that repeat or for a child in the line's own cells, `split` for a cell with several values. With `unique.field` a record that is imported again keeps its child rows: the one with the same key is updated by the filled cells, a new key makes a new row, none is removed.
6. **What refuses:** `refuse` over the line, `rules` (a rule set of the model), `check` (what a source says of the line). The review already shows what the commit would refuse.
7. **The commit:** `mode` is `rows`, `group` or `all-or-nothing`. `action` posts each line to an action of the module: a file that does what a page does shares the action of the page, with its rights and history. `post` changes balances for each line. `fill` takes values from the rows the record points to.
8. **The template to download:** `template`, with `references` for sheets that list the allowed values.

- `profile` is the name stored with every batch: it never changes.
- `permissions` names the right for each step. A model that is open to everyone must name roles or permissions here.
- A line that is wrong in one field can still be saved when the field is `lenient`: it becomes a warning and the field stays empty.
- A refused line is undone alone and keeps its reason; the others go on (`all-or-nothing`: none does).

## 4. What a file says: `file-analysis`

A source that reads a stored file and gives its content as rows: `ask` (the AI reads it) or `table` (a table of a PDF, without AI).

- `answer` names the fields once; the question and the columns are made from it.
- `part` says which part of the answer the source gives: the `head`, the `warnings` or a list. `setup` takes everything else from another such source, so the file is described once.
- Who may read the result is the right of the source that names the file.
- What was read is a proposal: a person checks it in a form before a record is written.
- A long reading runs in the background: `action.queue` with `tries` and `failed`.
