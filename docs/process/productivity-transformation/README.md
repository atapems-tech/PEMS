# Productivity and transformation: reference procedures and module

Status: 2026-12-03. Generic and neutral: no organization, site, person, code prefix, award body or real record. Every text is in
English and Persian. The procedures here are the source of the in-app help articles; the module itself is data (ADR-0017).

## Files

| File | Content |
|---|---|
| [01-productivity-and-transformation.md](01-productivity-and-transformation.md) | Umbrella procedure: model, roles, sub-processes, boundaries, definitions, review triggers |
| [02-self-assessment-and-benchmarking.md](02-self-assessment-and-benchmarking.md) | EFQM 2025 self-assessment with RADAR, opportunities, assessment services, benchmarking, award decision |
| [03-continuous-improvement-and-savings.md](03-continuous-improvement-and-savings.md) | Improvement inputs, projects (PDCA / DMAIC), effectiveness, standardization, saving model and finance approval |
| [04-transformation-and-culture.md](04-transformation-and-culture.md) | Transformation portfolio with Kotter, ADKAR readiness, values and behaviour codes, redesign priority |
| [05-maturity-and-process-review.md](05-maturity-and-process-review.md) | Indicators, five-level maturity, status report, mapping to ISO 9001 and EFQM |

## The module as definitions

`PEMS.Persistence/Definitions/System/{kind}/core/`, three module keys:

| Module key | Issues | What it holds |
|---|---|---|
| `productivity` | SCRUM-968, 969, 975, 976, 977, 978 | 25 record types (self-assessment with computed RADAR scores, findings, checklist, working groups, assessment services, award decisions, benchmarking, inputs, projects with team, activities and standardization, saving estimate with computed model, change needs, programs with Kotter steps and indicators, ADKAR readiness with computed main gap and actions, values, behaviour codes, adherence, redesign candidates, project stages, list values); 6 workflows; permission set with 7 roles; 21 value lists; lists, detail pages, forms, reads, writes; menu; 5 help articles; synthetic sample rows |
| `maturity` | SCRUM-954 | Maturity criteria, maturity assessment with sub-process rows (lowest current level read), approval workflow, permission set, menu, sample rows |
| `indicators` | SCRUM-956 | Indicator bank with the common columns and periodic values, permission set, menu, sample rows |

Computed fields: criterion average, master-rule final score and points (and the period total out of 1000 as a read); target
attainment and success; the saving model (factor, gross, net, adjusted, payback, horizon); the ADKAR main gap; the redesign total.
Numbering: EA-, OFI-, BM-, BP-, IN-, NT-, SV-, TP-, RD-, MA-. Separation of duties: the two assessors differ (action rule);
approvals cannot be done by the initiator (workflow); the finance result has its own form that only finance can save.

Open (engine requests, not module code): approve and reject buttons on a record's detail page bound to its running workflow
(meanwhile through the workflow tasks); dependent stage options by approach; thresholds as settings (SCRUM-1007); a scoring grid
over records (SCRUM-1008); days between two dates in a computed field.

## Overlap with PEMS (main, 2026-12-03)

Verdicts: **covered** (reuse), **partial** (reuse plus a small addition in the named issue), **new** (new issue), **other process**
(belongs to a sibling process), **out of product** (organizational document, not a product function).

| Source part | PEMS today | Verdict | Issue |
|---|---|---|---|
| Procedure, process card, process map, work instructions | Help and knowledge base exist, content is code-seeded | new (reference text) | this folder; help articles `productivity-proc-01..05` |
| Database workbook (record structure) | Record types (ADR-0017, SCRUM-34) | new | all below |
| Units | `Department` | covered | - |
| Documents and references | Document control | covered | - |
| Follow-up actions (corrective, benchmarking, standardization, readiness) | `TaskItem` with `RelatedType` / `RelatedId` | covered | - |
| EFQM criteria, RADAR scoring, evidence checklist, strengths and opportunities, assessment services, award decision | Absent | new | SCRUM-968 |
| Benchmarking plan and report | Absent; lessons go to the shared lessons register | new | SCRUM-969 (lessons: SCRUM-961) |
| Improvement inputs, projects, closing report, standardization, change needs | Absent (`Project`, `MOC` are engineering records) | new | SCRUM-975 |
| Saving estimate and finance approval | Same model as the suggestion system | partial | SCRUM-976 on the shared estimate of SCRUM-966 |
| Transformation programs, Kotter steps, ADKAR readiness | Absent | new | SCRUM-977 |
| Values, behaviour codes, adherence | Absent; survey through the survey engine | new | SCRUM-978 (survey: SCRUM-984) |
| Process-redesign priority (criteria scoring) | Absent | new | SCRUM-977 (record type `productivity-redesign`) |
| Maturity model and assessment | Absent; shared by every process | new (generic) | SCRUM-954 (ERM SCRUM-972 to merge) |
| Indicators and periodic values, summary, quarterly trend | `KpiTarget` covers system KPIs only | partial (generic) | SCRUM-956 |
| Nonconformity and corrective action | Plan #232 (NCR / CAPA as dynamic processes) | other process | SCRUM-251 |
| Employee suggestions | Suggestion system | other process | SCRUM-966 |
| Strategic actions, master-plan rows | Strategy process | other process | SCRUM-951, 955 |
| Committees and working groups as governance bodies | External bylaw; `Meeting`, `Team` exist | covered by reference | - |
| Status report, work plan, master plan, audit replies, gap studies | - | out of product | - |
| Informal transformation concept papers | - | out of product | - |

## Rules for this folder

- Roles are generic (process specialist, process owner, excellence committee...). The customer's own titles replace them at implementation.
- Numbers in the procedures (thresholds, deadlines, factors) are settings, shown only as examples.
- EFQM 2025, RADAR, PDCA, DMAIC, Kotter, ADKAR and ISO 9001 are public models; their names stay.
- Sample rows are synthetic (`sample: true`): invented units, people (`demo.*`), partners, amounts (invented units) and years (2030+).

## فارسی

**وضعیت.** ۲۰۲۶-۱۲-۰۳. متن مرجع عمومی و خنثی و دوزبانه؛ منبع مقاله‌های راهنمای درون‌برنامه. خود ماژول داده است (ADR-0017): سه کلید
ماژول `productivity` (SCRUM-968، 969، 975، 976، 977، 978)، `maturity` (SCRUM-954) و `indicators` (SCRUM-956) با نوع رکورد، گردش‌کار،
مجوز، فهرست، صفحه، فرم، منو، راهنما و ردیف‌های نمونه‌ی ساختگی. باز: دکمه‌های تأیید و رد روی صفحه‌ی جزئیات (فعلاً از کارتابل گردش‌کار)،
فیلتر وابسته‌ی مرحله، آستانه‌ها به‌صورت تنظیم (SCRUM-1007)، جدول امتیاز روی رکوردها (SCRUM-1008)، فاصله‌ی دو تاریخ در فیلد محاسبه‌ای.
