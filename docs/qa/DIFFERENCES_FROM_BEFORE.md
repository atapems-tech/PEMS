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
| S11 | Limitation | Buyer's queue: Open first, then all decided together, newest first | Open, Dismissed, Converted, Accepted, each newest first | accept? |
| S12 | Limitation | The accepted, rejected and held quantities were sent in one form | recorded per line, then sent: one more step | accept? |
| S13 | Limitation | Refusals named the status, line or quantity | the general text of the engine | accept? |
| S14 | Limitation | Sorting the buyer's queue by requisition sorted by the number | it sorts by the requisition record (oldest or newest first) | accept? |

## Warehouse (B1: SCRUM-1059, 1060, 1066)
| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| W3 | Improvement | Finishing an intake did not check the Complete action | it checks it | - |
| W4 | Limitation | A calculation without new input left the revision of a recommendation as it was | the first run after the upgrade raises the revision of each live recommendation once, with a history row; status and dismissals stay | accept? |

## Item master (B2: SCRUM-1067, 1069, 1070)
| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| P1 | Improvement | The section filter of the report compared the wrong field | it works | - |
| P4 | Limitation | A list of the report above 50,000 rows was cut with a note | the report is refused with the text to narrow it | accept? |
| P8 | Improvement | Generating a number was refused when someone had changed the request since the page was opened | it works: only the number is written | - |
| P9 | Limitation | A new try of the route that was still blocked also updated the reason kept on the request page | the new reason is in the refusal text; the page keeps the first reason | accept? |
| P10 | Limitation | A first-version request in approval was open for the assigned person or the approvers of its step | it is open for the people the rule of that step finds today; only when nobody holds the step it is blocked | accept? |
| P11 | Improvement | A user without a part catalogue right could open the empty report page | the page is refused | - |

## Assets and organization (B3: SCRUM-1086, 1106, 1108, 1111)
| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| A1 | Improvement | Equipment lists did not fill area, criticality, location | they do | - |
| A2 | Improvement | The vendor document list of the equipment page left the sequence number, the planned date and the overdue mark empty | filled | - |
| A3 | Improvement | An employee was saved although the position was refused | nothing is saved, one transaction | - |
| A4 | Improvement | An organization file without the parent column cleared the parents | it keeps them | - |
| A5 | Improvement | An unreviewed tag scan was lost | it stays as a batch | - |
| A11 | Limitation | Old uploads of the equipment, location and assignment imports stayed as history, and an upload waiting for review could be reviewed | the update removes the old import tables: a waiting upload is kept as a discarded batch with the note to upload the file again, and the history of finished old uploads is gone; the imported equipment and locations stay | accept? |
| A12 | Improvement | The requisition list of the equipment page always showed 0 quotations | it shows their number (0 for a reader without the requisition right) | - |
| A13 | Improvement | The changes list of the equipment page showed risk and status as stored English codes | their names in the reader's language | - |
| A15 | Limitation | A PDF tag scan was reviewed on its own page and listed with the equipment imports | it is reviewed on the general import page: tags start unchosen, the discipline is chosen at upload, and it is not in the equipment imports list | accept? |
| A17 | Limitation | The list of tag patterns without a class (equipment classification) had a group for equipment with a blank tag and read letters of any alphabet in the second part of a tag | blank tags are left out; only the letters A to Z count as a pattern | accept? |
| A18 | Limitation | A location whose parents form a loop, or an invalid parent, was refused with its own text for each case | one general text for each engine rule; the tree is at most 20 levels deep | accept? |
| A19 | Limitation | A list could be sorted or filtered by a worked-out column (for example overdue) at any size | up to 5,000 rows; above that the list asks for another filter first | accept? |
| A20 | Limitation | In the organization import a position code could be repeated when the rows agreed | the repeat is left out with a warning; if the first line has no holder and a later repeat has one, that is an error | accept? |

