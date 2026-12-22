using System.Text.Json.Nodes;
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

    // the vendor documents of a discipline: by its id or by its raw code (the rows of the model vdr.item, all of them, active or not, as the totals always counted)
    private static JsonObject OfDiscipline(int id, string code) => new() { ["$or"] = new JsonArray(new JsonObject { ["discipline"] = id }, new JsonObject { ["discipline-code"] = code }) };

    /// <summary>Every active discipline with its totals, by name.</summary>
    public static async Task<List<DisciplineSummaryDto>> WorkspacesAsync(PEMSDbContext context, IRecordRows rows)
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
                VDRItemsCount = await rows.CountAsync("vdr.item", OfDiscipline(d.DisciplineId, d.Code)),
                OpenTasksCount = await tasksQuery.CountAsync(x => x.Status != "Completed"),
                OverdueTasksCount = await tasksQuery.CountAsync(x => x.Status != "Completed" && x.DueDate != null && x.DueDate < DateTime.Now)
            });
        }
        return result;
    }

    /// <summary>The totals of the workspace of the discipline <paramref name="id"/> (the totals are of the whole discipline, as before); no row for an unknown discipline.</summary>
    public static async Task<List<DisciplineWorkspaceSummaryRow>> SummaryAsync(PEMSDbContext context, IRecordRows rows, int id)
    {
        var discipline = await context.Disciplines.FirstOrDefaultAsync(x => x.DisciplineId == id);
        if (discipline == null) return [];
        var s = (await WorkspacesAsync(context, rows)).FirstOrDefault(x => x.DisciplineId == id) ?? new DisciplineSummaryDto { DisciplineId = id, Code = discipline.Code, Name = discipline.Name };
        return [new DisciplineWorkspaceSummaryRow($"{s.Code} - {s.Name}", s.DocumentsCount, s.PendingDocumentsCount, s.EquipmentCount, s.VDRItemsCount, s.OpenTasksCount, s.OverdueTasksCount)];
    }

    /// <summary>The first fifty active vendor documents of the discipline (by id or by its code), of the project when one is given; no row for an unknown discipline.</summary>
    public static async Task<List<DisciplineVdrRow>> VdrItemsAsync(PEMSDbContext context, IRecordRows rows, int id, int? projectId = null)
    {
        var discipline = await context.Disciplines.FirstOrDefaultAsync(x => x.DisciplineId == id);
        if (discipline == null) return [];
        var where = OfDiscipline(id, discipline.Code);
        where = new JsonObject { ["is-active"] = true, ["$or"] = where["$or"]!.DeepClone() };
        if (projectId.HasValue) where["project"] = projectId.Value;
        var found = await rows.RowsAsync("vdr.item", ["document-number", "vendor", "workflow-status"], where, null, 50);
        var vendorIds = found.Select(v => v["vendor"] is null ? (int?)null : Convert.ToInt32(v["vendor"], System.Globalization.CultureInfo.InvariantCulture)).Where(v => v.HasValue).Select(v => v!.Value).Distinct().ToList();
        var vendors = await context.Vendors.AsNoTracking().Where(v => vendorIds.Contains(v.VendorId)).ToDictionaryAsync(v => v.VendorId, v => v.Name);
        return found.Select(v => new DisciplineVdrRow(Convert.ToInt32(v["id"], System.Globalization.CultureInfo.InvariantCulture), Convert.ToString(v["document-number"]) ?? "",
            v["vendor"] is not null && vendors.TryGetValue(Convert.ToInt32(v["vendor"], System.Globalization.CultureInfo.InvariantCulture), out var name) ? name : "", Convert.ToString(v["workflow-status"]) ?? "")).ToList();
    }
}

/// <summary>The discipline workspaces with their totals (old DisciplineWorkspace.Workspaces).</summary>
public sealed class DisciplineWorkspacesQuery : INamedQuery, ICodePermission
{
    public string Name => "documents.discipline-workspaces";
    public string? Permission(IReadOnlyDictionary<string, object?> input) => DisciplineWorkspaceReads.Permission;
    public async Task<(IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows, int Total)> RunAsync(NamedQueryCall call, CancellationToken ct)
        => DocumentFlowReads.Answer(await DisciplineWorkspaceReads.WorkspacesAsync(call.Services.GetRequiredService<PEMSDbContext>(), call.Services.GetRequiredService<IRecordRows>()));
}

/// <summary>The totals of one workspace (old DisciplineWorkspace.Summary); no id, no row.</summary>
public sealed class DisciplineWorkspaceSummaryQuery : INamedQuery, ICodePermission
{
    public string Name => "documents.discipline-workspace-summary";
    public string? Permission(IReadOnlyDictionary<string, object?> input) => DisciplineWorkspaceReads.Permission;
    public async Task<(IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows, int Total)> RunAsync(NamedQueryCall call, CancellationToken ct)
        => NamedArgs.Value<int?>(call.Args, "id") is { } id
            ? DocumentFlowReads.Answer(await DisciplineWorkspaceReads.SummaryAsync(call.Services.GetRequiredService<PEMSDbContext>(), call.Services.GetRequiredService<IRecordRows>(), id))
            : ([], 0);
}

/// <summary>The vendor documents of one workspace (old DisciplineWorkspace.VdrItems); no id, no row.</summary>
public sealed class DisciplineWorkspaceVdrItemsQuery : INamedQuery, ICodePermission
{
    public string Name => "documents.discipline-workspace-vdr-items";
    public string? Permission(IReadOnlyDictionary<string, object?> input) => DisciplineWorkspaceReads.Permission;
    public async Task<(IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows, int Total)> RunAsync(NamedQueryCall call, CancellationToken ct)
        => NamedArgs.Value<int?>(call.Args, "id") is { } id
            ? DocumentFlowReads.Answer(await DisciplineWorkspaceReads.VdrItemsAsync(call.Services.GetRequiredService<PEMSDbContext>(), call.Services.GetRequiredService<IRecordRows>(), id, NamedArgs.Value<int?>(call.Args, "projectId")))
            : ([], 0);
}
