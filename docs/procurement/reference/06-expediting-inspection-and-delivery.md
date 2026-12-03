# WI 06 - Expediting, inspection and delivery

Generic work instruction under the [procedure](00-procurement-and-supply-procedure.md). Persian text follows.

## English

**Purpose.** Follow every ordered package to delivery and settlement through these stages:
- periodic status reporting;
- weighted progress;
- inspection before shipment;
- shipping and receipt;
- the acceptance check;
- close-out.

**Definitions.**
- *Expediting*: monitoring a package and pushing it forward until delivery and settlement.
- *Inspection notice*: the formal request to the vendor or the inspection body to inspect, based on the packing list and the approved inspection and test plan.
- *Bottleneck*: the main obstacle of a package, chosen from a fixed list.
- *Weighted progress*: progress measured by weighted steps in three work packages (before order, after order, completion).

**Weighted progress rules** (the steps and weights are data; see the synthetic sample):
- Work-package progress = sum (step weight x step progress 0-1), rounded up, capped at 1.
- Overall progress = sum (work-package weight x work-package progress), with the same rounding and cap.
- Package share = package amount / total amount of the packages that are not cancelled.
- Earned weight = share x overall progress.
- Current step = the first incomplete step, in step order.

| # | Activity | Role | Input | Output | PEMS |
|---|---|---|---|---|---|
| 1 | Periodic update of every open package: status, payment waiting, dates, bottleneck, next action and date | Expeditor | status form | status line, history entry | SCRUM-990 |
| 2 | Record weighted progress per step | Expeditor | progress form | progress | SCRUM-990 |
| 3 | Issue the inspection notice and record the result | Buyer | packing list, inspection plan | shipment release | `InspectionTestPlan` (covered); notice linked to order lines in SCRUM-990 |
| 4 | Record the inspection report and release note from the inspection body | Buyer | external report | release record | `IrnReceipt` (covered) |
| 5 | Coordinate shipping and delivery; record the warehouse receipt | Buyer, purchasing agent | delivery documents | receipt | `IrnReceipt`, `warehouse-intake` (covered) |
| 6 | Check goods on unloading; accept or reject | Technical / QC expert | unloading permit | acceptance or return | `irn-osd`, inspection records (covered) |
| 7 | Request final settlement, close the package, evaluate the supplier | Buyer | acceptance | closed package | `procurement-package-closeout` (covered); evaluation in SCRUM-979 |

**Rules.**
- Shipment starts only after the inspection release.
- Rejected goods are returned to the supplier, and the reason is recorded.
- Duplicate status rows (same request, subject and date) are merged.
- Each status update keeps a dated history entry.

**Records.** Status lines and history, weighted progress, inspection notices, external inspection reports and release notes, receipts, unloading checks, close-out.

## فارسی

**هدف.** پیگیری هر بسته‌ی سفارش‌داده‌شده تا تحویل و تسویه، در این مرحله‌ها:
- گزارش وضعیت دوره‌ای؛
- پیشرفت وزنی؛
- بازرسی پیش از حمل؛
- حمل و دریافت؛
- کارشناسی پذیرش؛
- بستن بسته.

**تعاریف.**
- *پیگیری (Expediting)*: رصد و پیشبرد بسته تا تحویل و تسویه.
- *نوت بازرسی*: درخواست رسمی بازرسی از فروشنده یا شرکت بازرسی، بر پایه‌ی فهرست بسته‌بندی و طرح بازرسی و آزمون تأییدشده.
- *گلوگاه*: مانع اصلی پیشرفت بسته که از فهرست ثابت انتخاب می‌شود.
- *پیشرفت وزنی*: پیشرفت با گام‌های وزنی در سه بسته‌ی کاری (پیش از سفارش، پس از سفارش، تکمیلی).

**قاعده‌های پیشرفت وزنی** (گام‌ها و وزن‌ها داده است؛ نمونه‌ی ساختگی را ببینید):
- پیشرفت بسته‌ی کاری = جمع (وزن گام × پیشرفت گام ۰ تا ۱)، رُند به بالا و حداکثر ۱.
- پیشرفت کل = جمع (وزن بسته‌ی کاری × پیشرفت آن)، با همان رُند و سقف.
- سهم بسته = مبلغ بسته / جمع مبلغ بسته‌های حذف‌نشده.
- وزن کسب‌شده = سهم × پیشرفت کل.
- گام جاری = نخستین گام ناکامل به ترتیب گام‌ها.

| # | فعالیت | نقش | ورودی | خروجی | در PEMS |
|---|---|---|---|---|---|
| 1 | به‌روزرسانی دوره‌ای هر بسته‌ی باز: وضعیت، پرداخت در انتظار، تاریخ‌ها، گلوگاه، اقدام بعدی و تاریخ آن | کارشناس پیگیری | فرم وضعیت | ردیف وضعیت، سابقه | SCRUM-990 |
| 2 | ثبت پیشرفت وزنی هر گام | کارشناس پیگیری | فرم پیشرفت | پیشرفت | SCRUM-990 |
| 3 | صدور نوت بازرسی و ثبت نتیجه | کارشناس خرید | فهرست بسته‌بندی، طرح بازرسی | مجوز حمل | `InspectionTestPlan` (پوشش دارد)؛ اتصال نوت به ردیف سفارش در SCRUM-990 |
| 4 | ثبت گزارش بازرسی و گواهی ترخیص شرکت بازرسی | کارشناس خرید | گزارش بیرونی | سابقه‌ی ترخیص | `IrnReceipt` (پوشش دارد) |
| 5 | هماهنگی حمل و تحویل، ثبت رسید انبار | کارشناس خرید، مامور خرید | مدارک تحویل | رسید | `IrnReceipt`، `warehouse-intake` (پوشش دارد) |
| 6 | کارشناسی کالا هنگام تخلیه، پذیرش یا رد | کارشناس فنی / کنترل کیفیت | مجوز تخلیه | پذیرش یا برگشت | `irn-osd`، سوابق بازرسی (پوشش دارد) |
| 7 | اعلام تسویه، بستن بسته، ارزیابی تأمین‌کننده | کارشناس خرید | پذیرش | بسته‌ی بسته‌شده | `procurement-package-closeout` (پوشش دارد)؛ ارزیابی در SCRUM-979 |

**قواعد.**
- حمل فقط پس از ترخیص بازرسی آغاز می‌شود.
- کالای ردشده با ثبت دلیل به تأمین‌کننده برمی‌گردد.
- ردیف‌های تکراری وضعیت (درخواست، موضوع و تاریخ یکسان) یکی می‌شود.
- هر به‌روزرسانی یک سابقه‌ی تاریخ‌دار نگه می‌دارد.

**سوابق.** ردیف‌های وضعیت و سابقه، پیشرفت وزنی، نوت‌های بازرسی، گزارش و گواهی ترخیص بیرونی، رسیدها، کارشناسی تخلیه، بستن بسته.
