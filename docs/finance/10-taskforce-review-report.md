# گزارش جمع‌بندی و رأی نهایی کارگروه تخصصی ۵نفره ممیزی فایننس PEMS

**نسخه:** ۱.۱ (تمام ۲۴ یافته در اسناد `01` تا `08` اعمال شد — **کارگروه همچنان فعال برای مرحله پیشنهادهای ارتقا**)  
**تاریخ تشکیل و به‌روزرسانی:** ۱۴۰۵/۰۹/۱۰ (2026-12-01)  
**اعضای کارگروه مستقل:**
1. حسابرس رسمی و مشاور مالیاتی ایران (`TAX`)
2. ممیز کنترل داخلی، حراست و ضدتقلب — COSO (`SEC`)
3. مدیر مهندسی، پروژه و هزینه‌یابی تعمیرات — EAM/CMMS (`ENG`)
4. معمار ارشد پلتفرم PEMS و پایگاه داده SQL (`PLAT`)
5. متخصص محصول ERP، تجربه کاربری مالی و استقرار (`ERP`)

---

## ۱. خلاصه اجرایی و ماتریس رأی اعضای کارگروه

هر ۵ عضو کارگروه به‌صورت مستقل تمام اسناد `docs/finance/01..09` (و در موارد فنی، سورس کد واقعی `PEMS.Web/Definitions` و `PEMS.Persistence`) را ممیزی کردند. نتیجه اجماع کارگروه:
- **معماری کلان `mod.finance`، انطباق دوگانه (IFRS + ایران) و هم‌راستایی با مدل `Definition-Only` تأیید است و نیازی به بازنویسی ندارد.**
- **رأی اجماعی هر ۵ عضو:** **`Approved with Conditions` (تأیید مشروط)** — کارگروه **۲۴ یافته جدید و غیرتکراری** (۱۲ بحرانی، ۱۰ مهم، ۲ متوسط) شناسایی کرد که پیش از ورود به کدنویسی هر فاز باید در اسناد فنی و پیش‌نیازهای پلتفرم اعمال شوند.

| عضو کارگروه | کد یافته‌ها | بحرانی (Critical) | مهم (High) | متوسط (Medium) | رأی نهایی (Sign-Off) |
|---|---|:---:|:---:|:---:|---|
| **حسابرس رسمی و مشاور مالیاتی ایران** | `TAX-01..05` | ۲ | ۲ | ۱ | `Approved with Conditions` |
| **ممیز کنترل داخلی، حراست و ضدتقلب** | `SEC-01..05` | ۳ | ۲ | ۰ | `Approved with Conditions` |
| **مدیر مهندسی، پروژه و هزینه‌یابی تعمیرات** | `ENG-01..05` | ۳ | ۲ | ۰ | `Approved with Conditions` |
| **معمار ارشد پلتفرم PEMS و SQL** | `PLAT-01..05` | ۲ | ۲ | ۱ | `Approved with Conditions` |
| **متخصص محصول ERP، UX و استقرار** | `ERP-01..04` | ۲ | ۲ | ۰ | `Approved with Conditions` |
| **جمع کل کارگروه** | **۲۴ یافته** | **۱۲** | **۱۰** | **۲** | **تأیید مشروط به اعمال پیش‌نیازها** |

---

## ۲. یافته‌های ۱۲گانه بحرانی (Critical Blockers — پیش‌شرط ورود به کدنویسی)

