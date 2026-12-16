using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;

namespace PEMS.Web.Functions.Assets;

public sealed record EquipmentChoice(string Value, string Label);
public sealed record EquipmentDisciplineCountRow(string DisciplineName, int Count);
public sealed record EquipmentHierarchyNodeRow(int EquipmentId, int? ParentEquipmentId, string Label, string EquipmentType, string Status, bool IsCurrent);
public sealed record EquipmentEditRow(
    int EquipmentId, string TagNumber, string Name, string EquipmentType, int ProjectId, int DisciplineId,
    string? Manufacturer, string? Model, string Status, string? Area, string? PidNumber,
    int? FunctionalLocationId, int? ParentEquipmentId, DateTime? InstallationDate, string? Description);

/// <summary>
/// SCRUM-1339 (W5-M): in the named-function home of the module assets: the operations of the area EquipmentPages, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-692: the equipment list and the passport over the same services the controller called.
/// Contract: The equipment list and the digital equipment passport as operations (SCRUM-692): the list (the service page of all equipment, the grid pages it in the browser), the passport (the service answer; the data sources reach its parts with their <c>path</c>: Equipment, Documents, VDRItems, RelatedMRs, WorkOrders, WorkRequests, Strategies, Plans, NonConformanceReports, MOCs, TechnicalQueries, SuggestedLinks, Instrument, Asset, MechanicalEquipment, ConditionMonitoring), the inspections, the pending classification suggestion and its explanation, the maintenance intelligence and the choices of the create form. EquipmentController checked no permission on its reads, so the operations carry none (signed-in users only, as before); the create is an entity action with the permission the controller checked (Equipment.Create).
/// </summary>
public sealed class EquipmentPagesFunctions(PEMSDbContext context, IEquipmentService equipment, IInspectionService inspections, IEquipmentClassificationService classification, IMaintenanceIntelligenceService intelligence)
{
    private const int RowLimit = 5000;

    [PEMS.Application.Common.PemsOperation("EquipmentPage", "List")]
    public async Task<List<EquipmentDto>> ListAsync() => (await equipment.GetPagedAsync(1, RowLimit)).Items.ToList();

    [PEMS.Application.Common.PemsOperation("EquipmentPage", "Passport")]
    public Task<EquipmentPassportDto?> PassportAsync(int id) => equipment.GetPassportAsync(id);

    [PEMS.Application.Common.PemsOperation("EquipmentPage", "Inspections")]
    public Task<List<InspectionListItemDto>> InspectionsAsync(int id) => inspections.GetForEquipmentAsync(id);

    [PEMS.Application.Common.PemsOperation("EquipmentPage", "ClassificationSuggestion")]
    public Task<ReviewQueueItemDto?> ClassificationSuggestionAsync(int id) => classification.GetPendingSuggestionForEquipmentAsync(id);

    [PEMS.Application.Common.PemsOperation("EquipmentPage", "ClassificationExplanation")]
    public Task<ClassificationExplanationDto?> ClassificationExplanationAsync(int id) => classification.ExplainClassificationAsync(id);

    [PEMS.Application.Common.PemsOperation("EquipmentPage", "MaintenanceIntelligence")]
    public Task<EquipmentMaintenanceIntelligenceDto?> MaintenanceIntelligenceAsync(int id) => intelligence.GetForEquipmentAsync(id);

