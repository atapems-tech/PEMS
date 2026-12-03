# مطالعات ماژول فایننس PEMS — بخش ۵: طراحی فنی دقیق فاز ۱ (دیتابیس، عملیات و تعاریف)

**نسخه:** ۱.۰  
**تاریخ:** ۱۴۰۵/۰۹/۱۰ (2026-12-01)  
**مبنا:** مصوبات مالک محصول (`D1..D5`)، کد فعلی PEMS (`PEMS.Domain`، `PEMS.Application`) و مدل `Definition-Only`

---

## ۱. دامنه فنی فاز ۱ (Phase 1 — Multi-Company Core Ledger + P2P/AP + Electronic Books)

فاز ۱ ستون فقرات مالی `mod.finance` را با رعایت کامل **چندشرکتی از روز اول (`LegalEntity`)** و اتصال مستقیم به موجودیت‌های واقعی فعلی PEMS (`Vendor`، `PurchaseOrder`، `IrnReceipt`، `IrnReceiptLine`، `MaterialItem`، `Project`، `Department`) پیاده‌سازی می‌کند:

1. مدیریت شرکت‌ها (`LegalEntity`)، سال‌های مالی شمسی (`FiscalYear`) و دوره‌های ماهانه (`FiscalPeriod`) با قفل مرحله‌ای.
2. کدینگ حسابداری چندسطحی (`FinAccount`) + ابعاد تفصیلی شناور (`FinDimensionType` / `FinDimensionValue`).
3. دفتر کل دوطرفه تغییرناپذیر (`FinJournalEntry` / `FinJournalLine`) با شماره رسمی متوالی بدون وقفه (ویژه سامانه دفاتر تجاری الکترونیکی).
4. موتور صدور سند خودکار (`FinPostingRule`) و حساب واسط `GR/IR` متصل به `IrnReceipt` و انبار ریالی (میانگین موزون).
5. حساب‌های پرداختنی (`FinSupplierInvoice` / `FinSupplierInvoiceLine`) و موتور **تطبیق سه‌جانبه (3-Way Matching: PO ↔ IRN ↔ Invoice)** با آستانه تلرانس و گردش کار بررسی اختلاف.
6. خروجی‌های استاندارد فاز ۱: تراز آزمایشی (۴ و ۸ ستونی)، مرور حساب‌ها، دفتر روزنامه/کل و **خروجی استاندارد Excel/CSV دفاتر تجاری الکترونیکی**.

> **نکته واقعی از بررسی کد فعلی PEMS:** در وضعیت فعلی ریپو، `IrnReceipt` دارای `PurchaseOrderId` در سطح Header و جزئیات کالا در `IrnReceiptLine` است و موجودیت `PurchaseOrderLine` هنوز ایجاد نشده است (به گام ۷ تدارکات موکول شده). بنابراین موتور تطبیق سه‌جانبه در فاز ۱ به‌صورت **دوحالته** طراحی می‌شود:
> - **تطبیق مبلغ کل و تأمین‌کننده** با `PurchaseOrder (PoId, VendorId, Value, Currency)`؛
> - **تطبیق مقدار و کد کالا در سطح ردیف** با `IrnReceiptLine (IrnReceiptLineId, MaterialItemId, Quantity)`، با کلید اختیاری `PurchaseOrderLineId` آماده برای زمان افزوده‌شدن جدول ردیف‌های PO.

---

## ۲. نمودار ارتباط موجودیت‌ها (Phase 1 ERD)

```mermaid
erDiagram
    FinLegalEntity ||--o{ FinFiscalYear : owns
    FinFiscalYear ||--o{ FinFiscalPeriod : contains
    FinLegalEntity ||--o{ FinAccount : defines
    FinAccount ||--o{ FinAccount : parent_of
    FinLegalEntity ||--o{ FinDimensionValue : scopes
    FinDimensionType ||--o{ FinDimensionValue : categorizes
    FinLegalEntity ||--o{ FinJournalEntry : posts
    FinFiscalPeriod ||--o{ FinJournalEntry : locks
    FinJournalEntry ||--o{ FinJournalLine : has
    FinAccount ||--o{ FinJournalLine : targets
    FinJournalLine ||--o{ FinJournalLineDimension : tagged_with
    FinDimensionValue ||--o{ FinJournalLineDimension : references
    FinLegalEntity ||--o{ FinPostingRule : configures
    FinLegalEntity ||--o{ FinSupplierInvoice : receives
    FinSupplierInvoice ||--o{ FinSupplierInvoiceLine : contains
    FinSupplierInvoice ||--o{ FinThreeWayMatchResult : evaluated_by
    FinLegalEntity ||--o{ FinInventoryValuationLayer : values
```