### ۲.۱ پیش‌شرط‌های مسدودکننده فاز ۱ (`1A` و `1B`)
| کد | عضو | خلاصه یافته بحرانی | اصلاح الزامی |
|---|---|---|---|
| **`PLAT-02`** | معمار PEMS | **محدودیت موتور فعلی `/f` و `operation.invoke`:** بررسی واقعی `FormEngine.cs` و `OperationDefinitions.cs` نشان داد فرم‌ها فقط تخت هستند و `IReadOnlyList<TLine>` رد می‌شود؛ پس فرم سند ۵۰ ردیفه و فاکتور خرید فعلاً قابل ساخت نیست. | **اولین Story پلتفرمی:** افزودن `FieldKind.EditableLines` + کامپوننت ثبت‌شده `pems-editable-lines` در `PEMS.UI` + پشتیبانی `IReadOnlyList<TLine>` در `OperationInvokeAction` (منطبق با Robust Flexibility). |
| **`PLAT-01`** | معمار PEMS | **گلوگاه Deadlock در `PostJournal`:** ترکیب قفل `OfficialSequenceNumber` + `IntegrityHash` + انبار/بودجه باعث صف‌بندی و Deadlock می‌شود. | جدول تجمیعی `FinLedgerSequences` با `sp_getapplock` در آخرین میلی‌ثانیه قبل از `Commit` (یا مهروموم دوره‌ای) + ترتیب قفل ثابت (`Budget -> Inventory -> Sequence`). |
| **`TAX-02`** | حسابرس مالیاتی | **ریسک رد دفاتر الکترونیکی ۱۴۰۴ (ماده ۹۷):** نبود قفل غیرقابل بازگشت ارسال دوره‌ای و تناقض احتمالی تاریخ سند با شماره رسمی. | افزودن جدول `FinElectronicBookSubmissions`، وضعیت غیرقابل بازگشت `TaxBookSubmitted` روی `FinFiscalPeriods` و تخصیص شماره رسمی صرفاً به ترتیب تاریخ (`FinalizePeriodNumbering`). |
| **`SEC-02`** | حراست/COSO | **فاکتورسازی مضاعف یک `PO`/`IRN` بین دو شرکت (Cross-Company Double-Billing):** نبود کنترل مالکیت شرکتی `PO`/`IRN` و سقف سراسری فاکتورشدن `IrnReceiptLineId`. | الزام تطابق شرکتی `PO`/`IRN`/`Contract` از طریق `FinOrgScopeCompanyMaps`، کنترل سراسری مقدار `IrnReceiptLineId` و هشدار `CROSS_COMPANY_DUPLICATE_INVOICE`. |
| **`SEC-03`** | حراست/COSO | **دور زدن `SoD` با ویرایش پیش‌نویس (Proxy-Draft):** کنترل فعلی فقط `CreatedBy != Poster` است؛ همچنین `FinPostingRules` و Reopen دوره فاقد Maker-Checker و `FinControlAlerts` قابل خودبستن است. | ارتقای `Hard SoD` به `Approver NOT IN {CreatedBy, LastUpdatedBy, Submitter}`؛ `3-Distinct-Actors` برای شبا؛ Maker-Checker + `StepUp` برای `FinPostingRules` و Reopen دوره؛ ممنوعیت بستن هشدار توسط `RelatedEmployeeId`. |
| **`ERP-01`** | متخصص ERP | **نبود معماری استقرار اولیه و نقل مانده (Cutover / Brownfield Go-Live):** نبود `OpeningBalance` در انبار ریالی، نبود حساب واسط انتقال و نبود ورود گردش میان‌سالی (YTD). | افزودن معین `999901` (حساب واسط انتقال با مانده صفر پس از Cutover)، افزودن `OpeningBalance` به `FinInventoryValuationMovements` و تعریف `IFinanceCutoverOperations`. |
| **`ERP-02`** | متخصص ERP | **شکاف UX روزمره حسابداران:** نبود ورود کیبورد-محور/کپی‌پیست اکسل در سند، نبود **قطعی‌سازی دسته‌ای (`PostJournalsBatchAsync`)** و نبود سوییچ واقعی ریال/تومان و پریست تاریخ جلالی. | افزودن ناوبری کیبورد/کپی‌پیست اکسل و فوتر تراز زنده به `pems-editable-lines`، افزودن `PostJournalsBatchAsync` (مرتب‌سازی خودکار تاریخی)، `DisplayUnit` در گریدها و پریست تاریخ جلالی در `page-filters`. |

