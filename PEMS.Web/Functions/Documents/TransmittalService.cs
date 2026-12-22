using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Application.Exceptions;
using PEMS.Application.Interfaces;
using PEMS.Domain.Common;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;

namespace PEMS.Web.Functions.Documents;

public class TransmittalService : ITransmittalService
{
    private readonly PEMSDbContext _context;

    public TransmittalService(PEMSDbContext context)
    {
        _context = context;
    }

    public async Task<int> CreateAsync(string transmittalNo, int projectId, string from, string to,
        string purpose, string? description, List<int> documentIds,
        bool responseRequired, List<TransmittalRecipientInput> recipients)
    {
        if (string.IsNullOrWhiteSpace(transmittalNo))
            throw new PemsException(PemsErrorKind.Validation, "transmittal-code-required", "Transmittal code is required.");

        if (await _context.Transmittals.AnyAsync(x => x.TransmittalNo == transmittalNo))
            throw new ConflictException("transmittal-code-duplicate", $"Transmittal code '{transmittalNo}' already exists.");

        // طبق بخش M (تعامل Hold با Transmittal): مدرکی که هنوز Hold است نباید توزیع رسمی شود -
        // این بررسی در لحظه‌ی Create (نه فقط Send) انجام می‌شود چون کاربر باید همین‌جا بفهمد.
        var heldDocs = await _context.Documents
            .Where(d => documentIds.Contains(d.DocumentId) && d.IsOnHold)
            .Select(d => d.DocumentNo)
            .ToListAsync();

        if (heldDocs.Count > 0)
            throw new ConflictException("transmittal-documents-held",
                $"Documents on hold cannot be transmitted: {string.Join(", ", heldDocs)}");

        var transmittal = new Transmittal
        {
            TransmittalNo = transmittalNo,
            ProjectId = projectId,
            From = from,
            To = to,
            Purpose = purpose,
            Description = description,
            Status = "Draft",
            ResponseRequired = responseRequired,
            TransmittalDate = DateTime.Now,
            CreatedDate = DateTime.Now
        };

        foreach (var docId in documentIds.Distinct())
        {
            var doc = await _context.Documents.FirstOrDefaultAsync(x => x.DocumentId == docId);
            var revisionNo = doc?.RevisionNo ?? "00";

            // طبق یافته‌ی G-21: هویت رویژن/فایل رسمی همین‌جا (لحظه‌ی افزودن آیتم، دقیقاً همان
            // لحظه‌ای که RevisionNo هم ثبت می‌شود) Snapshot می‌شود - نه دیرتر، نه در لحظه‌ی Send.
            // اگر مدرک هنوز هیچ DocumentRevision واقعی ندارد (مدارک قدیمی‌تر)، این فیلدها null
            // می‌مانند - حدس زده نمی‌شوند.
            var revision = await _context.DocumentRevisions
                .Where(r => r.DocumentId == docId && r.RevisionNo == revisionNo)
                .OrderByDescending(r => r.RevisionId)
                .FirstOrDefaultAsync();

            DocumentAttachment? officialAttachment = null;
            if (revision != null)
            {
                officialAttachment = await _context.DocumentAttachments
                    .Where(a => a.DocumentRevisionId == revision.RevisionId && a.IsOfficial && a.IsActive)
                    .OrderByDescending(a => a.UploadDate)
                    .FirstOrDefaultAsync();
            }

            transmittal.Items.Add(new TransmittalItem
            {
                DocumentId = docId,
                RevisionNo = revisionNo,
                DocumentRevisionId = revision?.RevisionId,
                DocumentAttachmentId = officialAttachment?.AttachmentId,
                SnapshotFileName = officialAttachment?.FileName,
                SnapshotFileHash = officialAttachment?.FileHash,
                SnapshotFileSize = officialAttachment?.FileSize
            });
        }

        foreach (var r in recipients.Where(r => !string.IsNullOrWhiteSpace(r.Name)))
        {
            transmittal.Recipients.Add(new TransmittalRecipient
            {
                Name = r.Name.Trim(),
                RecipientType = string.IsNullOrWhiteSpace(r.RecipientType) ? "External" : r.RecipientType,
                Organization = r.Organization,
                ResponseRequired = r.ResponseRequired,
                IsActive = true,
                CreatedDate = DateTime.Now
            });
        }

        // To آزاد برای سازگاری نمایشی با کدهای قدیمی، از روی گیرندگان ساختاریافته خلاصه می‌شود -
        // اگر گیرنده‌ای وارد نشده (فرم قدیمی)، همان مقدار دستی to حفظ می‌شود
        if (transmittal.Recipients.Count > 0)
            transmittal.To = string.Join("; ", transmittal.Recipients.Select(r => r.Name));

        await _context.Transmittals.AddAsync(transmittal);

        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
        {
            // طبق بخش G (بند ۲۲ - Numbering Regression): پنجره‌ی Race بین AnyAsync بالا و این
            // SaveChanges - اگر دو درخواست هم‌زمان با همین شماره برسند، ایندکس Unique سطح
            // دیتابیس (TransmittalConfiguration) دومی را رد می‌کند؛ این‌جا فقط پیام دوستانه می‌دهیم.
            throw new ConflictException("transmittal-code-duplicate", $"Transmittal code '{transmittalNo}' already exists.", ex);
        }

        return transmittal.TransmittalId;
    }

    private static bool IsUniqueConstraintViolation(DbUpdateException ex)
    {
        return ex.InnerException is Microsoft.Data.SqlClient.SqlException sqlEx
            && (sqlEx.Number == 2601 || sqlEx.Number == 2627);
    }
}
