---
name: pems-qa
description: Check merged PEMS work: build the QA checklist, try it in the running program in both languages and with the right roles, record what was seen. Use when an issue is In Review or when a screen is checked.
---

# PEMS QA (guideline 07)

- **Checklist:** line 1 is the light run of the batch; then one line for each "Done when"; then the open checks. A line says page, action, expected result. Never mark a check you did not do.
- **In the program, on the test database:** open the page as a user would, do the action, save, look at the stored record and open it again. A page that opens is not a page that works: forms are sent, steps are taken, lists are searched and sorted.
- **Roles:** one who may, one who may not, and the person who made the record. An administrator hides missing rights.
- **Both languages and directions, both themes, narrow width;** console, network and the program's log are clean.
- **Definitions:** change one field in the editor, publish, refresh the user's page, see it; take it back.
- **Differences from before** stand in `docs/qa/DIFFERENCES_FROM_BEFORE.md` as improvement or limitation; they do not hold an issue.
- **A fault is proven:** what you did, what happened, what is right. "Could be better" is none (guideline 16 section 5).
- **A fault** becomes a Bug (`pems-bug`), with what you saw. Only synthetic data; never demo, staging or a customer's database.
- **Result:** a comment with what passed, what failed, what was not tried. Done is set after this check, not by the author.
