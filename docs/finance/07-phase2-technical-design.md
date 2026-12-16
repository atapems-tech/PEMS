# مطالعات ماژول فایننس PEMS — بخش ۷: طراحی فنی دقیق فاز ۲ (بودجه، خزانه‌داری، صیاد و پیمانکاران)

**نسخه:** ۱.۰  
**تاریخ:** ۱۴۰۵/۰۹/۱۰ (2026-12-01)  
**پیش‌نیاز:** تکمیل هسته چندشرکتی و دفتر کل فاز ۱ ([05-phase1-technical-design.md](05-phase1-technical-design.md))

---

## ۱. دامنه فنی فاز ۲

فاز ۲ چهار قابلیت حیاتی را روی هسته چندشرکتی (`FinLegalEntities`) و دفتر کل فاز ۱ می‌افزاید و عملاً نیازهای **مدیر مالی، مدیر مهندسی، مدیر تدارکات، مدیر حراست و مدیرعامل** را در چرخه تعهد تا پرداخت به هم پیوند می‌دهد:

1. **بودجه‌بندی و کنترل تعهدات (`FIN-BG`):** بودجه OPEX/CAPEX/پروژه (WBS/AFE)، ثبت خودکار پیش‌تعهد (`MaterialRequisition`)، تعهد قطعی (`PurchaseOrder` / `Contract`)، واقعی (`SupplierInvoice` / `ContractorIPC`) و متمم/جابه‌جایی بودجه.
2. **خزانه‌داری، بانک، چک صیاد و تضامین (`FIN-TR`):** حساب‌های بانکی (ریالی/ارزی)، تنخواه‌گردان، دستور پرداخت با `WebAuthn Step-Up`، دسته‌چک و چک صیادی ۱۶ رقمی، ضمانت‌نامه‌های بانکی با یادآور سررسید و مغایرت بانکی.
3. **صورت‌وضعیت پیمانکاران (`FIN-IPC`):** چرخه کامل تأیید فنی (مهندسی) ← کنترل قرارداد (تدارکات) ← اعمال کسور قانونی (پیش‌پرداخت، حسن انجام کار، بیمه ماده ۳۸، VAT، مالیات تکلیفی) ← پرداخت و فرآیند آزادسازی سپرده‌ها (تحویل موقت/قطعی و مفاصاحساب ماده ۳۸).
4. **ماتریس تفویض اختیار پویا (`DoA`) و حفاظت حساب بانکی تأمین‌کنندگان:** خوانش نصاب معاملات سالانه از `ReferenceData`، اعمال پویا در `PEMS.WorkflowPlatform`، و تأیید دومرحله‌ای + حراستی شماره شبا تأمین‌کنندگان.

---

## ۲. نمودار ارتباط موجودیت‌ها (Phase 2 ERD)

```mermaid
erDiagram
    FinLegalEntity ||--o{ FinBudgetHeader : budgets
    FinBudgetHeader ||--o{ FinBudgetLine : defines
    FinBudgetLine ||--o{ FinBudgetTransaction : tracks
    FinLegalEntity ||--o{ FinBankAccount : holds
    FinLegalEntity ||--o{ FinVendorBankAccount : verifies
    FinBankAccount ||--o{ FinChequeBook : issues
    FinChequeBook ||--o{ FinCheque : contains
    FinLegalEntity ||--o{ FinPaymentOrder : authorizes
    FinPaymentOrder ||--o{ FinPaymentAllocation : settles
    FinPaymentOrder ||--o| FinCheque : pays_via
    FinLegalEntity ||--o{ FinBankGuarantee : tracks
    FinBankAccount ||--o{ FinBankStatement : imports
    FinBankStatement ||--o{ FinBankStatementLine : reconciles
    FinLegalEntity ||--o{ FinContractorProgressBill : bills
    FinContractorProgressBill ||--o{ FinContractorProgressBillLine : details
    FinContractorProgressBill ||--o{ FinContractorRetentionRelease : releases
```

---

## ۳. مشخصات دقیق جداول پایگاه داده فاز ۲ (SQL Server / EF Core 10)

تمام جداول زیر از `BaseEntity` ارث‌بری کرده، مقید به `LegalEntityId` بوده و با `decimal(18,4)` و `RowVersion` طراحی می‌شوند.

