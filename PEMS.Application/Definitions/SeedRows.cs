using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>Starting rows as a table: <c>columns</c> of a list names the values once and a row is the list of its values, <c>{ "columns": ["key", "name",
/// "links.classes"], "rows": [ ["PUMP", "Pump", ["ROTATING"]] ] }</c>. Written out before a container is read. A null gives no value.</summary>
public static class SeedRows
{
    private const string Seed = "seed", Columns = "columns", Rows = "rows", Key = "key", Values = "values";
    private static readonly string[] Parts = ["links", "fill"];   // links.x and fill.x go beside the values

    /// <summary>The sections of a container with every starting row an object; <paramref name="payload"/> itself when they are so already.</summary>
    public static JsonObject Whole(JsonObject payload)
    {
        if (!Lists(payload).Any(l => l[Columns] is JsonArray)) return payload;
        var whole = (JsonObject)payload.DeepClone();
        foreach (var list in Lists(whole).Where(l => l[Columns] is JsonArray).ToList()) WriteOut(list);
        return whole;
    }

    private static IEnumerable<JsonObject> Lists(JsonObject payload)
        => (payload[Seed] as JsonObject ?? []).Select(entry => entry.Value as JsonObject).OfType<JsonObject>()
            .Select(entry => entry["payload"] as JsonObject ?? entry)
            .SelectMany(held => held["lists"] is JsonArray lists ? lists.OfType<JsonObject>() : [held]);

    // a row of another length stays the list it is, and the check of the rows refuses it
    private static void WriteOut(JsonObject list)
    {
        var columns = ((JsonArray)list[Columns]!).Select(c => Str(c) ?? "").ToList();
        var keys = KeyNames(list);
        list.Remove(Columns);
        if (list[Rows] is JsonArray rows)
            list[Rows] = new JsonArray(rows.Select(row => row is JsonArray given && given.Count == columns.Count ? RowOf(columns, given, keys)
                : row?.DeepClone()).ToArray());
    }

    private static JsonObject RowOf(IReadOnlyList<string> columns, JsonArray given, IReadOnlyList<string> keys)
    {
        var (row, values) = (new JsonObject { [Key] = null }, new JsonObject());
        for (var i = 0; i < columns.Count; i++)
        {
            if (given[i] is not { } value) continue;
            var part = Parts.FirstOrDefault(p => columns[i].StartsWith(p + ".", StringComparison.Ordinal));
            if (columns[i] == Key) row[Key] = value.DeepClone();
            else if (part is null) values[columns[i]] = value.DeepClone();
            else ((JsonObject)(row[part] ??= new JsonObject()))[columns[i][(part.Length + 1)..]] = value.DeepClone();
        }
        row[Key] ??= string.Join('.', keys.Select(k => values[k]?.ToString()));
        row[Values] = values;
        return row;
    }

    // what tells a row from another is its key when no column says it
    private static List<string> KeyNames(JsonObject list)
    {
        if ((list["table"] as JsonObject)?["matchBy"] is JsonArray several) return several.Select(Str).OfType<string>().ToList();
        return Str(list["keyField"]) is { } field ? [field] : (list["addMissing"] as JsonArray ?? []).Select(Str).OfType<string>().Take(1).ToList();
    }
}