    [PEMS.Application.Common.PemsOperation("EquipmentPage", "ProjectOptions")]
    public async Task<List<EquipmentChoice>> ProjectOptionsAsync()
        => await context.Projects.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.ProjectName).Select(x => new EquipmentChoice(x.ProjectId.ToString(), x.ProjectName)).ToListAsync();

    [PEMS.Application.Common.PemsOperation("EquipmentPage", "DisciplineOptions")]
    public async Task<List<EquipmentChoice>> DisciplineOptionsAsync()
        => await context.Disciplines.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Name).Select(x => new EquipmentChoice(x.DisciplineId.ToString(), x.Name)).ToListAsync();

    [PEMS.Application.Common.PemsOperation("EquipmentPage", "DisciplineCounts")]
    public async Task<List<EquipmentDisciplineCountRow>> DisciplineCountsAsync()
    {
        var rows = await context.Equipments
            .AsNoTracking()
            .Where(e => e.IsActive)
            .GroupBy(e => e.Discipline != null ? e.Discipline.Name : "")
            .Select(g => new { Name = g.Key, Count = g.Count() })
            .OrderByDescending(x => x.Count)
            .ThenBy(x => x.Name)
            .ToListAsync();

        return rows
            .Where(r => !string.IsNullOrWhiteSpace(r.Name))
            .Select(r => new EquipmentDisciplineCountRow(r.Name, r.Count))
            .ToList();
    }

    [PEMS.Application.Common.PemsOperation("EquipmentPage", "ByFunctionalLocation")]
    public async Task<List<EquipmentDto>> ByFunctionalLocationAsync(int functionalLocationId)
    {
        return await context.Equipments
            .AsNoTracking()
            .Where(e => e.IsActive && e.FunctionalLocationId == functionalLocationId)
            .OrderBy(e => e.TagNumber)
            .Select(e => new EquipmentDto
            {
                EquipmentId = e.EquipmentId,
                TagNumber = e.TagNumber,
                Name = e.Name,
                EquipmentType = e.EquipmentType,
                ProjectId = e.ProjectId,
                ProjectName = e.Project != null ? e.Project.ProjectName : "",
                DisciplineId = e.DisciplineId,
                DisciplineName = e.Discipline != null ? e.Discipline.Name : "",
                Manufacturer = e.Manufacturer,
                Model = e.Model,
                Status = e.Status,
                Area = e.Area,
                PIDNumber = e.PIDNumber,
                FunctionalLocationId = e.FunctionalLocationId
            })
            .ToListAsync();
    }

    [PEMS.Application.Common.PemsOperation("EquipmentPage", "Hierarchy")]
    public async Task<List<EquipmentHierarchyNodeRow>> HierarchyAsync(int id)
    {
        var all = await context.Equipments
            .AsNoTracking()
            .Where(e => e.IsActive)
            .Select(e => new { e.EquipmentId, e.ParentEquipmentId, e.TagNumber, e.Name, e.EquipmentType, e.Status })
            .ToListAsync();

        var byId = all.ToDictionary(x => x.EquipmentId);
        if (!byId.ContainsKey(id)) return [];

        // Walk up to the root ancestor (with cycle guard)
        var rootId = id;
        var visitedUp = new HashSet<int> { rootId };
        while (byId.TryGetValue(rootId, out var cur) && cur.ParentEquipmentId.HasValue && byId.ContainsKey(cur.ParentEquipmentId.Value) && visitedUp.Add(cur.ParentEquipmentId.Value))
        {
            rootId = cur.ParentEquipmentId.Value;
        }

        // Group children by parent and BFS from rootId
        var childrenMap = all
            .Where(x => x.ParentEquipmentId.HasValue)
            .GroupBy(x => x.ParentEquipmentId!.Value)
            .ToDictionary(g => g.Key, g => g.OrderBy(x => x.TagNumber).ToList());

        var result = new List<EquipmentHierarchyNodeRow>();
        var seen = new HashSet<int>();
        var queue = new Queue<int>();
        queue.Enqueue(rootId);
        seen.Add(rootId);

        while (queue.Count > 0)
        {
            var curId = queue.Dequeue();
            var node = byId[curId];
            var label = string.IsNullOrWhiteSpace(node.Name) ? node.TagNumber : $"{node.TagNumber} — {node.Name}";
            result.Add(new EquipmentHierarchyNodeRow(
                node.EquipmentId,
                curId == rootId ? null : node.ParentEquipmentId,
                label,
                node.EquipmentType ?? "",
                node.Status ?? "",
                curId == id));

            if (childrenMap.TryGetValue(curId, out var kids))
            {
                foreach (var k in kids)
                {
                    if (seen.Add(k.EquipmentId)) queue.Enqueue(k.EquipmentId);
                }
            }
        }

        return result;
    }

    [PEMS.Application.Common.PemsOperation("EquipmentPage", "GetForEdit")]
    public async Task<EquipmentEditRow?> GetForEditAsync(int id)
    {
        return await context.Equipments
            .AsNoTracking()
            .Where(e => e.EquipmentId == id)
            .Select(e => new EquipmentEditRow(
                e.EquipmentId, e.TagNumber, e.Name, e.EquipmentType, e.ProjectId, e.DisciplineId,
                e.Manufacturer, e.Model, e.Status, e.Area, e.PIDNumber,
                e.FunctionalLocationId, e.ParentEquipmentId, e.InstallationDate, e.Description))
            .FirstOrDefaultAsync();
    }
}
