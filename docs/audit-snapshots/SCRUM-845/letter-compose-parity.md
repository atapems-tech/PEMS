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
| LC-17 | Prefilled recipients show their names | a prefilled recipient showed its id | a searched multiSelect may name `optionsFrom` (generic): the known choices label the chosen values and check the post; the browser still searches | Restored (slice 2: the reply to RB-INT-002 shows "Reza Karimi") |
| LC-18 | Import a recipient list (CSV or text: names, e-mails, codes) | none | file field `recipientList`; `LetterCompose.Save/Submit` resolve it with the baseline `ResolveRecipientsAsync` into To; unmatched lines refuse the command and are listed | Restored (slice 2: a list with "Reza Karimi" added him; "Nobody Xyzzy" was refused) |
| LC-19 | Add recipients from a contact group | none | select `contactGroupId` (`Cartable.Groups`, the user's own and shared groups); its members join To on save | Restored (slice 2: a test group added Mina Rahimi; the group was removed) |
| LC-20 | Reply: View original; switch reply / referral before writing | none | new generic form input `links` (label, local address with `{field}` values, condition; a link whose value is missing is not shown) | Restored (slice 2: the reply shows View the original and Switch to a referral; the referral shows Switch to a reply; a new letter shows none) |
| LC-21 | Confirmation before send; warnings for many or external recipients | none | new generic form input `submitConfirm` on the main submit button (button input `confirm`, pems-confirm.js); the question names the external-recipient check | Restored (one question instead of the counted warnings; the service still refuses too many recipients) |
| LC-22 | Number and status of a saved draft in the header; title by kind (internal, outgoing, reply, referral) | none | read-only `letterNumber` and `status` (shown once the letter has them); the kind shows in Type, In answer to and the referral fields | Restored (number and status, slice 2: ENG-2026-00004, Draft); title Equivalent |
| LC-23 | Autosave every 30 s with a save state | `warnOnLeave` asks before leaving with unsaved changes | new generic form input `autoSave` (submit action, seconds, flag field, saved / failed texts): pems-form.js posts the form in the background while it has unsaved changes (files are not sent), takes the answer's hidden values (id, version) and address, shows the save state, and holds a submit pressed during a background save until it ends; `LetterCompose.Save` keeps the baseline version reason AutoSave | Restored (owner 2026-12-02 "go ahead"; checked: a new letter became draft 9011 after 30 s, a second change updated the same draft with a new version, a manual save afterwards had no conflict; draft removed) |

## Backlog

Nothing new found in this slice.
