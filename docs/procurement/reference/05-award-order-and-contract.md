# WI 05 - Award, order and contract

Generic work instruction under the [procedure](00-procurement-and-supply-procedure.md). Persian text follows.

## English

**Purpose.** Turn the approved selection into a binding commitment: award notification, purchase order or contract, guarantees and kick-off. Then pass payment requests to finance and keep each package's financial status.

**Award notification.** It fixes the winning offer and states:
- offer reference and date;
- total amount without tax, and currency;
- delivery term (for example delivered to the buyer's site) and delivery period;
- firm price;
- payment terms;
- who arranges transport;
- the requirement to sign and return a copy.

**Payment terms** (examples; always data on the order or contract):
- 100% at shipment after the inspection release;
- or advance % against an advance-payment guarantee + on-delivery % + retention % paid after acceptance.

| # | Activity | Role | Input | Output | PEMS |
|---|---|---|---|---|---|
| 1 | Prepare and send the award notification, receive the signed copy | Buyer | approved selection | notified winner | SCRUM-988 (letter from a template) |
| 2 | Issue the purchase order or contract; approve it at the signer's authority level | Buyer, procurement manager | award | approved order | `PurchaseOrder`, `PurchaseOrderAuthorityRule`, `Contract` (covered) |
| 3 | Receive and record the guarantees (bid, advance, performance, warranty) | Buyer | guarantees | valid guarantees | SCRUM-989 |
| 4 | Kick-off meeting for important contracts: attendees, key documents, dates | Buyer | contract | kick-off minutes | `contract-schedule-kickoff` (covered) |
| 5 | Payment request to finance with its evidence (advance, interim, on delivery, final) | Buyer | evidence | payment request | SCRUM-914 (scope comment) |
| 6 | Update the package financial status | Buyer | payments | current status | SCRUM-914 |

**Financial status of a package:**
- budget estimate;
- total purchase amount (goods + tax);
- contract currency;
- amount paid;
- amount requested from finance;
- last request reference;
- remaining amount.

**Records.** Award notification and signed copy, order or contract, guarantee register, kick-off minutes, payment requests, financial status.

## فارسی

**هدف.** تبدیل انتخاب مصوب به تعهد الزام‌آور (ابلاغ، سفارش یا قرارداد، تضامین و جلسه‌ی آغاز)، سپس ارسال درخواست پرداخت به امور مالی و نگهداری وضعیت مالی هر بسته.

**نامه‌ی ابلاغ.** پیشنهاد برنده را قطعی می‌کند و این موارد را می‌نویسد:
- شماره و تاریخ پیشنهاد؛
- مبلغ کل بدون مالیات و واحد پول؛
- ترم تحویل (مثلاً تحویل در سایت خریدار) و مدت تحویل؛
- ثابت بودن قیمت؛
- نحوه‌ی پرداخت؛
- مسئول حمل؛
- لزوم امضا و بازگرداندن یک نسخه.

**شرایط پرداخت** (نمونه؛ همیشه داده‌ی سفارش یا قرارداد):
- ۱۰۰٪ همزمان با حمل پس از گواهی ترخیص بازرسی؛
- یا پیش‌پرداخت در قبال ضمانت‌نامه + درصد پس از تحویل + درصد حسن انجام کار که پس از پذیرش پرداخت می‌شود.

| # | فعالیت | نقش | ورودی | خروجی | در PEMS |
|---|---|---|---|---|---|
| 1 | تهیه و ارسال نامه‌ی ابلاغ و دریافت نسخه‌ی امضاشده | کارشناس خرید | انتخاب مصوب | برنده‌ی ابلاغ‌شده | SCRUM-988 (نامه از قالب) |
| 2 | صدور سفارش یا قرارداد و تأیید در سطح اختیار امضاکننده | کارشناس خرید، مدیر تدارکات | ابلاغ | سفارش تأییدشده | `PurchaseOrder`، `PurchaseOrderAuthorityRule`، `Contract` (پوشش دارد) |
| 3 | دریافت و ثبت تضامین (شرکت در مناقصه، پیش‌پرداخت، انجام تعهدات، حسن انجام کار) | کارشناس خرید | ضمانت‌نامه‌ها | تضامین معتبر | SCRUM-989 |
| 4 | جلسه‌ی آغاز برای قراردادهای مهم: حاضران، مدارک کلیدی، تاریخ‌ها | کارشناس خرید | قرارداد | صورتجلسه‌ی آغاز | `contract-schedule-kickoff` (پوشش دارد) |
| 5 | درخواست پرداخت به امور مالی با مدارک (پیش‌پرداخت، میان‌پرداخت، تحویل، تسویه) | کارشناس خرید | مدارک | درخواست پرداخت | SCRUM-914 (افزوده‌ی دامنه) |
| 6 | به‌روزرسانی وضعیت مالی بسته | کارشناس خرید | پرداخت‌ها | وضعیت به‌روز | SCRUM-914 |

**وضعیت مالی بسته:**
- برآورد بودجه؛
- مبلغ کل خرید (کالا + مالیات)؛
- ارز قرارداد؛
- مبلغ پرداخت‌شده؛
- مبلغ درخواست‌شده از امور مالی؛
- شماره‌ی آخرین درخواست؛
- مبلغ باقی‌مانده.

**سوابق.** نامه‌ی ابلاغ و نسخه‌ی امضاشده، سفارش یا قرارداد، ثبت تضامین، صورتجلسه‌ی آغاز، درخواست‌های پرداخت، وضعیت مالی.
