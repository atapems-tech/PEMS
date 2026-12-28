using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>What <c>legacy</c> of a converted model or flow leaves out: its record type was called <c>shop-order</c> for <c>shop.order</c>, a field no line
/// names <c>orderDate</c> for <c>order-date</c>, and a stage in a list like its status. Pure; tools/unify/adopted_columns.py holds the same rules.</summary>
public static class LegacyShapes
{
    private const string RecordType = "recordType", Workflow = "workflow", Columns = "columns", Views = "views", Stages = "stages", Key = "key";

    // a flow that names one of these had no record type
    private static readonly string[] OfTable = ["entity", "objectTypes"];

    /// <summary>The record type a model was converted from; null when it was made as a model.</summary>
    public static string? RecordTypeOf(JsonNode? legacy, string key)
        => On(legacy) ? OldKey(key) : legacy is JsonObject said ? Word(said[RecordType]) ?? OldKey(key) : null;

    /// <summary><c>legacy</c> of the model <paramref name="key"/>, <c>true</c> when only its name changed.</summary>
    public static JsonNode? OfModel(JsonNode? written, JsonNode? fields, string key)
    {
        if (On(written)) written = new JsonObject();
        if (written is not JsonObject legacy || legacy[Columns] is not (null or JsonObject)) return written;
        legacy[RecordType] ??= OldKey(key);
        if (legacy[Views] is JsonArray views)
            legacy[Views] = new JsonArray(views.Select(v => Word(v) is { } view ? new JsonObject { [Key] = view } : v?.DeepClone()).ToArray());
        var columns = legacy[Columns]?.DeepClone() as JsonObject ?? [];
        var known = columns.Select(c => Word(c.Value))
            .Concat((legacy["choices"] as JsonArray ?? []).Select(c => Word((c as JsonObject)?["field"]))).ToHashSet();
        var byName = new ModelFieldLines(new JsonObject { ["fields"] = fields?.DeepClone() });
        foreach (var slug in (fields as JsonArray ?? []).Select(f => Word((f as JsonObject)?["slug"])).OfType<string>())
            // a name the old table never had renames nothing
            if (byName.Filled(slug) is var old && old != slug && !known.Contains(slug)) columns[old] ??= slug;
        if (columns.Count > 0) legacy[Columns] = columns;
        return legacy;
    }

    /// <summary><c>legacy</c> of the flow of the model <paramref name="key"/>.</summary>
    public static JsonNode? OfFlow(JsonNode? written, string key)
    {
        if (written is not JsonObject legacy) return written;
        if (legacy[Stages] is JsonArray same)
            legacy[Stages] = new JsonObject(same.Select(Word).OfType<string>().Distinct(StringComparer.Ordinal)
                .Select(stage => KeyValuePair.Create(stage, (JsonNode?)stage)));
        if (!legacy.ContainsKey(Stages) || OfTable.Any(legacy.ContainsKey)) return legacy;
        legacy[RecordType] ??= OldKey(key);
        legacy[Workflow] ??= OldKey(key);
        return legacy;
    }

    private static string OldKey(string key) => key.Replace('.', '-');
}
