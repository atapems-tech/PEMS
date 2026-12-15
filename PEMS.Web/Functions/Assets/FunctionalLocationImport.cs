using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;

namespace PEMS.Web.Functions.Assets;

public sealed record FunctionalLocationImportBatchRow(int BatchId, string FileName, DateTime ImportDate, string Status, string ImportedBy, int SourceRows, int ExpandedLocations, int NewCount, int ExistingCount, int ConflictCount, int InvalidCount);
public sealed record FunctionalLocationImportRowItem(int RowId, int RowNumber, int SourceRowNumber, string Code, string Name, string ParentArea, string Status, string Action, string ValidationStatus, string ValidationMessage, bool IncludeInCommit);

/// <summary>
/// SCRUM-1339 (W5-M): in the named-function home of the module assets: the operations of the area FunctionalLocationImport, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-701: the functional location import over IFunctionalLocationImportService (the same calls; the file name comes from a field because the upload carries bytes only).
/// Contract: The functional location import as operations (SCRUM-701): the recent batches, one batch, its rows (a status filter), the upload (staged into a batch), the include toggle of a row, the commit (the highest-risk step: it creates and changes real locations) and the discard. Permissions as the controller checked them: FunctionalLocationImport View, Create, Approve and Delete.
/// </summary>
public sealed class FunctionalLocationImportFunctions(IFunctionalLocationImportService service)
{
    private const string Fallback = "import.xlsx";

    private static FunctionalLocationImportBatchRow Row(FunctionalLocationImportBatchDto b)
        => new(b.FunctionalLocationImportBatchId, b.FileName, b.ImportDate, b.Status, b.ImportedByName ?? "", b.SourceRowCount, b.ExpandedLocationCount, b.NewCount, b.ExistingCount, b.ConflictCount, b.InvalidCount);

    [PEMS.Application.Common.PemsOperation("FunctionalLocationImport", "Batches", "FunctionalLocationImport.View")]
    public async Task<List<FunctionalLocationImportBatchRow>> BatchesAsync() => (await service.GetRecentBatchesAsync()).Select(Row).ToList();

    [PEMS.Application.Common.PemsOperation("FunctionalLocationImport", "Batch", "FunctionalLocationImport.View")]
    public async Task<List<FunctionalLocationImportBatchRow>> BatchAsync(int batchId) => await service.GetBatchAsync(batchId) is { } b ? [Row(b)] : [];

    [PEMS.Application.Common.PemsOperation("FunctionalLocationImport", "Rows", "FunctionalLocationImport.View")]
    public async Task<List<FunctionalLocationImportRowItem>> RowsAsync(int batchId, string? status = null)
        => (await service.GetBatchAsync(batchId))?.Rows
            .Where(r => string.IsNullOrWhiteSpace(status) || string.Equals(r.Status, status, StringComparison.OrdinalIgnoreCase))
            .Select(r => new FunctionalLocationImportRowItem(r.FunctionalLocationImportRowId, r.RowNumber, r.SourceRowNumber, r.Code, r.Name, r.ParentAreaName ?? r.Name, r.Status, r.Action, r.ValidationStatus, r.ValidationMessage ?? "", r.IncludeInCommit)).ToList() ?? [];

    [PEMS.Application.Common.PemsOperation("FunctionalLocationImport", "Upload", "FunctionalLocationImport.Create")]
    public async Task<(bool Success, string? Error)> UploadAsync(int? employeeId, byte[] file, string? fileName = null)
    {
        if (file is null || file.Length == 0) return (false, "Please select a Functional Location Excel file.");
        await using var stream = new MemoryStream(file);
        await service.StageFromExcelAsync(stream, string.IsNullOrWhiteSpace(fileName) ? Fallback : Path.GetFileName(fileName), employeeId);
        return (true, null);
    }

    [PEMS.Application.Common.PemsOperation("FunctionalLocationImport", "ToggleRow", "FunctionalLocationImport.Create")]
    public async Task<(bool Success, string? Error)> ToggleRowAsync(int rowId, bool include) { await service.SetRowIncludeAsync(rowId, include); return (true, null); }

    [PEMS.Application.Common.PemsOperation("FunctionalLocationImport", "Commit", "FunctionalLocationImport.Approve")]
    public async Task<(bool Success, string? Error)> CommitAsync(int batchId)
    {
        await service.CommitBatchAsync(batchId);
        return (true, null);
    }

    [PEMS.Application.Common.PemsOperation("FunctionalLocationImport", "Discard", "FunctionalLocationImport.Delete")]
    public async Task<(bool Success, string? Error)> DiscardAsync(int batchId) { await service.DiscardBatchAsync(batchId); return (true, null); }
}
