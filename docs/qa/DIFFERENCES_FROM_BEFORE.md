# Differences from before, on main

A user can see each of these. **Improvement**: better or safer than before. **Limitation**: the user can do, see or read less than before.

- QA checks each row on the checklist of its Jira issue, in part 2 "Differences from before", apart from the tests (guideline 07, section 1c), and writes *accepted* or *not accepted*. Not accepted becomes an issue.
- A difference never holds In Review.
- Nobody may see or do more than before because of a conversion. That is a defect, not a difference.
- Column Next: `remove` = it is still to be removed; `accept?` = small, QA decides; `-` = nothing to do.
- Each merge train adds the rows of the work it brings to main.

## Purchase, contract, tender, goods receipt, stock (SCRUM-1364, 1361; PR 1355, 1347, 1349)
| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| S1 | Improvement | "New requisition" ignored the description the buyer typed | the typed text is used | - |
| S2 | Improvement | The inspection plan column of the order page was always empty | it is filled | - |
| S3 | Improvement | Approval could succeed while starting the hold task failed | one transaction: both or neither | - |
| S4 | Improvement | A buyer without the stage role got an unhandled error | a clear refusal text | - |
| S5 | Improvement | Tender invitations also went to a switched-off vendor | they do not | - |
| S6 | Improvement | Tender refusals were partly in one language | all in fa and en | - |
| S11 | Limitation | Buyer's queue: Open first, then all decided together, newest first | Open, Dismissed, Converted, Accepted, each newest first | removed in 7159224f (train 8): `orderBy` by an expression also with `limit` |
| S12 | Limitation | The accepted, rejected and held quantities were sent in one form | recorded per line, then sent: one more step | removed in ffbc4d49 (train 8): definition only: the form takes all lines at once again (line:accepted:rejected:hold); per line stays possible |
| S13 | Limitation | Refusals named the status, line or quantity | the general text of the engine | removed in 9f271528 + 6f1ced56 (train 8): slots in refusal texts and the count `measure: "list"`; the order, contract and receipt texts name the status, the lines and the quantities again. A stock balance is empty in the text for a user who may not read the stock |
| S14 | Limitation | Sorting the buyer's queue by requisition sorted by the number | it sorts by the requisition record (oldest or newest first) | removed in 7159224f (train 8): an expression in `orderBy` over the number of the requisition |

## Warehouse (B1: SCRUM-1059, 1060, 1066)
| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| W3 | Improvement | Finishing an intake did not check the Complete action | it checks it | - |
| W4 | Limitation | A calculation without new input left the revision of a recommendation as it was | the first run after the upgrade raises the revision of each live recommendation once, with a history row; status and dismissals stay | reason: one more revision number and history row per live recommendation, once; no figure, status or dismissal changes. The text that marks an unchanged calculation has a new form, and an old one cannot be told from a new one; a second form only for that day would stay in the definition for good (SCRUM-1386) |

## Item master (B2: SCRUM-1067, 1069, 1070)
| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| P1 | Improvement | The section filter of the report compared the wrong field | it works | - |
| P4 | Limitation | A list of the report above 50,000 rows was cut with a note | the report is refused with the text to narrow it | removed in 14b4cec6, 03ce5157: a pipeline and an export read their source page by page (only the rows of the asked period count). Stays for one case: a list that must be held whole (sorted or grouped after the read) above 50,000 rows is refused with a text, because it is held in the memory of the server |
| P8 | Improvement | Generating a number was refused when someone had changed the request since the page was opened | it works: only the number is written | - |
| P9 | Limitation | A new try of the route that was still blocked also updated the reason kept on the request page | the new reason is in the refusal text; the page keeps the first reason | stays: a refused try is undone as a whole, so nothing half done is left; to keep its reason a refused action would have to write. The new reason is in the refusal |
| P10 | Limitation | A first-version request in approval was open for the assigned person or the approvers of its step | it is open for the people the rule of that step finds today; only when nobody holds the step it is blocked | removed in 7d817411 (train 8): `legacy.unstarted.assigned`; the assigned person keeps the step beside those the rule finds, and alone when it finds nobody |
| P11 | Improvement | A user without a part catalogue right could open the empty report page | the page is refused | - |

## Assets and organization (B3: SCRUM-1086, 1106, 1108, 1111)
| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| A1 | Improvement | Equipment lists did not fill area, criticality, location | they do | - |
| A2 | Improvement | The vendor document list of the equipment page left the sequence number, the planned date and the overdue mark empty | filled | - |
| A3 | Improvement | An employee was saved although the position was refused | nothing is saved, one transaction | - |
| A4 | Improvement | An organization file without the parent column cleared the parents | it keeps them | - |
| A5 | Improvement | An unreviewed tag scan was lost | it stays as a batch | - |
| A11 | Limitation | Old uploads of the equipment, location and assignment imports stayed as history, and an upload waiting for review could be reviewed | the update removes the old import tables: a waiting upload is kept as a discarded batch with the note to upload the file again, and the history of finished old uploads is gone; the imported equipment and locations stay | removed in 663349a3 (train 8) for a database that is not updated yet: the migration `Scrum1386OldUploads` keeps the finished uploads (file, person, date, rows) and makes the batch table, so a waiting one is kept too. Reason for the rest: a waiting upload is uploaded again, its file was never stored. A database that already ran the December migrations has lost the history; only a backup brings it back |
| A12 | Improvement | The requisition list of the equipment page always showed 0 quotations | it shows their number (0 for a reader without the requisition right) | - |
| A13 | Improvement | The changes list of the equipment page showed risk and status as stored English codes | their names in the reader's language | - |
| A15 | Limitation | A PDF tag scan was reviewed on its own page and listed with the equipment imports | it is reviewed on the general import page: tags start unchosen, the discipline is chosen at upload, and it is not in the equipment imports list | removed in 663349a3 (train 8): new tags start chosen, and the scans are in the list of equipment imports. Left: reviewed on the general import page and the discipline is chosen at upload (the same answer, asked earlier) |
| A17 | Limitation | The list of tag patterns without a class (equipment classification) had a group for equipment with a blank tag and read letters of any alphabet in the second part of a tag | blank tags are left out; only the letters A to Z count as a pattern | removed in 44222de1 (train 8): definition only: letters of any alphabet; blank tags were left out before too (no difference) |
| A18 | Limitation | A location whose parents form a loop, or an invalid parent, was refused with its own text for each case | one general text for each engine rule; the tree is at most 20 levels deep | removed in 8d807024 (train 8): own texts for "its own parent", for a loop, for a parent that is not found and for an inactive one. The depth of 20 stays: the engine reads one level at a time for the check and the path, so a tree has a limit; the old path also stopped at 20 |
| A19 | Limitation | A list could be sorted or filtered by a worked-out column (for example overdue) at any size | up to 5,000 rows; above that the list asks for another filter first | removed in e68ac79b: filter and sort by a worked-out column or a composed label run in the database. The 5,000 stays only where a column needs a gate, a page parameter or a relation, which SQL cannot work out |
| A20 | Limitation | In the organization import a position code could be repeated when the rows agreed | the repeat is left out with a warning; if the first line has no holder and a later repeat has one, that is an error | removed in 44222de1 (train 8): import group input `fromRepeat` |

## Correspondence, part 1 (B4: SCRUM-1080, 1082, 1130; PR 1357)
| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| C1 | Improvement | Only administrators could register incoming letters (fault since the conversion) | everyone with the create right | - |
| C4 | Improvement | 200 members for employees and parties together | 200 for each list | - |
| C5 | Limitation | Reminders up to two calendar years ahead | 730 days | removed in bbe42f38 (train 8): definition only: the rule counts two calendar years |
| C7 | Limitation | An unknown colour became grey | it is refused | removed in bbe42f38 (train 8): field input `defaultInsteadOfRefuse` |

## Correspondence, part 2 (B4: SCRUM-1080, 1082; cartable settings, personal rules, lists of the letter page)
| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| C8 | Improvement | Lists sorted by their number column failed with a database error (ten lists: transmittals, IRN, stock, store requisitions, item imports) | they open; no lost right or row | - |
| C9 | Improvement | The compact row height of the letter list was shown in the settings but not kept | it is kept | - |
| C10 | Limitation | A page size outside 20-100 became 50 | it becomes the nearest limit | removed in bbe42f38 (train 8): field input `defaultInsteadOfRefuse` |

## Correspondence, part 3 (B4: SCRUM-1080, 1082, 1130; letters, compose, register, reminders)
| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| C11 | Improvement | Registering an incoming letter was always refused: the scan was not marked as the original | the scan has a field of its own and the letter is registered | - |
| C12 | Improvement | The conversation of a letter was not shown when its other letters were closed to you | the one letter you may see is shown | - |
| C13 | Improvement | The previous messages of a reply also held letters you may not see | only those you may see | - |
| C14 | Improvement | The PDF of a letter lost the bullets of lists | it shows them | - |
| C15 | Improvement | "Awaiting approval" on the dashboard and its list could differ | both read the same rows | - |
| C16 | Improvement | A refused submit left a half-saved draft behind | nothing is saved; the form keeps what you typed | - |
| C17 | Improvement | The conversation showed no receiver for an outgoing letter | it shows the receiver | - |
| C18 | Limitation | An export above 5,000 letters was cut without a word | it is refused; narrow the filters | removed in 03ce5157: a csv or xlsx is written page by page and has every row (xlsx: the 1,048,575 rows of a sheet) |
| C19 | Limitation | An old bookmark /Letter/Export kept its filters | it exports without them | removed in 5581545a (train 8): route input `filters` |
| C20 | Limitation | The text below several quotes of a referral letter was found | below one quote only | removed in bbd1c466 (train 8): expression `without(text, start, end)` |
| C22 | Limitation | "Send reminders" counted referrals and answers apart | one total | removed in bbd1c466 (train 8): `recordTypes` of reminders.run as names: a number for each |
| C23 | Limitation | With reminders switched on: sent at 07:30 | sent at the time of all reminders (07:00) | removed in bbd1c466 (train 8): reminder input `time` ("07:30") |
| C24 | Limitation | A refused status change of a letter had a sentence per case | the general text of the engine | removed in 9f271528 + 6f1ced56 (train 8): the flow names the status and where the step is taken from; the letter texts end with the current status |

## Production and quality (SCRUM-1363): the job noted no visible difference; not checked line by line.

## Reliability (B5: SCRUM-1083, 1084, 1085, 1089, 1090; relationship part of 1349)
Checked against the code of main on 2026-12-24. R3 is gone: the refusals of the FMEA and RCM add actions are fa and en now (main had them in English only).
| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| R1 | Improvement | The intelligence parts of the equipment page asked for no permission | Equipment.View | - |
| R2 | Improvement | Suggested links were visible to whoever opened the equipment page | Relationship.View | - |
| R4 | Limitation | The trend of a point showed its first 2,000 readings of the range, whatever the total | the same, but a point with more than 50,000 readings in all is refused | removed in 14b4cec6: the trend reads its points directly, without a number for all readings |
| R5 | Limitation | Simulation took any number of runs | at most 100,000 runs and 5 million steps; other numbers for the same input than before, repeatable as before | stays: the numbers are worked out inside one request and held in memory; more is now refused with a text (before: cut without a word) |
| R6 | Limitation | A refused link named the requisition or equipment that is linked already | one text for every reason, fa and en | removed in 53d1c438 (train 8): definition only; the text names the requisition or the equipment that is linked. The extra reads run only when a link exists |
| R7 | Improvement | The next due date of condition monitoring on the equipment page came from one strategy, not always the first due | the earliest date of all its condition strategies | - |
| R8 | Improvement | Two people assessing one equipment at the same moment: the second got a refusal in Persian only | a refusal in fa and en; any other action that loses such a race is refused the same way instead of failing | - |
| R9 | Limitation | A requisition the page already showed for another reason was not suggested again | it is suggested too when its number is written on the equipment | removed in b072c16d (train 8): definition only: a requisition that is already shown is not suggested |
| R10 | Improvement | A criticality recorded by the quick assessment had no "created by" | it is filled | - |
| R11 | Improvement | The detail text of a nonconformity or a change request in the relationship explorer was in one language | in the language of the reader, as on the equipment page | - |
| R12 | Improvement | The box of the start record in the relationship explorer always said "not found" | it shows the record the lists start from | - |
| R13 | Limitation | The chat assistant told any user the records linked to the equipment, document or vendor a question names | only users who may open the relationship explorer (Relationship.View); the others get the general answer | closes a gap: the linked records are shown only in the relationship explorer, which asks Relationship.View; no other right shows them |

## Work orders, maintenance, strategy (SCRUM-1350)
| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| M1 | Improvement | The request list stopped at 50 rows | pages through all | - |
| M2 | Improvement | Separation of duties could be switched off by configuration | always on, an override is logged | - |
| M3 | Improvement | "Changed by" of a conversion was empty | it is filled | - |
| M4 | Improvement | An old duplicate that does not run blocked planning | it does not | - |
| M6 | Limitation | The request showed the full location path; a location choice read "C A / B / C", any number of them | the path is shown again; a choice reads "A / B / C", at most 20,000 choices | path removed in d0f2f2d4 (train 3); the rest removed in 9dea5eca: form field `searched`; the choice is searched on the server by the code of the place and shows its path |
| M9 | Limitation | Submit was one click | it goes through the step form | removed in 93681097 (train 8): the row action posts `values.id`: one click |
| M13 | Improvement | The equipment and team columns of the work order lists offered a sort that was refused | they sort and filter | - |
| M14 | Improvement | A plan generation could leave a work order without its workflow; one failing plan stopped the others | order and workflow start are one transaction; the others go on and the answer names the failed plan | - |
| M15 | Limitation | A generation run took any number of due plans | more than 20,000 due plans in one run are refused | removed in beb3fe6f: `all` of record.bulk |
| M16 | Improvement | The right to create a work order from a request was missing for roles that had it (regression of an earlier conversion) | repaired | - |
| M17 | Improvement | A discipline review with one reviewer could not be answered with a note | it can; an objection asks for an explanation | - |
| M18 | Improvement | A blocked step of a work order said why only after the click | the reason stands at the step before the click | - |
| M19 | Improvement | The refusals of the release (permit, isolation, gas test) were partly in English on the Persian page | in the language of the reader | - |
| M20 | Limitation | The completion form hid the failure fields for preventive work | they are always shown, marked for corrective and emergency work | removed in 93681097 (train 8): definition only: the failure fields show for corrective and emergency work |
| M21 | Limitation | The planned window of a work order was one line "from - to"; the head showed a line of workflow warnings | two fields; no warnings line | removed in 93681097 (train 8): `warnings` of the flow instance row; the window is one line |
| M22 | Limitation | The change log named a reopening with a word of its own | it stands under the part "Work order" | removed in 93681097 (train 8): `logAs` of the phase log |
| M23 | Limitation | Several origin warehouses at a return, or no stock: longer texts with the list of places | shorter texts that say what to do | removed in c407b231 (train 8): `{rows.field}` in the text of `agree`; the warehouses and locations are named (by id, as before) |
| M24 | Limitation | A user account without an employee saw an explanation in "my work orders" | the list is empty | removed in 9fa34def (train 8): a notice over the list (`record-view` with `notices`) |
| M25 | Improvement | My Work listed steps the user has no permission for | only steps the user may take | - |
| M26 | Improvement | The refusals of a labour entry were in Persian only | they are in the language of the user | - |
| M27 | Limitation | A labour entry named an unknown and an inactive employee with two messages; the right was checked first | one message for both; the right is checked last, so a user without it may see another refusal first | removed in c407b231 (train 8): two texts, and the right is asked first |
| M28 | Limitation | The failure modes of the completion form with the same place in the order came by name | they come by code | removed in 7159224f (train 8): `order` of an option list takes up to three fields |
| M29 | Improvement | The same discipline sent twice in a review request made two requests | it is refused | - |
| M30 | Limitation | A reopening was written in the change log as "Reopen", status "Closed", with the stage it went to | it is written as "Edit", status "Completed", value "Completed" | removed in 93681097 (train 8): `logAs` and `status` of the phase log |
| M31 | Limitation | A work order that was started on the first version of its workflow and is still running could be issued and started in one action | it takes the steps issue and start one by one | closes a gap: the second version of the workflow parted the issue by Operations from the start by Maintenance, each with its own right; a running order loses no step |
| M32 | Limitation | Stages an administrator had added to the work order workflow on the administration page were used | they are not; the stages are in the definition of the flow | reduced in 7d817411 (train 8): `LegacyStages`; a running order on an added stage goes on from the step before it and no longer holds back the carry-over of all orders; the start log names the added stage. Question for the owner: does an installation use stages of its own? They are then added to the flow in the definition editor, because a stage needs its rights and checks |
| M33 | Limitation | A user without the right to release or complete saw only "not allowed" | the page shows the open conditions first and refuses the step at the click | removed in c407b231 (train 8): release and completion refuse a user without the right first, with only that text. The page still shows the open conditions to everyone who may open the order |
| M34 | Limitation | When a permit type had several active rules, the first one decided whether a gas test is needed | one rule that asks for it is enough | closes a gap: with several rules the old answer was the row the database gave first; now a needed gas test is never left out |
| M35 | Improvement | Completing an order of the old kind did not write the failure effect; cancelling one left its review open | the effect is written, the open review is cancelled | - |
| M36 | Improvement | Old broad rights of the work order stages stayed in the workflow tables | they are removed once, at the first start | - |
| M37 | Limitation | A refused release listed its reasons on separate lines | one text with bullets | removed in c407b231 (train 8): line breaks of a text are kept in forms and messages; one line per reason |
| M38 | Limitation | A refused material request said why for each line; an accepted one wrote one line in the audit log | "nothing to request" as one text; one audit line per demand; all or nothing | removed in c407b231 (train 8): the refusal lists each line with supplied / required, and an accepted request writes one audit line on the order (`record.note`). All or nothing stays: a half-sent request would leave lines nobody follows |
| M39 | Limitation | Opening or changing a deleted row named the kind of the row | one general text: the record no longer exists | removed in 9f271528 (train 8): the refusal of a gone record names its model |

## Maintenance strategy (SCRUM-1350, e13)

| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| T1 | Limitation | A refused strategy form listed every broken rule in one line | It shows the first broken rule, at its field; the next one after that is put right | removed in 9f271528 (train 8): every broken rule is told, each at its field; the input `together` is gone |
| T2 | Improvement | A number or date the form could not read was saved as empty | It is refused with a message | - |
| T3 | Improvement | Saving the edit form cleared the condition monitoring point of the strategy | It is kept, also on a new version | - |
| T4 | Improvement | The history listed changes that were none (2.50 and 2.5, date formats) | Only real changes, dates as 2026-12-24 | - |
| T5 | Limitation | Moving assignments at activation had no limit | Refused above 2,000 tags | removed in beb3fe6f: `all` of record.create-rows and record.update-where |
| T6 | Limitation | The bulk assignment page searched a tag register of any size | It is refused when there are more than 50,000 active tags | removed in 14b4cec6, beb3fe6f: join argument `rows:column` |
| T7 | Limitation | An assignment that could not be saved said that it was rolled back | It is rolled back the same way, with the general message of a failed save | removed in 8d807024 (train 8): `failure` of `action.steps` |
| T8 | Improvement | The tags left out were named in no order | Missing tags first, then by tag number | - |
| T9 | Improvement | A strategy or tag workbook was checked and written in one form; the check was lost after some minutes | It is staged: the rows are reviewed, left out or kept, and committed later; the file is kept, and a list shows the recent imports | - |
| T10 | Limitation | The error list of an import named every broken rule of a row | It names the first broken rule of a row; the next one after that is put right | removed in 9f271528 (train 8): the error of a row holds every broken rule |
| T11 | Improvement | At the commit of a tag workbook, tags that could not receive the strategy were counted as accepted | They are refused in the review, or counted as left out | - |
| T12 | Limitation | An import read a workbook of any number of rows up to 5 MB | At most 20,000 rows; a strategy still takes 2,000 tags in one go | stays: an import compares the whole file in memory (duplicates and references inside the file), several copies of its rows; more than 20,000 rows are refused with a text, split the file. The 2,000 tags of one assignment are the old business rule with its own message |
| T13 | Limitation | A StrategyId that is no number had its own message | It gets the message for a strategy that is not approved or active | removed in 8d807024 (train 8): `messages` of `find` in a staged import may show and test the cells |
| T14 | Limitation | The downloaded templates were named rcm-strategies-template and rcm-assignments-template | strategy-import-template and strategy-assignment-import-template | removed in b072c16d (train 8): import input `templateName` |
| T15 | Improvement | The coverage page listed any 100 critical tags without a strategy, and its figures could be 10 seconds old | The first 100 by tag number, figures of the moment; the file name of the CSV carries the date | - |
| T16 | Limitation | The coverage page read a tag register of any size | It is refused when there are more than 50,000 active tags | removed in 14b4cec6: join argument `rows:column`, source read in pages |

