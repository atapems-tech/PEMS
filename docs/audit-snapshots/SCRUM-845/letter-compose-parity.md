# SCRUM-845 letter compose: parity manifest

Re-audit of 2026-12-02 under the owner rules of 2026-12-01: rebaselining restores only what the baseline had (new features or changes go to the backlog); take what is really better, otherwise stay close to the baseline. The layout rows (regions, card sections, sticky actions) are in `rebaseline-manifest.md`.

## Environment ledger

| Side | SHA | Build | Address | Database | Fixture | User | Language | Viewport |
|---|---|---|---|---|---|---|---|---|
| Reference | `1cb3670a` | `wt-old` Release | `http://127.0.0.1:5102/LetterCompose/Compose` (view `Views/LetterCompose/Compose.cshtml`, script `letter-compose.js`) | `PEMS_AUDIT_OLD` | `rb-fixture-3` | audit `admin` | en | desktop |
| Current | `27648af9` + this branch | `PEMS-wt-rebase` Debug | `http://127.0.0.1:5103/f/letter-compose` (form `letter-compose`) | `PEMS_AUDIT_REBASE` | `rb-fixture-3` | audit `admin` | en | desktop |

## Rows

| ID | Baseline item | Current before this slice | Translation | Verdict |
|---|---|---|---|---|
| LC-01 | Sender: name, position, department, e-mail, phone (read only) | name, position, department | `LetterCompose.Record` adds `senderEmail`, `senderPhone`; two read-only fields | Restored |
| LC-02 | To / Cc / Bcc people search with chips; Bcc behind a toggle | `multiSelect` with `searchSource: Employee` for the three; Bcc always shown | none needed | Equivalent (a prefilled recipient shows its id, not its name: LC-17) |
| LC-03 | Outgoing: external receiver and correspondent party with help | both fields, shown for outgoing | help text on the party | Restored (help) |
| LC-04 | Subject with counter; locked to the original subject for a referral | subject, max 500 | `readOnlyWhen: isReferral` and help (the service already keeps the parent subject) | Restored |
| LC-05 | Body, rich text; "referral instruction" for a referral | rich-text body with picture upload | help text for the referral instruction | Restored (help instead of a second label) |
| LC-06 | "Replying to / referring: number - subject" with View original | none | `LetterCompose.Record` adds `parentReference`; read-only field shown only for a reply or referral | Restored; the View original link is open (LC-17) |
| LC-07 | Attachments: drop or pick files (type and size rules), list with remove | none | file field `attachments` (multiple, accept list) in its own card; `LetterCompose.Save/Submit` (and the preview, which saves first) store the files on the saved draft with `LetterComposeRules.ValidateAttachment`; files already on the letter are listed on the letter page, where the new row action `remove` (`Letter.RemoveAttachment`, author of a draft or returned letter, soft) takes one away; the letter detail no longer lists removed files | Restored (checked: draft 9008 got `rb-compose-test.txt`, Remove took it away) |
| LC-08 | Template picker for a new letter | `letter-compose?templateId=` from the templates page (Use) | none | Equivalent (the template is chosen on its own page) |
| LC-09 | Details: category (not for a referral), priority, confidentiality (minimum of the parent), date, reference with help, related department, project, discipline | the same fields, plus type and sender department | help on confidentiality and reference | Restored (help); the minimum stays a server check |
| LC-10 | Manual number only for who may set it | always shown | `canManualNumber` from the actor, `visible` condition (the service still checks the right) | Restored |
| LC-11 | Response required and due date; "referral deadline" for a referral | switch and date | help text for the referral | Restored (help) |
| LC-12 | Approval: hidden for a referral; outgoing always approved; ordered chain with move up / down, approvers grouped | checkbox group (order lost), shown for referrals too | new generic field input `ordered` (multiSelect as the searchable list, posted in the order chosen); `visible` hides approval for a referral; help | Restored (reorder = remove and choose again; checked on a list in the page: picks 3, 2, 1 post as 3, 2, 1; the fixture has no second user to approve) |
| LC-13 | Save draft, preview, cancel, submit or send | the same buttons | none | Equivalent |
| LC-14 | Discard an existing draft | none | row action `discard` on the letter page (`/a/letter-discard`, author of a draft, confirm) with the row action input `values` | Restored (checked: draft 9008 discarded) |
| LC-15 | Leave warning | `warnOnLeave` | none | Equivalent |
| LC-16 | Preview in a dialog with print | preview action saves and opens the letter PDF | none | Equivalent |
| LC-17 | Still open (next slice) | | autosave every 30 s with a save state; import recipients from CSV; add recipients from a contact group; switch reply / referral; title by kind and number / status in the header; warnings for many or external recipients and a confirmation before send; View original link; names (not ids) of prefilled recipients | Open |

## Backlog

Nothing new found in this slice.
