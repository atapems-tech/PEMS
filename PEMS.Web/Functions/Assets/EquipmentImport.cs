using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;

namespace PEMS.Web.Functions.Assets;

public sealed record EquipmentImportBatchRow(int BatchId, string FileName, string ProjectName, DateTime ImportDate, int Rows, int NewCount, int UpdateCount, string Status);
public sealed record EquipmentImportRowItem(int RowId, int RowNumber, string TagNumber, string? Name, string? EquipmentType, string? Discipline, string? Area, string? PidNumber, string? MrNumber, string? PoNumber, string ValidationStatus,
    string? ValidationMessage, bool IncludeInCommit, string Action);
public sealed record EquipmentImportChoice(string Value, string Label);

/// <summary>
/// SCRUM-1329 (W3-M): in the named-function home of the module assets: the operations of the area EquipmentImport, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-742: the toggle, commit and discard of EquipmentImportController over IEquipmentImportService.
/// Contract: The review-step commands of EquipmentImportController as operations (SCRUM-742): include or exclude a staged row, commit the batch (the highest-risk step: it creates and changes real equipment) and discard it. Permissions as the controller checked them (EquipmentImport Create, Approve, Delete).
/// </summary>
public sealed class EquipmentImportFunctions(IEquipmentImportService service, PEMSDbContext context)
{
    [PEMS.Application.Common.PemsOperation("EquipmentImport", "ToggleRow", "EquipmentImport.Create")]
    public async Task<(bool Success, string? Error)> ToggleRowAsync(int rowId, bool include) { await service.SetRowIncludeAsync(rowId, include); return (true, null); }
    [PEMS.Application.Common.PemsOperation("EquipmentImport", "Commit", "EquipmentImport.Approve")]
    public async Task<(bool Success, string? Error)> CommitAsync(int batchId) { await service.CommitBatchAsync(batchId); return (true, null); }
    [PEMS.Application.Common.PemsOperation("EquipmentImport", "Discard", "EquipmentImport.Delete")]
    public async Task<(bool Success, string? Error)> DiscardAsync(int batchId) { await service.DiscardBatchAsync(batchId); return (true, null); }

    private static EquipmentImportBatchRow Row(EquipmentImportBatchDto b)
        => new(b.EquipmentImportBatchId, b.FileName, b.ProjectName ?? "", b.ImportDate, b.Rows.Count, b.Rows.Count(x => !x.IsUpdate), b.Rows.Count(x => x.IsUpdate), b.Status);

    [PEMS.Application.Common.PemsOperation("EquipmentImport", "Batches", "EquipmentImport.View")]
    public async Task<List<EquipmentImportBatchRow>> BatchesAsync() => (await service.GetRecentBatchesAsync()).Select(Row).ToList();

    [PEMS.Application.Common.PemsOperation("EquipmentImport", "Batch", "EquipmentImport.View")]
    public async Task<List<EquipmentImportBatchRow>> BatchAsync(int batchId) => await service.GetBatchAsync(batchId) is { } batch ? [Row(batch)] : [];

    [PEMS.Application.Common.PemsOperation("EquipmentImport", "Rows", "EquipmentImport.View")]
    public async Task<List<EquipmentImportRowItem>> RowsAsync(int batchId)
        => (await service.GetBatchAsync(batchId))?.Rows.Select(r => new EquipmentImportRowItem(r.EquipmentImportRowId, r.RowNumber, r.TagNumber, r.Name, r.Payload?.EquipmentTypeCode, r.DisciplineCodeRaw, r.Payload?.Area, r.Payload?.PIDNumber,
            r.Payload?.MRNumber, r.Payload?.PONumber, r.ValidationStatus, r.ValidationMessage, r.IncludeInCommit, r.IsUpdate ? "Update existing" : "New")).ToList() ?? [];

    [PEMS.Application.Common.PemsOperation("EquipmentImport", "ProjectOptions", "EquipmentImport.View")]
    public async Task<List<EquipmentImportChoice>> ProjectOptionsAsync()
        => await context.Projects.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.ProjectName).Select(x => new EquipmentImportChoice(x.ProjectId.ToString(), x.ProjectName)).ToListAsync();

    /// <summary>Stages the workbook of a project into a batch; the answer is the batch id (the action opens its review page).</summary>
    [PEMS.Application.Common.PemsOperation("EquipmentImport", "Upload", "EquipmentImport.Create")]
    public async Task<int> UploadAsync(int projectId, byte[] file, string? fileName = null, int? employeeId = null)
    {
        using var stream = new MemoryStream(file);
        return await service.StageFromExcelAsync(stream, string.IsNullOrWhiteSpace(fileName) ? "equipment.xlsx" : fileName, projectId, employeeId);
    }
}
