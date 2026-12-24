using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// SCRUM-1111 (ERP finish B3): a where part over a lookup of a model to itself:
//   "parent-item": { "endless": true }
// keeps the rows whose chain of parents never ends: the row is in a loop, or stands under one (a row that is its own parent is a loop of one). For the check of a hierarchy that was
// written outside the engine (an import, an older program): the tree input of a field refuses a new loop, this finds one that is there. The parents of the table are read once per read in
// RecordWhere.PrepareAsync and the entry leaves it as the list of ids; a where that is not prepared (or the entry inside "$or") reads no row: the part never widens a read.
public static class RecordEndlessWhere
{
    public const string Key = "endless";

    /// <summary>The operand of <see cref="Key"/> as a definition writes it: true.</summary>
    public static bool IsShape(JsonNode? operand) => operand is JsonValue v && v.TryGetValue<bool>(out var on) && on;

    /// <summary>Whether a where has an entry of this part at its top level.</summary>
    public static bool Has(JsonObject where) => where.Any(w => w.Value is JsonObject o && o.ContainsKey(Key));

    /// <summary>The rows of a tree (id to parent) whose chain of parents meets a row twice; a parent that is not a row of the tree ends the chain.</summary>
    public static IReadOnlyList<int> Find(IReadOnlyDictionary<int, int?> parents)
    {
        var ends = new Dictionary<int, bool>();   // whether the chain of a row ends, for every row that was walked
        foreach (var start in parents.Keys)
        {
            var walked = new HashSet<int>();
            int? current = start;
            while (current is { } id && !ends.ContainsKey(id) && parents.ContainsKey(id) && walked.Add(id)) current = parents[id];
            // the walk stopped at the top, at a row that is known already, at a parent that does not exist, or at a row it met before (a loop)
            var end = current is not { } last || (ends.TryGetValue(last, out var known) ? known : !parents.ContainsKey(last));
            foreach (var id in walked) ends[id] = end;
        }
        return ends.Where(e => !e.Value).Select(e => e.Key).Order().ToList();
    }

    /// <summary>The where with each entry of this part resolved to the ids of the rows it keeps.</summary>
    public static async Task<JsonObject> ResolveAsync(IServiceProvider services, RecordType type, JsonObject where, CancellationToken ct)
    {
        var resolved = new JsonObject();
        foreach (var (name, value) in where)
        {
            if (value is not JsonObject { Count: 1 } entry || !IsShape(entry[Key])) { resolved[name] = value?.DeepClone(); continue; }
            if (type.Field(name) is not { Type: "lookup" } lookup || lookup.Target != type.Key) throw new GridQueryException($"'{name}' is not a lookup of {type.Key} to itself.");
            var parents = new Dictionary<int, int?>();
            foreach (var row in await RecordDb.RowsAsync(services.GetRequiredService<PEMSDbContext>(),
                         $"SELECT {RecordSql.Sys(type, "id")} AS [k], {RecordSql.Column(type, name)} AS [p] FROM {RecordSql.Quoted(type.Key)};", [], ["k", "p"], ct))
                if (RecordLookups.Id(row["k"]) is { } id) parents[id] = RecordLookups.Id(row["p"]);
            resolved[name] = new JsonObject { [Key] = new JsonArray(Find(parents).Select(i => (JsonNode)JsonValue.Create(i)).ToArray()) };
        }
        return resolved;
    }

    /// <summary>The condition of a resolved entry on the id column of the rows; "1 = 0" for no row, and for an entry that was not resolved.</summary>
    public static string Sql(string idColumn, JsonNode? operand)
    {
        var ids = (operand as JsonArray ?? []).Select(i => i is JsonValue v && v.TryGetValue<int>(out var id) ? id : (int?)null).OfType<int>().ToList();
        return ids.Count == 0 ? "1 = 0" : $"{idColumn} IN ({string.Join(", ", ids.Select(i => i.ToString(CultureInfo.InvariantCulture)))})";
    }
}
