# WI 01 - Supplier evaluation and selection

Generic work instruction under the [procedure](00-procurement-and-supply-procedure.md). Persian text follows.

## English

**Purpose.** Buy only from suppliers whose capability is proven. To do that, identify, qualify, grade, monitor and, when needed, downgrade or block suppliers and contractors.

**Definitions.**
- *Approved supplier*: a supplier whose qualification is accepted and recorded in the approved list.
- *Qualification*: the first evaluation against weighted criteria, with a total weight of 100.
- *Performance evaluation*: an evaluation during the work (periodic) and at the end of the work.
- *Supplier level*: a grade such as A-D from configurable score bands.

**Qualification criteria** (example template; the weights are the organisation's choice):
- technical and quality fit of the product;
- distance and logistics;
- price;
- delivery time;
- after-sales service;
- certificates;
- financial standing;
- reputation and references.

**Decision on the qualification score** (sample bands):
- above the acceptance band: accepted;
- below the rejection band: blocked;
- in between: one more step is needed, either a reference check with former clients or an on-site evaluation by at least two technical experts.

**Levels** (sample bands; set by the organisation):
- **A**: preferred.
- **B**: acceptable, with improvement areas.
- **C**: use only in special cases.
- **D**: not used.

The level is recalculated from the qualification score and the evaluation averages.

| # | Activity | Role | Input | Output | PEMS |
|---|---|---|---|---|---|
| 1 | Identify the supplier and record basic data | Buyer | supplier data | supplier record | `Vendor` (covered) |
| 2 | Qualification against the criteria template | Buyer | qualification form | score, result | `VendorQualificationHistory` (covered) |
| 3 | Reference check or on-site evaluation (middle band) | Buyer, technical experts | reference / site form | added result | SCRUM-979 |
| 4 | Record in the approved or blocked list and announce it | Procurement manager | result | supplier status | `Vendor` status (covered); blocked list with reason in SCRUM-979 |
| 5 | Interim performance evaluation (periodic) | Contract owner | evaluation form | score | SCRUM-979 |
| 6 | End-of-work evaluation and level | Contract owner, unit manager | evaluation form | level | SCRUM-979 |
| 7 | Review of conflicting evaluations, level reduction | Evaluation review committee | reduction form | decision | SCRUM-979 |
| 8 | Supplier audit or inspection, findings and follow-up | Buyer | audit form | findings | SCRUM-979 |
| 9 | Annual supplier survey (1-5 scale) | Buyer | survey form | mean satisfaction | SCRUM-979 |

**Rules.**
- Re-qualify every two years, or earlier on request.
- An excellent end-of-work result raises the supplier's priority.
- Repeated poor results lower the level or block the supplier. A blocked supplier is not invited, and is not awarded until reviewed.

**Records.** Approved list, blocked list, qualification, reference check, interim and end evaluations, level reductions, audits, surveys.

## فارسی

**هدف.** خرید فقط از تأمین‌کنندگانی که توان آن‌ها ثابت شده است. برای این کار تأمین‌کنندگان و پیمانکاران شناسایی، تعیین صلاحیت، سطح‌بندی و پایش می‌شوند و در صورت نیاز سطح آن‌ها کاهش می‌یابد یا غیرمجاز می‌شوند.

**تعاریف.**
- *تأمین‌کننده‌ی مجاز*: تأمین‌کننده‌ای که صلاحیت او تأیید و در فهرست مجاز ثبت شده است.
- *تعیین صلاحیت*: ارزیابی اولیه با معیارهای وزنی با جمع وزن ۱۰۰.
- *ارزیابی عملکرد*: ارزیابی حین اجرا (دوره‌ای) و در پایان کار.
- *سطح تأمین‌کننده*: درجه‌ای مثل A تا D بر پایه‌ی بازه‌های قابل‌تنظیم امتیاز.

**معیارهای تعیین صلاحیت** (قالب نمونه؛ وزن‌ها انتخاب سازمان است):
- تطابق فنی و کیفی محصول؛
- مسافت و لجستیک؛
- قیمت؛
- زمان تحویل؛
- خدمات پس از فروش؛
- گواهی‌نامه‌ها؛
- توان مالی؛
- سابقه و معرف.

**تصمیم بر پایه‌ی امتیاز صلاحیت** (بازه‌های نمونه):
- بالاتر از بازه‌ی پذیرش: قابل قبول؛
- پایین‌تر از بازه‌ی رد: غیرمجاز؛
- در میانه: یک گام تکمیلی لازم است، یا استعلام از کارفرمایان قبلی یا ارزیابی در محل با دست‌کم دو کارشناس فنی.

**سطح‌ها** (بازه‌های نمونه؛ تعیین با سازمان):
- **A**: در اولویت.
- **B**: قابل قبول، با نیاز به بهبود.
- **C**: فقط در موارد ویژه.
- **D**: همکاری نمی‌شود.

سطح از امتیاز صلاحیت و میانگین ارزیابی‌ها دوباره محاسبه می‌شود.

| # | فعالیت | نقش | ورودی | خروجی | در PEMS |
|---|---|---|---|---|---|
| 1 | شناسایی و ثبت اطلاعات پایه | کارشناس خرید | اطلاعات تأمین‌کننده | رکورد تأمین‌کننده | `Vendor` (پوشش دارد) |
| 2 | تعیین صلاحیت با قالب معیارها | کارشناس خرید | فرم تعیین صلاحیت | امتیاز و نتیجه | `VendorQualificationHistory` (پوشش دارد) |
| 3 | استعلام از کارفرما یا ارزیابی در محل (بازه‌ی میانه) | کارشناس خرید، کارشناسان فنی | فرم استعلام یا بازدید | نتیجه‌ی تکمیلی | SCRUM-979 |
| 4 | ثبت در فهرست مجاز یا غیرمجاز و اعلام | مدیر تدارکات | نتیجه | وضعیت تأمین‌کننده | وضعیت `Vendor` (پوشش دارد)؛ فهرست غیرمجاز با دلیل در SCRUM-979 |
| 5 | ارزیابی عملکرد حین اجرا (دوره‌ای) | مجری قرارداد | فرم ارزیابی | امتیاز | SCRUM-979 |
| 6 | ارزیابی پایان کار و تعیین سطح | مجری قرارداد، مدیر واحد | فرم ارزیابی | سطح | SCRUM-979 |
| 7 | بررسی اختلاف ارزیابی‌ها، کاهش سطح | کمیته‌ی بررسی ارزیابی‌ها | فرم کاهش سطح | تصمیم | SCRUM-979 |
| 8 | بازرسی از تأمین‌کننده، مغایرت‌ها و پیگیری | کارشناس خرید | فرم بازرسی | مغایرت‌ها | SCRUM-979 |
| 9 | نظرسنجی سالانه (مقیاس ۱ تا ۵) | کارشناس خرید | فرم نظرسنجی | میانگین رضایت | SCRUM-979 |

**قواعد.**
- تعیین صلاحیت هر دو سال، یا زودتر به درخواست، تکرار می‌شود.
- نتیجه‌ی عالی پایان کار اولویت تأمین‌کننده را بالا می‌برد.
- نتیجه‌های ضعیف تکراری سطح را پایین می‌آورد یا تأمین‌کننده را غیرمجاز می‌کند. تأمین‌کننده‌ی غیرمجاز تا بازنگری دعوت نمی‌شود و برنده نمی‌شود.

**سوابق.** فهرست مجاز، فهرست غیرمجاز، تعیین صلاحیت، استعلام از کارفرما، ارزیابی حین و پایان کار، کاهش سطح، بازرسی، نظرسنجی.