### ۳.۱ خوشه بودجه‌بندی و کنترل تعهدات (`FIN-BG`)

| جدول | کلید اصلی | ستون‌های کلیدی و کلیدهای خارجی | ایندکس‌ها و محدودیت‌ها |
|---|---|---|---|
| **`FinBudgetHeaders`** | `BudgetHeaderId (int)` | `LegalEntityId (FK)`, `FiscalYearId (FK)`, `Code`, `TitleFa`, `BudgetType (OPEX, CAPEX, Project)`, `ControlMode (HardBlock, Warn, TrackOnly)`, `Status (Draft, Submitted, Approved, Locked)`, `ApprovedByEmployeeId`, `RowVersion` | `UQ_FinBudgetHeaders_Company_Year_Code` |
| **`FinBudgetLines`** | `BudgetLineId (long)` | `BudgetHeaderId (FK)`, `AccountId (int? FK)`, `CostCenterDimensionId (int? FK)`, `ProjectId (int? FK -> Projects.ProjectId)`, `WbsCode (nvarchar(40)?)`, `AfeNumber (nvarchar(40)?)`, `ApprovedAmountBase (decimal(18,4))`, `RevisedAmountBase (decimal(18,4))`, `PreEncumberedBase`, `EncumberedBase`, `ActualSpentBase` | آپدیت اتمیک شرطی SQL (`UPDATE ... WHERE Available >= @Amt`) به‌جای `RowVersion` جهت حذف خطای رقابت در ساعات اوج (`PLAT-05`). |
| **`FinBudgetTransactions`** | `BudgetTransactionId (long)` | `LegalEntityId (FK)`, `BudgetLineId (FK)`, `TransactionType (Original, Amendment, TransferIn, TransferOut, PreEncumbrance, Encumbrance, Actual, Release)`, `AmountBase (decimal(18,4))`, `SourceModule`, `SourceDocumentType (MR, PO, Contract, StoreReservation, Invoice, IPC)` (`ENG-05`: رزرو انبار در بودجه), `SourceDocumentId (long)`, `OccurredAtUtc`, `ReferenceNote` | **Append-Only** (SQL Ledger / `RowHmac` — `SEC-04`)؛ ایندکس روی `(SourceDocumentType, SourceDocumentId)`. |

### ۳.۲ خوشه خزانه‌داری، بانک، چک صیاد و تضامین (`FIN-TR`)

