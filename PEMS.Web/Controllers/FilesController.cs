using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Web.Security;

namespace PEMS.Web.Controllers;

/// <summary>
/// طبق ممیزی امنیتی (P0 - Engineering File Security Containment): تنها مسیر مجاز برای دریافت
/// بایت‌های واقعی هر پیوست کسب‌وکاری در کل برنامه. جایگزین ~۵ View که قبلاً مستقیم
/// attachment.FilePath را به‌عنوان یک URL عمومی رندر می‌کردند (که با UseStaticFiles بدون هیچ
/// احراز هویتی در دسترس بود) و جایگزین EngineeringDocumentsController.DownloadAttachment قدیمی
/// (که فقط IsActive چک می‌کرد، هیچ محدودیت Scope/دیسیپلینی نداشت).
///
/// زنجیره‌ی اجباری طبق دستورالعمل ممیزی:
/// Authentication (فیلتر سراسری RequireAuthenticatedUser در Program.cs)
///   → Authorization/Scope (این‌جا، بر اساس نوع والد پیوست)
///   → Parent Entity Access Check
///   → Attachment Lookup
///   → Storage Resolution (IFileStorageService - هرگز مسیر فیزیکی مستقیم)
///   → Secure Streaming (بدون افشای مسیر فیزیکی، بدون URL دائمی عمومی)
/// </summary>
public class FilesController : Controller
{
    private readonly PEMSDbContext _context;
    private readonly ICurrentUserService _currentUser;
    private readonly IFileStorageService _fileStorage;
    private readonly PEMS.Application.Uploads.IProtectedImageStore? _images;
    private readonly PEMS.Web.Definitions.ModelAttachmentAccess _modelFiles;

    public FilesController(
        PEMSDbContext context,
        ICurrentUserService currentUser,
        IFileStorageService fileStorage,
        PEMS.Web.Definitions.ModelAttachmentAccess modelFiles,
        PEMS.Application.Uploads.IProtectedImageStore? images = null)
    {
        _context = context;
        _currentUser = currentUser;
        _fileStorage = fileStorage;
        _images = images;
        _modelFiles = modelFiles;
    }

    // GET /Files/Download/{id} - always a download (Content-Disposition: attachment)
    public Task<IActionResult> Download(int id) => ServeAttachmentAsync(id, preview: false);

    // GET /Files/Preview/{id} - SCRUM-202: same access checks; shown inline only for PDF, raster images and text,
    // inside a CSP sandbox with nosniff; any other type is still a download.
    public Task<IActionResult> Preview(int id) => ServeAttachmentAsync(id, preview: true);

    // SCRUM-202: profile photos, signatures and letter editor images; only for signed-in users (global auth filter).
    // The two /uploads routes keep the URLs of images uploaded before SCRUM-202 working, now behind the login.
    [HttpGet("/Files/Image/{folder}/{name}")]
    [HttpGet("/uploads/{folder:regex(^(profile-photos|signatures)$)}/{name}")]
    [HttpGet("/uploads/letters/inline/{name}", Name = "LegacyLetterImage")]
    public async Task<IActionResult> Image(string? folder, string name)
    {
        folder ??= PEMS.Application.Uploads.ProtectedImageStore.LetterImages;
        var image = _images == null ? null : await _images.OpenAsync(folder, name);
        if (image == null) return NotFound();

        PEMS.Web.Security.Uploads.SafeFileHeaders.Apply(Response, image.Value.ContentType, null, inline: true, cacheable: true);
        return File(image.Value.Content, image.Value.ContentType);
    }

    private async Task<IActionResult> ServeAttachmentAsync(int id, bool preview)
    {
        // ۱. Attachment Lookup - طبق بند صریح ممیزی: تنها ورودی، یک شناسه‌ی عددی داخلی است؛
        // هرگز نام فایل/مسیر از کاربر گرفته نمی‌شود - این ساختاری از Path Traversal جلوگیری می‌کند
        var attachment = await _context.DocumentAttachments
            .FirstOrDefaultAsync(x => x.AttachmentId == id && x.IsActive);

        if (attachment == null)
            return NotFound();

        // ۲/۳. Authorization + Scope/Parent Entity Access Check - بر اساس نوع والد واقعی
        var (allowed, denyReason) = await CheckAccessAsync(attachment);
        if (!allowed)
        {
            // طبق بند صریح: کاربر احراز-هویت-شده‌ی بدون مجوز باید ۴۰۳ بگیرد، نه فقط یک NotFound
            // گمراه‌کننده که وجود فایل را هم پنهان می‌کند
            return Forbid();
        }

        // ۴. Storage Resolution + ۵. Secure Streaming - هرگز مسیر فیزیکی افشا نمی‌شود، هرگز
        // مستقیم System.IO.File با ورودی خام کاربر خوانده نمی‌شود. طبق بند صریح ممیزی (Path
        // Traversal): حتی اگر یک مقدار FilePath ناسالم در دیتابیس بنشیند (مثلاً از یک مسیر Legacy
        // آلوده)، LocalFileStorageProvider آن را رد می‌کند - این‌جا آن رد را به پاسخ امن (نه ۵۰۰
        // خام که جزئیات داخلی را افشا می‌کند) ترجمه می‌کنیم
        bool exists;
        try
        {
            exists = await _fileStorage.ExistsAsync(attachment.FilePath);
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }

        if (!exists)
            return NotFound();

        var stream = await _fileStorage.OpenReadAsync(attachment.FilePath);

        // SCRUM-202: the type sent is PEMS's own for the extension, never the type the uploading browser declared (it could
        // have said text/html); unknown types are plain bytes. Download name and inline/attachment are set by SafeFileHeaders.
        var mimeType = PEMS.Application.Uploads.UploadPolicy.ContentTypeFor(attachment.FileName);
        var inline = preview && PEMS.Application.Uploads.UploadPolicy.IsInlineSafe(attachment.FileName);
        PEMS.Web.Security.Uploads.SafeFileHeaders.Apply(Response, mimeType, attachment.FileName, inline);
        return File(stream, mimeType, enableRangeProcessing: true);
    }

    private async Task<(bool Allowed, string? Reason)> CheckAccessAsync(PEMS.Domain.Entities.DocumentAttachment attachment)
    {
        // SCRUM-1250 (E7), SCRUM-1415: a file whose link column a model declares (storage.attachments) is the model's: it opens by the rule of its files, else for whoever may read the record
        if (await _modelFiles.MayReadAsync(attachment, _currentUser.Roles, _currentUser.UserName, HttpContext?.RequestAborted ?? default) is { } byModel)
            return byModel ? (true, null) : (false, "The record of the file is not visible to this user");

        // SCRUM-1402: the file of another record that no published model has claimed above (a switched-off module, an unpublished model) is closed, not open to every signed-in user
        if (PEMS.Web.Definitions.ModelAttachments.HasRecord(_context.Model, attachment, nameof(attachment.DocumentRevisionId), nameof(attachment.IntakeProjectId)))
            return (false, "No published model owns the record of the file");

        if (attachment.IntakeProjectId.HasValue)
        {
            // Intake: پیوست هنوز مسیریابی نشده - فقط کاربر واردشده (مطابق سطح فعلی ماژول Intake)
            return (true, null);
        }

        // بدون هیچ FK والدی (مثلاً پیوست‌های Comment/Reply ماژول VDR که طبق طراحی موجود
        // DocumentId ندارند) - سطح دسترسی امروز هم همین است: فقط ورود معتبر
        return (true, null);
    }
}
