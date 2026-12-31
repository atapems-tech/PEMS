using System.Text.Json.Nodes;

namespace PEMS.UI.Abstractions;

/// <summary>JSON Pointer (RFC 6901) helpers: segments, escaping, parent, append and resolution over a <see cref="JsonNode"/>.</summary>
public static class JsonPointer
{
    public static string Escape(string segment) => segment.Replace("~", "~0").Replace("/", "~1");
    public static string Unescape(string segment) => segment.Replace("~1", "/").Replace("~0", "~");

    public static IReadOnlyList<string> Segments(string? pointer)
        => string.IsNullOrEmpty(pointer) || pointer == "/" ? Array.Empty<string>() : pointer.TrimStart('/').Split('/').Select(Unescape).ToList();

    public static string Of(IEnumerable<string> segments)
    {
        var text = string.Concat(segments.Select(s => "/" + Escape(s)));
        return text.Length == 0 ? "/" : text;
    }

    public static string Append(string? pointer, string segment) => Of(Segments(pointer).Append(segment));

    /// <summary>The pointer one level up; the root's parent is the root.</summary>
    public static string Parent(string? pointer)
    {
        var s = Segments(pointer);
        return s.Count == 0 ? "/" : Of(s.Take(s.Count - 1));
    }

    /// <summary>The node at the pointer, or null when a segment does not exist (a JSON null value also answers null).</summary>
    public static JsonNode? Resolve(JsonNode? root, string? pointer) => Resolve(root, Segments(pointer));

    public static JsonNode? Resolve(JsonNode? root, IReadOnlyList<string> segments)
    {
        var node = root;
        foreach (var segment in segments)
            node = node switch
            {
                JsonObject o => o[segment],
                JsonArray a when int.TryParse(segment, out var i) && i >= 0 && i < a.Count => a[i],
                _ => null
            };
        return node;
    }
}