---

## ۳. مشخصات دقیق جداول پایگاه داده (SQL Server / EF Core 10)

**قواعد مشترک تمام جداول فاز ۱:**
- تمام موجودیت‌ها از `BaseEntity` (`PEMS.Domain.Common`) ارث‌بری می‌کنند (`CreatedAt`, `CreatedBy`, `UpdatedAt`, `UpdatedBy`, `IsDeleted` — با منع کامل Hard Delete در جداول مالی).
- پیشوند نام جداول در دیتابیس: `Fin*` (ایزوله و خوانا در کنار جداول موجود PEMS).
- تمام فیلدهای مبلغ: `decimal(18, 4)` و نرخ ارز: `decimal(18, 6)`.
- تمام جداول تراکنشی دارای `RowVersion` (`byte[]` / `rowversion`) برای Optimistic Concurrency هستند.

### ۳.۱ جداول هسته چندشرکتی، دوره مالی و کدینگ

| جدول | کلید اصلی | ستون‌های کلیدی و کلیدهای خارجی | ایندکس‌ها و محدودیت‌ها (Constraints) |
|---|---|---|---|
| **`FinLegalEntities`** | `LegalEntityId (int)` | `Code (nvarchar(20))`, `NameFa (nvarchar(200))`, `NameEn (nvarchar(200))`, `NationalId (nvarchar(11))`, `EconomicCode (nvarchar(20))`, `RegistrationNo (nvarchar(50))`, `FunctionalCurrency (nvarchar(3) = 'IRR')`, `TaxMemoryId (nvarchar(50)?)`, `IsActive (bit)` | `UQ_FinLegalEntities_Code`, `UQ_FinLegalEntities_NationalId` |
| **`FinOrgScopeCompanyMaps`** | `MapId (int)` | `LegalEntityId (FK)`, `ScopeEntityType (nvarchar(30): Project, Warehouse, Department)`, `ScopeEntityId (int)`, `IsActive (bit)` | `UQ_FinOrgScope_Type_Entity` — نگاشت غیرتخریبی موجودیت‌های موجود PEMS (که `LegalEntityId` ندارند) به شرکت متناظر (`AUD-01`). |
| **`FinUserCompanyAccess`** | `AccessId (int)` | `UserId (nvarchar(450))`, `LegalEntityId (FK)`, `IsDefault (bit)`, `IsActive (bit)` | `UQ_FinUserCompany (UserId, LegalEntityId)` — ایزوله‌سازی سخت‌گیرانه تمام `/d`ها و `[PemsOperation]`ها در سطح شرکت (`AUD-01`). |
| **`FinFiscalYears`** | `FiscalYearId (int)` | `LegalEntityId (FK)`, `Code (nvarchar(20))` مثلاً `1405`, `TitleFa`, `StartDateUtc (date)`, `EndDateUtc (date)`, `StartDateJalali (nvarchar(10))`, `EndDateJalali (nvarchar(10))`, `Status (nvarchar(20): Open, Closing, Closed)` | `UQ_FinFiscalYears_Company_Code`, `CK_FinFiscalYears_Dates (EndDateUtc > StartDateUtc)` |
| **`FinFiscalPeriods`** | `FiscalPeriodId (int)` | `LegalEntityId (FK)`, `FiscalYearId (FK)`, `PeriodNumber (int: 1..13)`, `TitleFa`, `StartDateUtc`, `EndDateUtc`, `GlStatus (Open, SoftClosed, HardLocked, TaxBookSubmitted)` (`TAX-02`: وضعیت `TaxBookSubmitted` غیرقابل بازگشایی است), `ApStatus`, `InventoryStatus`, `RowVersion` | `UQ_FinFiscalPeriods_Year_Num`؛ بازگشایی `SoftClosed/HardLocked` نیازمند Maker-Checker + `StepUp` + ثبت هشدار `PERIOD_REOPENED` (`SEC-03`). |
| **`FinElectronicBookSubmissions`** | `SubmissionId (long)` | `LegalEntityId (FK)`, `FiscalYearId (FK)`, `FromPeriodId`, `ToPeriodId`, `FromOfficialSeq`, `ToOfficialSeq`, `TaxPortalTrackingNo (nvarchar(60))`, `FileSha256Hash (varbinary(32))`, `SubmittedAtUtc`, `Status` | قفل قطعی و ممیزی ارسال دوره‌ای به سامانه دفاتر تجاری الکترونیکی ۱۴۰۴ (`TAX-02`). |
| **`FinLedgerSequences`** | `SequenceId (int)` | `LegalEntityId (FK)`, `FiscalYearId (FK)`, `LastOfficialSeq (bigint)`, `LastIntegrityHmac (varbinary(32))`, `KeyVersion (int)` | `UQ_FinLedgerSeq_Company_Year` — بروزرسانی اتمیک در آخرین میلی‌ثانیه با `sp_getapplock` جهت حذف Deadlock (`PLAT-01`). |
| **`FinAccounts`** | `AccountId (int)` | `LegalEntityId (FK)`, `ParentAccountId (int? FK)`, `Code (nvarchar(30))`, `NameFa`, `NameEn`, `Level (tinyint: 1=Group, 2=General, 3=Subsidiary)`, `AccountType (Asset, Liability, Equity, Revenue, Expense, OffBalance)`, `NormalBalance (Debit, Credit)`, `IsPostingAllowed (bit)`, `IsMonetaryAccount (bit)` (تفکیک اقلام پولی/غیرپولی برای تسعیر ارز طبق `IFRIC 22` — `AUD-05`), `RequireCostCenter (bit)`, `RequireParty (bit)`, `RequireProject (bit)`, `RequireAsset (bit)`, `TaxDeductibleFlag (nvarchar(20): Deductible, NonDeductible, Exempt)`, `IsActive (bit)` | `UQ_FinAccounts_Company_Code`; فقط سطح `Subsidiary` اجازه `IsPostingAllowed = 1` دارد. |
| **`FinDimensionTypes`** | `DimensionTypeId (int)` | `Code (nvarchar(30): PARTY, COST_CENTER, PROJECT, ASSET, CONTRACT, WORK_ORDER)`, `NameFa`, `NameEn`, `SourceEntityName (nvarchar(80)?)` | `UQ_FinDimensionTypes_Code` (Shipped Reference Data) |
| **`FinDimensionValues`** | `DimensionValueId (int)` | `LegalEntityId (FK)`, `DimensionTypeId (FK)`, `Code (nvarchar(40))`, `NameFa`, `NameEn`, `ExternalEntityId (int?)` (اشاره به `VendorId` / `DepartmentId` / `ProjectId` / `AssetId` / `ContractId`), `IsActive (bit)` | `UQ_FinDimensionValues_Company_Type_Code`, ایندکس روی `(LegalEntityId, DimensionTypeId, ExternalEntityId)` |

