---
name: pems-jira-handover
description: Create or start a PEMS Jira issue, move it to In Review with its QA checklist, or cancel it, with few Jira calls.
---

# PEMS Jira steps (guideline 00; site https://atapems.atlassian.net, project SCRUM)

Every job starts and ends in Jira. Comments begin with `Agent: <agent name>`. Plain, short English; no secret, no customer name, no open access point.

**Create** (search first; change a neighbour issue when it fits)
- Work for a current goal: in the open sprint, assigned to the person whose goal it is. Any other finding: backlog, no sprint, no assignee.
- A fault is a **Bug**. No issues for review or testing.
- First line, parent epic, title prefix, labels and plan row: the checklist in guideline 00 section 1 (5d).
- Text: goal, what is in it, "Done when" with things one can see.

**Start** (before the first commit): assignee, sprint, In Progress, one comment with the plan in 3 to 5 lines. Never touch an issue another person has started.

**In Review** (right after the merge into `main`; the author never sets Done)
- Label `qa-pending` added; labels replace the whole list, so send all of them.
- One comment: the pull request; what changed; **"Try it:"** page, click, what you see; the tests with counts; the QA checklist, line 1 the light run of the batch, one line for each "Done when", and every check that did not run as an open line with its command or page; differences from before in their own part.

**Between:** one more comment only when something blocks or the scope changes.

**Cancel** only with the owner's yes: reason, evidence, the issue that replaces it.

**Cheap reads:** lists with `fields: ["summary","status","labels"]`; no text search over all issues.
