using System.Text.Json.Nodes;
using Lines = PEMS.Application.Definitions.ModelFieldLines;

namespace PEMS.Application.Definitions;

/// <summary>The short way to write the row sets of a source or a step (<c>sets</c>), written out before a container is read. A list stands for names that say
/// the same twice.</summary>
public static class SetShapes
{
    private const string Sets = "sets", Fields = "fields", Model = "model", Join = "join", On = "on", By = "by", Set = "set", Codes = "codes";
    private const string List = "list", Code = "code", When = "when", Group = "group", Measures = "measures", Fn = "fn", Expr = "expr", Row = "row.";

    public static bool Any(JsonNode? node) => node switch
    {
        JsonObject parts => parts[Sets] is JsonObject || parts.Any(p => Any(p.Value)),
        JsonArray list => list.Any(Any),
        _ => false,
    };

    /// <summary>Writes out every row set in <paramref name="node"/>.</summary>
    public static void WriteOut(JsonNode? node)
    {
        if (node is JsonArray list) foreach (var item in list) WriteOut(item);
        if (node is not JsonObject parts) return;
        foreach (var (name, part) in parts)
        {
            WriteOut(part);
            if (name == Sets) foreach (var set in (part as JsonObject ?? []).Select(s => s.Value).OfType<JsonObject>().ToList()) WriteSet(set);
        }
    }

    private static void WriteSet(JsonObject set)
    {
        var ofModel = Word(set[Model]) is not null;
        if (set[Fields] is JsonArray fields && Lines.NameList(fields, n => ofModel ? Lines.SlugOf(n) : n) is { } read) set[Fields] = read;
        foreach (var join in (set[Join] as JsonObject ?? []).Select(j => j.Value).OfType<JsonObject>().ToList())
            if (join[On] is JsonArray on && Lines.NameList(on, n => Row + n) is { } columns) join[On] = columns;
        // { "order": "orders" }: the values of order are those of the column id of the set orders
        if (set[By] is JsonObject { Count: 1 } by && by.First() is { Key: not Set, Value: JsonValue other }
            && Word(other)?.Split('.') is { Length: <= 2 } place)
            set[By] = new JsonObject { ["field"] = by.First().Key, [Set] = place[0], ["column"] = place.Length > 1 ? place[1] : "id" };
        foreach (var (name, codes) in (set[Codes] as JsonObject ?? []).ToList())
            if (codes is JsonArray listed) set[Codes]![name] = new JsonArray(listed.SelectMany(CodesOf).ToArray());
        if ((set[Group] as JsonObject)?[Measures] is JsonObject measures)
            foreach (var (name, measure) in measures.ToList()) measures[name] = MeasureOf(name, measure);
    }

    // a text lists the codes of its value, an object without code or list holds a condition by code
    private static IEnumerable<JsonNode?> CodesOf(JsonNode? entry) => entry switch
    {
        JsonObject o when !o.ContainsKey(Code) && !o.ContainsKey(List) => o.Select(c => (JsonNode?)new JsonObject { [Code] = c.Key,
            [When] = c.Value?.DeepClone() }),
        _ when Word(entry) is { } list => [new JsonObject { [List] = list }],
        _ => [entry?.DeepClone()],
    };

    // a word is that function of the column of the same name
    private static JsonNode? MeasureOf(string name, JsonNode? measure)
    {
        var said = measure as JsonObject ?? (Word(measure) is { } fn ? new JsonObject { [Fn] = fn } : null);
        return said is null ? measure?.DeepClone()
            : Lines.Over(new JsonObject { [Expr] = Word(said[Fn]) == "count" ? "1" : Row + name }, said);
    }
}