## Workspace, home and reports (B6: SCRUM-1087, 1092, 1094, 1101, 1102, 1103, 1117)

| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| H1 | Limitation | The figures of the engineering, work order and operations reports were shown to every signed-in user | they ask for the View right of the module (EngineeringDocuments, WorkOrder, Production), as the VDR report does | closes a gap. Question for the owner: should Finance, HSE, Legal, ContractManager or QAManager see these reports? An administrator can give them the View right; no role gets it by itself |
| H2 | Limitation | A custom range without both days gave an error text on the operations report | the tiles show zero | removed in 9fa34def (train 8): a notice on the page, also for an end before the start |
| H3 | Improvement | The procurement pipeline showed one purchase order of a contract, and stopped at 5,000 tenders | it lists all purchase orders of the contract | - |
| H4 | Improvement | The contract status of the pipeline was an English code | it is shown in the language of the user | - |
| H5 | Improvement | The home widget "Recently created documents" showed document names to every signed-in user | it shows them only to users with the view right of documents | - |
| H6 | Improvement | The quick setup page was partly English and had no link for some steps | it is Persian and English; equipment, materials, documents and maintenance master data have links | - |
| H7 | Limitation | The home table of disciplines showed discipline names to every signed-in user | the names need the right to read them; the counts stay for all | no difference: the name comes with the count (`labelWith` of the discipline of a document), so every signed-in user reads it as before; read in the code and kept by a test (78f812ec) |
| H8 | Improvement | The statuses of the requisitions on the executive dashboard were partly English codes | they are shown in the language of the user | - |
| H11 | Limitation | The search showed a letter that was public or internal, or referred to the user, in every state, drafts too | it shows the letters the user may open | closes a gap: only who may open the letter finds it; 0b580c2c (train 8) closes the same gap for the files of a letter |
| H12 | Limitation | The search showed documents and revisions of the own discipline to every signed-in user | the view right of documents is needed; form pickers are as before | closes a gap: only who may open the document finds it; 0b580c2c (train 8) closes the same gap for the files of a document |
| H13 | Limitation | A person could be found in a form by e-mail address, and the hit showed the job title | only for users with the right to read these fields | closes a gap: e-mail and job title have a read right of their own on the field, and the search follows it; giving them back would show them to who may not read them |
| H14 | Limitation | The search showed inactive contracts and requisitions, and marked spare parts with low stock | inactive ones are not found; the mark is not shown | removed in b072c16d (train 8): search input `mark` ("Low stock"). The inactive contracts and requisitions stay out, no general solution: inactive is how a removed row is kept, every list shows active rows only, and the hit would open a record its own list does not have |

## Permits (B7: SCRUM-1120, 1122, 1123, 1124)

| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| B7-1 | Improvement | The checks of the execution gate, the authority notices and the refusals were Persian only | Persian or English, in the language of the user | - |
| B7-2 | Improvement | A gas test with an unreadable time was not refused with a clear text | it is refused: "The time of the test is not valid" | - |
| B7-3 | Limitation | The location choice of a new permit showed code and path | it shows the path only | accept? |
| B7-4 | Limitation | Suspend, close, cancel, revoke, isolation, gas test and SIMOPS steps from a wrong status named the statuses in the refusal | the general text of the flow says that the step is not possible from this status | accept? |
| B7-5 | Limitation | A custom role with a permit right (submit, approve, reject, issue) but without Permit.View could take that step by address | it needs Permit.View too. No shipped role is like this | accept? |
| B7-6 | Limitation | A user without the right to approve who sent a decision by address read which right was missing | a general "not allowed" text; the page never offered the button | accept? |
| B7-7 | Improvement | The default gas limits, requirements and SIMOPS rules were added only to an empty table | a missing default is added at start; stored rows, also inactive ones, are never changed | - |

## Production planning (SCRUM-1373)

| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| PP1 | Improvement | "Now" and "today" were UTC, but a run is started in local time: an open run or stop counted too few minutes, and after midnight the day was still yesterday | the clock of the server, as the runs are written | - |
| PP2 | Improvement | A shortage check of an order whose recipe has a base quantity of zero ended in an error | the needed quantity is zero | - |
| PP3 | Improvement | A period with a wrong date text gave no useful answer (not checked what it showed) | the default period is shown | - |
| PP4 | Improvement | A percentage exactly between two values was rounded to the even one | it is rounded up, as everywhere else | - |

## AI, indicators, barcode and imports (B10: SCRUM-1060, 1087, 1374)

| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| IN1 | Improvement | The small text under a KPI tile, and names such as Material Cost, Planned (Preventive), Unassigned and Unknown, were English on the Persian page | They are shown in the language of the page | - |
| IN2 | Improvement | A target typed with Persian digits was refused | It is accepted | - |
| IN3 | Improvement | A percentage exactly between two values was rounded to the even one | It is rounded up, as everywhere else | - |
| IN4 | Improvement | The equipment without a functional location stood under "Unassigned" in English only | The name follows the language | - |
| IN5 | Limitation | With the reliability module switched off, the KPI pages left only the reliability figures empty | The KPI pages show no figures at all, because the targets and the fleet figures are in that module | question for the owner: does an installation run without the reliability module? Both pages ask its right Reliability.View. If yes, a join to a source that may be missing solves it |
| IN6 | Limitation | A target written as "5." or "+5" was accepted | "Enter numbers only." is shown; 5, 5.0 and .5 are accepted | removed in bbe42f38 (train 8): definition only: "5." and "+5" are numbers |
| IM1 | Improvement | The result of the employee and instrument import gave only counts | It also names the first five lines with a problem and why | - |
| IM2 | Improvement | A calibration interval that is not a number was silently left empty | The line is named as a problem | - |
| IM3 | Improvement | The role matrix showed the import center as hidden for some roles that did see it | It shows the same as the menu | - |
| IM4 | Limitation | An instrument row without a type was created with an empty type | The line is refused, as on the instrument form | stays: the type is required by the model and its form, so an instrument without one could not be saved again; one rule for every way in |
| IM5 | Limitation | A tag that stands on two active equipment took the first one | The line is refused: nothing is guessed | stays: with two active equipment of one tag the first one is a guess, and the instrument could be written to the wrong equipment |
| IM6 | Removed | The page Import preview and its two actions | Nothing opened it any more; imports with a review use the staged import | - |
| BA1 | Improvement | Scanning a disabled, revoked or replaced code | The answer says that the code is disabled or revoked; before it gave only the error code | - |
| BA2 | Improvement | Bulk barcodes when every chosen equipment has one | The page says so; before it led to an empty label file | - |
| BA3 | Changed | Print count of a bulk run | A new code counts its first print when it is made; opening the label sheet again no longer adds a print | - |
| BA4 | Changed | Filter "discipline" of the bulk page | It lists the disciplines that have active equipment, not every discipline | - |
| BA5 | Limit | Bulk barcodes | At most 1000 equipment in one run (the page itself shows 200) | - |
| AI1 | Improvement | Of an approved or rejected AI tag or specification only the time was stored | Who decided is stored too | - |
| AI2 | Improvement | The AI intake queue got only the 100 newest files | It shows up to 5000 files and sorts and filters on every column | - |
| AI3 | Limitation (closes a gap) | Any signed-in user could open the AI details of any stored file by its number on the intake review page | Only a file of the intake queue opens there | - |
| AI4 | Improvement | The refusals of the table review were in Persian only | They follow the language | - |
| AI5 | Improvement | The AI looked for uploaded files in the public web folder, but they are kept in the protected storage, so the analysis failed with "file not found" | It reads them from the protected storage | - |
| AI6 | Improvement | The links proposed after routing could name records the user may not see | Only records the user may see are proposed | - |
| AI7 | Limitation | A failed AI analysis was tried again by the background service | The failure and its reason are noted at once; the file waits for a person | removed in 663349a3 (train 8): `tries` of `action.queue`; a run that broke starts again after 5 and 10 minutes. An AI engine that does not answer, or a text that cannot be read, is noted at once, as before |
| AI8 | Improvement | A file that already had a record could be routed again and got a second record | The second routing is refused | - |
| AI9 | Improvement | The table staged for review was read by the AI a second time | The rows shown are the rows staged (one reading is kept for ten minutes) | - |
| AI10 | Improvement | The insights page asked the AI model for each of its parts, also for the plain figures | The figures come at once; only the summary waits for the model | - |
| AI11 | Limitation (closes a gap) | The AI search, the delay insights and the assistant showed documents to any signed-in user | They use only the documents the user may see (engineering documents, vendor documents) | - |
| AI12 | Limitation | The assistant got every linked record of an equipment or document as text | It gets the first 1000 characters of each list | removed in 923ae6c2: the lists go to the assistant whole; above 200 records of one kind the text says how many more there are |
| AI13 | Improvement | The suggestion of an NCR pattern and the errors of the assistant were in Persian only | They follow the language | - |
| AI14 | Limitation | The suggestion of an NCR pattern repeated the number of NCRs | The number stands in its own column only | removed in bbe42f38 (train 8): `{column}` in the texts of a rows-pipeline |
| AI15 | Limitation (closes a gap) | The type and status filters of the AI search listed the values of all documents | They list the values of the documents the user may see | accept? |
| AI16 | Limitation (closes a gap) | The knowledge base, the similar documents and the assistant found the text of every indexed record for any signed-in user, also of a confidential letter | They find only records the user may open: letters by their confidentiality, documents by the view right and the discipline. Hidden records are not counted and take no place in the list | SCRUM-1342 |
| AI17 | Limitation (closes a gap) | Every signed-in user could open the pages Knowledge base, AI search and Engineering copilot and saw their menu links | Knowledge base needs EngineeringDocuments.View or Correspondence.View (by default no longer: Finance, HSE, Legal, MaintenanceEngineer, QAManager). AI search needs EngineeringDocuments.View (no longer: the same five and ContractManager). Engineering copilot needs EngineeringDocuments.View, VDR.View or Inspection.View (no longer: ContractManager, Finance, HSE, Legal). The assistant stays open to everyone | An administrator can give a role the right |
| AI18 | Limitation (closes a gap) | An indexed file was found whatever record it belonged to | It is found when the user may find its document, its letter and the vendor document it was routed to; a file of no record follows its own rule | SCRUM-1342 |
| AI19 | Improvement | In the global search, records the user may not open used up places of the search by meaning, so fewer results were shown | Only findable records are ranked | - |
| AI20 | Improvement | The errors of a file reading were in Persian only, and a table reading said nothing about the reason when the AI was down | They follow the language and name the reason; a tag found twice in a document is listed once in the tags of the file | SCRUM-1376 |
| AI21 | Limitation (closes a gap) | Every signed-in user saw all files of the AI intake queue with their AI summary, and could route or reject them | All files need AIExtraction.View; an uploader keeps their own. By default Finance, HSE, Legal and QAManager lose the pages; DocumentController and ContractManager see only the files they uploaded (an uploader whose user has no employee sees none, and such a file waits for a reviewer) | An administrator can give a role AIExtraction.View; SCRUM-1381 |
| AI22 | Limitation (closes a gap) | The delay analysis of the AI insights counted every planned document and vendor document for any signed-in user | It counts only the documents and vendor documents the user may read, so two users can see different figures | accept? |

## Technical queries, transmittals, data books, discipline workspace (B8b: SCRUM-1105, 1118, 1119, 1121)

| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| TQ1 | Improvement | The number of a TQ, TSR or RFI was the count of the rows plus one: after a removed row the next one was refused as a duplicate | A kept counter per type and project gives the number | - |
| TQ2 | Improvement | The list held the newest 500 queries only | It holds all of them, page by page | - |
| TQ3 | Improvement | A query stayed saved without its workflow when the workflow could not start | Both or neither | - |
| TQ4 | Improvement | A file added without a typed name was stored as "attachment.bin" | It keeps its own name | - |
| TR1 | Improvement | Two refusals of a new transmittal (no document, no recipient) were shown in English to a Persian user | They are shown in the language of the user | - |
| TR2 | Limitation | A new transmittal took any number of documents and recipients | Up to 1,000 of each; the To text shows the first 1,000 letters of the names | removed in beb3fe6f: `all` of rows.read and record.create-rows; every document and recipient is saved. The To text keeps 1,000 characters because its field has that length; it now ends with … when names were left out |
| MDB1 | Limitation | The vendor, equipment and purchase order lists of a new data book held every row | They hold the first 5,000 in the order of the name or number | removed in 9dea5eca: form field `searched` |
| DW1 | Improvement | The workspace of a switched-off discipline showed 0 in every total | It shows its real totals | - |
| OCR1 | Improvement | The OCR queue showed the newest 2,000 files | It shows all of them, page by page | - |
| ENG1 | Limitation (closes a gap) | The engineering dashboard showed its figures and document numbers to any signed-in user | It asks the right to view engineering documents. With that right it shows the same figures as before | accept? |
| ENG2 | Limitation | A user held to one discipline who chose another one still saw the own one | The lists then hold only the documents without a discipline | removed in ffbc4d49 (train 8): `with` in `$when`: a condition for who holds a right |
| ENG3 | Limitation | The health and risk scores rounded an exact half to the even number (52.5 to 52) | They round it up (53) | removed in bbe42f38 (train 8): expression `roundEven` |

## Engineering documents (B8a: SCRUM-1132, 1133, 1135)

| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| ED1 | Improvement | The status links and filters Frozen and Overdue found nothing in the document list | They find the frozen and the late documents | - |
| ED2 | Limitation (closes a gap) | The revisions page showed the revisions of every document to any signed-in user | It asks the right to view engineering documents. With that right it shows the same rows as before | - |
| ED3 | Limitation (closes a gap) | A file of any document could be deleted by naming its number, with the edit right | The file must belong to the named document | - |
| ED4 | Limitation | The refusals of a frozen document named its number | They say that the document is frozen, without the number | removed in 6f1ced56 (train 8): `{number}` in the text of the rule |
| ED5 | Limitation | The list and register could be sorted and filtered on status, delay and discipline for any number of rows | On these worked-out columns up to 5,000 rows | removed in e68ac79b: status text, delay and discipline are compared in the database |
| ED6 | Limitation | Saved column views of the list and the register | They must be saved again: some columns have new names | removed in 5581545a (train 8): column input `formerKey`: a saved view keeps its columns |
| ED7 | Improvement | The exports held the stored English status | They hold the status text in the language of the user | - |
| ED8 | Limitation | The name of an export file held the date and the time | It holds the date | removed in 5581545a (train 8): file.export input `dateFormat` |
| ED9 | Limitation | A blank revision number was shown as 00 | It is shown blank | removed in bbe42f38 (train 8): definition only: a blank revision is shown as 00 |
| ED10 | Limitation (closes a gap) | The approval page showed the waiting documents and the last steps to any signed-in user | It asks the right to view engineering documents | - |
| ED11 | Limitation (closes a gap) | The approval page let an engineering manager approve a document of another discipline | It asks the own discipline, as the page of the document does, unless the user may approve all disciplines | - |
| ED12 | Improvement | A document that was returned with Revise & Resubmit could not be sent again | It can be sent again. Sending a document asks the right to view engineering documents | - |
| ED13 | Limitation | The refusals of a document on hold named its number | They say that the document is on hold, without the number | removed in 6f1ced56 (train 8): `{number}` in the text of the rule; a transmittal lists the documents on hold |
| ED14 | Improvement | The letters of a rejection and of an issue kept the employee number as the writer, which could point to another user | They keep the user who took the step | - |
| ED15 | Limitation | The history had a line for each answer of a discipline and a column for the decision | The answers stand in the IDC table; the history shows the steps of the document | removed in 44222de1 (train 8): definition only: a line for each IDC answer and the column Decision |
| ED16 | Improvement | The review pages: approving a proposal that no longer exists did nothing without a word | It is refused with a message | - |
| ED17 | Improvement | The pages of the document intelligence showed the English stage name only | They show the stage in the language of the user | - |

## Quality control asks the Inspection rights (SCRUM-1367)

| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| QR1 | Improvement | Any signed-in user could read the inspection plans, their lines, the nonconformity reports and the KPI page | Only holders of Inspection.View: by default MaintenanceEngineer, QAManager, EngineeringSupervisor, EngineeringManager, Viewer (and SystemAdmin). Every other role loses it, for example ContractManager (who also loses the menu link), DisciplineEngineer, DocumentController | accept? |
| QR2 | Improvement | Any signed-in user could create a plan, a line or a report, notify a hold point, record an inspection and a disposition | Only holders of Inspection.Create. Viewer reads only | accept? |
| QR3 | Improvement | Any signed-in user could approve a plan and close a report | Inspection.Approve or the role QAManager. MaintenanceEngineer can no longer do either | accept? |
| QR4 | Improvement | A new disposition on a closed report, which reopens it, was open to any signed-in user | It asks what closing asks: Inspection.Approve or QAManager | accept? |
| QR5 | Limitation | The relationship explorer offered Open on a plan or report to all its readers | Open shows only with Inspection.View; the lists stay | closes a gap: the page behind Open asks Inspection.View itself, so the button led to a refusal |
| QR6 | Limitation | A reader of a contract could open "New ITP" from the contract page | The link still shows, but the form refuses who lacks Inspection.Create | removed in b072c16d (train 8): block input `permission`: the link shows only to who may use it |
| QR7 | Limitation | The links of the plan and report pages stood in one list | They stand in groups, each shown to who may use it | removed in b072c16d (train 8): block inputs `permission` and `showWhen`: one list again |

## Engine catalog and default access (SCRUM-1348, 1377)

| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| EC1 | Limitation | Sending a replenishment demand wrote an audit row named "Raise" | The record engine writes its own row for the created demand | stays, no loss of facts: the audit row of the created demand holds who, when, source, description and quantity; a second row "Raise" would say the same again |
| EC2 | Improvement | A shipped list row whose required code did not exist was skipped without a word | It is still skipped, and the publish report names it | - |

## Side menu from definitions (SCRUM-1387, SCRUM-1382; train 8)

Entries, places, order, titles fa and en, icons and targets are the same (316 before and after). 55 roles see the same links. No right was changed: every link that is new was already open to the role by its address.

| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| MN1 | Improvement | Pages a role had the right to had no link, the menu asked for the module. Viewer 42, DisciplineEngineer 16, QAManager 11, Definitions.Editor 10, EngineeringSupervisor 10, MaintenanceEngineer 8, EngineeringManager 7, DocumentController 6, PRC.Buyer 6, PRC.Manager 5 links | They have a link in the same place of the menu | - |
| MN2 | Improvement | The same with one to three pages: Avl roles (lists, imports, versions), ContractManager, WH.Manager, WH.Storekeeper, Finance, HSE, Legal, Survey.Analyst, Survey.Respondent, the maintenance roles and OPS.IssueAuthority (employees) | They have a link | - |
| MN3 | Improvement | Links that led to a refusal: document control (ContractManager, DocumentController, EngineeringManager, EngineeringSupervisor), document register and MDB (DisciplineEngineer, DocumentController, EngineeringManager, EngineeringSupervisor, Viewer) | The link is not shown; the page refuses as before | accept? (should one of these roles have the page: give it the right) |
| MN4 | Improvement | SystemAdmin saw a second section "core" with 16 raw links to records | It is gone; every page has its one place | - |
| MN5 | Improvement | The page Navigation Visibility listed 12 modules and 26 pages | It lists every entry of the menu, each can be shown or hidden per role; what was set is taken over | - |
| MN6 | Improvement | The open entry was not marked on forms, on record pages of some modules and on the short addresses | It is marked by its page | - |
| MN7 | Improvement | Saving an entry on the Navigation Menu page lost its badge when the badge was not in the list; an emptied title showed a technical key | The badge stays; an emptied title is the one of the page again | - |
| MN8 | Limitation | The Navigation Menu page offered the "my work" badges of work orders, work requests, contracts and IRN for any entry | Offered only while an entry uses it, because no engine names a module any more; the total and overdue badges are always offered | accept? |
| MN9 | Limitation | An administrator who had saved the shipped menu definition itself (sidebar-menu, not the Navigation Menu page) kept its rules by module name | Links to a plain address with such a rule are hidden (a rule by module name says nothing any more); links to pages follow the page | accept? |
| MN10 | Limitation | "Show" for a role on Navigation Visibility showed a link also when the page refuses | It lifts only the own condition of the entry; the page decides | accept? |

