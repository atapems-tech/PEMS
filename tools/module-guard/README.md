# Module guard (SCRUM-998, SCRUM-1099, SCRUM-1250)

Checks of every pull request, run by `.github/workflows/module-guard.yml`. Standard library Python, no build.

| Script | Job | What it checks |
|---|---|---|
| `plan_check.py <plan or module key>` | `module-guard` (self-test) | before coding: the pattern for each need of a task, or for each C# operation of a module; never "write module C#" |
| `module_code.py --base origin/main` | `module-code-lock` | the module code lock (guideline 10 section 4a): engines grow freely; no new module C# name or call target, module places only shrink; every refusal teaches the pattern |
| `guard.py --base origin/main` | `module-guard` | no new module-code file (MODULE_PLACES), a note for an undeclared engine change, every definition valid and bilingual (guideline 10 section 6) |
| `g3_literals.py` | `module-guard` | no new Persian-only string literal in C# (`g3-baseline.json` only goes down) |

Each has `--self-test`. `patterns.json` is the one table of needs and patterns that the plan check answers from and the lock teaches from.

## Start of a module task (owner 2026-12-17)

Before coding a module task, run `python tools/module-guard/plan_check.py <plan>`: a markdown, text or JSON plan listing the pages, forms, lists, actions, rules, calcs, files, imports and notifications the task needs (`-` reads stdin, `--need "..."` for one), or a module key (`plan_check.py moc`: whether the module has a model definition yet, which is the first step; every C# operation and named function of the module, who calls it, and the pattern that replaces it; the module's code outside the home). Follow its pattern. If it says "needs engine extension", extend that engine with a generic, optional input: allowed, no approval. Never add module C#. Before pushing, `python tools/module-guard/module_code.py --explain` prints the lock's teaching messages for the working tree against `origin/main` and never fails.

## The module code lock

- **Own job, first, no code of the pull request.** The job checks out with no stored token, sets `GIT_NO_REPLACE_OBJECTS=1`, and runs the **base commit's** copy of `module_code.py` with `/usr/bin/python3 -I`. Both trees are read from git objects (`--head` is the checked-out commit, never the working tree). guard.py and g3 run on another runner, so code they import from the pull request cannot reach the lock.
- **Base**: the first parent of the checked-out merge commit (the base branch as it is now, so changes merged meanwhile are not counted as the pull request's), the merge queue's base, or the commit before a push. There is no baseline file and no `--write`.
- **Bootstrap**: only while the base commit holds the first version of the script (blob `997bf831...`) the head copy runs, once, with `--bootstrap`. After that pull request is merged, this path can never be taken again.
- **Places**: `MODULE_PLACES` and `OPEN_PLACES` in the script decide every file (`--places` prints both, the module places and the files no row decides). Open: engines and components (the Definitions folders, `PEMS.UI*`), the platform folders, vendor libraries and bundles, tests, docs, tools; a file no row decides is open too. Module: the home `PEMS.Web/Functions` (by namespace as well), the services and contracts of each `[PemsOperation]` model (one place per model, so code cannot move from one module to another; the platform's own admin models in `PLATFORM_OPERATIONS` are open), and controllers, views, scripts, seeders, services, helpers and DTOs named for a module key or one of its `MODULE_WORDS`. A module key that is an ordinary word (`WORD_KEYS`: work, help, ai, survey, documents...) names a new file only as a whole folder name or with only kind words after it (WarehouseController, QualitySeeder), so WorkCalendarService or AiProviderSettings stay open; existing files keep their place.
- **Growth is added code only** (v5, SCRUM-1344): each file is compared with its own content at the base. A file that is counted under another place now (an interface that lost its last `[PemsOperation]`, or the operations of one of its models, and the service that implements it), or that was renamed or moved with the same code (namespace and using lines apart), brings its base size with it (never more than its size now, so a moved file that shrinks leaves no room for other code); the run prints a note `moved, not grown` that names the file and where it was counted. Only module code moves: an engine or other open file that the pull request renames, or edits, into a module place is new module code. A place is red only when the pull request adds code lines or tokens to it.
- **Moved inside, not new** (v6, SCRUM-1344): code lines with an old module name that move as they are from one engine file to another (a split or a tidy-up), and a named class that moves with its declaration to another module file. A changed line, one more use or one more class is refused.
- **Good, never refused**: any growth of the open places (new inputs, handlers, providers, kinds, gates, registrations), new definitions over the engines, project references and packages, test-only operations, a rename of module code, deleting module code.
- **Engines name no module** (`engine-names`, owner 2026-12-20): a module slug, a module table name or a module entity type in a string or identifier of an engine or component C# file (an OPEN row 'engines...' or 'components', outside the tests) is refused when new; each occurrence is numbered (`file :: kind token #n`), so the count of a file only goes down. Take the name as an input of the definition; for a table a model uses, `storage.adopt.table` (guideline 14 section 11), never an EntityCatalog row.
- **Refused, with a teaching message** (what was found, why it is bad manners, the pattern instead, from `patterns.json`): a new `[PemsOperation]` pair outside the tests; a module-named function, query, import step, row grant, handler, provider, kind or gate (`<module>.x`, a part that starts with a module key or module word such as `moc-raise` or `core.moc-risk`, or its class in a module place or in a file named for a module); a new named class outside the engine folders (the message: move it into an engine folder, allowed); a definition that calls new module C# (model/action pairs, or a module-named `function`, `check`, `query`, import hook, row grant, `handler`, `provider`, `kind`), also in product JSON and in JSON written inside C#, and more calls of one model's or module's C#; a new file in the home that grows it (a rename passes) or a Functions namespace outside it; more code tokens or lines in a module place (the message names the `bug-fix` approval path and `plan_check.py <module>`); a new `Compile` item or default-item switch; a `\u` escape in code. One finding gets one teaching block: the growth of a file already refused points to that refusal.
- **The lock itself**: a change to `tools/module-guard/`, `.github/workflows/` or `.github/CODEOWNERS` needs a lock-exception approval.
- **Exceptions**: only an approving review on the last commit by a repository admin or by a login in `OWNERS` in the script (today: `hamidm313`, added on the owner's word of 2026-12-23; logins are compared without case), with `lock-exception: SCRUM-n` or `bug-fix: SCRUM-n` (50 code lines and 600 tokens more in total, never a new name) in the review text. Simpler: a comment from that admin or owner account on the pull request, `lock-exception: SCRUM-n @<first 7 characters of the last commit>` (never edited; a later push needs a new comment), then re-run the `module-code-lock` job. The pull request text is ignored. Submitting the review runs the check again; the approval also reaches guard.py (an owner exception there is the same review).
- **Merge queue and main**: the lock runs on `merge_group` and on every push to main. On main it fails (red) when a commit breaks the lock without an approval of the merged pull request.

## Owner settings (GitHub, owner only)

The workflow file comes from the pull request itself, so a pull request can change or drop the lock job. Only these settings stop that; without them, a red check does not block a merge and anyone with write access can push to main.

1. **Ruleset on `main`** (Settings > Rules > Rulesets > New branch ruleset, target `main`, enforcement Active):
   - Restrict deletions; block force pushes.
   - Require a pull request before merging, with **Require review from Code Owners**.
   - **Require status checks to pass**: `module-code-lock`, `module-guard` and `jira-key`, source GitHub Actions; tick **Require branches to be up to date before merging**.
   - With a merge queue: turn it on in the same ruleset (the workflow already has the `merge_group` trigger).
   - Bypass list: empty (or the owner only, for emergencies).
2. **CODEOWNERS**: in `.github/CODEOWNERS`, put your GitHub login or team in place of the placeholder and remove the `#` of the rules, so changes to `tools/` and `.github/` need your review.
3. **OWNERS** in `module_code.py`: the logins whose approval or comment counts like a repository admin's, also without the admin role. Only the owner changes the list (a pull request he approves with `lock-exception`). A repository admin still counts.
4. Keep the default workflow token read-only (Settings > Actions > General > Workflow permissions: Read repository contents).

## Accepted old code

`accepted-legacy.md` records the old hard-coded module code that existed before the lock, per module, with the pattern that replaces each operation. It is accepted as it is and may only shrink; nothing new may be added. It is a readable record, not an input of the lock (the lock compares with the base commit). Regenerate it after a module is converted (last: 2026-12-23, SCRUM-1344):

    python tools/module-guard/module_code.py --places
    python tools/module-guard/plan_check.py --module <module>   (one section per PEMS.Web/Functions folder)
