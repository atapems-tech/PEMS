global using static PEMS.Application.Definitions.JsonText;

using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>The text a node of a definition holds.</summary>
public static class JsonText
{
    /// <summary>The text of the node; null for a missing node or another kind of value.</summary>
    public static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var text) ? text : null;

    /// <summary>True only for the value true; a missing value or another one is off.</summary>
    public static bool On(JsonNode? node) => node is JsonValue v && v.TryGetValue<bool>(out var on) && on;

    public static bool Off(JsonNode? node) => IsYesNo(node) && !On(node);

    public static bool IsYesNo(JsonNode? node) => node is JsonValue v && v.TryGetValue<bool>(out _);

    /// <summary>The whole number a node holds; null for a missing node or another kind of value.</summary>
    public static int? WholeNumber(JsonNode? node) => node is JsonValue v && v.TryGetValue<int>(out var number) ? number : null;

    /// <summary>The value of a node as an expression reads it: yes/no, a number or a text; null for a missing node, a list or an object.</summary>
    public static object? Plain(JsonNode? node) => node is not JsonValue v ? null : v.TryGetValue<bool>(out var on) ? on
        : v.TryGetValue<decimal>(out var number) ? number : Str(v);

    /// <summary>The value as it is written: the text itself, a number or another kind as JSON; null for a missing node.</summary>
    [return: NotNullIfNotNull(nameof(node))]
    public static string? AsText(JsonNode? node) => Str(node) ?? node?.ToJsonString();

    /// <summary>The text of the node when it says something; null for an empty one too.</summary>
    public static string? Word(JsonNode? node) => Str(node) is { } text && !string.IsNullOrWhiteSpace(text) ? text : null;

    /// <summary>The text of <c>{ fa, en }</c> for the reader: Persian for a Persian culture, else English, and the other one when it is missing. A plain text
    /// is itself; null when there is none.</summary>
    public static string? TextIn(JsonNode? node, string? culture)
    {
        if (node is not JsonObject both) return Str(node);
        var fa = DefinitionChanges.IsPersian(culture);
        return Str(both[fa ? "fa" : "en"]) ?? Str(both[fa ? "en" : "fa"]);
    }
}