## What is left of the freed limits (SCRUM-1384, SCRUM-1385; train 8)

| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| FL1 | Limitation | A list sorted by a column the database cannot work out read every row | With more than 5,000 rows it asks for a filter first; up to 5,000 it sorts as before | accept? |
| FL2 | Limitation | The document history showed the full name of who answered | It shows the user name | accept? |

## Sign-in, account and recovery pages (SCRUM-1370; train 9)

| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| AP1 | Improvement | After an error the recovery code and the vendor token stood in the page again | They are typed anew, like a password | - |
| AP2 | Improvement | Recovery, break-glass and passkey pages had some texts in one language only | Every text is in Persian and English | - |
| AP3 | Improvement | A set of recovery codes and a temporary password had different buttons | Every value shown once has Copy and Print; the recovery codes also Download | - |
| AP4 | Improvement | An error of a field stood at the field and again in a list above the form | It stands at the field once | - |
| AP6 | Improvement | A new user with a position: the user was saved first, the position after it | Both are saved together or not at all | - |
| AP7 | Improvement | If somebody else took the position in the same moment, the user was created without it | Nothing is saved and the form can be sent again | - |
| AP8 | Improvement | "Access denied" never said why | It shows the reason, when the page that refused gave one | - |

## Flows, reminders and page parts to the last row (SCRUM-1379, SCRUM-1384; train 9)

| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| FP1 | Improvement | A flow step and a flow timer told at most 200 users of their roles | Every active user of the roles is told, 500 in one write | - |
| FP2 | Improvement | A run of timers or reminders took 500 rows (timed reminders 200); rows that stayed in the condition kept later rows waiting for ever | Every row is reached once in a run, in the order of the ids; a row that fails is logged and the others go on | - |
| FP3 | Limitation | A timed reminder told the earliest time first | It goes by the id of the row; all due rows are told in the same run | accept? |
| FP4 | Improvement | A timed reminder with nobody to tell was asked again in every run and could block others | It is still asked again, but blocks no other row | - |
| FP5 | Improvement | A person named twice by one reminder got it twice | Once | - |
| FP6 | Improvement | The history of a record stopped at 100 steps; "done" stages before that were lost | The whole history | - |
| FP7 | Improvement | A table in a page showed 200 rows, a chart 50 groups, a list 20 to 100, a matrix 500, without a word; "Other" of a chart lost the rows after 200 | Every row of the source; "Other" adds up all the rest. A number asked by `top` stays | - |
| FP8 | Improvement | The live notice reached the browser before the step was saved, also when the step was then undone | Only after the commit | - |
| FP9 | Improvement | Files and pins of a record stopped at 500 | All are shown | - |
| FP10 | Improvement | With more than 500 approval rules the refusal said that no rule fits | The refusal names the limit of 500 | - |

## Definitions and entity lists (SCRUM-1379; train 9)

| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| DT1 | Improvement | A publish of an old key into a container of its own kind was refused as "changed by someone else" | It is published | - |
| DT2 | Improvement | A joined text of an entity list failed when its condition holds `$or` (full read) | The condition is applied | - |

## The final cutover (SCRUM-766; train 10)

| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| CO1 | Limitation | The workflow designer offered the effect "Call a named function"; no function exists any more, so such a step always answered "not set up" | The choice is gone; set a field, create a record and notify stay | - |
| CO2 | Improvement | At each start the department called "Operations" got the domain Operations again, also after an administrator had chosen another one | Only an empty domain is filled; a chosen one stays | - |
| CO3 | Improvement | When the counter of a numbering scheme was behind, a new work order, work request or job plan got a number that another record already had | A number a record already has is skipped, as for the six procurement types before | - |
| CO4 | Improvement | A module an administrator had only switched off kept its old settings at a product update | It stays off and gets the settings of the new version | - |

## Dead lines (SCRUM-1396; train 11)

| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| DL1 | Improvement | The component catalog listed 53 components no page or definition could fill | Only components a definition can use are listed | - |

## Readable models (SCRUM-1328, 1240, 1274; train 13)

| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| RD1 | Improvement | A page or form an administrator had changed was lost for the user when the product moved it into another container (83 screens moved into their model) | The change moves along and stays the administrator's (`CarryMovedAsync`). What does not fit is named in the log with the reason, and stays in the history | Change a page of Tags or Tenders on the old version, update, open the page |
| RD2 | Limitation | Eight actions could be called by address, though no page of the product had a button for them: letter-toggle-star, letter-save-draft, and the toggles of km exit item, interview answer, key knowledge, lesson score, suggestion score and transfer step | They are deleted. A page a customer made in the database that calls one gets no answer from it. For letters use letter-row-star and letter-compose-save; the km toggles have no replacement | Only on a database with own pages: a button or link to /a/ and one of these names |

## Definitions in the database (SCRUM-1397, 1151, 1223, 1224, 1273, 1267; trains 12 and 14)

| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| DB1 | Improvement | Every start went through all definitions, tables, roles, lists and menus again | A start with the same version asks one record and goes on | - |
| DB2 | Improvement | The database update page and an install or update package brought the tables only; the definitions came with the next start | They bring the definitions, roles, lists and menus too, without a restart | - |
| DB3 | Limitation | A shipped list row, or a role of a module, that was deleted came back at the next start | It comes back with the next version, or at once with the button "Install the definitions again" on the database update page | Delete a shipped list row, press the button: the row is back and the page shows the result |
| DB4 | Improvement | A definition imported again kept its old title; a title that changed without its content did not ship with a new version | The title and description come with the draft or the version and apply when it is published; a title an administrator gave stays until the product changes its own | Browser tab title of a page after an import and publish |
| DB5 | Improvement | A definition of a vendor package counted as the customer's after it was published, so the next version left it alone | It is the product's; the next version updates it. The customer's parts of a changed screen or form are kept in the draft | Import a signed package, publish, then update |
| DB6 | Improvement | The same package imported twice was refused, or made the same drafts again | What is here already is skipped and counted in the message | Import the same package twice |
| DB7 | Improvement | A rollback left the newest title | The version comes back with the title it was served with (versions from now on) | Roll back after a title change |
| DB8 | Improvement | A new version of the product stopped at a definition the customer had an open draft of | The version ships and the draft stays | Update while a draft is open |
| DB9 | Improvement | A shipped list row that was deleted could not be put back: it was remembered twice, which the database refuses, and the start could stop | It comes back and is remembered once | Same as DB3 |
| DB10 | Improvement | A new rollup field of a published model, or the permission of a new screen, came with the next start | Both come at once with the publish | Publish a model with a new rollup field: existing rows show the total. Publish a new screen: its permission can be granted |
| DB11 | Improvement | What failed after a publish was only written to the log | The next start repeats it, and the database update page shows the reason | - |
| DB12 | Limitation | A change set was published although the responsible persons of a flow in it could not be written | It is refused as a whole, with the reason | - |

## Lost links (SCRUM-1400; train 14)

| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| LL1 | Improvement | The author of a letter returned for revision had no button to correct it and send it again | "Edit & resubmit" on the letter opens a form with subject and body; saving sends it back to approval, as on the old page. The old page also showed the previous version beside it; the form links to the letter's versions | Letter details, form letter-resubmit |
| LL2 | Improvement | The trash of the letters could not be emptied | "Empty trash" shows in the Trash folder while it holds letters, and asks first. It removes only the reader's own rows in the trash | Letters, folder Trash |
| LL3 | Improvement | The article page showed no title, text or date | It shows them again | Help, article |
| LL4 | Improvement | Four figures about employees and users were empty | They are filled again | Organization issues, Organization readiness |
| LL5 | Improvement | Rows of an MRS import could not be left out or taken back | "Include" and "Exclude" work as in the other imports. They ask for MrsImport.Create, the old right for rejecting rows; the other imports ask for no extra right | Import review of MRS |
| LL6 | Improvement | A saved draft said nothing about its recipients any more | Under "Please note" the draft shows, as before: 50 recipients or more, the author among the recipients, and recipients with overdue referrals or tasks (name and number). The old page also showed it at each automatic save; now it shows when the draft is opened or saved by hand | Compose a letter |
| LL7 | Limitation | The same notes named the recipients outside the organisation | Not shown. It needs the personnel type and the vendor of an employee, and the employee model gives those only to two roles. The question before sending still asks to check recipients outside the organisation. A decision about the right is needed to give it back | Compose a letter |
| LL8 | Improvement | The form of a part request had lost the search of existing parts | Typing an existing part number (2 characters or more) lists the parts that match, read only | Part request, edit |
| LL9 | Improvement | A file or an equipment line of a part request could not be removed | A remove button on each row, which asks first; only for the author, while the request is a draft or returned. The buttons stand on the request page (before: on the edit form) | Part request |
| LL10 | Limitation | The document register kept saved filters, one of them as the default | The saved views of the list do this (columns, sorting, filters, search). Filters saved in the old way are not carried over, and there is no default view | Document register |
| LL11 | Improvement | An old bookmark of a file of a part request led nowhere | It opens the request, where the file can be downloaded | Part request |

## Files of a record (SCRUM-1402)

| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| FA1 | Limitation | The files of a removed technical query or MOC opened for every signed-in user; its details page opened too | Its files are closed and not listed, and it takes no new file; its details page still opens. Nothing in the product removes a technical query or a MOC, so this concerns only rows set inactive in the database or by an import. If they must stay open, ask for an exception | Technical query, MOC, `/Files/Download`, `/Files/Preview` |
| FA2 | Limitation (closes a gap) | With the module of technical queries or MOCs switched off, their files still opened for every signed-in user | The files of a record are closed while its module is switched off or its model is not published. The same holds for letters, whose old check did not look at the switch | `/Files/Download`, `/Files/Preview` |

## One data engine (SCRUM-1398; train 16)

| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| OD1 | Improvement | A person who may edit a tender, purchase order, team or job plan but not list them saw empty names or lists in 11 places | They see them there too; they could already open the same records | Procurement package (tenders), contract head, IRN and relationship explorer (orders), maintenance groups and calendar (teams), maintenance plan (job plans) |
| OD2 | Improvement | Names in some choice lists were English for a Persian reader | Where the record has a Persian name, a Persian reader sees it (11 lists). Tables stay as they were | Choice lists of maintenance master data |
| OD3 | Limitation | Refusals of an inactive choice, or of a group moved under itself, had a text of their own on some forms | The general text of the product, in both languages | Maintenance master data, disciplines |
| OD4 | Limitation | The department import named each duplicate in its own words | The general result of an import: how many rows came in, how many were left out | Departments, import |
| OD5 | Improvement | The contract page showed the first tender that led to the contract | It shows the newest one (in practice there is one) | Contract details |
| OD6 | Limitation | A definition a customer wrote with `entity.update`, `entity.read`, `entity.import` or `entity.createMany`, or with an input of the old lists (joins, computed, presets) | It is refused; it has to name the model and `record.*`. The shipped definitions are all moved | Definition editor |
| OD7 | Improvement | The form "List data source" of the studio wrote a list of the old engine | It writes a list of a model | Studio |
| OD8 | Limitation | Who may read or write 29 business tables (units, warehouses, skills and the like) stood in the program | It stands in the model, with the same rights as before. An administrator who may publish definitions can change it, as for every other table with a model. Tables of accounts, roles, rights, logs and storage stay fixed: nobody changes their access in the studio | Studio, access of a model |
| OD9 | Limitation | The figure about role rights on the setup page could be asked by any signed-in user through its address | It is given only to people who may open the setup page (Setup.View) | Setup |
| OD10 | Improvement | The audit log kept the old and new value of a changed sign-in token and of the encrypted password of a storage provider | It says that the value changed, by whom and when, without the value. Rows written before: OP3 | Administration, audit log |
| OD11 | Improvement | The list of sub-equipment on the equipment page was asked by a field that does not exist, so it could not show them | It shows the active equipment below this one | Equipment page, sub-equipment |

## One approval engine (ERP 4: SCRUM-1399, train 17)

Stages, people, steps, rights and hours of the 30 converted approvals are the same (compared by script and held by ShippedApprovalFlowsTests).

| ID | Kind | Before | Now | Where |
|---|---|---|---|---|
| OE1 | Limitation | Approvals were changed on the pages of Workflow Management (list, designer, bindings, audit, usage) with rights of their own; publishing needed a second person | They are changed in the flow designer of the studio, with the rights Definitions.View, Edit and Publish and its draft, check and publish. An old address opens the studio | Administration, workflows |
| OE2 | Limitation | A running approval stayed on the version it began with | A published change of a flow holds for running approvals at once, as it already did for the models that moved earlier | Every approval |
| OE3 | Limitation | A workflow an installation built itself, for a module and context the product does not ship, could run | It is not started any more; its runs and history stay readable in the old tables | Only installations that built one |
| OE4 | Limitation | A changed stage could have a condition or one named employee | Both cannot be carried into the flow: such a step stays as it is delivered. A changed stage that does not fit is left out, the others are carried. The log of the install names what is left, and it stays readable in the old tables | Only installations that changed a stage so |
| OE5 | Limitation | A history row kept the address and the browser of the user | It keeps who, when, the step, the act, the role and the comment | History of an approval |
| OE6 | Improvement | The history showed a role of the user | It shows the role the step was taken in | History of an approval |
| OE7 | Limitation | A person who was asked and had not answered stood in the history | The open votes stand with the task, the history holds what was done | Contract finalization, purchase order, work order review, technical query |
| OE8 | Limitation | The end of an approval was not among its stages; a rejected one was red | The end stands as the last stage; a rejected end is not red | Stages of an approval |
| OE9 | Improvement | Some supply approvals had English buttons ("Approve", "Reject") on Persian pages | Every button is in both languages | Supply, strategy, risk, knowledge |
| OE10 | Limitation | A step that is not offered was refused with the text of the old engine | The text of the flow engine: the step is not available now | Every approval |
| OE11 | Limitation | My Work named the module by a text of its own | It shows the title of the module | My Work |
| OE13 | Improvement | A contract rejected during the discipline review kept its open approval, which stood in the way when it was sent again | The reject ends the approval; the next submit starts a new one | Contract, reject and submit for review |
| OE14 | Improvement | A contract sent for review while the start was missing (after conversion 9caec4bbd) had no approval; an older approval went on without its contract | The install gives it an approval with the reviews already recorded, or ends one whose contract is no longer in review. The starter of such an approval is not known, so its history names nobody | Contracts under review from that time |
| OE15 | Limitation | What an installation changed in the approval workflow of the IRN disposition decided who approves | The steps of the receipt decide (SystemAdmin, QAManager), as since conversion 398cb6a37; the log names a changed workflow, it stays readable in the old tables | IRN disposition |
| OE16 | Limitation | Final approval of a contract by a person without the role ContractManager or EngineeringManager was refused with "your role may not" | It is refused as before, with another text: the step comes after the approval, which stands at Final approval | Contract, approve |
| OE12 | Limitation | A record without any run and with an empty status had none | It gets the first status of its flow with the update | The 20 models of strategy, risk, knowledge and supply |

## Definition editor (ERP 8: SCRUM-1268, train 17)

| ID | Kind | Before | Now | Where |
|---|---|---|---|---|
| DE1 | Improvement | Most parts of a definition were changed as JSON text | Every part opens in a form with its own inputs, choices and help in fa and en; JSON stays as an extra button | Definition editor, designers |
| DE2 | Improvement | Tabs, sections, rules and child rows of a form, columns and colours of a list, votes, gates and time limits of a flow needed JSON | They are inputs of that form; order is changed with up and down (nothing is dragged) | Model and flow designer |
| DE3 | Improvement | A new model was written in the old flat form, so many of its parts could not be reached | It is written in sections | Module designer, new model |
| DE4 | Improvement | Roles got a right of a new model only by JSON | The module page lists every right with its roles; a form gives it, the role names are typed. It counts after the module is published | Module designer |
| DE5 | Limitation | (new) | Taking a role out there gives the right to nobody new; a role that has it keeps it until it is taken back on the page of roles | Module designer |
| DE6 | Improvement | A module with a licence and no sections could not get rights on its page | It gets them and keeps its licence and its other settings (SCRUM-1412) | Module designer |
| DE7 | Improvement | The preview knew pages and forms only, one at a time | A draft of any kind and all drafts of a change set are shown together; a flow is shown as a picture | Preview |
| DE8 | Limitation | The preview showed stored rows | It shows three sample rows, with the widths of the columns, and every part as for a user with all rights; a module shows the lists of its models, not its menu | Preview |
| DE9 | Improvement | An effect with a wrong field, value or link failed only when a user took the step | It is told before publishing; a flow with such an effect cannot be published | Flow designer, change set |
| DE10 | Improvement | A column and its heading stayed in the list, the details and the export although the user may not read the field (the value was empty) | The column is not there; an export without any column left is refused | Lists, details, exports |
| DE11 | Improvement | A form opened to add or to edit did not count the grants made on its old address | They count again | Forms |
| DE12 | Improvement | The check of a change set linked to the editor | It links to the preview with all drafts of the set | Change sets |
| DE13 | Limitation | Six editor forms could be opened by typing their address; no page led to them | They are gone; the form of a part does their work | /f/designer-edit-form-field, -form-layout, -form-rule, -action-guard, -phase-guard, /f/definition-save-draft |
| DE14 | Improvement | A module whose name has a part that starts with a digit (`part-2`) could not give rights | It can (SCRUM-1412) | Module designer |
| DE15 | Limitation | The form `designer-entity-grid` could be opened by typing its address; no page led to it | It is gone (SCRUM-1412) | /f/designer-entity-grid |

## Leftovers of the ERP Phase (SCRUM-1415)

| ID | Kind | Before | Now | Where |
|---|---|---|---|---|
| LO1 | Limitation | With the documents and VDR modules switched off, the files of a document opened for every signed-in user | They are closed, as in the other modules (SCRUM-1402) | /Files/Download, /Files/Preview |
| LO2 | Limitation | The files of a maintenance document (an old kind; no page makes or shows one) opened for every signed-in user | They are closed: no model says who may open them | /Files/Download, /Files/Preview |
| LO3 | Improvement | A first start on an empty database went on after a problem, with a part of the system missing | It stops and names every problem; the next start tries again. An update goes on as before | Start |
| LO4 | Improvement | An installation that changed one part of a model (its fields, storage or settings) got nothing new of that model with an update | It gets what the product adds (a new section, property or field). What it changed or removed stays its own; access rules it changed stay whole. If the result is not valid, its version stays as it was | Every customised model, module, screen and flow; first of all part catalogue approvals and the files of documents |
| LO5 | Limitation | A step whose responsible persons were limited to a kind of scope the system did not know was open to every candidate | Nobody passes, and the reason is told | Approvals: who may take a step |

## Open points the owner approved (SCRUM-1416)

| ID | Kind | Before | Now | Where |
|---|---|---|---|---|
| OP1 | Improvement | A manager with only the role Services.Requester had to approve a request but could not open it: the role sees only its own requests | The person who must decide now also sees and opens the request, as long as that step is open. After the decision the request is closed for this person again | Vehicle request, taxi request, travel cost claim |
| OP2 | Improvement | A Persian PDF was drawn with Arial of the server; a server without Arial took any other font | It is drawn with Vazirmatn, which is part of the program. English PDFs stay with Arial | Every PDF in Persian |
| OP3 | Improvement | Old rows of the audit log held password hashes, sign-in tokens and the encrypted password of a storage provider (OD10) | They say that the value changed, by whom and when, without the value. The upgrade does it once and cannot be undone; a backup made before still holds the values | Administration, audit log |

## Faults found by the audit (SCRUM-1417)

