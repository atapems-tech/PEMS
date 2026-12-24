using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (ERP round 1): a where part over a tree whose rows name their parent (a self-parent table of the catalog):
//   "owner-class": { "inTree": { "entity": "Name", "parent": "ParentProperty", "of": "param:classId?", "side": "up", "orEmpty": true } }
// keeps the rows whose field holds the node "of" or one of its ancestors ("side": "up", the default) or one of its descendants ("down"). "orEmpty": the rows with an empty field stay too
// (a row that belongs to no node belongs to every node). "of" is an id or a request parameter ("param:name", "param:name?" as everywhere in a where: a missing optional one drops the
// condition, a missing required one reads no row). The tree is read once per read (id and parent of every row of the table) in RecordWhere.PrepareAsync and the entry leaves it as the
// list of ids; SCRUM-1350: "of" may also be the field of a row another where finds, so a list is narrowed by the node a related record stands in:
//   "of": { "recordType": "shop.product", "field": "category", "where": { "exists": { "model": "shop.order", "match": { "product": "id" }, "where": { "id": "param:id" } } }, "optional": true }
// (the first such row by id; the value only narrows the list and is shown nowhere, so the row's own access is not asked). No row or an empty field drops the condition with "optional", else
// no row is read. A where that is not prepared (or the entry inside "$or") reads no row: the part never widens a read.
public static class RecordTreeWhere
{
    public const string Key = "inTree";
    private const string Ids = "ids", OrEmpty = "orEmpty";

    private static bool IsProperty(string? name) => name is { Length: > 0 and <= 64 } && char.IsAsciiLetter(name[0]) && name.All(char.IsAsciiLetterOrDigit);

    /// <summary>The shape of the operand of <see cref="Key"/> as a definition writes it.</summary>
    public static bool IsShape(JsonNode? operand)
        => operand is JsonObject tree && tree.All(p => p.Key is "entity" or "parent" or "of" or "side" or OrEmpty)
           && IsProperty(EntityJson.Str(tree["entity"])) && IsProperty(EntityJson.Str(tree["parent"])) && (tree["of"] is JsonValue || IsRowField(tree["of"]))
           && (tree["side"] is null || EntityJson.Str(tree["side"]) is "up" or "down")
           && (tree[OrEmpty] is null || tree[OrEmpty] is JsonValue flag && flag.TryGetValue<bool>(out _));

    /// <summary>The form of <c>of</c> that names the field of a row: a model, one of its fields, the where that finds the row (never a tree again) and optional.</summary>
    private static bool IsRowField(JsonNode? of)
        => of is JsonObject row && row.All(p => p.Key is "recordType" or "field" or "where" or "optional") && RecordSql.IsModelKey(EntityJson.Str(row["recordType"]), out _, out _)
           && RecordSql.IsName(EntityJson.Str(row["field"])) && row["where"] is JsonObject { Count: > 0 } where && !Has(where) && RecordWhere.IsWhere(where, requireEntry: true)
           && (row["optional"] is null || row["optional"] is JsonValue flag && flag.TryGetValue<bool>(out _));

    /// <summary>The value of the field of the row the form names; null when no row holds the where or its field is empty.</summary>
    private static async Task<string?> RowFieldAsync(IServiceProvider services, JsonObject of, Func<string, string?>? parameter, CancellationToken ct)
    {
        if (!IsRowField(of) || await services.GetRequiredService<RecordTypeRegistry>().GetAsync(EntityJson.Str(of["recordType"]), ct) is not { } type) return null;
        var field = EntityJson.Str(of["field"])!;
        if (RecordFields.Of(type, field) is null) return null;
        var parameters = new List<object?>();
        var filter = new RecordFilter(type, parameters);
        filter.Fixed(await RecordWhere.PrepareAsync(services, filter, type, (JsonObject)of["where"]!.DeepClone(), parameter, ct), null);
        var rows = await RecordDb.RowsAsync(services.GetRequiredService<PEMSDbContext>(),
            $"SELECT TOP (1) {RecordSql.Column(type, field)} FROM {RecordSql.Quoted(type.Key)}{filter.Sql} ORDER BY {RecordSql.Sys(type, "id")};", parameters, ["node"], ct);
        return rows.Count == 0 ? null : RecordLookups.Id(rows[0]["node"])?.ToString(CultureInfo.InvariantCulture);
    }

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
            if (tree["of"] is JsonObject rowField)
            {
                var held = await RowFieldAsync(services, rowField, parameter, ct);
                if (held is null)
                {
                    if (!(rowField["optional"] is JsonValue may && may.TryGetValue<bool>(out var optionalRow) && optionalRow)) resolved[name] = Answer([], false);
                    continue;
                }
                tree = (JsonObject)tree.DeepClone();
                tree["of"] = held;
            }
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
