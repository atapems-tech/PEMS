# مطالعات ماژول فایننس PEMS — بخش ۸: طراحی فنی دقیق فاز ۳ و ۴ (دارایی ثابت، تعمیرات/LCC، مودیان، حراست و مدیرعامل)

**نسخه:** ۱.۰  
**تاریخ:** ۱۴۰۵/۰۹/۱۰ (2026-12-01)  
**پیش‌نیاز:** تکمیل فاز ۱ ([05-phase1-technical-design.md](05-phase1-technical-design.md)) و فاز ۲ ([07-phase2-technical-design.md](07-phase2-technical-design.md))

---

## ۱. دامنه فنی فاز ۳ و فاز ۴

این سند طراحی فنی دو فاز تکمیلی `mod.finance` را پوشش می‌دهد تا چرخه دارایی، نگهداری و تعمیرات، فروش/مالیات، هوش حراستی و داشبورد مدیریت ارشد کامل شود:

- **فاز ۳:**
  1. **دارایی‌های ثابت مشهود و نامشهود (`FIN-FA`):** متصل به `Asset` (`mod.assets`) و پلاک اموال حراست، مدیریت `CIP`، استهلاک اجزایی (`IAS 16`) و **دفتر موازی مالیاتی ایران (ماده ۱۴۹ ق.م.م)**، تجدید ارزیابی، جابه‌جایی و اسقاط با مجوز مالی + حراست.
  2. **هزینه‌یابی دستورکارها و چرخه عمر دارایی (`FIN-CO`):** تجمیع خودکار هزینه قطعات (حواله انبار)، نفر-ساعت (`EmployeeLaborRate`) و خدمات پیمانکاری روی هر `WorkOrder` و `Asset` برای تحلیل LCC و مقایسه `Repair vs. Replace`.
  3. **حساب‌های دریافتنی (AR)، سامانه مودیان و تسعیر ارز (`FIN-AR / FIN-TX`):** صورتحساب الکترونیکی نوع ۱/۲/۳، شناسه کالا/خدمت (`SSTID`)، خروجی استاندارد JSON/Excel برای شرکت معتمد (TSP) + کانکتور آنلاین اختیاری (`D4`)، و موتور تسعیر ارز پایان دوره (`IAS 21` / استاندارد ۱۶).
- **فاز ۴:**
  4. **موتور هوشمند کنترل داخلی و هشدارهای حراستی (`FIN-IC`):** شناسایی خودکار `Split PO`، فاکتور تکراری، تضاد منافع پرسنل-تأمین‌کننده، انحراف قیمت غیرعادی، پرداخت خارج از نوبت و تغییرات حساس.
  5. **داشبورد اجرایی مدیرعامل (CEO Cockpit) و گزارشگری مقایسه‌ای:** نمای یک‌صفحه‌ای نقدینگی، `Rolling Cash Flow Forecast` (۳۰/۶۰/۹۰ روز)، `EBITDA`، انحراف `CAPEX/OPEX`، صورت‌های مالی استاندارد ایران و IFRS، و نقش فقط‌خواندنی حسابرس مستقل.

---

## ۲. نمودار ارتباط موجودیت‌ها (Phase 3 & 4 ERD)

```mermaid
erDiagram
    FinLegalEntity ||--o{ FinFixedAssetCard : owns
    FinFixedAssetCard ||--o{ FinAssetDepreciationBook : depreciates_by
    FinFixedAssetCard ||--o{ FinAssetDepreciationRunLine : posts
    FinFixedAssetCard ||--o{ FinAssetEvent : logs
    FinLegalEntity ||--o{ FinWorkOrderCostEntry : accumulates
    FinLegalEntity ||--o{ FinCustomerInvoice : bills
    FinCustomerInvoice ||--o{ FinCustomerInvoiceLine : contains
    FinCustomerInvoice ||--o{ FinTaxPortalSubmission : exports
    FinLegalEntity ||--o{ FinExchangeRate : quotes
    FinLegalEntity ||--o{ FinFxRevaluationRun : revalues
    FinLegalEntity ||--o{ FinControlAlert : monitors
```

---

## ۳. مشخصات دقیق جداول پایگاه داده فاز ۳ و ۴ (SQL Server / EF Core 10)

### ۳.۱ خوشه دارایی‌های ثابت و استهلاک موازی (`FIN-FA`)

