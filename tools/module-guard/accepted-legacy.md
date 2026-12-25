# Accepted old code (main 42c6997c, 2026-12-25, SCRUM-766)

No hard-coded module code is left: `module_code.py --places` counts 0 lines. Before the lock it was 52,767 lines (2026-12-22); the lists of that time stand in the history of this file.

What the lock still counts, and may only shrink:

| What | Lines | Why it stays |
|---|---|---|
| Accepted pages (sign-in, recovery, error, shell) | 695 | they must work before a definition can be read; `docs/design/ACCEPTED_HAND_WRITTEN_VIEWS.md` |

Two old engines are no module code, so the lock does not see them, but definitions must not use them for anything new: the entity engine (SCRUM-1398) and the old workflow runtime (SCRUM-1399).

Regenerate the number with `python tools/module-guard/module_code.py --places`. This page is a record, not an input of the lock.
