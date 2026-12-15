using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;

namespace PEMS.Web.Functions.Work;

public sealed record WorkImportBatchRow(int BatchId, string FileName, DateTime ImportDate, string Status, string ImportedBy, int TotalRows, int NewCount, int DuplicateCount, int UnresolvedCount, int ConflictCount, int ValidationErrorCount);
public sealed record ConditionReadingImportRowItem(int RowId, int RowNumber, string EquipmentTag, string PointTag, string VariableType, DateTime? ReadingDate, decimal? Value, string Source, string ValidationStatus, string ValidationMessage, bool IncludeInCommit, string Status);
public sealed record MaintenanceHistoryImportRowItem(int RowId, int RowNumber, string EquipmentTag, string EquipmentDescription, DateTime? ExecutionDate, string WorkOrderNumber, string ActionTaken, string Technician, string ValidationStatus, string ValidationMessage, bool IncludeInCommit, string Status);

/// <summary>
/// SCRUM-1329 (W3-M): in the named-function home of the module work: the operations of the area WorkImport, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-675, 722: the condition reading and maintenance history import controllers over their services (the same calls; the file name comes from a field because the upload carries bytes only).
/// Contract: The two staged CMMS workbook imports (SCRUM-675 condition readings, SCRUM-722 maintenance history) as operations, the same shape as the MRS import: the recent batches, one batch, its rows (a status filter), the upload (staged into a batch), the include toggle of a row, the commit (the highest-risk step: it inserts real records) and the discard. Permissions: ConditionReadingImport and MaintenanceHistoryImport View, Create, Approve and Delete like before. Since SCRUM-1084 the condition reading row toggle and discard run on entity.update and entity.delete (ConditionReadingImportRow, ConditionReadingImportBatch), and since SCRUM-1085 the maintenance history ones too (MaintenanceHistoryImportRow, MaintenanceHistoryImportBatch).
/// </summary>
public sealed class WorkImportFunctions(IConditionReadingImportService readings, IMaintenanceHistoryImportService history)
{
    private const int RowLimit = 5000;
    private const string Fallback = "import.xlsx";

    private static WorkImportBatchRow Row(ConditionReadingImportBatchSummaryDto b) => new(b.ConditionReadingImportBatchId, b.FileName, b.ImportDate, b.Status, b.ImportedByName ?? "", b.TotalRows, b.NewCount, b.DuplicateCount, b.UnresolvedCount, b.ConflictCount, b.ValidationErrorCount);
    private static WorkImportBatchRow Row(MaintenanceHistoryImportBatchSummaryDto b) => new(b.MaintenanceHistoryImportBatchId, b.FileName, b.ImportDate, b.Status, b.ImportedByName ?? "", b.TotalRows, b.NewCount, b.DuplicateCount, b.UnresolvedCount, b.ConflictCount, b.ValidationErrorCount);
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

    // ---- maintenance history
    [PEMS.Application.Common.PemsOperation("MaintenanceHistoryImport", "Batches", "MaintenanceHistoryImport.View")]
    public async Task<List<WorkImportBatchRow>> HistoryBatchesAsync() => (await history.GetRecentBatchesAsync()).Select(Row).ToList();
    [PEMS.Application.Common.PemsOperation("MaintenanceHistoryImport", "Batch", "MaintenanceHistoryImport.View")]
    public async Task<List<WorkImportBatchRow>> HistoryBatchAsync(int batchId) => await history.GetBatchSummaryAsync(batchId) is { } b ? [Row(b)] : [];

    [PEMS.Application.Common.PemsOperation("MaintenanceHistoryImport", "Rows", "MaintenanceHistoryImport.View")]
    public async Task<List<MaintenanceHistoryImportRowItem>> HistoryRowsAsync(int batchId, string? status = null)
        => (await history.GetBatchAsync(batchId, 1, RowLimit, string.IsNullOrWhiteSpace(status) ? null : status))?.Rows.Items
            .Select(r => new MaintenanceHistoryImportRowItem(r.MaintenanceHistoryImportRowId, r.RowNumber, r.EquipmentTag, r.EquipmentDescription ?? "", r.ExecutionDate, r.WorkOrderNumber ?? "", r.ActionTaken ?? "", r.Technician ?? "", r.ValidationStatus, r.ValidationMessage ?? "", r.IncludeInCommit, r.Status)).ToList() ?? [];

    [PEMS.Application.Common.PemsOperation("MaintenanceHistoryImport", "Upload", "MaintenanceHistoryImport.Create")]
    public async Task<(bool Success, string? Error)> HistoryUploadAsync(int? employeeId, byte[] file, string? fileName = null)
    {
        if (file is null || file.Length == 0) return (false, "Please select a Maintenance History Excel file.");
        await using var stream = new MemoryStream(file);
        await history.StageFromExcelAsync(stream, Name(fileName), employeeId);
        return (true, null);
    }

    [PEMS.Application.Common.PemsOperation("MaintenanceHistoryImport", "Commit", "MaintenanceHistoryImport.Approve")]
    public async Task<(bool Success, string? Error)> HistoryCommitAsync(int batchId) { await history.CommitBatchAsync(batchId); return (true, null); }
}
