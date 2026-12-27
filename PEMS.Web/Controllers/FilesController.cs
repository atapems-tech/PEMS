using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Web.Security;

namespace PEMS.Web.Controllers;

/// <summary>The only way to the bytes of an attachment; files have no public URL. In this order: signed in (the global filter of Program.cs), the scope and
/// access of the parent record (here), the attachment, IFileStorageService (never a physical path) and a stream that does not show the path.</summary>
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

        // ۲/۳. Authorization + Scope/Parent Entity Access Check. SCRUM-1417: the models decide alone (storage.attachments); a file no published model opens
        // is closed
        if (!await _modelFiles.MayOpenAsync(attachment, _currentUser.Roles, _currentUser.UserName, HttpContext?.RequestAborted ?? default))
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
}