### ۳.۲ جداول دفتر کل دوطرفه و موتور سند خودکار

| جدول | کلید اصلی | ستون‌های کلیدی و کلیدهای خارجی | ایندکس‌ها و محدودیت‌ها (Constraints) |
|---|---|---|---|
| **`FinJournalEntries`** | `JournalEntryId (long)` | `LegalEntityId (FK)`, `FiscalYearId (FK)`, `FiscalPeriodId (FK)`, `CounterpartyLegalEntityId (int?)` (تراکنش‌های بین‌شرکتی — `ERP-03`), `DraftNumber (nvarchar(30))`, `OfficialSequenceNumber (bigint?)` (فقط هنگام `Posted`، متوالی تاریخ‌محور), `IntegrityHmac (varbinary(32)?)` (**`HMAC-SHA256`** با کلید خارج از SQL در `*.secrets.env` + `KeyVersion` + Root Hash روزانه — `SEC-04`), `JournalDateUtc (date)`, `JournalDateJalali (nvarchar(10))`, `JournalType (Manual, AutoGrIr, AutoAp, AutoInventory, CutoverOpening, Opening, Closing, Reversal)`, `Status (Draft, Submitted, Posted, Reversed)`, `SourceModule (nvarchar(40)?)`, `SourceDocumentType (nvarchar(40)?)`, `SourceDocumentId (long?)`, `ReversalOfJournalId (long? FK)`, `TotalDebitBase (decimal(18,4))`, `TotalCreditBase (decimal(18,4))`, `Description (nvarchar(500))`, `SubmittedByEmployeeId (int?)`, `PostedAtUtc (datetime2?)`, `PostedByEmployeeId (int?)`, `RowVersion` | `UQ_FinJournalEntries_OfficialSeq` (فیلترشده `WHERE OfficialSequenceNumber IS NOT NULL`), `CK_FinJournalEntries_Balanced`, **Hard SoD (`SEC-03`)**: `PostedByEmployeeId NOT IN {CreatedBy, LastUpdatedBy, SubmittedByEmployeeId}`. |
| **`FinJournalLines`** | `JournalLineId (long)` | `JournalEntryId (FK)`, `LegalEntityId (int)`، `FiscalYearId (int)`، `FiscalPeriodId (int)` (`PLAT-03`), `LineNo (int)`, `AccountId (FK)`, `Description (nvarchar(400))`, `CurrencyCode (nvarchar(3))`, `ExchangeRate (decimal(18,6))`, `DebitOriginal (decimal(18,4))`, `CreditOriginal (decimal(18,4))`, `DebitBase (decimal(18,4))`, `CreditBase (decimal(18,4))`, `ReferenceCode (nvarchar(60)?)` | پارتیشن‌بندی از روز اول بر اساس `FiscalYearId` + Covering Index `IX_FinJournalLines_Ledger (LegalEntityId, FiscalYearId, AccountId, FiscalPeriodId) INCLUDE (DebitBase, CreditBase, JournalEntryId)` (`PLAT-03`). |
| **`FinAccountPeriodBalances`** | `BalanceId (long)` | `LegalEntityId (FK)`, `FiscalYearId (FK)`, `FiscalPeriodId (FK)`, `AccountId (FK)`, `PrimaryCostCenterDimId (int?)`, `PeriodDebitBase`, `PeriodCreditBase`, `RowVersion` | جدول تجمیعی اتمیک برای تراز آزمایشی و داشبورد زیر `20ms` (`PLAT-03`). |
| **`FinJournalLineDimensions`** | `JournalLineDimensionId (long)` | `JournalLineId (FK)`, `FiscalYearId (int)` (هم‌تراز پارتیشن), `DimensionTypeId (FK)`, `DimensionValueId (FK)` | `UQ_FinJournalLineDim (JournalLineId, DimensionTypeId)` |
| **`FinPostingRules`** | `PostingRuleId (int)` | `LegalEntityId (FK)`, `EventKey (nvarchar(60))`, `ConditionJson (nvarchar(max)?)`, `DebitAccountId (FK)`, `CreditAccountId (FK)`, `Priority (int)`, `Status (Draft, Approved, Inactive)`, `ApprovedByEmployeeId`, `IsActive (bit)` | تغییر قواعد نیازمند Maker-Checker + `StepUp` (`SEC-03`). |
| **`FinAccountingOutbox`** | `OutboxId (long)` | `LegalEntityId (FK)`, `EventKey (nvarchar(60))`, `SourceModule`, `SourceDocumentType`, `SourceDocumentId (long)`, `PayloadJson (nvarchar(max))`, `Status (Pending, Processed, FailedDeadLetter)`, `RetryCount (int)`, `LastError`, `ProcessedJournalEntryId (long?)`, `CreatedAtUtc` | `UQ_FinOutbox_Idempotency (SourceModule, SourceDocumentType, SourceDocumentId, EventKey)` — جداسازی کامل عملیات انبار/تدارکات از قفل دوره مالی (`UPG-PLAT-01`). |