| جدول | کلید اصلی | ستون‌های کلیدی و کلیدهای خارجی | ایندکس‌ها و محدودیت‌ها |
|---|---|---|---|
| **`FinBankAccounts`** | `BankAccountId (int)` | `LegalEntityId (FK)`, `BankNameFa`, `BranchCode`, `AccountNumber`, `Iban (nvarchar(26))`, `CurrencyCode (nvarchar(3))`, `GlAccountId (FK -> FinAccounts)`, `IsActive` | `UQ_FinBankAccounts_Company_Iban` |
| **`FinVendorBankAccounts`** | `VendorBankAccountId (int)` | `LegalEntityId (FK)`, `VendorId (FK -> Vendors.VendorId)`, `BankNameFa`, `Iban (nvarchar(26))`, `AccountHolderName`, `Status (PendingFinance, PendingSecurity, Active, Rejected, Suspended)`, `FinanceApprovedById`, `SecurityApprovedById`, `RowHmac (varbinary(32))` (`SEC-04`), `RowVersion` | `UQ_FinVendorBank_Comp_Vendor_Iban`؛ **قفل `3-Distinct-Actors` + `StepUp`** (`CreatedBy != FinanceApprover != SecurityApprover` — `SEC-03`)؛ ممنوعیت ویرایش رکورد `Active` (`SEC-01`). |
| **`FinPettyCashFunds`** و **`FinPettyCashVouchers`** | `PettyCashFundId (int)` / `VoucherId (long)` | حساب تنخواه با `MaxLimitBase` + جدول اسناد تنخواه (`SEC-05`: سقف هر تراکنش از `ReferenceData`، پیوست اجباری فاکتور، منع تسویه فاکتور تأمین‌کنندگان دارای PO از تنخواه، الزام شمارش فیزیکی پیش از شارژ مجدد). | جلوگیری از دور زدن `3-Way Match` و قفل شبا از طریق تنخواه. |
| **`FinPaymentOrders`** | `PaymentOrderId (long)` | `LegalEntityId (FK)`, `PaymentBatchId (long? FK)` (`UPG-ERP-04`), `OrderNumber (nvarchar(30))`, `PayeeVendorId (int? FK)`, `PayeeEmployeeId (int? FK)`, `VendorBankAccountId (int? FK)`, `SourceBankAccountId (int? FK)`, `PaymentMethod (BankTransfer, SayadCheque, PettyCash, LcSettlement)`, `CurrencyCode`, `ExchangeRate`, `TotalAmountOriginal`, `TotalAmountBase`, `IsUrgentOutOfQueue (bit)` (کنترل پیشگیرانه: تأیید دوگانه `CFO + Security/CEO` با `StepUp` و سقف ماهانه + قاعده `SPLIT_PAYMENT` — `SEC-01`), `DoaTierCode`, `Status (Draft, Submitted, Approved, Paid, Cancelled)`, `StepUpVerifiedAtUtc`, `PostedJournalEntryId (long? FK)`, `RowHmac`, `RowVersion` | `UQ_FinPaymentOrders_Company_Number` + **Composite FK تطابق اجباری `(LegalEntityId, PayeeVendorId)` با `FinVendorBankAccounts`** (`SEC-01`) + الزام `AdvancePaymentBond` فعال برای پرداخت‌های `AdvancePayment`. |
| **`FinPaymentBatches`** | `PaymentBatchId (long)` | `LegalEntityId (FK)`, `BatchNumber`, `ProposedDateUtc`, `TotalOrdersCount`, `TotalAmountBase`, `PriorityWeightsJson`, `Status (Draft, Submitted, Approved, ExportedToBank, Settled)`, `StepUpVerifiedById`, `BankExportFileKey` | موتور بسته پرداخت و بهینه‌ساز نقدینگی/Cash Pooling با تأیید یکجای `StepUp` و خروجی فایل پایا/ساتنا (`UPG-ERP-04`). |
| **`FinPaymentAllocations`** | `PaymentAllocationId (long)` | `PaymentOrderId (FK)`, `TargetType (SupplierInvoice, ContractorIPC, AdvancePayment, RetentionRelease, SsoRelease)`, `TargetDocumentId (long)`, `AllocatedAmountOriginal`, `AllocatedAmountBase` | جلوگیری از اضافه‌پرداخت نسبت به مانده باز سند هدف. |
| **`FinChequeBooks`** | `ChequeBookId (int)` | `LegalEntityId (FK)`, `BankAccountId (FK)`, `SeriesPrefix`, `StartLeafNo (bigint)`, `EndLeafNo (bigint)`, `CustodianEmployeeId`, `Status (Active, Exhausted, Closed)` | کنترل فیزیکی-حراستی برگه‌های دسته‌چک. |
| **`FinCheques`** | `ChequeId (long)` | `LegalEntityId (FK)`, `Direction (Payable, Receivable)`, `ChequeBookId (int? FK)`, `LeafNumber (nvarchar(30))`, `SayadId (nvarchar(16))`, `IssueDateJalali`, `DueDateUtc`, `DueDateJalali`, `AmountBase`, `PartyVendorId (int?)`, `PartyCustomerId (int?)` (`TAX-05`), `BeneficiaryNationalId (nvarchar(11))` (منع چک در وجه حامل — `TAX-05`), `EndorsedToPartyId (int?)`, `BouncedTrackingCode (nvarchar(40)?)`, `SayadStatus (Issued, RegisteredInSayad, ConfirmedByReceiver, Endorsed, Cleared, Bounced, Voided)`, `PaymentOrderId (long? FK)` (اجباری برای `Payable` — `SEC-05`), `RowVersion` | `UQ_FinCheques_SayadId`, `UQ_FinCheques_Book_Leaf` (`SEC-05`)، تفکیک مجوز `Finance.Cheque.Issue` از `Finance.Cheque.StatusApprove`، الزام پیوست تصویر برای `Voided/Endorsed`. |
| **`FinBankGuarantees`** | `BankGuaranteeId (int)` | `LegalEntityId (FK)`, `Direction (Received, Issued)`, `GuaranteeType (BidBond, PerformanceBond, AdvancePaymentBond, RetentionBond)`, `IssuingBankName`, `GuaranteeNumber`, `VendorId (int? FK)`, `ContractId (int? FK -> Contracts.ContractId)`, `AmountBase`, `IssueDateUtc`, `ExpiryDateUtc`, `Status (Active, Extended, Released, Claimed, Expired)`, `MemorandumJournalId (long? FK)` | یادآور خودکار Hangfire در ۳۰، ۱۵ و ۷ روز قبل از انقضا؛ `ReleaseGuarantee` با `StepUp` + کنترل مانده صفر پیش‌پرداخت + تأیید دوگانه مالی/تدارکات (`SEC-05`). |
| **`FinBankStatements`** و **`FinBankStatementLines`** | `BankStatementId (long)` / `LineId (long)` | واردسازی صورت‌حساب بانکی (Excel/CSV/MT940)، تاریخ، شرح، مبلغ بدهکار/بستانکار، شماره پیگیری، `ReconciliationStatus (Unmatched, AutoMatched, ManualMatched)`, `MatchedJournalLineId (long? FK)` | جلوگیری از واردسازی تکراری ردیف‌های یکسان صورت‌حساب بانک. |

