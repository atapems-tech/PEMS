using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PEMS.Application.Definitions;

/// <summary>
/// the definitions the product brings along beside those of its modules (<c>Registered/{kind}/{key}.json</c>, embedded): the component templates
/// (<c>entity-list</c>, <c>related-table</c>, ...) and the layouts (<c>list-page</c>, <c>detail-page</c>, ...). They are composite components: pages keep
/// naming them as before (<c>"template"</c>, <c>"def:{key}"</c>, <c>"layout"</c>). The definition stores serve a stored definition first; only when none is
/// stored (no row, nothing in the files) is the registered one served. So a definition in the database, a customised row or an administrator's own definition
/// of the same key always wins, and the kinds <c>component</c> and <c>layout</c> stay editable as data.
/// </summary>
public static class RegisteredDefinitions
{
    /// <summary>One registered definition: kind, key, title and description (fa+en JSON) and the payload, validated by its kind like any stored
    /// definition.</summary>
    public sealed record Entry(string Kind, string Key, string TitleJson, string? DescriptionJson, string PayloadJson);

    /// <summary>Registered definitions belong to the product application only.</summary>
    public const string AppKey = "core";

    private static readonly Lazy<IReadOnlyDictionary<(string Kind, string Key), PublishedDefinition>> ByKey = new(Build);

    /// <summary>Every registered entry (for the package check, the tests and the editor's list).</summary>
    public static IReadOnlyList<Entry> All => _all.Value;
    private static readonly Lazy<IReadOnlyList<Entry>> _all = new(() => [.. Files().OrderBy(e => e.Kind, StringComparer.Ordinal)
        .ThenBy(e => e.Key, StringComparer.Ordinal)]);

    private const string Folder = "PEMS.Registered.";

    private static IEnumerable<Entry> Files()
    {
        var assembly = typeof(RegisteredDefinitions).Assembly;
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(Folder, StringComparison.Ordinal)))
        {
            var path = name[Folder.Length..].Split('/', '\\');   // {kind}/{key}.json
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var file = JsonDocument.Parse(stream);
            var root = file.RootElement;
            yield return new(path[0], Path.GetFileNameWithoutExtension(path[1]), root.GetProperty("title").GetRawText(),
                root.TryGetProperty("description", out var said) ? said.GetRawText() : null, root.GetProperty("payload").GetRawText());
        }
    }

    private static IReadOnlyDictionary<(string Kind, string Key), PublishedDefinition> Build()
    {
        var map = new Dictionary<(string, string), PublishedDefinition>();
        foreach (var e in All)
        {
            var payload = System.Text.Json.Nodes.JsonNode.Parse(e.PayloadJson)!.ToJsonString();   // compact, as a stored payload
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("registered:" + e.Kind + ":" + e.Key + ":" + payload))).ToLowerInvariant();
            map.Add((e.Kind, e.Key), new PublishedDefinition(e.Kind, e.Key, AppKey, 1, payload, hash, e.TitleJson));
        }
        return map;
    }

    /// <summary>True when the product brings a definition of this kind and key along.</summary>
    public static bool Has(string kind, string key) => ByKey.Value.ContainsKey((kind, key));

    /// <summary>The registered definition, or null (another application, or not registered).</summary>
    public static PublishedDefinition? Get(string kind, string key, string appKey = AppKey)
        => appKey == AppKey && ByKey.Value.TryGetValue((kind, key), out var d) ? d : null;

    /// <summary>The stored definition when there is one, else the registered one.</summary>
    public static PublishedDefinition? Or(PublishedDefinition? stored, string kind, string key, string appKey) => stored ?? Get(kind, key, appKey);

    /// <summary>The stored definitions of a kind plus the registered ones whose key is not stored, ordered by key.</summary>
    public static IReadOnlyList<PublishedDefinition> Merge(string kind, string appKey, IReadOnlyList<PublishedDefinition> stored)
    {
        if (appKey != AppKey) return stored;
        var registered = ByKey.Value.Values.Where(d => d.Kind == kind).ToList();
        if (registered.Count == 0) return stored;
        var keys = stored.Select(d => d.Key).ToHashSet(StringComparer.Ordinal);
        var missing = registered.Where(d => !keys.Contains(d.Key)).ToList();
        return missing.Count == 0 ? stored : [.. stored.Concat(missing).OrderBy(d => d.Key, StringComparer.Ordinal)];
    }
}
