using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;

namespace PEMS.Web.Definitions;

// A where part that keeps the rows whose field holds a value of another model's rows: "contract": { "inRows": { "model": "shop.order", "take": "contract",
// "where": { "customer.region": "param:region?", "is-active": true } } } is. The inner where is the whole where grammar over the other model.
public static class RecordRowsIn
{
    public const string Key = "inRows";
    public const int MaxDepth = 4;
    private const string Slot = "slot", Take = "take", Model = "model", Where = "where";
    private static readonly CatalogInputs Inputs = CatalogInputs.Of("where.inRows");

    /// <summary>One resolved entry: the filter over the other model, its prepared where, the compared field, and whether a required parameter was missing (then
    /// no row).</summary>
    internal sealed record Rows(RecordFilter Filter, RecordModel Type, JsonObject? Where, string Take, bool None);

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

    /// <summary>The where with each entry of this part looked up: its model, and its own where prepared by the same rules with the same request
    /// (<paramref name="parameter"/>).</summary>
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
        var registry = services.GetRequiredService<RecordModelRegistry>();
        if (registry.IsOff(key)) return new JsonObject { [Slot] = -1 };   // no slot: the entry keeps no row
        var type = await registry.GetAsync(key, ct)
            ?? throw new GridQueryException($"'{key}' of {Key} is not a published model.");
        var take = Str(rows[Take]) ?? "id";
        if (RecordFields.Of(type, take) is null) throw new GridQueryException($"'{take}' is not a field of {type.Key}.");
        var inner = filter.Branch(type);
        var prepared = await RecordWhere.PrepareAsync(services, inner, type, rows[Where]?.DeepClone() as JsonObject, parameter, ct);
        filter.RowsIn.Add(new Rows(inner, type, prepared, take, None: rows[Where] is not null && prepared is null));
        return new JsonObject { [Slot] = filter.RowsIn.Count - 1 };
    }

    /// <summary>Adds the condition of an entry of this part; false for any other entry.</summary>
    internal static bool Add(RecordFilter filter, RecordModel type, string name, JsonNode? value, string? userName)
    {
        if (value is not JsonObject { Count: 1 } entry || !entry.ContainsKey(Key)) return false;
        if (RecordFields.Of(type, name) is null) throw new GridQueryException($"'{name}' is not a field of {type.Key}.");
        if (WholeNumber((entry[Key] as JsonObject)?[Slot]) is not { } at || at < 0 || at >= filter.RowsIn.Count)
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