| جدول | کلید اصلی | ستون‌های کلیدی و کلیدهای خارجی | ایندکس‌ها و محدودیت‌ها |
|---|---|---|---|
| **`FinFixedAssetCards`** | `FixedAssetId (int)` | `LegalEntityId (FK)`, `AssetCode (nvarchar(40))`, `PropertyTagNumber (nvarchar(40))`, `LinkedPemsAssetId (int? FK -> Assets.AssetId)`, `ParentFixedAssetId (int? FK)`, `ComponentType (MainAsset, PhysicalComponent, MajorOverhaulInspection)` (`ENG-04`), `ReplacedFixedAssetId (int? FK)` (حذف خودکار NBV جزء اورهال قبلی به حساب `710209` طبق `IAS 16.14` — `ENG-04`), `AssetClassCode`, `TitleFa`, `TitleEn`, `AcquisitionDateUtc`, `CommissioningDateUtc`, `AcquisitionCostBase`, `CurrentRevaluedBase`, `RavCurrencyCode`, `RavOriginalAmount`, `RavEffectiveDateUtc` (`ENG-05`), `CostCenterDimensionId`, `CustodianEmployeeId`, `Status (CIP, Active, Impaired, Disposed, Retired)`, `RowVersion` | `UQ_FinFA_Company_Code`, `UQ_FinFA_Company_Tag`؛ سیاست CAPEX/OPEX از `ReferenceData` (`finance-capex-policy-rules`). |
| **`FinAssetDepreciationBooks`** | `DepreciationBookId (int)` | `FixedAssetId (FK)`, `BookType (AccountingIFRS, TaxIranArt149)`, `Method (StraightLine, DecliningBalance, UnitsOfProduction)`, `UsefulLifeMonths (int?)`, `TaxArt149GroupCode`, `AnnualRatePercent`, `TaxHistoricalCostBase`, `NonDeductibleRevalDepBase` (تفکیک استهلاک غیرقابل قبول مازاد تجدید ارزیابی تبصره ۱ ماده ۱۴۹ — `TAX-05`), `SalvageValueBase`, `AccumulatedDepreciationBase`, `NetBookValueBase`, `LastRunPeriodId (int?)`, `RowVersion` | `UQ_FinFABook_Asset_BookType` |
| **`FinAssetDepreciationRunLines`** | `RunLineId (long)` | `LegalEntityId (FK)`, `FiscalPeriodId (FK)`, `FixedAssetId (FK)`, `BookType`, `DepreciationAmountBase`, `AccumulatedAfterBase`, `NetBookAfterBase`, `JournalEntryId (long? FK)` (فقط کتاب `AccountingIFRS` سند دفتر کل می‌زند؛ کتاب مالیاتی برای اظهارنامه نگهداری می‌شود) | `UQ_FinDepRun_Period_Asset_Book` (جلوگیری از استهلاک تکراری در یک ماه). |
| **`FinAssetEvents`** | `AssetEventId (long)` | `FixedAssetId (FK)`, `EventType (CapitalizeFromCip, Revaluation, Impairment, Transfer, Disposal, Scrap)`, `EventDateUtc`, `AmountBase`, `EngineeringApprovedById`, `FinanceApprovedById`, `SecurityExitPermitNo (nvarchar(40)?)` (مجوز خروج حراست), `SecurityApprovedById`, `JournalEntryId (long? FK)` | رویدادهای `Disposal` و `Scrap` بدون هر سه تأیید (مهندسی + مالی + حراست) و `WebAuthn Step-Up` قطعی نمی‌شوند. |

### ۳.۲ خوشه هزینه‌یابی دستورکارها و چرخه عمر دارایی (`FIN-CO`)

| جدول | کلید اصلی | ستون‌های کلیدی و کلیدهای خارجی | ایندکس‌ها و محدودیت‌ها |
|---|---|---|---|
| **`FinWorkOrderCostEntries`** | `WoCostEntryId (long)` | `LegalEntityId (FK)`, `WorkOrderId (int FK -> WorkOrders.WorkOrderId)`, `EquipmentId (int? FK -> Equipments.EquipmentId)`, `AssetId (int? FK -> Assets.AssetId)`, `FunctionalLocationId (int? FK)`, `ProjectId (int? FK)`, `CostElement (Material, Labor, Contractor, Overhead)`, `CapexOrOpex (OPEX, CAPEX)`, `Quantity`, `UnitRateBase`, `TotalCostBase (decimal(18,4))`, `ReportingCurrencyCode`, `TotalCostReportingCurrency` (تحلیل LCC بدون اثر تورم — `ENG-05`), `EstimatedDowntimeLossBase (decimal(18,4)?)`, `SourceDocumentType (StoreIssue, StoreReturn, LaborLog, SupplierInvoice, IPC)`, `SourceDocumentId (long)`, `JournalEntryId (long? FK)`, `OccurredAtUtc` | ایندکس روی `(EquipmentId)` (تجهیزات دوار) و `(FunctionalLocationId)` برای LCC دقیق. |
| **`FinLaborStandardRates`** | `LaborRateId (int)` | `LegalEntityId (FK)`, `CraftOrDisciplineCode`, `RateType (Normal, Overtime, Shift, Turnaround)`, `HourlyRateBase (decimal(18,4))`, `EffectiveFromUtc`, `EffectiveToUtc` | مبنای سند `WO_LABOR_ABSORPTION` (`710102/211101` مقابل `710901` — `ENG-03`). |