## Correspondence, part 1 (B4: SCRUM-1080, 1082, 1130; PR 1357)
| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| C1 | Improvement | Only administrators could register incoming letters (fault since the conversion) | everyone with the create right | - |
| C4 | Improvement | 200 members for employees and parties together | 200 for each list | - |
| C5 | Limitation | Reminders up to two calendar years ahead | 730 days | accept? |
| C7 | Limitation | An unknown colour became grey | it is refused | accept? |

## Correspondence, part 2 (B4: SCRUM-1080, 1082; cartable settings, personal rules, lists of the letter page)
| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| C8 | Improvement | Lists sorted by their number column failed with a database error (ten lists: transmittals, IRN, stock, store requisitions, item imports) | they open; no lost right or row | - |
| C9 | Improvement | The compact row height of the letter list was shown in the settings but not kept | it is kept | - |
| C10 | Limitation | A page size outside 20-100 became 50 | it becomes the nearest limit | accept? |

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
| C18 | Limitation | An export above 5,000 letters was cut without a word | it is refused; narrow the filters | accept? |
| C19 | Limitation | An old bookmark /Letter/Export kept its filters | it exports without them | accept? |
| C20 | Limitation | The text below several quotes of a referral letter was found | below one quote only | accept? |
| C22 | Limitation | "Send reminders" counted referrals and answers apart | one total | accept? |
| C23 | Limitation | With reminders switched on: sent at 07:30 | sent at the time of all reminders (07:00) | accept? |
| C24 | Limitation | A refused status change of a letter had a sentence per case | the general text of the engine | accept? |

## Production and quality (SCRUM-1363): the job noted no visible difference; not checked line by line.

## Reliability (B5: SCRUM-1083, 1084, 1085, 1089, 1090; relationship part of 1349)
Checked against the code of main on 2026-12-24. R3 is gone: the refusals of the FMEA and RCM add actions are fa and en now (main had them in English only).
| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| R1 | Improvement | The intelligence parts of the equipment page asked for no permission | Equipment.View | - |
| R2 | Improvement | Suggested links were visible to whoever opened the equipment page | Relationship.View | - |
| R4 | Limitation | The trend of a point showed its first 2,000 readings of the range, whatever the total | the same, but a point with more than 50,000 readings in all is refused | accept? |
| R5 | Limitation | Simulation took any number of runs | at most 100,000 runs and 5 million steps; other numbers for the same input than before, repeatable as before | accept? |
| R6 | Limitation | A refused link named the requisition or equipment that is linked already | one text for every reason, fa and en | accept? |
| R7 | Improvement | The next due date of condition monitoring on the equipment page came from one strategy, not always the first due | the earliest date of all its condition strategies | - |
| R8 | Improvement | Two people assessing one equipment at the same moment: the second got a refusal in Persian only | a refusal in fa and en; any other action that loses such a race is refused the same way instead of failing | - |
| R9 | Limitation | A requisition the page already showed for another reason was not suggested again | it is suggested too when its number is written on the equipment | accept? |
| R10 | Improvement | A criticality recorded by the quick assessment had no "created by" | it is filled | - |
| R11 | Improvement | The detail text of a nonconformity or a change request in the relationship explorer was in one language | in the language of the reader, as on the equipment page | - |
| R12 | Improvement | The box of the start record in the relationship explorer always said "not found" | it shows the record the lists start from | - |
| R13 | Limitation | The chat assistant told any user the records linked to the equipment, document or vendor a question names | only users who may open the relationship explorer (Relationship.View); the others get the general answer | accept? |

