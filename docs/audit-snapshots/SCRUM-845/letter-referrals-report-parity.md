# SCRUM-845 my referrals and cartable report: parity manifest

Re-audit of 2026-12-02 under the owner rules of 2026-12-01 (restore only what the baseline had; take what is really better, otherwise stay close to the baseline). The referral actions themselves (complete, mark read, refer) are on the letter page: `letter-details-parity.md` LD-14.

## Environment ledger

| Side | SHA | Build | Address | Database | Fixture | User | Language | Viewport |
|---|---|---|---|---|---|---|---|---|
| Reference | `1cb3670a` | `wt-old` Release | `http://127.0.0.1:5102/Letter/MyReferrals`, `/LetterCartable/Report` | `PEMS_AUDIT_OLD` | `rb-fixture-3` | audit `admin` | en | desktop |
| Current | `bad9f7f7` + this branch | `PEMS-wt-rebase` Debug | `http://127.0.0.1:5103/p/letter-my-referrals`, `/p/letter-cartable-report` | `PEMS_AUDIT_REBASE` | `rb-fixture-3` | audit `admin` | en | desktop |

## My referrals

| ID | Baseline item | Current | Translation | Verdict |
|---|---|---|---|---|
| MR-01 | List of the letters referred to me: type, number, subject, date, status, View | entity list with the same columns and Open | none needed | Equivalent (both list RB-IN-004 "Fixture incoming from client", Registered) |
| MR-02 | Heading with the count; empty text | page title and the grid's row count and empty state | none needed | Equivalent |

## Cartable report

| ID | Baseline item | Current before this slice | Translation | Verdict |
|---|---|---|---|---|
| CR-01 | From / to filter (last 90 days by default, at most two years) and a link back to the correspondence | page filters and the back button; the operations keep the same range rules | none needed | Equivalent |
| CR-02 | Personal figures: received, unread, sent, open, overdue and completed referrals, average referral days | seven tiles of the dashboard template | none needed | Equivalent |
| CR-03 | Response SLA: breakdown donut and its hint | donut, no hint | text block under the heading (`content-blocks`) | Restored (hint) |
| CR-04 | SLA figures: response required, average response days, open and overdue, on-time rate (gauge) | none | four more tiles of the same template, fed by the same `LetterPage.Report` row (`responseRequired`, `avgResponseDays`, `openOverdue`, `onTimePercent`) | Restored (the on-time gauge is a tile with the same percentage) |
| CR-05 | Received by month; by discipline | bar and horizontal bar charts | none needed | Equivalent |
| CR-06 | Subordinates (from the organisation chart) with their figures and a hint; shown only when there are subordinates | related table, always shown, no hint | hint text block | Restored (hint); an empty table instead of no section is Equivalent |

## Backlog

Nothing new found in this slice.
