# SCRUM-845 letter details: parity manifest

Re-audit of 2026-12-01 under the owner rules of the same day: rebaselining restores only what the baseline had (new features or changes go to the backlog); take what is really better, otherwise stay close to the baseline.

## Environment ledger

| Side | SHA | Build | Address | Database | Fixture | User | Language | Viewport |
|---|---|---|---|---|---|---|---|---|
| Reference | `1cb3670a` | `wt-old` Release | `http://127.0.0.1:5102/Letter/Details/{id}` (view `Views/Letter/Details.cshtml`) | `PEMS_AUDIT_OLD` | `rb-fixture-3` | audit `admin` | en | desktop |
| Current | `24c912a5` + this branch | `PEMS-wt-rebase` Debug | `http://127.0.0.1:5103/p/letter-details?id={id}` | `PEMS_AUDIT_REBASE` | `rb-fixture-3` | audit `admin` | en | desktop |

## Rows

| ID | Baseline item | Current before this slice | Translation | Verdict |
|---|---|---|---|---|
| LD-01 | Header: number, status, type, confidentiality, revision, subject, from/to, date, priority, category, reference, project, discipline, response due with answered / overdue / pending | record view `letter-head` with the same values (status and response state as text and yes/no) | none needed | Equivalent |
| LD-02 | Named workflow actions by state: edit in composer, send, archive, submit, edit and resubmit, approve, return, reject, issue, close, reply, refer, PDF, history, sign, manage tags, response settings | actions grid of `letter-head-actions` with the same flags (`canEdit`, `canSend`, `canArchive`, `canSubmit`, `canApprove`, `canIssue`, `canClose`, `canReplyRefer`, `canSign`, `canResponse`, `canAudit`) and forms for return, reject, sign, response, tag, refer, recipient, upload | none needed; edit and resubmit of a returned letter goes to the composer as the baseline "Edit in composer" did | Equivalent |
| LD-03 | Returned / rejected alert: by whom, when, why | not shown (the reviews table has the decision and comment) | `LetterDetail.Head` adds `returnReason` / `rejectReason` (who, when, why, only in that status); two wide fields of the record view | Restored |
| LD-04 | Tags with remove; attach an existing tag or a new tag with a colour | tags table with remove; form `letter-attach-tag` (existing tag, new name and colour) | none needed | Equivalent |
| LD-05 | Approval chain with current step, decided date, comment; admin reassigns a pending step | steps table, reassign row action (admin, pending) | none needed | Equivalent |
| LD-06 | Conversation: the original, replies and referrals with sender, recipients, Cc, number, date, body and an Open link (only when there is more than this letter) | none | new read operation `LetterDetail.Conversation` (the baseline `GetConversationAsync`, confidential rule as the baseline) on data source `letter-conversation`; the registered `comments-thread` filled by the new generic page binding `threadItems` (rows of a grid source become comments: author, text, when, status, tone, link); the body as plain text | Restored (a draft reply shows both messages; HTML formatting of earlier bodies is shown as text) |
| LD-07 | Message body, read-only; a draft opens in edit mode for its author | body field (html) of the record view; editing goes to the composer | none needed | Equivalent |
| LD-08 | Previous version as reviewed (snapshot) while editing a returned letter | the history page (`/p/letter-history`, versions) for author, admin, reviewer | none needed | Equivalent |
| LD-09 | Review decisions with reviewer, date, comment | reviews table | none needed | Equivalent |
| LD-10 | Electronic acknowledgement line | `signedBy` / `signedDate` fields | none needed | Equivalent |
| LD-11 | Related records: links to the related document and the material requisition | not shown | `LetterDetail.Head` adds `relatedDocumentId/relatedDocument`, `relatedMrId/relatedMr`; record-view fields with `hrefTemplate` (`/x/document-open?id=`, `/p/mr-details?id=`) | Restored (no fixture letter has a related record; the fields show `-`) |
| LD-12 | Recipients: type, name, read date; Mark read on an unread recipient; add a person or a department | table and the add-recipient form; no Mark read | row action `mark-read` (POST `/a/letter-mark-recipient-read`, shown while `isRead == false`) with the new generic row action input `values` (more posted values: `letterId` from the row, the recipient id) | Restored |
| LD-13 | Attachments with download; upload | table with download; upload form | none needed | Equivalent |
| LD-14 | Referrals: to, instructions, due, status, overdue, read, by / when, complete with a note, Mark read; refer to a person in the composer or to a department | table with complete and both refer paths; no read column, no Mark read | `isRead` column and row action `mark-read` (POST `/a/letter-mark-referral-read` with `values`) | Restored (marked the pending referral of RB-IN-004 read in the browser, then set it back) |
| LD-15 | Activity timeline with order (oldest / newest first) and who acted (all, me, my manager, my subordinates) | timeline table, oldest first, no filters | `LetterDetail.Timeline` takes `role` and `order` (the baseline `FilterHistoryAsync`); `page-filters` above the table (new `hidden` field kind keeps the letter id in the query) | Restored (newest first and the subordinates filter answer as expected) |
| LD-16 | Embedded compact layout for the cartable side pane (`embed=true`) | no preview pane (LL-05b) | none | Equivalent (owner rule: the letter opens on its own page) |

## Backlog

Nothing new found in this slice.