## Work orders, maintenance, strategy (SCRUM-1350)
| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| M1 | Improvement | The request list stopped at 50 rows | pages through all | - |
| M2 | Improvement | Separation of duties could be switched off by configuration | always on, an override is logged | - |
| M3 | Improvement | "Changed by" of a conversion was empty | it is filled | - |
| M4 | Improvement | An old duplicate that does not run blocked planning | it does not | - |
| M6 | Limitation | A location choice read "C A / B / C", any number of them | it reads "A / B / C", at most 20,000 choices | accept? |
| M9 | Limitation | Submit was one click | it goes through the step form | accept? |
| M13 | Improvement | The equipment and team columns of the work order lists offered a sort that was refused | they sort and filter | - |
| M14 | Improvement | A plan generation could leave a work order without its workflow; one failing plan stopped the others | order and workflow start are one transaction; the others go on and the answer names the failed plan | - |
| M15 | Limitation | A generation run took any number of due plans | more than 20,000 due plans in one run are refused | accept? |
| M16 | Improvement | The right to create a work order from a request was missing for roles that had it (regression of an earlier conversion) | repaired | - |
| M17 | Improvement | A discipline review with one reviewer could not be answered with a note | it can; an objection asks for an explanation | - |
| M18 | Improvement | A blocked step of a work order said why only after the click | the reason stands at the step before the click | - |
| M19 | Improvement | The refusals of the release (permit, isolation, gas test) were partly in English on the Persian page | in the language of the reader | - |
| M20 | Limitation | The completion form hid the failure fields for preventive work | they are always shown, marked for corrective and emergency work | accept? |
| M21 | Limitation | The planned window of a work order was one line "from - to"; the head showed a line of workflow warnings | two fields; no warnings line | accept? |
| M22 | Limitation | The change log named a reopening with a word of its own | it stands under the part "Work order" | accept? |
| M23 | Limitation | Several origin warehouses at a return, or no stock: longer texts with the list of places | shorter texts that say what to do | accept? |
| M24 | Limitation | A user account without an employee saw an explanation in "my work orders" | the list is empty | accept? |
| M25 | Improvement | My Work listed steps the user has no permission for | only steps the user may take | - |
| M26 | Improvement | The refusals of a labour entry were in Persian only | they are in the language of the user | - |
| M27 | Limitation | A labour entry named an unknown and an inactive employee with two messages; the right was checked first | one message for both; the right is checked last, so a user without it may see another refusal first | accept? |
| M28 | Limitation | The failure modes of the completion form with the same place in the order came by name | they come by code | accept? |
| M29 | Improvement | The same discipline sent twice in a review request made two requests | it is refused | - |
| M30 | Limitation | A reopening was written in the change log as "Reopen", status "Closed", with the stage it went to | it is written as "Edit", status "Completed", value "Completed" | accept? |
| M31 | Limitation | A work order that was started on the first version of its workflow and is still running could be issued and started in one action | it takes the steps issue and start one by one | accept? |
| M32 | Limitation | Stages an administrator had added to the work order workflow on the administration page were used | they are not; the stages are in the definition of the flow | accept? |
| M33 | Limitation | A user without the right to release or complete saw only "not allowed" | the page shows the open conditions first and refuses the step at the click | accept? |
| M34 | Limitation | When a permit type had several active rules, the first one decided whether a gas test is needed | one rule that asks for it is enough | accept? |
| M35 | Improvement | Completing an order of the old kind did not write the failure effect; cancelling one left its review open | the effect is written, the open review is cancelled | - |
| M36 | Improvement | Old broad rights of the work order stages stayed in the workflow tables | they are removed once, at the first start | - |
| M37 | Limitation | A refused release listed its reasons on separate lines | one text with bullets | accept? |
| M38 | Limitation | A refused material request said why for each line; an accepted one wrote one line in the audit log | "nothing to request" as one text; one audit line per demand; all or nothing | accept? |
| M39 | Limitation | Opening or changing a deleted row named the kind of the row | one general text: the record no longer exists | accept? |

## Maintenance strategy (SCRUM-1350, e13)

| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| T1 | Limitation | A refused strategy form listed every broken rule in one line | It shows the first broken rule, at its field; the next one after that is put right | accept? |
| T2 | Improvement | A number or date the form could not read was saved as empty | It is refused with a message | - |
| T3 | Improvement | Saving the edit form cleared the condition monitoring point of the strategy | It is kept, also on a new version | - |
| T4 | Improvement | The history listed changes that were none (2.50 and 2.5, date formats) | Only real changes, dates as 2026-12-24 | - |
| T5 | Limitation | Moving assignments at activation had no limit | Refused above 2,000 tags | accept? |
| T6 | Limitation | The bulk assignment page searched a tag register of any size | It is refused when there are more than 50,000 active tags | accept? |
| T7 | Limitation | An assignment that could not be saved said that it was rolled back | It is rolled back the same way, with the general message of a failed save | accept? |
| T8 | Improvement | The tags left out were named in no order | Missing tags first, then by tag number | - |
| T9 | Improvement | A strategy or tag workbook was checked and written in one form; the check was lost after some minutes | It is staged: the rows are reviewed, left out or kept, and committed later; the file is kept, and a list shows the recent imports | - |
| T10 | Limitation | The error list of an import named every broken rule of a row | It names the first broken rule of a row; the next one after that is put right | accept? |
| T11 | Improvement | At the commit of a tag workbook, tags that could not receive the strategy were counted as accepted | They are refused in the review, or counted as left out | - |
| T12 | Limitation | An import read a workbook of any number of rows up to 5 MB | At most 20,000 rows; a strategy still takes 2,000 tags in one go | accept? |
| T13 | Limitation | A StrategyId that is no number had its own message | It gets the message for a strategy that is not approved or active | accept? |
| T14 | Limitation | The downloaded templates were named rcm-strategies-template and rcm-assignments-template | strategy-import-template and strategy-assignment-import-template | accept? |
| T15 | Improvement | The coverage page listed any 100 critical tags without a strategy, and its figures could be 10 seconds old | The first 100 by tag number, figures of the moment; the file name of the CSV carries the date | - |
| T16 | Limitation | The coverage page read a tag register of any size | It is refused when there are more than 50,000 active tags | accept? |

## Workspace, home and reports (B6: SCRUM-1087, 1092, 1094, 1101, 1102, 1103, 1117)

| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| H1 | Limitation | The figures of the engineering, work order and operations reports were shown to every signed-in user | they ask for the View right of the module (EngineeringDocuments, WorkOrder, Production), as the VDR report does | accept? |
| H2 | Limitation | A custom range without both days gave an error text on the operations report | the tiles show zero | accept? |
| H3 | Improvement | The procurement pipeline showed one purchase order of a contract, and stopped at 5,000 tenders | it lists all purchase orders of the contract | - |
| H4 | Improvement | The contract status of the pipeline was an English code | it is shown in the language of the user | - |
| H5 | Improvement | The home widget "Recently created documents" showed document names to every signed-in user | it shows them only to users with the view right of documents | - |
| H6 | Improvement | The quick setup page was partly English and had no link for some steps | it is Persian and English; equipment, materials, documents and maintenance master data have links | - |
| H7 | Limitation | The home table of disciplines showed discipline names to every signed-in user | the names need the right to read them; the counts stay for all | accept? |
| H8 | Improvement | The statuses of the requisitions on the executive dashboard were partly English codes | they are shown in the language of the user | - |
| H11 | Limitation | The search showed a letter that was public or internal, or referred to the user, in every state, drafts too | it shows the letters the user may open | accept? |
| H12 | Limitation | The search showed documents and revisions of the own discipline to every signed-in user | the view right of documents is needed; form pickers are as before | accept? |
| H13 | Limitation | A person could be found in a form by e-mail address, and the hit showed the job title | only for users with the right to read these fields | accept? |
| H14 | Limitation | The search showed inactive contracts and requisitions, and marked spare parts with low stock | inactive ones are not found; the mark is not shown | accept? |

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
| IN5 | Limitation | With the reliability module switched off, the KPI pages left only the reliability figures empty | The KPI pages show no figures at all, because the targets and the fleet figures are in that module | Decide only if an installation runs without reliability |
| IN6 | Limitation | A target written as "5." or "+5" was accepted | "Enter numbers only." is shown; 5, 5.0 and .5 are accepted | accept? |
| IM1 | Improvement | The result of the employee and instrument import gave only counts | It also names the first five lines with a problem and why | - |
| IM2 | Improvement | A calibration interval that is not a number was silently left empty | The line is named as a problem | - |
| IM3 | Improvement | The role matrix showed the import center as hidden for some roles that did see it | It shows the same as the menu | - |
| IM4 | Limitation | An instrument row without a type was created with an empty type | The line is refused, as on the instrument form | accept? |
| IM5 | Limitation | A tag that stands on two active equipment took the first one | The line is refused: nothing is guessed | accept? |
| IM6 | Limitation | The page Import preview and its two actions | Nothing opened it any more; imports with a review use the staged import | accept? |
| BA1 | Improvement | Scanning a disabled, revoked or replaced code | The answer says that the code is disabled or revoked; before it gave only the error code | - |
| BA2 | Improvement | Bulk barcodes when every chosen equipment has one | The page says so; before it led to an empty label file | - |
| BA3 | Limitation | Print count of a bulk run | A new code counts its first print when it is made; opening the label sheet again no longer adds a print | accept? |
| BA4 | Improvement | Filter "discipline" of the bulk page | It lists the disciplines that have active equipment, not every discipline | - |
| BA5 | Limitation | Bulk barcodes | At most 1000 equipment in one run (the page itself shows 200) | accept? |
| AI1 | Improvement | Of an approved or rejected AI tag or specification only the time was stored | Who decided is stored too | - |
| AI2 | Improvement | The AI intake queue got only the 100 newest files | It shows up to 5000 files and sorts and filters on every column | - |
| AI3 | Limitation (closes a gap) | Any signed-in user could open the AI details of any stored file by its number on the intake review page | Only a file of the intake queue opens there | accept? |
| AI4 | Improvement | The refusals of the table review were in Persian only | They follow the language | - |
| AI5 | Improvement | The AI looked for uploaded files in the public web folder, but they are kept in the protected storage, so the analysis failed with "file not found" | It reads them from the protected storage | - |
| AI6 | Improvement | The links proposed after routing could name records the user may not see | Only records the user may see are proposed | - |
| AI7 | Limitation | A failed AI analysis was tried again by the background service | The failure and its reason are noted at once; the file waits for a person | The person starts it again on the OCR queue page |
| AI8 | Improvement | A file that already had a record could be routed again and got a second record | The second routing is refused | - |
| AI9 | Improvement | The table staged for review was read by the AI a second time | The rows shown are the rows staged (one reading is kept for ten minutes) | - |
| AI10 | Improvement | The insights page asked the AI model for each of its parts, also for the plain figures | The figures come at once; only the summary waits for the model | - |
| AI11 | Limitation (closes a gap) | The AI search, the delay insights and the assistant showed documents to any signed-in user | They use only the documents the user may see (engineering documents, vendor documents) | accept? |
| AI12 | Limitation | The assistant got every linked record of an equipment or document as text | It gets the first 1000 characters of each list | accept? |
| AI13 | Improvement | The suggestion of an NCR pattern and the errors of the assistant were in Persian only | They follow the language | - |
| AI14 | Limitation | The suggestion of an NCR pattern repeated the number of NCRs | The number stands in its own column only | accept? |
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
| TR2 | Limitation | A new transmittal took any number of documents and recipients | Up to 1,000 of each; the To text shows the first 1,000 letters of the names | accept? |
| MDB1 | Limitation | The vendor, equipment and purchase order lists of a new data book held every row | They hold the first 5,000 in the order of the name or number | accept? |
| DW1 | Improvement | The workspace of a switched-off discipline showed 0 in every total | It shows its real totals | - |
| OCR1 | Improvement | The OCR queue showed the newest 2,000 files | It shows all of them, page by page | - |
| ENG1 | Limitation (closes a gap) | The engineering dashboard showed its figures and document numbers to any signed-in user | It asks the right to view engineering documents. With that right it shows the same figures as before | accept? |
| ENG2 | Limitation | A user held to one discipline who chose another one still saw the own one | The lists then hold only the documents without a discipline | accept? |
| ENG3 | Limitation | The health and risk scores rounded an exact half to the even number (52.5 to 52) | They round it up (53) | accept? |

