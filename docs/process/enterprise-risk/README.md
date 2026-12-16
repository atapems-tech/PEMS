# Enterprise risk management: reference procedures / مدیریت ریسک‌های سازمانی: روش‌های مرجع

Status: 2026-12-03. These are the reference texts of the ERM process (SCRUM-953, 960, 962, 964, 971, 972, 973, 974). They are
generic and neutral: no organization, site, person, document code prefix or real record. Every number (scales, thresholds,
frequencies, deadlines) is a **setting** and only an example. The sample data in `fixtures/` is **synthetic**. The same texts ship
in the app as Help articles (`help-article/core/erm-procedure-01..07`). The module itself is built as definitions only (ADR-0017):
`PEMS.Persistence/Definitions/System/*/core/erm-*.json`.

وضعیت: ۱۴۰۵/۰۹/۱۲. این‌ها متن‌های مرجع فرآیند مدیریت ریسک‌های سازمانی هستند. متن عمومی و بی‌نام است: نام سازمان، سایت، شخص، پیشوند کد سند
یا داده‌ی واقعی ندارد. همه‌ی اعداد (مقیاس‌ها، آستانه‌ها، تناوب‌ها، مهلت‌ها) **تنظیمات** و فقط نمونه‌اند. داده‌های پوشه‌ی `fixtures/`
**ساختگی** است. همین متن‌ها در برنامه به‌صورت مقاله‌های راهنما می‌آیند. خود ماژول فقط با تعریف ساخته شده است (ADR-0017).

## Files / فایل‌ها

| File | Content (en) | محتوا (fa) |
|---|---|---|
| [01-enterprise-risk-management.md](01-enterprise-risk-management.md) | Umbrella procedure: principles, roles, process, indicators | روش اجرایی اصلی: اصول، نقش‌ها، فرآیند، شاخص‌ها |
| [02-framework-criteria-appetite.md](02-framework-criteria-appetite.md) | Context, risk sources, RBS, scales, appetite and tolerance | زمینه، منابع ریسک، RBS، مقیاس‌ها، اشتها و تحمل |
| [03-identification-and-assessment.md](03-identification-and-assessment.md) | Identification form, analysis, RPN, prioritisation | فرم شناسایی، تحلیل، RPN، اولویت‌بندی |
| [04-treatment.md](04-treatment.md) | Treatment strategies, action plan, residual risk | راهبردهای تیمار، برنامه‌ی اقدام، ریسک باقیمانده |
| [05-monitoring-and-reporting.md](05-monitoring-and-reporting.md) | KRIs, events and losses, periodic and monthly report, profile | KRI، رخداد و زیان، گزارش دوره‌ای و ماهانه، پروفایل |
| [06-governance-and-communication.md](06-governance-and-communication.md) | Risk committee charter, working groups, communication | منشور کمیته، کارگروه‌ها، ارتباطات |
| [07-internal-audit-and-maturity.md](07-internal-audit-and-maturity.md) | Internal audit, scoring, findings, maturity model | ممیزی داخلی، امتیازدهی، یافته‌ها، مدل بلوغ |
| [fixtures/sample-records.json](fixtures/sample-records.json) | Synthetic sample records, the source of the `erm-sample-*` demo rows | رکوردهای نمونه‌ی ساختگی، منبع ردیف‌های نمایشی |

## Overlap with PEMS (main, 2026-12-03) / همپوشانی با PEMS

Verdicts: **covered** (reuse, nothing new), **partial** (reuse plus an addition in the named issue), **new**, **other process**,
**out of product**.

