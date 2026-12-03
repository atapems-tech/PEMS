# WI 04 - Tender and major deals

Generic work instruction under the [procedure](00-procurement-and-supply-procedure.md). Persian text follows.

## English

**Purpose.** Run major deals through a controlled tender, or through a documented and approved exemption.

**Definitions.**
- *Public / limited tender*: either a public call, or an invitation to approved suppliers only.
- *One-stage / two-stage tender*:
  - one stage: the offers are opened at the committee;
  - two stages: the technical offers are evaluated first, without prices.
- *Exemption*: a deal without a tender, allowed only in the cases the organisation's regulation lists, with approval.
- *Envelopes*: A holds the bid guarantee, B the technical offer, C the financial offer.

| # | Activity | Role | Input | Output | PEMS |
|---|---|---|---|---|---|
| 1 | Approve the budget and the estimate | Requesting unit manager, finance | request, estimate | approved budget | SCRUM-986 (review) |
| 2 | Propose the method (tender type or exemption) to the approving authority | Procurement manager | method proposal | approved method | SCRUM-986 |
| 3 | Prepare tender documents and the invitation or public call | Requesting unit, buyer | documents | invitations | `Tender`, `TenderInvitedVendor`, `TenderInvitationDispatch` (covered) |
| 4 | Two-stage: technical-commercial evaluation without prices | Technical-commercial committee | technical offers | technical result, committee minutes | `BidEvaluation` (covered); minutes in SCRUM-988 |
| 5 | Open the offers at the committee, check form and completeness, evaluate the financial offers | Tender committee, witness | sealed offers | opening minutes | SCRUM-988 |
| 6 | Decide and approve the winner | Tender committee, top management | evaluation | approved winner | `tender-select-winner` (covered); award record and approval in SCRUM-988 |

**Rules.**
- The bid guarantee is checked before the other envelopes are opened (guarantees: SCRUM-989).
- A tender with too few valid offers is repeated, or a documented decision is taken.
- An exemption needs a written justification, the committee's approval and approval by top management.

**Records.** Method proposal, tender documents, invitations, committee minutes, opening minutes, winner minutes.

## فارسی

**هدف.** انجام معاملات عمده با مناقصه‌ی کنترل‌شده، یا با استثنای مستند و مصوب.

**تعاریف.**
- *مناقصه‌ی عمومی / محدود*: یا فراخوان عمومی، یا دعوت فقط از تأمین‌کنندگان مجاز.
- *یک یا دو مرحله‌ای*:
  - یک مرحله: پیشنهادها در کمیسیون گشوده می‌شود؛
  - دو مرحله: پیشنهاد فنی نخست بدون قیمت ارزیابی می‌شود.
- *استثنا*: معامله بدون مناقصه، فقط در مواردی که مقررات سازمان می‌شمارد و با تصویب.
- *پاکت‌ها*: الف ضمانت‌نامه‌ی شرکت در مناقصه، ب پیشنهاد فنی، ج پیشنهاد مالی.

| # | فعالیت | نقش | ورودی | خروجی | در PEMS |
|---|---|---|---|---|---|
| 1 | تأمین اعتبار و تأیید برآورد | مدیر واحد متقاضی، امور مالی | درخواست، برآورد | اعتبار تأییدشده | SCRUM-986 (بررسی) |
| 2 | پیشنهاد روش (نوع مناقصه یا استثنا) به مرجع تصویب | مدیر تدارکات | فرم پیشنهاد روش | روش مصوب | SCRUM-986 |
| 3 | تهیه‌ی اسناد و دعوت‌نامه یا فراخوان | واحد متقاضی، کارشناس خرید | اسناد | دعوت‌نامه‌ها | `Tender`، `TenderInvitedVendor`، `TenderInvitationDispatch` (پوشش دارد) |
| 4 | دو مرحله‌ای: ارزیابی فنی - بازرگانی بدون قیمت | کمیته‌ی فنی - بازرگانی | پیشنهادهای فنی | نتیجه‌ی فنی، صورتجلسه | `BidEvaluation` (پوشش دارد)؛ صورتجلسه در SCRUM-988 |
| 5 | گشایش در کمیسیون، ارزیابی شکلی و کامل بودن، ارزیابی مالی | کمیسیون معاملات، ناظر | پاکت‌های مهروموم | صورتجلسه‌ی گشایش | SCRUM-988 |
| 6 | تعیین و تصویب برنده | کمیسیون، مدیریت ارشد | ارزیابی | برنده‌ی مصوب | `tender-select-winner` (پوشش دارد)؛ سابقه‌ی تعیین برنده و تصویب در SCRUM-988 |

**قواعد.**
- ضمانت‌نامه‌ی شرکت در مناقصه پیش از گشایش پاکت‌های دیگر بررسی می‌شود (تضامین: SCRUM-989).
- مناقصه با پیشنهاد معتبر کمتر از حد لازم تجدید می‌شود، یا تصمیم مستند گرفته می‌شود.
- استثنا توجیه کتبی، تأیید کمیسیون و تصویب مدیریت ارشد لازم دارد.

**سوابق.** پیشنهاد روش، اسناد مناقصه، دعوت‌نامه‌ها، صورتجلسه‌ی کمیته، صورتجلسه‌ی گشایش، صورتجلسه‌ی تعیین برنده.