### ۲.۲ پیش‌شرط‌های مسدودکننده فاز ۲ و ۳
| کد | عضو | خلاصه یافته بحرانی | اصلاح الزامی |
|---|---|---|---|
| **`SEC-01`** | حراست/COSO | **سرقت مسیر پرداخت و پرداخت اضطراری بدون کنترل پیشگیرانه:** نبود قید تطابق `(LegalEntityId, VendorId)` در `FinPaymentOrders` با شبا؛ نبود الزام `AdvancePaymentBond` برای پیش‌پرداخت؛ نبود `SPLIT_PAYMENT`. | افزودن Composite FK شبا، ممنوعیت ویرایش شبا `Active`، الزام ضمانت‌نامه پیش‌پرداخت، الزام تأیید دوگانه + `StepUp` برای پرداخت‌های اضطراری/بدون PO و افزودن قاعده `SPLIT_PAYMENT`. |
| **`ENG-01`** | مدیر مهندسی | **نقص مدل صورت‌وضعیت در برابر شرایط عمومی پیمان ایران:** نبود `PreFinal`، نبود مدل **تعدیل** (و خروج آن از سقف +/-۲۵٪)، نبود **مصالح پای‌کار (MOS)**، نبود سقف ۱۰٪ **کارهای جدید (ماده ۲۹ ج)** و نبود **تأیید چنددیسیپلینه**. | افزودن `PreFinal`، فیلدهای شاخص تعدیل و `MaterialsOnSiteNetBase`، قید مجزای +/-۲۵٪ (بدون تعدیل) و ۱۰٪ کارهای جدید، صفر بودن MOS در `Final`، و جدول `FinIpcDisciplineSignOffs`. |
| **`ENG-02`** | مدیر مهندسی | **نبود سند حسابداری خسارت تأخیر (`PenaltyAmountBase`) و `Back-charge`:** نبود حساب بستانکار در ماتریس سند خودکار باعث عدم تراز سند IPC می‌شود. | افزودن معین `620101` (درآمد خسارت تأخیر) و `113201` (مطالبات Back-charge)، ستون `BackChargeAmountBase` و محاسبه VAT/ماده ۳۸/حسن انجام کار پیش از کسر جریمه. |
| **`ENG-03`** | مدیر مهندسی | **دوباره‌شماری هزینه نیروی انسانی تعمیرات (`710102` vs حقوق):** نبود جدول نرخ استاندارد نفر-ساعت و حساب جذب بستانکار. | افزودن جدول `FinLaborStandardRates`، معین `710901` (جذب هزینه نیروی انسانی داخلی) و قاعده `WO_LABOR_ABSORPTION` برای تفکیک دقیق OPEX و جذب در CIP. |
| **`TAX-01`** | حسابرس مالیاتی | **نقص‌های سامانه مودیان برای نفت/پتروشیمی:** نبود **حد مجاز فروش (ماده ۶)**، نقد/نسیه (`cap`/`insp`)، شناسه قرارداد الگوی ۴ (`crn`)، کوتاژ صادراتی الگوی ۷ (`cdcn`/`cdcd`) و **عوارض آلایندگی (ماده ۲۷)**. | افزودن فیلدهای `cap/insp/crn/cdcn/cdcd/odt/odam/olam`، کنترل سقف حد مجاز فروش ماده ۶، و حساب مستقل عوارض آلایندگی پرداختنی (ماده ۲۷). |

---

## ۳. یافته‌های مهم (High) و متوسط (Medium) کارگروه

