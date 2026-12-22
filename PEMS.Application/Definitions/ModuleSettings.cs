using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2f): the <c>settings</c> section of a module, read by the shell. A module's settings are named groups; the shell reads three:
/// <c>linkTargets</c> (business object type to record address, see <see cref="MapAsync"/>), <c>context</c> (the context drawer of the topbar: <c>contextUrl</c>, <c>articleUrl</c> with <c>{code}</c>, <c>indexUrl</c>, optional <c>icon</c>, <c>buttonIcon</c> and <c>texts</c>, a map of the drawer's and button's
/// texts to <c>{ fa, en }</c>) and <c>topbarLinks</c> (a list of <c>{ url, icon, title: { fa, en } }</c>). Without a published module that holds the group the shell shows nothing of it. The modules
/// are read through the definition store, so a switched-off module (<see cref="ModuleSwitch"/>) gives none. The first module by key that holds a <c>context</c> group wins; the <c>topbarLinks</c> of
/// all modules follow each other, by module key.
/// </summary>
public static class ModuleSettings
{
    public const string Context = "context", TopbarLinks = "topbarLinks", LinkTargets = "linkTargets", CodeMatchers = "codeMatchers", DocumentTargets = "documentTargets", PaletteActions = "paletteActions", Roles = "roles";

    /// <summary>The group of the first module (by key) that has one as an object; null when none has.</summary>
    public static async Task<JsonObject?> ObjectAsync(IDefinitionStore store, string group, CancellationToken ct = default)
    {
        foreach (var module in (await store.ListPublishedAsync(ModuleSwitch.Kind, "core", ct)).OrderBy(d => d.Key, StringComparer.Ordinal))
            if (Settings(module.PayloadJson) is { } settings && settings[group] is JsonObject found) return found;
        return null;
    }

    /// <summary>
    /// SCRUM-1250 (wave 2g): the <c>linkTargets</c> group, a map from the name of a business object type to the address of its record page (<c>{id}</c> is the record's id), of every module
    /// merged in module key order; the first module that names a type wins. A task of the workflow engine opens its record through it.
    /// </summary>
    public static async Task<IReadOnlyDictionary<string, string>> MapAsync(IDefinitionStore store, string group, CancellationToken ct = default)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var module in (await store.ListPublishedAsync(ModuleSwitch.Kind, "core", ct)).OrderBy(d => d.Key, StringComparer.Ordinal))
            if (Settings(module.PayloadJson) is { } settings && settings[group] is JsonObject found)
                foreach (var (name, value) in found) if (Str(value) is { } text) map.TryAdd(name, text);
        return map;
    }

    /// <summary>
    /// SCRUM-1250 (wave 2g): a group whose entries are objects (<c>codeMatchers</c>, <c>documentTargets</c>), the entries of every module merged in module key order; the first module that names an entry wins.
    /// </summary>
    public static async Task<IReadOnlyDictionary<string, JsonNode>> NodesAsync(IDefinitionStore store, string group, CancellationToken ct = default)
    {
        var map = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
        foreach (var module in (await store.ListPublishedAsync(ModuleSwitch.Kind, "core", ct)).OrderBy(d => d.Key, StringComparer.Ordinal))
            if (Settings(module.PayloadJson) is { } settings && settings[group] is JsonObject found)
                foreach (var (name, value) in found) if (value is not null) map.TryAdd(name, value.DeepClone());
        return map;
    }

    /// <summary>
    /// SCRUM-1250 (wave 2 final): the <c>roles</c> group, a map from the name of a role code asks for (a vendor document, the overdue work of an employee, the action that makes an intake file's record) to the
    /// key a module ships for it (a record type <c>module.model</c>, a data source key or an action key), so code outside the engines names the role and never a module's key. The first module (by key) that names the
    /// role wins; a role no module names throws, as a missing definition does (the module is switched off or the role is not shipped).
    /// </summary>
    public static async Task<string> RoleAsync(IDefinitionStore store, string role, CancellationToken ct = default)
        => (await MapAsync(store, Roles, ct)).TryGetValue(role, out var key) ? key : throw new InvalidOperationException($"No module ships the role '{role}' (settings.roles).");

    /// <summary>Whether a module ships <paramref name="role"/> (see <see cref="RoleAsync"/>).</summary>
    public static async Task<bool> HasRoleAsync(IDefinitionStore store, string role, CancellationToken ct = default)
        => (await MapAsync(store, Roles, ct)).ContainsKey(role);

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
