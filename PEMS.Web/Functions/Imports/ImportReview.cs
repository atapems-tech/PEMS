using PEMS.Application.Common;
using PEMS.Application.Interfaces;
using PEMS.Web.Services;

namespace PEMS.Web.Functions.Imports;

/// <summary>
/// SCRUM-1335 (W4-D): in the named-function home of the module imports: the operations of the area ImportReview, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-719, 762: the review commands of the MDR and VDR imports over their import services (same texts as the controllers had).
/// Contract: SCRUM-719, 762: the review commands of the MDR and VDR Excel imports (same rules and texts as MDRImportController and VDRImportController). A success may carry the message to show.
/// </summary>
public sealed class ImportReviewFunctions(IMDRImportService mdr, IVDRImportService vdr)
{
    private static (bool Success, string? Error) Ok(string? message = null) => (true, message);

    [PEMS.Application.Common.PemsOperation("MdrImport", "ToggleRow", "MDRImport.Create")]
    public async Task<(bool Success, string? Error)> ToggleMdrRowAsync(int rowId, bool include) { await mdr.SetRowIncludeAsync(rowId, include); return Ok(); }

    [PEMS.Application.Common.PemsOperation("MdrImport", "Commit", "MDRImport.Approve")]
    public async Task<(bool Success, string? Error)> CommitMdrAsync(int batchId)
    {
        var (created, updated, skipped) = await mdr.CommitBatchAsync(batchId);
        return Ok($"MDR Import committed: {created} created, {updated} updated, {skipped} skipped.");
    }

    [PEMS.Application.Common.PemsOperation("MdrImport", "Discard", "MDRImport.Delete")]
    public async Task<(bool Success, string? Error)> DiscardMdrAsync(int batchId) { await mdr.DiscardBatchAsync(batchId); return Ok("MDR import batch discarded."); }

    [PEMS.Application.Common.PemsOperation("MdrImport", "RematchDisciplines", "MDRImport.Approve")]
    public async Task<(bool Success, string? Error)> RematchMdrDisciplinesAsync(int? projectId)
    {
        var count = await mdr.RematchDisciplinesAsync(projectId);
        return Ok(count > 0 ? $"Discipline matched for {count} previously imported document(s)." : "No documents needed discipline re-matching.");
    }

    [PEMS.Application.Common.PemsOperation("MdrImport", "FixLegacyStatuses", "MDRImport.Approve")]
    public async Task<(bool Success, string? Error)> FixMdrLegacyStatusesAsync(int? projectId)
    {
        var count = await mdr.FixLegacyStatusValuesAsync(projectId);
        return Ok(count > 0 ? $"Status corrected for {count} previously imported document(s)." : "No documents needed a status fix.");
    }

    /// <summary>Stages the workbook as a batch to review; answers the id of the new batch.</summary>
    [PEMS.Application.Common.PemsOperation("MdrImport", "Upload", "MDRImport.Create")]
    public async Task<int> UploadMdrAsync(OperationFile? file, int projectId, int? employeeId)
    {
        if (file is null || file.Bytes.Length == 0) throw new InvalidOperationException("Please select an MDR Excel file.");
        await using var stream = new MemoryStream(file.Bytes);
        return await mdr.StageFromExcelAsync(stream, file.FileName, projectId, employeeId);
    }

    [PEMS.Application.Common.PemsOperation("VdrImport", "Upload", "VDR.Create")]
    public async Task<int> UploadVdrAsync(OperationFile? file, int projectId, int? employeeId)
    {
        if (file is null || file.Bytes.Length == 0) throw new InvalidOperationException("Please select a VDR Excel file.");
        await using var stream = new MemoryStream(file.Bytes);
        return await vdr.StageFromExcelAsync(stream, file.FileName, projectId, employeeId);
    }

    [PEMS.Application.Common.PemsOperation("VdrImport", "ToggleRow", "VDR.Create")]
    public async Task<(bool Success, string? Error)> ToggleVdrRowAsync(int rowId, bool include) { await vdr.SetRowIncludeAsync(rowId, include); return Ok(); }

    [PEMS.Application.Common.PemsOperation("VdrImport", "Commit", "VDR.Approve")]
    public async Task<(bool Success, string? Error)> CommitVdrAsync(int batchId)
    {
        var (created, updated, skipped) = await vdr.CommitBatchAsync(batchId);
        return Ok($"Import committed: {created} created, {updated} updated, {skipped} skipped.");
    }

    [PEMS.Application.Common.PemsOperation("VdrImport", "Discard", "VDR.Delete")]
    public async Task<(bool Success, string? Error)> DiscardVdrAsync(int batchId) { await vdr.DiscardBatchAsync(batchId); return Ok("Import batch discarded."); }
}
