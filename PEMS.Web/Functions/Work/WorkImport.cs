using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;

namespace PEMS.Web.Functions.Work;

public sealed record WorkImportBatchRow(int BatchId, string FileName, DateTime ImportDate, string Status, string ImportedBy, int TotalRows, int NewCount, int DuplicateCount, int UnresolvedCount, int ConflictCount, int ValidationErrorCount);
public sealed record ConditionReadingImportRowItem(int RowId, int RowNumber, string EquipmentTag, string PointTag, string VariableType, DateTime? ReadingDate, decimal? Value, string Source, string ValidationStatus, string ValidationMessage, bool IncludeInCommit, string Status);

/// <summary>
/// SCRUM-1329 (W3-M): in the named-function home of the module work: the operations of the area WorkImport, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-675, 722: the condition reading and maintenance history import controllers over their services (the same calls; the file name comes from a field because the upload carries bytes only).
/// Contract: The staged condition reading workbook import (SCRUM-675) as operations: the recent batches, one batch, its rows (a status filter), the upload (staged into a batch) and the commit (the highest-risk step: it inserts real records). Permissions: ConditionReadingImport View, Create and Approve like before. Since SCRUM-1084 the row toggle and the discard run on entity.update and entity.delete (ConditionReadingImportRow, ConditionReadingImportBatch). SCRUM-1250 (ERP round 1): the second import this class held (SCRUM-722, old maintenance records) is the import history-import of the model work.maintenance-history on the generic staged import.
/// </summary>
public sealed class WorkImportFunctions(IConditionReadingImportService readings)
{
    private const int RowLimit = 5000;
    private const string Fallback = "import.xlsx";

    private static WorkImportBatchRow Row(ConditionReadingImportBatchSummaryDto b) => new(b.ConditionReadingImportBatchId, b.FileName, b.ImportDate, b.Status, b.ImportedByName ?? "", b.TotalRows, b.NewCount, b.DuplicateCount, b.UnresolvedCount, b.ConflictCount, b.ValidationErrorCount);
    private static string Name(string? fileName) => string.IsNullOrWhiteSpace(fileName) ? Fallback : Path.GetFileName(fileName);

    // ---- condition readings
    [PEMS.Application.Common.PemsOperation("ConditionReadingImport", "Batches", "ConditionReadingImport.View")]
    public async Task<List<WorkImportBatchRow>> ReadingBatchesAsync() => (await readings.GetRecentBatchesAsync()).Select(Row).ToList();
    [PEMS.Application.Common.PemsOperation("ConditionReadingImport", "Batch", "ConditionReadingImport.View")]
    public async Task<List<WorkImportBatchRow>> ReadingBatchAsync(int batchId) => await readings.GetBatchSummaryAsync(batchId) is { } b ? [Row(b)] : [];

    [PEMS.Application.Common.PemsOperation("ConditionReadingImport", "Rows", "ConditionReadingImport.View")]
    public async Task<List<ConditionReadingImportRowItem>> ReadingRowsAsync(int batchId, string? status = null)
        => (await readings.GetBatchAsync(batchId, 1, RowLimit, string.IsNullOrWhiteSpace(status) ? null : status))?.Rows.Items
            .Select(r => new ConditionReadingImportRowItem(r.ConditionReadingImportRowId, r.RowNumber, r.EquipmentTag, r.PointTag, r.VariableType ?? "", r.ReadingDate, r.Value, r.Source ?? "", r.ValidationStatus, r.ValidationMessage ?? "", r.IncludeInCommit, r.Status)).ToList() ?? [];

    [PEMS.Application.Common.PemsOperation("ConditionReadingImport", "Upload", "ConditionReadingImport.Create")]
    public async Task<(bool Success, string? Error)> ReadingUploadAsync(int? employeeId, byte[] file, string? fileName = null)
    {
        if (file is null || file.Length == 0) return (false, "Please select a Condition Reading Excel file.");
        await using var stream = new MemoryStream(file);
        await readings.StageFromExcelAsync(stream, Name(fileName), employeeId);
        return (true, null);
    }

    [PEMS.Application.Common.PemsOperation("ConditionReadingImport", "Commit", "ConditionReadingImport.Approve")]
    public async Task<(bool Success, string? Error)> ReadingCommitAsync(int batchId) { await readings.CommitBatchAsync(batchId); return (true, null); }
}