| ID | Kind | Before | Now | Where |
|---|---|---|---|---|
| AF1 | Improvement | Contracts, material requisitions and demands had moved into the module of supply, which ships switched off, so their data was not read | Supply is on. The part that was hidden before (supplier evaluation, awards, guarantees, annual plan) stays hidden, as the module Sourcing | Contracts, requisitions, demands |
| AF2 | Limitation | An installation that had switched supply on had both parts | It switches the module Sourcing on once | Module page |
| AF3 | Improvement | A module that was switched off kept the pages whose name did not start with the name of the module | All its pages, forms and menu entries are hidden | Module page, menu |
| AF4 | Improvement | A person whose account was switched off went on working until signing out | The person is signed out at the next check (about a minute) | Users |
| AF5 | Limitation | A file that belongs to no known record opened for every signed-in user | It is closed. Files of a VDR comment or submission need the right to see VDR or engineering, intake files the right to review them (or to have uploaded them) | /Files/Download, /Files/Preview |
| AF6 | Limitation | 15 lists and totals (documents, work and failures of an equipment, actions of a meeting, totals of letters) could be read without a right | They ask the right of their module, or follow the access to the records | Equipment, meetings, correspondence reports |
| AF7 | Improvement | "Forgot password" said that an administrator was told, and nobody was | The administrators get a notification and the request stands in the security events; at most one an hour for an account | Sign-in |
| AF8 | Improvement | The error page needed the database | It is shown also when the database is away. It has no side menu | Errors |
| AF9 | Improvement | The task inbox read the oldest 200 records and left out those the person may not decide, so newer tasks were missing | It reads on until 200 tasks of the person are found, own and newest first | My Work |
| AF10 | Improvement | A condition that could not be worked out left out a step, an effect or a notification without a word | The action is refused with a message and nothing is saved; reminders and personal rules leave out only that one. It is in the log | Actions, flows, reminders |
| AF11 | Improvement | The colour of a badge was guessed from words: "Inactive" was green | The colour comes from the definition; a value without one is grey | Lists |
| AF12 | Improvement | The limits of the deal levels were fixed, and the page of the levels changed nothing | The level and the sealed opening follow the page. A stored route changes when it is saved again | Sourcing, purchase routes |
| AF13 | Improvement | Only the system administrator could put a work order on hold | The head of a maintenance discipline can. In an existing database tick Hold once for this role | Work orders, role permissions |
| AF14 | Improvement | Three rights of approval in knowledge and strategy could be given and taken and changed nothing | A step asks the right and the role: taking the right away stops the approval | Knowledge, strategy |
| AF15 | Improvement | A refused RCM decision always named the status DRAFT | It names the real status | RCM |
| AF16 | Limitation | The pages of the storage providers and routes looked as if uploads used them | They say that uploads do not use them yet (SCRUM-1421) | Storage |

## New fields and changed types in the model editor (SCRUM-1418)

| ID | Kind | Before | Now | Where |
|---|---|---|---|---|
| FT1 | Improvement | A model over an old table could not get a new field without a new version of the program | It can: the field gets a column of its own beside the old ones, at publish | Model designer |
| FT2 | Improvement | The type of a published field could not change | It can, after one question: take over the values that fit, or start empty. The old values are kept in both cases | Model designer, form of a field |
| FT3 | Improvement | A shorter size of a published field was saved, but the database kept the old size without a question | The same question is asked, and the size changes | Model designer, form of a field |
| FT4 | Improvement | The check of a change set said nothing about the values of a changed field | It says in plain words what becomes of them | Change sets |
| FT5 | Improvement | The undo of a change set left a changed column as it was | The type changes back; what was entered since is kept, and what did not fit comes back | Change sets |
| FT6 | Limitation | - | Where the database login may not alter an old table, a new field stays empty and takes no value until an administrator grants the right; the check says which | Models over old tables |

## One page for a module and its models (SCRUM-1536)

| ID | Kind | Before | Now | Where |
|---|---|---|---|---|
| OP1 | Improvement | A module, its models, their workflows, choices and effects were edited on six pages | One page: the modules and models beside, the chosen model with all its tabs in the middle, every form in a panel | Definition studio, Modules and models |
| OP2 | Improvement | A model and its workflow were published and undone apart | Publish and Undo take both; the summary tells the changes of both | Bar over a model |
| OP3 | Improvement | Nothing showed which models had unpublished changes | A dot in the tree | Tree beside a module |
| OP4 | Improvement | The choices of a field stood on a page of their own | They are rows in the form of the field, with arrows for their order. A choice that is no longer offered is named under them; a row with its short name offers it again | Form of a field |
| OP5 | Improvement | The name of a model stayed as it was made, and its place in the menu was changed in the general editor | Tab Name and menu. The name counts at once, the place with the next publish | Definition studio, a model |
| OP6 | Improvement | The rights of a model showed those of the whole module | Only those of the model; those of the module stand in the module, tab Access | Definition studio, a model, Rules and access |
| OP7 | Limitation | A bookmark of an old designer page opened it | The old addresses are gone; the menu leads to the new page | Bookmarks |

## Graphical editor of a workflow and a model (SCRUM-1419)

| ID | Kind | Before | Now | Where |
|---|---|---|---|---|
| GE1 | Improvement | The workflow designer was two tables of statuses and transitions | It is the picture of the flow: a click on a status or step opens its form beside it, "+" adds the next status with its step | Definitions, module, model, Workflow |
| GE2 | Improvement | The model designer showed the fields only as a table; lists and forms were changed as parts of the definition | Tabs for fields, list, form, workflow, rules and access; cards are dragged or moved with arrows | Definitions, module, model |
| GE3 | Improvement | Publishing happened at once | A form first says in sentences what changes; after it a link leads to the page of the users | Every designer page |
| GE4 | Improvement | A saved step of a draft could not be taken back | "Undo" takes the last save back, up to 30. After a restart of the program there is nothing to undo | Every designer page |
| GE5 | Improvement | A condition of a step was written as an expression | It is rows of field, comparison and value; a condition that rows cannot say stays text under Advanced | Form of a step |
| GE6 | Limitation | Statuses and transitions were rows that could be moved up and down | The picture works out its own order. All parts are still under Advanced | Workflow |
| GE7 | Limitation | - | The colour of a status shows in the pictures of the flow, not in the lists of the users | Form of a status |
| GE8 | Improvement | With drafts of two models open, neither could be published alone | One is published alone and the others stay drafts. When it needs another draft, the message says so | Every designer page |
| GE9 | Improvement | The lists and forms of about 45 ERP pages (contracts, work orders, equipment, store requisitions and others) stood on pages of their own, and the designer did not change them | They stand in their model: the tabs List and Form change them, also beside a filter or tiles. Address, look and rights are the same | Model designer, List and Form |
| GE10 | Limitation | - | A new field cannot be added in the tab Form to a form that does not save by itself what it shows: it writes a record of another model, or it runs steps of its own (156 of the 319 ERP forms, mostly decisions such as approve, issue or select the winner). The designer says so; the general editor changes the form and its steps | Model designer, Form |
| GE11 | Improvement | The tab List did not say which page the users see | A link opens the page of the chosen list | Model designer, List |
| GE12 | Improvement | These ERP pages belonged to no module, so they stayed in the menu when their module was switched off | They go with their module. As delivered, the menu is the same | Modules, side menu |
| GE13 | Improvement | The code field of the forms of departments, disciplines, maintenance groups, material categories, storage locations, units and warehouses could not be changed in the designer, and an update stopped when a form had a field of the same name | It is changed like every other field, and an update never stops for it. The list of such conflicts on Database Update is gone | Model designer, Form; Database Update |
| GE14 | Improvement | The columns and buttons of a table inside a page (for example the tasks of a work order) were changed only in the page, in the general editor | They are changed in the tab List of the model whose rows the table shows, for 168 tables. The pages look the same | Model designer, List; the pages with several lists |
| GE15 | Improvement | The side menu showed lists such as Departments, Organization chart and Contract Approval Authority to users who can see no row of them | An entry shows only when something on its page is open to the user | Side menu, with a user without administrator role |
| GE16 | Improvement | The table "Recurring NCR patterns" on the page AI Insights stayed empty with an error, because its filter counts 180 days back from today | A filter understands a day counted from today, so the table loads | AI Insights |

## Lists and limits edited in the model (SCRUM-1420)

| ID | Kind | Before | Now | Where |
|---|---|---|---|---|
| EM1 | Improvement | Scores, weights, days and hours were fixed in the definitions | Eight pages under Administration, "Limits and weights", hold them. With the values as delivered every result is as before | Equipment, maintenance, organization, part catalogue, production, supply, vendor risk, work |
| EM2 | Improvement | The same list of choices stood in several forms and filters, in places with other words | A field has one list, in its model. A choice changed there changes everywhere | ERP forms and lists |
| EM3 | Improvement | The work order type was shown in English words on one Persian form | It is Persian there too (اصلاحی, پیشگیرانه, اضطراری, پیش‌بینانه) | Work orders |
| EM4 | Improvement | The filter of the part requests said "Add a part" and "Change a part" | It says "Add" and "Change", as the form does | Part catalogue |
| EM5 | Improvement | The class filter showed "A", "B", "C" | It shows the class with its meaning, such as "A - critical" | Criticality |
| EM6 | Improvement | The inspection category showed only its letter in some places | It shows letter and word, such as "H - Hold" | Inspection plans |
| EM7 | Improvement | The manufacturing mode had two wordings | It has one ("Process / Batch", «ترکیبی (Hybrid)») | Recipes |
| EM8 | Improvement | The form and the filter of the approved vendor list each knew one of two names of the catalyst discipline | Both offer both names, as rows may hold either | Approved vendor list |
| EM9 | Limitation | The skill level "Basic" was «پایه» on one form, and its empty choice was "-" | It is «مقدماتی» everywhere, and the empty choice is that of every other list | Required skills |
| EM10 | Improvement | The status filters of store requisitions, work requests and production orders had their own words | They show the statuses of the flow | Warehouse, work, production |
| EM11 | Limitation | The message about a low-value part wrote the limit as "250,000" | It writes "250000", the number of the settings page | Part catalogue |
| EM12 | Improvement | The section filter of the part requests found nothing for any section | It finds the requests of the section | Part catalogue |

## Services, productivity, surveys, maturity, indicators: screens in the model (SCRUM-1424)
| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| NA1 | Improvement | An administrator changed the list, the form and the details page of a model in three other definitions | They are parts of the model, under List, Form and Details; what a customer changed before is carried over | - |
| NA2 | Limitation | A changed screen kept its own definition | A screen changed by its own key stands as one document in the model: it works as changed, but its lines are not offered one by one in the designer | accept? |

## Knowledge, strategy and risk edited in the model (SCRUM-1425)

| ID | Kind | Before | Now | Where |
|---|---|---|---|---|
| NB1 | Improvement | 33 value lists of enterprise risk (17) and strategic management (16) had no page; only the delivered rows were there | A page "Value lists" in each module opens every list; the right that could change them before (configure risk, edit strategy) adds and changes values. A code may stand once in a list | Enterprise risk, Strategic management |
| NB2 | Improvement | - | A value can be switched off and on in its list; it is not deleted, and the code of a value that is in use must not be changed: rows keep the code | Value lists |
| NB3 | Improvement | The limits of priorities, matrix, highest achievement and audit results were fixed in formulas | One page of limits in each module holds them. With the values as delivered every result is as before; a new value counts from the next save of a record | Knowledge, Strategic management, Enterprise risk |
| NB4 | Improvement | The quarter of a measured value was typed as a number from 1 to 4 | It is chosen from the four quarters, in the form and in the filters of the scorecards | Strategic management, indicator values |
| NB5 | Improvement | The Persian words of a kind, source, speed, status or decision stood in formulas | They are the titles of the choices. A changed title is written to a record at its next save | Knowledge |

## Letters, documents, vendor documents and permits edited in the model (SCRUM-1426)

| ID | Kind | Before | Now | Where |
|---|---|---|---|---|
| NC1 | Improvement | The status, type and priority of a permit, the status and energy type of an isolation point, the status of a gas test, and the status, basis and severity of a conflict were English words on Persian pages | They are shown in the language of the reader; the words in the database stay as they are | Permits |
| NC2 | Improvement | The status filter of the permits had a list of its own, without "Revoked" | It shows the statuses of the flow, "Revoked" too | Permits |
| NC3 | Improvement | The permit types and energy types stood in the forms and again in the check behind them | They are choices of the model; a type added there is offered and accepted | Permits, isolation points |
| NC4 | Improvement | The checks of the execution gate and of the authority had English names on Persian pages, also in a refusal | They have Persian names there | Permits |
| NC5 | Improvement | Notes the flow writes itself ("the approval chain is complete", "returned for rework", "first record of the gas test") were Persian for everybody, "Emergency Override" English for everybody | They are written in the language of the user who takes the step; rows written before keep their text | Permits, gas tests, conflicts |
| NC6 | Improvement | "Calibration due soon" on the gas tests was fixed at 30 days | It is the number of the page "Asset settings", 30 as delivered | Gas tests |
| NC7 | Improvement | The type of a document, the reason and issue purpose of a revision, the status of a queued document, the priority and status of a technical query, and the status in the engineering report were English words on Persian pages | They are shown in the language of the reader; the words in the database stay as they are | Documents, technical queries, engineering report |
| NC8 | Improvement | Category, severity and action status of a comment on a document had English choices on the form and Persian words in the list | Both take the list of the comment model | Document comments |
| NC9 | Improvement | The reasons of a new revision were English on the Persian form | They are Persian there too | Document revisions |
| NC10 | Limitation | "For Approval", "For Construction", "For Information" and "For Review" had "(legacy)" on the forms and not in the lists; the form of a document did not offer "For Review" | One list with "(legacy)" everywhere, offered on both forms | Issue purpose of documents and transmittals |
| NC11 | Improvement | The letter of a rejected document, the subject of an issue letter and the note of a client response were Persian for everybody | They are written in the language of the user who takes the step; letters written before keep their text | Documents |
| NC12 | Improvement | The Excel files of the documents and of the document register had English headings and status words for a Persian user | Headings, type, status and issue purpose are Persian for a Persian user; a program that reads the English headings adds `culture=en` to the address | Document exports |
| NC13 | Improvement | The letter made with a review result of a vendor document had an English subject, a Persian text and English result words | Subject, text and result are in the language of the user who takes the step; letters written before keep their text | Vendor documents |
| NC14 | Improvement | The deadlines of 10 and 15 working days stood inside the queries of the vendor documents | They stand in "Vendor document settings" with the same values | Vendor documents |
| NC15 | Improvement | The choices of the action status of a comment were English code words on both interfaces, and two comment categories had other Persian words on the form than in the list | The form takes the list of the comment model | Vendor document comments |
| NC16 | Improvement | The type, status, priority and confidentiality of a letter had different Persian words on the filters, the forms, the template list, the rules and the dashboard, and were English in some lists, on the top of a letter and in the Excel and CSV files | One list of names in the letter model, used everywhere: priority is کم، عادی، زیاد، فوری, confidentiality ends with محدود and بسیار محرمانه | Letters, letters of a document and of a vendor document |
| NC17 | Improvement | The status filter of the letters offered 8 statuses | It offers every status of the flow; saved views, links and old addresses with the old words still work | Letters |
| NC18 | Improvement | The history of a letter, its audit list and the roles, referral, approval and review states were English sentences and words on Persian pages | They are in the language of the reader | Letter details, letter history |
| NC19 | Improvement | The compliance file and the letter files had English headings and words for a Persian user | Headings and words are Persian for a Persian user; a program that reads the English headings adds `culture=en` to the address | Letter exports, compliance file |
| NC20 | Improvement | Most notices and reminders of a letter were English for a Persian user, and the notice of a referral was Persian for an English user | Both languages have their own text | Notices and reminders of letters |
| NC21 | Improvement | The note of an answered referral and the name of the person of an automatic rule had Persian words for everybody | They are written in the language of the user who takes the step; older notes keep their text | Letters, cartable rules |
| NC22 | Improvement | The limits of letters and of the cartable (80 characters of a subject, 500 recipients, the note from 50 recipients, 50 groups, 30 rules, 180 days, 200 reminders) stood inside the rules | They stand in "Correspondence settings" with the same values, and the refusal names the present limit | Correspondence |
| NC23 | Improvement | The colours on the top of a transmittal and of a vendor document followed the English word, so a Persian page had no colour | The colour follows the stored status in both languages | Transmittals, vendor documents |
| NC24 | Improvement | The priority, confidentiality and party type choices of the incoming letter form of the document control centre and the action status of the document intelligence review were English on the Persian form | They are Persian there | Document control centre, document intelligence review |
| NC25 | Improvement | The 28 days of a data book index, the weights of the health score and the limits of the quality list stood inside the queries | They stand in "Engineering document settings" with the same values | Data books, engineering dashboard |
| NC26 | Improvement | The example text of a field on a vendor document form carried a company code and was English on the Persian form | It names departments, in both languages | Vendor documents |

## Changes, tasks, meetings, AI and reliability edited in the model (SCRUM-1427)

| ID | Kind | Before | Now | Where |
|---|---|---|---|---|
| ND1 | Improvement | The status filter of the change requests offered 4 of the 9 statuses, and the risk filter had English words on the Persian page | It offers every status of the flow, and the risk levels of the model in the language of the reader | Management of change |
| ND2 | Improvement | Priority of a task, role of a member, type of a link, category of a status and status of a meeting stood in every form, list and check | They are choices of the models; one added there is offered and accepted everywhere | Tasks, meetings |
| ND3 | Improvement | The status of a meeting, and the priority and status of its action items, were English code words ("Scheduled", "in-progress") on both interfaces; "Related" of a task said "Meeting #3" or "Letter #3" on the Persian page | They are shown in the language of the reader; the words in the database stay as they are | Meetings, meeting details, my tasks, follow-up, task details |
| ND4 | Improvement | The AI status of a file, the stage and target module of a received file, the review status and confidence level of a classification, a tag or a specification, and the match of an extracted row were English code words on both interfaces; so was the filter of the OCR queue | They are choices of the AI models and are shown in the language of the reader; the words in the database stay as they are | OCR queue, table extraction, AI extraction review, document intake, document intelligence review, files of a document, routing rules |
| ND5 | Improvement | The weights of the estimated confidence of an AI reading stood inside the queries | They stand in "AI settings" with the same values, and so do the weights of the document search | AI search, AI extraction, table extraction, document intake |
| ND6 | Improvement | Status of a finding, of an assessment, of an FMEA, an RCM and its decisions, of an AI insight and of an RCM recommendation, the kind of a monitored variable, the evaluation of a reading, the source of a reading, the kind of an evidence and the reason of a recommendation were code words (Draft, UNDER_REVIEW, RepeatFailure) on both interfaces | They are choices of the reliability models or statuses of their flows, shown in the language of the reader; the words in the database stay as they are | Findings, criticality assessments, condition monitoring, CBM dashboard, trend, AI insights, RCM feedback, RCM/FMEA of a class |
| ND7 | Improvement | The sentences of the Weibull fit, the simulation, the predictive models and the compliance of preventive work stood in one language only | They are shown in Persian and English | RAM and Weibull, simulation, maintenance intelligence, predictive maintenance, reliability dashboard |
| ND8 | Improvement | The evidence of a new RCM recommendation was always written in English | It is written in the language of the user who generates it; evidence written before stays as it is | RCM feedback |
| ND9 | Improvement | The form of a new monitoring point offered "Level", which the save always refused, and did not offer six kinds the save accepts (voltage, lubrication, oil analysis, thermography, acoustic, process deviation) | The form offers exactly the kinds the save accepts | New monitoring point |
| ND10 | Improvement | The limits of the reliability analysis (criticality class from 4 and 3, Weibull 5, 4 and 7, window of 90 days, trend of 10 %, repeat failures 2 and 3, downtime of 24 h and others) stood inside the queries | They stand in "Reliability settings" with the same values | Criticality assessments, reliability analysis, maintenance intelligence, RAM and Weibull, RCM feedback, CBM dashboard |
| ND11 | Improvement | The reason why a document was found stood in English on the Persian interface | It is shown in the language of the reader | AI search |
| ND12 | Improvement | The relationship column, the note "probable" of a requisition, the reason of a suggested link and the note of a link found by AI stood in one language only | They are shown in the language of the reader | Relationship explorer, equipment passport, bulk confirmation of links |
| ND13 | Improvement | A new choice of a number field (the quarter of a measurement, the importance of a critical item) could not be saved from the designer | The option dialog asks for the number a record keeps; after publishing that number is fixed | Designer: choices of a field |

## Shorter definitions (SCRUM-1438, 1443, 1444, 1445, 1446)

| ID | Kind | Before | Now | Where |
|---|---|---|---|---|
| NS1 | Improvement | A customer who renamed a screen or a model had to rename its page too when both had the same title | The page follows the new name; a page with a title of its own keeps it | Pages of a renamed screen or model |
| NS2 | Improvement | A list column of a stored definition without a heading, whose key is a standard name (status, date, notes and others), showed the key | It shows the standard text in the language of the reader | Lists changed in the database |
| NS3 | Improvement | A customer who changed a default of a component (for example the rows on a page) saw it only on pages that left the value out, and most product pages wrote it | Product pages follow the changed default too | Lists, forms and other components with a changed default |
| NS4 | Improvement | A stored data source that is no JSON object stopped the page with an error | The page says that it was not found | Data sources changed in the database |
| NS5 | Improvement | A flow changed in the database stopped the start of a new version that also changed that flow | The change stays, and the new version of the product is kept beside it | Product update |

## Platform services (SCRUM-1451)