### ۳.۳ خوشه فروش (AR)، سامانه مودیان، مالیات معوق و تسعیر ارز (`FIN-AR / FIN-TX`)

| جدول | کلید اصلی | ستون‌های کلیدی و کلیدهای خارجی | ایندکس‌ها و محدودیت‌ها |
|---|---|---|---|
| **`FinCustomers`** | `CustomerId (int)` | `LegalEntityId (FK)`, `Code (nvarchar(30))`, `NameFa`, `NameEn`, `BuyerType (LegalEntity, Individual, CivicPartnership, ForeignExport)`, `NationalId (nvarchar(11))`, `EconomicCode (nvarchar(20))`, `PostalCode (nvarchar(10))`, `CreditLimitBase (decimal(18,4))`, `IsActive` | `UQ_FinCustomers_Company_Code`, `UQ_FinCustomers_Company_NatId` — تعریف مستقل در `mod.finance` به دلیل نبود موجودیت `Customer` در سورس فعلی PEMS (`AUD-02`). |
| **`FinCustomerInvoices`** | `CustomerInvoiceId (long)` | `LegalEntityId (FK)`, `InvoiceNumber`, `CustomerId (int FK -> FinCustomers.CustomerId)`, `InvoiceType (Type1_B2B, Type2_B2C, Type3)`, `InvoicePattern (1..7)`, `InvoiceSubject (Original, Correction, Cancellation, SalesReturn)`, `TaxCategory (Standard, OilPetroSpecial_Art26, ZeroRatedExport, Exempt)`, `ContractTaxRegNo (crn)` (الگوی ۴ — `TAX-01`), `CustomsDeclNo (cdcn)` و `CustomsDeclDate (cdcd)` (الگوی ۷ صادرات — `TAX-01`), `FxRepatriationStatus (NotApplicable, Pending, Settled, Partial)` و `CbiRepatriationRef` (ماده ۱۴۱ — `TAX-03`), `ReferenceTaxId`, `SettlementMethod (Cash, Credit, Mixed)`, `CashPaidAmount (cap)` و `CreditAmount (insp)` (`TAX-01`), `PollutionLevyAmount` (عوارض آلایندگی ماده ۲۷ — `TAX-01`), `InvoiceDateUtc`, `InvoiceDateJalali`, `PortalSubmissionDeadlineUtc`, `CurrencyCode`, `ExchangeRate`, `SubTotalOriginal`, `VatAmountOriginal`, `TotalAmountBase`, `TaxPortalStatus`, `TaxPortalUniqueId`, `Status`, `PostedJournalEntryId`, `RowVersion` | `UQ_FinCustInv_Company_Number` + کنترل **حد مجاز فروش ماده ۶** (`SalesLimitBase` — `TAX-01`). |
| **`FinCustomerInvoiceLines`** | `CustomerInvoiceLineId (long)` | `CustomerInvoiceId (FK)`, `LineNo`, `Sstid (nvarchar(13))`, `TaxUomCode`, `Description`, `Quantity`, `NetWeight (nw)` (صادرات), `UnitPriceOriginal`, `DiscountOriginal`, `VatRatePercent`, `VatAmountOriginal`, `OtherTaxCode/Rate/Amount (odt/odr/odam)` و `OtherLegalFeeAmount (olam)` (`TAX-01`), `LineTotalBase` | کنترل طول ۱۳ رقمی `Sstid` پیش از صدور صورتحساب نوع ۱. |
| **`FinTaxPortalSubmissions`** | `SubmissionId (long)` | `LegalEntityId (FK)`, `CustomerInvoiceId (FK)`, `Channel (OfflineFileExport, TspConnector)`, `PayloadFileKey (nvarchar(200))`, `ResponseCode`, `ResponseMessage`, `SubmittedAtUtc` | ممیزی کامل تمام فایل‌های خروجی یا ارسال‌های اختیاری به شرکت معتمد (TSP). |
| **`FinDeferredTaxSchedules`** | `ScheduleId (long)` | `LegalEntityId (FK)`, `FiscalYearId (FK)`, `SourceType (DepreciationTempDiff, Revaluation, Provision)`, `AccountingBase`, `TaxBase`, `TemporaryDifference`, `ApplicableTaxRatePercent`, `DeferredTaxAssetOrLiability`, `JournalEntryId (long? FK)` | پشتیبانی از `IAS 12` / استاندارد ۳۵ ایران و گزارش تطبیق سود حسابداری و درآمد مشمول مالیات (`AUD-06`). |
| **`FinExchangeRates`** و **`FinFxRevaluationRuns`** | `ExchangeRateId (int)` / `RevalRunId (int)` | نرخ‌های ارز بر اساس نوع نرخ (`Official_Nima`, `CenterExchange`, `Agreed`) با تاریخ اعتبار؛ و اجرای تسعیر پایان دوره (`IAS 21 / IFRIC 22`) **صرفاً برای حساب‌های دارای `FinAccounts.IsMonetaryAccount = 1`** (عدم تسعیر پیش‌پرداخت‌های ارزی — `AUD-05`). | `UQ_FinFxRate_Currency_Type_Date` |

