using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>
/// SCRUM-1446: a part that is like another part of the same page. <c>"like": "documents"</c> takes every property of the part with the id <c>documents</c> that this one does not write
/// itself; null leaves one out (<see cref="SourceLikes"/> says the same of a source). The id, the title and the tab are never taken. The other part is not like a third one.
/// tools/unify/part_shapes.py holds the same rule.
/// </summary>
public static class PartLikes
{
    private static readonly string[] Named = ["id", "title", "tab"];

    /// <summary>The regions of a page with what each part takes from the one it is like: a copy, or <paramref name="regions"/> itself when no part is like another.</summary>
    public static JsonNode? Whole(JsonNode? regions)
    {
        if (!PartsOf(regions).Any(p => p.ContainsKey(SourceLikes.Like))) return regions;
        var others = PartsOf(regions).Where(p => !p.ContainsKey(SourceLikes.Like)).ToList();
        var whole = regions!.DeepClone();
        foreach (var written in PartsOf(whole).Where(p => p.ContainsKey(SourceLikes.Like)).ToList())
        {
            var like = ModelFieldLines.Str(written[SourceLikes.Like]);
            var other = others.FirstOrDefault(p => like is not null && ModelFieldLines.Str(p["id"]) == like)
                ?? throw new FormatException($"like: '{written[SourceLikes.Like]}' is no part of this page, or is like another one itself.");
            var parts = (JsonArray)written.Parent!;
            parts[parts.IndexOf(written)] = SourceLikes.Taking(written, other, Named);
        }
        return whole;
    }

    private static IEnumerable<JsonObject> PartsOf(JsonNode? regions)
        => (regions as JsonObject ?? new JsonObject()).Select(r => r.Value).OfType<JsonArray>().SelectMany(parts => parts).OfType<JsonObject>();
}