| ID | Kind | Before | Now | Where |
|---|---|---|---|---|
| PL1 | Improvement | Refusals of rights, storage, account recovery and the database update stood in one language only | They are shown in the language of the reader. The reason kept in the authorization log is in the language of the person who was refused | Refusal messages, authorization log |
| PL2 | Improvement | A new user whose roles could not be saved was undone step by step, and a break in between could leave an employee without an account | Employee, account and roles are saved together or not at all | Users |
| PL3 | Improvement | Some Persian messages used English words | They are Persian | Storage and emergency access messages |
| PL4 | Improvement | The largest user export (20,000 rows) was fixed in the program | It is the setting `Users:MaxExportRows`, with the same value | Users, export |

## Short forms of the definitions (SCRUM-1453, 1454, 1462)

| ID | Kind | Before | Now | Where |
|---|---|---|---|---|
| SF1 | Improvement | A failed row of an import named the key of the column, and some reasons stood in one language | It names the title of the field, and every reason is in the language of the reader | Imports from a workbook |
| SF2 | Improvement | "Now" in a filter was the local time, also for a column that keeps world time, so such a list was hours off | It is the time of the column's own kind | Lists filtered by the present moment |
| SF3 | Improvement | A side step that failed (a notification, a log line) left no trace | It is written to the log of the program; the user's action goes on as before | Steps that run after a save |
| SF4 | Improvement | A few edit dialogs showed the number of the record as a field | The number travels hidden | Edit dialogs opened from a list |

## Non-ERP definitions in their models (SCRUM-1460)

| ID | Kind | Before | Now | Where |
|---|---|---|---|---|
| NM1 | Improvement | A value of a value list could not be switched off | Each of the 33 value lists has a button that switches a value off and on | Value lists of risk and of strategy |
| NM2 | Improvement | About 60 column names, buttons and messages were English on the Persian interface | They are Persian | Permits, vendor documents, RCM and FMEA, reliability |
| NM3 | Improvement | The incoming letter form offered the sender types Authority and Other, which the save always refused | It offers the types the save accepts | Register an incoming letter |
| NM4 | Improvement | Asking the vendor to answer a comment wrote a status word the field does not know, so the status stayed without a name | It writes the known status "Vendor response pending" | Comments of a document |
| NM5 | Improvement | The hard and soft copies of a data book stood in one English sentence | They are three fields with a name in both languages | Data book |
| NM6 | Improvement | The note of a frozen revision, the note of a new revision and the note of a checked reading were English | They are in the language of the user; notes written before stay as they are | Document, reading of a monitoring point |
| NM7 | Improvement | The weights of the discipline risk and of the search, the number of worst equipment and the size of a simulation, the autosave minutes stood inside the queries | They stand in the settings of their module with the same values | Settings of documents, AI, reliability and correspondence |
| NM8 | Improvement | The status filter of the criticality assessments used the old upper-case word | It uses the status of the flow; an address saved with the old word shows no rows | Criticality assessments |
| NM9 | Improvement | The answer of a discipline to a referral was an English word | It is a choice with a name in both languages | Referrals of a document |
| NM10 | Improvement | The relationship explorer had status words of its own; for a contract the words UnderReview, Signed and Terminated were English on the Persian interface | It shows the words of the status itself, as on the page of the record. On the Persian interface an effective contract is "اثربخش" (before "مؤثر"), an approved one "تأییدشده" (before "تاییدشده"), an old row with the word Active "فعال (ردیف‌های قدیمی)", a closed inspection plan "بسته" (before "بسته‌شده") | Relationship explorer |
| NM11 | Improvement | In the delays of the AI insights a missing discipline or vendor was "نامشخص" also on the English interface | It is "Unknown" on the English interface | AI insights |
| NM12 | Improvement | The menu line and the breadcrumb of the vendor documents said "VDR" in the definition and got their Persian words only in the finished page | The definition has the same Persian words; the user sees no difference | Vendor documents, reports |

## ERP definitions to 100 (SCRUM-1459)

| ID | Kind | Before | Now | Where |
|---|---|---|---|---|
| ET1 | Improvement | Some statuses, steps and headings of the ERP pages were English words also for a Persian reader (Under Technical Review, Signed, Blocked, Rework, As found and others) | A Persian reader sees the Persian word; the stored values and the English texts are the same. Words that were shown in Persian before keep the same Persian word | Requisitions, purchase orders, contracts, store requisitions, receipts, production batches, NCR, calibration |
| ET2 | Improvement | Two forms refused a skill or a qualification that exists already with two different sentences | Both say the same sentence | Skills, qualifications |
| ET3 | Improvement | A new title of a status or a choice, saved in the definition, did not reach the lists that repeated the names by hand | Lists, details and reports show the title of the flow or the field, so one change reaches all of them | Requisitions, purchase orders, contracts, receipts, store requisitions, production orders and batches, strategies, part catalogue report, relationship explorer |
| ET4 | Improvement | The same status had two Persian words: one in the list, one in its flow (for example a closed receipt, a contract under review) | The word of the list stands everywhere. The part catalogue list takes the words of its report for "In approval" and "Organization resolution required"; the tender report takes those of the contract list; the relationship explorer shows "Under review" for "UnderReview" | The same lists, the steps and the history of a record |
| ET5 | Improvement | The choices of some fields were English codes in the forms and filters, also for a Persian reader: strategy (type, consequence, task, interval, source, trigger), plan (trigger, meter), alarm, calibration, asset status, risk level, cause and effect, findings of a discipline, attachments of a part request | A Persian reader sees Persian words; a strategy shows the same words as its page in both languages; the stored values are the same | Maintenance strategies and plans, assets, instruments, work orders, part catalogue |
| ET6 | Improvement | The page Supply dashboard opened empty | It shows its eight figures and two tables (SCRUM-1465) | Procurement, Dashboard |
| ET7 | Improvement | The history of a work order used other words than its page: "واگذارشده" for assigned, "معلق" (OnHold) for on hold | The history shows the words of the page: "تخصیص‌یافته" and "متوقف" (On hold); the names stand once, on the field of the status | Work order, status history |
| ET8 | Improvement | The factors that shorten or lengthen the interval of a plan by criticality (A 0.5, C 1.5) were fixed | They are two fields of the maintenance settings, with the same values until someone changes them | Settings, maintenance; new maintenance plan |
| ET9 | Improvement | "Closed within 14 days (%)" of the NCR indicators had the 14 days fixed | The days are a field of the new quality settings (14 until someone changes it); the column is called "Closed on time (%)" | Settings, quality; quality indicators |
| ET10 | Improvement | The findings of the organization check, the reasons in class coverage and in CMMS readiness, and where an offered activity comes from were English sentences also for a Persian reader | Both languages; the English sentences are the same | Organization issues; class coverage; CMMS readiness; equipment passport |
| ET11 | Improvement | The balance note of a production run was only Persian; the state of a certificate, the type of a demand source and the headings of the classification breakdown were only English | Both languages | Production run; employee details; replenishment details; classification dashboard |
| ET12 | Improvement | The status filter of the work order lists offered 5 statuses, the maintenance calendar 6 and the CMMS report code words such as InProgress in both languages | Every filter offers all statuses of a work order, with the words of its page in both languages | Work orders; My work orders; Maintenance calendar; CMMS report |
| ET13 | Improvement | The priority filter of the CMMS report offered "Normal", which no work order gets, and not Medium | Low, Medium, High and Critical, as on the work order | CMMS report |
| ET14 | Improvement | The words "Downtime" and "Root Cause" in the failure analysis were English for a Persian reader | Both languages | Work order details, failure analysis |
| ET15 | Improvement | The type filter of the stock ledger could not find transfers in, transfers out and acceptances | Ten types, these three included; "Reservation release" in place of "ReservationRelease" | Stock ledger |
| ET16 | Improvement | The target type of a barcode, the kind, scope type and selection of a responsibility, the classification of a production output and the decision on a procurement package were typed; the form named or accepted only certain words | They are chosen from a list of the same words | Generate a barcode; Part catalogue administration, responsibility; Record an output; Approve a procurement package |
| ET17 | Improvement | The refusals of a contract review and of a contract revision that is already decided showed the stored word | They show its title in the language of the reader | Contract details, reviews and revisions |
| ET18 | Improvement | The part "Crew" of a work order had its English name in Persian too, in the page and in a refusal | In Persian it is "گروه کاری" | Work order details; a refusal to change the crew |
| ET19 | Improvement | Eleven read-only pages of master data and the list "Organization readiness" opened only by typing their address | They are gone. The lists and edit forms of the same data show every field; the readiness figures stay on "Organization issues" | Departments, maintenance groups, material categories, qualifications, skills, spare parts, storage locations, units, warehouses, purchase order limits, contract approval rules; Organization issues |
| ET20 | Improvement | The history of a part catalogue request showed the new status as a code word ("InApproval") in both languages | It shows the name of the status in the language of the reader; a word that is no status is shown as it is | Part catalogue request, history |

## One word for a field, no record number (SCRUM-1494)

| ID | Kind | Before | Now | Where |
|---|---|---|---|---|
| EF1 | Improvement | 176 forms showed the number of the record (and often of its parent) as a box one could change | The form carries the number itself; nobody sees or types it. Opened without a record such a form is refused, as before with an empty box | The forms in the first list below |
| EF2 | Improvement | "Set the priority of a condition" asked for the number of the record | The condition is chosen by its name | Maintenance master data, condition to priority |
| EF3 | Improvement | The same field had two Persian words (sometimes also two English ones) on two pages | Every page says the word of the field | The second list below |
| EF4 | Improvement | The files of tenders, bids, vendors, purchase orders and the other sixteen procurement models were exported with the name "core-…", and the module "Procurement" could be switched off without closing them | The name is "supply-…"; the switch of the module closes them too | Export of these lists; Settings, modules |
| EF5 | Limitation | The derived read page of seven models showed a field no form fills: inspection notes of a package, date of a negotiation, photo path of an employee, work order of a downtime, reorder quantity of a stock, single row key of the part catalogue settings, serialized and batch controlled of a material item | The field is gone from the page; the column and its data stay in the database | Read pages the engine derives for these seven models |

Forms without the record number:

- assets: `efla-commit`, `efla-discard`, `efla-reject`, `equipment`, `equipment-assign-foundation`, `instrument-add-calibration`, `instrument-add-cause-effect`, `instrument-assign-control-loop`, `mmd-toggle-equipment-class-active`
- barcode: `barcode-disable`, `barcode-print`, `barcode-replace`, `barcode-revoke`
- maintenance: `mmd-toggle-certification-active`, `mmd-toggle-condition-priority-mapping-active`, `mmd-toggle-evaluation-limit-active`, `mmd-toggle-evaluation-profile-active`, `mmd-toggle-failure-mode-active`, `mmd-toggle-maintenance-activity-active`, `mmd-toggle-maintenance-strategy-type-active`, `mmd-toggle-maintenance-type-active`, `mmd-toggle-p-m-template-active`, `mmd-toggle-qualification-active`, `mmd-toggle-skill-active`, `mmd-toggle-standard-reference-active`, `strategy-activate`, `strategy-override-request`, `strategy-retire`, `strategy-review-approve`, `strategy-review-reject`
- organization: `crew-remove-member`, `employee-position`, `mmd-toggle-group-active`, `organization-import-commit`, `organization-import-discard`, `team-member-move`, `team-node-move`, `team-position-assign`, `team-position-create`, `team-position-move`, `team-position-move-employee`, `team-position-update`, `team-sub-create`
- part-catalogue: `pc-admin-remove-commodity-responsible`, `pc-request-add-note`, `pc-request-execute`, `pc-request-retry-routing`
- production: `production-batch-block`, `production-batch-reject`, `production-batch-release`, `production-batch-submit-qc`, `production-batch-unblock`, `production-order-cancel`, `production-order-close`, `production-order-complete`, `production-order-hold`, `production-order-plan`, `production-order-release`, `production-order-resume`, `production-run-cancel`, `production-run-complete`, `production-run-create`, `production-run-hold`, `production-run-pause`, `production-run-post-input`, `production-run-post-output`, `production-run-record-input`, `production-run-record-loss`, `production-run-record-output`, `production-run-resume`, `production-run-start`
- quality: `qc-itp-approve`, `qc-itp-perform-inspection`, `qc-ncr-approve`, `qc-ncr-close`, `qc-ncr-disposition`
- supply: `avl-import-commit`, `avl-import-discard`, `contract-approve`, `contract-approve-revision`, `contract-complete`, `contract-mark-effective`, `contract-record-discipline-review`, `contract-reject`, `contract-schedule-kickoff`, `contract-sign`, `contract-submit-for-review`, `contract-terminate`, `mr-add-quotation`, `mr-change-status`, `mr-update-quotation`, `po-add-lines`, `po-approve`, `po-issue`, `po-reject`, `po-remove-line`, `po-route`, `po-submit`, `po-update-line`, `pre-procurement-accept`, `pre-procurement-convert-existing`, `pre-procurement-convert-new`, `pre-procurement-dismiss`, `procurement-package-add-communication`, `procurement-package-advance`, `procurement-package-approve`, `procurement-package-closeout`, `procurement-package-communication-status`, `procurement-package-link-mr`, `procurement-package-respond`, `tender-approve-negotiation`, `tender-close-bidding`, `tender-create`, `tender-create-contract`, `tender-open-for-bidding`, `tender-raise-clarification`, `tender-record-evaluation`, `tender-request-negotiation`, `tender-respond-clarification`, `tender-select-winner`, `tender-send-invitations`, `vendor-qualification`, `vendor-recalculate-risk`
- warehouse: `irn-add-line`, `irn-approve`, `irn-cancel`, `irn-decide-rejection`, `irn-disposition`, `irn-disposition-line`, `irn-disposition-lines`, `irn-receive-from-po`, `irn-resolve-hold`, `irn-submit`, `mrs-import-commit`, `mrs-import-discard`, `mrs-import-reject`, `po-release-inspection`, `pre-procurement-send-recommendation`, `replenishment-dismiss`, `replenishment-reopen`, `store-requisition-advance`, `store-requisition-cancel`, `store-requisition-close-short`, `store-requisition-issue-all`, `store-requisition-issue-line`, `store-requisition-reject`, `store-requisition-set-approved`, `warehouse-intake-source-all`, `warehouse-intake-source-line`
- work: `instrument-generate-calibration-work-order`, `job-plan`, `maintenance-plan-generate-wo`, `maintenance-plan-record-meter`, `shift-handover-acknowledge`, `shift-handover-complete`, `shift-handover-prepare`, `work-order-assign-executor`, `work-order-complete`, `work-order-create-crew`, `work-order-legacy-assign`, `work-order-release`, `work-order-remove-required-material`, `work-order-remove-required-skill`, `work-order-reopen`, `work-order-request-materials`, `work-order-request-review`, `work-order-return-spare-usage`, `work-order-set-planning`, `work-order-set-schedule`, `work-order-set-supply-code`, `work-order-workflow-action`, `work-order-workflow-reason`, `work-request-cancel`, `work-request-convert`, `work-request-reject`, `work-request-workflow-action`

Words that changed (page or form: before → now):

- `avl`: "گروه تجهیز / کالا" → "نام گروه تجهیز / کالا"; "شرکت / سازنده" → "نام شرکت / سازنده"
- `avl-entry`: "وضعیت تطبیق" → "وضعیت تطبیق با فروشندگان"
- `barcodes`: "نوع" → "نوع بارکد"; "شناسه" → "شناسه‌ی هدف"; "چاپ" → "تعداد چاپ"
- `contract-approval-authority`: "از مبلغ" → "از ارزش"; "تا مبلغ" → "تا ارزش"
- `contract-approval-authority`: "از مبلغ" → "از ارزش"; "تا مبلغ" → "تا ارزش"
- `contract-details`: "محدوده" → "شرح کار"; "صدور" → "تاریخ صدور"; "شروع مؤثر" → "شروع اثر"
- `contract-request-revision`: "مبلغ جدید" → "ارزش جدید"
- `contracts`: "شماره قرارداد" → "شماره‌ی قرارداد"
- `employee-certification-add`: "شماره گواهی" → "شماره گواهینامه"
- `employee-skill-add`: "سطح تسلط" → "سطح"
- `equipment-criticality-assess`: "کلاس بحرانی‌بودن" → "کلاس بحرانیت"
- `functional-location`: "واحد" → "کارخانه"
- `functional-locations`: "واحد" → "کارخانه"
- `instrument-edit`: "ارتباط" → "پروتکل ارتباطی"; "اقدام خرابی" → "وضعیت Fail-Safe"; "کانال کارت IO" / "IO card channel" → "کارت / کانال IO" / "IO card / channel"
- `instrument-passport`: "ارتباط" → "پروتکل ارتباطی"; "اتصال فرآیندی" → "اتصال فرآیند"; "عملکرد در خرابی" → "وضعیت Fail-Safe"; "جعبه تقسیم" → "جانکشن باکس"; "تابلو مارشالینگ" → "کابینت مارشالینگ"; "کارت / کانال I/O" / "I/O card / channel" → "کارت / کانال IO" / "IO card / channel"; "تابلو سیستم" → "کابینت سیستم"
- `inventory`: "موجودی" → "موجود"; "نقطه سفارش" → "نقطه‌ی سفارش"
- `job-plan-details`: "نیازمند مجوز" → "نیازمند مجوز کار"; "ساعت" → "ساعت برنامه‌ریزی‌شده"
- `maintenance-groups`: "توضیحات" → "شرح"
- `material-item`: "فروشنده" → "تأمین‌کننده"; "شماره قطعه‌ی سازنده" → "شماره‌ی قطعه‌ی سازنده"; "کالای انباری" → "قلم انباری"
- `material-item-details`: "شماره قطعه‌ی سازنده" → "شماره‌ی قطعه‌ی سازنده"; "کالای انباری" → "قلم انباری"; "نقطه سفارش" → "نقطه‌ی سفارش"
- `mmd-update-condition-priority-mapping`: "رکورد" / "Record" → "وضعیت" / "Condition"
- `mr-add-quotation`: "فروشنده" → "تأمین‌کننده"
- `mrs-import`: "شیت" → "برگه"
- `organization-issues`: "ارسال" → "ثبت"
- `pc-report`: "مرحله" → "گام"
- `pc-report-export`: "شماره قطعه‌ی سازنده" → "شماره قطعه سازنده"; "شماره قطعه‌ی تأمین‌کننده" → "شماره قطعه تأمین‌کننده"; "گروه کالایی" → "گروه کالا"
- `pc-request-details`: "FREE FORMAT TEXT" / "FREE FORMAT TEXT" → "شرح آزاد" / "Free format text"; "خانواده‌ی محصول" → "خانواده محصول"; "نوع تعیین" → "تعیین نوع"; "شماره سند" / "Document no" → "شماره مدرک" / "Document no."; "مقدار صادره" → "مقدار صادرشده"; "درجه‌ی موجودی" → "درجه موجودی"; "تعداد نصب" → "تعداد نصب‌شده"; "اندازه" → "حجم"
- `procurement-package-details`: "تاریخ" → "تاریخ انتخاب برنده"; "فروشنده" → "تأمین‌کننده"; "تاریخ" → "تاریخ ثبت"
- `production-batch-details`: "ماده" → "متریال / محصول"; "تولید" → "تاریخ تولید"
- `production-dashboard`: "تولید" → "تاریخ تولید"
- `production-order-create`: "مقدار برنامه‌ریزی‌شده" → "مقدار برنامه"
- `production-order-details`: "ماده" → "متریال / محصول"
- `production-recipe-add-item`: "شناسه فرمول" → "فرمول"
- `purchase-order-details`: "ارسال" → "زمان ارسال"; "تأیید" → "زمان تأیید"
- `qc`: "ثبت" → "تاریخ ثبت"; "بسته‌شدن" → "تاریخ بستن"
- `qc-itp-add-line-item`: "دسته بازرسی" → "نوع بازرسی"
- `qc-itp-details`: "تأیید" → "تاریخ تأیید"; "اعلان" → "تاریخ اعلان"
- `qc-itp-perform-inspection`: "توضیحات" → "شرح"
- `qc-ncr-details`: "ثبت" → "تاریخ ثبت"; "تعیین تکلیف" → "تاریخ تعیین تکلیف"; "بسته‌شدن" → "تاریخ بستن"
- `qc-ncrs`: "ثبت" → "تاریخ ثبت"; "بسته‌شدن" → "تاریخ بستن"
- `qualifications`: "توضیحات" → "شرح"
- `report-procurement`: "فروشنده" → "تأمین‌کننده"
- `skills`: "توضیحات" → "شرح"
- `spare-parts`: "نقطه‌ی سفارش مجدد" → "نقطه‌ی سفارش"
- `strategy`: "خرابی عملکردی" → "خرابی کارکردی"; "دیسیپلین مسئول" → "رشته‌ی مسئول"; "دوره" → "تناوب"; "فاصله پیش‌فرض (روز)" → "بازه‌ی پیش‌فرض (روز)"; "ساعت تخمینی" → "ساعت برآوردی"; "فاصله P-F (روز)" → "فاصله‌ی P-F (روز)"; "فاصله بازرسی (روز)" → "بازه‌ی بازرسی (روز)"
- `strategy-tag`: "وضعیت استثنا" / "Override Status" → "وضعیت بازه‌ی جایگزین" / "Override status"
- `team-position-assign`: "یادداشت" → "توضیحات"
- `team-position-move-employee`: "یادداشت" → "توضیحات"
- `tender-create`: "الزامات بازرگانی" → "الزامات تجاری"
- `tenders`: "انتشار" → "تاریخ انتشار"
- `vendor-details`: "ارزیابی ریسک" → "تاریخ ارزیابی ریسک"
- `work-order-add-labor`: "اضافه‌کار" → "ساعت اضافه‌کاری"
- `work-order-details`: "اضافه‌کار (ساعت)" / "Overtime Hours" → "ساعت اضافه‌کاری" / "Overtime hours"; "هزینه‌ی واحد" / "Unit Cost" → "هزینه واحد" / "Unit cost"; "هزینه‌ی کل" / "Total Cost" → "هزینه کل" / "Total cost"
- `work-order-legacy-assign`: "گروه کاری" → "تیم"
- `work-request-create`: "ساعت توقف" → "ساعت توقف گزارش‌شده"
- `work-request-details`: "توضیحات" → "شرح"

