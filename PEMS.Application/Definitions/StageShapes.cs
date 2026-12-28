using System.Text.Json.Nodes;
using Lines = PEMS.Application.Definitions.ModelFieldLines;

namespace PEMS.Application.Definitions;

/// <summary>The short forms of a stage of a rows-pipeline, written out when the definition is read: a list of names in place of an object whose names only
/// repeat each other, and a model a stage reads without its fields. tools/unify/stage_shapes.py holds the same rules.</summary>
public static class StageShapes
{
    private const string Columns = "columns", Fields = "fields", Measures = "measures", First = "first", Match = "match", Select = "select";

    public static void WriteOut(JsonObject stage)
    {
        if (Names(stage[Select]) is { } shown) stage[Select] = shown;
        if ((stage["join"] ?? stage["union"]) is JsonObject other)
        {
            if (Names(other[Columns]) is { } taken) other[Columns] = taken;
            if (other["read"] is JsonObject read && !read.ContainsKey(Fields) && other[Columns] is JsonObject asked)
                read[Fields] = Asked(read, asked, other[Match] as JsonObject);
        }
        if (stage["group"] is JsonObject group && Names(group[First]) is { } same)
        {
            group.Remove(First);
            var measures = group[Measures] as JsonObject ?? [];
            foreach (var (name, column) in same)
                if (!measures.ContainsKey(name)) measures[name] = new JsonObject { ["calc"] = First, ["of"] = column?.DeepClone() };
            if (measures.Parent is null) group[Measures] = measures;
        }
    }

    private static JsonObject? Names(JsonNode? written) => written is JsonArray names ? Lines.NameList(names, n => n) : null;

    // id, and the fields the stage takes or matches by; not a column the read adds itself, and a second name (as) stands for its field; in
    // one order, as the store keeps the names of an object in its own
    private static JsonArray Asked(JsonObject read, JsonObject columns, JsonObject? match)
    {
        var added = read.Where(p => p.Key != Fields).Select(p => p.Value).OfType<JsonArray>().SelectMany(a => a).OfType<JsonObject>()
            .Select(a => Word(a["name"])).ToHashSet(StringComparer.Ordinal);
        var second = read["as"] as JsonObject;
        var names = columns.Concat(match ?? []).Select(p => Word(p.Value)).OfType<string>().Select(n => Word(second?[n]) ?? n).Where(n => !added.Contains(n));
        return new(names.Order(StringComparer.Ordinal).Prepend("id").Distinct(StringComparer.Ordinal).Select(n => (JsonNode?)n).ToArray());
    }
}
