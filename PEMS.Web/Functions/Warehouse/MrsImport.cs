using System.Globalization;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Web.Functions.Warehouse;

/// <summary>The outcome of staging a file: the new batch id, so the page can open it.</summary>
public sealed record MrsImportUploadResult(bool Success, string? Error, int? BatchId);

/// <summary>
/// SCRUM-1331 (W3-S): in the named-function home of the module warehouse: the operations of the area MrsImport, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-657: what MrsImportController showed and did, as operations over IMrsImportService (the source file is stored the way the controller stored it).
/// Contract: The MRS (material receipt sheet) import (SCRUM-657) as operations: upload an Excel file into a staged batch, review its rows (matched, new, duplicate, invalid), then commit or reject rows by id or a whole match status of the batch. The same IMrsImportService calls as MrsImportController; the source file is stored as a document attachment like before (its original name is not carried by the form, so it is saved as mrs-import.xlsx). The permissions are the old ones: Create (upload, reject) and Approve (commit, which creates materials, stock and transactions). SCRUM-1065 (Robust DEC B9): the batches and rows are read by the generic entity grid (MrsImportBatch, MrsImportRow under MrsImport.View), so the Batches, Batch and Rows operations are gone.
/// </summary>
public sealed class MrsImportFunctions(IMrsImportService service, IFileStorageService storage, PEMSDbContext context)
{
    private const string FileName = "mrs-import.xlsx";

    [PEMS.Application.Common.PemsOperation("MrsImport", "Upload", "MrsImport.Create")]
    public async Task<MrsImportUploadResult> UploadAsync(byte[] file, string? sheetName, int? employeeId)
    {
        if (file is null || file.Length == 0) return new(false, "No file was chosen.", null);
        // the file itself becomes a real document attachment (not only a source file name in text), then the same bytes are parsed
        string storageKey;
        await using (var upload = new MemoryStream(file)) storageKey = await storage.SaveAsync("mrs-import", FileName, upload);
        var attachment = new DocumentAttachment
        {
            FileName = FileName, FileExtension = ".xlsx", FilePath = storageKey, FileSize = file.Length, MimeType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            UploadedById = employeeId, UploadDate = DateTime.Now, IsActive = true, AIStatus = "NotApplicable"
        };
        await context.DocumentAttachments.AddAsync(attachment);
        await context.SaveChangesAsync();

        await using var stream = new MemoryStream(file);
        var (success, error, batchId) = await service.StageFromExcelAsync(stream, FileName, string.IsNullOrWhiteSpace(sheetName) ? null : sheetName, employeeId, attachment.AttachmentId);
        return new(success, error, batchId);
    }

    private static List<int> Ids(string text) => (text ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(s => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0).Where(n => n > 0).Distinct().ToList();

    [PEMS.Application.Common.PemsOperation("MrsImport", "Commit", "MrsImport.Approve")]
    public async Task<(bool Success, string? Error)> CommitAsync(int batchId, string rowIds, int? employeeId)
    {
        var ids = Ids(rowIds);
        if (ids.Count == 0) return (false, "No row was chosen.");
        var (success, error, _, _) = await service.CommitAsync(batchId, ids, employeeId);
        return (success, error);
    }

    [PEMS.Application.Common.PemsOperation("MrsImport", "Reject", "MrsImport.Create")]
    public async Task<(bool Success, string? Error)> RejectAsync(int batchId, string rowIds, int? employeeId)
    {
        var ids = Ids(rowIds);
        if (ids.Count == 0) return (false, "No row was chosen.");
        return await service.RejectRowsAsync(batchId, ids, employeeId);
    }

    [PEMS.Application.Common.PemsOperation("MrsImport", "CommitByStatus", "MrsImport.Approve")]
    public async Task<(bool Success, string? Error)> CommitByStatusAsync(int batchId, string matchStatus, int? employeeId)
    {
        var (success, error, _, _) = await service.CommitByStatusAsync(batchId, matchStatus, employeeId);
        return (success, error);
    }

    [PEMS.Application.Common.PemsOperation("MrsImport", "RejectByStatus", "MrsImport.Create")]
    public async Task<(bool Success, string? Error)> RejectByStatusAsync(int batchId, string matchStatus, int? employeeId)
    {
        var (success, error, _) = await service.RejectByStatusAsync(batchId, matchStatus, employeeId);
        return (success, error);
    }
}
