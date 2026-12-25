using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>
/// SCRUM-1313: an old key keeps answering after its definition was converted: a record type converted to a model is the published model whose <c>legacy.recordType</c> is the old key
/// (SCRUM-1270). Read through the store (its cached list of the kind), so a publish is seen as soon as the store sees it. The old key itself always wins: this is asked only when the old
/// kind has no published definition of that key.
/// </summary>
public static class ConvertedKeys
{
    /// <summary>The published model converted from the record type <paramref name="oldKey"/>, or null.</summary>
    public static async Task<PublishedDefinition?> ModelOfRecordTypeAsync(IDefinitionStore store, string? oldKey, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(oldKey)) return null;
        var needle = "\"" + oldKey + "\"";
        foreach (var definition in await store.ListPublishedAsync(SlugKinds.Model, "core", ct))
        {
            // a cheap look first: the payload names the old key somewhere, or it cannot be the one
            if (definition.Key == oldKey || !definition.PayloadJson.Contains(needle, StringComparison.Ordinal)) continue;
            JsonNode? root;
            try { root = JsonNode.Parse(definition.PayloadJson); }
            catch (System.Text.Json.JsonException) { continue; }
            if (root is JsonObject o && o["legacy"] is JsonObject legacy && legacy["recordType"] is JsonValue v && v.TryGetValue<string>(out var named) && named == oldKey) return definition;
        }
        return null;
    }
}
