using PEMS.Application.Interfaces;
using PEMS.Web.Services;

namespace PEMS.Web.Functions.Imports;

/// <summary>
/// SCRUM-1335 (W4-D): in the named-function home of the module imports: the operations of the area DocImportPages, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-830: the VDR and MDR import pages as read operations over the same services as the controllers.
/// Contract: SCRUM-830: the read side of VDRImportController and MDRImportController (the recent batches, one batch with its figures and the header warnings of the workbook, its rows, the project choices of the upload form) as operations. VDR.View and MDRImport.View are the rights the controllers checked; the commands are in ImportReviewFunctions.
/// </summary>
public sealed class DocImportPagesFunctions(IVDRImportService vdr, IMDRImportService mdr)
{
    [PEMS.Application.Common.PemsOperation("DocImportPage", "VdrBatches", "VDR.View")]
    public async Task<List<DocImportBatchRow>> VdrBatchesAsync()
        => (await vdr.GetRecentBatchesAsync()).Select(b => new DocImportBatchRow(b.VDRImportBatchId, b.FileName, b.ProjectName, b.ImportDate, b.RowsTotal, b.RowsValid, b.RowsWarning, b.RowsError, b.RowsDuplicate, b.Status)).ToList();

    [PEMS.Application.Common.PemsOperation("DocImportPage", "VdrBatch", "VDR.View")]
    public async Task<List<DocImportHeadRow>> VdrBatchAsync(int batchId)
        => await vdr.GetBatchAsync(batchId) is { } b ? [new DocImportHeadRow(b.VDRImportBatchId, b.FileName, b.ProjectName, b.RowsTotal, b.RowsValid, b.RowsWarning, b.RowsError, b.RowsDuplicate, b.Status, b.Status == "Staged", null)] : [];

    [PEMS.Application.Common.PemsOperation("DocImportPage", "VdrRows", "VDR.View")]
    public async Task<List<VdrImportRow>> VdrRowsAsync(int batchId)
    {
        var b = await vdr.GetBatchAsync(batchId);
        if (b == null) return [];
        var staged = b.Status == "Staged";
        return b.Rows.Select(r => new VdrImportRow(r.VDRImportRowId, r.RowNumber, r.IncludeInCommit, r.DocumentNumber, r.VendorNameRaw, r.Payload?.DocumentTypeCode, r.Payload?.DisciplineCodeRaw, r.Payload?.Submissions.Count ?? 0,
            r.ValidationStatus, r.ValidationMessage, r.IsDuplicate ? "Update existing" : "New", staged, staged && !r.IncludeInCommit, staged && r.IncludeInCommit)).ToList();
    }

    [PEMS.Application.Common.PemsOperation("DocImportPage", "MdrBatches", "MDRImport.View")]
    public async Task<List<DocImportBatchRow>> MdrBatchesAsync()
        => (await mdr.GetRecentBatchesAsync()).Select(b => new DocImportBatchRow(b.MDRImportBatchId, b.FileName, b.ProjectName, b.ImportDate, b.RowsTotal, b.RowsValid, b.RowsWarning, b.RowsError, b.RowsDuplicate, b.Status)).ToList();

    [PEMS.Application.Common.PemsOperation("DocImportPage", "MdrBatch", "MDRImport.View")]
    public async Task<List<DocImportHeadRow>> MdrBatchAsync(int batchId)
        => await mdr.GetBatchAsync(batchId) is { } b ? [new DocImportHeadRow(b.MDRImportBatchId, b.FileName, b.ProjectName, b.RowsTotal, b.RowsValid, b.RowsWarning, b.RowsError, b.RowsDuplicate, b.Status, b.Status == "Staged",
            b.HeaderWarnings.Count == 0 ? null : string.Join(" | ", b.HeaderWarnings))] : [];

    [PEMS.Application.Common.PemsOperation("DocImportPage", "MdrRows", "MDRImport.View")]
    public async Task<List<MdrImportRow>> MdrRowsAsync(int batchId)
    {
        var b = await mdr.GetBatchAsync(batchId);
        if (b == null) return [];
        var staged = b.Status == "Staged";
        return b.Rows.Select(r => new MdrImportRow(r.MDRImportRowId, r.RowNumber, r.IncludeInCommit, r.SheetName, r.DocumentNumber, r.Payload?.Title, r.Payload?.Scope, r.Payload?.Area, r.Payload?.DisciplineCodeRaw,
            r.Payload?.Revisions.LastOrDefault()?.RevisionNo, r.Payload?.Revisions.LastOrDefault()?.CommentStatus, r.Payload?.FinalStatusRaw, r.Payload?.Remark, r.Payload?.IsFrozen == true ? "Frozen" : "",
            r.ValidationStatus, r.ValidationMessage, r.IsDuplicate ? "Update existing" : "New", staged && !r.IncludeInCommit, staged && r.IncludeInCommit)).ToList();
    }

}