## Engineering documents (B8a: SCRUM-1132, 1133, 1135)

| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| ED1 | Improvement | The status links and filters Frozen and Overdue found nothing in the document list | They find the frozen and the late documents | - |
| ED2 | Limitation (closes a gap) | The revisions page showed the revisions of every document to any signed-in user | It asks the right to view engineering documents. With that right it shows the same rows as before | accept? |
| ED3 | Limitation (closes a gap) | A file of any document could be deleted by naming its number, with the edit right | The file must belong to the named document | accept? |
| ED4 | Limitation | The refusals of a frozen document named its number | They say that the document is frozen, without the number | accept? |
| ED5 | Limitation | The list and register could be sorted and filtered on status, delay and discipline for any number of rows | On these worked-out columns up to 5,000 rows | accept? |
| ED6 | Limitation | Saved column views of the list and the register | They must be saved again: some columns have new names | accept? |
| ED7 | Improvement | The exports held the stored English status | They hold the status text in the language of the user | - |
| ED8 | Limitation | The name of an export file held the date and the time | It holds the date | accept? |
| ED9 | Limitation | A blank revision number was shown as 00 | It is shown blank | accept? |
| ED10 | Limitation (closes a gap) | The approval page showed the waiting documents and the last steps to any signed-in user | It asks the right to view engineering documents | accept? |
| ED11 | Limitation (closes a gap) | The approval page let an engineering manager approve a document of another discipline | It asks the own discipline, as the page of the document does, unless the user may approve all disciplines | accept? |
| ED12 | Improvement | A document that was returned with Revise & Resubmit could not be sent again | It can be sent again. Sending a document asks the right to view engineering documents | - |
| ED13 | Limitation | The refusals of a document on hold named its number | They say that the document is on hold, without the number | accept? |
| ED14 | Improvement | The letters of a rejection and of an issue kept the employee number as the writer, which could point to another user | They keep the user who took the step | - |
| ED15 | Limitation | The history had a line for each answer of a discipline and a column for the decision | The answers stand in the IDC table; the history shows the steps of the document | accept? |
| ED16 | Improvement | The review pages: approving a proposal that no longer exists did nothing without a word | It is refused with a message | - |
| ED17 | Improvement | The pages of the document intelligence showed the English stage name only | They show the stage in the language of the user | - |

## Quality control asks the Inspection rights (SCRUM-1367)

| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| QR1 | Improvement | Any signed-in user could read the inspection plans, their lines, the nonconformity reports and the KPI page | Only holders of Inspection.View: by default MaintenanceEngineer, QAManager, EngineeringSupervisor, EngineeringManager, Viewer (and SystemAdmin). Every other role loses it, for example ContractManager (who also loses the menu link), DisciplineEngineer, DocumentController | accept? |
| QR2 | Improvement | Any signed-in user could create a plan, a line or a report, notify a hold point, record an inspection and a disposition | Only holders of Inspection.Create. Viewer reads only | accept? |
| QR3 | Improvement | Any signed-in user could approve a plan and close a report | Inspection.Approve or the role QAManager. MaintenanceEngineer can no longer do either | accept? |
| QR4 | Improvement | A new disposition on a closed report, which reopens it, was open to any signed-in user | It asks what closing asks: Inspection.Approve or QAManager | accept? |
| QR5 | Limitation | The relationship explorer offered Open on a plan or report to all its readers | Open shows only with Inspection.View; the lists stay | accept? |
| QR6 | Limitation | A reader of a contract could open "New ITP" from the contract page | The link still shows, but the form refuses who lacks Inspection.Create | accept? |
| QR7 | Limitation | The links of the plan and report pages stood in one list | They stand in groups, each shown to who may use it | accept? |

## Engine catalog and default access (SCRUM-1348, 1377)

| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| EC1 | Limitation | Sending a replenishment demand wrote an audit row named "Raise" | The record engine writes its own row for the created demand | accept? |
| EC2 | Improvement | A shipped list row whose required code did not exist was skipped without a word | It is still skipped, and the publish report names it | - |
