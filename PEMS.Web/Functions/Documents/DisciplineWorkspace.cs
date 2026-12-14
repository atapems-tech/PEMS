using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Web.Definitions;

namespace PEMS.Web.Functions.Documents;

// SCRUM-1320 (W1-D, area DisciplineWorkspace): the list of the discipline workspaces, the totals of one workspace and its vendor documents, as named queries of the module documents
// (design §4 discipline-workspace-summary). The code moved from DisciplineWorkspaceService.GetSummaryListAsync / GetWorkspaceAsync and DisciplineWorkspaceOperations (SCRUM-682): the
// same counts, filters and limits, and the same floor DisciplineWorkspace.View. Only the parts the page reads are computed (the workspace's documents, equipment, requisitions and tasks
// lists were loaded and never shown).

/// <summary>The totals of one discipline workspace (one row; Title is "code - name").</summary>
public sealed record DisciplineWorkspaceSummaryRow(string Title, int Documents, int Pending, int Equipment, int VdrItems, int OpenTasks, int OverdueTasks);

public sealed record DisciplineVdrRow(int VdrItemId, string DocumentNumber, string Vendor, string Status);

public static class DisciplineWorkspaceReads
{
    public const string Permission = "DisciplineWorkspace.View";

    /// <summary>Every active discipline with its totals, by name.</summary>
    public static async Task<List<DisciplineSummaryDto>> WorkspacesAsync(PEMSDbContext context)
    {
        var disciplines = await context.Disciplines.Where(x => x.IsActive).OrderBy(x => x.Name).ToListAsync();
        var result = new List<DisciplineSummaryDto>();
        foreach (var d in disciplines)
        {
            var docsQuery = context.EngineeringDocuments.Where(x => x.DisciplineId == d.DisciplineId && x.IsActive);
            var tasksQuery = context.DisciplineTasks.Where(x => x.DisciplineId == d.DisciplineId && x.IsActive);
            result.Add(new DisciplineSummaryDto
            {
                DisciplineId = d.DisciplineId,
                Code = d.Code,
                Name = d.Name,
                DocumentsCount = await docsQuery.CountAsync(),
                PendingDocumentsCount = await docsQuery.CountAsync(x => x.Status == "Submitted" || x.Status == "Checked"),
                EquipmentCount = await context.Equipments.CountAsync(x => x.DisciplineId == d.DisciplineId && x.IsActive),
                VDRItemsCount = await context.VDRItems.CountAsync(x => x.DisciplineId == d.DisciplineId || x.DisciplineCodeRaw == d.Code),
                OpenTasksCount = await tasksQuery.CountAsync(x => x.Status != "Completed"),
                OverdueTasksCount = await tasksQuery.CountAsync(x => x.Status != "Completed" && x.DueDate != null && x.DueDate < DateTime.Now)
            });
        }
        return result;
    }

    /// <summary>The totals of the workspace of the discipline <paramref name="id"/> (the totals are of the whole discipline, as before); no row for an unknown discipline.</summary>
    public static async Task<List<DisciplineWorkspaceSummaryRow>> SummaryAsync(PEMSDbContext context, int id)
    {
        var discipline = await context.Disciplines.FirstOrDefaultAsync(x => x.DisciplineId == id);
        if (discipline == null) return [];
        var s = (await WorkspacesAsync(context)).FirstOrDefault(x => x.DisciplineId == id) ?? new DisciplineSummaryDto { DisciplineId = id, Code = discipline.Code, Name = discipline.Name };
        return [new DisciplineWorkspaceSummaryRow($"{s.Code} - {s.Name}", s.DocumentsCount, s.PendingDocumentsCount, s.EquipmentCount, s.VDRItemsCount, s.OpenTasksCount, s.OverdueTasksCount)];
    }

    /// <summary>The first fifty active vendor documents of the discipline (by id or by its code), of the project when one is given; no row for an unknown discipline.</summary>
    public static async Task<List<DisciplineVdrRow>> VdrItemsAsync(PEMSDbContext context, int id, int? projectId = null)
    {
        var discipline = await context.Disciplines.FirstOrDefaultAsync(x => x.DisciplineId == id);
        if (discipline == null) return [];
        var vdrQuery = context.VDRItems.Include(x => x.Vendor).Where(x => x.IsActive && (x.DisciplineId == id || x.DisciplineCodeRaw == discipline.Code)).AsQueryable();
        if (projectId.HasValue) vdrQuery = vdrQuery.Where(x => x.ProjectId == projectId.Value);
        return (await vdrQuery.Take(50).ToListAsync()).Select(v => new DisciplineVdrRow(v.DocumentId, v.DocumentNumber, v.Vendor?.Name ?? "", v.WorkflowStatus)).ToList();
    }
}

/// <summary>The discipline workspaces with their totals (old DisciplineWorkspace.Workspaces).</summary>
public sealed class DisciplineWorkspacesQuery : INamedQuery, ICodePermission
{
    public string Name => "documents.discipline-workspaces";
    public string? Permission(IReadOnlyDictionary<string, object?> input) => DisciplineWorkspaceReads.Permission;
    public async Task<(IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows, int Total)> RunAsync(NamedQueryCall call, CancellationToken ct)
        => DocumentFlowReads.Answer(await DisciplineWorkspaceReads.WorkspacesAsync(call.Services.GetRequiredService<PEMSDbContext>()));
}

/// <summary>The totals of one workspace (old DisciplineWorkspace.Summary); no id, no row.</summary>
public sealed class DisciplineWorkspaceSummaryQuery : INamedQuery, ICodePermission
{
    public string Name => "documents.discipline-workspace-summary";
    public string? Permission(IReadOnlyDictionary<string, object?> input) => DisciplineWorkspaceReads.Permission;
    public async Task<(IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows, int Total)> RunAsync(NamedQueryCall call, CancellationToken ct)
        => NamedArgs.Value<int?>(call.Args, "id") is { } id
            ? DocumentFlowReads.Answer(await DisciplineWorkspaceReads.SummaryAsync(call.Services.GetRequiredService<PEMSDbContext>(), id))
            : ([], 0);
}

/// <summary>The vendor documents of one workspace (old DisciplineWorkspace.VdrItems); no id, no row.</summary>
public sealed class DisciplineWorkspaceVdrItemsQuery : INamedQuery, ICodePermission
{
    public string Name => "documents.discipline-workspace-vdr-items";
    public string? Permission(IReadOnlyDictionary<string, object?> input) => DisciplineWorkspaceReads.Permission;
    public async Task<(IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows, int Total)> RunAsync(NamedQueryCall call, CancellationToken ct)
        => NamedArgs.Value<int?>(call.Args, "id") is { } id
            ? DocumentFlowReads.Answer(await DisciplineWorkspaceReads.VdrItemsAsync(call.Services.GetRequiredService<PEMSDbContext>(), id, NamedArgs.Value<int?>(call.Args, "projectId")))
            : ([], 0);
}