### ۳.۳ خوشه صورت‌وضعیت پیمانکاران (`FIN-IPC`)

| جدول | کلید اصلی | ستون‌های کلیدی و کلیدهای خارجی | ایندکس‌ها و محدودیت‌ها |
|---|---|---|---|
| **`FinContractorProgressBills`** | `ProgressBillId (long)` | `LegalEntityId (FK)`, `ContractId (int FK -> Contracts.ContractId)`, `ContractTaxRegNo (nvarchar(12)?)` (`crn` الگوی ۴ مودیان — `TAX-01`), `SsoContractRowNumber (nvarchar(30)?)` و `SsoContractType (CivilDevelopment, NonCivilMechanical, NonCivilLabor, SupplyOnly_Exempt)` (`TAX-04`), `VendorId (int FK)`, `ProjectId (int? FK)`, `BillNumber`, `BillType (Interim, PreFinal, Final, PriceAdjustment)` (`ENG-01`), `EscalationIndexBase`, `EscalationIndexPeriod`, `IsProvisionalIndex (bit)`, `MaterialsOnSiteNetBase` (`ENG-01`), `PeriodFromUtc`, `PeriodToUtc`, `CumulativeGrossBase`, `PreviousCumulativeBase`, `CurrentGrossBase`, `VatRatePercent`, `VatAmountBase`, `AdvanceRecoveryBase`, `RetentionPercent`, `RetentionAmountBase`, `SsoArticle38Percent`, `SsoArticle38AmountBase`, `WithholdingTaxBase`, `PenaltyAmountBase`, `BackChargeAmountBase` (`ENG-02`), `NetPayableBase`, `EngineeringApprovedById`, `EngineeringApprovedAtUtc`, `ProcurementCheckedById`, `Status`, `PostedJournalEntryId (long? FK)`, `RowVersion` | `UQ_FinIPC_Contract_BillNo`؛ کنترل دوگانه `ENG-01`: سقف +/-۲۵٪ (بدون تعدیل و مصالح پای‌کار) + سقف ۱۰٪ کارهای جدید (ماده ۲۹ ج)؛ در `Final` الزام `MaterialsOnSite == 0` و قفل قسط آخر تا مفاصاحساب ماده ۳۸. |
| **`FinContractorProgressBillLines`** | `ProgressBillLineId (long)` | `ProgressBillId (FK)`, `LineCategory (OriginalBoq, NewItem, MaterialsOnSite, Daywork, PriceEscalation)` (`ENG-01`), `DisciplineCode`, `VariationOrderId (int? FK)` (الزامی برای `NewItem`), `BoqItemCode`, `Description`, `WorkOrderId (int? FK)`, `AssetId (int? FK)`, `CapexOrOpex (CAPEX, OPEX)`, `PreviousQty`, `CurrentQty`, `UnitPriceBase`, `CurrentAmountBase` | تفکیک دقیق CAPEX/OPEX، کارهای جدید و مصالح پای‌کار در سطح هر ردیف. |
| **`FinIpcDisciplineSignOffs`** | `SignOffId (long)` | `ProgressBillId (FK)`, `DisciplineCode (Mechanical, Piping, Electrical, Instrumentation, Civil, QAQC)`, `ReviewerEmployeeId`, `Status (Pending, Approved, Rejected)`, `SignedAtUtc` | تأیید موازی چنددیسیپلینه در `finance-ipc-lifecycle.workflow.json` پیش از `EngApproved` (`ENG-01`). |
| **`FinContractorRetentionReleases`** | `ReleaseId (long)` | `LegalEntityId (FK)`, `ContractId (FK)`, `ReleaseType (RetentionProvisional50, RetentionFinal50, SsoArticle38Release, SsoDirectRemittance)` (`TAX-04`: واریز مستقیم به تأمین اجتماعی در صورت ابلاغیه بدهی), `AmountBase`, `CertificateNumber (nvarchar(60))`, `AttachmentFileKey (nvarchar(200))`, `Status (Draft, Approved, Paid)`, `JournalEntryId (long? FK)` | آزادسازی سپرده بیمه ماده ۳۸ بدون `CertificateNumber` و پیوست مفاصاحساب/ابلاغیه رد می‌شود. |

