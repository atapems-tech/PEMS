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
| S7 | Limitation | "Awarded to" showed vendor, value and currency | bid number, value and currency | removed in a63afa2c (next train): lookup `columns`, expression `grouped` |
| S8 | Limitation | Clarification answers showed date, name and the whole text, oldest first | the texts only, each cut at 60 characters, in alphabetic order | removed in a63afa2c (next train): list `template`, `order`, `separator` |
| S9 | Limitation | A vendor without a usable address was skipped once | the same for an empty address; a wrong one (such as "a@b") got a new Skipped row at every send | removed in a63afa2c (next train): text functions in `$expr` |
| S10 | Limitation | The page said "e-mail is off"; without e-mail or the Edit right there were no send buttons | no notice, the buttons showed and the send action refused | removed in a63afa2c (next train): `site.mail` in computed columns |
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
| A2 | Improvement | The document list of an equipment missed number, planned date, overdue | filled | - |
| A3 | Improvement | An employee was saved although the position was refused | nothing is saved, one transaction | - |
| A4 | Improvement | An organization file without the parent column cleared the parents | it keeps them | - |
| A5 | Improvement | An unreviewed tag scan was lost | it stays as a batch | - |
| A6 | Limitation | Count, path and location columns could sort and filter | they cannot | remove |
| A7 | Limitation | A taken position was shown in the import preview | found only at the commit | remove |
| A8 | Limitation | The import showed created and updated counts per assignment | no counts | remove |
| A9 | Limitation | A position code twice with the same data was allowed | always an error | accept? |
| A10 | Limitation | A new assignment without a date started at midnight | starts at the moment of the import | accept? |
| A11 | Limitation | Old uploads of the equipment, location and assignment imports stayed as history, and an upload waiting for review could be reviewed | the update removes the old import tables: a waiting upload is kept as a discarded batch with the note to upload the file again, and the history of finished old uploads is gone; the imported equipment and locations stay | accept? |

## Correspondence, part 1 (B4: SCRUM-1080, 1082, 1130; PR 1357)
| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| C1 | Improvement | Only administrators could register incoming letters (fault since the conversion) | everyone with the create right | - |
| C2 | Limitation | A reminder was hidden when its letter became closed to you | it stays, without number and subject | removed by the next part: the row rule follows the letter |
| C3 | Limitation | The edit form of a shared tag or group opened only with the right | it opens, the save is refused | removed by the next part: input `gate` of a one-row source |
| C4 | Improvement | 200 members for employees and parties together | 200 for each list | - |
| C5 | Limitation | Reminders up to two calendar years ahead | 730 days | accept? |
| C6 | Limitation | Delegates sorted by organization relation | by name | removed by the next part: input `byRelation` |
| C7 | Limitation | An unknown colour became grey | it is refused | accept? |

## Correspondence, part 2 (B4: SCRUM-1080, 1082; cartable settings, personal rules, lists of the letter page)
| Id | Type | Before | Now | Next |
|---|---|---|---|---|
| C8 | Improvement | Lists sorted by their number column failed with a database error (ten lists: transmittals, IRN, stock, store requisitions, item imports) | they open; no lost right or row | - |
| C9 | Improvement | The compact row height of the letter list was shown in the settings but not kept | it is kept | - |
| C10 | Limitation | A page size outside 20-100 became 50 | it becomes the nearest limit | accept? |

## Production and quality (SCRUM-1363): the job noted no visible difference; not checked line by line.
