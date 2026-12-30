# The import center

`/p/import-center` lists every data import. It only leads to the page or form of an import; the file format, the checks and the review stay with the import.

- **The list** is the source `import-center-grid` in the screen `core.import-center` (`PEMS.Persistence/Definitions/System/module/core/core.json`), a fixed list of the provider `figures`. To add an import, add a row: its texts in both languages, its address and its `when` (the roles, and `hasPermission('Module.View')` when the import has a module permission).
- **The menu entry** is shown to `MenuAccess.ImportStart`: every role that sees at least one row. Change both together; `ImportCenterShippedTests` compares them.
- **An import with a review** is the section `import` of its model (staged import). **An import in one step** is an action with the handler `record.import` (employees, instruments, departments, reference lists).
- **The rights** are checked again where the import runs: the permissions of the staged import, or the gate `import` of the model for `record.import`. The list never stands in for that check.
- An attachment on a record is not an import and has no row here.
