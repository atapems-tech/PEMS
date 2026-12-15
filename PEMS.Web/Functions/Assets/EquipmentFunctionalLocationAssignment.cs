using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;

namespace PEMS.Web.Functions.Assets;

public sealed record EquipmentFunctionalLocationAssignmentBatchRow(int BatchId, string FileName, DateTime ImportDate, string Status, string ImportedBy, int TotalRows, int ExactCount, int AlreadyAssignedCount, int NoChangeCount, int UnresolvedCount, int ConflictCount, int ValidationErrorCount);
public sealed record EquipmentFunctionalLocationAssignmentRowItem(int RowId, int RowNumber, int SourceRowNumber, string EquipmentTag, string EquipmentDescription, string CurrentLocation, string ProposedLocation, string Status, string ValidationStatus, string ValidationMessage, bool IncludeInCommit, bool ReplaceExisting);

/// <summary>
/// SCRUM-1339 (W5-M): in the named-function home of the module assets: the operations of the area EquipmentFunctionalLocationAssignment, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-694: the equipment to functional location assignment import over IEquipmentFunctionalLocationAssignmentService (the same calls; the file name comes from a field because the upload carries bytes only).
/// Contract: The equipment to functional location assignment import as operations (SCRUM-694): the recent batches, one batch, its rows (a status filter), the upload (staged into a batch), the include toggle of a row (Create), the permission to replace an existing assignment (Approve: kept apart from the plain toggle so it is never switched on by accident), the commit (Approve; it changes the real Equipment.FunctionalLocationId) and the discard (Delete). Permissions as the controller checked them.
/// </summary>
public sealed class EquipmentFunctionalLocationAssignmentFunctions(IEquipmentFunctionalLocationAssignmentService service)
{
    private const int RowLimit = 5000;
    private const string Fallback = "import.xlsx";

    private static EquipmentFunctionalLocationAssignmentBatchRow Row(EquipmentFunctionalLocationAssignmentBatchSummaryDto b)
        => new(b.EquipmentFunctionalLocationAssignmentBatchId, b.FileName, b.ImportDate, b.Status, b.ImportedByName ?? "", b.TotalRows, b.ExactCount, b.AlreadyAssignedCount, b.NoChangeCount, b.UnresolvedCount, b.ConflictCount, b.ValidationErrorCount);

    [PEMS.Application.Common.PemsOperation("EquipmentFunctionalLocationAssignment", "Batches", "EquipmentFunctionalLocationAssignment.View")]
    public async Task<List<EquipmentFunctionalLocationAssignmentBatchRow>> BatchesAsync() => (await service.GetRecentBatchesAsync()).Select(Row).ToList();

    [PEMS.Application.Common.PemsOperation("EquipmentFunctionalLocationAssignment", "Batch", "EquipmentFunctionalLocationAssignment.View")]
    public async Task<List<EquipmentFunctionalLocationAssignmentBatchRow>> BatchAsync(int batchId) => await service.GetBatchSummaryAsync(batchId) is { } b ? [Row(b)] : [];

    [PEMS.Application.Common.PemsOperation("EquipmentFunctionalLocationAssignment", "Rows", "EquipmentFunctionalLocationAssignment.View")]
    public async Task<List<EquipmentFunctionalLocationAssignmentRowItem>> RowsAsync(int batchId, string? status = null)
        => (await service.GetBatchAsync(batchId, 1, RowLimit, string.IsNullOrWhiteSpace(status) ? null : status))?.Rows.Items
            .Select(r => new EquipmentFunctionalLocationAssignmentRowItem(r.EquipmentFunctionalLocationAssignmentRowId, r.RowNumber, r.SourceRowNumber, r.EquipmentTag, r.EquipmentDescription ?? "",
                r.CurrentFunctionalLocationBreadcrumb ?? "", r.ProposedFunctionalLocationBreadcrumb ?? r.FunctionalLocationCode, r.Status, r.ValidationStatus, r.ValidationMessage ?? "", r.IncludeInCommit, r.ReplaceExistingAssignment)).ToList() ?? [];

    [PEMS.Application.Common.PemsOperation("EquipmentFunctionalLocationAssignment", "Upload", "EquipmentFunctionalLocationAssignment.Create")]
    public async Task<(bool Success, string? Error)> UploadAsync(int? employeeId, byte[] file, string? fileName = null)
    {
        if (file is null || file.Length == 0) return (false, "Please select an Equipment ↔ Functional Location assignment Excel file.");
        await using var stream = new MemoryStream(file);
        await service.StageFromExcelAsync(stream, string.IsNullOrWhiteSpace(fileName) ? Fallback : Path.GetFileName(fileName), employeeId);
        return (true, null);
    }

    [PEMS.Application.Common.PemsOperation("EquipmentFunctionalLocationAssignment", "ToggleRow", "EquipmentFunctionalLocationAssignment.Create")]
    public async Task<(bool Success, string? Error)> ToggleRowAsync(int rowId, bool include) { await service.SetRowIncludeAsync(rowId, include); return (true, null); }

    [PEMS.Application.Common.PemsOperation("EquipmentFunctionalLocationAssignment", "ReplaceExisting", "EquipmentFunctionalLocationAssignment.Approve")]
    public async Task<(bool Success, string? Error)> ReplaceExistingAsync(int rowId, bool replace) { await service.SetReplaceExistingAssignmentAsync(rowId, replace); return (true, null); }

    [PEMS.Application.Common.PemsOperation("EquipmentFunctionalLocationAssignment", "Commit", "EquipmentFunctionalLocationAssignment.Approve")]
    public async Task<(bool Success, string? Error)> CommitAsync(int batchId) { await service.CommitBatchAsync(batchId); return (true, null); }

    [PEMS.Application.Common.PemsOperation("EquipmentFunctionalLocationAssignment", "Discard", "EquipmentFunctionalLocationAssignment.Delete")]
    public async Task<(bool Success, string? Error)> DiscardAsync(int batchId) { await service.DiscardBatchAsync(batchId); return (true, null); }
}
