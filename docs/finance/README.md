> **Baseline notice (2026-12-01):** This README and documents `01`–`11` contain historical study statements that conflict with later owner decisions and the consolidated review. Do not treat the old version/closure claims, D3 (multi-company from day one), or D4 online connector language as the current implementation baseline. The current reviewed direction and implementation draft are indexed in [implementation/00-implementation-charter-and-document-map.md](implementation/00-implementation-charter-and-document-map.md) and [12-consolidated-review-and-correction-register.md](12-consolidated-review-and-correction-register.md). In particular: start with one entity; Finance exchange is offline export/import; all three inventory methods require layer-capable design; full 3-way match waits for PO lines; numbering/backdating needs qualified review. This notice does not mean the study pack has been formally reconciled or implementation approved.
# مستندات مطالعات جامع ماژول فایننس PEMS (`mod.finance`)

**نسخه:** ۲.۰ (Baseline پس از اعمال کامل ۲۴ یافته کارگروه ۵نفره — کارگروه فعال برای پیشنهادهای ارتقا)  
**تاریخ:** ۱۴۰۵/۰۹/۱۰ (2026-12-01)  
**وضعیت:** تمام مصوبات (`D1..D5`)، ممیزی اول (`AUD-01..AUD-12`) و هر ۲۴ اصلاح کارگروه ۵نفره (`TAX/SEC/ENG/PLAT/ERP`) در اسناد اعمال شده است.

---

## ۱. هدف و جایگاه این بسته مطالعاتی

این مجموعه، مطالعات پایه و معماری مفهومی افزودن **قابلیت فایننس (مدیریت مالی، حسابداری، خزانه‌داری، بودجه، بهای تمام‌شده و کنترل داخلی)** به سامانه **PEMS** را مستند می‌کند.  
مطالعات بر دو پایه استوار است:
1. **انطباق دوگانه (Dual Compliance):** هم‌راستایی هم‌زمان با استانداردهای بین‌المللی (IFRS/IAS، COSO، ISO 37001، ISO 55000) و قوانین الزام‌آور ایران (استانداردهای سازمان حسابرسی، ق.م.م، ارزش افزوده و سامانه مودیان، دفاتر تجاری الکترونیکی ۱۴۰۴، چک صیاد، ماده ۳۸ تأمین اجتماعی و آیین‌نامه معاملات).
2. **پوشش کامل دیدگاه ۵ مدیر کلیدی:** مدیر مالی (CFO)، مدیر عامل (CEO)، مدیر تدارکات، مدیر حراست و مدیر مهندسی — همراه با ماتریس RACI و تفکیک وظایف (SoD).

---

## ۲. فهرست اسناد مطالعاتی