| کد | شدت | عضو | خلاصه یافته و اصلاح الزامی |
|---|:---:|---|---|
| **`PLAT-03`** | High | معمار PEMS | افزودن `LegalEntityId/FiscalYearId/FiscalPeriodId` و Covering Index روی `FinJournalLines`، جدول تجمیعی `FinAccountPeriodBalances` (تراز زیر 20ms) و پارتیشن‌بندی بر اساس `FiscalYearId`. |
| **`PLAT-04`** | High | معمار PEMS | دفاع دولایه چندشرکتی: اینترفیس `ILegalEntityScoped` + `HasQueryFilter` سراسری (Fail-Closed) در `PEMSDbContext` + Guard ورودی `/d` و `/a` با `FinUserCompanyAccess`. |
| **`SEC-04`** | High | حراست/COSO | ارتقای `IntegrityHash` از `SHA-256` ساده به **`HMAC-SHA256`** با کلید خارج از SQL (`*.secrets.env`) + Root Hash روزانه خارج از DB + SQL Ledger/`RowHmac` برای جداول کنترلی (`VendorBank`, `Alerts`, `UserCompanyAccess`). |
| **`SEC-05`** | High | حراست/COSO | تفکیک مجوز صدور و تأیید چک صیاد، `UQ_FinCheques_Book_Leaf`، `PaymentOrderId` اجباری برای چک پرداختی، `StepUp` برای `ReleaseGuarantee` و جدول `FinPettyCashVouchers`. |
| **`TAX-03`** | High | حسابرس مالیاتی | **حذف ارجاع به ماده ۱۰۴ منسوخ‌شده ق.م.م**؛ افزودن **تبصره ۹ ماده ۵۳ (مالیات تکلیفی اجاره املاک)** و ردیابی **رفع تعهد ارزی ماده ۱۴۱** برای معافیت صادرات. |
| **`TAX-04`** | High | حسابرس مالیاتی | افزودن **کد ردیف پیمان (`SsoContractRowNumber`)**، حالت `SsoDirectRemittance` (واریز مستقیم از سپرده به تأمین اجتماعی) و قاعده سند مجزای ۵٪ سهم کارفرما در قراردادهای عمرانی. |
| **`ENG-04`** | High | مدیر مهندسی | پشتیبانی کامل **IAS 16.14** در اورهال (Turnaround): حذف خودکار ارزش دفتری جزء قبلی (`ReplacedFixedAssetId` → حساب `710209`) و `ReferenceData` سیاست CAPEX/OPEX. |
| **`ENG-05`** | High | مدیر مهندسی | افزودن `StoreReservation` به `FinBudgetTransactions`، ثبت `RAV` ارزی/تاریخ‌دار، محاسبه LCC به ارز گزارشگری بدون اثر تورم، و تفکیک LCC روی `EquipmentId` (تجهیز دوار) در برابر `FunctionalLocationId`. |
| **`ERP-03`** | High | متخصص ERP | **سوئیچر سراسری شرکت و سال مالی** در هدر PEMS (با رنگ متمایز شرکت) + نمای تجمیعی مدیرعامل + ستون `CounterpartyLegalEntityId` برای معاملات بین‌شرکتی. |
| **`ERP-04`** | High | متخصص ERP | افزودن جدول سبک **`FinApInvoiceSettlements`** در فاز ۱ (برای واقعی‌بودن `AP Aging` پیش از فاز ۲) و **تفکیک فاز ۱ به `1A` (GL+Cutover+AP) و `1B` (اتصال P2P و انبار ریالی)**. |
| **`PLAT-05`** | Medium | معمار PEMS | جایگزینی `RowVersion` روی `FinBudgetLines` با `UPDATE` اتمیک شرطی SQL؛ و `UPDLOCK, ROWLOCK` + Bounded Retry + مرتب‌سازی صعودی `MaterialItemId` روی `FinInventoryValuationLayers`. |
| **`TAX-05`** | Medium | حسابرس مالیاتی | تفکیک حساب `212101` (دارایی مالیات معوق) از `412101` (بدهی مالیات معوق)، تفکیک استهلاک غیرقابل قبول مازاد تجدید ارزیابی (تبصره ۱ ماده ۱۴۹) و افزودن `BeneficiaryNationalId` / `PartyCustomerId` / `BouncedTrackingCode` به `FinCheques`. |

---

## ۴. نقشه اجرایی پیشنهادی کارگروه (گام‌های بعدی)

1. **گام ۱ (به‌روزرسانی اسناد به نسخه ۲.۰ — Baseline Freeze):** ادغام هر ۲۴ اصلاح کارگروه (`TAX-01..05`, `SEC-01..05`, `ENG-01..05`, `PLAT-01..05`, `ERP-01..04`) در اسناد `01`، `04`، `05`، `06`، `07` و `08` و تفکیک رسمی فاز ۱ به **`Phase 0 (Platform Prerequisite: EditableLines)` ← `Phase 1A (Core Multi-Company GL + Cutover + AP)` ← `Phase 1B (P2P 3-Way Match + Inventory Valuation)`**.
2. **گام ۲ (تبدیل به Backlog اجرایی):** تهیه سند شکست کار `Epic / Story / Slice` آماده ثبت در Jira و `plan/rows/`.
3. **گام ۳ (ثبت در مخزن):** Commit و PR بسته مطالعاتی نهایی `docs/finance/` برای تأیید رسمی تیم.
