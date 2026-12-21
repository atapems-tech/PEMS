using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2f, Help): the <c>settings</c> section of a module, read by the shell. A module's settings are named groups; the shell reads two:
/// <c>context</c> (the context drawer of the topbar: <c>contextUrl</c>, <c>articleUrl</c> with <c>{code}</c>, <c>indexUrl</c>, optional <c>icon</c>, <c>buttonIcon</c> and <c>texts</c>, a map of the drawer's and button's
/// texts to <c>{ fa, en }</c>) and <c>topbarLinks</c> (a list of <c>{ url, icon, title: { fa, en } }</c>). Without a published module that holds the group the shell shows nothing of it. The modules
/// are read through the definition store, so a switched-off module (<see cref="ModuleSwitch"/>) gives none. The first module by key that holds a <c>context</c> group wins; the <c>topbarLinks</c> of
/// all modules follow each other, by module key.
/// </summary>
public static class ModuleSettings
{
    public const string Context = "context", TopbarLinks = "topbarLinks";

    /// <summary>The group of the first module (by key) that has one as an object; null when none has.</summary>
    public static async Task<JsonObject?> ObjectAsync(IDefinitionStore store, string group, CancellationToken ct = default)
    {
        foreach (var module in (await store.ListPublishedAsync(ModuleSwitch.Kind, "core", ct)).OrderBy(d => d.Key, StringComparer.Ordinal))
            if (Settings(module.PayloadJson) is { } settings && settings[group] is JsonObject found) return found;
        return null;
    }

    /// <summary>The items of the group of every module, in module key order.</summary>
    public static async Task<IReadOnlyList<JsonObject>> ListAsync(IDefinitionStore store, string group, CancellationToken ct = default)
    {
        var items = new List<JsonObject>();
        foreach (var module in (await store.ListPublishedAsync(ModuleSwitch.Kind, "core", ct)).OrderBy(d => d.Key, StringComparer.Ordinal))
            if (Settings(module.PayloadJson) is { } settings && settings[group] is JsonArray list) items.AddRange(list.OfType<JsonObject>());
        return items;
    }

    private static JsonObject? Settings(string payloadJson)
    {
        try { return JsonNode.Parse(payloadJson) is JsonObject root ? root["settings"] as JsonObject : null; }
        catch (System.Text.Json.JsonException) { return null; }
    }

    /// <summary>The text of a <c>{ fa, en }</c> value in the language (the other one when it has none); empty when it is not one.</summary>
    public static string Text(JsonNode? node, string language)
        => node is JsonObject o ? (Str(o[language]) ?? Str(o[language == "fa" ? "en" : "fa"]) ?? "") : Str(node) ?? "";

    private static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
}