---

## ۴. قواعد تغییرناپذیری و کنترل‌های حراستی/مالی فاز ۲

1. **کنترل همزمان بودجه (`HardBlock`):** هنگام ثبت `PreEncumbrance` یا `Encumbrance`، ردیف `FinBudgetLine` با `RowVersion` کنترل می‌شود؛ اگر `AvailableBase < RequestedAmountBase` باشد و `ControlMode == HardBlock`، عملیات با کد خطای استاندارد `ApiFieldError` رد شده و هیچ تعهدی ایجاد نمی‌شود.
2. **کنترل تغییر سقف قرارداد (Variation Order Cap):** هنگام بررسی صورت‌وضعیت (`IPC`)، مجموع `CumulativeGrossBase` در برابر مبلغ قرارداد (`Contract`) + سقف قانونی تغییرات (مثلاً ۲۵٪ در قراردادهای پیمانکاری ایران، قابل تنظیم در `ReferenceData`) کنترل می‌شود.
3. **قفل حراستی شماره شبا (`VendorBankAccount`):**
   - هیچ `FinPaymentOrder` از نوع `BankTransfer` نمی‌تواند به حسابی با وضعیت غیر از `Active` (دارای هر دو تأیید `FinanceApprovedById` و `SecurityApprovedById`) صادر شود.
   - هرگونه تغییر یا افزودن حساب جدید، به‌طور خودکار در صف بررسی حراست و مالی قرار می‌گیرد.
4. **احراز هویت سخت‌افزاری (`WebAuthn Step-Up`) و `DoA` پویا:**
   - سقف‌های معاملات کوچک، متوسط و بزرگ از `ReferenceData` (`finance-procurement-thresholds`) خوانده شده و سطح تأیید مورد نیاز (`DoaTierCode`) در `PEMS.WorkflowPlatform` به‌صورت پویا تعیین می‌شود.
   - تأیید پرداخت‌های بالای سقف تعیین‌شده و نیز آزادسازی سپرده‌های پیمانکاران الزاماً `stepUp: { resource: "FinancePayment", action: "Approve" }` را اجرا می‌کند.
5. **پرچم پرداخت خارج از نوبت (`IsUrgentOutOfQueue`):** پرداخت‌هایی که بدون رعایت نوبت صف یا بدون PO ثبت شوند، نیاز به ثبت دلیل الزامی داشته و بلافاصله در داشبورد حراست و مدیرعامل برجسته می‌شوند.

---

## ۵. قراردادهای `[PemsOperation]` فاز ۲

### ۵.۱ `IFinanceBudgetOperations`
- `FinanceBudget.CreateHeader` / `ApproveHeader` (`Finance.Budget.Manage` / `Finance.Budget.Approve`)
- `FinanceBudget.ReservePreEncumbrance` (`Finance.Budget.Commit`) — فراخوانی‌شده از گردش کار `MaterialRequisition`
- `FinanceBudget.CommitEncumbrance` (`Finance.Budget.Commit`) — فراخوانی‌شده هنگام صدور `PurchaseOrder` یا `Contract`
- `FinanceBudget.Transfer` (`Finance.Budget.Approve`) — جابه‌جایی اعتبار بین دو ردیف بودجه با ثبت `TransferOut` و `TransferIn`