| سند | عنوان | محتوای کلیدی |
|---|---|---|
| [01-standards-global-and-iran.md](01-standards-global-and-iran.md) | استانداردهای جهانی و اصول حاکم در ایران | تطبیق IFRS/IAS، COSO، ISO 37001 با استانداردهای حسابداری ایران، ق.م.م (ماده ۱۴۹ استهلاک موازی)، سامانه مودیان، دفاتر تجاری الکترونیکی، صیاد و ماده ۳۸ بیمه |
| [02-stakeholder-perspectives.md](02-stakeholder-perspectives.md) | تحلیل نیازها از منظر ۵ مدیر کلیدی | دغدغه‌ها، نیازمندی‌ها، کنترل‌ها و KPIهای مدیر مالی، مدیرعامل، مدیر تدارکات، مدیر حراست و مدیر مهندسی + ماتریس RACI و SoD |
| [03-functional-scope-and-modules.md](03-functional-scope-and-modules.md) | معماری عملکردی، فرآیندها و مدل داده | ۱۰ زیرماژول `mod.finance`، نمودارهای سرتاسری (P2P، صورت‌وضعیت پیمانکار، CAPEX/OPEX و هزینه‌یابی تعمیرات)، مدل مفهومی داده و قراردادهای یکپارچگی با ماژول‌های PEMS |
| [04-pems-architecture-and-roadmap.md](04-pems-architecture-and-roadmap.md) | انطباق با معماری PEMS و نقشه راه فازی | پیاده‌سازی بر پایه مدل Definition-Only، `PEMS.WorkflowPlatform`، `WebAuthn Step-Up`، `PdfLayoutRenderer`، سیاست آفلاین، نقشه راه ۵فازی و مصوبات نهایی (`D1..D5`) |
| [05-phase1-technical-design.md](05-phase1-technical-design.md) | طراحی فنی دقیق فاز ۱ (دیتابیس، عملیات و تعاریف) | نمودار ERD، مشخصات دقیق جداول SQL (`Fin*`) منطبق با کد فعلی PEMS، قواعد تغییرناپذیری، قراردادهای `[PemsOperation]`، نقشه تعاریف `/p /f /a /d /x` و گیت‌های تست |
| [06-iran-coa-posting-rules-and-deductions.md](06-iran-coa-posting-rules-and-deductions.md) | کدینگ استاندارد ایران، سند خودکار و کسور پیمانکاران | درخت کدینگ ۹گروهی ویژه نفت، گاز و پتروشیمی، ماتریس ۱۱ قاعده صدور سند خودکار (`Posting Rules`)، جدول کسور قانونی ایران (ماده ۳۸، حسن انجام کار، VAT) و مثال عددی کامل صورت‌وضعیت |
| [07-phase2-technical-design.md](07-phase2-technical-design.md) | طراحی فنی دقیق فاز ۲ (بودجه، خزانه‌داری، صیاد و پیمانکاران) | نمودار ERD فاز ۲، جداول بودجه و کنترل تعهدات، خزانه‌داری و چک صیاد ۱۶ رقمی، قفل حراستی شبا، ضمانت‌نامه‌ها، صورت‌وضعیت پیمانکاران (`IPC`) و ماتریس DoA پویا با `WebAuthn Step-Up` |
| [08-phase3-phase4-technical-design.md](08-phase3-phase4-technical-design.md) | طراحی فنی دقیق فاز ۳ و ۴ (دارایی، تعمیرات/LCC، مودیان، حراست و مدیرعامل) | دارایی ثابت متصل به `mod.assets` و استهلاک موازی (IFRS + ماده ۱۴۹)، هزینه‌یابی `WorkOrder` و LCC، فروش/AR و سامانه مودیان، تسعیر ارز IAS 21، موتور هشدار حراست (`FinControlAlerts`) و داشبورد مدیرعامل |
| [09-finance-studies-audit.md](09-finance-studies-audit.md) | گزارش ممیزی جامع مطالعات (Audit Report) | ممیزی مستقل در برابر سورس کد واقعی PEMS، IFRS، قوانین ایران و COSO؛ شامل ۱۲ یافته (`AUD-01..AUD-12` — همگی Resolved) |
| [10-taskforce-review-report.md](10-taskforce-review-report.md) | گزارش ممیزی و رأی کارگروه تخصصی ۵نفره | جمع‌بندی ممیزی مستقل ۵ متخصص (حسابرس مالیاتی، حراست/COSO، مدیر مهندسی/EAM، معمار پلتفرم/SQL و متخصص ERP/UX) با ۲۴ یافته جدید (همگی در نسخه ۲.۰ اعمال شدند) |
| [11-taskforce-upgrade-proposals.md](11-taskforce-upgrade-proposals.md) | پیشنهادهای راهبردی ارتقا و تمایز رقابتی کارگروه | ۲۰ پیشنهاد نوآورانه از ۵ عضو کارگروه (شامل `Transactional Outbox`، کاکپیت اورهال و EVM، ذخیره هوشمند MRO، پرونده خودکار استرداد VAT، گراف کشف تبانی، `ML.NET`/بنفورد، OCR آفلاین و Copilot فارسی) |
| [12-consolidated-review-and-correction-register.md](12-consolidated-review-and-correction-register.md) | دفتر ثبت اصلاحات پیشنهادی کارگروه | یافته‌های تلفیقی، شدت و شواهد، اصلاح پیشنهادی، معیار پذیرش، تصمیم‌های نیازمند نظر مالک و منابع استانداردی بررسی‌شده |

---

## ۳. خلاصه اجرایی برای تصمیم‌گیری سریع

- **هویت ماژول:** `mod.finance` به‌عنوان یک ماژول مستقل و قابل لایسنس در PEMS، **چندشرکتی از روز اول** (`LegalEntity` با کدینگ و سال مالی مستقل)، بدون نقض مدل Definition-Only و بدون ایجاد کنترلر یا ویوی استاتیک جدید.
- **هسته یکپارچه:** تمام رویدادهای تدارکات (`mod.procurement`)، انبار (`mod.inventory`)، تعمیرات (`mod.maintenance`)، دارایی‌ها (`mod.assets`) و پروژه‌ها (`mod.projects`) به‌صورت خودکار و قابل ردیابی (Drill-Back) به دفتر کل واحد و تغییرناپذیر متصل می‌شوند.
- **کنترل داخلی از طراحی (Control by Design):** تفکیک وظایف (SoD)، تطبیق سه‌جانبه (3-Way Match)، کنترل بودجه قبل از تعهد، ماتریس تفویض اختیار پویا مبتنی بر نصاب معاملات در `ReferenceData`، احراز هویت دومرحله‌ای سخت‌افزاری برای پرداخت‌های کلان و موتور هشدارهای حراستی (Split PO، تضاد منافع، تغییر شبا، فاکتور تکراری) در هسته سامانه تعبیه می‌شوند.
- **مصوبات ثبت‌شده (D1..D5):** چندشرکتی از روز اول، اولویت فاز ۱ روی P2P/EAM و فروش (AR) در فاز ۳، هسته آفلاین + کانکتور آنلاین اختیاری، DoA پویا در `ReferenceData`، و ماژول کامل حقوق و دستمزد (HR/Payroll) در فاز ۵ (جزئیات کامل در بخش ۴ [04-pems-architecture-and-roadmap.md](04-pems-architecture-and-roadmap.md)).

## Implementation documents

The implementation-focused companion pack is in [implementation/00-implementation-charter-and-document-map.md](implementation/00-implementation-charter-and-document-map.md). It translates the study into business/process, architecture/data, accounting/control, security/operations, QA/cutover, and open-decision documents. It is a draft baseline for review, not approval to code. Owner choices are carried forward explicitly; unresolved accounting/legal/platform gates remain open.
