# WI 02 - Purchase request registration and review

Generic work instruction under the [procedure](00-procurement-and-supply-procedure.md). Persian text follows.

## English

**Purpose.** Every purchase starts from an approved request. The request is reviewed, then its deal level and buying route are set.

**Definitions.**
- *Purchase request (indent / MR)*: the formal request with a unique number. That number is the key of every later document of the purchase.
- *Stock check*: for goods, the warehouse first confirms there is no usable stock.
- *Deal level*: minor, medium or major. It is set by the basis amount against yearly thresholds:
  - the basis is the supplier's quotation for minor and medium deals;
  - the basis is the requester's estimate for major deals.
- *Deal splitting*: breaking one deal into smaller ones to lower its level. Forbidden.

**Purchase models** (each has its own documents and flow):

| Model | Basis | Main documents |
|---|---|---|
| Project MR | engineering material requisition | MR, data sheet, inspection and test plan |
| Stock indent | warehouse request with no stock | indent, stock check |
| Service | service request | scope of work |
| Special / exempt | sole source, urgency or restriction | justification and approval by the authority |
| Petty cash | low-value need of a unit | petty-cash form, three quotations, receipt |

**Route by deal level** (thresholds are set by each organisation; see the synthetic samples):

| Level | Route | Decision |
|---|---|---|
| Minor | direct purchase with at least the minimum number of quotations, or petty cash | procurement manager and requesting unit manager |
| Medium | sealed quotations from at least the minimum number of qualified suppliers | the same, approved by top management |
| Major | public or limited tender; exemption only by approval | tender committee and top management |

| # | Activity | Role | Input | Output | PEMS |
|---|---|---|---|---|---|
| 1 | Receive the request (goods: with the stock check) | Requesting unit, warehouse | request form | registered request | `MaterialRequisition`, `StoreRequisition` (covered) |
| 2 | Register it, check the specification and stock | Buyer | request | checked request | covered |
| 3 | Check the budget and the basis amount | Buyer | review form | basis amount | SCRUM-986 |
| 4 | Set the deal level, check for splitting | Buyer | review form | deal level | SCRUM-986 |
| 5 | Approve the route | Procurement lead | review form | route | SCRUM-986 |
| 6 | Hand over to WI 03 or WI 04 | Buyer | - | purchase starts | covered (package, tender) |

**Purchase file.** All documents of one purchase are kept under the request number, in fixed groups:
- request and review;
- quotations and offers;
- decision and award;
- notification, order and contract;
- payment;
- expediting, inspection and shipping;
- delivery and acceptance;
- correspondence.

File names follow the pattern "document type - request number - short description". In PEMS this is the procurement package record with its documents and communications (covered).

## فارسی

**هدف.** هر خرید از یک درخواست تأییدشده شروع می‌شود. درخواست بررسی می‌شود و سپس سطح معامله و مسیر خرید آن تعیین می‌شود.

**تعاریف.**
- *درخواست خرید (ایندنت / MR)*: درخواست رسمی با شماره‌ی یکتا. این شماره کلید همه‌ی اسناد بعدی همان خرید است.
- *بررسی موجودی*: برای کالا، انبار نخست نبودِ موجودی قابل‌استفاده را تأیید می‌کند.
- *سطح معامله*: جزئی، متوسط یا عمده. با مبلغ ملاک و نصاب‌های سالانه تعیین می‌شود:
  - ملاک در جزئی و متوسط پیش‌فاکتور فروشنده است؛
  - ملاک در عمده برآورد متقاضی است.
- *تقسیم معامله*: خرد کردن یک معامله برای پایین آوردن سطح آن. ممنوع است.

**مدل‌های خرید** (هر کدام مدارک و گردش خود را دارد):

| مدل | مبنا | مدرک اصلی |
|---|---|---|
| MR پروژه‌ای | درخواست مواد مهندسی | MR، دیتاشیت، طرح بازرسی و آزمون |
| ایندنت انبار | درخواست انبار در نبود موجودی | ایندنت، بررسی موجودی |
| خدمت | درخواست خدمت | شرح کار |
| ویژه / استثنا | منبع انحصاری، فوریت یا محدودیت | توجیه و تصویب مرجع |
| تنخواه | نیاز کم‌هزینه‌ی واحد | فرم تنخواه، سه پیشنهاد، رسید |

**مسیر بر پایه‌ی سطح معامله** (نصاب‌ها را هر سازمان تعیین می‌کند؛ نمونه‌ها ساختگی است):

| سطح | مسیر | تصمیم |
|---|---|---|
| جزئی | خرید مستقیم با دست‌کم حداقل پیشنهاد، یا تنخواه | مدیر تدارکات و مدیر واحد متقاضی |
| متوسط | استعلام پاکت‌بسته از دست‌کم حداقل تأمین‌کننده‌ی مجاز | همان، با تصویب مدیریت ارشد |
| عمده | مناقصه‌ی عمومی یا محدود؛ استثنا فقط با تصویب | کمیسیون معاملات و مدیریت ارشد |

| # | فعالیت | نقش | ورودی | خروجی | در PEMS |
|---|---|---|---|---|---|
| 1 | دریافت درخواست (کالا: همراه بررسی موجودی) | واحد متقاضی، انبار | فرم درخواست | درخواست ثبت‌شده | `MaterialRequisition`، `StoreRequisition` (پوشش دارد) |
| 2 | ثبت و بررسی مشخصات و موجودی | کارشناس خرید | درخواست | درخواست بررسی‌شده | پوشش دارد |
| 3 | بررسی اعتبار و مبلغ ملاک | کارشناس خرید | فرم بررسی | مبلغ ملاک | SCRUM-986 |
| 4 | تعیین سطح معامله و بررسی تقسیم | کارشناس خرید | فرم بررسی | سطح معامله | SCRUM-986 |
| 5 | تأیید مسیر | سرپرست تدارکات | فرم بررسی | مسیر | SCRUM-986 |
| 6 | ارجاع به دستورالعمل ۰۳ یا ۰۴ | کارشناس خرید | - | شروع خرید | پوشش دارد (بسته، مناقصه) |

**پرونده‌ی خرید.** همه‌ی اسناد یک خرید زیر شماره‌ی درخواست و در گروه‌های ثابت نگهداری می‌شود:
- درخواست و بررسی؛
- استعلام و پیشنهادها؛
- تصمیم و تعیین برنده؛
- ابلاغ، سفارش و قرارداد؛
- پرداخت؛
- پیگیری، بازرسی و حمل؛
- تحویل و پذیرش؛
- مکاتبات.

نام فایل به این الگوست: «نوع سند - شماره‌ی درخواست - شرح کوتاه». در PEMS این همان رکورد بسته‌ی خرید با اسناد و مکاتبات آن است (پوشش دارد).
