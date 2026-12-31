---
name: pems-bug
description: Handle a PEMS fault from report to merged fix: the Jira Bug, the real cause, the fix for every place it can occur, and the check that would have found it. Use for any error, wrong result or complaint about a screen.
---

# PEMS bug (guideline 00 section 3a)

1. **See it.** Reproduce it in the running program on the test database: page, role, language, steps, what you see, what is right. Read the log (`PEMS.Web/Logs`), not only the screen.
2. **Jira first:** search for the same fault, then an issue of type Bug in the open sprint, assigned: what happens, cause, solution. No secret and no open access point in the text.
3. **Find the cause, not the place.** The way of a request stands in `docs/how-to/find-your-way.md`; the file that runs an action: `python tools/definitions/where.py <key>`, its parts: `outline.py <class or definition>`. Ask which layer is wrong: definition, engine, component, stored data. A fault in one module is often a gap of the engine that others share: look for the same shape in all definitions.
4. **Fix it at the cause, once.** No special case, no name of a module in an engine, no patch beside the old way.
5. **Write the check that would have found it**, over all definitions when it can occur in each. An in-memory stand-in has no must-fill columns, no unique keys and no SQL errors: such a fault needs a test on SQL Server.
6. **Try it again** in the program, the neighbours too.
7. Merge with the batch; In Review with "Try it:". A lesson others need goes to guideline 13.

**Say what you did not try.** A red test is a fault until you know why; it is never loosened to become green.