### ۳.۴ خوشه کنترل داخلی و موتور هشدارهای حراستی (`FIN-IC`)

| جدول | کلید اصلی | ستون‌های کلیدی و کلیدهای خارجی | ایندکس‌ها و محدودیت‌ها |
|---|---|---|---|
| **`FinControlAlerts`** | `AlertId (long)` | `LegalEntityId (FK)`, `AlertCode (SPLIT_PO, SPLIT_PAYMENT, CROSS_COMPANY_DUPLICATE_INVOICE, DUPLICATE_INVOICE, CONFLICT_OF_INTEREST, PRICE_ANOMALY, URGENT_OUT_OF_QUEUE, BANK_IBAN_CHANGE, PERIOD_REOPENED, SOD_VIOLATION_ATTEMPT, ASSET_UNMATCHED_TAG)`, `Severity (Info, Medium, High, Critical)`, `SourceModule`, `SourceDocumentType`, `SourceDocumentId (long)`, `RelatedEmployeeId (int?)`, `RelatedVendorId (int?)`, `AmountInvolvedBase`, `SummaryFa`, `EvidenceJson (nvarchar(max))`, `Status (Open, UnderInvestigation, ClearedFalsePositive, ConfirmedIncident)`, `AssignedSecurityUserId`, `SecondApproverUserId`, `ResolutionNote`, `ResolvedAtUtc`, `RowHmac (varbinary(32))` | **Append-Only + `RowHmac`** (`SEC-04`)؛ ممنوعیت بستن هشدار توسط `RelatedEmployeeId` و الزام تأیید دوطرفه برای `ClearedFalsePositive` هشدارهای `Critical` (`SEC-03`). |

---

## ۴. منطق الگوریتم‌های موتور هشدار حراستی (Hangfire + Real-Time Hooks)

| کد هشدار | زمان اجرا | قاعده تشخیص | اقدام خودکار سیستم |
|---|---|---|---|
| **`SPLIT_PO`** | پس از ثبت/ارسال هر PO (آنی + شبانه) | مجموع مبلغ POهای یک تأمین‌کننده یا یک درخواست‌کننده در بازه `N` روز (مثلاً ۱۴ روز، قابل تنظیم در `ReferenceData`) از سقف نصاب معامله کوچک/متوسط عبور کند در حالی که هر PO جداگانه زیر سقف است. | ثبت هشدار `High` برای حراست + نمایش بنر در کارتابل تأیید PO. |
| **`CONFLICT_OF_INTEREST`** | هنگام ثبت/ویرایش تأمین‌کننده یا شبا | تطابق `Iban`، `NationalId`، شماره همراه یا کدپستی تأمین‌کننده/اعضای هیئت‌مدیره با جدول `Employees` در `core.organization`. | مسدودسازی فعال‌شدن شبا + ثبت هشدار `Critical` برای مدیر حراست. |
| **`PRICE_ANOMALY`** | هنگام ثبت فاکتور یا PO | انحراف قیمت واحد بیش از `X%` (مثلاً ۲۵٪) نسبت به میانگین وزنی خریدهای ۱۲ ماه گذشته همان `MaterialItemId` در کاتالوگ قطعات. | ثبت هشدار `Medium/High` برای حراست و تدارکات. |
| **`SOD_VIOLATION_ATTEMPT`** | آنی در سرویس دامنه | تلاش کاربر برای قطعی‌سازی سند یا تأیید پرداختی که خود او ایجاد کرده است. | مسدودسازی قطعی عملیات (`403`) + ثبت هشدار `High` در `FinControlAlerts`. |
| **`ASSET_UNMATCHED_TAG`** | پس از هر اموال‌گردانی بارکد (`mod.assets`) | وجود تجهیز فیزیکی بدون کارت دارایی ثابت یا کارت دارایی فعال بدون رؤیت فیزیکی. | گزارش مغایرت برای مالی و حراست جهت پیگیری. |

