using System.Text.Json.Nodes;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// SCRUM-1086 (ERP finish B3): a where part over a lookup of a model to itself:
//   "parent-item": { "treeOf": { "id": "param:id", "active": true } }
// keeps the rows of the whole tree the row id stands in: from the row up to its topmost parent, and everything under that. active: only active rows are walked, so the tree ends at a row that
// is switched off, and an inactive id has no tree. The parents are read once per read in RecordWhere.PrepareAsync, which leaves the entry as the list of ids (RecordEndlessWhere.Sql writes it);
// a where that is not prepared, an entry inside "$or" and an id that is not a row read no row: the part never widens a read.
public static class RecordOwnTreeWhere
{
    public const string Key = "treeOf";

    /// <summary>The operand of <see cref="Key"/> as a definition writes it: the id of a row (a value or a parameter) and, when wanted, active.</summary>
    public static bool IsShape(JsonNode? operand) => operand is JsonObject tree && tree["id"] is JsonValue && tree.All(p => p.Key is "id" or "active")
        && (tree["active"] is null || tree["active"] is JsonValue v && v.TryGetValue<bool>(out _));

    /// <summary>Whether a where has an entry of this part at its top level.</summary>
    public static bool Has(JsonObject where) => where.Any(w => w.Value is JsonObject o && o.ContainsKey(Key));

    /// <summary>The ids of the tree <paramref name="id"/> stands in (id to parent), the topmost row first; a loop in the rows is walked once. Nothing when the id is not a row.</summary>
    public static IReadOnlyList<int> Find(IReadOnlyDictionary<int, int?> parents, int id)
    {
        if (!parents.ContainsKey(id)) return [];
        var top = id;
        var walked = new HashSet<int> { id };
        while (parents[top] is { } parent && parents.ContainsKey(parent) && walked.Add(parent)) top = parent;
        var children = parents.Where(p => p.Value is not null).ToLookup(p => p.Value!.Value, p => p.Key);
        var found = new List<int> { top };
        var seen = new HashSet<int> { top };
        for (var i = 0; i < found.Count; i++) found.AddRange(children[found[i]].Where(seen.Add));
        return found;
    }

    /// <summary>The where with each entry of this part resolved to the ids of the rows it keeps.</summary>
    public static async Task<JsonObject> ResolveAsync(IServiceProvider services, RecordType type, JsonObject where, CancellationToken ct)
    {
        var resolved = new JsonObject();
        foreach (var (name, value) in where)
        {
            if (value is not JsonObject { Count: 1 } entry || entry[Key] is not JsonObject tree || !IsShape(tree)) { resolved[name] = value?.DeepClone(); continue; }
            var parents = await RecordTrees.ParentsAsync(services, type, name, On(tree["active"]), ct);
            resolved[name] = RecordEndlessWhere.Resolved(int.TryParse(EntityJson.Show(tree["id"]), out var id) ? Find(parents, id) : []);
        }
        return resolved;
    }
}