| Source part | PEMS today | Verdict | Issue |
|---|---|---|---|
| Umbrella procedure, policy, appetite document, process card | Help Center | new: neutral reference text here and as Help articles | this folder, `erm-procedure-*` |
| Work instructions and forms of the source process | - | rewritten as neutral fa/en procedures; forms became record types and forms; no logo, name, code prefix or real data | this folder |
| Risk committee charter, working-group instructions | Documents fit document control (DCC) | covered (as documents) + reference text | #971 |
| Committee and working-group meetings, minutes | `Meeting` (platform entity) | covered: `erm-body-meeting` links a body to a platform meeting (`entity:Meeting`, in the catalog since SCRUM-1100) with the risk decisions | #971 |
| Domain risk (MOC, work request, vendor, asset criticality, RCM/FMEA) | Exists | covered (different subject, untouched) | - |
| Units, categories, RBS/OBS, criteria, appetite | - | new, built as definitions | #953 |
| Identification form, register, assessments, controls | - | new, built as definitions | #960 |
| Treatment actions and follow-up | - | new, built as definitions; a daily in-app reminder of an overdue action to its doer and follow-up owner (SCRUM-1210) | #962 |
| KRIs, events and losses | `KpiTarget` = fixed system KPIs only; shared indicator bank (SCRUM-956) | new, built as definitions; a KRI links an indicator of the bank; the process indicators are rows of the bank | #964 |
| Programme risk declaration, quarterly specialist report, report register | - | new, built as definitions | #971 |
| Maturity model, initiatives, roadmap | Generic maturity model (SCRUM-954: assessments, rows, criteria) | partial: ERM criteria as rows of the generic model; initiatives and roadmap new as definitions | #972 |
| Internal audit and ISO 31000 audit | Findings fit NCR/CAPA (#232); `record.createFrom` (SCRUM-1004) | new (audit, checklist, findings) + partial (CAPA reference) | #972, #232 |
| Monthly report, profile document, dashboards | KPI tiles, charts, export, heat map (SCRUM-1008) on main | dashboard with risk and opportunity heat maps; a new report keeps a snapshot of the active register (`erm-report-line`, with row and high-risk counts) | #973 |
| Current workbook data (live register and actions) | - | **not transferred** (no real data); synthetic demo rows + a customer import path | #974 |
| Master plan, work plan and status report of the unit | - | out of product | - |
| Corporate governance regulation, top-management commitment statement | Organizational documents | out of product (summarised in 01 and 06) | - |

## What is built / آنچه ساخته شد

All files are `PEMS.Persistence/Definitions/System/{kind}/core/erm-*.json` (appKey `core`), every text in fa and en.

| Part | Definitions |
|---|---|
| Permissions and roles | `permission-set/erm-access`: `Erm.View`, `Erm.Identify`, `Erm.Manage`, `Erm.Approve`, `Erm.Audit`, `Erm.Configure`; roles `Erm.RiskManager`, `Erm.RiskExpert`, `Erm.RiskOwner`, `Erm.Committee`, `Erm.Auditor` |
| Value lists (17) | `erm-entry-type`, `-origin`, `-level`, `-strategy`, `-assessment-kind`, `-control-type`, `-action-state`, `-period`, `-direction`, `-appetite-level`, `-audit-kind`, `-audit-result`, `-finding-class`, `-report-validity`, `-declaration-result`, `-dimension`, `-kri-state` (record type + rows + options) |
| Records (23) | `erm-unit`, `-rbs`, `-objective`, `-criteria`, `-appetite`, `-entry`, `-assessment`, `-control`, `-action`, `-kri`, `-kri-value`, `-event`, `-body`, `-programme`, `-quarterly`, `-report`, `-audit`, `-finding`, `-initiative`, `-checklist-item` (template), `-audit-check`, `-body-meeting`, `-report-line` (snapshot); each with a list read, options, create/edit forms and actions, activate/deactivate and a list page |
| Computed and numbered | RPN = severity x probability; level from RPN with the thresholds of the newest active `erm-criteria` row (`settings`, SCRUM-1027; `reference-data/erm-criteria-default` ships 6 and 10, and the expression falls back to them); audit result class from the score; codes `RSK-`, `ACT-`, `EVT-`, `AUD-`, `RPT-` per Jalali year, `KRI-` |
| Processes | `erm-identification`, `erm-approval` (the author cannot approve), `erm-audit`, `erm-event-review` |
| Detail pages | `erm-entry-details` (assessments, controls, actions, KRIs, events), `erm-audit-details` (checklist rows, findings), `erm-kri-details` (values), `erm-body-details` (meetings) |
| Audit checklist | `reference-data/erm-checklist`: 14 neutral questions with the 0-4 guide (template, editable); creating an audit copies the active rows into `erm-audit-check` (`record.createFrom`, SCRUM-1004) |
| Report snapshot | creating an `erm-report` copies every active register row (code, unit, type, description, RPN, level, strategy, status; at most 500) into `erm-report-line` with `record.createFrom`, so the report keeps the register as it stood that day; `lineCount` and `highCount` are rollups; the report details page lists the lines |
| Overdue action reminder (SCRUM-1210) | `erm-action.reminders.overdue`: every day an active action with a past due date that is not done or cancelled sends an in-app notification to its doer and follow-up owner, linked to the risk entry |
| KRI state (SCRUM-1206) | `erm-kri.lastValue` keeps the latest verified value by period (rollup `latest`); `kriState` is computed from it and the KRI's own warning, tolerance and breach limits and direction (`erm-kri-state`: no data, normal, warning, over tolerance, breach), a coloured badge in the KRI lists; it follows every new value |
| Audit totals (SCRUM-35 rollup) | `erm-audit.criticalFindings` (count of active critical findings), `immediateAction` (computed: true when there is a critical finding), `checkAverage` (average 0-4 score of the checklist rows); kept by the engine, not in the forms |
| RBS and objective tree | lists in tree order with indented titles (record grid `tree`, SCRUM-1034); the row action "Add under" opens the create form with `parentId` set; a node moves by editing its parent |
| Dashboard | `erm-dashboard` (menu: first link): two heat maps, tiles for active risks, high risks, average RPN, actions in progress, their average progress, events and total loss; tables by level, type, strategy and action state, and by unit, actions by unit and events by risk with the unit name or risk code (aggregate `lookups`, SCRUM-1028) |
| Dashboard reads | `erm-total-entries`, `-total-high`, `-total-actions-open`, `-total-events`; `erm-by-level`, `-by-unit`, `-by-type`, `-by-strategy`, `-actions-by-state`, `-actions-by-unit`, `-events-by-risk` (active rows only) |
| Maturity (on the generic model) | `reference-data/erm-maturity-criteria`: 6 dimensions x 5 levels for `maturity-criterion`; assessments and rows are the generic `maturity-assessments` pages; `erm-initiative` (INI- per Jalali year) is the improvement roadmap |
| Indicators (on the shared bank) | `reference-data/erm-risk-indicators`: ERM-01..07 as `indicators-indicator` rows, no targets (a list into another module's record type is applied after that module's lists, SCRUM-1039, and is hidden when `erm` is switched off); `erm-kri.indicatorId` links a KRI to a bank indicator |
| Exports | `erm-entry-export`, `erm-action-export`: xlsx of the register and the treatment actions for the monthly report, buttons on the dashboard |
| Heat maps | `erm-matrix` (risks) and `erm-matrix-opportunity`: count and share per severity and probability (SCRUM-1009); on `erm-dashboard` as `def:entity-matrix` heat maps (SCRUM-1008), bands by severity x probability (10 and above danger, 6 to 9 warning), a cell opens the register filtered by it |
| Row access (SCRUM-1005) | `erm-entry.rowAccess`: SystemAdmin and the risk manager, risk expert, committee and auditor roles see every risk; a risk owner sees only own risks (`owner` = the user); any other role sees none. It also applies to lookups, options and dashboard reads of the register |
| Pickers (SCRUM-1006) | every person field is a select from `erm-user-options` (`user-options`); `erm-unit.departmentId` links a risk unit to the platform Department (`entity:Department`, options `erm-department-options`; the name shows only to users who may read departments) |
| Menu, Help | `erm-menu` (also links Maturity assessment, Maturity criteria, Indicators); `erm-procedure-01..07` |
| Demo rows | `erm-sample-*` (`sample: true`), synthetic |

## What waits / آنچه منتظر است

| Need | Waits for |
|---|---|
| Heat-map bands from the criteria row (the bands stay 6 and 10) | a matrix band that reads a settings row (not requested) |
| The level uses the newest active criteria row even before it is approved; deactivate a draft row until approval | a settings read that filters on the workflow state (not requested) |
| Escalation of an overdue action to a manager (the reminder reaches the doer and follow-up owner today) | #61 notification designer |
| Designed report layout (a printable monthly report page over the snapshot) | #59 report designer |
| Import of a customer's own register and actions (staging, row report, idempotent) | generic staged import into record types, SCRUM-1197 (PR 1118, open, owned by another developer); ERM adds its import actions when it lands |

## Rules for this folder / قواعد این پوشه

- Roles are generic (risk manager, risk expert, risk owner, specialist owner, committee chair, committee secretary, auditor).
  Replace them with the customer's titles at implementation. / نقش‌ها عمومی‌اند و هنگام استقرار با عنوان‌های مشتری جایگزین می‌شوند.
- Numbers are settings and examples. / اعداد تنظیمات و نمونه‌اند.
- Fixtures are synthetic. Never copy a customer's real records here. / داده‌ی نمونه ساختگی است؛ هرگز داده‌ی واقعی مشتری اینجا نیاید.