---

## ۵. قراردادهای `[PemsOperation]` و داشبورد اجرایی فاز ۳ و ۴

### ۵.۱ عملیات دامنه فاز ۳ و ۴
- `IFinanceFixedAssetOperations`: `CreateCard`, `CapitalizeCip`, `RunMonthlyDepreciation` (Hangfire Job), `RequestDisposal`, `ApproveDisposalSecurity` (`StepUp`), `ApproveDisposalFinance` (`StepUp`).
- `IFinanceCostingOperations`: `RecordWorkOrderCost`, `GetAssetLccSummary`, `GetBadActorsByCost`.
- `IFinanceArTaxOperations`: `CreateCustomerInvoice`, `PostCustomerInvoice`, `ExportMoadianBatch` (تولید JSON/Excel استاندارد TSP), `RunFxRevaluation`.
- `IFinanceSecurityControlOperations`: `RunAnomalyScanJob`, `GetSecurityAlerts`, `ResolveAlert` (`Finance.SecurityAlerts.Manage`).

### ۵.۲ عملیات خواندنی داشبورد مدیرعامل و CFO (`IFinanceExecutiveReads` — سازگار با `kpi-tile` و `record-view`)
- `FinanceExec.KpiSummary` (`first: true`): موجودی نقد و بانک کل (ریالی و ارزی)، تعهدات ۳۰ روز آینده، درصد تحقق بودجه OPEX و CAPEX، حاشیه EBITDA، تعداد هشدارهای `Critical` باز حراست.
- `FinanceExec.RollingCashForecast`: جدول پیش‌بینی جریان نقد ۳۰ / ۶۰ / ۹۰ روزه (ورودی‌های AR + خروجی‌های AP، چک‌های صیاد، صورت‌وضعیت‌ها، حقوق و مالیات).
- `FinanceExec.FinancialStatements`: ترازنامه و سود و زیان مقایسه‌ای در دو نمای **استاندارد ایران (سازمان حسابرسی)** و **IFRS** با قابلیت خروجی PDF (`PdfLayoutRenderer`) و اکسل.
- **نقش حسابرس مستقل (`Finance.Auditor.ReadOnly`):** دسترسی فقط‌خواندنی (بدون هیچ اکشن نوشتاری) به تمام اسناد، ضمایم، تاریخچه گردش کار، دفاتر الکترونیکی و `FinControlAlerts` برای حسابرسی پایان سال.

---

## ۶. نقشه تعاریف فاز ۳ و ۴ (Definitions Manifest)

| نوع تعریف | کلیدهای کلیدی فاز ۳ و ۴ |
|---|---|
| **Pages (`/p`)** | `finance-fixed-assets`, `finance-asset-details`, `finance-depreciation-runs`, `finance-wo-costing`, `finance-asset-lcc`, `finance-ar-invoices`, `finance-moadian-workbench`, `finance-fx-rates`, `finance-security-alerts`, `finance-ceo-cockpit`, `finance-cfo-dashboard`, `finance-financial-statements`, `finance-auditor-portal` |
| **Forms (`/f`)** | `finance-fixed-asset-form`, `finance-cip-capitalize-form`, `finance-asset-disposal-form`, `finance-ar-invoice-form`, `finance-fx-rate-form`, `finance-alert-resolution-form` |
| **Actions (`/a`)** | `finance-depreciation-run`, `finance-asset-dispose-approve` (`stepUp`), `finance-moadian-export`, `finance-fx-reval-run`, `finance-alert-resolve` |
| **PDF Layouts (`/x`)** | `finance-balance-sheet-pdf`, `finance-income-statement-pdf`, `finance-moadian-invoice-pdf`, `finance-asset-card-pdf`, `finance-ceo-executive-brief-pdf` |
| **Reference Data** | `finance-tax-art149-depreciation-groups` (جدول ماده ۱۴۹ ق.م.م)، `finance-moadian-uoms`، `finance-anomaly-thresholds` |
