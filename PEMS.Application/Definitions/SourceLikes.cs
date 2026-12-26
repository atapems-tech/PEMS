using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>
/// SCRUM-1446: a source that is like another source of the same container. <c>"like": "letter-head"</c> takes every property of the source <c>letter-head</c> that this one does not write
/// itself; null leaves one out. The key, title, description and version are never taken. What it writes replaces the whole property, so a filter always reads as it is. The other source is
/// written short (no <c>payload</c>) and is not like a third one. tools/unify/source_likes.py holds the same rules.
/// </summary>
public static class SourceLikes
{
    public const string Like = "like";

    // what a source says of itself, never taken from another
    private static readonly string[] Named = ["key", "title", "description", "version"];

    /// <summary>The source with what it takes from the one it is like; <paramref name="written"/> itself when it is like none.</summary>
    public static JsonObject Whole(JsonObject written, JsonObject container)
    {
        if (!written.ContainsKey(Like)) return written;
        if (Other(written, container) is not { } other) throw new FormatException($"like: '{written[Like]}' is no source written here, or is like another one itself.");
        return Taking(written, other, Named);
    }

    /// <summary>A copy of <paramref name="written"/> with every property of <paramref name="other"/> it does not write itself, but for those each one says of itself.</summary>
    public static JsonObject Taking(JsonObject written, JsonObject other, string[] named)
    {
        var taken = other.Where(p => !named.Contains(p.Key) && !written.ContainsKey(p.Key));
        var said = written.Where(p => p.Key != Like && (p.Value is not null || named.Contains(p.Key)));   // a description of null says there is none
        return new JsonObject(taken.Concat(said).Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone())));
    }

    /// <summary>
    /// The container with every source written out: a copy when one is like another, else <paramref name="container"/> itself. A customer's change to one source, or the product's, then
    /// stays with that source (<see cref="DefinitionMembers"/>).
    /// </summary>
    public static JsonObject WrittenOut(JsonObject container)
    {
        if (!ModelSections.WrittenSources(container).Any(s => s.Written.ContainsKey(Like))) return container;
        var copy = (JsonObject)container.DeepClone();
        WriteOut(copy, (_, _) => true);
        return copy;
    }

    /// <summary>Before a designer changes <paramref name="source"/> of <paramref name="container"/>: the source, and every one that is like it, say all of themselves.</summary>
    public static void WriteOut(JsonObject container, JsonObject source) => WriteOut(container, (written, other) => written == source || other == source);

    private static void WriteOut(JsonObject container, Func<JsonObject, JsonObject, bool> chosen)
    {
        var likes = ModelSections.WrittenSources(container).Where(s => s.Written.ContainsKey(Like)).Select(s => s.Written).ToList();
        foreach (var written in likes)
        {
            if (Other(written, container) is not { } other || !chosen(written, other)) continue;
            var whole = Whole(written, container).ToList();
            written.Clear();
            foreach (var (name, value) in whole) written[name] = value?.DeepClone();
        }
    }

    private static JsonObject? Other(JsonObject written, JsonObject container)
        => ModelFieldLines.Str(written[Like]) is { } key && ModelSections.WrittenSources(container).FirstOrDefault(s => s.Key == key).Written is { } other && !other.ContainsKey(Like) ? other : null;
}
