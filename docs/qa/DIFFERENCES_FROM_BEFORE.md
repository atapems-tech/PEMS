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