### ۳.۳ جداول حساب‌های پرداختنی (AP)، تطبیق سه‌جانبه و انبار ریالی پایه

| جدول | کلید اصلی | ستون‌های کلیدی و کلیدهای خارجی | ایندکس‌ها و محدودیت‌ها (Constraints) |
|---|---|---|---|
| **`FinSupplierInvoices`** | `SupplierInvoiceId (long)` | `LegalEntityId (FK)`, `InternalNumber (nvarchar(30))`, `DocumentType (nvarchar(20): Invoice, CreditNote, DebitNote)` (`AUD-04`), `OriginalInvoiceId (long? FK)`, `VendorId (int FK -> Vendors.VendorId)`, `VendorInvoiceNumber (nvarchar(60))`, `InvoiceDateUtc`, `InvoiceDateJalali (nvarchar(10))`, `DueDateUtc`, `PurchaseOrderId (int? FK -> PurchaseOrders.PoId)`, `ContractId (int? FK -> Contracts.ContractId)`, `ContractTaxRegNo (nvarchar(12)?)` (شناسه قرارداد مودیان `crn` — `TAX-01`), `RentWithholdingTaxBase (decimal(18,4))` (تبصره ۹ ماده ۵۳ — `TAX-03`), `CurrencyCode (nvarchar(3))`, `ExchangeRate (decimal(18,6))`, `SubTotalOriginal`, `VatAmountOriginal`, `TotalAmountOriginal`, `TotalAmountBase`, `TaxPortalInvoiceId (nvarchar(40)?)`, `VatCreditStatus (Pending, Accepted, Rejected, Exempt)`, `ThreeWayMatchStatus (NotChecked, Matched, ToleranceWarning, MismatchBlocked, OverrideApproved)`, `Status (Draft, Matched, Submitted, Approved, Posted, PartiallyPaid, Paid, Cancelled)`, `PostedJournalEntryId (long? FK)`, `RowVersion` | `UQ_FinSupplierInvoices_DuplicateGuard` + کنترل مالکیت شرکتی `PO/IRN` و سقف سراسری فاکتورشدن `IrnReceiptLineId` در کل هلدینگ (`SEC-02`). |
| **`FinApInvoiceSettlements`** | `SettlementId (long)` | `LegalEntityId (FK)`, `SupplierInvoiceId (FK)`, `PaymentJournalLineId (long? FK)`, `PaymentOrderId (long?)`, `SettledAmountBase (decimal(18,4))`, `SettledAtUtc` | تسویه کامل/جزئی فاکتور در فاز `1A` برای واقعی‌بودن `AP Aging` پیش از فاز ۲ (`ERP-04`). |
| **`FinSupplierInvoiceLines`** | `SupplierInvoiceLineId (long)` | `SupplierInvoiceId (FK)`, `LineNo`, `MaterialItemId (int? FK -> MaterialItems.MaterialItemId)`, `IrnReceiptLineId (int? FK -> IrnReceiptLines.IrnReceiptLineId)`, `PurchaseOrderLineId (int?)`, `ExpenseAccountId (int? FK -> FinAccounts)`, `CostCenterDimensionId (int? FK)`, `Description`, `Quantity (decimal(18,4))`, `UnitPriceOriginal (decimal(18,4))`, `LineNetOriginal`, `VatRatePercent (decimal(5,2))`, `VatAmountOriginal`, `LineTotalBase` | ایندکس سراسری روی `IrnReceiptLineId` برای منع Over-Billing بین‌شرکتی (`SEC-02`). |
| **`FinThreeWayMatchResults`** | `MatchResultId (long)` | `SupplierInvoiceId (FK)`, `CheckedAtUtc`, `CheckedByEmployeeId`, `PoAmountOriginal`, `IrnTotalQuantity`, `InvoicedQuantity`, `QuantityVariance`, `PriceVarianceAmount`, `PriceVariancePercent`, `Outcome (Matched, WithinTolerance, Blocked)`, `DetailsJson (nvarchar(max))` | تاریخچه کامل هر بار اجرای تطبیق سه‌جانبه (برای ممیزی و حراست). |
| **`FinInventoryValuationLayers`** | `ValuationLayerId (long)` | `LegalEntityId (FK)`, `WarehouseId (int FK)`, `MaterialItemId (int FK)`, `ValuationMethod (WeightedAvg, FIFO, Specific)`, `QuantityOnHand (decimal(18,4))`, `TotalCostBase (decimal(18,4))`, `UnitCostBase (decimal(18,4))`, `LastJournalEntryId (long? FK)`, `RowVersion` | `UQ_FinInvValuation_Comp_Wh_Item`؛ `CK_FinInvValuation_NonNegative`؛ آپدیت با `UPDLOCK, ROWLOCK` + Bounded Retry و مرتب‌سازی صعودی `MaterialItemId` (`PLAT-05`). |
| **`FinInventoryValuationMovements`** | `MovementId (long)` | `LegalEntityId (FK)`, `ValuationLayerId (FK)`, `MovementType (OpeningBalance, IrnReceipt, StoreIssue, StoreReturn, LandedCostAlloc, StockAdjustment)` (`ERP-01`), `SourceInventoryTransactionId (int? FK -> InventoryTransactions)`, `StoreRequisitionLineId (int? FK -> StoreRequisitionLines)`, `QuantityDelta`, `UnitCostBase`, `TotalCostDeltaBase`, `JournalEntryId (long? FK)`, `OccurredAtUtc` | پشتیبانی کامل از موجودی ریالی اول دوره استقرار (`OpeningBalance`) و برگشت از مصرف (`StoreReturn`). |

