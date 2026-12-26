using System.Text.Json.Nodes;
using PEMS.Application.Grids;

namespace PEMS.Web.Definitions;

// SCRUM-1350 (ERP round 1, e08): the path of a lookup (RecordLookupPaths) when the field itself does not point to the tree model:
//   "lookups": [ { "name": "location", "field": "location", "target": "plant.location", "label": "code", "path": true } ]        location is a lookup to an entity; the model on the same table is the tree
//   "lookups": [ ..., { "name": "unitPath", "from": "unitId", "target": "plant.unit", "label": "code", "path": true } ]             the id is what an earlier lookup of the list gave
// target is the model whose tree is read, with its own read right and row access or under the permission the lookup names. A model on another table than the field's entity is refused: the id
// would name another row there.
public static class RecordLookupTree
{
    /// <summary>Whether the lookup asks for a path and names the model of the tree.</summary>
    public static bool Names(JsonObject lookup) => RecordLookupPaths.IsPath(lookup[RecordLookupPaths.Property]) && RecordSql.IsModelKey(EntityJson.Str(lookup["target"]), out _, out _);

    /// <summary>The record type and the lookup as <see cref="RecordLookupPaths"/> reads them: the field points to the model the lookup names. Unchanged without a target.</summary>
    public static (RecordType Type, JsonObject Lookup) Over(RecordType type, JsonObject lookup)
    {
        if (EntityJson.Str(lookup["target"]) is not { } target) return (type, lookup);
        var chained = lookup["from"] is not null;
        if (RecordLookups.SourceOf(type, lookup) is not { Type: "lookup" } source || !chained && !SameRows(source.Target, target))
            throw new GridQueryException($"The lookup '{EntityJson.Str(lookup["name"])}' is not set up.");
        var over = (JsonObject)lookup.DeepClone();
        over.Remove("from");
        over["field"] = source.Name;
        return (type with { Fields = [.. type.Fields.Where(f => f.Name != source.Name), source with { Target = target }] }, over);
    }

    /// <summary>Whether an id of <paramref name="own"/> (what the field points to) is an id of the model <paramref name="target"/>: the same model, or the entity whose table the model adopts.</summary>
    private static bool SameRows(string? own, string target)
        => own == target || RecordEntityLookups.EntityName(own) is { } entity && RecordWhere.EntityKeyTable(entity) is { } table && ModelAdoptions.TableOf(target) is { } adopted
            && string.Equals(table.Table, adopted.Table, StringComparison.OrdinalIgnoreCase) && string.Equals(table.Key, adopted.Columns.GetValueOrDefault("id"), StringComparison.OrdinalIgnoreCase);
}
