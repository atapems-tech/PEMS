using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>
/// An edit reads and answers a definition written out in full; the container keeps it as it was written. What the edit does not change stays as it stands
/// there: a shared piece (<c>use</c>), a named expression (<c>let</c>) and every part that is written short. What it changes is written out where it stands.
/// </summary>
public static class KeptShort
{
    // what a line of a list is known by
    private static readonly string[] Names = ["slug", "key", "name", "id", "field"];

    /// <summary>What to store for <paramref name="after"/>.</summary>
    /// <param name="written">The value as the container has it now.</param>
    /// <param name="before">The same value in full, as the edit got it.</param>
    /// <param name="after">The value the edit answers.</param>
    public static JsonNode? Of(JsonNode? written, JsonNode? before, JsonNode? after)
    {
        if (written is null) return after?.DeepClone();
        if (JsonNode.DeepEquals(before, after)) return written.DeepClone();
        JsonNode? kept = (written, before, after) switch
        {
            (JsonObject w, JsonObject b, JsonObject a) => Object(w, b, a),
            (JsonArray w, JsonArray b, JsonArray a) => List(w, b, a),
            _ => null,
        };
        return kept ?? after?.DeepClone();
    }

    // null: it cannot stay short, a property is not one of the full form, or one that is only in the full form was taken away
    private static JsonObject? Object(JsonObject written, JsonObject before, JsonObject after)
    {
        if (written.Any(p => p.Key != SharedPieces.Let && !before.ContainsKey(p.Key))) return null;
        if (before.Any(p => !written.ContainsKey(p.Key) && !after.ContainsKey(p.Key))) return null;
        var kept = new JsonObject();
        foreach (var (name, value) in written)
            if (name == SharedPieces.Let) kept[name] = value?.DeepClone();
            else if (after.ContainsKey(name)) kept[name] = Of(value, before[name], after[name]);
        foreach (var (name, value) in after)
            if (!written.ContainsKey(name) && !(before.ContainsKey(name) && JsonNode.DeepEquals(before[name], value))) kept[name] = value?.DeepClone();
        SharedPieces.DropUnusedNames(kept);
        return kept;
    }

    // null: a piece of the list stands for more than one line, so its lines cannot be told apart
    private static JsonArray? List(JsonArray written, JsonArray before, JsonArray after)
    {
        if (written.Count != before.Count || written.Zip(before).Any(p => NameOf(p.First) is { } name && name != NameOf(p.Second))) return null;
        var taken = new HashSet<int>();
        return new JsonArray(after.Select((line, i) => Place(line, i) is { } at && taken.Add(at)
            ? Of(written[at], before[at], line) : line?.DeepClone()).ToArray());

        int? Place(JsonNode? line, int i)
        {
            var name = NameOf(line);
            for (var at = 0; at < before.Count; at++)
                if (!taken.Contains(at) && (name is null ? JsonNode.DeepEquals(before[at], line) : NameOf(before[at]) == name)) return at;
            return name is null && before.Count == after.Count ? i : null;
        }
    }

    private static string? NameOf(JsonNode? line)
        => line is JsonObject o ? Names.Select(n => Str(o[n]) is { } value ? n + ":" + value : null).FirstOrDefault(n => n is not null) : Str(line);
}
