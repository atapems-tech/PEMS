# Module guard (SCRUM-998, SCRUM-1099, SCRUM-1250)

Checks of every pull request, run by `.github/workflows/module-guard.yml`. Standard library Python, no build.

| Script | What it checks |
|---|---|
| `guard.py --base origin/main` | no new module-code file, engine changes declared, every definition valid and bilingual (guideline 10 section 6) |
| `g3_literals.py` | no new Persian-only string literal in C# (`g3-baseline.json` only goes down) |
| `module_code.py --base origin/main` | the module code lock (guideline 10 section 4a): no new C# name or call target, module code only goes down |

Each has `--self-test`.

## The module code lock

- It compares the pull request with its **base commit**. In CI the base commit's copy of the script runs, so a pull request cannot change the rules it is checked by. There is no baseline file and no `--write`.
- Names: `[PemsOperation]` pairs, named functions, queries and import steps (and their classes), and every C# target in the shipped definitions (`KEYS` in the script). A new one is refused; a removed one is fine.
- Size: code characters and code lines (no whitespace, no comments) of each module code place. Engines (`PEMS.Web/Definitions`, `PEMS.Application/Definitions`) are not capped.
- Exceptions: only an approving review by a repository admin on the last commit, with `lock-exception: SCRUM-n` or `bug-fix: SCRUM-n` (50 code lines more in total, never a new name) in the review text. The pull request text is ignored. Submitting the review runs the check again.
- A push to main is reported in the log, never refused.

## Owner settings (GitHub, owner only)

Without these, a red check does not block a merge and anyone with write access can push to main.

1. **Ruleset on `main`** (Settings > Rules > Rulesets > New branch ruleset, target `main`, enforcement Active):
   - Restrict deletions; block force pushes.
   - Require a pull request before merging, with **Require review from Code Owners**.
   - **Require status checks to pass**: `module-guard` and `jira-key`; tick **Require branches to be up to date before merging**.
   - Bypass list: empty (or the owner only, for emergencies).
2. **CODEOWNERS**: in `.github/CODEOWNERS`, put your GitHub login or team in place of the placeholder and remove the `#` of the rules, so changes to `tools/module-guard/`, `.github/workflows/` and `CODEOWNERS` itself need your review.
3. Keep the default workflow token read-only (Settings > Actions > General > Workflow permissions: Read repository contents).
