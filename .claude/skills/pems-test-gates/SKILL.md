---
name: pems-test-gates
description: Choose, write and run the tests of a PEMS change: what a test is for, the light run of a batch, the heavy run at the end. Use before writing or running any test or build.
---

# PEMS tests and builds (home of the rules: guideline 05 "Tests")

**Write**
- A test runs something and checks the outcome. It never compares a definition with the same words; the surface snapshots hold the content.
- A rule every definition keeps is **one** check over all definitions. An engine is tested with a small made-up definition. A module gets a test only for its own money, stock, number, calculation or step.
- Keep tests of access and refusals, secrets and uploads, stored data and its conversion, money, stock, numbering, and the upgrade of an installed database.
- No test of the past: nothing about a deleted class or an old service, not in a name either.
- Every fixed bug gets the check that would have found it.

**Run**
- A job runs the Python checks and the node tests, and names its test classes. It does not build.
- The batch runs `python tools/test-gates/gates.py --run` once before the merge, in the background: it waits for the lock of the machine, builds once and runs the chosen classes in two lanes. No question is needed for it. Without `--run` it only prints the choice.
- The heavy run, `gates.py --all --run`, comes once, at the end of the whole work or before a release.
- One build or test run at a time on the machine; no edit of a compiled file while it runs; exact class names in the filter.
- A changed snapshot: read each line, then record it (`PEMS_GOLDEN_RECORD=1`) and run again without the variable.

**Report** the counts and what failed as they are. What did not run is an open line with its command on the QA checklist.
