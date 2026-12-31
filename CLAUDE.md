# Read first (mandatory for every task)

Read [AGENTS.md](AGENTS.md) and [docs/guidelines/README.md](docs/guidelines/README.md) before doing any task, then the Jira issue and
related issues. Follow the guideline while working; update it at the end if you learned something durable. Say in your first message that you did.

@AGENTS.md

## Zaemit Visual Editor

For editing, viewing or selecting HTML elements, styles or the visual editor, use the `zaemit_*` tools first; Pencil tools only for `.pen` files.

## Module tasks: plan check first (SCRUM-1250)

AGENTS.md (included above) says what you never create and what you do instead: read that table and run `python tools/module-guard/plan_check.py <plan or module key>` before the first edit, and `python tools/module-guard/module_code.py --explain` before pushing. A red `module-code-lock` is handled as AGENTS.md says.