---

## ۴. قواعد تغییرناپذیری و کنترل‌های دامنه (Domain Invariants)

1. **تخصیص شماره قطعی بدون وقفه (دفاتر الکترونیکی):**
   - `OfficialSequenceNumber` هرگز از `MAX()+1` بدون قفل ساخته نمی‌شود؛ از مکانیزم Concurrency-Safe (مشابه `INumberingService` با `UPDATE ... OUTPUT` در یک جدول شمارنده به کلید `LegalEntityId + FiscalYearId`) در همان تراکنش `PostJournal` تولید می‌شود.
   - تاریخ سند قطعی جدید نمی‌تواند از آخرین سند قطعی همان سال مالی عقب‌تر باشد (یا در صورت نیاز به سند در دوره باز قبلی، ترتیب تاریخ هنگام تولید فایل دفاتر الکترونیکی با هشدار کنترلی بازبینی می‌شود).
2. **ممنوعیت مطلق تغییر سند قطعی و کنترل SoD:**
   - در لایه سرویس دامنه (`FinanceLedgerService`) و نیز با تست واحد، هرگونه `Update`/`Delete` روی `FinJournalEntry` با `Status == Posted` رد می‌شود.
   - برای اسناد دستی (`Manual`)، کاربر ثبت‌کننده (`CreatedBy`) نمی‌تواند همان کاربر قطعی‌کننده (`PostedByEmployeeId`) باشد (**Hard SoD**).
