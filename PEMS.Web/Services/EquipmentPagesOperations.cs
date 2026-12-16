using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;

namespace PEMS.Web.Services;

/// <summary>SCRUM-692: the equipment list and the passport over the same services the controller called (see <see cref="IEquipmentPagesOperations"/>).</summary>
public sealed class EquipmentPagesOperations(PEMSDbContext context, IEquipmentService equipment, IInspectionService inspections, IEquipmentClassificationService classification, IMaintenanceIntelligenceService intelligence) : IEquipmentPagesOperations
{
    private const int RowLimit = 5000;

    public async Task<List<EquipmentDto>> ListAsync() => (await equipment.GetPagedAsync(1, RowLimit)).Items.ToList();
    public Task<EquipmentPassportDto?> PassportAsync(int id) => equipment.GetPassportAsync(id);
    public Task<List<InspectionListItemDto>> InspectionsAsync(int id) => inspections.GetForEquipmentAsync(id);
    public Task<ReviewQueueItemDto?> ClassificationSuggestionAsync(int id) => classification.GetPendingSuggestionForEquipmentAsync(id);
    public Task<ClassificationExplanationDto?> ClassificationExplanationAsync(int id) => classification.ExplainClassificationAsync(id);
    public Task<EquipmentMaintenanceIntelligenceDto?> MaintenanceIntelligenceAsync(int id) => intelligence.GetForEquipmentAsync(id);

    public async Task<List<EquipmentChoice>> ProjectOptionsAsync()
        => await context.Projects.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.ProjectName).Select(x => new EquipmentChoice(x.ProjectId.ToString(), x.ProjectName)).ToListAsync();

    public async Task<List<EquipmentChoice>> DisciplineOptionsAsync()
        => await context.Disciplines.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Name).Select(x => new EquipmentChoice(x.DisciplineId.ToString(), x.Name)).ToListAsync();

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
