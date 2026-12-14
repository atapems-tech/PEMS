using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>
/// SCRUM-1313: an old key keeps answering after its definition was converted. A record type converted to a model is the published model whose <c>legacy.recordType</c> is the old key
/// (SCRUM-1270); an old workflow cut over to a model flow is the published flow whose <c>legacy.workflow</c> is the old key (SCRUM-1303). Read through the store (its cached list of the kind),
/// so a publish is seen as soon as the store sees it. The old key itself always wins: these are asked only when the old kind has no published definition of that key.
/// </summary>
public static class ConvertedKeys
{
    /// <summary>The published model converted from the record type <paramref name="oldKey"/>, or null.</summary>
    public static Task<PublishedDefinition?> ModelOfRecordTypeAsync(IDefinitionStore store, string? oldKey, CancellationToken ct = default)
        => ByLegacyAsync(store, SlugKinds.Model, "recordType", oldKey, ct);

    /// <summary>The published model flow cut over from the old workflow <paramref name="oldKey"/>, or null (an old workflow document names no legacy, so it is never the answer).</summary>
    public static Task<PublishedDefinition?> FlowOfWorkflowAsync(IDefinitionStore store, string? oldKey, CancellationToken ct = default)
        => ByLegacyAsync(store, SlugKinds.Workflow, "workflow", oldKey, ct);

    private static async Task<PublishedDefinition?> ByLegacyAsync(IDefinitionStore store, string kind, string property, string? oldKey, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(oldKey)) return null;
        var needle = "\"" + oldKey + "\"";
        foreach (var definition in await store.ListPublishedAsync(kind, "core", ct))
        {
            // a cheap look first: the payload names the old key somewhere, or it cannot be the one
            if (definition.Key == oldKey || !definition.PayloadJson.Contains(needle, StringComparison.Ordinal)) continue;
            JsonNode? root;
            try { root = JsonNode.Parse(definition.PayloadJson); }
            catch (System.Text.Json.JsonException) { continue; }
            if (root is JsonObject o && o["legacy"] is JsonObject legacy && legacy[property] is JsonValue v && v.TryGetValue<string>(out var named) && named == oldKey) return definition;
        }
        return null;
    }
}
