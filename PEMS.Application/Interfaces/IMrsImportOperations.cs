namespace PEMS.Application.Interfaces;

/// <summary>The outcome of staging a file: the new batch id, so the page can open it.</summary>
public sealed record MrsImportUploadResult(bool Success, string? Error, int? BatchId);

/// <summary>
/// The MRS (material receipt sheet) import (SCRUM-657) as operations: upload an Excel file into a staged batch, review its rows (matched, new, duplicate, invalid), then commit or reject rows by id or a whole match
/// status of the batch. The same IMrsImportService calls as MrsImportController; the source file is stored as a document attachment like before (its original name is not carried by the form, so it is saved as
/// mrs-import.xlsx). The permissions are the old ones: Create (upload, reject) and Approve (commit, which creates materials, stock and transactions). SCRUM-1065 (Robust DEC B9): the batches and rows are read by the generic entity grid
/// (MrsImportBatch, MrsImportRow under MrsImport.View), so the Batches, Batch and Rows operations are gone.
/// </summary>
public interface IMrsImportOperations
{
    [PEMS.Application.Common.PemsOperation("MrsImport", "Upload", "MrsImport.Create")]
    Task<MrsImportUploadResult> UploadAsync(byte[] file, string? sheetName, int? employeeId);

    [PEMS.Application.Common.PemsOperation("MrsImport", "Commit", "MrsImport.Approve")]
    Task<(bool Success, string? Error)> CommitAsync(int batchId, string rowIds, int? employeeId);

    [PEMS.Application.Common.PemsOperation("MrsImport", "Reject", "MrsImport.Create")]
    Task<(bool Success, string? Error)> RejectAsync(int batchId, string rowIds, int? employeeId);

    [PEMS.Application.Common.PemsOperation("MrsImport", "CommitByStatus", "MrsImport.Approve")]
    Task<(bool Success, string? Error)> CommitByStatusAsync(int batchId, string matchStatus, int? employeeId);

    [PEMS.Application.Common.PemsOperation("MrsImport", "RejectByStatus", "MrsImport.Create")]
    Task<(bool Success, string? Error)> RejectByStatusAsync(int batchId, string matchStatus, int? employeeId);
}
