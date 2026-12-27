global using static PEMS.Application.Definitions.JsonText;

using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>The text a node of a definition holds.</summary>
public static class JsonText
{
    /// <summary>The text of the node; null for a missing node or another kind of value.</summary>
    public static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var text) ? text : null;

    /// <summary>The text of the node when it says something; null for an empty one too.</summary>
    public static string? Word(JsonNode? node) => Str(node) is { } text && !string.IsNullOrWhiteSpace(text) ? text : null;
}
