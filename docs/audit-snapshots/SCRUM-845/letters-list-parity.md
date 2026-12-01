# SCRUM-845 letters list: parity manifest

Re-audit of 2026-12-01 under the owner decision of the same day (parity rows are pre-approved; only improvements, exceptions, missing evidence and architecture changes wait for the owner).

## Environment ledger

| Side | SHA | Build | Address | Database | Schema | Fixture | User | Language | Viewport |
|---|---|---|---|---|---|---|---|---|---|
| Reference | `1cb3670a` | `wt-old` Release | `http://localhost:5102/Letter` | `PEMS_AUDIT_OLD` | 136 migrations | `rb-fixture-3` | audit `admin` (employee 9001) | en | desktop |
| Current | `46684bf2` + this branch | `PEMS-wt-rebase` Debug | `http://127.0.0.1:5103/p/letters` | `PEMS_AUDIT_REBASE` | 142 migrations | `rb-fixture-3` | audit `admin` (employee 9001) | en | desktop |

Both sides list the same six fixture letters (RB-INT-001, RB-INT-002, RB-OUT-003, RB-IN-004, RB-IN-005, RB-INT-006).

## Rows

| ID | Baseline item | Reference evidence | Current evidence (before) | Translation | Verdict | Slice |
|---|---|---|---|---|---|---|
| LL-01 | Row actions: reply, refer, star, archive for me, move to trash, more | buttons per row (`Reply: RB-INT-006`, `Refer: ...`, `Archive for me: ...`, `Move to trash: ...`, `More actions`) | only `Open`; the configured star action posted `id` to an action reading `letterId`, so it could never work | grid row actions (`url`, `method`, `icon`, `tone`, `confirm`); row POST actions `letter-row-star`, `letter-row-archive-me`, `letter-row-trash` map the posted `id` | Restored (row actions answer 200 and change the data; browser click check pending) | PR #660 |
| LL-02 | Bulk bar: mark read/unread, star/unstar, archive for me, back to inbox, submit for review, trash, restore, delete for good, archive with reason | bulk toolbar with `data-bulk-op` read, unread, star, unstar, archiveme, unarchiveme, submit, trash, restore, purge | bulk: archive only | grid `bulkActions` posting `{action, ids}` to `/a/letter-bulk` (operation `Letter.Bulk` already supports every op) | Restored (bulk actions answer 200 and change the data; browser click check pending) | PR #660 |
| LL-03 | Folder rail with counts (Inbox 1, Referred to me 1, Drafts 1) | folder links carry counts | folders without counts; a counts row renders as an extra grid row (`1 1 1 5 1 0 0 0 6 0`) | record binding `map` key as a dot path (`items.0.count`, foundation slice: `PageRenderer.SetOption`) feeding the existing `NavItem.Count` from `/d/letter-counts`; the stray counts grid removed | Restored (Inbox 1, Shared 1, Drafts 1; zeros hidden) | PR #661 |
| LL-04 | Quick status filters (Under review, Returned, Approved, Referred to me) | links under the folders | none | second `side-panel-nav` (Workflow): Under review, Returned, Approved, Referred to me (`?status=`, `/p/letter-my-referrals`) | Restored with counts (Returned 1, Referred to me 1; zeros hidden): `LetterPage.Counts` returns the visible letters per review state and my open referrals, as the baseline did | PR #661, slice 4 |
| LL-05 | Toolbar: Manage tags, cartable Settings, show/hide folders, search, sort | toolbar buttons | Filter, Columns, Density, Views (improvement) | Settings and Manage tags open the cartable settings (writes are actions since SCRUM-714; reads stay JSON) | Parity required for Settings and Manage tags; search/sort Equivalent (grid search and header sort) | next |
| LL-06 | Columns: starred, unread marker, recipient role (To/Cc), attachment count, body excerpt under the subject | `Starred Incoming Unread To ... 1 RB-IN-004` | none of these | columns from fields the data source already returns: starred and unread (`bool`), excerpt (`snippet`), attachments (`number`), status and priority as `badge` | Restored: bold unread row (grid input `emphasisField`) and star icon (column type `icon` with `icon`/`iconOff`) in slice 4; the To/Cc role chip is still open | slice 3, slice 4 |
| LL-07 | Page size 20 / 50 / 100 | pager | grid pager with page size | grid | Equivalent | — |
| LL-09 | The open folder and the open workflow state are highlighted in the rail | active link per folder/state | no link marked | `side-panel-nav` inputs `current` (the page parameter) and item `key` | Restored (`All` and `Returned` marked, `aria-current=page`) | slice 4 |
| LL-08 | Columns, density, saved views, Excel/CSV export, flat/thread view links | — | present | — | Improvement kept (no capability lost) | — |
