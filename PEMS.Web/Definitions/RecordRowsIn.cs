using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;

namespace PEMS.Web.Definitions;

// a where part that keeps the rows whose field holds a value of another model's rows:
//   "contract": { "inRows": { "model": "shop.order", "take": "contract", "where": { "customer.region": "param:region?", "is-active": true } } }
// is: contract IN (SELECT contract FROM the orders the inner where keeps). "take" is the field of the other model that is compared (its id when left out). The
// inner where is the whole where grammar over the other model: paths through a lookup, request parameters, "$or", "exists" and an "inRows" of its own (at most
// 4 deep), so a figure may follow a chain of records (the invoices of the contracts of the orders of one region). It stands wherever a field condition stands:
// at the top level, on a path, inside "$or" and in the where of a measure. As a path does, it filters and shows nothing of the other model, so the rows of that
// model are not held against the reader's row access; the rows that are read still are. The other model is looked up in RecordWhere.PrepareAsync. A where that
// was not prepared, an unknown model or an unknown field keeps no row or is refused: the part never widens a read.
public static class RecordRowsIn
{
    public const string Key = "inRows";
    public const int MaxDepth = 4;
    private const string Slot = "slot", Take = "take", Model = "model", Where = "where";
    private static readonly CatalogInputs Inputs = CatalogInputs.Of("where.inRows");

    /// <summary>One resolved entry: the filter over the other model, its prepared where, the compared field, and whether a required parameter was missing (then
    /// no row).</summary>
    internal sealed record Rows(RecordFilter Filter, RecordType Type, JsonObject? Where, string Take, bool None);

    /// <summary>The shape of the operand of <see cref="Key"/> as a definition writes it.</summary>
    public static bool IsShape(JsonNode? operand) => IsShape(operand, 1);

    private static bool IsShape(JsonNode? operand, int depth)
        => depth <= MaxDepth && operand is JsonObject rows && rows.All(p => Inputs.Contains(p.Key)) && IsModelName(rows[Model])
           && (rows[Take] is null || RecordSql.IsName(Str(rows[Take])))
           && (rows[Where] is null || RecordWhere.IsWhere(rows[Where], requireEntry: true) && Nested(rows[Where]).All(n => IsShape(n, depth + 1)));

    // the operands of this part directly inside a where: of its entries and of the entries of its groups, not of an operand found on the way
    private static IEnumerable<JsonNode?> Nested(JsonNode? node)
    {
        if (node is JsonArray list) foreach (var item in list) foreach (var found in Nested(item)) yield return found;
        if (node is not JsonObject entries) yield break;
        foreach (var (name, value) in entries)
        {
            if (name == Key) yield return value;
            else foreach (var found in Nested(value)) yield return found;
        }
    }

    /// <summary>
    /// The where with each entry of this part looked up: its model, and its own where prepared by the same rules with the same request
    /// (<paramref name="parameter"/>). The result is kept on
    /// <paramref name="filter"/> and the entry leaves the where as its place there. Before the parameters are bound, since the inner where binds its own.
    /// </summary>
    internal static async Task<JsonObject> ResolveAsync(IServiceProvider services, RecordFilter filter, JsonObject where, Func<string, string?>? parameter,
        CancellationToken ct)
        => !Nested(where).Any() ? where : (JsonObject)(await WalkAsync(services, filter, where, parameter, ct))!;

    private static async Task<JsonNode?> WalkAsync(IServiceProvider services, RecordFilter filter, JsonNode? node, Func<string, string?>? parameter,
        CancellationToken ct)
    {
        if (node is JsonArray list)
        {
            var items = new JsonArray();
            foreach (var item in list) items.Add(await WalkAsync(services, filter, item, parameter, ct));
            return items;
        }
        if (node is not JsonObject entries) return node?.DeepClone();
        var walked = new JsonObject();
        foreach (var (name, value) in entries)
            walked[name] = name == Key && value is JsonObject rows ? await PlaceAsync(services, filter, rows, parameter, ct)
                : await WalkAsync(services, filter, value, parameter, ct);
        return walked;
    }

    private static async Task<JsonNode> PlaceAsync(IServiceProvider services, RecordFilter filter, JsonObject rows, Func<string, string?>? parameter,
        CancellationToken ct)
    {
        var key = Str(rows[Model]) ?? "";
        var type = await services.GetRequiredService<RecordTypeRegistry>().GetAsync(key, ct)
            ?? throw new GridQueryException($"'{key}' of {Key} is not a published model.");
        var take = Str(rows[Take]) ?? "id";
        if (RecordFields.Of(type, take) is null) throw new GridQueryException($"'{take}' is not a field of {type.Key}.");
        var inner = filter.Branch(type);
        var prepared = await RecordWhere.PrepareAsync(services, inner, type, rows[Where]?.DeepClone() as JsonObject, parameter, ct);
        filter.RowsIn.Add(new Rows(inner, type, prepared, take, None: rows[Where] is not null && prepared is null));
        return new JsonObject { [Slot] = filter.RowsIn.Count - 1 };
    }

    /// <summary>Adds the condition of an entry of this part; false for any other entry. An entry that was not looked up keeps no row.</summary>
    internal static bool Add(RecordFilter filter, RecordType type, string name, JsonNode? value, string? userName)
    {
        if (value is not JsonObject { Count: 1 } entry || !entry.ContainsKey(Key)) return false;
        if (RecordFields.Of(type, name) is null) throw new GridQueryException($"'{name}' is not a field of {type.Key}.");
        if ((entry[Key] as JsonObject)?[Slot] is not JsonValue slot || !slot.TryGetValue<int>(out var at) || at < 0 || at >= filter.RowsIn.Count)
            { filter.Add("1 = 0"); return true; }
        var rows = filter.RowsIn[at];
        if (rows.None) { filter.Add("1 = 0"); return true; }
        var inner = rows.Filter.Branch();   // the conditions are written each time the entry is read, over the parameters of the whole read
        inner.Fixed(rows.Where, userName);
        var taken = rows.Take == "id" ? RecordSql.Column(rows.Type, "id") : RecordSql.Column(rows.Type, rows.Take);
        filter.Add($"{RecordSql.Column(type, name)} IN (SELECT {taken} FROM {RecordSql.Quoted(rows.Type.Key)} "
            + $"WHERE {taken} IS NOT NULL AND {inner.Condition})");
        return true;
    }
}
