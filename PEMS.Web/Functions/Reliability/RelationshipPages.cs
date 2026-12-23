using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;

namespace PEMS.Web.Functions.Reliability;

/// <summary>
/// SCRUM-1339 (W5-M): in the named-function home of the module reliability: the operations of the area RelationshipPages, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-745: the explorer over the same service the controller called.
/// Contract: The relationship explorer as an operation (SCRUM-745). Explore picks the start point by <c>kind</c> (equipment, document, vendor, package, contract; anything else is a free-text search by <c>q</c>); the data sources reach the lists of the answer with their <c>path</c>. Both need Relationship.View, the permission RelationshipController checked.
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
}
