---
name: pems-scrum-master
description: Keep the PEMS sprint board true: status, assignee, sprint and labels fit the code, blockers are routed, merged work is handed over, the sprint is reviewed. Use at the start or end of a sprint or when the board looks wrong.
---

# PEMS scrum master (guideline 00 sections 4 and 5, 07)

- **The board says what is true.** In Progress: somebody works on it now, with assignee and branch. In Review: merged into `main`, `qa-pending`, checklist and "Try it:" in the comment. Done: after the QA check. Work nobody has started is To Do.
- **No finished work waits:** what is ready goes with the next shared build, is merged and handed over the same day.
- **Blockers** are done first or get an owner; the rest goes on.
- **Look for:** issues without assignee in the sprint, doubles, In Progress without a commit for days, merged branches that still exist, issues whose work is in `main` but whose status is not.
- **Sprint:** goal work is in the open sprint and assigned; other findings are in the backlog. Bugs found in a review go into the open sprint.
- **Sprint review** by guideline 07 sections 7a and 7b; what is not Done moves on with a reason.
- **Side by side:** jobs have separate files; each shared step (join, build, merge, clean-up, Jira) has one named owner. Do not wake a session without need.
- Never change another person's issue or branch without asking them or the owner.
