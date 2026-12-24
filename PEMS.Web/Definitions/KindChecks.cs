using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>Shared checks of the small kinds (SCRUM-451): a text is an object with both languages, a name is a short plain identifier. SCRUM-1250: the view and theme kinds that
/// shared them are gone (nothing read them); the checks stay for the kinds that use them.</summary>
internal static class KindChecks
{
    public static bool IsText(JsonNode? node)
        => node is JsonObject o && o.Count > 0 && o.All(p => p.Key is "en" or "fa" && p.Value is JsonValue v && v.GetValueKind() == JsonValueKind.String && !string.IsNullOrWhiteSpace((string?)v))
           && o.ContainsKey("en") && o.ContainsKey("fa");

    public static void UnknownProperties(JsonObject node, string at, PEMS.Application.Definitions.CatalogInputs allowed, List<DefinitionFieldError> errors)
    {
        foreach (var p in node) if (!allowed.Contains(p.Key)) errors.Add(new(at + "/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"\"{p.Key}\" is not a property here."));
    }

    public static string? Str(JsonNode? node) => node is JsonValue v && v.GetValueKind() == JsonValueKind.String ? (string?)v : null;

    /// <summary>True only for the value <c>true</c>.</summary>
    public static bool IsTrue(JsonNode? node) => node is JsonValue v && v.GetValueKind() == JsonValueKind.True;

    /// <summary>A whole number, or null for anything else.</summary>
    public static int? Int(JsonNode? node) => node is JsonValue v && v.TryGetValue<int>(out var number) ? number : null;

    /// <summary>The texts of a list, without the empty ones.</summary>
    public static IReadOnlyList<string> Names(JsonNode? node) => (node as JsonArray ?? []).Select(Str).OfType<string>().Where(s => s.Length > 0).ToList();
}