3. **قاعده تطبیق سه‌جانبه (3-Way Matching) و جلوگیری از Over-Billing:**
   - مجموع `Quantity` تمام ردیف‌های فاکتورهای غیرلغوشده متصل به یک `IrnReceiptLineId` هرگز نمی‌تواند از مقدار تأییدشده آن رسید بیشتر باشد.
   - مجموع مبلغ فاکتورهای متصل به یک `PurchaseOrderId` در برابر `PurchaseOrder.Value` + درصد تلرانس مجاز (خوانده‌شده از `ReferenceData`) کنترل می‌شود؛ در صورت عبور از تلرانس، وضعیت `MismatchBlocked` شده و فقط با گردش کار بررسی اختلاف (تدارکات + مالی) و ثبت هشدار حراست قابل آزادسازی است.

---

## ۵. قراردادهای `[PemsOperation]` و مجوزهای فاز ۱

مطابق معماری `PEMS.Application.Interfaces` (مشابه `IAssetRegisterOperations`)، منطق فاز ۱ از طریق ۳ رابط عملیاتی در `PEMS.Application/Interfaces/Finance/` عرضه می‌شود:

### ۵.۱ `IFinanceLedgerOperations`
```csharp
public interface IFinanceLedgerOperations
{
    [PemsOperation("FinanceCompany", "Create", "Finance.Setup.Manage")]
    Task<(bool Success, string? Error, int? Id)> CreateLegalEntityAsync(...);

    [PemsOperation("FinancePeriod", "Lock", "Finance.Period.Lock")]
    Task<(bool Success, string? Error)> LockFiscalPeriodAsync(int fiscalPeriodId, string scope, string targetStatus);

    [PemsOperation("FinanceAccount", "Create", "Finance.CoA.Manage")]
    Task<(bool Success, string? Error, int? Id)> CreateAccountAsync(...);

    [PemsOperation("FinanceJournal", "CreateDraft", "Finance.Journal.Create")]
    Task<(bool Success, string? Error, long? Id)> CreateDraftJournalAsync(...);

    [PemsOperation("FinanceJournal", "Post", "Finance.Journal.Post")]
    Task<(bool Success, string? Error)> PostJournalAsync(long journalEntryId);

    [PemsOperation("FinanceJournal", "PostBatch", "Finance.Journal.Post")] // مرتب‌سازی خودکار تاریخی و شماره‌گذاری اتمیک (ERP-02)
    Task<(bool Success, string? Error, int PostedCount)> PostJournalsBatchAsync(IReadOnlyList<long> journalEntryIds);

    [PemsOperation("FinancePeriod", "FinalizeTaxBook", "Finance.LegalBooks.Export")] // قفل غیرقابل بازگشت TaxBookSubmitted (TAX-02)
    Task<(bool Success, string? Error, long? SubmissionId)> FinalizeAndSubmitElectronicBookAsync(int legalEntityId, int fiscalYearId, int fromPeriodId, int toPeriodId, string? taxPortalTrackingNo);

    [PemsOperation("FinanceCutover", "ImportOpeningBalances", "Finance.Cutover.Execute")] // استقرار اولیه + YTD مقابل 999901 (ERP-01)
    Task<(bool Success, string? Error)> ImportCutoverOpeningBalancesAsync(int legalEntityId, int fiscalYearId, string fileKey);

    [PemsOperation("FinanceJournal", "Reverse", "Finance.Journal.Reverse")]
    Task<(bool Success, string? Error, long? ReversalId)> ReverseJournalAsync(long journalEntryId, DateTime reversalDate, string reason);

    [PemsOperation("FinanceYearEnd", "RunPreCloseChecks", "Finance.Period.Lock")]
    Task<(bool Success, string? Error)> RunYearEndPreCloseChecksAsync(int legalEntityId, int fiscalYearId);

    [PemsOperation("FinanceYearEnd", "ExecuteCloseAndOpenNext", "Finance.YearEnd.Close")] // StepUpRequired (AUD-10)
    Task<(bool Success, string? Error)> CloseFiscalYearAndOpenNextAsync(int legalEntityId, int fiscalYearId, int nextFiscalYearId);

    [PemsOperation("FinanceAudit", "VerifyLedgerChain", "Finance.Audit.Verify")] // Anti-DBA Tampering Check (AUD-09)
    Task<(bool Success, string? Error)> VerifyLedgerIntegrityChainAsync(int legalEntityId, int fiscalYearId);

    [PemsOperation("FinancePeriod", "GetCloseReadiness", "Finance.Period.Lock")] // کاکپیت بستن ماهانه (UPG-ERP-01)
    Task<object> GetPeriodCloseReadinessAsync(int legalEntityId, int fiscalPeriodId);

    [PemsOperation("FinanceOutbox", "RetryFailed", "Finance.Journal.Post")] // پردازش مجدد صف خطای Outbox (UPG-PLAT-01)
    Task<(bool Success, string? Error)> RetryOutboxItemAsync(long outboxId);
}
```

