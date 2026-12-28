using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>What <c>legacy</c> of a flow, the approvals that began before the engine took them over, leaves out: its old workflow and its rows were called
/// <c>shop-order</c> for <c>shop.order</c>, and a stage in a list like its status. Pure; tools/unify/adopted_columns.py holds the same rules.</summary>
public static class LegacyShapes
{
    private const string RecordType = "recordType", Workflow = "workflow", Stages = "stages";

    // a flow that names one of these had no record type
    private static readonly string[] OfTable = ["entity", "objectTypes"];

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
