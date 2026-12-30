---
name: pems-rebaselining
description: Bring back what a large refactoring lost, by translating a declared older version into today's definitions and engines. Use only when an issue contains `## Rebaselining baseline` or the owner asks to rebaseline; not for features, QA or small regressions.
---

# PEMS rebaselining

**Goal:** every function and relation of the declared old version is there again, the look is close to it, and only improvements the owner approved stay different. The old code is never restored; it is translated ([guideline 10](../../../docs/guidelines/10-module-development-pattern.md) section 0: use, extend, create).

## Start

1. Read the section `## Rebaselining baseline` of the issue (reference commit, scope, environments, scenarios, allowed improvements), guideline 04 section 7, guideline 07 section 6a and the [translation map](references/translation-map.md): how each old construct is written today.
2. One issue at a time. Join `main` and look at the scope again; do not trust earlier findings, also not of repairs made before (2026-12-02).
3. Make the ledger of environments and the list of differences from [parity-manifest.md](references/parity-manifest.md). No credentials in them.
4. Compare components and engines as well as screens, for small and large changes.

## What needs the owner (2026-12-01)

**Parity is approved in advance:** bring back every capability, except where the product is better today. Go on without asking when a row restores behaviour, information or layout, or when its solution stands in the translation map or adds an optional input to the closest engine or component.

Only these wait for the owner:
- an improvement that changes behaviour or the order of information; giving up an old capability;
- a row without evidence (`Not comparable` until it is checked again); a baseline that is missing or contradicts itself;
- a new capability that changes the architecture, an external library that comes back, a change with a real side effect on others.

A new generic input or component that fits is told in the comment, not waited for.

## Work

1. **Every difference has a stable ID** with evidence of both sides, the capability it touches and how sure it is. A difference found later is added; it never stops approved work.
2. **Order:** lost functions and data (actions, workflows, checks, links, exports); then lost relations (tabs, related tables, figures, details); then layout and look.
3. **Shared parts first, row by row.** One row for each capability with every screen that uses it, the gap and the files it touches. A screen waits only for the rows that need a missing part; the others are done at once. Two shared parts that touch the same files are not built beside each other.
4. **A shared change stands alone:** its own commit and tests, a generic input whose default changes nothing, every user of it checked. Never an exception for a route, a key or one screen, and never a copy. The closest part is improved before a new one is made.
5. **A look is a variant** ([guideline 02](../../../docs/guidelines/02-ui-and-components.md) section 1; 2026-12-02): the default of a component is the look of the baseline; another look is a `variant` or `size` with a general name (`plain`, `compact`, `card`, `sm`), never the name of a screen, mapped in one table of the component. Missing tabs, sections and actions come back through the engines, not through variants.
6. **Libraries:** look first which external library the old screen used. A fitting one comes back unchanged behind one wrapper component; screens never call it.
7. **After a change of a component:** find its other users in the definitions, see that their output is the same, and look at one of them beside its own old version. Repair a side effect before anything else.
8. **Then the screen:** change its definition, compare the same scenario beside the old version, keep pictures of old, before and after, and write the verdict of each row.

## Environments

- The old version is never changed and its database never migrated with new code. The new database is used again only while its schema and rows are known.
- Start with `npm run rebaseline:local` from your own worktree: it gives own ports, an own database `PEMS_AUDIT_REBASE_<SESSION>` and the hosts `<session>-old.localhost` and `<session>-new.localhost`; open these, so that the two sign-ins do not disturb each other. Stop with `npm run rebaseline:stop`; never touch what belongs to another session ([tools/rebaseline](../../../tools/rebaseline/README.md)).
- Before you compare, both sides have the intended commit, database, role, language, window size and the same data. Otherwise the verdict is `Not comparable`.

## Progress in the issue

```
## Rebaselining progress
Rows: <total> | Restored: <n> | In work: <n> | Waiting for owner: <n> | Not comparable: <n>
Merged: PR <n> <what changed> -> rows D-xxx
Blocked by: SCRUM-<n> <missing part>
```

- It is updated with every merge. A merge changes the product and closes rows; one report without a change is allowed, at the start.
- **In Review only when no row is open** except those the owner gave up. A merged Bug is not acceptance; a Bug names its rows, and its merge updates the progress.

## Learn

Write down what took long, what was compared wrongly and which commands were repeated. Automate only what repeats, and change this skill only after an observed fault or saving.