### ۵.۲ `IFinanceTreasuryOperations`
- `FinanceTreasury.RegisterVendorBank` (`Finance.VendorBank.Create`)
- `FinanceTreasury.ApproveVendorBankFinance` (`Finance.VendorBank.ApproveFinance`)
- `FinanceTreasury.ApproveVendorBankSecurity` (`Finance.VendorBank.ApproveSecurity`) — مخصوص نقش مدیر حراست
- `FinanceTreasury.CreatePaymentOrder` (`Finance.Payment.Create`)
- `FinanceTreasury.ApprovePaymentOrder` (`Finance.Payment.Approve` + `StepUpRequired`)
- `FinanceTreasury.IssueSayadCheque` / `UpdateSayadStatus` (`Finance.Cheque.Manage`)
- `FinanceTreasury.RegisterGuarantee` / `ReleaseGuarantee` (`Finance.Guarantee.Manage`)
- `FinanceTreasury.ImportBankStatement` / `AutoReconcileBank` (`Finance.BankRecon.Run`)
- `FinanceTreasury.ProposePaymentBatch` / `ApproveAndExportBatch` (`Finance.Payment.Approve` + `StepUpRequired` — `UPG-ERP-04`)
- `FinanceSecurity.SimulateSoDConflicts` (`Finance.Security.Manage` — شبیه‌ساز `Dry-Run` تعارض SoD پیش از اعطای نقش یا تفویض اختیار موقت با `finance-sod-toxic-matrix` — `UPG-SEC-01`)

### ۵.۳ `IFinanceContractorBillingOperations`
- `FinanceIpc.CreateDraft` (`Finance.Ipc.Create`)
- `FinanceIpc.ApproveTechnical` (`Finance.Ipc.ApproveEngineering`) — مخصوص مدیر مهندسی
- `FinanceIpc.CheckContractCompliance` (`Finance.Ipc.CheckProcurement`) — مخصوص مدیر تدارکات
- `FinanceIpc.CalculateAndPost` (`Finance.Ipc.Post`) — محاسبه کسور قانونی و صدور سند خودکار
- `FinanceIpc.RequestRetentionRelease` / `ApproveRetentionRelease` (`Finance.Retention.Release` + `StepUpRequired`)

---

## ۶. نقشه تعاریف فاز ۲ (Definitions Manifest)

| نوع تعریف | کلیدهای کلیدی فاز ۲ |
|---|---|
| **Pages (`/p`)** | `finance-budgets`, `finance-budget-monitor`, `finance-bank-accounts`, `finance-vendor-banks`, `finance-payment-orders`, `finance-cheques`, `finance-guarantees`, `finance-bank-reconciliation`, `finance-contractor-ipcs`, `finance-ipc-details`, `finance-retention-releases` |
| **Forms (`/f`)** | `finance-budget-form`, `finance-budget-transfer-form`, `finance-vendor-bank-form`, `finance-payment-order-form`, `finance-cheque-form`, `finance-guarantee-form`, `finance-ipc-form`, `finance-retention-release-form` |
| **Actions (`/a`)** | `finance-budget-approve`, `finance-vendor-bank-sec-approve`, `finance-payment-approve` (`stepUp`), `finance-cheque-status-update`, `finance-ipc-tech-approve`, `finance-ipc-post`, `finance-retention-release-approve` (`stepUp`) |
| **PDF Layouts (`/x`)** | `finance-payment-order-pdf`, `finance-sayad-cheque-print-pdf`, `finance-ipc-certificate-pdf`, `finance-budget-variance-pdf` |
| **Reference Data** | `finance-procurement-thresholds` (نصاب معاملات سالانه ایران)، `finance-doa-matrix`، `finance-deduction-rules` (ماده ۳۸، حسن انجام کار، پیش‌پرداخت) |
| **Workflow (`Shipped`)** | `finance-budget-approval.workflow.json`, `finance-vendor-bank-vetting.workflow.json`, `finance-payment-doa.workflow.json`, `finance-ipc-lifecycle.workflow.json` |
