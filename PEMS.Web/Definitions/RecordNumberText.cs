using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1087: numbers of a record binding as a person reads them: <c>"record": { "source": "/d/totals", "first": true, "map": { "value": "cost" }, "numbers": { "value": 1 } }</c> shows the mapped
/// input <c>value</c> with grouped thousands and at most that many decimals (0 to 6; the last ones are kept: 1 gives 12,340.0). A value that is no number stays as it is, an empty one empty.
/// </summary>
public static class RecordNumberText
{
    public const string Key = "numbers";

    /// <summary>The definition check: each entry names an input of <c>map</c> and gives its decimals.</summary>
    public static void Check(JsonNode? node, JsonNode? map, string at, List<DefinitionFieldError> errors)
    {
        if (node is null) return;
        if (node is not JsonObject { Count: > 0 } numbers || numbers.Any(n => (map as JsonObject)?.ContainsKey(n.Key) != true || n.Value is not JsonValue v || !v.TryGetValue<int>(out var decimals) || decimals is < 0 or > 6))
            errors.Add(new(at + "/" + Key, "wrong-type", "Def_Err_Type", "numbers is an object: an input of map to its number of decimals (0 to 6)."));
    }

    /// <summary>The record with the columns behind the named inputs written as numbers. The record is the one just read, so it is changed in place.</summary>
    public static JsonObject Apply(JsonObject row, JsonObject binding)
    {
        foreach (var (input, decimals) in binding[Key] as JsonObject ?? [])
            if (EntityJson.Str((binding["map"] as JsonObject)?[input]) is { } column && row.ContainsKey(column))
                row[column] = Text(EntityJson.Str(row[column]), decimals!.GetValue<int>());
        return row;
    }

    /// <summary>The number of the text with grouped thousands; the text itself when it is no number.</summary>
    public static string? Text(string? value, int decimals)
        => decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number.ToString("N" + decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture) : value;
}
