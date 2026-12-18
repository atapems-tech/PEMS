using Microsoft.Extensions.Localization;
using PEMS.Application.Common;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Web.Resources;
using PEMS.Web.Security;
using PEMS.Web.Services;

namespace PEMS.Web.Functions.Maintenance;

/// <summary>
/// SCRUM-1319 (W1-M, G-NF): in the named-function home of the module maintenance: the strategy and assignment workbook import (same operations, permissions and texts).
/// Was: SCRUM-752: the strategy and assignment workbook import (see <see cref="IStrategyImportOperations"/>) over the same service and actor the controller used.
/// Contract: The strategy and assignment workbook import as operations (SCRUM-752). Each import takes the file and a commit flag: without it the workbook is only validated and the report of the rows comes back as the message (nothing is written); with it the valid rows are written (the strategies as drafts). Strategies need MaintenanceStrategy.Create, assignments MaintenanceStrategy.Approve, as StrategyImportController checked.
/// </summary>
public sealed class StrategyImportFunctions(PEMSDbContext context, IStrategyImportService import, ICurrentUserService currentUser, IStringLocalizer<SharedResource>? localizer = null)
{

    private const long MaxBytes = 5 * 1024 * 1024;

    [PemsOperation("StrategyImport", "ImportStrategies", "MaintenanceStrategy.Create")]
    public Task<(bool Success, string? Error)> ImportStrategiesAsync(byte[] file, bool commit) => RunAsync(file, commit, (ms, c, actor) => import.ImportStrategiesAsync(ms, c, actor));
    [PemsOperation("StrategyImport", "ImportAssignments", "MaintenanceStrategy.Approve")]
    public Task<(bool Success, string? Error)> ImportAssignmentsAsync(byte[] file, bool commit) => RunAsync(file, commit, (ms, c, actor) => import.ImportAssignmentsAsync(ms, c, actor));

    private async Task<(bool Success, string? Error)> RunAsync(byte[] file, bool commit, Func<MemoryStream, bool, StrategyActor, Task<StrategyImportResultDto>> run)
    {
        if (file.Length == 0 || file.Length > MaxBytes) return (false, localizer?["Rcm_Err_ImportFileInvalid"].Value ?? "Rcm_Err_ImportFileInvalid");
        var actor = await context.ResolveStrategyActorAsync(currentUser);
        using var ms = new MemoryStream(file);
        var result = await run(ms, commit, actor);
        var rejected = result.Rows.Where(r => !r.Accepted).Select(r => $"#{r.RowNumber} {r.Reference}: {string.Join("; ", localizer.TranslateAll(r.Errors))}").ToList();
        var summary = $"{(commit ? "Imported" : "Checked")}: {result.RowsRead} rows read, {result.RowsAccepted} accepted, {result.RowsRejected} rejected.";
        if (!commit) return (false, summary + (rejected.Count > 0 ? " " + string.Join(" | ", rejected.Take(10)) : " Tick the import box and upload again to write the valid rows."));
        return rejected.Count == 0 ? (true, null) : (false, summary + " " + string.Join(" | ", rejected.Take(10)));
    }
}
