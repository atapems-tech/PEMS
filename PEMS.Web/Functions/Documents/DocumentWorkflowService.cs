using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Workflow;
using PEMS.WorkflowPlatform.Dtos;
using PEMS.WorkflowPlatform.Interfaces;
using PEMS.Persistence.Services;

namespace PEMS.Web.Functions.Documents;


// ==============================================================================
// آداپتور نازک روی موتور عمومی IWorkflowRuntime برای ماژول Engineering Document. شامل:
//   - IDC واقعی (فاز D)
//   - اتصال نامه‌نگاری داخلی PEMS (فاز E) - نه ماژول Vendor Correspondence که جداست:
//       * Reject (چه از Check چه از IDC) => یک نامه‌ی داخلی رسمی خودکار ساخته می‌شود
//       * Issue => باید «واحد تحویل» مشخص شود؛ اگر بیرونی باشد، نامه‌ی خروجی رسمی اجباری است
//       * پاسخ کارفرما => باید از روی یک نامه‌ی وارده‌ی واقعی ثبت‌شده باشد، نه متن آزاد
// ==============================================================================
public class DocumentWorkflowService
    : IDocumentWorkflowService
{
    private const string Module = EngineeringDocumentFlow.Module;
    private const string BusinessObjectType = "Document";
    private const string Category = EngineeringDocumentFlow.Category;

    public const string DeliveryUnitInternalDcc = "InternalDCC";
    public const string DeliveryUnitInternalDepartment = "InternalDepartment";
    public const string DeliveryUnitExternal = "External";

    private readonly PEMSDbContext _context;
    private readonly IWorkflowRuntime _runtime;
    private readonly PEMS.Application.Interfaces.IRecordCreator _records;
    private readonly PEMS.Application.Interfaces.IAccessControlService _accessControlService;

    public DocumentWorkflowService(
        PEMSDbContext context, IWorkflowRuntime runtime, PEMS.Application.Interfaces.IRecordCreator records,
        PEMS.Application.Interfaces.IAccessControlService accessControlService)
    {
        _context = context;
        _runtime = runtime;
        _records = records;
        _accessControlService = accessControlService;
    }


    public async Task SubmitAsync(
        int documentId,
        string? comment,
        int? actionByEmployeeId,
        IReadOnlyList<string> actorRoles,
        IReadOnlyList<int>? idcDisciplineIds = null,
        string? ipAddress = null,
        string? userAgent = null)
    {
        var document = await GetDocumentOrThrowAsync(documentId);

        // طبق Phase E-04: "Revise & Resubmit" هم مثل "Rejected" یک نقطه‌ی شروع مجاز برای
        // Submit دوباره است - وگرنه ReviseAndResubmitAsync یک بن‌بست می‌ساخت.
        if (document.Status != "Draft" && document.Status != "Rejected" && document.Status != "Revise & Resubmit")
            throw new Exception($"Cannot change status from {document.Status} to Submitted");

        await _runtime.StartInstanceAsync(Module, BusinessObjectType, documentId, Category, document.ProjectId, actionByEmployeeId);

        var previousReferrals = _context.DocumentIdcReferrals.Where(r => r.DocumentId == documentId);
        _context.DocumentIdcReferrals.RemoveRange(previousReferrals);

        if (idcDisciplineIds != null)
        {
            foreach (var disciplineId in idcDisciplineIds.Distinct())
            {
                _context.DocumentIdcReferrals.Add(new DocumentIdcReferral
                {
                    DocumentId = documentId,
                    DisciplineId = disciplineId,
                    CreatedById = actionByEmployeeId,
                    CreatedDate = DateTime.Now
                });
            }
        }

        document.Status = "Submitted";
        document.ModifiedDate = DateTime.Now;

        await SaveWithConcurrencyCheckAsync();
    }


    public async Task CheckAsync(
        int documentId,
        string? comment,
        int? actionByEmployeeId,
        IReadOnlyList<string> actorRoles,
        string? ipAddress = null,
        string? userAgent = null)
    {
        var document = await GetDocumentOrThrowAsync(documentId);
        var instanceId = await GetActiveInstanceIdOrThrowAsync(documentId);

        var idcDisciplineIds = await _context.DocumentIdcReferrals
            .Where(r => r.DocumentId == documentId)
            .Select(r => r.DisciplineId)
            .ToListAsync();

        var idcParticipantRoles = idcDisciplineIds.Select(EngineeringDocumentFlow.DisciplineRole).ToList();

        await _runtime.ExecuteActionAsync(
            instanceId, "Approve", actionByEmployeeId, actorRoles, comment, ipAddress, userAgent, idcParticipantRoles);

        var updated = await _runtime.GetInstanceByIdAsync(instanceId);
        document.Status = MapStageToLegacyStatus(updated!);
        document.ModifiedDate = DateTime.Now;
        document.CheckedById = actionByEmployeeId;
        document.CheckedDate = DateTime.Now;
        document.CheckedBy = await GetEmployeeFullNameAsync(actionByEmployeeId);

        await SaveWithConcurrencyCheckAsync();
    }


    public async Task ApproveAsync(
        int documentId,
        string? comment,
        int? actionByEmployeeId,
        IReadOnlyList<string> actorRoles,
        string? ipAddress = null,
        string? userAgent = null)
    {
        var document = await GetDocumentOrThrowAsync(documentId);

        // طبق بخش M (بند ۱۵ - Hold Business Rules): سند در Hold نباید تصادفاً مثل یک سند
        // آماده/تأییدشده رفتار کند - Approve دقیقاً همان نوع «finalization» است که باید مسدود شود
        if (document.IsOnHold)
            throw new InvalidOperationException($"مدرک {document.DocumentNo} در وضعیت Hold است و قابل تأیید (Approve) نیست - ابتدا Hold را رفع کنید.");

        var instanceId = await GetActiveInstanceIdOrThrowAsync(documentId);

        await _runtime.ExecuteActionAsync(instanceId, "Approve", actionByEmployeeId, actorRoles, comment, ipAddress, userAgent);

        var updated = await _runtime.GetInstanceByIdAsync(instanceId);
        document.Status = MapStageToLegacyStatus(updated!);
        document.ModifiedDate = DateTime.Now;
        document.ApprovedById = actionByEmployeeId;
        document.ApprovedDate = DateTime.Now;
        document.ApprovedBy = await GetEmployeeFullNameAsync(actionByEmployeeId);

        await SaveWithConcurrencyCheckAsync();
    }


    public async Task RejectAsync(
        int documentId,
        string? comment,
        int? actionByEmployeeId,
        IReadOnlyList<string> actorRoles,
        string? ipAddress = null,
        string? userAgent = null)
    {
        var document = await GetDocumentOrThrowAsync(documentId);
        var instanceId = await GetActiveInstanceIdOrThrowAsync(documentId);

        await _runtime.ExecuteActionAsync(instanceId, "Reject", actionByEmployeeId, actorRoles, comment, ipAddress, userAgent);

        var updated = await _runtime.GetInstanceByIdAsync(instanceId);
        document.Status = MapStageToLegacyStatus(updated!);
        document.ModifiedDate = DateTime.Now;
        ClearCheckApproveMetadata(document);

        await SaveWithConcurrencyCheckAsync();

        await CreateInternalRejectionLetterAsync(document, "Check", comment, actionByEmployeeId);
    }


    // ==============================================================================
    // طبق Phase E-04: دقیقاً همان الگوی PermitService.ReturnForReworkAsync - موتور گردش‌کار
    // عمومی هیچ Action مجزای "Return" ندارد؛ از همان گذار واقعی "Reject" (که از هر مرحله‌ای
    // که سند در آن است در دسترس است) استفاده می‌شود، فقط به‌جای اعتماد به وضعیت ضمنی موتور
    // ("Rejected")، این‌جا صریحاً "Revise & Resubmit" ثبت می‌شود.
    // ==============================================================================
    public async Task ReviseAndResubmitAsync(
        int documentId,
        string? comment,
        int? actionByEmployeeId,
        IReadOnlyList<string> actorRoles,
        string? ipAddress = null,
        string? userAgent = null)
    {
        var document = await GetDocumentOrThrowAsync(documentId);
        var instanceId = await GetActiveInstanceIdOrThrowAsync(documentId);

        await _runtime.ExecuteActionAsync(instanceId, "Reject", actionByEmployeeId, actorRoles, comment, ipAddress, userAgent);

        document.Status = "Revise & Resubmit";
        document.ModifiedDate = DateTime.Now;
        ClearCheckApproveMetadata(document);

        await SaveWithConcurrencyCheckAsync();

        await CreateInternalRejectionLetterAsync(document, "Revise & Resubmit", comment, actionByEmployeeId);
    }


    // ==============================================================================
    // فاز E: انتخاب «واحد تحویل» بعد از Approve. اگر بیرونی باشد (DCC کارفرما/پیمانکار)،
    // یک نامه‌ی رسمی خروجی اجباری است. اگر داخلی باشد (DCC خودمان یا واحد دیگر)، ثبت نامه
    // اختیاری است - فقط اگر فیلدهای نامه پر شده باشند ساخته می‌شود.
    // ==============================================================================
    public async Task IssueAsync(
        int documentId,
        string? comment,
        int? actionByEmployeeId,
        IReadOnlyList<string> actorRoles,
        string deliveryUnitType,
        int? deliveryDepartmentId = null,
        string? externalReceiverName = null,
        string? letterNumber = null,
        string? letterSubject = null,
        string? letterBody = null,
        string? issuePurpose = null,
        string? ipAddress = null,
        string? userAgent = null)
    {
        if (deliveryUnitType != DeliveryUnitInternalDcc
            && deliveryUnitType != DeliveryUnitInternalDepartment
            && deliveryUnitType != DeliveryUnitExternal)
        {
            throw new Exception("نوع واحد تحویل نامعتبر است.");
        }

        if (deliveryUnitType == DeliveryUnitExternal)
        {
            if (string.IsNullOrWhiteSpace(externalReceiverName) || string.IsNullOrWhiteSpace(letterSubject))
                throw new Exception("برای تحویل به واحد بیرونی، نام گیرنده و موضوع نامه‌ی رسمی الزامی است.");
        }

        if (deliveryUnitType == DeliveryUnitInternalDepartment && !deliveryDepartmentId.HasValue)
            throw new Exception("برای تحویل به واحد داخلی دیگر، انتخاب واحد الزامی است.");

        var document = await GetDocumentOrThrowAsync(documentId);

        if (document.IsOnHold)
            throw new InvalidOperationException($"مدرک {document.DocumentNo} در وضعیت Hold است و قابل صدور (Issue) نیست - ابتدا Hold را رفع کنید.");

        var instanceId = await GetActiveInstanceIdOrThrowAsync(documentId);

        await _runtime.ExecuteActionAsync(instanceId, "Issue", actionByEmployeeId, actorRoles, comment, ipAddress, userAgent);

        var updated = await _runtime.GetInstanceByIdAsync(instanceId);
        document.Status = MapStageToLegacyStatus(updated!);
        document.ModifiedDate = DateTime.Now;

        // طبق Phase E-04: هدف واقعی این صدور مشخص (IFC/IFA/IFI/...) - نه مقدار قدیمی که موقع
        // Create/Edit یا یک رویژن قبلی ثبت شده بود
        if (!string.IsNullOrWhiteSpace(issuePurpose))
            document.IssuePurpose = issuePurpose;

        await SaveWithConcurrencyCheckAsync();

        var withRevisions = await _context.EngineeringDocuments
            .Include(x => x.Revisions)
            .FirstOrDefaultAsync(x => x.DocumentId == documentId);

        var latestRevision = withRevisions?.Revisions.OrderByDescending(x => x.RevisionId).FirstOrDefault();
        if (latestRevision != null)
        {
            latestRevision.IssuedDate = DateTime.Now;
            await SaveWithConcurrencyCheckAsync();
        }

        // ==============================================================================
        // نامه‌ی تحویل - اجباری فقط برای واحد بیرونی، اختیاری برای دو حالت داخلی
        // ==============================================================================
        var needsLetter = deliveryUnitType == DeliveryUnitExternal || !string.IsNullOrWhiteSpace(letterSubject);
        if (!needsLetter) return;

        var letterType = deliveryUnitType == DeliveryUnitExternal ? "Outgoing" : "Internal";
        var generatedNumber = string.IsNullOrWhiteSpace(letterNumber)
            ? GenerateLetterNumber(document.DocumentNo, "OUT")
            : letterNumber!;

        // SCRUM-1250 (wave 2f): the letter is a record of the model correspondence.letter (its defaults, rules, rich-text cleaning and knowledge-base index), not LetterService.CreateAsync
        var letterId = await CreateLetterAsync(letterType, generatedNumber, deliveryUnitType == DeliveryUnitExternal ? externalReceiverName : null,
            string.IsNullOrWhiteSpace(letterSubject) ? $"صدور مدرک {document.DocumentNo}" : letterSubject!, letterBody, "Normal", document.ProjectId, document.DisciplineId, documentId, actionByEmployeeId);

        if (deliveryUnitType == DeliveryUnitInternalDepartment && deliveryDepartmentId.HasValue)
        {
            await AddRecipientAsync(letterId, deliveryDepartmentId.Value, null);
        }
        else if (deliveryUnitType == DeliveryUnitExternal && !string.IsNullOrWhiteSpace(externalReceiverName))
        {
            await AddRecipientAsync(letterId, null, externalReceiverName);
        }
    }


    // ==============================================================================
    // پاسخ کارفرما دیگر متن آزاد نیست - باید نامه‌ی وارده‌ی واقعی انتخاب شود. این نامه اگر
    // هنوز به این مدرک وصل نبود، همین‌جا وصل می‌شود (برای ردیابی دوطرفه در تب Correspondence).
    // ==============================================================================
    public async Task RecordClientResponseAsync(
        int documentId,
        string clientStatus,
        int incomingLetterId,
        string? clientComment,
        int? actionByEmployeeId,
        IReadOnlyList<string> actorRoles,
        string? ipAddress = null,
        string? userAgent = null,
        int? revisionId = null)
    {
        // طبق فاز ۳ RBAC-ABAC: آرایه‌ی ثابت ClientResponseRoles جایگزین شد با مجوز داده‌محور
        // «Document.RecordClientResponse» (AccessControlSeeder.SeedPhase3PermissionsAsync) -
        // همون سه نقش (SystemAdmin از طریق Bypass عمومی، EngineeringManager، DocumentController).
        if (actorRoles == null || !(await _accessControlService.AuthorizeForRolesAsync(actorRoles, "Document", "RecordClientResponse")).Allowed)
            throw new UnauthorizedAccessException("شما مجاز به ثبت پاسخ کارفرما نیستید.");

        var document = await GetDocumentOrThrowAsync(documentId);

        if (document.Status != "Issued")
            throw new Exception("Client response can only be recorded on issued documents");

        var letter = await _context.Letters.FirstOrDefaultAsync(l => l.LetterId == incomingLetterId && l.IsActive);
        if (letter == null)
            throw new Exception("نامه‌ی وارده‌ی انتخاب‌شده یافت نشد.");

        if (letter.LetterType != "Incoming")
            throw new Exception("پاسخ کارفرما فقط می‌تواند از روی یک نامه‌ی وارده (Incoming) ثبت شود.");

        if (letter.RelatedDocumentId.HasValue && letter.RelatedDocumentId.Value != documentId)
            throw new Exception("این نامه از قبل به مدرک دیگری وصل شده است.");

        if (!letter.RelatedDocumentId.HasValue)
            letter.RelatedDocumentId = documentId;

        var normalizedCode = clientStatus.Trim().ToUpperInvariant();

        if (normalizedCode != "A" && normalizedCode != "B" && normalizedCode != "C" && normalizedCode != "D")
            throw new Exception($"کد وضعیت کارفرما نامعتبر است: {clientStatus} (باید A/B/C/D باشد)");

        // طبق یافته‌ی L2-01: پاسخ کارفرما مخصوص یک رویژن مشخص است، نه کل مدرک. اگر revisionId
        // داده نشود، آخرین رویژن انتخاب می‌شود - همان منطقی که ساخت رویژن جدید برای
        // SupersededRevisionId استفاده می‌کند.
        var targetRevision = revisionId.HasValue
            ? await _context.DocumentRevisions.FirstOrDefaultAsync(x => x.RevisionId == revisionId.Value && x.DocumentId == documentId)
            : await _context.DocumentRevisions
                .Where(x => x.DocumentId == documentId)
                .OrderByDescending(x => x.RevisionId)
                .FirstOrDefaultAsync();

        if (revisionId.HasValue && targetRevision == null)
            throw new Exception("رویژن انتخاب‌شده متعلق به این مدرک نیست یا یافت نشد.");

        var normalizedComment = string.IsNullOrWhiteSpace(clientComment)
            ? $"طبق نامه‌ی وارده شماره {letter.LetterNumber}"
            : $"{clientComment} (طبق نامه‌ی وارده شماره {letter.LetterNumber})";

        if (targetRevision != null)
        {
            targetRevision.ClientReviewStatus = clientStatus;
            targetRevision.ClientReviewComment = normalizedComment;
            targetRevision.ClientReviewDate = DateTime.Now;
            targetRevision.ClientReviewLetterId = incomingLetterId;
        }

        // فیلدهای هم‌نام روی Document فقط Cache آخرین رویژن هستند - برای سازگاری با خواننده‌های
        // موجود (View ها، EngineeringDocumentService DTO) دست‌نخورده نگه داشته می‌شوند
        document.ClientApprovalStatus = clientStatus;
        document.ClientComment = normalizedComment;
        document.ClientResponseDate = DateTime.Now;

        document.Status = normalizedCode switch
        {
            "A" => "Client Approved",
            _ => "Rejected"
        };

        document.ModifiedDate = DateTime.Now;

        if (document.Status == "Rejected")
            ClearCheckApproveMetadata(document);

        await SaveWithConcurrencyCheckAsync();
    }


    // ==============================================================================
    // طبق «PEMS Engineering IDC Ownership Correction»: قبلاً این متد نتیجه‌ی کل مرحله‌ی IDC
    // (که موتور بر اساس ApprovalStrategy=AllApprovalsRequired محاسبه می‌کند - یعنی حتی یک
    // Reject از یک دیسیپلین کافی بود) را مستقیماً و بدون هیچ واسطه‌ای روی Document.Status
    // می‌نوشت؛ اگر آن نتیجه "Reject" بود، متادیتای Check/Approve پاک می‌شد و یک نامه‌ی رد
    // رسمی خودکار ساخته می‌شد - یعنی یک بازبین دیسیپلین (نه سازنده‌ی مدرک، نه تأییدکننده‌ی
    // رسمی) عملاً می‌توانست کل چرخه‌ی مدرک را تک‌نفره ببندد.
    //
    // اصلاح: (۱) نتیجه‌ی این دیسیپلین به‌صورت دائمی روی DocumentIdcReferral خودش ثبت می‌شود -
    // نه فقط روی جدول گذرای موتور - تا سازنده‌ی مدرک بتواند همه‌ی نظرات را واقعاً تجمیع کند.
    // (۲) از نسخه‌ی ۳ گردش‌کار (flow documents.engineering-document-approval) به بعد،
    // خروجی مرحله‌ی IDC - چه Approve چه Reject - همیشه به مرحله‌ی Approval می‌رود، نه به پایان
    // مدرک؛ یعنی موتور دیگر instance.Status="Rejected" را از خروجی IDC تولید نمی‌کند. با این‌
    // حال، اگر مدرکی هنوز با نسخه‌ی ۲ (قدیمی) در حال اجراست، این متد صراحتاً از رد شدنِ کل
    // مدرک به‌خاطر IDC جلوگیری می‌کند - نتیجه‌ی IDC هرگز، حتی در آن حالت، معادل رد رسمی مدرک
    // گرفته نمی‌شود؛ فقط به‌عنوان "IDC Review" (منتظر ادامه) باقی می‌ماند تا سازنده/تأییدکننده
    // به‌صورت جداگانه (Reject/ReviseAndResubmit در مرحله‌ی Approval) تصمیم رسمی را بگیرد.
    // ==============================================================================
    public async Task IdcRespondAsync(
        int documentId,
        string decision,
        string? comment,
        int actorEmployeeId,
        int actorDisciplineId,
        string? ipAddress = null,
        string? userAgent = null)
    {
        var normalizedDecision = decision.Trim();
        if (normalizedDecision != "Approve" && normalizedDecision != "Comment" && normalizedDecision != "Reject")
            throw new Exception("تصمیم نامعتبر است (باید Approve/Comment/Reject باشد).");

        var document = await GetDocumentOrThrowAsync(documentId);
        var instanceId = await GetActiveInstanceIdOrThrowAsync(documentId);

        var referral = await _context.DocumentIdcReferrals
            .FirstOrDefaultAsync(r => r.DocumentId == documentId && r.DisciplineId == actorDisciplineId);
        if (referral == null)
            throw new UnauthorizedAccessException("دیسیپلین شما برای بازبینی IDC این مدرک ارجاع نشده است.");

        var actorRoles = new[] { EngineeringDocumentFlow.DisciplineRole(actorDisciplineId) };

        await _runtime.ExecuteActionAsync(instanceId, normalizedDecision, actorEmployeeId, actorRoles, comment, ipAddress, userAgent);

        referral.Status = normalizedDecision;
        referral.Comment = comment;
        referral.RespondedById = actorEmployeeId;
        referral.RespondedDate = DateTime.Now;

        var updated = await _runtime.GetInstanceByIdAsync(instanceId);

        // نتیجه‌ی IDC هرگز به‌تنهایی وضعیت مدرک را "Rejected" نمی‌کند - حتی اگر (روی نسخه‌ی
        // قدیمی‌تر گردش‌کار) موتور instance را با آن وضعیت تمام کرده باشد، این‌جا صراحتاً به
        // "IDC Review" نگه داشته می‌شود تا تصمیم رسمی جای درستش (مرحله‌ی Approval) گرفته شود.
        document.Status = updated!.Status == "Rejected" ? "IDC Review" : MapStageToLegacyStatus(updated);
        document.ModifiedDate = DateTime.Now;

        await SaveWithConcurrencyCheckAsync();
    }


    // طبق «PEMS Engineering IDC Ownership Correction»: قبلاً این متد از جداول گذرای موتور
    // گردش‌کار عمومی (WorkflowInstanceStage، فقط مربوط به آخرین Instance) می‌خواند - نه
    // Comment/پاسخ‌دهنده/تاریخ داشت و نه با بستن/تمام‌شدن Instance قابل‌اعتماد می‌ماند. حالا از
    // DocumentIdcReferral (رکورد دائمی همین مدرک، مستقل از عمر هر Instance) می‌خواند - دقیقاً
    // همان داده‌ای که سازنده‌ی مدرک برای «تجمیع نظرات IDC» (Phase 9) لازم دارد.
    public async Task<IReadOnlyList<IdcStatusItemDto>> GetIdcStatusAsync(int documentId)
    {
        var referrals = await _context.DocumentIdcReferrals
            .Include(r => r.Discipline)
            .Where(r => r.DocumentId == documentId)
            .ToListAsync();

        if (referrals.Count == 0) return Array.Empty<IdcStatusItemDto>();

        var responderIds = referrals.Where(r => r.RespondedById.HasValue).Select(r => r.RespondedById!.Value).Distinct().ToList();
        var responderNames = await _context.Employees
            .Where(e => responderIds.Contains(e.EmployeeId))
            .ToDictionaryAsync(e => e.EmployeeId, e => e.FirstName + " " + e.LastName);

        return referrals
            .Select(r => new IdcStatusItemDto
            {
                DisciplineId = r.DisciplineId,
                DisciplineName = r.Discipline?.Name ?? "?",
                Status = r.Status,
                Comment = r.Comment,
                RespondedByName = r.RespondedById.HasValue ? responderNames.GetValueOrDefault(r.RespondedById.Value) : null,
                RespondedDate = r.RespondedDate
            })
            .ToList();
    }


    // ==============================================================================
    // طبق «PEMS Engineering Workflow History Read-Path Correction»: صفحه‌ی Details از
    // EngineeringDocument.Workflows (جدول قدیمی DocumentWorkflow که فقط یک‌بار موقع Create
    // نوشته می‌شود) می‌خواند - نه از WorkflowHistory واقعی که هر Submit/Check/IDC/Approve/
    // Reject/Issue را ثبت می‌کند. این متد منبع درست را برمی‌گرداند؛ روی همه‌ی Instance های
    // این مدرک (نه فقط آخرین/فعال) چون هر چرخه‌ی Submit یک Instance جدید می‌سازد و تاریخچه‌ی
    // چرخه‌های قبلی هم باید قابل‌مشاهده بماند.
    // ==============================================================================
    public async Task<IReadOnlyList<DocumentWorkflowHistoryItemDto>> GetWorkflowHistoryAsync(int documentId)
    {
        var instanceIds = await _context.WorkflowInstances
            .Where(x => x.Module == Module && x.BusinessObjectType == BusinessObjectType && x.BusinessObjectId == documentId)
            .Select(x => x.WorkflowInstanceId)
            .ToListAsync();

        if (instanceIds.Count == 0) return Array.Empty<DocumentWorkflowHistoryItemDto>();

        var stageNames = await _context.WorkflowStages.ToDictionaryAsync(s => s.WorkflowStageId, s => s.Name);

        var rows = await _context.WorkflowHistories
            .Where(h => instanceIds.Contains(h.WorkflowInstanceId))
            .OrderBy(h => h.ActionDate)
            .ToListAsync();

        var userIds = rows.Where(r => r.UserId.HasValue).Select(r => r.UserId!.Value).Distinct().ToList();
        var userNames = await _context.Employees
            .Where(e => userIds.Contains(e.EmployeeId))
            .ToDictionaryAsync(e => e.EmployeeId, e => e.FirstName + " " + e.LastName);

        return rows.Select(h => new DocumentWorkflowHistoryItemDto
        {
            ActionType = h.ActionType,
            Decision = h.Decision,
            FromStageName = h.FromStageId.HasValue ? stageNames.GetValueOrDefault(h.FromStageId.Value) : null,
            ToStageName = h.ToStageId.HasValue ? stageNames.GetValueOrDefault(h.ToStageId.Value) : null,
            Comment = h.Comment,
            ActorName = h.UserId.HasValue ? userNames.GetValueOrDefault(h.UserId.Value) : null,
            ActionDate = h.ActionDate
        }).ToList();
    }


    // =========================
    // Helpers
    // =========================

    private async Task CreateInternalRejectionLetterAsync(
        EngineeringDocument document, string rejectedAtStage, string? comment, int? actionByEmployeeId)
    {
        await CreateLetterAsync("Internal", GenerateLetterNumber(document.DocumentNo, "REJ"), null, $"رد مدرک {document.DocumentNo} در مرحله‌ی {rejectedAtStage}",
            string.IsNullOrWhiteSpace(comment) ? "بدون توضیح ثبت‌شده." : comment, "High", document.ProjectId, document.DisciplineId, document.DocumentId, actionByEmployeeId);
    }

    /// <summary>
    /// SCRUM-1250 (wave 2f): a letter of the workflow as a record of the model correspondence.letter. The model gives what LetterService.CreateAsync gave: the response rule, the cleaned body,
    /// the default confidentiality, the knowledge-base entry; the status of a letter made here is Draft for an outgoing one and Sent for the others, as before.
    /// </summary>
    private async Task<int> CreateLetterAsync(string type, string number, string? receiver, string subject, string? body, string priority, int? project, int? discipline, int document, int? by)
        => (await _records.CreateAsync("correspondence.letter", new Dictionary<string, object?>()
        {
            ["letter-type"] = type, ["letter-number"] = number, ["letter-date"] = DateTime.Now, ["receiver"] = receiver, ["subject"] = subject, ["body"] = body, ["priority"] = priority,
            ["project"] = project, ["discipline"] = discipline, ["related-document"] = document, ["registered-by"] = by, ["state"] = type == "Outgoing" ? "draft" : "sent",
        })) is { Id: { } id } ? id : throw new InvalidOperationException("The letter was not written.");

    /// <summary>SCRUM-1080: a receiver of the letter is a record of the model correspondence.letter-recipient.</summary>
    private async Task AddRecipientAsync(int letterId, int? department, string? externalName)
    {
        var made = await _records.CreateAsync("correspondence.letter-recipient", new Dictionary<string, object?> { ["letter"] = letterId, ["type"] = "To", ["department"] = department, ["external-name"] = externalName, ["is-read"] = false });
        if (made.Id is null) throw new InvalidOperationException("The receiver of the letter was not written: " + made.Refusal);
    }

    private static string GenerateLetterNumber(string documentNo, string prefix)
        => $"{prefix}-{documentNo}-{DateTime.Now:yyyyMMdd-HHmmss}";

    private static void ClearCheckApproveMetadata(EngineeringDocument document)
    {
        document.CheckedById = null;
        document.CheckedDate = null;
        document.CheckedBy = null;
        document.ApprovedById = null;
        document.ApprovedDate = null;
        document.ApprovedBy = null;
    }

    private async Task<EngineeringDocument> GetDocumentOrThrowAsync(int documentId)
    {
        var document = await _context.EngineeringDocuments.FirstOrDefaultAsync(x => x.DocumentId == documentId);
        if (document == null) throw new Exception("Document not found");
        return document;
    }

    private async Task<int> GetActiveInstanceIdOrThrowAsync(int documentId)
    {
        var instance = await _runtime.GetInstanceAsync(BusinessObjectType, documentId);

        if (instance == null || instance.Status != "Running")
            throw new Exception(
                "این مدرک هنوز به موتور گردش‌کار جدید منتقل نشده است (یا Instance فعالی ندارد). " +
                "برای مدارکی که قبل از مهاجرت پلتفرم وسط گردش‌کار بودند، باید اسکریپت انتقال یک‌باره اجرا شود.");

        return instance.WorkflowInstanceId;
    }

    private async Task<string?> GetEmployeeFullNameAsync(int? employeeId)
    {
        if (!employeeId.HasValue) return null;

        var employee = await _context.Employees.FirstOrDefaultAsync(e => e.EmployeeId == employeeId.Value);
        return employee == null ? null : employee.FirstName + " " + employee.LastName;
    }

    private static string MapStageToLegacyStatus(WorkflowInstanceDto instance)
    {
        if (instance.Status == "Rejected") return "Rejected";
        if (instance.Status == "Completed") return "Issued";

        return instance.CurrentStageName switch
        {
            "Check" => "Submitted",
            "IDC" => "IDC Review",
            "Approval" => "Checked",
            "Issue" => "Approved",
            _ => "Submitted"
        };
    }

    private async Task SaveWithConcurrencyCheckAsync()
    {
        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new Exception(
                "این مدرک هم‌زمان توسط کاربر دیگری تغییر کرده است. لطفاً صفحه را رفرش کنید و دوباره تلاش کنید.");
        }
    }
}