## Shorter definitions, group tasks (SCRUM-1468)

| ID | Kind | Before | Now | Where |
|---|---|---|---|---|
| NT1 | Improvement | "Archive" and "Restore" of tasks turned the state round: a task that was archived already came back when it was archived again, also from the bulk form of a list, where the choice "restore" was not read at all | The state asked for is set, one that is there already stays, and the bulk form does what its choice says | Page of a task, bulk forms of the task lists |
| NT2 | Improvement | A name left empty or too long gave one general sentence above the form of a space, a sprint, a status or a type, the same for both cases | The sentence stands at the field and says which of the two it is. Lengths and rules are the same | Forms of spaces, sprints, statuses and types |
| NT3 | Improvement | The rules "start before end" of a sprint, the category and the name of a status and the role of a member stood in each form | They stand once, in the model, so every way to save obeys them | Sprints, statuses, members |

## Fields without an effect, and a number that follows its setting (SCRUM-1468)

| ID | Kind | Before | Now | Where |
|---|---|---|---|---|
| NF1 | Improvement | The form of a routing rule asked for an "Order" that was never stored: a new rule gets the next number of its owner | The form does not ask for it. The numbers and the order of the list are the same | My cartable, routing rules, add or edit |
| NF2 | Improvement | The form "Confirm and route" of an incoming file asked for a category and an MR number that were never used | The form does not ask for them. What the AI read, the category and the MR number, still stands on the page of the file | Intake queue, a file, Confirm and route |
| NF3 | Improvement | The page of the AI insights said "at least 3 NCRs" also when the setting had another number | It says the number of the setting (in Persian too with the digits of the numbers in the table) | AI insights; AI settings, "Recurring NCR pattern from" |

## Lookups that name a model (SCRUM-1463, 1464)

| ID | Kind | Before | Now | Where |
|---|---|---|---|---|
| LM1 | Improvement | A link to a cause of a failure mode showed no name when the cause was switched off | It shows the name | Causes of failure modes |
| LM2 | Limitation | A list of all fields a table has could be shown through a lookup, also fields no model names | A lookup shows the fields of its model; stored definitions of a customer are read as before | Lookups changed in the database |
| LM3 | Limitation | Inputs no definition used could be written: sheet name as a value of an import, import without a review, a portrait PDF list, a phase known by the start of a stage name | They are gone; the check of a definition names them | Definitions changed in the database |

## Definitions of the basics, simple and easy to edit (SCRUM-1472)

| ID | Kind | Before | Now | Where |
|---|---|---|---|---|
| BS1 | Improvement | The choices of the project status, the type of a storage provider and the type of a help picture stood in their form | They stand on the field of the model and are edited there; the form offers the same choices, words and order | Projects, storage providers, help pictures |

## Editor: what is fixed (SCRUM-1456)

| ID | Kind | Before | Now | Where |
|---|---|---|---|---|
| EB1 | Improvement | The editor did not say which parts of a definition cannot be changed | They stand in their place, grey, with a lock and the reason in Persian or English, and have no edit link | Designers of models, flows, pages and modules, general editor of definitions |
| EB2 | Limitation | A change of such a part was saved in the draft and refused only at the check or the publish | It is refused when the draft is saved, with the same reason. A draft that has the fault already can still be saved with other changes | Every way to edit a definition, also JSON |
| EB3 | Improvement | The fields every record has (number, active, created, updated and others) were not shown | They stand in a closed group "Basic fields", only to read | Model designer, Fields |
| EB4 | Improvement | The type and the target of a field of a platform model could be chosen and were refused at the publish | They are shown and not changed; the texts and the size are changed as before | Field form of a platform model |
| EB5 | Improvement | A field that takes its choices from another field looked empty, and adding a choice replaced the name with a list | The form shows the name with a link to the other field; the name stays when the field is saved | Field form, choices of a field |
| EB6 | Improvement | A model that takes its access from another model did not say so in the designer | The access part has a link to that model | Model designer, Access |
| EB7 | Improvement | The example in the box of a step was the English word "Approve" also for a Persian reader | It is "تایید" | Workflow designer, next status |
| EB8 | Improvement | The description of twelve definition screens and sources repeated their title; that of the form "Grant a role" was English for a Persian reader | Each says what it shows, in both languages | Lists of definitions in the definition studio |

## Pages of the platform (SCRUM-1473)

| ID | Kind | Before | Now | Where |
|---|---|---|---|---|
| PP1 | Limitation | The page "Performance Testing" described a test tool that is not installed | The page and its menu entry are gone, also in an installed database | Administration, System Monitoring |
| PP2 | Limitation | An empty sample page for a privacy policy opened by its address | A new installation has no such page; an installed database keeps it, because somebody may have written a policy there | /p/privacy |
| PP3 | Limitation | A page with the role assignments of one user opened by its address, the user was typed as a number | The page is gone; the same rows stand on the page of the user, tab Roles | User page |
| PP4 | Improvement | The preview of the next numbers opened only by its address | The page Document numbering has a link to it | Administration, Document numbering |
| PP5 | Improvement | The sign-in page said "Secure & Encrypted Connection (SSL)" also without one | The sentence stands there only on a secure connection | Sign-in page |
| PP6 | Limitation | The menu entries "Contract Milestones" and "Claims" led to a page that said "Coming soon" | The two entries and the page are gone | Menu, Procurement & Supply Chain, Contracts |

## Simpler code and definitions (SCRUM-1479 to SCRUM-1483)

| ID | Kind | Before | Now | Where |
|---|---|---|---|---|
| SI1 | Improvement | The content of a page or form in a dialog or the reading pane stood in the margin of the menu until a script had run | It has its place from the start | Every dialog, reading pane |
| SI2 | Improvement | The headings of the columns of a board inside a dialog were hidden by accident | They are shown | Boards in a dialog |
| SI3 | Improvement | An edit form refused to save because another record already had the same code or name, also when that field was not touched | It refuses only when the field is changed to a value that exists | Edit of departments, disciplines, employees, maintenance groups, positions, storage locations, vendors |
| SI4 | Improvement | The permission sets of a module that is switched off were applied at start | They are applied when the module is on | Modules that are switched off |
| SI5 | Improvement | A form opened from a record whose action reads no record answered "not found" | It opens with its start values | Reset of a password, document numbers, help pictures |
| SI6 | Improvement | Eight lists of the risk register gave an error when they were asked for as data | They answer | Risk register, choices |
| SI7 | Improvement | An expression of a definition could lose a name that another name still used, when a field was saved in the editor | The name stays as long as anything uses it | Model designer, fields with a formula |
| SI8 | Limitation | A form to create a warehouse with its location and a form to make a finding from an inspection opened by their address; no page led to them | The two forms are gone | Warehouses, Condition monitoring |
| SI9 | Limitation | A record type of the old kind that an administrator had made and no model took over was read | It is not read any more; its table and rows stay and the installation names it | Old definitions of an installed database |
| SI10 | Limitation | A page changed by an administrator could name a table under a row, chips in a field, or an own look of a button | The page opens without that part, and the next publish asks to take the line out | Pages an administrator changed |
| SI11 | Improvement | The column "Job Plan" was English also for a Persian reader | It is "برنامه کار" | Classification coverage |
| SI12 | Limitation | A list page an administrator changed and that names no look had wide rows | It has compact rows and the minimal look of the other lists; the look can be named in the page | List pages an administrator changed |
| SI13 | Improvement | Four English texts had capitals in the middle: "Revise & Resubmit", "Matched - has Instrument", "Matched - no Instrument yet", "Replenishment Recommendations" | They are written like the other texts: "Revise & resubmit", "Matched - has instrument", "Matched - no instrument yet", "Replenishment recommendations" | Status of a document, table extraction review, replenishment |

## Simpler code and definitions, second round (SCRUM-1485 to SCRUM-1488)

| ID | Kind | Before | Now | Where |
|---|---|---|---|---|
| SR1 | Improvement | The toolbar of a list and its buttons came after the page had loaded | They are there from the start | Every list |
| SR2 | Improvement | In the model designer the action buttons moved into the toolbar of the first list | They stay in their own card | Model designer |
| SR3 | Improvement | With reduced motion chosen in the system, endless animations kept running | They stop after one round | Every page, sign-in page |
| SR4 | Improvement | Some record pages showed plain numbers and "true" or "false" | Numbers have the format of the lists, and yes or no is written | Instrument, mechanical equipment, production order, recipe, job plan, part request |
| SR5 | Improvement | Column headings had capitals in the middle, for example "Assigned Date" | They are written like the others: "Assigned date" | Work orders, maintenance strategies, plans, positions |
| SR6 | Improvement | The filter of receipts offered "Completed", which no receipt ever has | It offers "Closed". The filter of the replenishment recommendations also offers "Superseded" | Receipts, replenishment |
| SR7 | Improvement | An average of 1,000 and more had no comma | It has one | Figures of the non-procurement modules |
| SR8 | Improvement | The value lists of corporate strategy stood in different orders | They stand in their display order everywhere | Forms of corporate strategy |
| SR9 | Improvement | The page of the engine texts did not show every text | It shows 173 more | Definition studio, texts |
| SR10 | Improvement | A wrong value in a parameter of a definition was sometimes accepted at the publish and had no effect | It is refused with its place. What is published already keeps running | Definition editor |
| SR11 | Limitation | Three organization pages opened only by typing their address: blocked records, old positions, consistency of departments | They are gone; their tables stand on the page Organization issues | Organization |
| SR12 | Limitation | A form that refuses for two reasons at once named one of them first | It may name the other one first. For a record that is gone, some review forms show the general message | Assignment of a position, review of a vendor document, gas test, simultaneous operations, emergency override |
| SR13 | Limitation | A page of the relationship explorer left open during the update confirmed a suggested link | It asks to load the page again | Relationship explorer |
| SR14 | Limitation | A list asked the rights of every source it could read | It asks the rights of the sources it really reads for this request; no user sees rows without a right | Lists made of several sources |
| SR15 | Limitation | A part an administrator changed could use a setting that no product page uses (a vertical stepper, an own close button of a message, own words of the recovery codes, a most number of rows of an export) | The part is drawn in the standard way, and the next check names the setting to take out. A PDF holds 5,000 rows; other exports hold every row | Definitions an administrator changed |
| SR16 | Limitation | An own form of steps that names no number of columns had two columns | It has one; the number can be named in the form | Forms an administrator made |
| SR17 | Improvement | In a database of an earlier version some pages stayed as that version had them, because the part they had moved from stood in front of the new one | The part of the earlier version is taken out of publication at the start; nothing is deleted. A part an administrator changed, or whose rest such a part uses, stays | Imports, document index, change requests, procurement lists |
| SR18 | Improvement | Six lists had an internal name as a column heading, for example "disciplineText" | The heading is written in Persian and English | Vendor documents, indicators and their values, incoming receipts, movements of an item, productivity projects |
| SR19 | Improvement | A button that stands alone above a list was as wide as the page | It is as wide as its text | Departments |

## Four kinds of definitions, one place of rights (SCRUM-1491 to SCRUM-1496)

| ID | Kind | Before | Now | Where |
|---|---|---|---|---|
| FK1 | Improvement | Rights were kept in three places and the permission matrix showed one of them | One place; the matrix, its count of modules and the quick setup show the rights that count. Nobody has more or fewer rights | Permission matrix, quick setup |
| FK2 | Improvement | The program knew sixteen kinds of definitions and the studio mixed them | Four kinds in their order: model, module, workflow, screen; everything else is a part of one of them. A new definition is chosen from the four | Definition studio, workbench, change sets |
| FK3 | Improvement | The designers of a form, of the menu, of the menu tree and of raw parts were pages of their own | They open in the definition editor; "Sidebar menu" leads there | Definition studio |
| FK4 | Limitation | Old addresses (`/Admin/...`, `/Help/...`, `/Name/Index`) in bookmarks and old notifications led on to the page | They are not found; the menu and every link in the program use the page itself | Bookmarks, old notifications |
| FK5 | Limitation | A link kept outside the program could fill a form by an old field name | It does not fill it | Links kept outside |
| FK6 | Limitation | A page or form of an administrator that named an unused layout, a mask or the field picker of a text kept it | The usual layout and a plain field; stored values stay | Pages and forms an administrator changed |
| FK7 | Limitation | The settings page had ten cards, seven of them also in the menu | Three cards; the seven pages are in the menu | Settings |
| FK8 | Limitation | An import package could hold a definition of an old kind | It is refused with the names of the four kinds | Import of definitions |
| FK9 | Limitation | A database older than the version before this one was converted at the start | It must start the version before once; the message says so | Update of an installed database |
| FK10 | Improvement | 93 more forms of documents, letters, permits and the other non-procurement modules, and 28 of the platform, showed the number of the record | The form carries the number itself; opened without its button it is refused | Forms of these modules, dialogs of imports |
| FK11 | Improvement | A refused import or step could end with an English technical text | A plain sentence; the detail is in the log | Imports, steps of a record |
| FK12 | Improvement | The boxes of a table of boxes opened empty: what was stored did not show, and saving cleared it | They open as stored, so a save changes only what was changed; a role that does not exist is refused | Permissions of a role, navigation visibility, roles of a user |
| FK13 | Improvement | A definition the product no longer ships stayed published after an update | It goes out of publication at the start; one that was changed, is being edited, or is named by a definition of your own stays | Definitions after an update |

## Platform and engines, fourth round (SCRUM-1497 to SCRUM-1500)

