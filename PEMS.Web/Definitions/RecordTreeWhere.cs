using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (ERP round 1): a where part over a tree whose rows name their parent (a self-parent table of the catalog):
//   "owner-class": { "inTree": { "entity": "Name", "parent": "ParentProperty", "of": "param:classId?", "side": "up", "orEmpty": true } }
// keeps the rows whose field holds the node "of" or one of its ancestors ("side": "up", the default) or one of its descendants ("down"). "orEmpty": the rows with an empty field stay too
// (a row that belongs to no node belongs to every node). "of" is an id or a request parameter ("param:name", "param:name?" as everywhere in a where: a missing optional one drops the
// condition, a missing required one reads no row). The tree is read once per read (id and parent of every row of the table) in RecordWhere.PrepareAsync and the entry leaves it as the
// list of ids; a where that is not prepared (or the entry inside "$or") reads no row: the part never widens a read.
public static class RecordTreeWhere
{
    public const string Key = "inTree";
    private const string Ids = "ids", OrEmpty = "orEmpty";

    private static bool IsProperty(string? name) => name is { Length: > 0 and <= 64 } && char.IsAsciiLetter(name[0]) && name.All(char.IsAsciiLetterOrDigit);

    /// <summary>The shape of the operand of <see cref="Key"/> as a definition writes it.</summary>
    public static bool IsShape(JsonNode? operand)
        => operand is JsonObject tree && tree.All(p => p.Key is "entity" or "parent" or "of" or "side" or OrEmpty)
           && IsProperty(EntityJson.Str(tree["entity"])) && IsProperty(EntityJson.Str(tree["parent"])) && tree["of"] is JsonValue
           && (tree["side"] is null || EntityJson.Str(tree["side"]) is "up" or "down")
           && (tree[OrEmpty] is null || tree[OrEmpty] is JsonValue flag && flag.TryGetValue<bool>(out _));

    /// <summary>Whether a where has an entry of this part at its top level.</summary>
    public static bool Has(JsonObject where) => where.Any(w => w.Value is JsonObject o && o.ContainsKey(Key));

    /// <summary>The node and its ancestors (<paramref name="down"/> false) or its descendants (true) in a tree given as id to parent; a loop in the data ends the walk.</summary>
    public static IReadOnlyList<int> Walk(IReadOnlyDictionary<int, int?> parents, int node, bool down)
    {
        var found = new HashSet<int>();
        if (!down)
        {
            int? current = node;
            while (current is { } id && found.Add(id)) current = parents.GetValueOrDefault(id);
            return found.Order().ToList();
        }
        var children = parents.Where(p => p.Value is not null).ToLookup(p => p.Value!.Value, p => p.Key);
        var open = new Stack<int>();
        open.Push(node);
        while (open.Count > 0)
        {
            var id = open.Pop();
            if (!found.Add(id)) continue;
            foreach (var child in children[id]) open.Push(child);
        }
        return found.Order().ToList();
    }

    /// <summary>The where with each entry of this part resolved to its ids (or left out, when its optional parameter has no value).</summary>
    public static async Task<JsonObject> ResolveAsync(IServiceProvider services, JsonObject where, Func<string, string?>? parameter, CancellationToken ct)
    {
        var resolved = new JsonObject();
        foreach (var (name, value) in where)
        {
            if (value is not JsonObject { Count: 1 } entry || entry[Key] is not JsonObject tree || tree[Ids] is not null) { resolved[name] = value?.DeepClone(); continue; }
            var orEmpty = tree[OrEmpty] is JsonValue flag && flag.TryGetValue<bool>(out var keepEmpty) && keepEmpty;
            JsonObject Answer(IEnumerable<int> ids, bool empty) => new() { [Key] = new JsonObject { [Ids] = new JsonArray(ids.Select(i => (JsonNode)JsonValue.Create(i)).ToArray()), [OrEmpty] = empty } };
            var of = EntityJson.Str(tree["of"]) ?? tree["of"]?.ToJsonString();
            if (of is not null && of.StartsWith(EntityFilters.ParamPrefix, StringComparison.Ordinal))
            {
                var asked = of[EntityFilters.ParamPrefix.Length..];
                var optional = asked.EndsWith('?');
                of = parameter?.Invoke(asked.TrimEnd('?'))?.Trim();
                if (string.IsNullOrEmpty(of))
                {
                    if (!optional) resolved[name] = Answer([], false);
                    continue;
                }
            }
            if (!int.TryParse(of, NumberStyles.None, CultureInfo.InvariantCulture, out var node) || !IsShape(tree)
                || RecordWhere.EntityKeyTable(EntityJson.Str(tree["entity"])!) is not { } table || !table.Columns.TryGetValue(EntityJson.Str(tree["parent"])!, out var parentColumn))
            {
                resolved[name] = Answer([], false);
                continue;
            }
            var parents = new Dictionary<int, int?>();
            foreach (var row in await RecordDb.RowsAsync(services.GetRequiredService<PEMSDbContext>(), $"SELECT {table.Key} AS [k], {parentColumn} AS [p] FROM {table.Table};", [], ["k", "p"], ct))
                if (RecordLookups.Id(row["k"]) is { } id) parents[id] = RecordLookups.Id(row["p"]);
            resolved[name] = Answer(Walk(parents, node, EntityJson.Str(tree["side"]) == "down"), orEmpty);
        }
        return resolved;
    }

    /// <summary>The condition of a resolved entry on <paramref name="column"/>; "1 = 0" for an entry that was not resolved.</summary>
    public static string Sql(string column, JsonObject tree)
    {
        if (tree[Ids] is not JsonArray list) return "1 = 0";
        var ids = list.Select(i => i is JsonValue v && v.TryGetValue<int>(out var id) ? id : (int?)null).OfType<int>().ToList();
        var orEmpty = tree[OrEmpty] is JsonValue flag && flag.TryGetValue<bool>(out var keepEmpty) && keepEmpty;
        var among = ids.Count == 0 ? null : $"{column} IN ({string.Join(", ", ids.Select(i => i.ToString(CultureInfo.InvariantCulture)))})";
        return (among, orEmpty) switch
        {
            (null, false) => "1 = 0",
            (null, true) => $"{column} IS NULL",
            (_, false) => among!,
            _ => $"({column} IS NULL OR {among})",
        };
    }
}
