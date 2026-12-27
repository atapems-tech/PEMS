using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>The <c>settings</c> section of a module, read by the shell. The modules are read through the definition store, so a switched-off module
/// (<see cref="ModuleSwitch"/>) gives none.</summary>
public static class ModuleSettings
{
    public const string Context = "context", TopbarLinks = "topbarLinks", LinkTargets = "linkTargets", CodeMatchers = "codeMatchers",
        NumberingTypes = "numberingTypes", PermissionMatrix = "permissionMatrix", DocumentTargets = "documentTargets", PaletteActions = "paletteActions",
        Texts = "texts";

    /// <summary>The group of the first module (by key) that has one as an object; null when none has.</summary>
    public static async Task<JsonObject?> ObjectAsync(IDefinitionStore store, string group, CancellationToken ct = default)
    {
        foreach (var module in (await store.ListPublishedAsync(ModuleSwitch.Kind, "core", ct)).OrderBy(d => d.Key, StringComparer.Ordinal))
            if (Settings(module.PayloadJson) is { } settings && settings[group] is JsonObject found) return found;
        return null;
    }

    /// <summary>The <c>linkTargets</c> group, a map from the address of a flow beside a record to the address of its page (<c>{id}</c> is the record's id), of
    /// every module merged in module key order; the first module that names a type wins.</summary>
    public static async Task<IReadOnlyDictionary<string, string>> MapAsync(IDefinitionStore store, string group, CancellationToken ct = default)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var module in (await store.ListPublishedAsync(ModuleSwitch.Kind, "core", ct)).OrderBy(d => d.Key, StringComparer.Ordinal))
            if (Settings(module.PayloadJson) is { } settings && settings[group] is JsonObject found)
                foreach (var (name, value) in found) if (Str(value) is { } text) map.TryAdd(name, text);
        return map;
    }

    /// <summary>A group whose entries are objects (<c>codeMatchers</c>, <c>documentTargets</c>), the entries of every module merged in module key order; the
    /// first module that names an entry wins.</summary>
    public static async Task<IReadOnlyDictionary<string, JsonNode>> NodesAsync(IDefinitionStore store, string group, CancellationToken ct = default)
    {
        var map = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
        foreach (var module in (await store.ListPublishedAsync(ModuleSwitch.Kind, "core", ct)).OrderBy(d => d.Key, StringComparer.Ordinal))
            if (Settings(module.PayloadJson) is { } settings && settings[group] is JsonObject found)
                foreach (var (name, value) in found) if (value is not null) map.TryAdd(name, value.DeepClone());
        return map;
    }

    /// <summary>The items of the group of every module, in module key order.</summary>
    public static async Task<IReadOnlyList<JsonObject>> ListAsync(IDefinitionStore store, string group, CancellationToken ct = default)
    {
        var items = new List<JsonObject>();
        foreach (var module in (await store.ListPublishedAsync(ModuleSwitch.Kind, "core", ct)).OrderBy(d => d.Key, StringComparer.Ordinal))
            if (Settings(module.PayloadJson) is { } settings && settings[group] is JsonArray list) items.AddRange(list.OfType<JsonObject>());
        return items;
    }

    /// <summary>The names in the group of every module (a list of texts), in module key order, each once.</summary>
    public static async Task<IReadOnlyList<string>> NamesAsync(IDefinitionStore store, string group, CancellationToken ct = default)
        => (await store.ListPublishedAsync(ModuleSwitch.Kind, "core", ct)).OrderBy(d => d.Key, StringComparer.Ordinal)
            .SelectMany(m => Settings(m.PayloadJson)?[group] as JsonArray ?? []).Select(Str).OfType<string>().Distinct(StringComparer.Ordinal).ToList();

    private static JsonObject? Settings(string payloadJson)
    {
        try { return JsonNode.Parse(payloadJson) is JsonObject root ? root["settings"] as JsonObject : null; }
        catch (System.Text.Json.JsonException) { return null; }
    }

    /// <summary>The text of a <c>{ fa, en }</c> value in the language (the other one when it has none); empty when it is not one.</summary>
    public static string Text(JsonNode? node, string language)
        => node is JsonObject o ? (Str(o[language]) ?? Str(o[language == "fa" ? "en" : "fa"]) ?? "") : Str(node) ?? "";
}