| No. | Kind | Before | Now | Where to look |
|---|---|---|---|---|
| PG1 | Improvement | An import matched a row to a warehouse, unit, material category, storage location, maintenance or strategy type that is switched off | It finds no match, as for disciplines and suppliers | Imports of stock, equipment and maintenance |
| PG2 | Improvement | Staged import lists, suggestions, change sets and the history of a definition showed the time in UTC | They show local time, also in their date filters; a column named "(UTC)" stays | Import lists, change sets, history of a definition |
| PG3 | Improvement | The list of users loaded all rows at once; its Excel file ended at 20,000 rows | It comes page by page, and the Excel file has no limit and headings in the language of the reader | Users |
| PG4 | Limitation | The search of the users also looked in the roles, and sorting by role always worked | The search looks in user name, full name and e-mail; sorting and filtering by role work up to 5,000 users | Users |
| PG5 | Improvement | A short new password was refused by the browser at a fixed length | The server refuses it with the length that is set | Change password |
| PG6 | Improvement | A permission set changed in the editor counted for tables only after a new version of the program | It counts at once after publishing | Editor, permission sets |
| PG7 | Improvement | My work and the badges of the menu counted at most 200 open tasks of a model, the matrix of statuses at most 40 | They count all | My work, menu, work space |
| PG8 | Improvement | The line under a search result showed the stored word of a choice | It shows its title | Search |
| PG9 | Improvement | A choice that is no longer offered was lost or refused when a form was saved | It stays in the form and at the save; any other unknown value is refused as before | Every form with a choice, boxes or an ordered list |
| PG10 | Improvement | After a save that comes back to the same page the first tab was open | The tab that was open is open again, also on pages | Pages with tabs |
| PG11 | Limitation | A one-row menu strip of an own list had headings without a group | It has none; no list of the product is concerned | Own lists with a menu strip |
| PG12 | Improvement | Messages of a security key, a package or a database update could show the English words of the browser or the program | A short text in the language of the page; the detail is in the log | Sign-in with a passkey, packages, updates |
| PG13 | Improvement | About 210 texts of the program could not be changed | They stand on the page of the texts | Texts |
| PG14 | Improvement | The links of the user menu were fixed | They are a setting of the module "core". An installation with an own copy of this module adds the setting once | User menu, module core |
| PG15 | Improvement | The history of a flow showed Complete, Respond or Confirm in Persian pages | It shows the Persian title of the step | History of a record with a flow |
| PG16 | Improvement | A feed that leaves a required text empty was taken | It is refused with a sentence | Feeds |
| PG17 | Limitation | A field of the type "reference" could name any record of any table | The type is gone; a stored one becomes a number or a text that only the system administrator writes. No definition of the product used it | Own models with such a field |
| PG18 | Improvement | A node of the organization chart showed a technical word such as "Position-Vacant" as its kind, and the top node "Group" | It shows "Position", and an empty position its sign; the top node shows only its name. The colours are the same | Organization chart |
| PG19 | Improvement | A form opened without its record was not saved and gave no reason | It says "The record is missing." above the form | Every form opened from a record |
| PG20 | Improvement | About 40 messages of the definition editor were only in English | They are in Persian and English | Definition editor |
| PG21 | Improvement | A stored code with a sign such as a bracket, a comma, "#" or "+" was not found when a code was checked for duplicates | It is found | Duplicate check of a part request |
| PG22 | Improvement | Six pages of the definition editor (pairs of duties, storage, missing translations, actions, parts of a page, inputs of an operation) opened only by typing their address | Their content stands in the page that does the same: rights on definitions, kinds, texts and the editor. The old addresses are gone | Definition editor |
| PG23 | Improvement | The page of a purchase order, a material requisition, a demand, an intake review and a warehouse intake said "The record was not found" since 28 December | They open their record again | Details button of these lists |
| PG24 | Improvement | A page whose side column is empty showed nothing at all since 28 December, for example the maintenance organization chart | It shows its content; only a row in which everything is empty is hidden | Pages of the layout "Detail page" |
| PG25 | Limitation | A changed copy of the maintenance organization chart coloured sub-teams and units like a shift | They have no colour of their own until the line of the legend names them (`also`) | Only installations that changed this page |
| PG26 | Limitation | The lists of the asset, the instrument, the mechanical data, the changes and the non-conformances of an equipment were open to every signed-in user who knew the address | They ask for the right to see equipment | Page of an equipment, seen with a role without that right |
| PG27 | Limitation | The pages "Storage providers" and "Storage routing" and their two cards under Settings; they said themselves that uploads do not use them | They are gone; the stored rows stay in their tables | Settings |
| PG28 | Limitation | 54 rights to delete in indicators, maturity, productivity, services and survey opened nothing | A new installation does not give them; whoever adds a delete gives the right with it. Rights already given stay stored | Permission matrix of these modules |
| PG29 | Improvement | Who may write a table behind a model could only be read in the editor | It is edited in the permission sets of a module; a table of users, roles, rights, logs or definitions is refused there with the reason | Definition editor, module, permission sets |
| PG30 | Improvement | An entry of the approved vendor list took the number of the vendor | The vendor is searched by name; whoever manages the list reads the names of vendors and nothing else of them | Approved vendor list, new entry |
| PG31 | Limitation | A page could be marked to open without sign-in; no page of the product was | Every page asks for sign-in; a page an installation marked itself loses the mark at the update | Only installations with such a page |
| PG32 | Improvement | Activating a new version of a maintenance strategy with assignments could stop at the note about the version it was moved from | The version is activated and the note is written | Maintenance strategy, activate a new version |
| PG33 | Improvement | The badge of a state had a fixed pair of colours for each theme, and lists and pages showed them differently | One colour for each tone; background, border and text are calculated from it in every theme and are readable (contrast of at least 4.5) | Any list with a state, in the light, dark and turquoise theme |
| PG34 | Improvement | About 400 Persian texts held English words (Work Order, Draft, Hold) | They say the Persian word, the same one everywhere; known abbreviations and names of files and columns stay | Any page in Persian |
| PG35 | Improvement | The form "Add an effect" of a workflow step could set one field, had no way to fill a new record or to change records that belong to this one, and cut a value that was too long without saying so | Rows of field, where the value comes from, and value; "Change the records that belong to it" is new; a value that is too long or not valid is refused with a sentence | Definition editor, a workflow, a step, add an effect; save, publish, take the step |
| PG36 | Improvement | A page action or an API call with too much input lost a part of it without a word | It is refused with a sentence, and nothing is saved | Post a very large form |
| PG37 | Improvement | The list of requisitions on the page of a discipline had an empty column "MR No" | The column shows the number | Discipline workspace, material requisitions |
| PG38 | Improvement | State names, missing-work notes and the reasons of stock movements were written in the words of the code (JOB_PLAN_REQUIRED, WorkOrder #12) | They are plain words; old rows keep what they say | CMMS readiness; stock movements of a work order |
| PG39 | Improvement | An import of vendor documents or of the document register wrote new vendors, orders and equipment straight into their tables | They are created as the form creates them: with the defaults, rules, uniqueness and history of their model; a row a rule refuses is named with the reason | Import a vendor document list with a new vendor and a new order |
| PG40 | Limitation | With the supply module switched off these imports still made vendors and orders nobody could open | A line that needs one is refused while the module is off | Switch supply off, import a vendor document list |
| PG41 | Improvement | In a form with a field named "item" (an effect of a workflow step, for example) fields that depend on a choice did not appear, and the form could not always be sent | They appear with the choice and the form is sent | Definition studio, a workflow, a step, Add an effect: choose each kind and add one |
| PG42 | Improvement | "Select all" of a grid and an action on many rows stopped at the first few hundred rows | All matching rows are taken; the action runs in parts and tells the first refusal with its reason; a form opened for more than 500 rows says so | Tasks, choose all matching rows, change their status |
| PG43 | Improvement | The Access tab of a model offered rights that decided nothing when the module names its own (Permit.View) | It shows the rights that count; a verb that is open to everyone says so | Definition studio, a model of enterprise risk or supply, Access |
| PG44 | Improvement | The Rules tab showed only the checks and had no button for a new one | It also shows what may not repeat, says where the other checks stand and has two buttons to add | Definition studio, a model, Rules, Add a rule |
| PG45 | Improvement | The inputs of "Edit a part" had the words of the code, and what a check, a condition or a package was refused for was in English | They have names in both languages and the reasons are in Persian | Definition studio in Persian, open a rule; publish a draft with a mistake |
| PG46 | Improvement | A choice added to a work order type, a priority, a letter template, a loss category or a qualification status was offered and then refused | The choices stand once, at the field; a refusal names the choices or the limit | Add a choice to the field, publish, create a record with it |
| PG47 | Improvement | Some forms took more text than was saved, and eight fields refused texts over 200 characters their form allowed | A form has the limit of its field; the eight fields take the longer text | Complete a work order with a corrective action of 600 characters |
| PG48 | Improvement | Edit of a task and of a vendor document carried the whole text in the address, so a long description did not open; the vendor format number opened empty and was lost at the save | The form reads the saved record | Edit a task with a description of 3000 characters; edit a vendor document |
| PG49 | Improvement | Revision, overdue and a few other terms had several Persian words, about 20 messages were in spoken language, and forms for one record had a plural title | One word for one thing, formal messages, singular titles | Document register, vendor documents, risk management in Persian |
| PG50 | Improvement | Taking a document out of a data book asked nothing | It asks first | Data book, a document, Remove |
| PG51 | Improvement | The cause of a production stop was typed and refused when it was no known word | It is chosen from a list | Production, a run, a new stop |
| PG52 | Limitation | Nine rights nobody asks (view of gas tests, isolations and the like) stood in the default roles | New installations do not get them; what decides is Permit.View and the other rights as before; stored rights stay as they are | Roles and rights of a new installation |
| PG53 | Limitation | Saving equipment records (assets, instruments, mechanical equipment, alarms, cause and effect, control loops) and spare parts followed no right of its own | It needs the right to create or edit equipment, or inventory master data; the buttons show only to who has it | Equipment register and spare parts, with and without the right |
| PG54 | Limitation | The rules "who creates or edits a work order does not close it", "who creates a permit does not issue it" and "who creates or plans a production order, or records an output on a batch, does not approve it" stood in the list and were not applied | They are applied, counted from this version on; the refusal names the two duties | Create or edit a work order and close it as the same user, then as another; the same for a permit, a production order and a batch whose output the user recorded |
| PG55 | Improvement | A new action that writes could be published without saying who may run it | Publishing asks for its right, or for the mark that it is open to every signed-in user | Definition editor, an action of a model open to everyone |
| PG56 | Improvement | The letter of a rejected document (REJ-), of a reviewed vendor document and of an issued document (OUT-) got a number from the clock when none was given | It gets the next number of the letter register, as every other letter; a number that is typed is kept, existing numbers stay | Reject a document, issue one with a letter and leave the number empty, then look at the letter register |
| PG57 | Improvement | A reissued transmittal was called T-1-R48201733, from the clock | It is T-1-R1, the next one T-1-R2; a number in use is skipped | Cancel a transmittal, reissue it, cancel the copy and reissue that one |
| PG58 | Improvement | The refusal "you requested this yourself" had four wordings, and a store requisition step only said that its condition does not hold | One wording on store requisitions and work requests. An administrator may still decide their own work request, as before | Approve, set the quantity of, or issue your own store requisition; review your own work request |
| PG59 | Improvement | Who may approve or reject the disposition of a critical NCR stood in three places | It stands once, in the rights of the NCR, and the button, the step and My Work follow it. Who may do it is unchanged: the quality manager and the administrator | An NCR of critical severity as quality manager and as engineering manager |
| PG60 | Improvement | Some lists showed the stored word of a status or a kind (UnderMaintenance) | They show its title in the language of the user, once written in the model | Equipment in a functional location, employees, awards, the work orders of a strategy |
| PG61 | Limitation | A workflow or a screen was a definition with a draft of its own | It is part of its model or module. A published change of a customer moves along at the update; a draft that was still open goes to the history and is made again | Definition history of a workflow with an open draft before the update |
| PG62 | Improvement | The search found no equipment, projects, vendors and other records on the real server | It finds them, and a search the server refuses stands in the log | Ctrl+K and a vendor name; the vendor field of a new purchase order |
| PG63 | Improvement | The details of a work order showed "-" for status and priority, section groups no section, and tables on a long page were pressed together | The stored values are shown; the parts keep their height and the page scrolls | Details of a work order, section groups |
| PG64 | Improvement | The number of a new purchase order, contract, requisition and package was required, and then replaced by the automatic one | While a numbering scheme is active the form shows the next number and asks for none; it is read only unless the scheme lets a number be typed | The four forms, with the scheme active, inactive, and with typing allowed (Administration, Numbering) |
| PG65 | Improvement | Since 29 December, adding a skill, material, crew, labour or spare part to a work order, asking for its review, and a refused start of work on a permit ended in an error page | They are saved, with their line in the log | Add a skill to a work order and ask for a review; start work on a permit whose gate is not met |
| PG66 | Improvement | The workflow history of a record showed the time of UTC, one hour or more beside the other times | It shows the local time | Workflow history and status history of a new work order |
| PG67 | Improvement | A definition somebody changed in the editor could miss a product update without a word, and then never got it; its list, form or workflow could stop working | What was missed comes at a later start, the own changes stay; what does not fit is told in the start log with the reason | Change one form of a model, start a version with a change in another form of it: both are there |
| PG68 | Improvement | The search of a field that chooses a place in a tree, such as a functional location, ended in an error | It finds the places and shows them with their path | New equipment: search a functional location |
| PG69 | Improvement | Since 29 December, a new task with an assignee ended in an error page | It is saved, and the assignee is checked against the department and the members of the space | New personal task with an assignee; a task in a space |
| PG70 | Improvement | The choices of the team, the executor and the failure mode of a work order could not be searched | They can | Assign an executor; complete a work order |

## ERP definitions, fourth round (SCRUM-1501)

| No. | Kind | Before | Now | Where to look |
|---|---|---|---|---|
| EG1 | Improvement | Supplier, purchase order, tender, bid, contract, project and stock item were typed as a number in sixteen procurement and stock models | They are searched and chosen by name. A stored number that names no record stays and can be saved | Forms of guarantee, supplier level, audit, evaluation, expediting, blocked supplier, award, tender communication |
| EG2 | Limitation | A supplier or purchase order could be deleted while one of these records named it | It is refused while a record names it, as for every other link | Delete a supplier with a guarantee |
| EG3 | Improvement | The role that answers for each discipline of a contract review was fixed | It is a setting; today's roles are the start values. It cannot be changed while a contract is under review | Settings, contract reviewers; review of a contract |
| EG4 | Improvement | The codes of the maintenance types behind a strategy were fixed | They are five settings with today's codes as start values | Settings of maintenance; activate a strategy |
| EG5 | Improvement | The 97 rules that suggest an equipment class were fixed | They are rows one can add, change and switch off; a changed row is not overwritten by an update | Equipment, classification rules; classify equipment |
| EG6 | Improvement | 25 text boxes offered nothing | The words already in use are offered; a new word can still be typed | Forms of equipment, instruments, assets, inspections, stock items, suppliers, evaluation limits and standard references |
| EG7 | Improvement | Priority of a condition, level of a skill, type and consequence of a strategy and criticality of an approval rule were typed | They are chosen from the fixed list. A stored word outside the list stays shown and can be saved | Maintenance master data, job plan, strategy, contract approval rules |
| EG8 | Improvement | The dates of the production schedule and of the equipment effectiveness page were text boxes with an English title | They are date boxes with a title in both languages | Production schedule, OEE |
| EG9 | Improvement | Notices of a part catalogue request stood in both languages in one line | Each user reads them in the own language | Notices after submit, return, register, complete and cancel |
| EG10 | Improvement | The events of a batch, the first run of an order and the conversion of a work request were logged in Persian for everybody | They are written in the language of the user who takes the step; the event of a batch keeps the status as the word of the system | History of a batch, an order and a work request |
| EG11 | Improvement | The two status fields of the histories of a release note, a stock recommendation, a store requisition and a work request were text, so a read page showed the word of the table | They show the title of the status; a word that is no status stays shown | Read pages of these histories |
| EG12 | Improvement | Five procurement lists showed the supplier or the purchase order as a number | They show the name of the supplier and the number of the order; without the right to read them, or without a name, the number stays | Award decisions, blocked suppliers, guarantees, opened offers, expediting |
| EG13 | Improvement | The system wrote its reasons and log lines in one language for everybody: stock movements (requisition, transfer, production, spare parts), log of an order and a run, history of a shift handover, recommendations, purpose of a warehouse intake, moved strategy, work request of an alarm | They are written in the language of the user who takes the step; older lines stay as they are | Stock movements, histories, a work request raised from an alarm |
| EG14 | Improvement | Who may change a part of a work order in which stage was a rule of its own, with eight messages; a change was kept even when its log line could not be written | The same rights are gates of the work order, with one message per part. A change and its log line are saved together. An unknown work order says "Work Order not found." | Work order page (skills, materials, crew, labor, spare parts, review, planning, checklist, reopening), calendar, crews |
| EG15 | Improvement | The items of a shift handover, the priority rationale of a work request, and the notes of a position assignment, a re-routed purchase order, a resolved hold of a release note and a generated work order were in one language for everybody | They are written in the language of the user who takes the step; older texts stay as they are | Shift handover, work request, employee, purchase order, release note, history of a work order |
| EG16 | Improvement | The reason of a classification rule and of a suggested class was in Persian only | Rule and suggestion hold the reason in English and in Persian, and each user reads the own language. A rule an administrator changed and older suggestions show the text they have | Equipment page (classification), classification review queue, classification rules |
| EG17 | Improvement | Two dates had one name in the list and another on the page | "Next due" and "Responded on" everywhere, as the field is called; the Persian words stay | New maintenance plan, tag strategy (plans of the tag), work order (discipline findings) |
| EG18 | Improvement | Many forms showed the number of the record they work on (work order id, tender id, employee id and others) in a box that could be changed | The number comes with the address and is not shown. Opened by hand without that address, such a form does not save | Forms that add or change a part of a work order, job plan, requisition, contract, tender, procurement package, strategy, crew, team, employee, recipe, production run, inspection plan, instrument and stock |
| EG19 | Improvement | The record number had to be known and typed | A list to choose from, by name or code: section and commodity groups, positions of a responsibility (in order of priority), storage location of a production run, equipment and asset of a work request, vendor of an invitation, equipment for barcodes, rows of an MRS or tag assignment import | Part catalogue administration, production run, work request, tender, bulk barcodes, review of an import |
| EG20 | Improvement | A requisition asked the internal id of the work order | It asks the work order number (such as WO-2026-0012); an unknown number is refused with a message | New store requisition |
| EG21 | Improvement | The edit button of a responsibility opened the form with empty positions, so a save could clear the stored ones | The stored positions stand in the form | Part catalogue administration, responsibilities |

## Non-ERP definitions, fourth round (SCRUM-1502)

| No. | Kind | Before | Now | Where to look |
|---|---|---|---|---|
| NG1 | Improvement | The state of a letter and of a risk report showed the stored English word | It shows its title in the language of the user | Letter form, risk report |
| NG2 | Improvement | A work request made from a reliability finding, and the delay analysis, were in one language | They are in the language of the user | Reliability finding, delay analysis |
| NG3 | Improvement | Many forms had a free text box or a typed number for a value that comes from a list or a record (approver, responsibility, batch, inspection plan, order line, commodity group, warehouse and others) | They offer the choices or a search; an old word stays shown and can be saved | Forms of production, receiving, quality and purchase control |
| NG4 | Improvement | The text of a reply to a letter without a date showed a raw placeholder | Nothing stands there | Reply to a letter |
| NG5 | Improvement | The number of days to answer a transmittal was fixed at 10 | It is a setting; 10 is the start value | Settings of documents |
| NG6 | Limitation | "Medium from" and "High from" of the risk criteria could be left empty | They must be filled; an old empty one counts 6 and 10 as before | Risk criteria |
| NG7 | Improvement | The lead review of a supplier document wrote only the code of the answer | It says "Approved with comments" for AC | Lead review of a supplier document |
| NG8 | Limitation | "Not done" stood second in the status filter of all tasks | It stands last | All tasks |
| NG9 | Improvement | A related document, equipment, work order, project, employee, monitoring point, instrument, reading, evaluation profile, parent task and linked task were typed as a number or a key | They are chosen by a search | New technical query, new MOC, new permit, meetings, condition monitoring, edit a task, link a task |
| NG10 | Improvement | A new subtask asked for the numbers of the space, the type and the sprint; from the task page nothing was filled in | Type and sprint are choices of the space of the parent task, and the space is always that of the parent | New subtask |
| NG11 | Limitation | Anybody could type the number of a document, an equipment or an employee they had no right to see | The list offers only what the user may see: it is empty for documents without the right to write letters, for equipment without any right that reads equipment, for employees without the right to create tasks; these fields may stay empty | New technical query, new MOC, meetings |
| NG12 | Limitation | An inactive document, work order, project or employee could be linked by its number, and a parent task from another space | Only active ones are offered, and as parent only tasks of the same space; a parent already stored stays | The same forms, edit a task |

## Last points of the quality table (SCRUM-1469)

| No. | Kind | Before | Now | Where to look |
|---|---|---|---|---|
| LP1 | Improvement | The step buttons of production, receipt, store requisition, replenishment, criticality and shift handover showed in every status and were then refused | A button shows only while its step is open for the user | Pages of these records |
| LP2 | Improvement | Approve and close of an NCR, an inspection plan and a change showed in every status or to every role | They show in the right status and to the roles of the step | NCR, inspection plan, MOC |
| LP3 | Improvement | An NCR that was opened again kept the name and date of its earlier closing | The next disposition clears them; rows already stored are not changed | NCR |
| LP4 | Improvement | Several approvals of enterprise risk, supply and general services waited in "My work", and their page had no button for the step | The page shows the steps the user may take, with the roles and rights they always had | Risk register, supplier, taxi, travel cost and similar |
| LP5 | Limitation | A row that was switched off left its list, so nobody could switch it on again | It stays in the list with "Active: no"; the materials have the filter "Only active" | Maintenance master data, assets, instruments, materials |
| LP6 | Improvement | A new tender without a package in its address could not be saved | The form asks the package | New tender |
| LP7 | Improvement | A new line of a supply plan, opening or audit asked its record again | It is filled from the page | Supply plan, opening minutes, supplier audit |
| LP8 | Improvement | A refused edit of a user said "saved" | The reason is told and nothing is kept | Users |
| LP9 | Improvement | Boards, trees, gantts and calendars showed only the first page of the rows | They show all rows up to 5000, and say so when there are more | Task board, equipment tree, maintenance calendar |
| LP10 | Improvement | Just after midnight the calendar marked the day before as today | It marks the day of the user | Calendars |
| LP11 | Improvement | Results of a data feed and refusals of a package were only in English | Persian and English | Update center |
| LP12 | Improvement | Buttons in the head of a contract, tender, package, requisition, vendor and equipment showed to everyone who read the page and were then refused | They show to who holds the right of the step | Pages of these records |
| LP13 | Improvement | Row buttons of contract revisions, production, IRN, store requisition, order lines, findings and failures showed in every status | A row shows a button in the status in which its action is accepted | These lists |
| LP14 | Improvement | The work request of an inspection and the source of a finding were written in English for everyone | They are in the language of the user | Inspections, findings |
| LP15 | Limitation | A maintenance plan that was switched off left its list, so nobody could switch it on again | It stays in the list, after the active plans, with "Activate" | Maintenance plans |
| LP16 | Improvement | A production recipe showed today as the day it was made | It shows the day of its first entry in the audit log; empty when that is not there | Production recipe |
| LP17 | Improvement | Lists showed the number of the parent category, strategy, contract, work request and supplier | They show the name or the document number | Material categories, strategies of a tag, tenders, findings, supplier levels |
| LP18 | Improvement | A Persian reader saw the English item, question, stage or failure mode though the Persian text was filled | The Persian text shows in lists and choices | Services, surveys, productivity, maturity, maintenance master data, parts catalogue |
| LP19 | Improvement | The answer form of a survey did not show the question | It shows the question and its scale | Survey answers |
| LP20 | Improvement | "Edit" and "Add a row" showed to people who may only read | They show to who holds the right of the form | Maturity, productivity, services, surveys, knowledge |
| LP21 | Improvement | "Add" on a knowledge page asked again which record it belongs to | It is filled from the page | Interview, key employee, lesson, suggestion, transfer plan |
| LP22 | Improvement | A file uploaded to a record could not be opened again from nine kinds of record | Who may read the record opens its file | Risk audits and reports, award letters, guarantees, saving evidence |
| LP23 | Improvement | A step closed by a rule was missing or was refused after the click | The button is shown disabled with its reason | Details of records with a workflow |
| LP24 | Improvement | Forms opened empty and a save emptied what was stored | They open with the stored values | NCR disposition, quotation, vendor qualification, document submit and others |
| LP25 | Improvement | A date in a form or filter was Gregorian on a Persian page | It has the Jalali calendar | Any form or filter with a date |
| LP26 | Improvement | Edit, New and other buttons showed to people who were then refused | They show to who holds the right of the form or action they open | All lists |
| LP27 | Improvement | Lists showed the stored word of a choice | They show its title in the language of the reader | Tenders, quotations, histories, risk levels |
| LP28 | Improvement | What was due today was already overdue in some lists | It is overdue from the next day in all | Letters, documents, technical queries, assignments, home counts |
| LP29 | Improvement | A period in a report left out its last day | The last day counts whole | Engineering, VDR, procurement and maintenance reports, stock ledger |
| LP30 | Improvement | With a module switched off, pages of other modules showed faults or empty lists | What belongs to that module is left out; a required field says why it is empty | Any page that shows a part of another module |
| LP31 | Limitation | A reply without text and file was saved and closed the comment | It is refused with a text | Comments of vendor and engineering documents |
| LP32 | Limitation | A new wage rate could start before the open one | It is refused with a text | Employee details, labor rate |
| LP33 | Limitation | A hold point could be notified again and lost its first date | It is notified once | Inspection and test plan details |
| LP34 | Limitation | A second page listed the tags (/p/tags), without a link to it | Tags have one page | Letter tags |
| LP35 | Improvement | The colours of the risk map and the scorecard were fixed | They follow the limits of the settings | Risk dashboard, strategy scorecard |
| LP36 | Improvement | A failed row of a bulk run, a data feed or an import gave no reason | Each row is told with its reason | Bulk actions, data feeds, imports |
| LP37 | Improvement | Administrator lists (versions, differences, texts, usages) could not be sorted or filtered, and differences stopped at 500 rows | Every header sorts and filters, and all rows can be reached | Definition history, migrator history |
| LP38 | Improvement | A refused upload said only that it failed | The reason is said, with the limit in MB | Any upload field |
| LP39 | Improvement | A long document was read by the AI to its first 6,000 characters without a word | The summary says that only the first part was read, and the limit is a value of the AI settings | A file after its analysis, AI settings |
| LP40 | Improvement | Without an AI engine a search by meaning said "no result", and the analysis of relationships said "finished" | Both say that nothing was searched | Knowledge base, relationships of a document |
| LP41 | Improvement | The search page did not say that it shows only the first hits of a type | It says how many there are | Search page |
| LP42 | Improvement | The diagnosis of a responsibility showed program codes | It shows words in both languages | Diagnosis of the part catalogue |
| LP43 | Improvement | The History tab repeated its first ten rows | Each page shows older changes, back to the first | History of a task, of a help article |
| LP44 | Improvement | A rule of separation of duties that was switched off came back with the next version | It stays off | Separation of duties |
| LP45 | Improvement | A refusal over a line of a record named the line by an inner number | It names the line by its title | Store requisition, reserve and issue |
| LP46 | Improvement | A history showed inner names and numbers ("AssignedToEmployeeId: 4 -> 9") | It shows the titles of the fields and the names | History of tasks, letters, strategies |
| LP47 | Improvement | When the session had ended, a save could look done | "Sign in again" is shown | Any form or list |
| LP48 | Improvement | The text editor lost tables and rewrote a text nobody had changed | Tables stay, and an untouched text stays as it is stored | Help articles, letters |
| LP49 | Improvement | A list lost the focus and the open menu when it was drawn again; columns moved only by mouse | Both stay; columns move and get a width by the keyboard | Any list |
| LP50 | Improvement | A refused view of a role looked saved | The reason is shown, and a replaced or deleted view of a role asks first | Saved views of a list |
| LP51 | Limitation | The top search box opened when the Tab key reached it | It opens on a click, on typing or on Enter | Top search box |
| LP52 | Improvement | Charts, dates and counts showed English words, Gregorian months and Latin digits on Persian pages | They follow the language and the calendar of the reader | Charts, histories, conversations |
| LP53 | Improvement | A bar chart left out rows after the twentieth without a word | It says that only the first 20 are drawn | Any bar chart |
| LP54 | Improvement | The arrows of "Back" and between two states pointed the wrong way in Persian | They follow the direction of the page | Any page with "Back", history of a record |
| LP55 | Improvement | An empty required field in a closed part of a form stopped the save without a word | The part opens and the field is named | Long forms |
| LP56 | Limitation | A word that a component does not know (a tone, a kind) was accepted and gave an empty place | It is refused when the page is saved | Definition editor |
| LP57 | Improvement | A step of a flow copied a moment without its time | The time is kept. A condition of an own flow that compares a moment with today() may answer otherwise on that very day | Steps of a flow |
| LP58 | Limitation | A discipline could take a code or name that another one holds as an import alias | It is refused with a text | Discipline master data |
| LP59 | Limitation | A rollback over the REST API could publish a version whose targets are gone | It is refused with the reasons | POST /api/v1/definitions/{id}/actions/rollback |
| LP60 | Improvement | "Apply" of an approved RCM decision failed for time, usage and condition based types and for "no strategy" | It makes the right strategy, and is not offered where none is meant; the plan has a first due date | RCM analysis, Decisions; PM plan |
| LP61 | Limitation | A CBM strategy could be made for another equipment than its monitoring point | The point is chosen and its equipment follows | Condition monitoring |
| LP62 | Improvement | A permit that passed by an emergency override read "Eligible" | It reads "Allowed by emergency override", with the bypassed conditions in a column | Permit, decisions of the gate |
| LP63 | Improvement | Texts of the FMEA and the RCM were asked and shown nowhere; the notes of a review could not be written | Columns in the lists; a small form with an optional note | FMEA and RCM pages, RCM recommendations |
| LP64 | Improvement | "Repeat failure" went by the count alone, and one waiting recommendation held back the other equipment of the strategy | It also needs two failures of one mode within the set gap, and is counted per equipment | RCM recommendations |
| LP65 | Improvement | An alarm of a point without a profile was missing in the counts | It is counted | CBM dashboard |
| LP66 | Improvement | Two dates without "Custom" were ignored, a long trend was cut without a word, its file had stored words | Given dates decide, the newest 2000 readings are shown and the file has all, in the words of the reader | Trend of a monitoring point |
| LP67 | Limitation | Items of any FMEA could be chosen for a decision | Only those of the FMEA the RCM is based on | RCM, add a decision |
| LP68 | Improvement | A monitoring point and a line of a draft FMEA or RCM could not be corrected | Edit, and switch off for a point, with the edit right of the area | Monitoring points, FMEA and RCM pages |
| LP69 | Limitation | "Ready" was possible without a point; switched-off equipment was offered for a new point | Ready needs a point, telemetry needs an online reading; only active equipment is offered | Condition monitoring |
| LP70 | Improvement | Refusals, notes and titles showed stored English words and inner numbers | The words of the reader and the tag | RCM recommendations, criticality, AI insights, permits, plan |
| LP71 | Improvement | Sixty Persian headers had no unit; units of the KPIs were English; Persian texts read like a machine | Units as in English, in Persian; natural terms | Failure analysis, KPI, equipment, FMEA, RCM, help |
| LP72 | Improvement | "Items in stock" showed a percent; "Documents under review" counted submitted ones only | "Share of items in stock"; also those in IDC review and checked | KPI dashboard |
| LP73 | Improvement | A step of the catalogue diagnosis had a form of three values nobody reads | The form is gone | /p/pc-admin |
| LP74 | Improvement | Buttons, choices and an import of the catalogue offered what does not work | Only what works is offered; the report counts and filters what it names, with months in words | /p/pc-admin, /p/pc-report |
| LP75 | Improvement | No stop and no target of production could be recorded | List of stops on the run with "Record a stop" and "Close the stop"; a page of targets | /p/production-run-details, /p/production-targets |
| LP76 | Improvement | Code, name and unit of a product or component were typed; a wrong code matched nothing without a word | The code is suggested from the materials and fills the name; units come from the unit list; default "raw material" | /f/production-recipe, /f/production-recipe-add-item |
| LP77 | Improvement | Products, work centers, recipes and components could not be corrected or switched off | Edit and on/off with the right to edit production | Their lists, /p/production-recipe-details |
| LP78 | Improvement | The stock ledger showed "WorkOrder 123" with the inner number | The kind in words and the number of the document in its own column | /p/inventory-ledger, material page |
| LP79 | Limitation | A location, category, risk group or objective could be its own parent | Refused with a reason; a location stays in its warehouse | /f/storage-locations, /f/material-categories, /f/erm-rbs |
| LP80 | Improvement | Suppliers and sections of the catalogue had no add and edit; its texts had inner words and two names for one thing | List and forms with the right of the administration; one word each | /p/pc-admin-suppliers, /p/pc-admin |
| LP81 | Improvement | An urgent work request became Medium | Urgent is the highest priority | Work request, calculated priority |
| LP82 | Limitation | A suggested tag that exists was "approved" without a change; a class given meanwhile was kept without a word; an unknown discipline or MR was "applied" | Refused with the reason | Document intelligence, equipment and AI classification |
| LP83 | Limitation | A status word was typed; a lower limit above the higher one and an unknown code were saved | Chosen; refused in thirteen models; refused when it is changed | Evaluation limits, condition priorities, maintenance settings, classification rules |
| LP84 | Limitation | A quantity of 0 or less was saved for material, skill and task | The form asks for more than 0 | Work order, job plan |
| LP85 | Improvement | Record numbers and exact tags were typed | Searched lists; a link starts with its record | Relationship explorer, table extraction |
| LP86 | Improvement | "Due" showed the day of asking | "Raised on" and "Requested on"; a work order shows its due day | Equipment, relationship explorer |
| LP87 | Improvement | A wrong loop stayed for ever | The button "Take off", with the right that assigns | Instrument, control loop |
| LP88 | Improvement | The lists hid the Persian name; effect and consequence had no field; record numbers and program words were shown | Name shown and searched; two selects; words of the reader | Maintenance master data, failure mode, shift handover, table extraction |
| LP89 | Improvement | A register that was imported again replaced all revisions of a document | Revisions are updated by their number, new ones are added, the others stay, and the change is in the history. An empty cell changes nothing | VDR, import of a register |
| LP90 | Improvement | Limits and rules of permits had no page | One page with five lists and forms, with the right "Permit.Configure" (role HSE at first); a lower limit above the higher one is refused | Menu "Permit limits", /p/permit-limits |
| LP91 | Limitation | A travel cost row and a taxi route leg had a rule of their own | They follow their request: who sees it sees them, in lists and sums | Travel cost claim, taxi request |
| LP92 | Limitation | Adding a comment, its status and reply, the comment sheet and the reply sheet had no right of their own | Form and button ask the right "VDR.Edit" | VDR document |
| LP93 | Limitation | - | A confirmation by passkey is good for five minutes and once; after that the page asks to try again | Any step confirmed by passkey, registering a passkey |
| LP94 | Limitation | The page of the recovery codes had several answers | One general answer; the reason is in the log | /AccountRecovery |
| LP95 | Improvement | A refused receipt, decision or release showed the stored status word | The status in the words of the reader | Receipt from an order, rejected lines, release for shipment |
| LP96 | Improvement | The key of a definition was typed for a role grant | It is chosen by a search from the definitions of the chosen kind | /f/definition-grant-create |
| LP97 | Improvement | Failures without a recorded mode counted as repeated failures of one mode | Only failures of the same recorded mode are repeated ones | RCM, due reviews |

## Decisions of the owner, 31 December and 1 January (SCRUM-1551, 1380, 1401, 1409, 1327)
| Id | Type | Before | Now | Where |
|---|---|---|---|---|
| OD1 | Limitation | The signer of a letter was chosen in a form | Only a named signer signs, in the own name and once, with one button | Letter |
| OD2 | Improvement | The last day of an assignment ended at its first minute | It counts as a whole day, also for approvals | Assignments, approvals |
| OD3 | Limitation | A link written in a page could go to any address | Same site and https; any other address is not a link | Pages, notes, menus |
| OD4 | Limitation | Projects, meetings and files of a technical query followed the sign-in | They ask the edit right; who organised a meeting may still change it | Project, meeting, technical query |
| OD5 | Limitation | Three steps before closing a change, and sending a document for review, named no role | The roles of the MOC menu; the edit right of engineering documents. Buttons show only to them | Change request, engineering document |
| OD6 | Improvement | A change of a high risk could not record its implementation | It can, and then only who gives the senior approval closes it | Change request |
| OD7 | Improvement | Nobody could confirm or reopen an answered technical query | The discipline that raised it does; a reopened query waits for the discipline that answers | Technical query |
| OD8 | Improvement | The head of a maintenance discipline had no right to hold a work order, against the definition | They have it; an administrator can take it back | Work order |
| OD9 | Limitation | Recording a calibration followed the sign-in | It asks the right to edit equipment | Instrument |
| OD10 | Improvement | The buttons of a row in an import review, and other updates with a fixed value, were refused as "required" | They work | Import review |

## Easy to edit (SCRUM-1433, 1552, 1551)
| Id | Type | Before | Now | Where |
|---|---|---|---|---|
| EE1 | Improvement | A value of a list could not be deleted, and a rename lost its records | An unused value is deleted; a value in use keeps its code, its title stays free | Lists of values (risk, strategy) |
| EE2 | Improvement | Activity, standard, evaluation profile and limit, inspection, crew, alarm, cause and effect, draft contract document: a typing mistake stayed | "Edit" on the row, with the right of its module | Their lists |
| EE3 | Improvement | A line of a draft receipt or store requisition stayed as typed | "Edit"; of a requisition also "Delete", both only in a draft | IRN, store requisition |
| EE4 | Improvement | A line of a draft FMEA, of a draft RCM or of a recipe could not be removed | "Delete" with the edit right; an FMEA line that a decision uses stays | RCM and FMEA, recipe |
| EE5 | Improvement | Evidence of a draft assessment and the invitation in a draft tender could not be taken back | They can | Criticality assessment, tender |
| EE6 | Improvement | Minimum, maximum and reorder point of a stock were shown and could not be set | "Limits" on the row, for who edits the master data of the store | Material, stock by warehouse |
| EE7 | Improvement | Findings without an evaluation had no list | A filter "Condition"; choose "Not evaluated" | /p/findings?condition=NotEvaluated |
| EE8 | Limitation | The upper value of an evaluation limit or inspection was compared with the lower one only when added | Also when changed | Evaluation limit, inspection |
| EE9 | Improvement | The forms of a row of a vendor document opened as pages | They open in a dialog; the buttons of the row stand as icons with their names | Vendor document: submissions, files, comments |
| EE10 | Improvement | Two statuses were joined with the mouse only | Also with the keyboard: C on the plus sign, Enter on the other box | Definition editor, workflow |
| EE11 | Improvement | A notification was written in the language of the person who caused it | In the language its receiver reads the program in; until that is known, as before | Change the language, let another user send a task |
| EE12 | Limitation | A rule, a line or an import check that could not be worked out (a text where a number belongs, a division by zero) was passed over | The save or the row is refused with a text, and the log names the rule | Forms and imports |
| EE13 | Improvement | Some quantities and design values took two decimals though the program keeps three, or took four and lost one in silence | Each field takes exactly the decimals that are kept | Production output, purchase order line, instrument |
| EE14 | Limitation | A manufacturer data book was changed with the right to see it | Changing it asks the right to edit engineering documents | Manufacturer data book |
| EE15 | Improvement | The counts "pending" and "under review" of engineering documents left out the documents in the review between disciplines | They count them, so the numbers may be higher | Documents dashboard, discipline workspace, home |
| EE16 | Improvement | A refusal of a purchase order or a contract showed the stored word of the status | It shows the title of the status in the language of the user | Purchase order lines, notice to proceed, contract value change |
| EE17 | Improvement | The list of equipment had no file to download | It has an Export button; the file has the columns the list shows, also a field added in the editor | Equipment list |
| EE18 | Improvement | A text field shown in a list by the editor was not found by the search box of that list | The search box finds it once it is published | Definition editor, Lists and forms |
| EE19 | Improvement | In the editor the names of the lists, the forms and the workflows above their parts led to an empty page | Each opens its list, form or workflow | Definition editor |
| EE20 | Improvement | The line of a goods receipt that receives an order line could be changed to another material, so the order counted the wrong one as received | Its material stays; a line added by hand can still be changed | Goods receipt, tab Lines, in Draft |
| EE21 | Limitation | A line of a store requisition raised for a work order could be changed to another material or to more than the work order needs | Its material stays and its quantity can only be lowered; more goes on a line of its own | Store requisition, tab Lines, in Draft |
| EE22 | Improvement | Approving a contract change without a value emptied the current value of the contract, and a change of a completed contract could still be approved | The current value stays; only a change of a signed or effective contract is approved | Contract, tab Revisions |
| EE23 | Improvement | Everyone saw the buttons of a meeting, and some were refused after filling in the form | Only who may change the meeting sees them | Meeting details |
| EE24 | Improvement | Two people who saved the same number at the same moment could both succeed | The second one is told that it exists | Every form with a unique field |
| EE25 | Improvement | A user without an employee could approve what they had started | They are refused as everyone else | Every workflow with separation of duties |
| EE26 | Improvement | Inspections, the discipline workspaces, the gaps and the suggested links of the relationships said "Could not load" for everybody | They open for whoever holds the right | Inspections, Discipline workspaces, Relationship explorer, Equipment passport |
| EE27 | Limitation | An account restored by an administrator could go on without a new passkey | It registers a new passkey first; `Fido2:RequireAfterRecovery` = false turns this off for an installation without https | Sign-in after an account recovery |
| EE28 | Improvement | Lists such as ITP, NCR, MOC, document revisions, shift handovers, My work, All work, the MDB, the part catalogue requests and the calendar had an Actions column with Open only | The number (or the title) is the link to the record and there is no Actions column; a part catalogue request without a number shows # and its id, and is edited from its own page | The lists named here |
| EE29 | Improvement | The executive KPI page said "No data" for every indicator | It shows the indicators of the last 30 days, or of the dates asked | Executive KPI dashboard |
| EE30 | Improvement | Quick Setup showed steps as Blocked or Not started although their data was there, and no total | Each step shows its real state and the first row the progress | Quick Setup |
| EE31 | Improvement | The groups of tags without a class all said "no pattern", and every equipment counted as rated in the strategy coverage | The groups show the pattern of the tag; only equipment with a criticality counts as rated | Equipment classification, Strategy coverage |
| EE32 | Improvement | The draft of a module could not be published or reset from its form | It is published and reset like a model | Definition editor |
| EE33 | Improvement | The menu More actions opened behind the list below it | It opens over the list | Task backlog, details pages with a list |
| EE34 | Improvement | The tiles in a tab stood one under the other, and decimals were aligned to the left | Tiles stand side by side; all numbers are aligned the same way | Project controls report, every list with decimals |
| EE35 | Improvement | On a phone the title of a record was cut to one letter | The whole title stands first, the number and the badges under it | Details pages on a phone |
| EE36 | Limitation | A named signer could also sign a letter that was a draft, returned, rejected or closed | Signing is refused with a message until the letter is in approval again | Letter details |
| EE37 | Limitation | Everybody who could read a letter could mark its referrals as read or completed | Only the receiver finds and may use these buttons: the named person, or the department when no person is named | Letter details, referrals |
| EE38 | Improvement | After a line of a store requisition was removed, nothing said that the need of the work order is open again | The message names the work order | Store requisition details |
| EE39 | Improvement | The scope of a responsibility was typed as a number | Department, discipline, maintenance group or team is chosen from a list of names | Procurement responsibility |
| EE40 | Improvement | The list of engineering documents offered Edit and Delete to everybody and refused afterwards | The buttons are shown only to those who may use them | Engineering documents |
| EE41 | Improvement | The list of barcodes had a column Actions that was not there earlier | The column is hidden; "Show the Actions column" in the definition of the list brings it back | Barcodes |
| EE42 | Improvement | Twelve more lists had a column Actions only to open the record | The name or number is the link | Dashboard (needs attention), Quick Setup, Engineering dashboard, Strategy coverage, Relationship explorer, Definition editor (modules, screens, problems), details of a letter, an equipment and a criticality assessment |
| EE43 | Limitation | A program outside PEMS read and wrote records at `/api/{module}/{model}` | These addresses are gone; the one address is `/api/v1/...`, one standard for every model (versions of a row, repeated create, lists by cursor). The help "REST API" says how | Programs that use the API |
| EE44 | Improvement | Nothing told which version of PEMS runs | The version is the tooltip of the name at the top; version and build date are on the page Database Update and in the log of the start | Every page, Database Update |
| EE45 | Improvement | During an update the site did not answer, and a failed start ended the program | The site answers at once with a page that says what is going on, and opens by itself; after a failure it stays with the reason, and the details are in the log | Every page, at a start |
| EE46 | Limitation | A database newer than the program, or one with unknown tables in place of ours, gave a warning and the program opened | The program stays closed and changes nothing, until the right version is started | Start |
| EE47 | Limitation | `/health/database` said 200 also when the last installation of definitions told a problem | It says 503 `DefinitionsNotComplete`; the page Database Update names the problem | Monitors and deployments |
| EE48 | Limitation | A package made earlier (with `manifest.json`) could be read | It is made again; the new package has one signed list | Migrator center |
| EE49 | Limitation | The package panel signed a package with a key from the settings | The program has no signing key. The panel gives an unsigned package, which the vendor tool signs; packages of definitions still work unsigned | Package panel |
| EE50 | Improvement | Nothing said whether a server is right for PEMS | System Monitoring, Checks of the server (or `PEMS.Web.exe check`): what is good, what to note, what stops, and what to do | System Monitoring |
