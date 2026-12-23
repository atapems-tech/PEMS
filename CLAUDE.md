# Read first (mandatory for every task)

Read [AGENTS.md](AGENTS.md) and [docs/guidelines/README.md](docs/guidelines/README.md) before doing any task, then the Jira issue and
related issues. Follow the guideline while working; update it at the end if you learned something durable. Say in your first message that you did.

@AGENTS.md

## graphify

For orientation questions only (where does X live, how do A and B relate) and if `graphify-out/graph.json` exists: `graphify query "<question>"`, `graphify path "<A>" "<B>"`, `graphify explain "<X>"`. For a known file or symbol, search and read the lines you need. `GRAPH_REPORT.md` only for broad architecture review. graphify is optional (guideline 09).

## Zaemit Visual Editor

For editing, viewing or selecting HTML elements, styles or the visual editor, use the `zaemit_*` tools first; Pencil tools only for `.pen` files.

## Module tasks: plan check first (SCRUM-1250)

AGENTS.md (included above) says what you never create and what you do instead: read that table and run `python tools/module-guard/plan_check.py <plan or module key>` before the first edit, and `python tools/module-guard/module_code.py --explain` before pushing. A red `module-code-lock` is handled as AGENTS.md says.
