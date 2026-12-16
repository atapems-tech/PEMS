using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;

namespace PEMS.Web.Functions.Reliability;

public sealed record RelationshipSuggestedRow(string Link, string Label, string? SubLabel, string NodeType);

public sealed record RelationshipSuggestionChoice(string Value, string Label);

public sealed record RelationshipBulkResult(bool Success, string? Error);

/// <summary>
/// SCRUM-1339 (W5-M): in the named-function home of the module reliability: the operations of the area RelationshipPages, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-745: the explorer and the gap report over the same service the controller called.
/// Contract: The relationship explorer and the gap report as operations (SCRUM-745). Explore picks the start point by <c>kind</c> (equipment, document, vendor, package, contract; anything else is a free-text search by <c>q</c>); the data sources reach the lists of the answer with their <c>path</c>. Both need Relationship.View, the permission RelationshipController checked.
/// </summary>
public sealed class RelationshipPagesFunctions(IRelationshipService service)
{
    [PEMS.Application.Common.PemsOperation("RelationshipPage", "Explore", "Relationship.View")]
    public Task<RelationshipExplorationDto?> ExploreAsync(string? kind, int? id, string? q)
    {
        switch ((kind ?? "").ToLowerInvariant())
        {
            case "equipment" when id is not null: return service.ExploreFromEquipmentAsync(id.Value);
            case "document" when id is not null: return service.ExploreFromDocumentAsync(id.Value);
            case "vendor" when id is not null: return service.ExploreFromVendorAsync(id.Value);
            case "package" when id is not null: return service.ExploreFromProcurementPackageAsync(id.Value);
            case "contract" when id is not null: return service.ExploreFromContractAsync(id.Value);
        }
        return string.IsNullOrWhiteSpace(q) ? Task.FromResult<RelationshipExplorationDto?>(null) : service.ExploreByFreeTextAsync(q);
    }

    /// <summary>The unconfirmed suggestions of an equipment explored by id; Link is the "equipmentId|targetType|targetId" key the confirm action takes.</summary>
    [PEMS.Application.Common.PemsOperation("RelationshipPage", "Suggested", "Relationship.View")]
    public async Task<List<RelationshipSuggestedRow>> SuggestedAsync(string? kind, int? id, string? q)
    {
        var result = await ExploreAsync(kind, id, q);
        return result is null || result.RootType != "Equipment" ? [] : result.SuggestedLinks.Select(s => new RelationshipSuggestedRow($"{result.RootId}|{s.NodeType}|{s.NodeId}", s.Label, s.SubLabel, s.NodeType)).ToList();
    }

    /// <summary>All the unconfirmed suggestions (optionally of a project) as choices of the bulk form: the value is "equipmentId|targetType|targetId".</summary>
    [PEMS.Application.Common.PemsOperation("RelationshipPage", "SuggestionChoices", "Relationship.View")]
    public async Task<List<RelationshipSuggestionChoice>> SuggestionChoicesAsync(int? projectId = null)
        => (await service.GetAllSuggestedLinksAsync(projectId)).Select(i => new RelationshipSuggestionChoice($"{i.EquipmentId}|{i.TargetType}|{i.TargetId}", $"{i.EquipmentTagNumber} → {i.TargetType}: {i.TargetLabel} ({i.MatchedOnRawValue})")).ToList();

    [PEMS.Application.Common.PemsOperation("RelationshipPage", "GapReport", "Relationship.View")]
    public Task<RelationshipGapReportDto> GapReportAsync(int? projectId) => service.GetGapReportAsync(projectId);

    /// <summary>SCRUM-824: the checked suggestions of the bulk page, each "equipmentId|targetType|targetId"; needs Relationship.Approve as the controller did.</summary>
    [PEMS.Application.Common.PemsOperation("RelationshipPage", "BulkConfirm", "Relationship.Approve")]
    public async Task<RelationshipBulkResult> BulkConfirmAsync(List<string> selectedItems)
    {
        if (selectedItems.Count == 0) return new(false, "No item was selected.");
        // every item is "equipmentId|targetType|targetId" (the format of the checkboxes of the bulk page)
        var parsed = new List<(int EquipmentId, string TargetType, int TargetId)>();
        foreach (var raw in selectedItems)
        {
            var parts = raw.Split('|');
            if (parts.Length == 3 && int.TryParse(parts[0], out var equipmentId) && int.TryParse(parts[2], out var targetId)) parsed.Add((equipmentId, parts[1], targetId));
        }
        var (confirmed, errors) = await service.BulkConfirmAsync(parsed);
        if (errors.Count > 0) return new(false, $"{confirmed} confirmed; {errors.Count} failed: " + string.Join(" | ", errors.Take(5)));
        return new(true, $"{confirmed} suggestions were confirmed and linked.");
    }
}