### ۵.۲ `IFinanceApOperations`
```csharp
public interface IFinanceApOperations
{
    [PemsOperation("FinanceApInvoice", "CreateDraft", "Finance.Ap.Create")]
    Task<(bool Success, string? Error, long? Id)> CreateSupplierInvoiceAsync(...);

    [PemsOperation("FinanceApInvoice", "RunThreeWayMatch", "Finance.Ap.Match")]
    Task<(bool Success, string? Error, string? MatchStatus)> RunThreeWayMatchAsync(long supplierInvoiceId);

    [PemsOperation("FinanceApInvoice", "Post", "Finance.Ap.Post")]
    Task<(bool Success, string? Error, long? JournalEntryId)> PostSupplierInvoiceAsync(long supplierInvoiceId);

    [PemsOperation("FinanceInventory", "PostIrnGrIr", "Finance.Inventory.Post")]
    Task<(bool Success, string? Error, long? JournalEntryId)> PostIrnReceiptGrIrAsync(int irnReceiptId);
}
```

### ۵.۳ `IFinanceReportingOperations` (فقط‌خواندنی، سازگار با `page-filters` و `data-grid`)
- `FinanceReport.TrialBalance` (`Finance.Report.View`): تراز آزمایشی ۴، ۶ و ۸ ستونی با فیلتر `companyId`, `fiscalYearId`, `fromDate`, `toDate`, `level`.
- `FinanceReport.AccountLedger` (`Finance.Report.View`): گردش و مانده حساب کل/معین/تفصیلی با لینک Drill-Back به سند.
- `FinanceReport.GrIrRecon` (`Finance.Report.View`): گزارش مغایرت کالاهای رسیدشده بدون فاکتور (GR/IR Open Items).
- `FinanceReport.ElectronicBooksExport` (`Finance.LegalBooks.Export`): تولید داده استاندارد دفاتر روزنامه و کل الکترونیکی (آماده خروجی `file.export` به CSV/XLSX مطابق قالب سازمان امور مالیاتی).

---

## ۶. نقشه تعاریف فاز ۱ (Definitions Manifest — بدون کنترلر و ویوی استاتیک)

تمام رابط کاربری فاز ۱ از طریق فایل‌های تعریف در `PEMS.Persistence/Definitions/System/` و بدون افزایش `DefinitionRatchetTests` ساخته می‌شود:

