# Module guard (SCRUM-998, SCRUM-1099, SCRUM-1250)

Checks of every pull request, run by `.github/workflows/module-guard.yml`. Standard library Python, no build.

| Script | Job | What it checks |
|---|---|---|
| `module_code.py --base origin/main` | `module-code-lock` | the module code lock (guideline 10 section 4a): no new C# name or call target, product code outside the engines only goes down |
| `guard.py --base origin/main` | `module-guard` | no new module-code file, engine changes declared, every definition valid and bilingual (guideline 10 section 6) |
| `g3_literals.py` | `module-guard` | no new Persian-only string literal in C# (`g3-baseline.json` only goes down) |

Each has `--self-test`.

## The module code lock

- **Own job, first, no code of the pull request.** The job checks out with no stored token, sets `GIT_NO_REPLACE_OBJECTS=1`, and runs the **base commit's** copy of `module_code.py` with `/usr/bin/python3 -I`. Both trees are read from git objects (`--head` is the checked-out commit, never the working tree). guard.py and g3 run on another runner, so code they import from the pull request cannot reach the lock.
- **Base**: the first parent of the checked-out merge commit (the base branch as it is now, so changes merged meanwhile are not counted as the pull request's), the merge queue's base, or the commit before a push. There is no baseline file and no `--write`.
- **Bootstrap**: only while the base commit holds the first version of the script (blob `997bf831...`) the head copy runs, once, with `--bootstrap`. After that pull request is merged, this path can never be taken again.
- **Names** (a new one is refused, a removed one is fine): `[PemsOperation]` pairs (aliases, named and const arguments resolved) and where they are declared; the Name or Key of each class of `NAMED` (named functions, queries, import steps, row grant sources, action handlers, grid and data source providers, definition kinds, open gates), those classes and a `new` of them; aliases of those types; every C# target a definition names (`KEYS`, model/action pairs, handler and provider values, the envelope kind) in the shipped definitions, in product JSON and in JSON written inside C#; Functions files; project-file items; `\u` escapes in code.
- **Size**: every product code place outside `ENGINES` (the Definitions folders, `PEMS.UI`, the shared platform pieces) in code tokens and code lines; a string literal is one token, comments are not code; views, styles and html are counted raw. In the engines, string literals that name a module, a model, a flow or a screen only go down.
- **The lock itself**: a change to `tools/module-guard/`, `.github/workflows/` or `.github/CODEOWNERS` needs a lock-exception approval.
- **Exceptions**: only an approving review on the last commit by a repository admin (or, when `OWNERS` in the script is filled, by one of those logins), with `lock-exception: SCRUM-n` or `bug-fix: SCRUM-n` (50 code lines and 600 tokens more in total, never a new name) in the review text. The pull request text is ignored. Submitting the review runs the check again; the approval also reaches guard.py (an owner exception there is the same review).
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
3. **OWNERS** in `module_code.py`: put your login(s) there (in a pull request you approve with `lock-exception`), so another admin's approval no longer counts.
4. Keep the default workflow token read-only (Settings > Actions > General > Workflow permissions: Read repository contents).