| نوع تعریف | کلیدهای کلیدی فاز ۱ | توضیح |
|---|---|---|
| **Pages (`/p`)** | `finance-home`, `finance-companies`, `finance-fiscal-years`, `finance-coa`, `finance-journals`, `finance-journal-details`, `finance-ap-invoices`, `finance-ap-invoice-details`, `finance-trial-balance` (با ریزگردش ۴ سطحی `UPG-ERP-02`), `finance-account-ledger`, `finance-grir-recon`, `finance-electronic-books`, `finance-posting-queue` (`UPG-PLAT-01`), `finance-close-cockpit` (`UPG-ERP-01`) | ساخته‌شده با `page-filters`، `data-grid` (با `Expandable Tree Rows`)، `kpi-tile`، `record-view` و `content-blocks`. |
| **Forms (`/f`)** | `finance-company-form`, `finance-fiscal-year-form`, `finance-account-form`, `finance-journal-form`, `finance-ap-invoice-form`, `finance-period-lock-form` | فیلدهای سیستمی (مانند `NormalBalance`, `Status`) دارای `"owner": "platform"` و فیلدهای کسب‌وکار مشتری `"owner": "application"`. |
| **Actions (`/a`)** | `finance-journal-post`, `finance-journal-reverse`, `finance-period-lock`, `finance-ap-match`, `finance-ap-post`, `finance-electronic-books-export` | اکشن‌های `finance-period-lock` و `finance-journal-reverse` دارای `stepUp` (WebAuthn) هستند. |
| **Data Sources (`/d`)** | `finance-journals-grid`, `finance-ap-invoices-grid`, `finance-trial-balance-grid`, `finance-grir-grid`, `finance-accounts-options`, `finance-companies-options` | شامل `param:companyId` و ایزوله‌سازی خودکار بر اساس دسترسی شرکت کاربر. |
| **PDF Layouts (`/x`)** | `finance-journal-pdf`, `finance-trial-balance-pdf`, `finance-ap-voucher-pdf` | رندرشده با `PdfLayoutRenderer` (راست‌به‌چپ، فونت فارسی، تاریخ جلالی). |
| **Reference Data** | `finance-dimension-types`, `finance-iran-default-coa-template`, `finance-vat-rates`, `finance-match-tolerances` | قابل به‌روزرسانی سالانه بدون دیپلوی کد (Feed Package). |
| **Workflow (`Shipped`)** | `finance-journal-approval.workflow.json`, `finance-ap-mismatch-review.workflow.json` | ثبت‌شده در `PemsWorkflowContracts` با کنترل SoD. |
| **Menu** | بخش `Finance` در `menu` با شرط مجوز `Perm:Finance.*` و کلید لایسنس `mod.finance` | در صورت غیرفعال‌بودن لایسنس `mod.finance` به‌صورت خودکار مخفی می‌شود. |

---

## ۷. استراتژی تست و گیت‌های کیفیت فاز ۱

پیش از تحویل هر Slice از فاز ۱ (مطابق `tools/test-gates/gates.py` و `docs/guidelines/07-qa-check-in-the-ui.md`):
1. **تست‌های واحد دامنه (`PEMS.Tests/Finance/`):**
   - رد سند نامتوازن، رد ویرایش/حذف سند `Posted`، توالی همزمان `OfficialSequenceNumber` (Concurrency Test)، رد نقض SoD (ثبت‌کننده = قطعی‌کننده)، ایزوله‌سازی کامل دو `LegalEntity`، رد فاکتور تکراری، و تست تطبیق سه‌جانبه در ۳ حالت (`Matched`, `WithinTolerance`, `MismatchBlocked`).
2. **تست‌های پلتفرم تعاریف:**
   - `DefinitionRatchetTests` (صفر کنترلر و صفر ویوی Razor جدید).
   - `DefinitionPolicyTableTests` (پوشش مجوز تمام عملیات `IFinance*Operations`).
   - تست پوشش کلیدهای فارسی/انگلیسی (`Localization`).
3. **چک‌لیست QA مرورگر:** ایجاد دو شرکت نمونه، تعریف سال مالی ۱۴۰۵، ثبت سند دستی و قطعی‌سازی با کاربر دوم، ثبت فاکتور متصل به `PO` و `IRN` و اجرای 3-Way Match، مشاهده تراز آزمایشی و دانلود فایل اکسل دفاتر تجاری الکترونیکی.
